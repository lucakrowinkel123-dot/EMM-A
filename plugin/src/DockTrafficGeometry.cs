using System;
using System.Collections.Generic;
using VRageMath;

namespace EMMA3.Client
{
    internal static class DockTrafficGeometry
    {
        internal const double BubbleRadius = 100;
        internal const double HalfTunnel = 12.5;

        private struct Segment
        {
            public Vector3D From, To;
        }

        internal static bool TryCheckTunnels(IList<Vector3D> lead, IList<Vector3D> follower, Vector3D center, out bool overlap)
            => TryCheck(lead, HalfTunnel, follower, HalfTunnel, center, true, out overlap);

        // Route centerlines are clipped to the bubble before computing conflicts.
        // The radii may include larger craft and stopping envelopes than nominal.
        internal static bool TryCheck(IList<Vector3D> lead, double leadRadius, IList<Vector3D> follower,
            double followerRadius, Vector3D center, out bool overlap)
            => TryCheck(lead, leadRadius, follower, followerRadius, center, false, out overlap);

        private static bool TryCheck(IList<Vector3D> lead, double leadRadius, IList<Vector3D> follower,
            double followerRadius, Vector3D center, bool allowInnerLead, out bool overlap)
        {
            overlap = true;
            if (!center.IsValid() || !ValidRoute(lead) || !ValidRoute(follower)
                || !(leadRadius >= HalfTunnel && leadRadius < 1000)
                || !(followerRadius >= HalfTunnel && followerRadius < 1000))
                return false;
            var a = Outside(lead, center);
            var b = Outside(follower, center);
            if (b.Count == 0 || a.Count == 0 && !allowInnerLead) return false;
            double spacing = leadRadius + followerRadius;
            foreach (Segment x in a)
                foreach (Segment y in b)
                    if (DistanceSquared(x, y) <= spacing * spacing + 1e-8) return true;
            overlap = false;
            return true;
        }

        internal static bool TryHoldingPoint(IList<Vector3D> approach, Vector3D center,
            double hullRadius, double speed, double braking, out Vector3D hold)
            => TryHoldingPoint(approach, center, hullRadius, speed, braking, out hold, out _);

        private static bool TryHoldingPoint(IList<Vector3D> approach, Vector3D center,
            double hullRadius, double speed, double braking, out Vector3D hold, out int end)
        {
            hold = Vector3D.Zero;
            end = 0;
            if (!ValidRoute(approach) || !center.IsValid() || !(hullRadius >= HalfTunnel && hullRadius < 1000)
                || !(speed >= 0 && speed < 10000) || !(braking > 0 && braking < 10000)) return false;
            if (Vector3D.DistanceSquared(approach[0], center) <= BubbleRadius * BubbleRadius) return false;
            double travelled = 0;
            double stopDistance = speed * speed / (2 * braking) + speed + 1;
            for (int i = 1; i < approach.Count; i++)
            {
                var segment = new Segment { From = approach[i - 1], To = approach[i] };
                Vector3D direction = segment.To - segment.From;
                double length = direction.Length();
                if (InsideInterval(segment, center, BubbleRadius, out double first, out _))
                {
                    if (travelled + length * first < stopDistance) return false;
                    hold = segment.From + direction * first;
                    end = i;
                    return true;
                }
                travelled += length;
            }
            return false;
        }

        internal static bool TryRemaining(IList<Vector3D> path, Vector3D position, double tolerance, out List<Vector3D> remaining)
        {
            remaining = null;
            if (!ValidRoute(path) || !position.IsValid() || !(tolerance > 0) || tolerance > 10) return false;
            for (int i = 1; i < path.Count; i++)
            {
                var segment = new Segment { From = path[i - 1], To = path[i] };
                if (PointDistance(position, segment) > tolerance * tolerance) continue;
                remaining = new List<Vector3D> { position };
                for (int j = i; j < path.Count; j++) if (remaining[remaining.Count - 1] != path[j]) remaining.Add(path[j]);
                return remaining.Count >= 2;
            }
            return false;
        }

        internal static bool TryScopedReturn(IList<Vector3D> approach, Vector3D position, Vector3D center,
            double radius, double speed, double braking, out List<Vector3D> route, out int holdIndex)
        {
            route = null;
            holdIndex = 0;
            if (!position.IsValid() || !TryHoldingPoint(approach, center, radius, speed, braking, out var hold, out int end))
                return false;
            var outer = new List<Vector3D>();
            for (int i = 0; i < end; i++) outer.Add(approach[i]);
            if (outer[outer.Count - 1] != hold) outer.Add(hold);
            if (!TryRemaining(outer, position, 4, out var remaining)) return false;
            if (Vector3D.DistanceSquared(position, center) <= BubbleRadius * BubbleRadius) return false;
            double distanceToHold = 0;
            for (int i = 1; i < remaining.Count; i++)
            {
                if (PointDistance(center, new Segment { From = remaining[i - 1], To = remaining[i] }) < BubbleRadius * BubbleRadius - 1e-5)
                    return false;
                distanceToHold += Vector3D.Distance(remaining[i - 1], remaining[i]);
            }
            if (distanceToHold < speed * speed / (2 * braking) + speed + 1) return false;
            holdIndex = remaining.Count - 1;
            for (int i = end; i < approach.Count; i++)
                if (remaining[remaining.Count - 1] != approach[i]) remaining.Add(approach[i]);
            if (remaining.Count > 128 || holdIndex >= remaining.Count - 1) return false;
            route = remaining;
            return true;
        }

