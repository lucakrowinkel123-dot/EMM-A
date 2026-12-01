using System;
using System.IO;
using System.Text;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using IMyProgram = Sandbox.ModAPI.IMyProgrammableBlock;
using IMyRemote = Sandbox.ModAPI.Ingame.IMyRemoteControl;
using IMyPort = Sandbox.ModAPI.Ingame.IMyShipConnector;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private SetupProgramPackage upgradePackage;
        private long upgradePackageRequest;
        private static readonly string[] CarrierUpgradeRoles = { "CarrierPilot", "CarrierLcd", "CarrierCommander", "CarrierFleet" };

        private void PumpStoredFleetUpgrade(BridgeDocument bridge)
        {
            string mode = bridge.Get("setupUpgradeMode");
            if ((mode != "inspect" && mode != "apply") || bridge.Get("setupUpgradeHold") != "") return;
            long now = DateTime.UtcNow.Ticks;
            if (!long.TryParse(bridge.Get("setupUpgradeDeadline"), out long deadline) || deadline < now)
            {
                bridge.Set("setupUpgradeHold", "Upgrade step timed out. Restore the selected ship and use /emma update-resume.");
                return;
            }
            int request = bridge.GetInt("setupUpgradeRequest");
            if (request <= 0 || bridge.GetInt("setupUpgradeNativeAck") != request
                || !long.TryParse(bridge.Get("setupUpgradeNativeTime"), out long observed) || observed > now
                || now - observed > 3 * TimeSpan.TicksPerSecond) return;

            var player = MyAPIGateway.Session?.Player;
            if (player == null || !blocks.IsCarrierOccupied
                || MyAPIGateway.Multiplayer?.MultiplayerActive == true && MyAPIGateway.Multiplayer.IsServer != true
                || MySession.Static?.IsUserScripter(player.SteamUserId) != true) return;
            try
            {
                string observedRoster = bridge.Get("setupUpgradeNativeRoster");
                string status = bridge.Get("setupUpgradeNativeStatus");
                string pinned = bridge.Get("setupUpgradeRoster");
                if (pinned == "")
                {
                    if (status != "stored" || !StoredFleetSequence.TryRoster(observedRoster, out _)) return;
                    pinned = observedRoster;
                    bridge.Set("setupUpgradeRoster", pinned);
                }
                if (pinned != observedRoster || !StoredFleetSequence.TryRoster(pinned, out string[] identities))
                    throw new InvalidDataException("The verified fleet or bay mapping changed during upgrade.");

                if (upgradePackage == null || upgradePackageRequest != request)
                {
                    upgradePackage = SetupProgramPackage.Read(Path.Combine(userDataPath, "Storage", "EMMA3", "public-b", "setup-package"));
                    upgradePackageRequest = request;
                }
                string published = bridge.Get("setupUpgradePackage");
                if (published != "" && published != upgradePackage.Fingerprint)
                    throw new InvalidDataException("Restore the setup package originally selected.");
                bridge.Set("setupUpgradePackage", upgradePackage.Fingerprint);

                bool apply = mode == "apply";
                int cursor = bridge.GetInt("setupUpgradeCursor", -1);
                string operation = StoredFleetSequence.Step(apply, identities.Length, cursor);
                switch (operation)
                {
                    case "done":
                        if (status != "stored") return;
                        bridge.Set("setupUpgradeMode", apply ? "complete" : "ready");
                        bridge.Set("setupUpgradeMessage", apply ? "All Carrier and Miner scripts verified. The fleet is stored."
                            : "Every stored Miner passed preflight. Run /emma update-apply.");
                        return;
                    case "carrier":
                        if (status != "stored") return;
                        var programs = new object[] { blocks.CarrierPilotPb, blocks.CarrierLcdPb, blocks.CarrierPb, blocks.CarrierFleetPb };
                        for (int i = 0; i < cursor; i++) VerifyUpgradeProgram(programs[i], player.IdentityId, CarrierUpgradeRoles[i], true);
                        if (CompileUpgradeProgram(bridge, programs[cursor], player.IdentityId, CarrierUpgradeRoles[cursor], now))
                            AdvanceUpgradeStep(bridge, cursor, now);
                        return;
                    case "miner":
                        UpgradeStoredMiner(bridge, request, player.IdentityId, identities[cursor - (apply ? 4 : 0)], apply, cursor, status, now);
                        return;
                    default:
                        throw new InvalidDataException("Invalid stored fleet upgrade cursor.");
                }
            }
            catch (Exception problem) when (problem is IOException || problem is InvalidDataException || problem is InvalidOperationException
                || problem is UnauthorizedAccessException || problem is DecoderFallbackException || problem is System.Xml.XmlException
                || problem is System.Runtime.Serialization.SerializationException)
            {
                bridge.MergeFrom(BridgeDocument.Parse(blocks.BridgeTimer.CustomData));
                bridge.Set("setupUpgradeHold", problem.Message);
                Emma3Log.Info("Stored fleet upgrade held. " + problem.Message);
            }
        }

        private void UpgradeStoredMiner(BridgeDocument bridge, int request, long player, string identity, bool apply,
            int cursor, string status, long now)
        {
            string selected = bridge.Get("setupUpgradeMiner");
            if (selected == "")
            {
                if (status != "stored" || !bridge.GetBool("allowMovement")) return;
                bridge.Set("setupUpgradeMiner", identity);
                bridge.Set("setupUpgradeStep", "deploy");
                bridge.Set("setupUpgradeMessage", "Deploying " + identity + " for " + (apply ? "update." : "preflight."));
                return;
            }
            if (selected != identity) throw new InvalidDataException("The selected Miner no longer matches the upgrade step.");
            if (bridge.Get("setupUpgradeNativeMiner") != identity) return;
            if (bridge.Get("setupUpgradeStep") == "store")
            {
                if (status == "stored") AdvanceUpgradeStep(bridge, cursor, now);
                return;
            }
            if (status != "parked") return;

            long grid = UpgradeId(bridge, "Grid"), commanderId = UpgradeId(bridge, "Commander"), pilotId = UpgradeId(bridge, "Pilot");
            var commander = VerifiedMinerCommander(commanderId, grid, out var minerNames);
            if (commander == null) throw new InvalidDataException("The deployed Miner Commander or its slot prefix no longer matches this fleet.");
            var pilot = FullResetBlock<IMyProgram>(pilotId, grid, minerNames.Mi("Prog. Block (Pilot)"));
            var remote = FullResetBlock<IMyRemote>(UpgradeId(bridge, "Remote"), grid, minerNames.Mi("Remote Control"));
            var port = FullResetBlock<IMyPort>(UpgradeId(bridge, "Port"), grid, minerNames.Mi("Connector"));
            if (remote == null || port == null || !remote.IsWorking
                || port.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected)
                throw new InvalidDataException("The deployed Miner is missing its exact flight hardware or is connected.");
            var motion = remote.GetShipVelocities();
            if (!(motion.LinearVelocity.LengthSquared() <= 0.01 && motion.AngularVelocity.LengthSquared() <= 0.0001)) return;
            string pair = request + "/" + grid + "/" + commanderId + "/" + pilotId;
            string prior = bridge.Get("setupUpgradePinnedPair");
            if (prior != "" && prior != pair) throw new InvalidDataException("The deployed Miner changed block identity during inspection.");
            bridge.Set("setupUpgradePinnedPair", pair);

            int program = bridge.GetInt("setupUpgradeProgram");
            VerifyUpgradeProgram(pilot, player, "MinerPilot", apply && program >= 1);
            VerifyUpgradeProgram(commander, player, "MinerCommander", apply && program >= 2);
            if (apply && program < 2)
            {
                if (CompileUpgradeProgram(bridge, program == 0 ? pilot : commander, player,
                    program == 0 ? "MinerPilot" : "MinerCommander", now))
                    bridge.Set("setupUpgradeProgram", program + 1);
                return;
            }
            bridge.Set("setupUpgradeStep", "store");
            bridge.Set("setupUpgradeMessage", "Returning " + identity + " to its assigned bay.");
        }

        private static long UpgradeId(BridgeDocument bridge, string key) =>
            long.TryParse(bridge.Get("setupUpgradeNative" + key), out long result) ? result : 0;

        private IMyProgram VerifyUpgradeProgram(object block, long owner, string role, bool requirePackage)
        {
            if (!(block is IMyProgram pb) || pb.Closed || pb.OwnerId != owner || !pb.HasPlayerAccess(owner)
                || !pb.IsFunctional || !pb.IsWorking || string.IsNullOrEmpty(pb.ProgramData) || pb.HasCompileErrors)
                throw new InvalidDataException(role + " has an invalid program, owner or block.");
            if (requirePackage && pb.ProgramData != upgradePackage[role]) throw new InvalidDataException(role + " does not match the selected package.");
            return pb;
        }

        private bool CompileUpgradeProgram(BridgeDocument bridge, object block, long owner, string role, long now)
        {
            var pb = VerifyUpgradeProgram(block, owner, role, false);
            string expected = upgradePackage[role];
            if (pb.ProgramData == expected) return true;
            long.TryParse(bridge.Get("setupUpgradeLastCompile"), out long last);
            if (!StoredFleetSequence.AfterCompile(last, now) || pb.IsRunning) return false;
            bridge.Set("setupUpgradeLastCompile", now);
            bridge.Set("setupUpgradeMessage", "Compiling " + pb.CustomName + ".");
            blocks.BridgeTimer.CustomData = bridge.Serialize();
            string stored = pb.StorageData;
            pb.ProgramData = expected;
            bridge.MergeFrom(BridgeDocument.Parse(blocks.BridgeTimer.CustomData));
            if (pb.ProgramData != expected || pb.HasCompileErrors || stored.Length > 0 && string.IsNullOrEmpty(pb.StorageData))
                throw new InvalidDataException(role + " failed to compile or lost its saved state.");
            return true;
        }

        private static void AdvanceUpgradeStep(BridgeDocument bridge, int cursor, long now)
        {
            bridge.Set("setupUpgradeCursor", cursor + 1);
            bridge.Set("setupUpgradeProgram", 0);
            bridge.Set("setupUpgradeDeadline", now + 10 * TimeSpan.TicksPerMinute);
            bridge.Remove("setupUpgradeMiner");
            bridge.Remove("setupUpgradeStep");
            bridge.Remove("setupUpgradePinnedPair");
        }
    }
}
