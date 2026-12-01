using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using IMyProgram = Sandbox.ModAPI.IMyProgrammableBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private SetupProgramPackage setupPackage;

        private void PumpInitialSetup(BridgeDocument bridge)
        {
            int request = bridge.GetInt("setupApplyRequest");
            if (request <= 0) return;
            bool pending = bridge.Get("setupApplyState") == "installing";
            if (!pending && request <= bridge.GetInt("setupApplyResponse")) return;
            if (pending && request != bridge.GetInt("setupApplyResponse"))
            {
                HoldInitialSetup(bridge, request, "Setup request changed during install.");
                return;
            }
            if (request != bridge.GetInt("setupCheckResponse") || bridge.Get("setupCheckState") != "ready")
            {
                HoldInitialSetup(bridge, request, "Apply requires the matching successful setup preflight.");
                return;
            }
            var settings = MyAPIGateway.Session;
            var player = settings?.Player;
            if (player == null || MyAPIGateway.Multiplayer?.IsServer != true && MyAPIGateway.Multiplayer?.MultiplayerActive == true)
            {
                HoldInitialSetup(bridge, request, "Compile confirmation requires the authoritative game host.");
                return;
            }
            if (MySession.Static?.IsUserScripter(player.SteamUserId) != true)
            {
                HoldInitialSetup(bridge, request, "The current player has no script editing permission.");
                return;
            }
            string hold = CheckSetupCarrier(bridge);
            if (hold != null)
            {
                HoldInitialSetup(bridge, request, hold);
                return;
            }
            try
            {
                if (!pending || setupPackage == null)
                    setupPackage = SetupProgramPackage.Read(Path.Combine(userDataPath, "Storage", "EMMA3", "public-b", "setup-package"));
                if (pending && bridge.Get("setupApplyPackage") != setupPackage.Fingerprint)
                    throw new InvalidDataException("Restore the setup package originally selected.");
                var targets = BindSetupPrograms(bridge, player.IdentityId);
                int next = pending ? bridge.GetInt("setupApplyIndex", -1) : 0;
                if (next < 0 || next > targets.Count) throw new InvalidDataException("Invalid setup step.");
                for (int i = 0; i < targets.Count; i++)
                {
                    var target = targets[i];
                    string expected = setupPackage[target.Item1];
                    if (target.Item2.ProgramData == expected)
                    {
                        if (target.Item2.HasCompileErrors)
                            throw new InvalidDataException(target.Item2.CustomName + " has compile errors.");
                        continue;
                    }
                    if (i < next || !string.IsNullOrWhiteSpace(target.Item2.ProgramData) || !string.IsNullOrWhiteSpace(target.Item2.StorageData))
                        throw new InvalidDataException(target.Item2.CustomName + " needs the existing-fleet update procedure.");
                }
                bridge.Set("setupApplyResponse", request);
                bridge.Set("setupApplyPackage", setupPackage.Fingerprint);
                if (next == targets.Count)
                {
                    bridge.Set("setupApplyState", "compiled");
                    bridge.Set("setupApplyMessage", "Carrier and selected Miner scripts compiled. See setupRegisterMessage.");
                    return;
                }
                var step = targets[next];
                if (step.Item2.IsRunning || !step.Item2.IsWorking) throw new InvalidDataException(step.Item2.CustomName + " is not available.");
                bridge.Set("setupApplyState", "installing");
                bridge.Set("setupApplyIndex", next);
                bridge.Set("setupApplyMessage", "Compiling " + step.Item2.CustomName);
                blocks.BridgeTimer.CustomData = bridge.Serialize();
                if (step.Item2.ProgramData != setupPackage[step.Item1])
                    step.Item2.ProgramData = setupPackage[step.Item1];
                if (step.Item2.HasCompileErrors || step.Item2.ProgramData != setupPackage[step.Item1])
                    throw new InvalidDataException(step.Item2.CustomName + " did not compile.");
                // A new Commander can publish its settings from its constructor.
                // Re-read the shared timer before applying the install receipt.
                bridge.MergeFrom(BridgeDocument.Parse(blocks.BridgeTimer.CustomData));
                bridge.Set("setupApplyIndex", next + 1);
            }
            catch (Exception failure) when (failure is IOException || failure is InvalidDataException || failure is UnauthorizedAccessException
                || failure is DecoderFallbackException || failure is SerializationException || failure is System.Xml.XmlException)
            {
                bridge.MergeFrom(BridgeDocument.Parse(blocks.BridgeTimer.CustomData));
                HoldInitialSetup(bridge, request, failure is InvalidDataException
                    ? failure.Message : "Setup package unavailable or invalid.");
            }
        }

        private List<Tuple<string, IMyProgram>> BindSetupPrograms(BridgeDocument bridge, long owner)
        {
            var result = new List<Tuple<string, IMyProgram>>();
            Add("CarrierPilot", blocks.CarrierPilotPb);
            Add("CarrierLcd", blocks.CarrierLcdPb);
            Add("CarrierCommander", blocks.CarrierPb);
            Add("CarrierFleet", blocks.CarrierFleetPb);
            var parked = FindSetupMiners();
            int count = 1;
            var configured = new HashSet<long>();
            for (int i = 0; i < count; i++)
            {
                string[] expected = bridge.Get("setupMiner" + i).Split('|');
                if (expected.Length != 3 || !long.TryParse(expected[0], out long commanderId)
                    || !long.TryParse(expected[1], out long gridId) || !configured.Add(gridId))
                    throw new InvalidDataException("Setup Miner list is incomplete.");
                var candidate = parked.Find(pair => pair.Item2.EntityId == commanderId && pair.Item2.CubeGrid.EntityId == gridId);
                if (candidate == null) throw new InvalidDataException("A selected Miner moved or changed identity.");
                var grid = (IMyCubeGrid)candidate.Item2.CubeGrid;
                var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
                setupBlocks.Clear();
                terminal?.GetBlocks(setupBlocks);
                var minerNames = MinerEndpointNames.Read(blocks.Names, candidate.Item2);
                if (minerNames == null || minerNames.Slot.Length != 0) throw new InvalidDataException("A selected Miner is already assigned or has changed names.");
                Add("MinerPilot", FindSetupBlock<IMyProgram>(setupBlocks, grid, minerNames.Mi("Prog. Block (Pilot)")));
                Add("MinerCommander", candidate.Item2);
            }
            return result;

            void Add(string role, object block)
            {
                if (!(block is IMyProgram program) || program.OwnerId != owner || program.Closed
                    || !program.IsFunctional || !program.HasPlayerAccess(owner))
                    throw new InvalidDataException(role + " block is unavailable or has a different owner.");
                result.Add(Tuple.Create(role, program));
            }
        }

        private static void HoldInitialSetup(BridgeDocument bridge, int request, string reason)
        {
            bridge.Set("setupApplyResponse", request);
            bridge.Set("setupApplyState", "held");
            bridge.Set("setupApplyMessage", reason);
        }
    }
}
