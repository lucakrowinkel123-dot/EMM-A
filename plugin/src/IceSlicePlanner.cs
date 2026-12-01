using System;
using System.Collections.Generic;

namespace EMMA3.Client
{
    internal sealed class IceSliceProposal
    {
        internal int Plane;
        internal int[] Edges;
        internal double[] Work;
        internal double OrdinaryFinish, SlicedFinish;
    }

    internal static class IceSlicePlanner
    {
        internal static IceSliceProposal Propose(IList<MiningPlane> planes, FleetPlaneAllocation ordinary,
            int miners, double laneWidth, double laneHeight, bool allIce, int maxParts = 4)
        {
            if (miners < 2 || miners > 4 || !(laneWidth > 0) || !(laneHeight > 0)) return null;
            double baseline = 0;
            foreach (double value in ordinary.Work) baseline = Math.Max(baseline, value);
            if (baseline <= 0) return null;
            IceSliceProposal best = null;
            for (int planeIndex = 0; planeIndex < planes.Count; planeIndex++)
            {
                var plane = planes[planeIndex];
                if (plane.Ores.Count != 1 || allIce && !plane.Ores.Contains("Ice")) continue;
                var columns = ColumnWork(plane, laneWidth, laneHeight);
                if (columns.Length < 2) continue;
                double selected = 0;
                foreach (double column in columns) selected += column;
                if (selected <= 0 || !allIce && selected < baseline * 0.6) continue;
                var remainder = new Dictionary<int, double>();
                for (int i = 0; i < planes.Count; i++)
                {
                    if (i == planeIndex || ordinary.Components[i] < 0) continue;
                    int group = ordinary.Components[i];
                    remainder.TryGetValue(group, out double previous);
                    remainder[group] = previous + FleetPlaneAllocator.Weight(planes[i], laneWidth, laneHeight);
                }
                for (int parts = 2; parts <= Math.Min(miners, maxParts) && parts <= columns.Length; parts++)
                {
                    if (!TrySlice(columns, parts, out int[] edges, out double[] work)) continue;
                    var loads = new List<double>(remainder.Values);
                    loads.AddRange(work);
                    double score = FinishTime(loads, miners);
                    if (score > baseline * 0.75 || best != null && score >= best.SlicedFinish) continue;
                    best = new IceSliceProposal
                    { Plane = planeIndex, Edges = edges, Work = work, OrdinaryFinish = baseline, SlicedFinish = score };
                }
            }
            return best;
        }

        internal static bool TryPartition(MiningPlane original, int[] edges, double width, double height,
            List<MiningPlane> planes, List<int> parts, List<int> masks, double conflictDistance = 0)
        {
            int rows = (int)Math.Ceiling(original.Height / height), columns = (int)Math.Ceiling(original.Width / width);
            if (columns < 2 || rows < 1 || edges.Length < 3 || edges.Length > 5 || edges[0] != 0
                || edges[edges.Length - 1] != columns) return false;
            double step = (original.Width - width) / (columns - 1);
            if (!(step > 0) || (long)rows * columns > 100000) return false;
            var skipped = new HashSet<int>(original.SkipLanes);
            var borderPieces = new List<Tuple<MiningPlane, int, int>>();
            var totals = new double[edges.Length - 1];
            for (int slice = 0; slice < edges.Length - 1; slice++)
            {
                int first = edges[slice], last = edges[slice + 1];
                if (first < 0 || last > columns || first >= last) return false;
                for (int at = first; at < last;)
                {
                    int mask = ColumnMask(at, edges, step, conflictDistance);
                    int finish = at + 1;
                    while (finish < last && ColumnMask(finish, edges, step, conflictDistance) == mask) finish++;
                    int count = finish - at;
                    double partWidth = count == 1 ? width : width + (count - 1) * step;
                    if ((int)Math.Ceiling(partWidth / width) != count) return false;
                    var piece = new MiningPlane
                    {
                        IceBorderMask = mask, Width = partWidth, Height = original.Height, Depth = original.Depth,
                        Right = original.Right, Up = original.Up, Forward = original.Forward
                    };
                    piece.CornerA = original.CornerA + original.Right * (at * step);
                    piece.CornerB = piece.CornerA + original.Right * partWidth - original.Up * original.Height;
                    piece.Center = (piece.CornerA + piece.CornerB) * .5;
                    piece.Staging = original.Staging + (piece.Center - original.Center);
                    piece.Ores.UnionWith(original.Ores);
                    for (int row = 0; row < rows; row++)
                        for (int visit = 0; visit < count; visit++)
                        {
                            int col = at + ((row & 1) == 0 ? visit : count - 1 - visit);
                            int source = row * columns + ((row & 1) == 0 ? col : columns - 1 - col);
                            if (skipped.Contains(source)) piece.SkipLanes.Add(row * count + visit);
                            if (original.LaneDepths.Count > 0) piece.LaneDepths.Add(original.LaneDepths[source]);
                            if (original.LaneDestructionRanges.Count > 0) piece.LaneDestructionRanges.Add(original.LaneDestructionRanges[source]);
                        }
                    double weight = FleetPlaneAllocator.Weight(piece, width, height);
                    if (weight > 0)
                    {
                        totals[slice] += weight;
                        if (mask == 0) { planes.Add(piece); parts.Add(slice); masks.Add(0); }
                        else borderPieces.Add(Tuple.Create(piece, slice, mask));
                    }
                    at = finish;
                }
            }
            foreach (double value in totals) if (value <= 0) return false;
            foreach (var border in borderPieces)
            { planes.Add(border.Item1); parts.Add(border.Item2); masks.Add(border.Item3); }
            return true;
        }

