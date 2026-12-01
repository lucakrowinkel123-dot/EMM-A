using System;
using System.Collections.Generic;
using Sandbox.ModAPI.Ingame;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed class CarrierRefinerySorters
    {
        private ShipNames names = new ShipNames();
        public int Count => sorters.Count;
        private bool Matches(string blockName, string shortName, string sorterName) =>
            string.Equals(blockName, names.Ca(shortName), StringComparison.OrdinalIgnoreCase)
            || string.Equals(blockName, names.Ca(sorterName), StringComparison.OrdinalIgnoreCase);
        private bool IsInput(string name) => Matches(name, "Refinery In", "Refinery Sorter In");
        private bool IsOutput(string name) => Matches(name, "Refinery Out", "Refinery Sorter Out");
        private readonly List<IMyConveyorSorter> sorters = new List<IMyConveyorSorter>();
        private readonly List<MyInventoryItemFilter> filters = new List<MyInventoryItemFilter>();
        private string signature = "";
        private string selectedOre = "";
        private int nextSorter;
        private int rolloutRemaining;

        public string Update(IList<IMyTerminalBlock> blocks, string requestedOre, ShipNames configured = null, bool enabled = true)
        {
            if (configured != null) names = configured;
            Refresh(blocks);
            if (!enabled) return "Refinery sorter control Off with plugin ore transfer";
            string ore = (requestedOre ?? "").Trim();
            if (string.Equals(ore, "Ice", StringComparison.OrdinalIgnoreCase)) ore = "";
            if (sorters.Count == 0) return "No refinery sorters";
            if (ore.Length == 0)
            {
                selectedOre = "";
                rolloutRemaining = 0;
                // Keep maintenance bounded to the same one-sorter-per-update budget.
                if (nextSorter >= sorters.Count) nextSorter = 0;
                IMyConveyorSorter stale = sorters[nextSorter];
                nextSorter = (nextSorter + 1) % sorters.Count;
                filters.Clear();
                stale.GetFilterList(filters);
                int removed = filters.RemoveAll(filter => !filter.AllSubTypes
                    && string.Equals(filter.ItemId.ToString(), "MyObjectBuilder_Ore/Ice", StringComparison.OrdinalIgnoreCase));
                if (removed > 0) stale.SetFilter(stale.Mode, filters);
                return "Waiting for available refinery ore";
            }
            if (!string.Equals(ore, selectedOre, StringComparison.OrdinalIgnoreCase)
                && (selectedOre.Length == 0 || rolloutRemaining == 0))
            {
                selectedOre = ore;
                nextSorter = 0;
                rolloutRemaining = sorters.Count;
                Emma3Log.Info("Refinery sorter priority changed to " + ore + ".");
            }
            ore = selectedOre;

            if (nextSorter >= sorters.Count)
                nextSorter = 0;
            IMyConveyorSorter sorter = sorters[nextSorter];
            nextSorter = (nextSorter + 1) % sorters.Count;
            if (rolloutRemaining > 0)
                rolloutRemaining--;
            bool input = IsInput(sorter.CustomName);
            MyConveyorSorterMode wantedMode = input ? MyConveyorSorterMode.Whitelist : MyConveyorSorterMode.Blacklist;
            filters.Clear();
            sorter.GetFilterList(filters);
            string wantedItem = "MyObjectBuilder_Ore/" + ore;
            bool matches = sorter.Mode == wantedMode && filters.Count == 1 && !filters[0].AllSubTypes
                && string.Equals(filters[0].ItemId.ToString(), wantedItem, StringComparison.OrdinalIgnoreCase);
            if (!matches)
            {
                filters.Clear();
                filters.Add(new MyInventoryItemFilter(wantedItem, false));
                sorter.SetFilter(wantedMode, filters);
            }
            return "Refinery " + ore + "; sorter " + (nextSorter == 0 ? sorters.Count : nextSorter) + "/" + sorters.Count;
        }

        private void Refresh(IList<IMyTerminalBlock> blocks)
        {
            var found = new List<IMyConveyorSorter>();
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    IMyTerminalBlock block = blocks[i];
                    IMyConveyorSorter sorter = block as IMyConveyorSorter;
                    if (sorter == null || block == null || !block.IsFunctional
                        || !block.HasPlayerAccess(Sandbox.ModAPI.MyAPIGateway.Session.Player.IdentityId))
                        continue;
                    if (IsInput(block.CustomName) || IsOutput(block.CustomName))
                        found.Add(sorter);
                }
            }
            found.Sort((a, b) =>
            {
                bool aOutput = IsOutput(a.CustomName);
                bool bOutput = IsOutput(b.CustomName);
                if (aOutput != bOutput)
                    return aOutput ? -1 : 1;
                return a.EntityId.CompareTo(b.EntityId);
            });
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < found.Count; i++)
                text.Append(found[i].EntityId).Append(';');
            string updated = text.ToString();
            if (updated == signature)
                return;
            signature = updated;
            sorters.Clear();
            sorters.AddRange(found);
            nextSorter = 0;
            rolloutRemaining = sorters.Count;
        }
    }
}
