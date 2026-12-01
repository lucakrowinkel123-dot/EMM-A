using System;
using System.Collections.Generic;
using System.IO;
using VRage.FileSystem;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Interfaces;
using VRage.Game.ModAPI.Ingame.Utilities;
using IMyShipController = Sandbox.ModAPI.Ingame.IMyShipController;

namespace EMMA3.Client
{
    internal sealed class StartupNaming
    {
        private IMyUtilities utilities;
        private StartupGroups startupGroups;

        internal void Listen(bool active)
        {
            var next = active ? MyAPIGateway.Utilities : null;
            if (ReferenceEquals(next, utilities))
            {
                if (startupGroups != null)
                {
                    string update = startupGroups.Pump();
                    if (!startupGroups.Active) startupGroups = null;
                    if (update != null) utilities?.ShowMessage("EMM-A", update);
                }
                return;
            }
            startupGroups = null;
            if (utilities != null) utilities.MessageEntered -= OnMessageEntered;
            utilities = next;
            if (utilities != null) utilities.MessageEntered += OnMessageEntered;
        }

        private void OnMessageEntered(string message, ref bool sendToOthers)
        {
            if (StartupGroups.IsCommand(message))
            {
                sendToOthers = false;
                if (startupGroups == null) startupGroups = new StartupGroups();
                utilities.ShowMessage("EMM-A", startupGroups.Start());
                if (!startupGroups.Active) startupGroups = null;
                return;
            }
            const string rename = "/emma rename-fleet";
            if (message.Trim().StartsWith(rename + " ", StringComparison.OrdinalIgnoreCase))
            {
                sendToOthers = false;
                try { utilities.ShowMessage("EMM-A", SetupPackage("rename:" + message.Trim().Substring(rename.Length).Trim(), 0)); }
                catch (Exception problem) { utilities.ShowMessage("EMM-A", problem.GetBaseException().Message); }
                return;
            }
            bool naming = SetupNamingPlan.TryReadCommand(message, out bool miner, out string carrier);
            string action = "";
            int count = 0;
            if (!naming && !SetupPackageCommand.TryRead(message, out action, out count)) return;
            sendToOthers = false;
            try
            {
                if (naming)
                {
                    Configure(carrier, miner);
                    utilities.ShowMessage("EMM-A", (miner ? carrier + "-Mi" : carrier) + " is named and ready for script setup.");
                }
                else utilities.ShowMessage("EMM-A", SetupPackage(action, count));
            }
            catch (Exception problem)
            {
                utilities.ShowMessage("EMM-A", problem.GetBaseException().Message);
            }
        }

        private static IMyCubeGrid GetStationarySetupGrid(out long playerId)
        {
            var session = MyAPIGateway.Session;
            var player = session?.Player;
            if (player == null || MyAPIGateway.Multiplayer?.MultiplayerActive == true && MyAPIGateway.Multiplayer.IsServer != true)
                throw new InvalidOperationException("Run setup from the authoritative game host.");
            if (MySession.Static?.IsUserScripter(player.SteamUserId) != true)
                throw new InvalidOperationException("Script editing permission is required for setup.");
            var controlled = session.ControlledObject as IMyControllableEntity;
            var seat = controlled?.Entity as IMyShipController;
            if (!(seat?.CubeGrid is IMyCubeGrid grid) || grid.Closed || grid.MarkedForClose)
                throw new InvalidOperationException("Sit in the ship you want to configure.");
            var velocity = seat.GetShipVelocities();
            if (velocity.LinearVelocity.LengthSquared() > 0.01 || velocity.AngularVelocity.LengthSquared() > 0.0001)
                throw new InvalidOperationException("Stop the ship before setup.");
            playerId = player.IdentityId;
            return grid;
        }

