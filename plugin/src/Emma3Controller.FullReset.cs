using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;
using IMyProgrammableBlock = Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
using IMyRemoteControl = Sandbox.ModAPI.Ingame.IMyRemoteControl;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private void PublishFullResetProof(BridgeDocument bridge)
        {
            string request = bridge.Get("fullResetProof");
            if (request.Length == 0) return;
            long time;
            long now = DateTime.UtcNow.Ticks;
            long expires;
            if (!long.TryParse(bridge.Get("fullResetProofExpiresUtc"), out expires) || expires <= now)
            {
                bridge.RemovePrefix("fullResetProof");
                bridge.Remove("fullResetEndpoints");
                return;
            }
            if (bridge.Get("fullResetProofAck") == request && long.TryParse(bridge.Get("fullResetProofTime"), out time)
                && time <= now && now - time < TimeSpan.TicksPerSecond) return;

            if (!VerifyFullResetEndpoints(bridge, bridge.Get("fullResetEndpoints")))
            {
                bridge.Remove("fullResetProofAck");
                bridge.Remove("fullResetProofTime");
                return;
            }
            bridge.Set("fullResetProofAck", request);
            bridge.Set("fullResetProofTime", now);
        }

        private bool VerifyFullResetEndpoints(BridgeDocument bridge, string raw)
        {
            if (raw.Length > 1024 || blocks.CarrierConnector == null || blocks.CarrierRemote == null
                || MyAPIGateway.Session?.Player == null || FullResetServiceBusy(bridge)) return false;
            var carrierMotion = blocks.CarrierRemote.GetShipVelocities();
            if (!(carrierMotion.LinearVelocity.LengthSquared() <= 0.01 && carrierMotion.AngularVelocity.LengthSquared() <= 0.0001)) return false;
            var dock = blocks.CarrierConnector.WorldMatrix;
            Vector3D gate = FleetDockGeometry.OuterPoint(dock.Translation, dock.Forward, dock.Up, 1, settings.MinerRouteStartExtra);
            string[] endpoints = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (endpoints.Length > 4) return false;
            var grids = new HashSet<long>();
            foreach (string endpoint in endpoints)
            {
                var fields = endpoint.Split(',');
                long grid, commanderId, pilotId, remoteId, portId;
                if (fields.Length != 6 || !long.TryParse(fields[1], out grid) || !grids.Add(grid)
                    || grid == blocks.ControlledGrid.EntityId || !long.TryParse(fields[2], out commanderId)
                    || !long.TryParse(fields[3], out pilotId) || !long.TryParse(fields[4], out remoteId)
                    || !long.TryParse(fields[5], out portId)) return false;
                var commander = VerifiedMinerCommander(commanderId, grid, out var minerNames);
                if (commander == null) return false;
                var pilot = FullResetBlock<IMyProgrammableBlock>(pilotId, grid, minerNames.Mi("Prog. Block (Pilot)"));
                var remote = FullResetBlock<IMyRemoteControl>(remoteId, grid, minerNames.Mi("Remote Control"));
                var port = FullResetBlock<IMyShipConnector>(portId, grid, minerNames.Mi("Connector"));
                if (commander == null || pilot == null || remote == null || port == null
                    || !commander.IsWorking || !pilot.IsWorking || !remote.IsWorking
                    || !(Vector3D.DistanceSquared(port.GetPosition(), gate) <= 250000)) return false;
                if (port.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected
                    && (port.OtherConnector == null || port.OtherConnector.EntityId != blocks.CarrierConnector.EntityId)) return false;
                var motion = remote.GetShipVelocities();
                if (!(motion.LinearVelocity.LengthSquared() <= 0.01 && motion.AngularVelocity.LengthSquared() <= 0.0001)) return false;
            }
            return true;
        }

        private static bool FullResetServiceBusy(BridgeDocument bridge)
        {
            return bridge.GetBool("homeRunActive") || bridge.GetBool("homeHandoff")
                || bridge.Get("stationTransferTicket").Length != 0
                || bridge.Get("setupApplyState") == "installing"
                || bridge.GetInt("setupApplyResponse") > 0 && bridge.Get("setupApplyState") == "compiled"
                    && bridge.GetInt("setupRegisterComplete") != bridge.GetInt("setupApplyResponse");
        }

        private Sandbox.ModAPI.IMyProgrammableBlock VerifiedMinerCommander(long id, long grid, out ShipNames minerNames)
        {
            var commander = FullResetBlock<Sandbox.ModAPI.IMyProgrammableBlock>(id, grid, null);
            minerNames = MinerEndpointNames.Read(blocks.Names, commander);
            return minerNames != null ? commander : null;
        }

        private static T FullResetBlock<T>(long id, long grid, string name) where T : class
        {
            IMyEntity entity;
            if (id <= 0 || !MyAPIGateway.Entities.TryGetEntityById(id, out entity)
                || !(entity is IMyTerminalBlock block) || block.Closed || block.MarkedForClose
                || block.CubeGrid.EntityId != grid || name != null && block.CustomName != name
                || !block.HasPlayerAccess(MyAPIGateway.Session.Player.IdentityId)) return null;
            return block as T;
        }

        private void ClearFullResetClientState(BridgeDocument bridge)
        {
            var keys = new List<string>();
            foreach (var item in bridge.Entries)
            {
                string key = item.Key;
                if (key.StartsWith("home", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith("station", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith("setup", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith("fullResetProof", StringComparison.OrdinalIgnoreCase)
                    || key == "fullResetEndpoints" || key == "fleetCount" || key == "minerDimensions")
                    keys.Add(key);
            }
            foreach (string key in keys) bridge.Remove(key);
            if (blocks.OreTimer != null) blocks.OreTimer.CustomData = "";
            lastCompletedEntity = 0;
        }
    }
}