        internal static List<Vector3D> FlightLeg(IList<RoutePose> route, Vector3D dock, string direction)
        {
            if (route == null || route.Count == 0 || !dock.IsValid()) return null;
            var leg = new List<Vector3D>();
            if (direction == "depart")
            {
                leg.Add(dock);
                foreach (var pose in route)
                {
                    Append(pose.Position);
                    if (pose.Kind == "plane") return ValidRoute(leg) ? leg : null;
                }
            }
            else if (direction == "return")
            {
                int finalPlane = route.Count - 1;
                while (finalPlane >= 0 && route[finalPlane].Kind != "plane") finalPlane--;
                if (finalPlane < 0 || finalPlane == route.Count - 1
                    || Vector3D.DistanceSquared(route[route.Count - 1].Position, dock) > 0.01) return null;
                for (int i = finalPlane; i < route.Count; i++) Append(route[i].Position);
                if (ValidRoute(leg)) return leg;
            }
            return null;

            void Append(Vector3D point)
            {
                if (leg.Count == 0 || point != leg[leg.Count - 1]) leg.Add(point);
            }
        }

        private static bool ValidRoute(IList<Vector3D> path)
        {
            if (path == null || path.Count < 2 || path.Count > 128) return false;
            foreach (Vector3D point in path) if (!point.IsValid()) return false;
            return true;
        }

        private static List<Segment> Outside(IList<Vector3D> path, Vector3D center)
        {
            var result = new List<Segment>();
            for (int i = 1; i < path.Count; i++)
            {
                var segment = new Segment { From = path[i - 1], To = path[i] };
                if (!InsideInterval(segment, center, BubbleRadius, out double start, out double end))
                { result.Add(segment); continue; }
                Vector3D motion = segment.To - segment.From;
                if (start > 0 || Vector3D.DistanceSquared(segment.From, center) >= BubbleRadius * BubbleRadius - 1e-6) result.Add(new Segment { From = segment.From, To = segment.From + motion * start });
                if (end < 1 || Vector3D.DistanceSquared(segment.To, center) >= BubbleRadius * BubbleRadius - 1e-6) result.Add(new Segment { From = segment.From + motion * end, To = segment.To });
            }
            return result;
        }

        private static bool InsideInterval(Segment segment, Vector3D center, double radius, out double from, out double to)
        {
            from = 0;
            to = 1;
            Vector3D direction = segment.To - segment.From, offset = segment.From - center;
            double a = direction.LengthSquared(), c = offset.LengthSquared() - radius * radius;
            if (a <= 1e-12) return c <= 0;
            double b = Vector3D.Dot(offset, direction);
            double discriminant = b * b - a * c;
            if (discriminant < 0) return false;
            double root = Math.Sqrt(discriminant);
            from = Math.Max(0, (-b - root) / a);
            to = Math.Min(1, (-b + root) / a);
            return from <= to;
        }

        private static double DistanceSquared(Segment a, Segment b)
        {
            double best = Math.Min(Math.Min(PointDistance(a.From, b), PointDistance(a.To, b)),
                Math.Min(PointDistance(b.From, a), PointDistance(b.To, a)));
            Vector3D av = a.To - a.From, bv = b.To - b.From, offset = a.From - b.From;
            double aa = av.LengthSquared(), bb = bv.LengthSquared(), ab = Vector3D.Dot(av, bv);
            double denominator = aa * bb - ab * ab;
            if (denominator <= aa * bb * 1e-12) return best;
            double ax = Vector3D.Dot(av, offset), bx = Vector3D.Dot(bv, offset);
            double ta = (ab * bx - bb * ax) / denominator;
            double tb = (aa * bx - ab * ax) / denominator;
            return ta >= 0 && ta <= 1 && tb >= 0 && tb <= 1
                ? Math.Min(best, (offset + av * ta - bv * tb).LengthSquared()) : best;
        }

        private static double PointDistance(Vector3D p, Segment segment)
        {
            Vector3D direction = segment.To - segment.From;
            double length = direction.LengthSquared();
            if (length <= 1e-12) return Vector3D.DistanceSquared(p, segment.From);
            double t = Vector3D.Dot(p - segment.From, direction) / length;
            return Vector3D.DistanceSquared(p, segment.From + direction * Math.Max(0, Math.Min(1, t)));
        }
    }
}