        private static string UpdateStation(IMyCubeGrid grid, long owner)
        {
            if (!grid.IsStatic) return "Sit in a control seat on the static station grid.";
            var programs = new List<Sandbox.ModAPI.IMyProgrammableBlock>();
            var terminal = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(grid);
            terminal.GetBlocksOfType(programs, pb =>
            {
                var config = new MyIni();
                return !pb.Closed && pb.CubeGrid == grid && config.TryParse(pb.CustomData ?? "")
                    && config.Get("Station", "Name").ToString("") == grid.CustomName && !string.IsNullOrWhiteSpace(grid.CustomName);
            });
            if (programs.Count != 1) return "Expected one Station Ledger with [Station] Name matching this station grid.";
            var ledger = programs[0];
            string original = ledger.ProgramData;
            if (ledger.OwnerId != owner || !ledger.HasPlayerAccess(owner) || !ledger.IsWorking || ledger.IsRunning
                || ledger.HasCompileErrors || original == null || !original.Contains("class StationAccounting")
                || !original.Contains("ReadTransferJournals") || !original.Contains("SaveStation()"))
                return "Expected an idle, working Station Ledger owned by the player.";
            string root = Path.Combine(MyFileSystem.UserDataPath, "Storage", "EMMA3");
            string expected = SetupProgramPackage.ReadStation(Path.Combine(root, "public-b", "station-package"));
            if (original == expected) return "Station Ledger is already current on " + grid.CustomName + ".";
            // A game save invokes the current program's Save method, including on a new ledger.
            var native = ledger as Sandbox.Game.Entities.Blocks.MyProgrammableBlock;
            if (native == null) return "Cannot checkpoint this Station Ledger.";
            native.GetObjectBuilderCubeBlock();
            string storage = ledger.StorageData, data = ledger.CustomData;
            var checkpoint = new MyIni();
            if (string.IsNullOrEmpty(storage) || !checkpoint.TryParse(storage) || checkpoint.Get("StationLedger", "version").ToInt32() != 1)
                return "The Station Ledger has no valid version 1 checkpoint.";
            foreach (char berth in "ABCDE")
                if (checkpoint.ContainsSection("StationJournal" + berth)) return "Finish the active transfer at berth " + berth + " before updating.";
            string backup = Path.Combine(root, "station-backups", grid.EntityId + "-" + ledger.EntityId + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup, "program.txt"), original);
            File.WriteAllText(Path.Combine(backup, "storage.txt"), storage);
            File.WriteAllText(Path.Combine(backup, "custom-data.txt"), data);
            try
            {
                ledger.ProgramData = expected;
                if (ledger.HasCompileErrors || ledger.ProgramData != expected || ledger.StorageData != storage || ledger.CustomData != data)
                    throw new InvalidDataException("Station program or checkpoint verification failed.");
            }
            catch
            {
                ledger.CustomData = data;
                ledger.ProgramData = original;
                if (ledger.HasCompileErrors || ledger.StorageData != storage || ledger.CustomData != data || ledger.ProgramData != original)
                    throw new InvalidDataException("Station rollback needs attention. Original program and checkpoint saved in " + backup);
                throw new InvalidDataException("Station update failed. Restored the previous program and verified its checkpoint.");
            }
            return "Updated Station Ledger on " + grid.CustomName + " and verified its checkpoint.";
        }

