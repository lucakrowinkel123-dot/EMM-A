using System;
using System.Globalization;
using System.IO;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using IMyProgram = Sandbox.ModAPI.IMyProgrammableBlock;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private void PumpSetupRegistration(BridgeDocument bridge)
        {
            int request = bridge.GetInt("setupApplyResponse");
            if (request <= 0 || bridge.GetInt("setupApplyRequest") != request || bridge.GetInt("setupCheckResponse") != request
                || bridge.Get("setupApplyState") != "compiled" || bridge.GetInt("setupRegisterComplete") == request) return;
            if (!blocks.IsCarrierOccupied || bridge.GetBool("autonomousMining") || !bridge.GetBool("allowMovement")
                || blocks.CarrierConnector == null || blocks.CarrierRemote == null
                || blocks.CarrierRemote.GetShipVelocities().LinearVelocity.LengthSquared() > 0.01
                || blocks.CarrierRemote.GetShipVelocities().AngularVelocity.LengthSquared() > 0.0001)
            { SetupRegistrationStatus(bridge, "held", "Stay seated with AM off, movement allowed and the Carrier stationary."); return; }

            var player = MyAPIGateway.Session?.Player;
            if (player == null || MySession.Static?.IsUserScripter(player.SteamUserId) != true
                || MyAPIGateway.Multiplayer?.IsServer != true && MyAPIGateway.Multiplayer?.MultiplayerActive == true
                || !(blocks.CarrierPb is IMyProgram carrier) || carrier.OwnerId != player.IdentityId)
            { SetupRegistrationStatus(bridge, "held", "Setup registration requires the owner on the authoritative host."); return; }
            int plannedCount = 1;
            int actualCount = bridge.GetInt("fleetCount", -1);
            if (actualCount < 0 || actualCount > plannedCount)
            { SetupRegistrationStatus(bridge, "held", "The live roster differs from the setup plan."); return; }
            var roster = new long[actualCount];
            var stored = new bool[actualCount];
            var planned = new long[plannedCount];
            var grids = new long[plannedCount];
            blocks.GetCarrierBlocks(setupBlocks);
            for (int i = 0; i < plannedCount; i++)
            {
                string[] fields = bridge.Get("setupMiner" + i).Split('|');
                if (fields.Length != 3 || !long.TryParse(fields[0], out planned[i]) || !long.TryParse(fields[1], out grids[i])
                    || grids[i] <= 0 || Array.IndexOf(grids, grids[i]) != i)
                { SetupRegistrationStatus(bridge, "held", "The setup Miner list is invalid."); return; }
                if (i < actualCount)
                {
                    long.TryParse(bridge.Get("fleetCommander" + i), out roster[i]);
                    if (bridge.GetBool("fleetStored" + i))
                        stored[i] = SetupBayCount(i, 1);
                }
            }
            if (!SetupRegistration.TryNext(planned, roster, stored, out int next))
            { SetupRegistrationStatus(bridge, "held", "Unexpected Miner identity or bay occupancy in the live roster."); return; }
            if (next == plannedCount)
            {
                bridge.Set("setupRegisterComplete", request);
                SetupRegistrationStatus(bridge, "complete", "All selected Miners are registered and verified stored.");
                return;
            }
            string label = blocks.Names.Carrier + "-Mi " + (char)('A' + next);
            if (next < actualCount)
            {
                SetupRegistrationStatus(bridge, "waiting", "Waiting for " + label + " to finish docking and storage.");
                return;
            }
            if (!SetupBayCount(next, 0) || blocks.CarrierConnector.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected)
            { SetupRegistrationStatus(bridge, "held", "The next bay and service connector must be empty."); return; }
            int retry = Math.Max(0, bridge.GetInt("setupRegisterRetry"));
            string intent = request + "/" + planned[next] + "/" + retry;
            if (bridge.Get("setupRegisterIntent") == intent)
            {
                bool overdue = long.TryParse(bridge.Get("setupRegisterIssuedUtc"), out long issued)
                    && DateTime.UtcNow.Ticks - issued > TimeSpan.FromMinutes(2).Ticks;
                SetupRegistrationStatus(bridge, overdue ? "held" : "waiting", overdue
                    ? label + " did not register. Check its RegisterStatus and increment setupRegisterRetry to retry."
                    : "Waiting for " + label + " to register.");
                return;
            }
            var parked = FindSetupMiners().Find(pair => pair.Item2.EntityId == planned[next] && pair.Item2.CubeGrid.EntityId == grids[next]);
            if (parked == null || parked.Item1 > FleetDockGeometry.Gate * FleetDockGeometry.Gate)
            { SetupRegistrationStatus(bridge, "held", "Place " + label + " inside the 50 m registration range."); return; }
            if (!(parked.Item2 is IMyProgram miner) || miner.OwnerId != player.IdentityId || !miner.IsWorking
                || miner.HasCompileErrors || miner.IsRunning || setupPackage != null
                && miner.ProgramData != setupPackage["MinerCommander"])
            { SetupRegistrationStatus(bridge, "held", label + " Commander is unavailable."); return; }
            if (setupPackage == null)
            {
                try { setupPackage = SetupProgramPackage.Read(Path.Combine(userDataPath, "Storage", "EMMA3", "public-b", "setup-package")); }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is InvalidDataException
                    || failure is System.Runtime.Serialization.SerializationException || failure is System.Xml.XmlException || failure is System.Text.DecoderFallbackException)
                { SetupRegistrationStatus(bridge, "held", "The original setup package is unavailable."); return; }
            }
            if (setupPackage.Fingerprint != bridge.Get("setupApplyPackage") || miner.ProgramData != setupPackage["MinerCommander"]
                || carrier.ProgramData != setupPackage["CarrierCommander"])
            { SetupRegistrationStatus(bridge, "held", "The installed scripts differ from the original setup package."); return; }

            bridge.Set("setupRegisterIntent", intent);
            bridge.Set("setupRegisterIssuedUtc", DateTime.UtcNow.Ticks);
            SetupRegistrationStatus(bridge, "waiting", "Requested registration for " + label + ".");
            blocks.BridgeTimer.CustomData = bridge.Serialize();
            if (!miner.TryRun("RegisterTo " + carrier.EntityId.ToString(CultureInfo.InvariantCulture)))
                SetupRegistrationStatus(bridge, "held", label + " Commander did not accept the setup command.");
        }

        private bool SetupBayCount(int index, int count)
        {
            string name = blocks.Names.Ca("Hangar - " + (char)('A' + index));
            var hangar = FindSetupBlock<IMyTerminalBlock>(setupBlocks, blocks.ControlledGrid, name);
            var ini = new MyIni();
            return hangar != null && ini.TryParse(hangar.CustomData ?? "")
                && ini.Get("HangarManagerInventory", "Status").ToString() == "Ready"
                && ini.Get("HangarManagerInventory", "Revision").ToString().Length != 0
                && ini.Get("HangarManagerInventory", "Count").ToInt32(-1) == count;
        }

        private static void SetupRegistrationStatus(BridgeDocument bridge, string state, string message)
        {
            bridge.Set("setupRegisterState", state);
            bridge.Set("setupRegisterMessage", message);
        }
    }
}
