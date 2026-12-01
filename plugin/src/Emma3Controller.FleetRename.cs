using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using IMyProgram = Sandbox.ModAPI.IMyProgrammableBlock;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private sealed class RenameGrid
        {
            public IMyCubeGrid Grid;
            public string Before, After, CommanderData;
            public string[] BlockNames;
            public SetupNamingPlan Plan;
            public IMyProgram Commander;
            public readonly List<IMyTerminalBlock> Blocks = new List<IMyTerminalBlock>();
            public readonly List<IMyProgram> Programs = new List<IMyProgram>();
            public readonly List<bool> Enabled = new List<bool>();
            public readonly List<string> Storage = new List<string>();
        }

        private bool PumpFleetRename(BridgeDocument bridge)
        {
            if (!long.TryParse(bridge.Get("setupRenameRequest"), out long request) || request <= 0) return false;
            long now = DateTime.UtcNow.Ticks;
            if (request > now || now - request > 5 * TimeSpan.TicksPerMinute)
            {
                FinishRename(bridge, "Rename preflight expired.");
                return false;
            }
            if (bridge.Get("setupRenameNativeAck") != bridge.Get("setupRenameRequest")
                || !long.TryParse(bridge.Get("setupRenameNativeTime"), out long seen) || seen > now || now - seen > 3 * TimeSpan.TicksPerSecond)
                return false;
            var player = MyAPIGateway.Session?.Player;
            if (player == null || !blocks.IsCarrierOccupied
                || MyAPIGateway.Multiplayer?.MultiplayerActive == true && MyAPIGateway.Multiplayer.IsServer != true
                || MySession.Static?.IsUserScripter(player.SteamUserId) != true) return false;
            bool prepared = bridge.Get("setupRenamePrepared") == bridge.Get("setupRenameRequest");
            if (prepared && bridge.Get("setupRenameConfirm") != bridge.Get("setupRenameRequest")) return false;
            string endpoints = bridge.Get("setupRenameEndpoints");
            if (!VerifyFullResetEndpoints(bridge, endpoints)) return false;
            string name = bridge.Get("setupRenameName");
            bool commit = bridge.Get("setupRenameConfirm") == bridge.Get("setupRenameRequest")
                && bridge.Get("setupRenamePrepared") == bridge.Get("setupRenameRequest");
            try
            {
                if (name == blocks.Names.Carrier) throw new InvalidDataException("This is already the Carrier name.");
                var occupied = new HashSet<IMyEntity>();
                MyAPIGateway.Entities.GetEntities(occupied, entity => entity is IMyCubeGrid grid && !grid.Closed
                    && (grid.CustomName.Equals(name, StringComparison.OrdinalIgnoreCase)
                        || grid.CustomName.StartsWith(name + "-Mi ", StringComparison.OrdinalIgnoreCase)));
                if (occupied.Count > 0) throw new InvalidDataException("Another grid already uses the requested fleet name.");
                var targets = new List<RenameGrid> { BindRenameGrid(blocks.ControlledGrid, player.IdentityId, name, -1) };
                foreach (string endpoint in endpoints.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var fields = endpoint.Split(',');
                    int bay = -1;
                    for (int i = 0; i < bridge.GetInt("fleetCount") && i < 4; i++)
                        if (bridge.Get("fleetId" + i) == fields[0]) { bay = bridge.GetInt("fleetHomeBay" + i, -1); break; }
                    if (bay < 0 || bay > 3 || !long.TryParse(fields[1], out long id)
                        || !MyAPIGateway.Entities.TryGetEntityById(id, out IMyEntity candidate) || !(candidate is IMyCubeGrid grid))
                        throw new InvalidDataException("A verified Miner grid is no longer available.");
                    targets.Add(BindRenameGrid(grid, player.IdentityId, name, bay));
                }
                if (!commit)
                {
                    bridge.Set("setupRenamePrepared", request);
                    bridge.Set("setupRenameMessage", "Rename preflight verified. Run /emma rename-fleet confirm.");
                    return false;
                }

                ApplyFleetRename(targets);
                var latest = BridgeDocument.Parse(blocks.BridgeTimer.CustomData);
                FinishRename(latest, "Renamed the Carrier and its recovered Miners to " + name + ".");
                latest.Set("homeHaulEnabled", false);
                latest.Set("homeRouteState", "held");
                latest.Set("homeRouteMessage", "Revalidate the station berth for the renamed Carrier.");
                blocks.BridgeTimer.CustomData = latest.Serialize();
                Emma3Log.Info("Completed explicit fleet rename to " + name + ".");
                return true;
            }
            catch (Exception problem) when (problem is InvalidDataException || problem is InvalidOperationException || problem is ArgumentException)
            {
                FinishRename(bridge, "Fleet rename held. " + problem.Message);
                return false;
            }
        }

        private RenameGrid BindRenameGrid(IMyCubeGrid grid, long owner, string name, int bay)
        {
            bool miner = bay >= 0;
            string prefix = blocks.Names.Carrier;
            var target = new RenameGrid { Grid = grid, Before = grid.CustomName, After = miner ? name + "-Mi " + (char)('A' + bay) : name };
            var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
            if (terminal == null) throw new InvalidDataException("A recovered ship has no terminal system.");
            terminal.GetBlocksOfType(target.Blocks, block => !block.Closed && block.CubeGrid == grid);
            if (miner)
            {
                var candidate = blocks.FindMinerCommander(target.Blocks, grid);
                var bound = MinerEndpointNames.Read(blocks.Names, candidate);
                if (bound == null || bound.Slot.Length != 0 && bound.Slot != ((char)('A' + bay)).ToString())
                    throw new InvalidDataException("The recovered Miner has an ambiguous Commander or a different slot.");
                prefix = bound.MinerPrefix;
            }
            target.BlockNames = new string[target.Blocks.Count];
            var programs = new bool[target.Blocks.Count];
            int commander = -1;
            for (int i = 0; i < target.Blocks.Count; i++)
            {
                var block = target.Blocks[i];
                target.BlockNames[i] = block.CustomName;
                programs[i] = block is IMyProgram;
                if (!block.CustomName.StartsWith(prefix + " ", StringComparison.Ordinal)) continue;
                if (!(block is IMyProgram pb)) continue;
                if (block.CustomName == prefix + SetupNamingPlan.CommanderSuffix) commander = i;
                else if (block.CustomName != prefix + " Prog. Block (Pilot)" && (miner
                    || block.CustomName != prefix + " Prog. Block (LCD)" && block.CustomName != prefix + " Prog. Block (Fleet)")) continue;
                if (pb.IsRunning || pb.HasCompileErrors || string.IsNullOrEmpty(pb.ProgramData))
                    throw new InvalidDataException("Stop and verify " + pb.CustomName + " before renaming.");
                target.Programs.Add(pb); target.Enabled.Add(pb.Enabled); target.Storage.Add(pb.StorageData);
            }
            if (commander < 0) throw new InvalidDataException("A recovered ship lost its Commander.");
            target.Commander = (IMyProgram)target.Blocks[commander];
            target.CommanderData = target.Commander.CustomData;
            if (ShipNames.Read(target.CommanderData, !miner).Pair != blocks.Names.Pair)
                throw new InvalidDataException("A recovered ship belongs to another fleet.");
            target.Plan = SetupNamingPlan.Create(target.BlockNames, programs, commander, target.CommanderData, name, miner, true);
            for (int i = 0; i < target.Blocks.Count; i++)
            {
                var block = target.Blocks[i];
                if ((target.BlockNames[i] != target.Plan.Names[i] || target.Programs.Contains(block as IMyProgram))
                    && (block.OwnerId != owner || !block.HasPlayerAccess(owner)))
                    throw new InvalidDataException("Cannot rename the unowned block " + block.CustomName + ".");
            }
            return target;
        }

        private static void ApplyFleetRename(List<RenameGrid> fleet)
        {
            try
            {
                foreach (var target in fleet) foreach (var pb in target.Programs) pb.Enabled = false;
                foreach (var target in fleet)
                {
                    target.Commander.CustomData = target.Plan.Data;
                    for (int i = 0; i < target.Blocks.Count; i++)
                        if (target.Plan.Names[i] != target.BlockNames[i]) target.Blocks[i].CustomName = target.Plan.Names[i];
                    target.Grid.CustomName = target.After;
                }
                foreach (var target in fleet)
                    for (int i = 0; i < target.Programs.Count; i++)
                    {
                        var pb = target.Programs[i];
                        pb.Recompile();
                        if (pb.HasCompileErrors || !string.IsNullOrEmpty(target.Storage[i]) && string.IsNullOrEmpty(pb.StorageData))
                            throw new InvalidDataException("Could not verify recompile of " + pb.CustomName + ".");
                    }
                foreach (var target in fleet)
                    for (int i = 0; i < target.Programs.Count; i++) target.Programs[i].Enabled = target.Enabled[i];
            }
            catch
            {
                foreach (var target in fleet)
                {
                    target.Commander.CustomData = target.CommanderData;
                    for (int i = 0; i < target.Blocks.Count; i++) target.Blocks[i].CustomName = target.BlockNames[i];
                    target.Grid.CustomName = target.Before;
                    for (int i = 0; i < target.Programs.Count; i++)
                    {
                        var pb = target.Programs[i];
                        pb.StorageData = target.Storage[i]; pb.Recompile(); pb.Enabled = target.Enabled[i];
                    }
                }
                throw;
            }
        }

        private static void FinishRename(BridgeDocument bridge, string message)
        {
            foreach (string key in new[] { "setupRenameRequest", "setupRenameConfirm", "setupRenameNativeAck", "setupRenamePrepared" })
                bridge.Remove(key);
            bridge.Set("setupRenameMessage", message);
        }
    }
}