        private static string SetupPackage(string action, int count)
        {
            if (count < 0) return "Use /emma setup-check with a Miner count of 1.";
            var grid = GetStationarySetupGrid(out long playerId);
            if (action == "update-station") return UpdateStation(grid, playerId);
            if (!BlockContext.TryReadCarrierName(grid, out string carrier))
                return "Name the Carrier from its cockpit with /emma setup <name>.";
            var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
            var matches = new List<IMyTerminalBlock>();
            terminal?.GetBlocksOfType(matches, block => !block.Closed && block.CubeGrid == grid
                && block is SpaceEngineers.Game.ModAPI.Ingame.IMyTimerBlock && block.CustomName == carrier + " Plugin Bridge");
            if (matches.Count != 1 || matches[0].OwnerId != playerId || !matches[0].HasPlayerAccess(playerId))
                return "Setup requires one owned Plugin Bridge timer on the Carrier grid.";
            var timer = matches[0];
            var ini = new MyIni();
            if (!ini.TryParse(timer.CustomData ?? "")) return "The Plugin Bridge data is invalid.";
            const string section = "EMMA3";
            if (action.StartsWith("rename:", StringComparison.Ordinal))
            {
                string name = action.Substring(7);
                if (name.Equals("status", StringComparison.OrdinalIgnoreCase)) return ini.Get(section, "setupRenameMessage").ToString("No rename requested.");
                if (name.Equals("cancel", StringComparison.OrdinalIgnoreCase))
                {
                    ini.Delete(section, "setupRenameRequest");
                    ini.Delete(section, "setupRenameConfirm");
                    ini.Set(section, "setupRenameMessage", "Rename cancelled."); timer.CustomData = ini.ToString(); return "Rename cancelled.";
                }
                if (ini.Get(section, "autonomousMining").ToBoolean() || ini.Get(section, "homeRunActive").ToBoolean()
                    || ini.Get(section, "destinationClaim").ToString("") != "") return "Stop AM, finish hauling and release the current destination claim.";
                if (name.Equals("confirm", StringComparison.OrdinalIgnoreCase))
                {
                    long nonce = ini.Get(section, "setupRenameRequest").ToInt64(0);
                    if (nonce <= 0 || ini.Get(section, "setupRenamePrepared").ToInt64(0) != nonce) return "Wait for the rename preflight.";
                    ini.Set(section, "setupRenameConfirm", nonce);
                }
                else
                {
                    if (name.Length == 0 || name.Length > 93 || name.IndexOfAny(new[] {'|','[',']','='}) >= 0) return "Enter a valid Carrier name.";
                    ini.Set(section, "setupRenameRequest", DateTime.UtcNow.Ticks);
                    ini.Set(section, "setupRenameName", name);
                    ini.Set(section, "setupRenameMessage", "Checking recovered fleet for rename.");
                }
                timer.CustomData = ini.ToString();
                return "Fleet rename requested. Run /emma rename-fleet status.";
            }
            if (action.StartsWith("update-", StringComparison.Ordinal))
            {
                string upgradeResult = StoredUpgradeCommand(ini, action);
                string updated = ini.ToString();
                if (timer.CustomData != updated) timer.CustomData = updated;
                return upgradeResult;
            }
            int check = ini.Get(section, "setupCheckRequest").ToInt32(0);
            int receipt = ini.Get(section, "setupCheckResponse").ToInt32(0);
            string result = ini.Get(section, "setupCheckState").ToString("");
            string install = ini.Get(section, "setupApplyState").ToString("");
            int apply = ini.Get(section, "setupApplyRequest").ToInt32(0);
            if (action == "status")
            {
                string preflight = check != receipt ? "Preflight pending." : ini.Get(section, "setupCheckMessage").ToString("No preflight requested.");
                string installMessage = ini.Get(section, "setupApplyMessage").ToString("");
                string register = ini.Get(section, "setupRegisterMessage").ToString("");
                return string.Join(" ", new[] { preflight, installMessage, register }).Trim();
            }
            if (ini.Get(section, "autonomousMining").ToBoolean(false) || ini.Get(section, "fleetCount").ToInt32(0) > 0)
                return "Fresh setup requires AM off and an empty fleet roster.";
            if (install == "installing" || apply > ini.Get(section, "setupApplyResponse").ToInt32(0))
                return "Script setup is in progress. Run /emma setup-status.";
            if (action == "check")
            {
                int next = SetupPackageCommand.NextCheck(check, receipt);
                if (next == 0) return "Setup request sequence exhausted.";
                if (count != 0) ini.Set(section, "minerUseCount", count);
                ini.Set(section, "setupCheckRequest", next);
                timer.CustomData = ini.ToString();
                return "Preflight requested. Run /emma setup-status for the result.";
            }
            if (!SetupPackageCommand.ReadyToApply(check, receipt, result, apply))
                return "Run /emma setup-check and wait for a successful preflight first.";
            ini.Set(section, "setupApplyRequest", check);
            timer.CustomData = ini.ToString();
            return "Script installation requested. Run /emma setup-status for the result.";
        }

