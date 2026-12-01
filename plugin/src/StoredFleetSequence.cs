using System;
using System.Collections.Generic;
using System.Globalization;

namespace EMMA3.Client
{
    internal static class StoredFleetSequence
    {
        internal static bool TryRoster(string roster, out string[] identities)
        {
            identities = null;
            if (string.IsNullOrEmpty(roster) || roster.Length > 512) return false;
            var rows = roster.Split(';');
            if (rows.Length != 1) return false;
            var result = new string[rows.Length];
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var bays = new HashSet<int>();
            string carrier = null;
            for (int i = 0; i < rows.Length; i++)
            {
                var fields = rows[i].Split('|');
                if (fields.Length != 2 || !int.TryParse(fields[1], out int bay) || bay < 0 || bay > 3 || !bays.Add(bay)) return false;
                string id = fields[0];
                int split = id.LastIndexOf('/');
                if (id.IndexOfAny(new[] { '\r', '\n' }) >= 0 || split < 1
                    || !long.TryParse(id.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long serial) || serial <= 0
                    || !unique.Add(id)) return false;
                string owner = id.Substring(0, split);
                if (carrier != null && carrier != owner) return false;
                carrier = owner;
                result[i] = id;
            }
            identities = result;
            return true;
        }

        internal static string Step(bool apply, int miners, int index)
        {
            if (miners != 1 || index < 0) return "";
            int carrier = apply ? 4 : 0;
            if (index < carrier) return "carrier";
            return index < carrier + miners ? "miner" : index == carrier + miners ? "done" : "";
        }

        internal static bool AfterCompile(long last, long now) =>
            last >= 0 && now >= last && now - last >= TimeSpan.TicksPerSecond;
    }
}
