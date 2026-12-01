using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRage.Game.ModAPI;
using IMyProgrammableBlock = Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
using IMyTimerBlock = SpaceEngineers.Game.ModAPI.Ingame.IMyTimerBlock;

namespace EMMA3.Client
{
    // Diagnostic discovery never changes fleet membership or writes Miner blocks.
    // Grid snapshots are infrequent; terminal scans are spread across log updates.
    internal sealed class LoadedMinerScriptLogs
    {
        private readonly HashSet<IMyEntity> entities = new HashSet<IMyEntity>();
        private readonly List<IMyCubeGrid> grids = new List<IMyCubeGrid>();
        private readonly List<Sandbox.ModAPI.Ingame.IMyTerminalBlock> candidates = new List<Sandbox.ModAPI.Ingame.IMyTerminalBlock>();
        private int cursor, nextScanFrame;
        private long carrierId, playerId;
        private string pair = "";

        public void Drain(IMyProgrammableBlock carrier, ShipNames names, ScriptLogCollector collector, int frame)
        {
            var owner = carrier as IMyTerminalBlock;
            var player = MyAPIGateway.Session?.Player;
            if (owner == null || owner.Closed || owner.MarkedForClose || owner.CubeGrid == null || player == null
                || !owner.HasPlayerAccess(player.IdentityId)) return;
            if (carrierId != owner.EntityId || pair != names.Pair || playerId != player.IdentityId)
            {
                carrierId = owner.EntityId; pair = names.Pair; playerId = player.IdentityId;
                grids.Clear(); cursor = nextScanFrame = 0;
            }
            if (cursor >= grids.Count)
            {
                if (frame < nextScanFrame) return;
                nextScanFrame = frame + 300;
                grids.Clear(); entities.Clear(); cursor = 0;
                MyAPIGateway.Entities?.GetEntities(entities, entity => entity is IMyCubeGrid && !entity.Closed && !entity.MarkedForClose);
                foreach (var entity in entities) grids.Add((IMyCubeGrid)entity);
                entities.Clear();
            }
            int budget = 4;
            while (cursor < grids.Count && budget-- > 0)
            {
                var grid = grids[cursor++];
                if (grid == null || grid.Closed || grid.MarkedForClose || grid == owner.CubeGrid) continue;
                try { DrainGrid(grid, names, collector, player.IdentityId); }
                catch (Exception) { /* Replication can remove a grid mid-scan. Retry on the next sweep. */ }
            }
        }

        private void DrainGrid(IMyCubeGrid grid, ShipNames names, ScriptLogCollector collector, long identity)
        {
            var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
            if (terminal == null) return;
            candidates.Clear();
            terminal.GetBlocksOfType(candidates, block => block.CubeGrid == grid
                && (block is IMyProgrammableBlock && block.CustomName.EndsWith(" Prog. Block (Commander)", StringComparison.Ordinal)
                    || block is IMyTimerBlock && block.CustomName.EndsWith(" Script Log", StringComparison.Ordinal)));
            IMyProgrammableBlock commander = null;
            IMyTimerBlock timer = null;
            ShipNames actual = null;
            foreach (var block in candidates)
            {
                if (!(block is IMyProgrammableBlock candidate)) continue;
                var candidateNames = MinerEndpointNames.Read(names, candidate);
                if (candidateNames == null) continue;
                if (commander != null) return;
                commander = candidate;
                actual = candidateNames;
            }
            if (actual == null) return;
            string timerName = actual.Mi("Script Log");
            foreach (var block in candidates)
            {
                if (!(block is IMyTimerBlock candidate) || block.CustomName != timerName) continue;
                if (timer != null) return;
                timer = candidate;
            }
            var commanderTerminal = commander as IMyTerminalBlock;
            var timerTerminal = timer as IMyTerminalBlock;
            if (commanderTerminal == null || timerTerminal == null || commanderTerminal.Closed || commanderTerminal.MarkedForClose
                || timerTerminal.Closed || timerTerminal.MarkedForClose || !commanderTerminal.HasPlayerAccess(identity)
                || !timerTerminal.HasPlayerAccess(identity)) return;
            collector.DrainTimer(timer, (actual.Slot.Length == 0 ? "Miner" : actual.MinerPrefix) + " [grid " + grid.EntityId + "]");
        }
    }
}
