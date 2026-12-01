using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class RoutePlanner
    {
        // Fleet fallback uses one visibility graph for ALL obstacles. Chaining
        // individual box detours can send an earlier edge through a later box.
        // Radial workspace spokes still require actual voxel clearance. No
        // spoke or ordinary edge may cross another miner's reservation.
        private static List<Vector3D> FleetTransitPath(Vector3D from, Vector3D to,
            Vector3D fromGate, Vector3D toGate, BoundingBoxD asteroid,
            List<FleetPlaneAllocator.Volume> reserved, PlanningCancellation cancellation,
            OrganicVoxelRouter physical = null)
        {
            cancellation.ThrowIfCancellationRequested();
            RequireFleetClear(reserved, from, from, "transit start");
            RequireFleetClear(reserved, to, to, "transit destination");
            if (Vector3D.DistanceSquared(from, to) < 1e-10) return new List<Vector3D> { to };
            var nodes = new List<Vector3D> { from, to };
            int startGate = FleetNode(nodes, fromGate), endGate = FleetNode(nodes, toGate);
            BoundingBoxD outer = asteroid;
            BoundingBoxD expanded = asteroid; expanded.Inflate(5);
            foreach (Vector3D p in expanded.GetCorners()) FleetNode(nodes, p);
            foreach (var volume in reserved)
            {
                cancellation.ThrowIfCancellationRequested();
                outer.Include(FleetPlaneAllocator.Bounds(volume));
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                            FleetNode(nodes, volume.Center
                                + volume.Axis[0] * (x * (volume.Half[0] + 5))
                                + volume.Axis[1] * (y * (volume.Half[1] + 5))
                                + volume.Axis[2] * (z * (volume.Half[2] + 5)));
            }
            // An enclosing escape route also handles overlapping obstacle groups.
            outer.Inflate(5);
            foreach (Vector3D p in outer.GetCorners()) FleetNode(nodes, p);
            int n = nodes.Count;
            var distance = new double[n]; var prior = new int[n]; var visited = new bool[n]; var usable = new bool[n];
            for (int i = 0; i < n; i++)
            {
                distance[i] = double.MaxValue; prior[i] = -1;
                usable[i] = FleetPlaneAllocator.Clear(reserved, nodes[i], nodes[i]);
            }
            distance[0] = 0;
            for (int step = 0; step < n; step++)
            {
                cancellation.ThrowIfCancellationRequested();
                int best = -1;
                for (int i = 0; i < n; i++)
                    if (usable[i] && !visited[i] && distance[i] < double.MaxValue && (best < 0 || distance[i] < distance[best])) best = i;
                if (best < 0) break;
                if (best == 1)
                {
                    var path = new List<Vector3D>();
                    for (int at = 1; at != 0; at = prior[at]) path.Add(nodes[at]);
                    path.Reverse(); return path;
                }
                visited[best] = true;
                for (int next = 0; next < n; next++)
                {
                    if ((next & 63) == 0) cancellation.ThrowIfCancellationRequested();
                    if (!usable[next] || visited[next]) continue;
                    double cost = distance[best] + Vector3D.Distance(nodes[best], nodes[next]);
                    if (cost >= distance[next] || !FleetPlaneAllocator.Clear(reserved, nodes[best], nodes[next])) continue;
                    bool spoke = Pair(best, next, 0, startGate) || Pair(best, next, 1, endGate);
                    if (GeometrySafety.SegmentIntersectsBox(nodes[best], nodes[next], asteroid)
                        && (physical != null ? !physical.SegmentClear(nodes[best], nodes[next]) : !spoke)) continue;
                    distance[next] = cost; prior[next] = best;
                }
            }
            // Preserve the exact failing gate if that prevented a safe endpoint
            // connection. Never publish an unchecked straight fallback.
            RequireFleetClear(reserved, from, fromGate, "departure gate");
            RequireFleetClear(reserved, toGate, to, "arrival gate");
            throw new InvalidOperationException("No verified fleet detour from=" + FleetVector(from) + " to=" + FleetVector(to));
        }
        private static bool Pair(int a, int b, int c, int d) { return a == c && b == d || a == d && b == c; }
        private static int FleetNode(List<Vector3D> nodes, Vector3D point)
        {
            for (int i = 0; i < nodes.Count; i++) if (Vector3D.DistanceSquared(nodes[i], point) < 1e-10) return i;
            if (nodes.Count >= 1024) throw new InvalidOperationException("Fleet detour exceeds 1024 visibility nodes; route not published.");
            nodes.Add(point); return nodes.Count - 1;
        }
        private static void RequireFleetClear(IList<FleetPlaneAllocator.Volume> reserved, Vector3D from, Vector3D to, string segment, int radialMask = 0, int radialOwner = -1, MiningPlane radialPlane = null)
        {
            foreach (var volume in reserved)
                if (FleetPlaneAllocator.IntersectsSegment(volume, from, to)
                    && !AllowsMiningEntry(volume, radialOwner, radialPlane, radialMask))
                    throw new InvalidOperationException("Fleet " + segment + " crosses miner " + (volume.Owner + 1)
                        + " plane " + (volume.PlaneIndex + 1) + " from=" + FleetVector(from) + " to=" + FleetVector(to));
        }
        private static bool AllowsMiningEntry(FleetPlaneAllocator.Volume volume, int owner, MiningPlane target, int lease)
        {
            if (target == null) return false;
            if ((volume.BorderMask & lease) != 0) return true;
            // Adjacent pieces given to the same Miner can share a padded entry.
            // A separate reservation farther down the same line still blocks transit.
            return volume.Owner == owner && FleetPlaneAllocator.IntersectsSegment(volume, target.Center, target.Staging);
        }
        private static string FleetVector(Vector3D v)
        { return v.X.ToString("R", CultureInfo.InvariantCulture) + "," + v.Y.ToString("R", CultureInfo.InvariantCulture) + "," + v.Z.ToString("R", CultureInfo.InvariantCulture); }
        private static string FleetFailureDetails(MissionPlan plan, MissionPlan sortie, PlanningSnapshot snapshot, int miner)
        {
            var text = new StringBuilder("Fleet route diagnostic 0.9.61\n");
            text.AppendLine("Mission=" + plan.MissionId + " miner=" + (miner + 1) + " radius=" + snapshot.MinerRadius.ToString("R", CultureInfo.InvariantCulture));
            text.AppendLine("Departure=" + FleetVector(plan.MinerDeparturePosition));
            for (int i = 0; i < plan.Planes.Count; i++)
            {
                MiningPlane p = plan.Planes[i];
                text.AppendLine("Plane=" + (i+1) + " owner=" + (plan.FleetOwners[i]+1)
                    + " center=" + FleetVector(p.Center) + " staging=" + FleetVector(p.Staging)
                    + " right=" + FleetVector(p.Right) + " up=" + FleetVector(p.Up) + " forward=" + FleetVector(p.Forward)
                    + " width,height,depth=" + FleetVector(new Vector3D(p.Width,p.Height,p.Depth)));
                text.AppendLine("LaneDepths=" + string.Join(",", p.LaneDepths.ConvertAll(d => d.ToString("R", CultureInfo.InvariantCulture))) + " skipped=" + string.Join(",", p.SkipLanes));
            }
            for (int i = 0; i < sortie.MinerRoute.Count; i++)
                text.AppendLine("Segment=" + (i+1) + " kind=" + sortie.MinerRoute[i].Kind + " to=" + FleetVector(sortie.MinerRoute[i].Position));
            return text.ToString();
        }
    }
}
