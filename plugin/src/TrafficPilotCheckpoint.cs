using System;
using System.Collections.Generic;
using System.Globalization;
using VRage.Game.ModAPI.Ingame.Utilities;

namespace EMMA3.Client
{
    internal static class TrafficPilotCheckpoint
    {
        internal static bool TryRead(string data, out MyIni checkpoint)
        {
            if (TryFrame(data, out checkpoint)) return true;
            // Saved-world XML can expand every LF after Pilot wrote LF-based part lengths.
            return data != null && data.Contains("\r\n") && TryFrame(data.Replace("\r\n","\n"), out checkpoint);
        }

        private static bool TryFrame(string data, out MyIni checkpoint)
        {
            checkpoint = new MyIni();
            const string header = "EMMA-STORAGE-1\n";
            if (data == null || !data.StartsWith(header, StringComparison.Ordinal)) return false;
            int cursor = header.Length;
            if (data.Length < cursor + 2 || data[cursor + 1] != '\n' || data[cursor] != '0' && data[cursor] != '1') return false;
            cursor += 2;
            var parts = new string[4];
            for (int i = 0; i < parts.Length; i++)
            {
                int end = data.IndexOf('\n', cursor);
                if (end < 0 || !int.TryParse(data.Substring(cursor, end - cursor), NumberStyles.None, CultureInfo.InvariantCulture,
                    out int length) || length > data.Length - end - 1) return false;
                parts[i] = data.Substring(end+1, length);
                cursor = end+1+length;
            }
            if (cursor != data.Length || !checkpoint.TryParse(parts[0])) return false;
            long generation = checkpoint.Get("state", "snapshotGeneration").ToInt64(-1);
            var route = new MyIni();
            if (generation < 0 || !route.TryParse(parts[1]) || route.Get("state","snapshotGeneration").ToInt64(-1) != generation) return false;
            Copy(route, "state", checkpoint, "state");
            if (parts[3].Length == 0) return true;
            var progress = new MyIni();
            if (!progress.TryParse(parts[3]) || progress.Get("progress","snapshotGeneration").ToInt64(-1) != generation) return false;
            Copy(progress, "progress", checkpoint, "state");
            if (progress.ContainsKey("Module","role"))
            {
                checkpoint.DeleteSection("Module");
                Copy(progress, "Module", checkpoint, "Module");
            }
            return true;
        }

        private static void Copy(MyIni source, string section, MyIni dest, string target)
        {
            var keys = new List<MyIniKey>();
            source.GetKeys(section, keys);
            foreach (var key in keys) dest.Set(target, key.Name, source.Get(key).ToString());
        }
    }
}