        private static int ColumnMask(int column, int[] edges, double spacing, double clearance)
        {
            int mask = 0;
            for (int boundary = 1; boundary < edges.Length - 1; boundary++)
            {
                int edge = edges[boundary];
                int columnsApart = column < edge ? edge - column : column - edge + 1;
                if (columnsApart == 1 || columnsApart * spacing <= clearance + .01)
                    mask |= 1 << (boundary - 1);
            }
            return mask;
        }

        internal static double[] ColumnWork(MiningPlane plane, double width, double height)
        {
            int rows = (int)Math.Ceiling(plane.Height / height);
            int cols = (int)Math.Ceiling(plane.Width / width);
            if (rows < 1 || cols < 2 || (long)rows * cols > 100000) return new double[0];
            var answer = new double[cols];
            var skip = new HashSet<int>(plane.SkipLanes);
            for (int row = 0; row < rows; row++)
                for (int step = 0; step < cols; step++)
                {
                    int lane = row * cols + step;
                    int column = (row & 1) == 0 ? step : cols - 1 - step;
                    if (!skip.Contains(lane))
                        answer[column] += FleetPlaneAllocator.LaneWeight(plane, lane);
                }
            return answer;
        }

        internal static bool TrySlice(double[] weights, int count, out int[] edges, out double[] work)
        {
            edges = null;
            work = null;
            double bad = 0, good = 0;
            int nonempty = 0;
            foreach (double value in weights)
            {
                if (!(value >= 0 && value < double.PositiveInfinity)) return false;
                bad = Math.Max(bad, value);
                good += value;
                if (value > 0) nonempty++;
            }
            if (count < 2 || count > 4 || nonempty < count || double.IsInfinity(good)) return false;
            for (int i = 0; i < 52; i++)
            {
                double middle = bad + (good - bad) / 2;
                if (Required(weights, middle) > count) bad = middle;
                else good = middle;
            }
            edges = new int[count + 1];
            work = new double[count];
            edges[count] = weights.Length;
            int remaining = nonempty, part = 0;
            double sum = 0;
            for (int column = 0; column < weights.Length; column++)
            {
                double weight = weights[column];
                if (part < count - 1 && sum > 0
                    && (sum + weight > good || weight > 0 && remaining == count - part - 1))
                {
                    work[part++] = sum;
                    edges[part] = column;
                    sum = 0;
                }
                sum += weight;
                if (weight > 0) remaining--;
            }
            work[part] = sum;
            return part == count - 1 && sum > 0;
        }

        private static int Required(double[] weights, double limit)
        {
            int parts = 1;
            double sum = 0;
            foreach (double weight in weights)
            {
                if (sum + weight > limit) { parts++; sum = 0; }
                sum += weight;
            }
            return parts;
        }

        private static double FinishTime(List<double> jobs, int miners)
        {
            jobs.Sort((a, b) => b.CompareTo(a));
            var load = new double[miners];
            foreach (double job in jobs)
            {
                int next = 0;
                for (int i = 1; i < miners; i++) if (load[i] < load[next]) next = i;
                load[next] += job;
            }
            double top = 0;
            foreach (double time in load) top = Math.Max(time, top);
            return top;
        }
    }
}
