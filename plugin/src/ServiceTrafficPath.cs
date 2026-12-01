using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace EMMA3.Client
{
    // Reproduce Pilot's BuildRecallRecords and BuildAutoServiceReturnRoute from its committed C1 job.
    // Keep duplicate nodes here: the persisted cursor counts records, including coincident targets.
    internal static class ServiceTrafficPath
    {
        internal static bool Vector(string text, out Vector3D point)
        {
            point = Vector3D.Zero;
            var p = text.Split(':');
            if (p.Length != 3 || !Read(p[0], out double x) || !Read(p[1], out double y) || !Read(p[2], out double z)) return false;
            point = new Vector3D(x, y, z);
            return point.IsValid();
        }

        internal static bool TryNextPlane(string canonical, int cursor, out List<Vector3D> points)
        {
            points = new List<Vector3D>();
            var records = canonical.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (cursor < 0 || cursor >= records.Length - 1) return false;
            for (int i = cursor + 1; i < records.Length; i++)
            {
                string record = records[i];
                if (record.StartsWith("00;") || record == "drillson") continue;
                if (record.StartsWith("reverse;")) record = record.Substring(8);
                if (record.StartsWith("Nav;")) record = record.Substring(4);
                var fields = record.Split('|');
                if (fields.Length == 7 && fields[0] == "M" && Vector(fields[1],out var a) && Vector(fields[2],out var b))
                {
                    points.Add((a+b)*.5);
                    return true;
                }
                if (fields.Length != 5 || fields[0] != "N" || !Vector(fields[1],out var p)) return false;
                points.Add(p);
            }
            return false;
        }

        private static bool Read(string text, out double n) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n);

        internal static bool TryRecall(string canonical, Vector3D dock, int cursor, bool reverse, bool replay, out List<Vector3D> targets)
        {
            targets = new List<Vector3D>();
            var records = canonical.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries);
            if (records.Length < 3 || !records[0].StartsWith("A|") || records[records.Length - 1] != "dock"
                || cursor < 0 || cursor > records.Length - 1 || !Vector(records[0].Split('|')[1], out var anchor)
                || Vector3D.DistanceSquared(anchor,dock) > .01) return false;
            // The anchor is consumed by Pilot. Its pathIndex addresses the first record after that header.
            int start = cursor + 1;
            bool skipping = false;
            if (!reverse)
                for (int i = start - 1; i >= 1; i--)
                {
                    if (records[i] == "drillson") { skipping = true; break; }
                    if (records[i].StartsWith("reverse;") || records[i] == "undock" || records[i] == "dock") break;
                }
            bool keepExit = skipping;
            for (int i = reverse ? start - 1 : start; i >= 1 && i < records.Length; i += reverse ? -1 : 1)
            {
                string record = records[i];
                bool withdrawal = record.StartsWith("reverse;");
                if (record == "undock" || record == "dock") { skipping = false; continue; }
                if (record == "drillson") { skipping = !reverse; keepExit = false; continue; }
                if (withdrawal)
                {
                    bool keep = reverse ? !skipping : !skipping || keepExit;
                    skipping = reverse;
                    keepExit = false;
                    if (!keep) continue;
                    record = record.Substring(8);
                }
                else if (skipping) continue;
                if (record.StartsWith("00;") || record.StartsWith("minearea;")) continue;
                if (record.StartsWith("Nav;")) record = record.Substring(4);
                var fields = record.Split('|');
                Vector3D point;
                if (fields.Length == 7 && fields[0] == "M" && Vector(fields[1], out var a) && Vector(fields[2], out var b))
                    point = (a+b)*.5;
                else if (fields.Length != 5 || fields[0] != "N" || !Vector(fields[1], out point)) return false;
                targets.Add(point);
            }
            if (reverse && !replay) targets.Add(dock);
            if (replay) targets.Reverse();
            return targets.Count > 0;
        }
    }
}