        private static string StoredUpgradeCommand(MyIni ini, string action)
        {
            const string section = "EMMA3";
            string mode = ini.Get(section, "setupUpgradeMode").ToString("");
            string hold = ini.Get(section, "setupUpgradeHold").ToString("");
            if (action == "update-status") return hold.Length > 0 ? hold : ini.Get(section, "setupUpgradeMessage").ToString("No stored-fleet upgrade requested.");
            if (ini.Get(section, "autonomousMining").ToBoolean() || ini.Get(section, "homeRunActive").ToBoolean()
                || ini.Get(section, "homeHandoff").ToBoolean()) return "Stop AM and finish the station trip first.";
            if (action == "update-resume")
            {
                if ((mode != "inspect" && mode != "apply") || hold.Length == 0) return "No held upgrade to resume.";
                ini.Delete(section, "setupUpgradeHold");
                ini.Set(section, "setupUpgradeDeadline", DateTime.UtcNow.Ticks + 10 * TimeSpan.TicksPerMinute);
                return "Upgrade will revalidate the interrupted step.";
            }
            if (mode == "inspect" || mode == "apply") return "Use /emma update-status for the active upgrade.";
            if (action == "update-apply" && mode != "ready") return "Run /emma update-check and wait for preflight to pass.";
            int request = SetupPackageCommand.NextCheck(ini.Get(section, "setupUpgradeRequest").ToInt32(0), ini.Get(section, "setupUpgradeNativeAck").ToInt32(0));
            if (request == 0) return "Upgrade request sequence exhausted.";
            if (action == "update-check")
            {
                ini.Delete(section, "setupUpgradeRoster");
                ini.Delete(section, "setupUpgradePackage");
            }
            foreach (string key in new[] { "setupUpgradeMiner", "setupUpgradeStep", "setupUpgradeHold", "setupUpgradePinnedGrid", "setupUpgradePinnedPair" })
                ini.Delete(section, key);
            ini.Set(section, "setupUpgradeMode", action == "update-check" ? "inspect" : "apply");
            ini.Set(section, "setupUpgradeRequest", request);
            ini.Set(section, "setupUpgradeCursor", 0);
            ini.Set(section, "setupUpgradeProgram", 0);
            ini.Set(section, "setupUpgradeDeadline", DateTime.UtcNow.Ticks + 10 * TimeSpan.TicksPerMinute);
            ini.Set(section, "setupUpgradeMessage", "Waiting for Fleet to confirm safe maintenance scope.");
            return "Stored fleet upgrade requested. Run /emma update-status.";
        }

        private static void Configure(string carrier, bool miner)
        {
            var grid = GetStationarySetupGrid(out long playerId);
            var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
            if (terminal == null) throw new InvalidOperationException("The local ship's blocks are unavailable.");
            var blocks = new List<IMyTerminalBlock>();
            terminal.GetBlocks(blocks);
            blocks.RemoveAll(block => block.CubeGrid != grid || block.Closed);
            var names = new string[blocks.Count];
            var programs = new bool[blocks.Count];
            int commanderIndex = -1;
            for (int i = 0; i < blocks.Count; i++)
            {
                names[i] = blocks[i].CustomName;
                programs[i] = blocks[i] is IMyProgrammableBlock;
                if (!programs[i] || !names[i].EndsWith(SetupNamingPlan.CommanderSuffix, StringComparison.Ordinal)) continue;
                if (commanderIndex >= 0) throw new InvalidOperationException("Setup requires one Commander on this grid.");
                commanderIndex = i;
            }
            if (commanderIndex < 0) throw new InvalidOperationException("Setup could not find a Commander on this grid.");
            var commander = blocks[commanderIndex];
            string custom = commander.CustomData;
            var plan = SetupNamingPlan.Create(names, programs, commanderIndex, custom, carrier, miner);
            string prefix = names[commanderIndex].Substring(0, names[commanderIndex].Length - SetupNamingPlan.CommanderSuffix.Length) + " ";
            for (int i = 0; i < blocks.Count; i++)
            {
                bool configuredProgram = programs[i] && names[i].StartsWith(prefix, StringComparison.Ordinal);
                if (!configuredProgram && names[i] == plan.Names[i]) continue;
                var block = blocks[i];
                if (block.OwnerId != playerId || !block.HasPlayerAccess(playerId))
                    throw new InvalidOperationException("Setup requires ownership of " + names[i] + ".");
                if (configuredProgram && block is IMyProgrammableBlock program && (program.IsRunning
                    || !string.IsNullOrWhiteSpace(program.ProgramData) || !string.IsNullOrWhiteSpace(program.StorageData)))
                    throw new InvalidOperationException(names[i] + " needs the existing-fleet update procedure.");
            }

            var renamed = new List<int>();
            try
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (names[i] == plan.Names[i]) continue;
                    renamed.Add(i);
                    blocks[i].CustomName = plan.Names[i];
                }
                if (custom != plan.Data) commander.CustomData = plan.Data;
            }
            catch
            {
                commander.CustomData = custom;
                foreach (int i in renamed) blocks[i].CustomName = names[i];
                throw;
            }
        }
    }
}
