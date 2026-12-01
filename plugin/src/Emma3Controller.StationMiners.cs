using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;
using VRageMath;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private long nextStationMinerProof;
        private string lastStationMinerRequest = "";

        private void PublishStationMinerClearance(BridgeDocument bridge)
        {
            string request = bridge.Get("homeMinerServiceRequest");
            if (request.Length == 0 || !bridge.GetBool("homeRunActive")
                || bridge.Get("homeRunState") != "Servicing Miners" || blocks.CarrierConnector == null) return;
            if (lastStationMinerRequest == request && frame < nextStationMinerProof) return;
            lastStationMinerRequest = request;
            nextStationMinerProof = frame + 60;
            bridge.Remove("homeMinerServiceProof");
            string[] fields = request.Split('|');
            if (fields.Length != 3 || fields[0] != bridge.Get("homeRunSerial")) return;
            int bay = -1;
            long minerGrid = 0;
            for (int i = 0; i < bridge.GetInt("fleetCount") && i < 4; i++)
                if (bridge.Get("fleetId" + i) == fields[2])
                {
                    bay = bridge.GetInt("fleetHomeBay" + i, -1);
                    long.TryParse(bridge.Get("fleetGrid" + i), out minerGrid);
                }
            if (bay < 0 || bay > 3) return;
            blocks.GetCarrierBlocks(stationBlocks);
            var stationPort = FindSetupBlock<IMyShipConnector>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("Station Connector"));
            var hangar = FindSetupBlock<IMyTerminalBlock>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("Hangar - " + (char)('A' + bay)));
            var other = stationPort?.OtherConnector;
            if (hangar == null || stationPort?.Status != Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected || other == null
                || other.CubeGrid.CustomName != bridge.Get("homeStationName") || other.CustomName != bridge.Get("homeStationConnector")) return;

            var dock = blocks.CarrierConnector.WorldMatrix;
            Vector3D inner = dock.Translation + dock.Forward * 8;
            Vector3D outer = FleetDockGeometry.OuterPoint(dock.Translation, dock.Forward, dock.Up, 1, settings.MinerRouteStartExtra);
            Vector3D bayCenter = hangar.GetPosition();
            var sphere = new BoundingSphereD(outer, 600 + Vector3D.Distance(bayCenter, outer));
            var entities = new List<MyEntity>();
            MyGamePruningStructure.GetAllEntitiesInSphere(ref sphere, entities);
            // Reserve the entire transfer envelope around the service connector and exposed bay.
            foreach (var entity in entities)
            {
                if (!(entity is IMyCubeGrid grid) || grid.Closed || grid.EntityId == minerGrid || grid == blocks.ControlledGrid) continue;
                BoundingBoxD box = entity.PositionComp.WorldAABB;
                box.Inflate(45);
                if (GeometrySafety.SegmentIntersectsBox(inner, outer, box) || GeometrySafety.SegmentIntersectsBox(inner, bayCenter, box)
                    || GeometrySafety.SegmentIntersectsBox(outer, bayCenter, box))
                {
                    bridge.Set("homeMinerServiceError", request + "|Clear the station Miner approach around the service connector and selected bay.");
                    return;
                }
            }
            bridge.Remove("homeMinerServiceError");
            bridge.Set("homeMinerServiceProof", request + "|" + stationPort.EntityId + "|" + other.EntityId);
            bridge.Set("homeMinerServiceCheckedUtc", DateTime.UtcNow.Ticks);
        }
    }
}
