using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using IMyProgram = Sandbox.ModAPI.IMyProgrammableBlock;
using IMyRemote = Sandbox.ModAPI.Ingame.IMyRemoteControl;
using IMyThrust = Sandbox.ModAPI.Ingame.IMyThrust;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private string scopedReturnKey = "", scopedReturnWire = "";
        private List<Vector3D> scopedReturnRoute;
        private int scopedReturnHold;

        private void PublishTrafficGeometry(BridgeDocument bridge)
        {
            string request = bridge.Get("trafficGeometryRequest");
            long now = DateTime.UtcNow.Ticks;
            bool live = bridge.GetBool("trafficGeometryLive");
            if (request.Length == 0) return;
            if (live && (!long.TryParse(bridge.Get("trafficGeometryObservedUtc"), out long observed) || observed > now
                || now - observed > 2 * TimeSpan.TicksPerSecond)) return;
            if (request == bridge.Get("trafficGeometryResponse") && (!live
                || long.TryParse(bridge.Get("trafficGeometryCheckedUtc"), out long checkedAt)
                    && now >= checkedAt && now - checkedAt < TimeSpan.TicksPerSecond)) return;
            bridge.Set("trafficGeometryCheckedUtc", now);
            bridge.Set("trafficGeometryResponse", request);
            bridge.Set("trafficGeometryState", "held");
            bridge.Remove("trafficHoldingPoint");
            bridge.Remove("trafficReturnBraking");
            bridge.Remove("trafficReturnBrakingProof");
            var plan = activePlan;
            if (plan == null || plan.FleetMembers == null || plan.MissionId != bridge.Get("trafficGeometryMission")
                || blocks.CarrierConnector == null)
            {
                bridge.Set("trafficGeometryMessage", "Matching fleet plans are unavailable.");
                return;
            }
            int lead = Array.IndexOf(plan.FleetMembers, bridge.Get("trafficLead"));
            int next = Array.IndexOf(plan.FleetMembers, bridge.Get("trafficFollower"));
            if (lead < 0 || next < 0 || lead == next || lead >= plan.FleetPaths.Count || next >= plan.FleetPaths.Count
                || lead >= plan.FleetRoutes.Count || next >= plan.FleetRoutes.Count
                || PathCodec.Hash(plan.FleetPaths[lead]) != bridge.Get("trafficLeadHash")
                || PathCodec.Hash(plan.FleetPaths[next]) != bridge.Get("trafficFollowerHash"))
            {
                bridge.Set("trafficGeometryMessage", "Exact Miner identities and route hashes are required.");
                return;
            }
            var connector = blocks.CarrierConnector.WorldMatrix;
            Vector3D dock2 = FleetDockGeometry.OuterPoint(connector.Translation, connector.Forward,
                connector.Up, 1, settings.MinerRouteStartExtra);
            if (!TryFieldVector(bridge.Get("trafficDockPose"), out Vector3D expectedDock)
                || Vector3D.DistanceSquared(expectedDock, dock2) > 0.01)
            {
                bridge.Set("trafficGeometryMessage", "Dock Pose 2 moved or is unverified.");
                return;
            }
            if (Vector3D.DistanceSquared(plan.MinerDeparturePosition, dock2) > 0.01)
            {
                bridge.Set("trafficGeometryMessage", "The published sortie uses a different Dock Pose 2.");
                return;
            }
            var leadRoute = DockTrafficGeometry.FlightLeg(plan.FleetRoutes[lead], plan.MinerDeparturePosition, bridge.Get("trafficLeadDirection"));
            var nextRoute = DockTrafficGeometry.FlightLeg(plan.FleetRoutes[next], plan.MinerDeparturePosition, bridge.Get("trafficFollowerDirection"));
            double radius1 = bridge.GetDouble("trafficLeadRadius", -1);
            double radius2 = bridge.GetDouble("trafficFollowerRadius", -1);
            bool returning = bridge.Get("trafficFollowerDirection") == "return";
            bool serviceProof = live && returning;
            if (live && !serviceProof && (!MinerDimensions.TryParse(bridge.Get("minerDimensions"), out MinerDimensions profile)
                || profile.Radius + 5 > Math.Min(radius1, radius2))) return;
            bool leadInside = live && bridge.Get("trafficLeadDirection") == "return"
                && TryFieldVector(bridge.Get("trafficLeadPosition"), out Vector3D inbound)
                && Vector3D.DistanceSquared(inbound, dock2) < (100 - radius1) * (100 - radius1);
            if (serviceProof)
            {
                var inner = dock2 - connector.Up * (FleetDockGeometry.Outer + settings.MinerRouteStartExtra);
                var berth = connector.Translation + connector.Forward * (1 - FleetDockGeometry.PoseOffset);
                if (!TryTrafficMinerFlightPoint(bridge,"trafficLead",0,out _,out var leadCheckpoint,out var leadPosition)
                    || !LiveServiceTraffic.LiveTrafficPath(leadCheckpoint,plan.MissionId,bridge.Get("trafficLeadDirection"),plan.FleetRoutes[lead],
                        leadPosition,dock2,inner,berth,true,out leadRoute))
                {
                    bridge.Set("trafficGeometryMessage","The lead Miner service path is unverified.");
                    return;
                }
                leadInside = false;
            }
            else if (live && !leadInside)
            {
                if (!TryTrafficMinerFlightPoint(bridge, "trafficLead", radius1, out _, out _, out Vector3D outbound)
                    || Vector3D.DistanceSquared(outbound, dock2) <= (100 + radius1) * (100 + radius1)
                    || !DockTrafficGeometry.TryRemaining(leadRoute, outbound, 4, out leadRoute))
                {
                    bridge.Set("trafficGeometryMessage", "The lead's remaining tunnel is unverified.");
                    return;
                }
            }
            Vector3D holding = Vector3D.Zero;
            double certifiedBraking = 0;
            bool adaptive = bridge.GetInt("trafficSpeedVersion") == 2;
            if (returning)
            {
                double speed = bridge.GetDouble("trafficFollowerSpeed", -1), braking = bridge.GetDouble("trafficFollowerBraking", -1);
                if (live)
                {
                    string followerRequest = bridge.Get("trafficFollowerRequest");
                    string routeKey = plan.MissionId + "|" + bridge.Get("trafficLead") + "|" + bridge.Get("trafficFollower")
                        + "|" + followerRequest + "|" + bridge.Get("trafficFollowerHash");
                    if (followerRequest.Length == 0 || !TryTrafficMinerFlightPoint(bridge, "trafficFollower", 0, out var remote, out var checkpoint, out Vector3D position)
                        || !LiveServiceTraffic.LiveTrafficPath(checkpoint,plan.MissionId,"return",plan.FleetRoutes[next],position,dock2,dock2,dock2,false,out nextRoute)
                        || !TryTrafficBraking(remote, checkpoint, nextRoute, out certifiedBraking)
                        || !adaptive && certifiedBraking < braking
                        || !GetScopedReturn(bridge, routeKey, plan.MissionId, nextRoute, position, dock2, DockTrafficGeometry.HalfTunnel,
                            adaptive ? remote.GetShipVelocities().LinearVelocity.Length() : speed, adaptive ? certifiedBraking : braking, out nextRoute)
                        || !PilotScopeMatches(checkpoint)
                        || !ScopedReturnBraking.CanStop(nextRoute, remote.GetShipVelocities().LinearVelocity, adaptive ? certifiedBraking : braking))
                    {
                        bridge.Set("trafficGeometryMessage", "The remaining return or its braking margin is unverified.");
                        return;
                    }
                    holding = scopedReturnRoute[scopedReturnHold];
                }
                else if (!DockTrafficGeometry.TryHoldingPoint(nextRoute, dock2, radius2, speed, braking, out holding))
                {
                    bridge.Set("trafficGeometryMessage", "No braking-safe point on the observed approach.");
                    return;
                }
            }
            bool overlap;
            if (!leadInside && (!(serviceProof ? DockTrafficGeometry.TryCheckTunnels(leadRoute, nextRoute, dock2, out overlap)
                : DockTrafficGeometry.TryCheck(leadRoute, radius1, nextRoute, radius2, dock2, out overlap)) || overlap))
            {
                bridge.Set("trafficGeometryMessage", "Outer flight envelopes overlap or are incomplete.");
                return;
            }
            if (returning) bridge.Set("trafficHoldingPoint", BridgeDocument.FormatCarrierRoutePosition(holding));
            if (live)
            {
                bridge.Set("trafficGeometryProofObserved", bridge.Get("trafficGeometryObservedUtc"));
                bridge.Set("trafficGeometryProofDock", bridge.Get("trafficDockPose"));
                bridge.Set("trafficGeometryProofPlan", plan.MissionId + "|" + bridge.Get("trafficLeadHash") + "|" + bridge.Get("trafficFollowerHash"));
                if (returning)
                {
                    bridge.Set("trafficReturnRoute", scopedReturnWire);
                    if (adaptive)
                    {
                        bridge.Set("trafficReturnBraking", certifiedBraking);
                        bridge.Set("trafficReturnBrakingProof", request + "|" + now);
                    }
                    bridge.Set("trafficReturnRouteKey", scopedReturnKey);
                    bridge.Set("trafficReturnRouteOrigin", BridgeDocument.FormatCarrierRoutePosition(scopedReturnRoute[0]));
                }
            }
            bridge.Set("trafficGeometryState", "clear");
            bridge.Set("trafficGeometryMessage", "Published outer route segments have separate envelopes.");
        }


        private bool GetScopedReturn(BridgeDocument bridge, string request, string mission, List<Vector3D> published, Vector3D position,
            Vector3D dock, double radius, double speed, double braking, out List<Vector3D> remaining)
        {
            remaining = null;
            if (scopedReturnRoute == null || scopedReturnKey != request)
            {
                if (bridge.Get("trafficReturnRouteKey") == request)
                {
                    scopedReturnWire = bridge.Get("trafficReturnRoute");
                    if (!LiveServiceTraffic.ReadTrafficWire(scopedReturnWire,mission,dock,out scopedReturnRoute,out scopedReturnHold)) return false;
                }
                else
                {
                    if (!DockTrafficGeometry.TryScopedReturn(published, position, dock, radius, speed, braking,
                        out scopedReturnRoute, out scopedReturnHold)) return false;
                    scopedReturnWire = mission + "|" + scopedReturnHold + "|"
                        + string.Join(";", scopedReturnRoute.ConvertAll(FormatTrafficPoint));
                    if (scopedReturnWire.Length > 7000) { scopedReturnRoute = null; return false; }
                }
                scopedReturnKey = request;
            }
            var hold = scopedReturnRoute[scopedReturnHold];
            if (Vector3D.DistanceSquared(position, hold) <= 0.25)
            {
                remaining = new List<Vector3D> { position, hold };
                return true;
            }
            return DockTrafficGeometry.TryRemaining(scopedReturnRoute.GetRange(0, scopedReturnHold + 1), position, 4, out remaining);
        }

        private bool TryTrafficMinerFlightPoint(BridgeDocument bridge, string minerField, double radius,
            out IMyRemote remote, out MyIni checkpoint, out Vector3D point)
        {
            checkpoint = new MyIni();
            point = Vector3D.Zero;
            string miner = bridge.Get(minerField);
            long grid = 0, commanderId = 0, remoteId = 0, pilotId = 0;
            for (int i = 0; i < bridge.GetInt("fleetCount") && i < 4; i++)
                if (bridge.Get("fleetId" + i) == miner)
                {
                    long.TryParse(bridge.Get("fleetGrid" + i), out grid);
                    long.TryParse(bridge.Get("fleetCommander" + i), out commanderId);
                    long.TryParse(bridge.Get("fleetRemote" + i), out remoteId);
                    long.TryParse(bridge.Get("fleetPilot" + i), out pilotId);
                    break;
                }
            remote = null;
            if (VerifiedMinerCommander(commanderId, grid, out var minerNames) == null) return false;
            remote = FullResetBlock<IMyRemote>(remoteId, grid, minerNames.Mi("Remote Control"));
            var pilot = FullResetBlock<IMyProgram>(pilotId, grid, minerNames.Mi("Prog. Block (Pilot)"));
            if (remote == null || !remote.IsWorking || pilot == null || !TrafficPilotCheckpoint.TryRead(pilot.StorageData, out checkpoint)
                || checkpoint.Get("Module","fleetIdentity").ToString("") != miner) return false;

            // Planned mining routes control the tool reference. The docking connector can be
            // several metres away from that reference, even exactly on a planned waypoint.
            double right = checkpoint.Get("state", "TOFFR").ToDouble(double.NaN);
            double up = checkpoint.Get("state", "TOFFU").ToDouble(double.NaN);
            double forward = checkpoint.Get("state", "TOFFF").ToDouble(double.NaN);
            var matrix = remote.WorldMatrix;
            point = remote.GetPosition() + matrix.Right * right + matrix.Up * up + matrix.Forward * forward;
            int docking = checkpoint.Get("state","dockingState").ToInt32(-1);
            if (minerField == "trafficLead" && radius == 0 && (docking != 0 || checkpoint.Get("state","autoServiceState").ToInt32(-1) == 2)
                && checkpoint.Get("Module","scopedReturn").ToString("").Length == 0)
            {
                var port = FullResetBlock<Sandbox.ModAPI.Ingame.IMyShipConnector>(
                    checkpoint.Get("state","minerDockConnectorId").ToInt64(0),grid,minerNames.Mi("Connector"));
                if (port == null) return false;
                point = port.GetPosition();
            }
            var hull = remote.CubeGrid.WorldVolume;
            return point.IsValid() && (radius == 0 || Vector3D.Distance(point, hull.Center) + hull.Radius + 5 <= radius);
        }

        private bool PilotScopeMatches(MyIni checkpoint)
        {
            string published = checkpoint.Get("Module","scopedReturn").ToString("");
            if (published.Length == 0) return true;
            var parts = published.Split('|');
            return parts.Length == 4 && parts[0]+"|"+parts[1]+"|"+parts[3] == scopedReturnWire;
        }

        private static string FormatTrafficPoint(Vector3D point)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return point.X.ToString("R",culture) + ":" + point.Y.ToString("R",culture) + ":" + point.Z.ToString("R",culture);
        }

        private bool TryTrafficBraking(IMyRemote remote, MyIni checkpoint, List<Vector3D> route, out double acceleration)
        {
            acceleration = 0;
            double thrustUse = checkpoint.Get("state", "pointToPointThrustUsePercent").ToDouble(-1);
            double accelerationLimit = checkpoint.Get("state", "pointToPointAccelerationLimit").ToDouble(-1);
            if (!(thrustUse >= 1 && thrustUse <= 100) || !(accelerationLimit > 0)) return false;
            var gridEntity = remote.CubeGrid as VRage.Game.ModAPI.IMyCubeGrid;
            var terminal = gridEntity == null ? null : MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(gridEntity);
            if (terminal == null) return false;
            setupBlocks.Clear();
            terminal.GetBlocksOfType(setupBlocks, block => !block.Closed && block.CubeGrid == gridEntity && block is IMyThrust);
            double mass = FlightMass.ForMotion(remote.CalculateShipMass());
            if (!(mass > 0)) return false;
            var axes = new[] { remote.WorldMatrix.Right, remote.WorldMatrix.Up, remote.WorldMatrix.Forward };
            var positive = new double[3];
            var negative = new double[3];
            foreach (IMyTerminalBlock block in setupBlocks)
            {
                var thrust = (IMyThrust)block;
                if (!thrust.IsWorking) continue;
                for (int axis = 0; axis < 3; axis++)
                {
                    double alignment = Vector3D.Dot(axes[axis],thrust.WorldMatrix.Backward);
                    if (Math.Abs(alignment) < .999) continue;
                    (alignment > 0 ? positive : negative)[axis] += thrust.MaxEffectiveThrust * thrustUse / (100 * mass);
                }
            }
            return ScopedReturnBraking.TryAcceleration(route, remote.GetShipVelocities().LinearVelocity, axes,
                positive, negative, remote.GetTotalGravity(), accelerationLimit, out acceleration);
        }

    }
}
