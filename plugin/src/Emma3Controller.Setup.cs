using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRageMath;
using IMyProgrammableBlock = Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
using IMyRemoteControl = Sandbox.ModAPI.Ingame.IMyRemoteControl;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private readonly List<IMyTerminalBlock> setupBlocks = new List<IMyTerminalBlock>();

        private void PublishSetupPreflight(BridgeDocument bridge)
        {
            int request = bridge.GetInt("setupCheckRequest");
            if (request <= 0 || request == bridge.GetInt("setupCheckResponse")) return;
            bridge.Set("setupCheckResponse", request);
            bridge.RemovePrefix("setupMiner");
            string hold = CheckSetupCarrier(bridge);
            if (hold == null)
            {
                int count = 1;
                var candidates = FindSetupMiners();
                if (candidates.Count < count)
                    hold = "Expected " + count + " parked compatible Miners near Dock Pose 2; found " + candidates.Count;
                else for (int i = 0; i < count; i++)
                {
                    var miner = candidates[i].Item2;
                    bridge.Set("setupMiner" + i, miner.EntityId.ToString(CultureInfo.InvariantCulture)
                        + "|" + miner.CubeGrid.EntityId.ToString(CultureInfo.InvariantCulture)
                        + "|" + blocks.Names.Carrier + "-Mi " + (char)('A' + i));
                }
            }
            bridge.Set("setupCheckState", hold == null ? "ready" : "held");
            bridge.Set("setupCheckMessage", hold ?? "Parked Miner order and empty bay assignments verified");
        }

        private string CheckSetupCarrier(BridgeDocument bridge)
        {
            if (!blocks.IsCarrierOccupied) return "Sit in the Carrier control seat";
            if (bridge.GetBool("autonomousMining") || bridge.GetInt("fleetCount") != 0)
                return "Initial setup requires AM off and an empty roster";
            if (blocks.CarrierRemote.GetShipVelocities().LinearVelocity.LengthSquared() > 0.01
                || blocks.CarrierRemote.GetShipVelocities().AngularVelocity.LengthSquared() > 0.0001)
                return "Stop Carrier movement for setup";
            if (blocks.CarrierConnector == null || blocks.CarrierPilotPb == null || blocks.CarrierLcdPb == null || blocks.CarrierFleetPb == null)
                return "Missing Carrier connector, Pilot, LCD, or Fleet PB";
            blocks.GetCarrierBlocks(setupBlocks);
            int count = 1;
            for (int i = 0; i < count; i++)
            {
                string hangarName = blocks.Names.Ca("Hangar - " + (char)('A' + i));
                IMyTerminalBlock hangar = FindSetupBlock<IMyTerminalBlock>(setupBlocks, blocks.ControlledGrid, hangarName);
                var ini = new MyIni();
                if (hangar == null || !ini.TryParse(hangar.CustomData ?? "")
                    || ini.Get("HangarManagerInventory", "Status").ToString() != "Ready"
                    || ini.Get("HangarManagerInventory", "Revision").ToString().Length == 0
                    || ini.Get("HangarManagerInventory", "Count").ToInt32(-1) != 0)
                    return "Verify " + hangarName + " is empty before setup";
            }
            return null;
        }

        private List<Tuple<double, IMyProgrammableBlock>> FindSetupMiners()
        {
            MatrixD connector = blocks.CarrierConnector.WorldMatrix;
            Vector3D dock2 = FleetDockGeometry.OuterPoint(connector.Translation, connector.Forward, connector.Up, 1, settings.MinerRouteStartExtra);
            var search = new BoundingSphereD(dock2, 500);
            var entities = new List<MyEntity>();
            MyGamePruningStructure.GetAllEntitiesInSphere(ref search, entities);
            var found = new List<Tuple<double, IMyProgrammableBlock>>();
            var seen = new HashSet<long>();
            foreach (MyEntity entity in entities)
            {
                var grid = entity as IMyCubeGrid;
                if (grid == null || grid == blocks.ControlledGrid || grid.Closed || !seen.Add(grid.EntityId)) continue;
                var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
                if (terminal == null) continue;
                setupBlocks.Clear();
                terminal.GetBlocks(setupBlocks);
                IMyProgrammableBlock commander = blocks.FindMinerCommander(setupBlocks, grid);
                var minerNames = MinerEndpointNames.Read(blocks.Names, commander);
                if (minerNames == null || minerNames.Slot.Length != 0 || !(commander is IMyTerminalBlock owner)
                    || !owner.HasPlayerAccess(MyAPIGateway.Session.Player.IdentityId)) continue;
                if (FindSetupBlock<IMyProgrammableBlock>(setupBlocks, grid, minerNames.Mi("Prog. Block (Pilot)")) == null) continue;
                var remote = FindSetupBlock<IMyRemoteControl>(setupBlocks, grid, minerNames.Mi("Remote Control"));
                var port = FindSetupBlock<IMyShipConnector>(setupBlocks, grid, minerNames.Mi("Connector"));
                if (remote == null || port == null || port.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected
                    || remote.GetShipVelocities().LinearVelocity.LengthSquared() > 0.01
                    || remote.GetShipVelocities().AngularVelocity.LengthSquared() > 0.0001) continue;
                double distance = Vector3D.DistanceSquared(port.GetPosition(), dock2);
                if (distance <= 250000) found.Add(Tuple.Create(distance, commander));
            }
            found.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.EntityId.CompareTo(b.Item2.EntityId));
            return found;
        }

        private static T FindSetupBlock<T>(List<IMyTerminalBlock> blocks, IMyCubeGrid grid, string name) where T : class
        {
            T found = null;
            foreach (IMyTerminalBlock block in blocks)
            {
                if (!(block is T typed) || block.CubeGrid != grid || block.CustomName != name || block.Closed) continue;
                if (found != null) return null;
                found = typed;
            }
            return found;
        }
    }
}
