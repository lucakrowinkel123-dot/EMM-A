using System;
using System.Collections.Generic;

namespace EMMA3.Client
{
    internal sealed class SetupNamingPlan
    {
        internal const string CommanderSuffix = " Prog. Block (Commander)";
        internal string[] Names { get; private set; }
        internal string Data { get; private set; }

        internal static bool TryReadCommand(string raw, out bool miner, out string carrier)
        {
            string text = (raw ?? "").Trim();
            string command = "/emma setup-miner";
            miner = Matches(text, command);
            if (!miner) command = "/emma setup";
            if (!Matches(text, command))
            {
                carrier = null;
                return false;
            }
            carrier = text.Substring(command.Length).Trim();
            return true;
        }

        private static bool Matches(string text, string command) =>
            text.Equals(command, StringComparison.OrdinalIgnoreCase)
                || text.StartsWith(command + " ", StringComparison.OrdinalIgnoreCase);

        internal static SetupNamingPlan Create(string[] names, bool[] programs, int commander, string data, string carrier, bool miner, bool rename = false)
        {
            if (string.IsNullOrWhiteSpace(carrier) || carrier.Length > 93)
                throw new ArgumentException("Enter a Carrier name of 1 to 93 characters.");
            foreach (char character in carrier)
                if (char.IsControl(character) || "|[]=".IndexOf(character) >= 0)
                    throw new ArgumentException("The Carrier name contains an unsupported character.");
            string minerName = carrier + "-Mi";
            string prefix = names[commander].Substring(0, names[commander].Length - CommanderSuffix.Length);
            if (prefix.Length == 0) throw new ArgumentException("The Commander block needs a template prefix.");
            CheckRole("Commander", true);
            CheckRole("Pilot", true);
            CheckRole("LCD", !miner);
            CheckRole("Fleet", !miner);

            string own = miner ? minerName : carrier;
            string blockPrefix = own;
            ShipNames slottedMiner = null;
            string previous = data ?? "";
            bool configured = false;
            foreach (string line in previous.Split('\n'))
                if (line.Trim().Equals("[EMMA]", StringComparison.OrdinalIgnoreCase)) configured = true;
            if (configured)
            {
                var old = ShipNames.Read(previous, !miner);
                if (rename)
                {
                    if (prefix != (miner ? old.MinerPrefix : old.Carrier)) throw new ArgumentException("The selected program prefix changed.");
                    if (miner && old.Slot.Length != 0)
                    {
                        slottedMiner = old;
                        blockPrefix = minerName + " " + old.Slot;
                    }
                    var lines = new List<string>(previous.Split('\n'));
                    int section = lines.FindIndex(line => line.Trim().Equals("[EMMA]", StringComparison.OrdinalIgnoreCase));
                    for (int i = section + 1; i < lines.Count && !lines[i].TrimStart().StartsWith("[", StringComparison.Ordinal);)
                    {
                        string raw = lines[i].TrimStart();
                        int divider = raw.IndexOf('=');
                        string key = divider < 0 ? "" : raw.Substring(0, divider).Trim();
                        if (key.Equals("NameShip", StringComparison.OrdinalIgnoreCase) || key.Equals("NameCarrier", StringComparison.OrdinalIgnoreCase)
                            || key.Equals("NameMiner", StringComparison.OrdinalIgnoreCase) || key.Equals("PairId", StringComparison.OrdinalIgnoreCase)) lines.RemoveAt(i);
                        else i++;
                    }
                    lines.InsertRange(section + 1, new[] { "NameShip=" + own, (miner ? "NameCarrier=" + carrier : "NameMiner=" + minerName), "PairId=" + old.Pair });
                    previous = string.Join("\n", lines);
                }
                else if (old.Carrier != carrier || old.Miner != minerName || prefix != own)
                    throw new ArgumentException("This ship needs the existing-fleet naming procedure.");
            }
            else
            {
                if (rename) throw new ArgumentException("Fleet rename requires an existing naming configuration.");
                string newline = previous.Contains("\r\n") || !previous.Contains("\n") ? "\r\n" : "\n";
                if (previous.Length > 0 && !previous.EndsWith("\n", StringComparison.Ordinal)) previous += newline;
                previous += "[EMMA]" + newline + "NameShip=" + own + newline
                    + (miner ? "NameCarrier=" + carrier : "NameMiner=" + minerName) + newline;
            }

            var changedNames = (string[])names.Clone();
            var otherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (slottedMiner == null)
                foreach (string name in names)
                    if (!name.StartsWith(prefix + " ", StringComparison.Ordinal)) otherNames.Add(name);
            var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Length; i++)
            {
                string original = names[i];
                string current = original;
                if (slottedMiner != null) current = slottedMiner.SlottedBlockName(original, slottedMiner.Slot);
                else if (!current.StartsWith(prefix + " ", StringComparison.Ordinal)) continue;
                string newName = blockPrefix + current.Substring(prefix.Length);
                if (slottedMiner != null)
                {
                    if (originals.TryGetValue(newName, out var other) && !string.Equals(other, original, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Two different block names would become " + newName + ".");
                    originals[newName] = original;
                }
                if (otherNames.Contains(newName))
                    throw new ArgumentException("A block already has the name " + newName + ".");
                changedNames[i] = newName;
            }
            return new SetupNamingPlan { Names = changedNames, Data = previous };

            void CheckRole(string role, bool required)
            {
                string roleName = prefix + " Prog. Block (" + role + ")";
                int count = 0;
                for (int i = 0; i < names.Length; i++)
                    if (names[i].Equals(roleName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!programs[i] || names[i] != roleName)
                            throw new ArgumentException("Expected a programmable block with the exact name " + roleName + ".");
                        count++;
                    }
                if (count != (required ? 1 : 0))
                    throw new ArgumentException(required ? "Expected one local " + roleName + "." : "The occupied grid has Carrier programmable blocks.");
            }
        }
    }
}
