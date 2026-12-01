using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Game.ModAPI.Interfaces;

namespace EMMA3.Client
{
    // Created by the explicit chat command. No startup plan is persisted across sessions.
    internal sealed class StartupGroups
    {
        const string OffName = "EMM-A Startup Off", OnName = "EMM-A Startup On";
        const int CheckBudget = 64, WriteBudget = 8;
        readonly List<IMyTerminalBlock>[] members = { new List<IMyTerminalBlock>(), new List<IMyTerminalBlock>() };
        readonly List<IMyFunctionalBlock>[] stages = { new List<IMyFunctionalBlock>(), new List<IMyFunctionalBlock>(), new List<IMyFunctionalBlock>() };
        readonly Dictionary<long,bool> desired = new Dictionary<long,bool>();
        IMySession session;
        IMyCockpit seat;
        IMyCubeGrid grid;
        long owner;
        int stage, index, switchedOn, switchedOff, unchanged, unsupported;

        internal bool Active => session != null;
        internal static bool IsCommand(string message) =>
            string.Equals(message?.Trim(), "/emma startup", StringComparison.OrdinalIgnoreCase);

        internal string Start()
        {
            if (Active)
            {
                int count = stage < 2 ? members[stage].Count : stages[stage - 2].Count;
                string action = stage < 2 ? "checking group members" : stage == 2 ? "switching blocks off"
                    : stage == 3 ? "switching equipment on" : "switching programmable blocks on";
                return "Startup in progress, " + action + " (" + index + "/" + count + "). " + Progress();
            }
            try
            {
                var current = MyAPIGateway.Session;
                var player = current?.Player;
                var controlled = current?.ControlledObject as IMyControllableEntity;
                seat = controlled?.Entity as IMyCockpit;
                if (player?.Character == null || seat?.Pilot != player.Character)
                    return "Sit in the control seat of the ship you want to start.";
                grid = seat.CubeGrid;
                owner = player.IdentityId;
                session = current;
                string problem = CheckShip();
                if (problem != null) return Finish(problem);
                var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
                if (terminal == null) return Finish("The ship terminal is unavailable.");
                var off = terminal.GetBlockGroupWithName(OffName);
                var on = terminal.GetBlockGroupWithName(OnName);
                // The native terminal API snapshots only the two named groups. A docked
                // construct may contribute members to both names; check CubeGrid below.
                if (off != null && off.Name == OffName) off.GetBlocks(members[0]);
                if (on != null && on.Name == OnName) on.GetBlocks(members[1]);
                if (members[0].Count + members[1].Count == 0)
                    return Finish("No local startup group members. Use '" + OnName + "' or '" + OffName + "'.");
                return "Checking startup groups. Type /emma startup again for progress.";
            }
            catch (Exception ex) { return Finish(ex.GetBaseException().Message); }
        }

        string CheckShip()
        {
            var current = MyAPIGateway.Session;
            var player = current?.Player;
            if (!ReferenceEquals(current, session) || player == null || owner <= 0 || player.IdentityId != owner)
                return "The game session or player changed.";
            var controlled = current.ControlledObject as IMyControllableEntity;
            if (!ReferenceEquals(controlled?.Entity, seat) || seat.Closed || seat.MarkedForClose ||
                player.Character == null || seat.Pilot != player.Character || seat.CubeGrid != grid || grid == null ||
                grid.Closed || grid.MarkedForClose || !seat.HasPlayerAccess(owner))
                return "The occupied ship or seat access changed.";
            if (grid.Physics == null) return "Waiting for ship physics. Retry when stationary.";
            var motion = seat.GetShipVelocities();
            if (!(motion.LinearVelocity.LengthSquared() <= .01 && motion.AngularVelocity.LengthSquared() <= .0001))
                return "Stop the ship before starting its block groups.";
            return null;
        }

        internal string Pump()
        {
            if (!Active) return null;
            try
            {
                string problem = CheckShip();
                if (problem != null) return Finish(problem);
                if (stage < 2)
                {
                    var group = members[stage];
                    bool enable = stage == 1;
                    int budget = CheckBudget;
                    while (budget-- > 0 && index < group.Count)
                    {
                        var block = group[index++];
                        if (block == null || block.CubeGrid != grid) continue;
                        if (desired.TryGetValue(block.EntityId, out bool previous))
                        {
                            if (previous != enable) return Finish("Block '" + block.CustomName + "' is in both startup groups.");
                            continue;
                        }
                        desired.Add(block.EntityId, enable);
                        if (!(block is IMyFunctionalBlock functional)) { unsupported++; continue; }
                        problem = CheckBlock(functional);
                        if (problem != null) return Finish(problem);
                        int order = !enable ? 0 : block is IMyProgrammableBlock ? 2 : 1;
                        stages[order].Add(functional);
                    }
                    if (index == group.Count) { index = 0; stage++; }
                    return null;
                }

                var targets = stages[stage - 2];
                bool wanted = stage != 2;
                int remaining = WriteBudget;
                while (remaining-- > 0 && index < targets.Count)
                {
                    var block = targets[index++];
                    problem = CheckBlock(block);
                    if (problem != null) return Finish(problem);
                    if (block.Enabled == wanted) { unchanged++; continue; }
                    block.Enabled = wanted;
                    if (wanted) switchedOn++; else switchedOff++;
                    if (block.Enabled != wanted) return Finish("Enabled setting was not reflected on '" + block.CustomName + "'.");
                }
                if (index == targets.Count) { index = 0; stage++; }
                if (stage != 5) return null;
                if (desired.Count == 0) return Finish("No local startup group members.");
                return Finish(null);
            }
            catch (Exception ex) { return Finish(ex.GetBaseException().Message); }
        }

        string CheckBlock(IMyFunctionalBlock block)
        {
            if (block.Closed || block.MarkedForClose || block.CubeGrid != grid)
                return "A startup block left the ship or closed.";
            return block.HasPlayerAccess(owner) ? null : "No access to '" + block.CustomName + "'.";
        }

        string Progress() => "Requested " + (switchedOn + switchedOff) + " changes (" + switchedOn + " on, " +
            switchedOff + " off). Already set: " + unchanged + ". Without an On/Off switch: " + unsupported + ".";

        string Finish(string problem)
        {
            string result = (problem == null ? "Startup complete. " : "Startup stopped. " + problem + " ") + Progress();
            session = null; seat = null; grid = null;
            foreach (var group in members) group.Clear();
            foreach (var group in stages) group.Clear();
            desired.Clear();
            stage = index = switchedOn = switchedOff = unchanged = unsupported = 0;
            return result;
        }
    }
}
