using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRageMath;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private sealed class FieldRequest
        {
            public string Key, Error;
            public Vector3D Origin, Destination;
            public double Clearance, Range;
            public FieldBoundsCapture<MyVoxelBase> Capture;
            public readonly PlanningCancellation Cancel = new PlanningCancellation();
            public Task<FieldRoute> Worker;
        }

        private FieldRequest fieldRequest;
        private Task<FieldRoute> oldFieldWorker;

        private void CancelFieldRequest()
        {
            if (fieldRequest == null) return;
            fieldRequest.Cancel.Cancel();
            fieldRequest.Capture?.Dispose();
            if (fieldRequest.Worker != null)
            {
                oldFieldWorker = fieldRequest.Worker;
                // Observe faults even when the controller is being disposed and will never pump again.
                oldFieldWorker.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }
            fieldRequest = null;
        }

        private void PumpFieldWork()
        {
            if (oldFieldWorker != null)
            {
                if (!oldFieldWorker.IsCompleted) return;
                oldFieldWorker = null;
            }
            var request = fieldRequest;
            if (request == null || request.Capture == null || request.Error != null) return;
            try
            {
                if (!request.Capture.Pump()) return;
                var bounds = request.Capture.Boxes;
                request.Capture = null;
                var start = request.Origin; var end = request.Destination;
                double radius = request.Clearance, range = request.Range;
                var cancel = request.Cancel;
                request.Worker = Task.Run(() => RoutePlanner.BuildRollingField(start,end,bounds,radius,range,cancel));
            }
            catch (InvalidOperationException failure) { request.Error = failure.Message; }
        }
        private string fieldLegScanKey;
        private long fieldLegScanUtc;
        private double fieldLegClearance;

        private void PublishFieldRoute(BridgeDocument bridge)
        {
            int request = bridge.GetInt("homeRouteRequest");
            bool rolling = bridge.GetBool("homeRunActive");
            string phase = bridge.Get("homeLegPhase");
            string direction = phase=="replanBack" ? "back" : "out";
            string serial = bridge.Get("homeRunSerial");
            long.TryParse(bridge.Get("homeReplanRequest"),out long revision);
            long.TryParse(bridge.Get("homeReplanResponse"),out long response);
            if(request<=0 || blocks.CarrierRemote==null) { CancelFieldRequest(); return; }
            Vector3D origin = blocks.CarrierRemote.GetPosition();
            if (rolling && !FieldReplanGate(bridge,phase,direction,serial,revision,response,origin))
            { CancelFieldRequest(); return; }
            try
            {
                if (!TryFieldVector(bridge.Get("homeBerthPosition"), out Vector3D berth)
                    || !TryFieldVector(bridge.Get("homeBerthForward"), out Vector3D forward)
                    || !TryFieldVector(bridge.Get("homeBerthUp"), out Vector3D up)
                    || Math.Abs(forward.LengthSquared() - 1) > 0.01 || Math.Abs(up.LengthSquared() - 1) > 0.01
                    || Math.Abs(Vector3D.Dot(forward, up)) > 0.01)
                    throw new InvalidOperationException("Set the position and orientation of the station berth");
                blocks.GetCarrierBlocks(stationBlocks);
                var mount = FindSetupBlock<IMyShipConnector>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("Station Connector"));
                if (mount == null) throw new InvalidOperationException("Carrier station connector is unavailable");
                MatrixD final = GeometrySafety.ProjectRemoteAtCarrierConnector(blocks.CarrierRemote.WorldMatrix, mount.WorldMatrix,
                        MatrixD.CreateWorld(berth, forward, up));
                Vector3D dock2 = final.Translation + forward * 2000 + Vector3D.Cross(forward, up) * 2000;
                double clearance = FieldHopGeometry.PreviewClearance(Math.Max(50, CaptureCarrierTurnRadius()) + Math.Max(0, settings.TravelClearance));
                Vector3D destination=dock2;
                if (rolling && (!TryFieldVector(bridge.Get("homeReplanDestination"),out destination)
                    || direction=="out" && Vector3D.DistanceSquared(destination,dock2)>1))
                    throw new InvalidOperationException("The stopped route request has a different station approach.");
                const double range = 0; // Use all loaded voxels for navigation.
                string key = request + "|" + blocks.ControlledGrid.EntityId + "|" + bridge.Get("homeBerthPosition")
                    + "|" + bridge.Get("homeBerthForward") + "|" + bridge.Get("homeBerthUp") + "|" + clearance.ToString("R", CultureInfo.InvariantCulture);
                key += "|"+range+"|"+(rolling ? serial+"|"+revision+"|"+direction+"|"+bridge.Get("homeReplanDestination") : "initial");
                if (!rolling && request == bridge.GetInt("homeRouteResponse") && bridge.Get("homeRouteState") == "preview"
                    && bridge.GetDouble("homeHopClearance", 0) == clearance && bridge.Get("homeFieldInput") == key && TryFieldVector(bridge.Get("homeWaypoint0"),out var savedOrigin)
                    && TryFieldVector(bridge.Get("homeRouteDestination"),out var savedDestination)
                    && Vector3D.DistanceSquared(origin,savedOrigin)<=1 && Vector3D.DistanceSquared(dock2,savedDestination)<=.01) return;
                if (fieldRequest == null || fieldRequest.Key != key || Vector3D.DistanceSquared(origin,fieldRequest.Origin)>1
                    || Vector3D.DistanceSquared(destination,fieldRequest.Destination)>.01)
                {
                    CancelFieldRequest();
                    fieldRequest = new FieldRequest { Key=key, Origin=origin, Destination=destination, Clearance=clearance, Range=range,
                        Capture=new FieldBoundsCapture<MyVoxelBase>(() => MySession.Static.VoxelMaps.Instances.GetEnumerator(),
                            voxel => voxel is MyPlanet ? (BoundingBoxD?)null : VisibleVoxel(voxel,origin,range)) };
                }
                if (fieldRequest.Error != null) throw new InvalidOperationException(fieldRequest.Error);
                var worker = fieldRequest.Worker;
                if (worker == null || !worker.IsCompleted)
                {
                    bridge.Set("homeRouteState", "planning");
                    bridge.Set("homeRouteMessage", worker == null ? "Mapping loaded asteroid bounds." : "Checking clear asteroid hops.");
                    return;
                }
                if (worker.IsCanceled) throw new InvalidOperationException("Asteroid planning cancelled.");
                if (worker.IsFaulted) throw new InvalidOperationException(worker.Exception.GetBaseException().Message);
                FieldRoute route = worker.GetAwaiter().GetResult();
                FieldDockFrame.Validate(bridge, final, forward, clearance, rolling);
                bridge.RemovePrefix("homeWaypoint");
                bridge.RemovePrefix("homeHopReference");
                if (!rolling) bridge.RemovePrefix("homeDock");
                bridge.RemovePrefix("homeAvoid");
                bridge.Set("homeRouteMode", "hops-v1");
                if (rolling)
                {
                    ClearFieldLegProof(bridge);
                    bridge.Set("homeReplanResponse", revision);
                    bridge.Set("homeRouteReplanSerial", serial);
                }
                else
                {
                    bridge.Set("homeRouteResponse",request);
                    bridge.Remove("homeRouteReplanSerial");
                }
                bridge.Set("homeRouteDirection",direction);
                bridge.Set("homeRouteDestination",BridgeDocument.FormatCarrierRoutePosition(destination));
                bridge.Set("homeRoutePartial",route.Partial);
                bridge.Set("homeRouteStrategy",route.Strategy);
                bridge.Set("homeRouteVisibleCount",route.VisibleCount);
                bridge.Set("homeRouteVisibilityRange",range);
                bridge.Set("homeOutsideIndex",route.Partial ? -1 : 0);
                bridge.Set("homeLastAsteroidIndex",route.Partial ? -1 : 0);
                bridge.Set("homeFieldInput",key);
                bridge.Set("homeHopClearance",clearance.ToString("R",CultureInfo.InvariantCulture));
                bridge.Set("homeFieldStatus", route.Partial ? "Next field segment mapped" : "Destination guidance; rolling obstacle checks");
                bridge.Set("homeExitReference", route.ReferenceBox.HasValue
                    ? BridgeDocument.FormatCarrierRoutePosition(route.ReferenceBox.Value.Center) : "");
                foreach (var hop in route.HopReferences)
                    bridge.Set("homeHopReference" + hop.Key, BridgeDocument.FormatCarrierRoutePosition(hop.Value.Center));
                for (int i = 0; i < route.Waypoints.Count; i++)
                    bridge.Set("homeWaypoint" + i, BridgeDocument.FormatCarrierRoutePosition(route.Waypoints[i]));
                bridge.Set("homeWaypointCount", route.Waypoints.Count);
                if (!rolling)
                {
                    bridge.Set("homeDockPose1", BridgeDocument.FormatCarrierRoutePosition(final.Translation + forward * Math.Max(75, clearance)));
                    bridge.Set("homeDockFinal", BridgeDocument.FormatCarrierRoutePosition(final.Translation));
                    bridge.Set("homeDockRemoteForward", BridgeDocument.FormatCarrierRouteAxis(final.Forward));
                    bridge.Set("homeDockRemoteUp", BridgeDocument.FormatCarrierRouteAxis(final.Up));
                }
                bridge.Set("homeRouteState", "preview");
                bridge.Set("homeRouteMessage", route.Partial ? "Verified next segment. Rescan at its end."
                    : "Destination guidance ready. Live clearance is renewed during travel.");
            }
            catch (InvalidOperationException failure)
            {
                bridge.Set("homeRouteState", "held");
                bridge.Set("homeRouteMessage", failure.Message);
            }
        }

        private bool FieldReplanGate(BridgeDocument bridge,string phase,string direction,string serial,long revision,long response,Vector3D origin)
        {
            if ((phase!="replanOut" && phase!="replanBack") || serial.Length==0 || revision<=0 || revision<=response
                || bridge.Get("homeReplanSerial")!=serial || bridge.Get("homeReplanDirection")!=direction
                || !bridge.GetBool("homeReplanStopped") || !bridge.GetBool("allowMovement") || bridge.GetBool("autonomousMining")
                || blocks.CarrierConnector==null || blocks.CarrierConnector.Status==Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected
                || !TryFieldVector(bridge.Get("homeReplanOrigin"),out var stopped)
                || Vector3D.DistanceSquared(origin,stopped)>25) return false;
            int count=bridge.GetInt("fleetCount");
            if (count != 1) return false;
            for (int i=0;i<count;i++) if (!bridge.GetBool("fleetStored"+i)) return false;
            var motion=blocks.CarrierRemote.GetShipVelocities();
            return motion.LinearVelocity.LengthSquared()<=.04 && motion.AngularVelocity.LengthSquared()<=.0004;
        }

        private static BoundingBoxD? VisibleVoxel(MyVoxelBase voxel,Vector3D sensor,double range)
        {
            if(voxel==null || voxel.Closed || voxel.MarkedForClose) return null;
            var box=voxel.PositionComp.WorldAABB;
            return FieldHopGeometry.Visible(box,sensor,range) ? box : (BoundingBoxD?)null;
        }

        private void PublishHomeLegClearance(BridgeDocument bridge)
        {
            string request = bridge.Get("homeLegRequest");
            if (request.Length == 0 || !bridge.GetBool("homeRunActive") || bridge.Get("homeRunState") == "Holding")
            {
                ClearFieldLegProof(bridge);
                lastHomeScanKey = null;
                return;
            }
            string[] fields = request.Split('|');
            int waypoints = bridge.GetInt("homeWaypointCount");
            bool rolling=bridge.Get("homeRouteStrategy").Length!=0 && bridge.Get("homeRouteMode")=="hops-v1";
            if (!FieldHopGeometry.TryRequestIndex(fields,rolling,bridge.Get("homeRunSerial"),bridge.Get("homeReplanResponse","0"),waypoints,out int index)
                || !bridge.GetBool("allowMovement") || bridge.GetBool("autonomousMining"))
            {
                ClearFieldLegProof(bridge);
                return;
            }
            string point = bridge.Get(FieldHopGeometry.Point(index,waypoints));
            int count = bridge.GetInt("fleetCount", -1);
            if (fields[fields.Length-1] != point || !TryFieldVector(point, out Vector3D target) || count != 1)
            {
                ClearFieldLegProof(bridge);
                return;
            }
            for (int i = 0; i < count; i++)
                if (!bridge.GetBool("fleetStored" + i)) { ClearFieldLegProof(bridge); return; }

            string phase = bridge.Get("homeLegPhase");
            if (bridge.Get("homeRouteMode") == "direct-v1")
            {
                if (waypoints != 2 || (phase != "out" && phase != "back" && !(phase == "dock" && index == waypoints + 1)) || bridge.GetInt("homePilotAvoidanceVersion") != 2)
                {
                    HoldHomeTransit(bridge, "Waiting for compatible Commander and Pilot haul guidance.");
                    return;
                }
                if ((phase == "out" && index == 1) || (phase == "back" && index == 0))
                {
                    PublishHomeTransit(bridge, request, phase, index, target);
                    return;
                }
            }
            lastHomeScanKey = null;
            const double range = 0;
            bridge.Set("homeLegVisibilityRange",range);
            if (rolling && range!=bridge.GetDouble("homeRouteVisibilityRange",-1))
            {
                ClearFieldLegProof(bridge);
                bridge.Set("homeLegObstructed",true);
                bridge.Set("homeLegHold","Sensor range changed. Stop for a fresh route.");
                return;
            }
            string scanKey = request + "|" + phase + "|" + bridge.Get("homeRouteMode") + "|" + blocks.ControlledGrid.EntityId;
            long now = DateTime.UtcNow.Ticks;
            if (index >= waypoints && !VerifyLiveBerth(bridge))
            {
                ClearFieldLegProof(bridge);
                bridge.Set("homeLegHold", "Station berth is absent or does not match the recorded pose.");
                return;
            }
            double travel = Math.Max(0,settings.TravelClearance);
            double clearance = Math.Max(50,CaptureCarrierTurnRadius()) + travel;
            Vector3D position = blocks.CarrierRemote.GetPosition();
            var hull = blocks.ControlledGrid.WorldVolume;
            Vector3D scanStart = position, coveredPosition = position;
            double driftMargin = clearance-hull.Radius-Vector3D.Distance(hull.Center,position)-travel-.1;
            if (bridge.Get("homeRouteMode") == "hops-v1")
            {
                double planned = bridge.GetDouble("homeHopClearance",0);
                bool forwardBack=rolling && phase=="back" && bridge.Get("homeRouteDirection")=="back";
                string originKey = FieldHopGeometry.Origin(forwardBack ? "out" : phase,index,waypoints);
                string rawOrigin = originKey == null ? "" : bridge.Get(originKey);
                if (!TryFieldVector(rawOrigin,out var origin) || !FieldHopGeometry.FitsPlan(planned,clearance))
                {
                    ClearFieldLegProof(bridge);
                    bridge.Set("homeLegObstructed",rolling);
                    bridge.Set("homeLegHold","The recorded hop or Carrier turn envelope changed. Plan a fresh route.");
                    return;
                }
                scanKey += "|" + rawOrigin + "|" + bridge.Get("homeHopClearance");
                clearance = planned;
                // The certified corridor is centered on the recorded remote waypoints. The grid sphere
                // rotates around the loaded mass center, so test its actual center against that corridor.
                coveredPosition = hull.Center;
                scanStart = FieldHopGeometry.Project(origin,target,coveredPosition);
                driftMargin = clearance-hull.Radius-travel-.1;
                if (!(driftMargin >= 0 && Vector3D.DistanceSquared(coveredPosition,scanStart) <= driftMargin*driftMargin))
                {
                    ClearFieldLegProof(bridge);
                    bridge.Set("homeLegObstructed",rolling);
                    bridge.Set("homeLegHold","The Carrier is outside the verified hop corridor. Stop and plan a fresh route.");
                    return;
                }
                if (!rolling) PublishKnownFieldPosition(bridge,position,waypoints);
            }
            Vector3D horizon=FieldHopGeometry.Horizon(scanStart,target,position,range,clearance);
            bridge.Remove("homeAvoid");
            if (fieldLegScanKey != scanKey || fieldLegScan == null || Math.Abs(clearance-fieldLegClearance)>.05)
            {
                fieldLegScanKey=scanKey; fieldLegScanUtc=0; fieldLegClearance=clearance; fieldLegVerified=null;
                fieldLegScan=NewFieldLegScan(scanStart,horizon,clearance,position,range);
                RevokeFieldGrant(bridge);
                bridge.Set("homeLegHold","");
                return;
            }
            if (fieldLegScan.Done)
            {
                var scan=fieldLegScan;
                fieldLegScan=NewFieldLegScan(scanStart,horizon,clearance,position,range);
                if (scan.Blocked || !scan.Covers(coveredPosition,driftMargin) || now-scan.StartedUtc >= 5*TimeSpan.TicksPerSecond || now < scan.StartedUtc)
                {
                    RevokeFieldGrant(bridge); fieldLegScanUtc=0; fieldLegVerified=null;
                    bridge.Set("homeLegObstructed",rolling && scan.Blocked);
                    bridge.Set("homeLegHold",scan.Blocked ? "A loaded asteroid blocks this hop. Stop and plan a fresh route." : "Waiting for a fresh complete hop clearance.");
                    if (scan.Blocked) bridge.Set("homeFieldStatus","Loaded obstruction on current hop");
                    return;
                }
                fieldLegVerified=scan;
                fieldLegScanUtc=scan.StartedUtc;
                bridge.Set("homeLegHold","");
                bridge.Set("homeLegObstructed",false);
                bridge.Set("homeLegClear",request);
                bridge.Set("homeLegCheckedUtc",fieldLegScanUtc);
            }
            else if (fieldLegVerified==null || !fieldLegVerified.Covers(coveredPosition,driftMargin) || now < fieldLegScanUtc || now-fieldLegScanUtc >= 5*TimeSpan.TicksPerSecond)
                RevokeFieldGrant(bridge);
            if (fieldLegVerified!=null && bridge.Get("homeLegClear")==request)
            {
                double proven=Math.Min(fieldLegVerified.Remaining(position),fieldLegVerified.Remaining(coveredPosition));
                bridge.Set("homeLegVerifiedDistance",Math.Floor(proven*100)/100);
                bridge.Set("homeLegVerifiedToTarget",fieldLegVerified.End==target);
                bridge.Set("homeLegScanStart",BridgeDocument.FormatCarrierRoutePosition(fieldLegVerified.Start));
                bridge.Set("homeLegScanEnd",BridgeDocument.FormatCarrierRoutePosition(fieldLegVerified.End));
            }
        }

        private bool VerifyLiveBerth(BridgeDocument bridge)
        {
            if (!TryFieldVector(bridge.Get("homeBerthPosition"), out Vector3D position)
                || !TryFieldVector(bridge.Get("homeBerthForward"), out Vector3D forward)
                || !TryFieldVector(bridge.Get("homeBerthUp"), out Vector3D up)) return false;
            var range = new BoundingSphereD(position, 5);
            var entities = new List<MyEntity>();
            MyGamePruningStructure.GetAllEntitiesInSphere(ref range, entities);
            IMyShipConnector berth = null;
            foreach (var entity in entities)
            {
                if (!(entity is IMyCubeGrid grid) || grid.Closed || !grid.IsStatic
                    || grid.CustomName != bridge.Get("homeStationName")) continue;
                var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
                stationBlocks.Clear();
                terminal?.GetBlocks(stationBlocks);
                var found = FindSetupBlock<IMyShipConnector>(stationBlocks, grid, bridge.Get("homeStationConnector"));
                if (found == null) continue;
                if (berth != null && found.EntityId != berth.EntityId) return false;
                berth = found;
            }
            return berth != null && berth.IsWorking && Vector3D.DistanceSquared(berth.GetPosition(), position) <= 0.04
                && Vector3D.Dot(berth.WorldMatrix.Forward, forward) >= 0.999 && Vector3D.Dot(berth.WorldMatrix.Up, up) >= 0.999;
        }

        private FieldLegScan<MyVoxelBase> fieldLegScan, fieldLegVerified;

        private void ClearFieldLegProof(BridgeDocument bridge)
        {
            fieldLegScan=fieldLegVerified=null;
            fieldLegScanKey=null;
            fieldLegScanUtc=0;
            RevokeFieldGrant(bridge);
            bridge.Remove("homeLegObstructed");
        }

        private static void RevokeFieldGrant(BridgeDocument bridge)
        {
            bridge.Remove("homeLegClear");
            bridge.Remove("homeLegCheckedUtc");
            bridge.Remove("homeLegVerifiedToTarget");
            bridge.Remove("homeLegVerifiedDistance");
            bridge.Remove("homeLegScanStart");
            bridge.Remove("homeLegScanEnd");
        }

        private void PumpFieldLegScan()
        {
            fieldLegScan?.Pump();
        }

        private static FieldLegScan<MyVoxelBase> NewFieldLegScan(Vector3D start,Vector3D target,double clearance,Vector3D sensor,double range)
        {
            return new FieldLegScan<MyVoxelBase>(start,target,clearance,
                (section,candidates) => MyGamePruningStructure.GetAllVoxelMapsInBox(ref section,candidates),
                voxel => VisibleVoxel(voxel,sensor,range));
        }

        private static void PublishKnownFieldPosition(BridgeDocument bridge, Vector3D position, int waypoints)
        {
            int outside=bridge.GetInt("homeOutsideIndex");
            if (outside<=0 || outside>=waypoints-1) { bridge.Set("homeFieldStatus","No known forward field"); return; }
            if (!TryFieldVector(bridge.Get("homeWaypoint0"),out var origin)
                || !TryFieldVector(bridge.Get("homeWaypoint"+outside),out var exit)
                || !TryFieldVector(bridge.Get("homeWaypoint"+(waypoints-1)),out var approach)) return;
            bridge.Set("homeFieldStatus",FieldRoute.PastKnownExit(position,origin,exit,approach) ? "Past known forward field" : "On field side of known exit");
        }

        private static bool TryFieldVector(string raw, out Vector3D value)
        {
            value = Vector3D.Zero;
            string[] parts = raw.Split(':');
            if (parts.Length != 3 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z)) return false;
            value = new Vector3D(x, y, z);
            return value.IsValid();
        }
    }
}
