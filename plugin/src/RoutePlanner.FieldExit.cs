using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace EMMA3.Client
{
    // Enumerate the game's voxel-only registry in short main-thread slices. A registry mutation
    // invalidates its enumerator; restart on a fresh generation without mixing partial snapshots.
    internal sealed class FieldBoundsCapture<T> : IDisposable
    {
        private readonly Func<IEnumerator<T>> open;
        private readonly Func<T,BoundingBoxD?> read;
        private IEnumerator<T> cursor;
        private int restarts;
        internal readonly List<BoundingBoxD> Boxes = new List<BoundingBoxD>();

        internal FieldBoundsCapture(Func<IEnumerator<T>> open, Func<T,BoundingBoxD?> read)
        { this.open = open; this.read = read; }

        internal bool Pump()
        {
            if (cursor == null) cursor = open();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 64; i++)
            {
                bool more;
                try { more = cursor.MoveNext(); }
                catch (InvalidOperationException)
                {
                    Dispose(); Boxes.Clear();
                    if (++restarts > 12) throw new InvalidOperationException("Loaded asteroid registry is changing. Request a fresh field preview when stable.");
                    return false;
                }
                if (!more) { Dispose(); return true; }
                var box = read(cursor.Current);
                if (box.HasValue) Boxes.Add(box.Value);
                if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= System.Diagnostics.Stopwatch.Frequency / 1000) break;
            }
            return false;
        }

        public void Dispose() { cursor?.Dispose(); cursor = null; }
    }

    // Each frame asks the game spatial index for at most one short section of a leg,
    // then examines at most 64 references. This also bounds a dense individual section.
    internal sealed class FieldLegScan<T>
    {
        private readonly Vector3D start, end;
        private readonly double clearance;
        private readonly Action<BoundingBoxD,List<T>> query;
        private readonly Func<T,BoundingBoxD?> bounds;
        private readonly List<T> candidates = new List<T>();
        private readonly int sections;
        private int section, next;
        internal bool Done { get; private set; }
        internal bool Blocked { get; private set; }
        internal Vector3D Start => start;
        internal Vector3D End => end;
        internal double Remaining(Vector3D position)
        {
            return Vector3D.Distance(end,FieldHopGeometry.Project(start,end,position));
        }
        internal readonly long StartedUtc = DateTime.UtcNow.Ticks;

        internal FieldLegScan(Vector3D start, Vector3D end, double clearance,
            Action<BoundingBoxD,List<T>> query, Func<T,BoundingBoxD?> bounds)
        {
            this.start=start; this.end=end; this.clearance=clearance; this.query=query; this.bounds=bounds;
            sections = Math.Max(1,checked((int)Math.Ceiling(Vector3D.Distance(start,end)/16000)));
        }

        internal bool Covers(Vector3D current, double margin)
        {
            return margin>=0 && Vector3D.DistanceSquared(current,FieldHopGeometry.Project(start,end,current))<=margin*margin;
        }

        internal void Pump()
        {
            if (Done) return;
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            if (next == candidates.Count)
            {
                if (section == sections) { Done=true; return; }
                var a=Vector3D.Lerp(start,end,(double)section/sections);
                var b=Vector3D.Lerp(start,end,(double)++section/sections);
                var range=new BoundingBoxD(Vector3D.Min(a,b),Vector3D.Max(a,b)); range.Inflate(clearance);
                candidates.Clear(); query(range,candidates); next=0;
            }
            for (int i=0; i<64 && next<candidates.Count; i++)
            {
                var live=bounds(candidates[next++]);
                if (live.HasValue)
                {
                    var exclusion=live.Value; exclusion.Inflate(clearance);
                    if (GeometrySafety.SegmentIntersectsBox(start,end,exclusion)) { Blocked=Done=true; return; }
                }
                if (System.Diagnostics.Stopwatch.GetTimestamp()-tick >= System.Diagnostics.Stopwatch.Frequency/1000) break;
            }
            if (next==candidates.Count && section==sections) Done=true;
        }
    }

    internal static class FieldDockFrame
    {
        // Published positions have centimetre precision; axes have six decimal places.
        // Validate the live hardware projection, then retain the trip's exact recorded strings.
        internal static void Validate(BridgeDocument bridge, MatrixD final, Vector3D forward, double clearance, bool rolling)
        {
            Vector3D approach = final.Translation + forward * Math.Max(75, clearance);
            if (!(clearance > 0 && clearance < double.MaxValue) || !final.Translation.IsValid() || !approach.IsValid()
                || !forward.IsValid() || Math.Abs(forward.LengthSquared() - 1) > 0.000002 || !Axes(final.Forward, final.Up))
                throw new InvalidOperationException("Carrier docking geometry is unavailable.");
            if (!rolling) return;
            Vector3D savedApproach, savedFinal, savedForward, savedUp;
            if (!Read(bridge.Get("homeDockPose1"), out savedApproach) || !Read(bridge.Get("homeDockFinal"), out savedFinal)
                || !Read(bridge.Get("homeDockRemoteForward"), out savedForward) || !Read(bridge.Get("homeDockRemoteUp"), out savedUp)
                || !Axes(savedForward, savedUp)
                || Vector3D.DistanceSquared(savedApproach, approach) > 0.02 * 0.02
                || Vector3D.DistanceSquared(savedFinal, final.Translation) > 0.02 * 0.02
                || Vector3D.DistanceSquared(savedForward, final.Forward) > 0.000002 * 0.000002
                || Vector3D.DistanceSquared(savedUp, final.Up) > 0.000002 * 0.000002)
                throw new InvalidOperationException("The recorded docking frame no longer matches the carrier hardware and berth.");
        }

        private static bool Axes(Vector3D forward, Vector3D up)
        {
            return forward.IsValid() && up.IsValid() && Math.Abs(forward.LengthSquared() - 1) <= 0.000002
                && Math.Abs(up.LengthSquared() - 1) <= 0.000002 && Math.Abs(Vector3D.Dot(forward, up)) <= 0.000002;
        }

        private static bool Read(string raw, out Vector3D value)
        {
            value = Vector3D.Zero;
            string[] parts = raw.Split(':');
            double x, y, z;
            if (parts.Length != 3 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) return false;
            value = new Vector3D(x, y, z);
            return value.IsValid();
        }
    }

    internal static class FieldHopGeometry
    {
        internal static bool TryRequestIndex(string[] fields,bool rolling,string serial,string response,int count,out int index)
        {
            index=-1;
            int position=rolling ? 2 : 1;
            return count>=2 && count<=128 && serial.Length!=0 && fields.Length==position+2 && fields[0]==serial
                && (!rolling || fields[1]==response) && int.TryParse(fields[position],out index) && index>=0 && index<=count+1;
        }

        internal static string Point(int index, int count)
        {
            if (index < 0 || index > count + 1 || count < 2 || count > 128) return null;
            return index == count ? "homeDockPose1" : index == count + 1 ? "homeDockFinal" : "homeWaypoint" + index;
        }

        internal static string Origin(string phase, int index, int count)
        {
            if (Point(index,count) == null) return null;
            if (phase == "out" || phase == "dock" && index == count + 1) return Point(index-1,count);
            return phase == "back" ? Point(index+1,count) : null;
        }

        internal static Vector3D Project(Vector3D origin, Vector3D end, Vector3D current)
        {
            var line = end - origin;
            double lengthSquared = line.LengthSquared();
            if (lengthSquared <= 1e-12) return origin;
            double fraction = Math.Max(0, Math.Min(1, Vector3D.Dot(current-origin,line) / lengthSquared));
            return origin + fraction * line;
        }

        internal static double PreviewClearance(double required)
        {
            if (!(required > 0) || double.IsInfinity(required))
                throw new InvalidOperationException("Carrier turn envelope is unavailable.");
            // A tenth of a metre of extra headroom covers numerical changes as game transforms rotate.
            return Math.Ceiling(required * 10) / 10 + 0.1;
        }

        internal static bool Visible(BoundingBoxD box, Vector3D sensor, double range)
        {
            return range==0 || Vector3D.DistanceSquared(sensor,Vector3D.Clamp(sensor,box.Min,box.Max))<=range*range;
        }

        // Every corner of the AABB-inflated corridor must be inside the sensor sphere.
        // A canonical start displaced by hull rotation consumes that much sensor range.
        internal static Vector3D Horizon(Vector3D start, Vector3D end, Vector3D sensor, double range, double clearance)
        {
            if (range==0) return end;
            var delta=end-start;
            double length=delta.Length();
            if (length==0) return end;
            var unit=delta/length;
            var abs=Vector3D.Abs(unit);
            double radius=Math.Max(0,range-Vector3D.Distance(sensor,start)-.02);
            double support=clearance*(abs.X+abs.Y+abs.Z);
            double reach=radius*radius-3*clearance*clearance;
            if (reach<=0) return start;
            double along=Math.Sqrt(support*support+reach)-support;
            return along>=length ? end : start+unit*along;
        }

        internal static bool FitsPlan(double planned, double required)
        {
            return required > 0 && required <= planned && !double.IsInfinity(planned);
        }
    }

    internal sealed class FieldRoute
    {
        public readonly List<Vector3D> Waypoints = new List<Vector3D>();
        public int OutsideIndex;
        // The farthest mapped reference defines the field boundary. Only references assigned
        // to actual navigation waypoints below are asteroids selected for a flight command.
        public BoundingBoxD? ReferenceBox;
        public readonly Dictionary<int, BoundingBoxD> HopReferences = new Dictionary<int, BoundingBoxD>();
        public int SearchVisits, VisibleCount;
        public string Strategy;
        public bool Partial;

        internal static bool PastKnownExit(Vector3D position, Vector3D origin, Vector3D exit, Vector3D approach)
        {
            return Vector3D.Dot(position - exit, approach - origin) >= 0;
        }
    }

    internal sealed partial class RoutePlanner
    {
        internal static FieldRoute BuildRollingField(Vector3D origin,Vector3D destination,IList<BoundingBoxD> world,
            double clearance,double range,PlanningCancellation cancellation=null,int visitBudget=3000000)
        {
            BuildStationLine(origin,destination);
            if (world==null || !(clearance>=0) || double.IsInfinity(clearance) || !(range>=0) || double.IsInfinity(range))
                throw new InvalidOperationException("Invalid field visibility or clearance.");
            var rocks=new List<BoundingBoxD>();
            var exclusions=new List<BoundingBoxD>();
            foreach(var box in world)
            {
                cancellation?.ThrowIfCancellationRequested();
                if(!box.Min.IsValid() || !box.Max.IsValid() || box.Min.X>box.Max.X || box.Min.Y>box.Max.Y || box.Min.Z>box.Max.Z)
                    throw new InvalidOperationException("An asteroid has invalid bounds.");
                if (!FieldHopGeometry.Visible(box,origin,range)) continue;
                var inflated=box; inflated.Inflate(clearance);
                if (inflated.Contains(origin)!=ContainmentType.Disjoint || inflated.Contains(destination)!=ContainmentType.Disjoint)
                    throw new InvalidOperationException("A haul endpoint is inside a visible asteroid clearance envelope.");
                rocks.Add(box); exclusions.Add(inflated);
            }
            var search=new FieldPassage(exclusions.ToArray(),cancellation,visitBudget);
            var route=new FieldRoute { VisibleCount=rocks.Count, OutsideIndex=-1 };
            var towards=Vector3D.Normalize(destination-origin);
            double distance=Vector3D.Distance(origin,destination), scoutRange=0, bestRemaining=distance, bestLeg=0;
            int scout=-1, best=-1;
            var bestPoint=origin;
            for (int i=0;i<rocks.Count;i++)
            {
                search.CountVisit();
                var offset=rocks[i].Center-origin;
                double ahead=Vector3D.Dot(offset,towards), radius=offset.Length();
                if (ahead<=0 || ahead>=distance || radius*radius>2*ahead*ahead) continue;
                var approach=FieldApproach(origin,exclusions[i]);
                double leg=Vector3D.Distance(approach,origin), remaining=Vector3D.Distance(approach,destination);
                // Exclude a rock at whose stand-off we are already stopped. Reacquiring
                // it on the next request cannot authorize an endless sequence of tiny hops.
                if (leg<8 || remaining>=distance-1 || FieldHopGeometry.Horizon(origin,approach,origin,range,clearance)!=approach
                    || search.FirstHit(origin,rocks[i].Center)!=i || search.FirstHit(origin,approach)>=0) continue;
                if (scout<0 || radius>scoutRange || radius==scoutRange && CompareFieldBoxes(rocks[i],rocks[scout])<0)
                { scout=i; scoutRange=radius; }
                if (best<0 || remaining<bestRemaining || remaining==bestRemaining && (leg<bestLeg
                    || leg==bestLeg && CompareFieldBoxes(rocks[i],rocks[best])<0))
                { best=i; bestRemaining=remaining; bestLeg=leg; bestPoint=approach; }
            }
            route.Waypoints.Add(origin);
            var horizon=FieldHopGeometry.Horizon(origin,destination,origin,range,clearance);
            if (Vector3D.DistanceSquared(origin,horizon)<1) throw new InvalidOperationException("The Carrier clearance exceeds its visible flight window.");
            if (scout>=0)
            {
                route.ReferenceBox=rocks[scout];
                double length=Math.Min(.9*scoutRange,Vector3D.Distance(origin,horizon));
                var direct=length>=distance ? destination : origin+towards*length;
                if (search.FirstHit(origin,direct)<0)
                { route.Strategy=direct==destination ? "destination" : "direct90"; AddFieldPoint(route.Waypoints,direct); }
                else
                { route.Strategy="asteroid"; route.HopReferences.Add(1,rocks[best]); AddFieldPoint(route.Waypoints,bestPoint); }
            }
            else if (search.FirstHit(origin,horizon)<0)
            {
                // Destination is the nominal guidance target. A finite sensor grants
                // travel only over the separately certified, continuously updated horizon.
                route.Strategy="destination";
                AddFieldPoint(route.Waypoints,destination);
            }
            else
            {
                route.Strategy="local-detour";
                search.AppendLocalPassage(route.Waypoints,horizon);
                for(int i=1;i<route.Waypoints.Count;i++)
                    if(FieldHopGeometry.Horizon(origin,route.Waypoints[i],origin,range,clearance)!=route.Waypoints[i])
                        throw new InvalidOperationException("The obstacle detour leaves the verified sensor window.");
            }
            route.Partial=route.Waypoints[route.Waypoints.Count-1]!=destination;
            route.SearchVisits=search.Visits;
            return route;
        }

        internal static FieldRoute BuildFieldExit(Vector3D origin, Vector3D destination, IList<BoundingBoxD> asteroids,
            double clearance, PlanningCancellation cancellation = null, int visitBudget = 3000000)
        {
            BuildStationLine(origin, destination);
            if (asteroids == null || double.IsNaN(clearance) || double.IsInfinity(clearance) || clearance < 0)
                throw new InvalidOperationException("Field route needs valid asteroid bounds and clearance.");
            var exclusions = new BoundingBoxD[asteroids.Count];
            var candidates = new List<int>();
            var progress = new double[asteroids.Count];
            double distance = Vector3D.Distance(origin, destination);
            Vector3D direction = (destination - origin) / distance;
            BoundingBoxD? reference = null;
            double farthest = 0, fieldFarPlane = 0;
            for (int i = 0; i < asteroids.Count; i++)
            {
                cancellation?.ThrowIfCancellationRequested();
                var box = asteroids[i];
                if (!box.Min.IsValid() || !box.Max.IsValid() || box.Min.X > box.Max.X || box.Min.Y > box.Max.Y || box.Min.Z > box.Max.Z)
                    throw new InvalidOperationException("An asteroid has invalid bounds.");
                var exclusion = box;
                exclusion.Inflate(clearance);
                if (!exclusion.Min.IsValid() || !exclusion.Max.IsValid()
                    || exclusion.Contains(origin) != ContainmentType.Disjoint || exclusion.Contains(destination) != ContainmentType.Disjoint)
                    throw new InvalidOperationException("A haul endpoint is inside an asteroid clearance envelope.");
                exclusions[i] = exclusion;
                Vector3D delta = box.Center - origin;
                double forward = Vector3D.Dot(delta, direction);
                if (forward <= 0 || forward >= distance) continue;
                progress[i] = forward;
                candidates.Add(i);
                if (delta.LengthSquared() > 2 * forward * forward) continue;
                double extent = Vector3D.Dot(Vector3D.Abs(direction), exclusion.HalfExtents);
                fieldFarPlane = Math.Max(fieldFarPlane, forward + extent + 10);
                if (forward > farthest || forward == farthest && reference.HasValue && CompareFieldBoxes(box, reference.Value) < 0)
                { farthest = forward; reference = box; }
            }

            var search = new FieldPassage(exclusions, cancellation, visitBudget);
            var route = new FieldRoute { ReferenceBox = reference };
            route.Waypoints.Add(origin);
            if (reference.HasValue)
            {
                candidates.Sort((i,j) =>
                {
                    int byProgress = progress[j].CompareTo(progress[i]);
                    return byProgress != 0 ? byProgress : CompareFieldBoxes(asteroids[i], asteroids[j]);
                });
                var visited = new HashSet<int>();
                var positions = new HashSet<Vector3D> { origin };
                var local = new List<Vector3D>();
                int nextLocal = 0;
                while (true)
                {
                    Vector3D current = route.Waypoints[route.Waypoints.Count - 1];
                    Vector3D toward = Vector3D.Normalize(destination - current);
                    double at = Vector3D.Dot(current - origin, direction);
                    Vector3D next = Vector3D.Zero;
                    int choice = -1;
                    foreach (int i in candidates)
                    {
                        search.CountVisit();
                        if (progress[i] <= at + 1) continue;
                        Vector3D offset = asteroids[i].Center - current;
                        double ahead = Vector3D.Dot(offset, toward);
                        if (ahead <= 0 || offset.LengthSquared() > 2 * ahead * ahead) continue;
                        double extent = Vector3D.Dot(Vector3D.Abs(direction), exclusions[i].HalfExtents);
                        fieldFarPlane = Math.Max(fieldFarPlane, progress[i] + extent + 10);
                        if (progress[i] > farthest)
                        {
                            farthest = progress[i];
                            route.ReferenceBox = asteroids[i];
                        }
                        if (choice >= 0 || visited.Contains(i)) continue;
                        // Approach the near face on the bearing from the ship to the rock.
                        // A blocked approach is skipped: the hidden rock is never a routing goal.
                        Vector3D approach = FieldApproach(current, exclusions[i]);
                        if (Vector3D.Dot(approach - current, direction) <= 1
                            || search.FirstHit(current, asteroids[i].Center) != i || search.FirstHit(current, approach) >= 0) continue;
                        choice = i;
                        next = approach;
                    }
                    if (fieldFarPlane >= distance)
                        throw new InvalidOperationException("The station approach is not beyond the known forward asteroid field.");

                    if (choice >= 0)
                    {
                        visited.Add(choice);
                        local.Clear(); nextLocal = 0;
                    }
                    else
                    {
                        if (nextLocal == local.Count)
                        {
                            local.Clear(); local.Add(current);
                            search.AppendLocalPassage(local, destination);
                            nextLocal = 1;
                        }
                        next = local[nextLocal++];
                    }

                    double nextAt = Vector3D.Dot(next - origin, direction);
                    if (nextAt >= fieldFarPlane)
                    {
                        // Both parts lie on the already verified segment. Merely reaching a
                        // selected rock's near face is never evidence that the field is behind us.
                        Vector3D exit = Vector3D.Lerp(current, next, (fieldFarPlane - at) / (nextAt - at));
                        AddFieldPoint(route.Waypoints, exit);
                        route.OutsideIndex = route.Waypoints.Count - 1;
                        break;
                    }
                    if (!positions.Add(next))
                        throw new InvalidOperationException("Field hopping returned to an earlier waypoint without clearing the known field.");
                    AddFieldPoint(route.Waypoints, next);
                    if (choice >= 0) route.HopReferences.Add(route.Waypoints.Count - 1, asteroids[choice]);
                }
            }
            search.Append(route.Waypoints, destination);
            route.SearchVisits = search.Visits;
            return route;
        }

        private static Vector3D FieldApproach(Vector3D current, BoundingBoxD exclusion)
        {
            // Place the waypoint five metres outside the actual inflated face, including
            // on oblique approaches. The recorded centimetre coordinates retain clearance.
            exclusion.Inflate(5);
            Vector3D offset = current - exclusion.Center;
            double fraction = double.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                double component = Math.Abs(offset.GetDim(axis));
                if (component > 0) fraction = Math.Min(fraction, exclusion.HalfExtents.GetDim(axis) / component);
            }
            return exclusion.Center + offset * fraction;
        }

        private static void AddFieldPoint(List<Vector3D> points, Vector3D point)
        {
            if (points.Count >= 128) throw new InvalidOperationException("Verified passage needs more than 128 published flight points.");
            points.Add(point);
        }

        private static int CompareFieldBoxes(BoundingBoxD a, BoundingBoxD b)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                int cmp = a.Min.GetDim(axis).CompareTo(b.Min.GetDim(axis));
                if (cmp != 0) return cmp;
                cmp = a.Max.GetDim(axis).CompareTo(b.Max.GetDim(axis));
                if (cmp != 0) return cmp;
            }
            return 0;
        }

        // Request-local balanced bounds tree. Only the first obstruction and obstacles connected
        // to it contribute candidates. No global corner graph or obstacle-pair matrix is built.
        private sealed class FieldPassage
        {
            private struct Branch
            {
                public BoundingBoxD Box;
                public int Left, Right, Item;
            }
            private struct Open : IComparable<Open>
            {
                public Vector3D Point;
                public double Cost, Estimate;
                public int Sequence;
                public int CompareTo(Open other)
                {
                    int c = Estimate.CompareTo(other.Estimate);
                    return c == 0 ? Sequence.CompareTo(other.Sequence) : c;
                }
            }

            private readonly BoundingBoxD[] boxes;
            private readonly int[] order;
            private readonly Branch[] tree;
            private readonly PlanningCancellation cancellation;
            private readonly Dictionary<int, BoundingBoxD> clusters = new Dictionary<int, BoundingBoxD>();
            private readonly int visitBudget;
            private int treeSize;
            internal int Visits { get; private set; }

            internal FieldPassage(BoundingBoxD[] boxes, PlanningCancellation cancellation, int visitBudget)
            {
                this.boxes = boxes;
                this.cancellation = cancellation;
                this.visitBudget = visitBudget;
                order = new int[boxes.Length];
                tree = new Branch[checked(Math.Max(1, 2 * boxes.Length))];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                if (boxes.Length > 0) Build(0, order.Length);
            }

            private int Build(int start, int length)
            {
                cancellation?.ThrowIfCancellationRequested();
                int node = treeSize++;
                var bound = boxes[order[start]];
                for (int i = 1; i < length; i++) bound.Include(boxes[order[start + i]]);
                var branch = new Branch { Box = bound, Item = -1 };
                if (length == 1) branch.Item = order[start];
                else
                {
                    var span = bound.Max - bound.Min;
                    int axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
                    Array.Sort(order, start, length, Comparer<int>.Create((a,b) =>
                    {
                        int cmp = boxes[a].Center.GetDim(axis).CompareTo(boxes[b].Center.GetDim(axis));
                        return cmp == 0 ? CompareFieldBoxes(boxes[a], boxes[b]) : cmp;
                    }));
                    int half = length / 2;
                    branch.Left = Build(start, half);
                    branch.Right = Build(start + half, length - half);
                }
                tree[node] = branch;
                return node;
            }

            internal void CountVisit()
            {
                if ((++Visits & 63) == 0) cancellation?.ThrowIfCancellationRequested();
                if (Visits > visitBudget) throw new InvalidOperationException("Asteroid passage search reached its work budget. No flight leg was authorized.");
            }

            internal int FirstHit(Vector3D start, Vector3D end)
            {
                int hit = -1; double nearest = 1;
                if (treeSize > 0) Trace(0, start, end - start, ref hit, ref nearest);
                return hit;
            }

            private void Trace(int node, Vector3D start, Vector3D delta, ref int hit, ref double nearest)
            {
                CountVisit();
                var b = tree[node];
                double entry = 0, leave = nearest;
                for (int axis = 0; axis < 3; axis++)
                {
                    double d = delta.GetDim(axis), p = start.GetDim(axis), low = b.Box.Min.GetDim(axis), high = b.Box.Max.GetDim(axis);
                    if (Math.Abs(d) < 1e-12) { if (p < low || p > high) return; continue; }
                    double first = (low - p) / d, last = (high - p) / d;
                    entry = Math.Max(entry, Math.Min(first, last));
                    leave = Math.Min(leave, Math.Max(first, last));
                    if (entry > leave) return;
                }
                if (b.Item >= 0)
                {
                    if (hit < 0 || entry < nearest || entry == nearest && CompareFieldBoxes(boxes[b.Item], boxes[hit]) < 0)
                    { hit = b.Item; nearest = entry; }
                    return;
                }
                Trace(b.Left, start, delta, ref hit, ref nearest);
                Trace(b.Right, start, delta, ref hit, ref nearest);
            }

            private void Neighbours(int node, BoundingBoxD area, HashSet<int> seen, Queue<int> pending)
            {
                CountVisit();
                var b = tree[node];
                if (!b.Box.Intersects(area)) return;
                if (b.Item < 0)
                { Neighbours(b.Left, area, seen, pending); Neighbours(b.Right, area, seen, pending); }
                else if (seen.Add(b.Item)) pending.Enqueue(b.Item);
            }

            private BoundingBoxD Cluster(int first)
            {
                if (clusters.TryGetValue(first, out var bound)) return bound;
                var seen = new HashSet<int> { first };
                var pending = new Queue<int>(); pending.Enqueue(first);
                bound = boxes[first];
                while (pending.Count != 0)
                {
                    var member = boxes[pending.Dequeue()];
                    bound.Include(member);
                    member.Inflate(5);
                    Neighbours(0, member, seen, pending);
                }
                foreach (var member in seen) clusters[member] = bound;
                return bound;
            }

            internal void AppendLocalPassage(List<Vector3D> output, Vector3D destination)
            {
                var start = output[output.Count - 1];
                int obstacle = FirstHit(start, destination);
                if (obstacle < 0) { AddFieldPoint(output, destination); return; }
                var axis = Vector3D.Normalize(destination - start);
                double length = Vector3D.Distance(start, destination);
                Vector3D localExit;
                do
                {
                    var cluster = Cluster(obstacle);
                    double far = Vector3D.Dot(cluster.Center - start, axis) + Vector3D.Dot(cluster.HalfExtents, Vector3D.Abs(axis)) + 10;
                    localExit = far >= length ? destination : start + axis * far;
                    obstacle = FirstHit(localExit, localExit);
                } while (obstacle >= 0);
                // Plan around the first blocking cluster only. After each clear leg, reconsider
                // asteroid visibility from the new position instead of committing to a distant rock.
                Append(output, localExit);
            }

            internal void Append(List<Vector3D> output, Vector3D goal)
            {
                cancellation?.ThrowIfCancellationRequested();
                var start = output[output.Count-1];
                var frontier = new SortedSet<Open> { new Open { Point = start } };
                var costs = new Dictionary<Vector3D,double> { [start] = 0 };
                var parent = new Dictionary<Vector3D,Vector3D>();
                int sequence = 0, pops = 0;
                while (frontier.Count != 0)
                {
                    cancellation?.ThrowIfCancellationRequested();
                    if (++pops > 8192) throw new InvalidOperationException("Field detour search reached its candidate budget.");
                    var from = frontier.Min; frontier.Remove(from);
                    if (from.Cost != costs[from.Point]) continue;
                    int obstacle = FirstHit(from.Point, goal);
                    if (obstacle < 0)
                    {
                        var path = new List<Vector3D> { goal };
                        for (var at = from.Point; at != start; at = parent[at]) path.Add(at);
                        path.Reverse();
                        for (int i = 0; i < path.Count;)
                        {
                            int farthest = path.Count-1;
                            while (farthest > i && FirstHit(output[output.Count-1], path[farthest]) >= 0) farthest--;
                            // All parent edges were checked against this same immutable snapshot.
                            AddFieldPoint(output, path[farthest]);
                            i = farthest + 1;
                        }
                        return;
                    }
                    var seen = new HashSet<int> { obstacle };
                    var pending = new Queue<int>(); pending.Enqueue(obstacle);
                    while (pending.Count > 0)
                    {
                        int item = pending.Dequeue();
                        var combined = Cluster(item);
                        AddPortals(boxes[item]);
                        if (combined != boxes[item]) AddPortals(combined);
                    }

                    void AddPortals(BoundingBoxD box)
                    {
                        box.Inflate(5);
                        // Corners and edge centres allow stepping to either side, around a touching
                        // cluster, or back out of a concavity when straight-ahead progress is blocked.
                        for (int x=0; x<3; x++) for (int y=0; y<3; y++) for (int z=0; z<3; z++)
                        {
                            if ((x==1 ? 1 : 0)+(y==1 ? 1 : 0)+(z==1 ? 1 : 0)>1) continue;
                            var point = new Vector3D(x==0?box.Min.X:x==1?box.Center.X:box.Max.X,
                                y==0?box.Min.Y:y==1?box.Center.Y:box.Max.Y, z==0?box.Min.Z:z==1?box.Center.Z:box.Max.Z);
                            double cost = from.Cost + Vector3D.Distance(from.Point,point);
                            if (costs.TryGetValue(point,out double best) && cost >= best - .00001) continue;
                            int blocked = FirstHit(from.Point,point);
                            if (blocked >= 0) { if (seen.Add(blocked)) pending.Enqueue(blocked); continue; }
                            parent[point] = from.Point; costs[point] = cost;
                            frontier.Add(new Open {Point=point,Cost=cost,Estimate=cost+Vector3D.Distance(point,goal),Sequence=++sequence});
                        }
                    }
                }
                throw new InvalidOperationException("No verified passage through the known asteroid boxes.");
            }
        }

        internal static FieldRoute BuildStationLine(Vector3D origin, Vector3D stationApproach)
        {
            if (!origin.IsValid() || !stationApproach.IsValid() || Vector3D.DistanceSquared(origin, stationApproach) < 1)
                throw new InvalidOperationException("Station transit needs two distinct, valid endpoints");
            var route = new FieldRoute();
            route.Waypoints.Add(origin);
            route.Waypoints.Add(stationApproach);
            return route;
        }
    }
}
