using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace EMMA3.Client
{
    internal static class HomeAvoidanceGeometry
    {
        internal const double MaxHorizon = 480000;

        // Called once per 60 simulation frames. A real second can be slightly longer
        // than those frames. Skipping one avoidance scan would exhaust its 2 s lease.
        internal static bool CanReuseScan(string directive, long lastCheck, long now)
        {
            return directive == "clear" && now >= lastCheck && now - lastCheck < 4 * TimeSpan.TicksPerSecond;
        }
        internal static double OutwardDrive(double weakest, double forward, double gravity)
        {
            // Once the nose points outward only half the forward bank can sustain the escape.
            return Math.Max(0, Math.Min(.70 * (weakest - gravity), .5 * forward - gravity));
        }
        internal struct Motion
        {
            internal double Drive, Brake, SideSpeed, SpeedLimit, MaxAcceleration;
            internal bool Valid => Drive > 0 && Brake > 0 && SideSpeed > 0 && SpeedLimit > 0
                && SideSpeed <= .25 * SpeedLimit && MaxAcceleration >= Math.Max(Drive, Brake)
                && !double.IsInfinity(MaxAcceleration) && !double.IsInfinity(SpeedLimit);
        }

        internal struct Plan
        {
            internal Vector3D Side;
            internal double Offset, Past;
        }

        private static double Radius(Vector3D half, Vector3D axis)
        {
            return half.X * Math.Abs(axis.X) + half.Y * Math.Abs(axis.Y) + half.Z * Math.Abs(axis.Z);
        }

        // A conservative separating-axis check between the rock and a swept, route-aligned prism.
        private static bool Overlaps(BoundingBoxD box, Vector3D origin, Vector3D forward, Vector3D side,
            Vector3D cross, double a, double b, double y0, double y1, double z0, double z1)
        {
            var center = box.Center - origin;
            var half = box.HalfExtents;
            return Overlap(Vector3D.Dot(center, forward), Radius(half, forward), a, b)
                && Overlap(Vector3D.Dot(center, side), Radius(half, side), y0, y1)
                && Overlap(Vector3D.Dot(center, cross), Radius(half, cross), z0, z1);
        }

        private static bool Overlap(double center, double radius, double a, double b)
        {
            return center + radius >= Math.Min(a, b) && center - radius <= Math.Max(a, b);
        }

        // Extra cross-track displacement if the previous command accelerates adversely throughout
        // its two-second lease, followed by guaranteed skew braking in the certified maneuver.
        internal static double ResponsePad(double transverseSpeed, double stopping, Motion motion)
        {
            if (!motion.Valid)
                return 0;
            double change = 2 * motion.MaxAcceleration;
            return .5 * transverseSpeed + change + (2 * transverseSpeed * change + change * change) / (2 * stopping);
        }

        internal static bool Corridor(Plan plan, Vector3D origin, Vector3D end, Vector3D position,
            Vector3D velocity, double clearance, double brake, IList<BoundingBoxD> rocks, double horizon = MaxHorizon, double driftBrake = 0, Motion? motion = null)
        {
            var forward = Vector3D.Normalize(end - origin);
            var cross = Vector3D.Cross(forward, plan.Side);
            var relative = position - origin;
            double at = Vector3D.Dot(relative, forward), side = Vector3D.Dot(relative, plan.Side);
            double skew = Vector3D.Dot(relative, cross);
            double speed = Math.Max(0, Vector3D.Dot(velocity, forward));
            double stop = speed * 1.5 + speed * speed / (2 * Math.Max(0.001, brake));
            double length = (end - origin).Length();
            double limit = Math.Min(length, at + horizon);
            if (plan.Past > limit)
                return false;
            // Pilot brakes forward while establishing the offset, then flies parallel until Past.
            // During the return reserve the whole lateral band through the stop just beyond Past.
            const double tolerance = 25;
            double sideError = Math.Abs(side - plan.Offset);
            double stopping = driftBrake > 0 ? driftBrake : brake;
            if (motion.HasValue && motion.Value.Valid)
                stopping = Math.Min(stopping, (.45 / .70) * motion.Value.Drive);
            var drift = TransverseDrift(velocity, forward, stopping);
            double sideDrift = Vector3D.Dot(drift, plan.Side);
            double skewDrift = Vector3D.Dot(drift, cross);
            double pad = motion.HasValue ? ResponsePad((velocity - forward * Vector3D.Dot(velocity, forward)).Length(), stopping, motion.Value) : 0;
            double z0 = Math.Min(0, Math.Min(skew, skew + skewDrift)) - tolerance;
            double z1 = Math.Max(0, Math.Max(skew, skew + skewDrift)) + tolerance;

            foreach (var raw in rocks)
            {
                var box = raw;
                box.Inflate(clearance);
                if (at < plan.Past && (sideError > tolerance || Math.Abs(side + sideDrift - plan.Offset) > tolerance)
                    && Overlaps(box, origin, forward, plan.Side, cross, at, plan.Past,
                        Math.Min(Math.Min(side, side + sideDrift) - pad, plan.Offset) - tolerance,
                        Math.Max(Math.Max(side, side + sideDrift) + pad, plan.Offset) + tolerance, z0 - pad, z1 + pad))
                {
                    double farSide = Vector3D.Dot(box.Center - origin, plan.Side) + Radius(box.HalfExtents, plan.Side) + tolerance;
                    double nearAlong = Vector3D.Dot(box.Center - origin, forward) - Radius(box.HalfExtents, forward) - at;
                    if (!motion.HasValue || !motion.Value.Valid || Math.Abs(Vector3D.Dot(velocity, cross)) > .25 * motion.Value.SpeedLimit
                        || velocity.Length() > motion.Value.SpeedLimit + .01 || farSide > plan.Offset - tolerance)
                        return false;
                    // Allow two seconds for receipt and actuation. Thereafter the Pilot forbids positive
                    // route acceleration through the certified face. Only the measured partial world-route
                    // braking contract is counted, independent of the axial-bank cutoff at 45 degrees.
                    var m = motion.Value;
                    double outwardSpeed = Vector3D.Dot(velocity, plan.Side);
                    double exitSeconds = SecondsPastFace(side, outwardSpeed, farSide, plan.Offset, m);
                    double initialAlong = speed + 2 * m.MaxAcceleration;
                    double partialBrake = (.18 / .70) * m.Drive;
                    double brakingTime = Math.Min(exitSeconds, Math.Max(0, initialAlong - 1) / partialBrake);
                    double advance = initialAlong * brakingTime - .5 * partialBrake * brakingTime * brakingTime
                        + Math.Min(1, initialAlong) * (exitSeconds - brakingTime);
                    if (exitSeconds > 0 && 2 * speed + 2 * m.MaxAcceleration + advance >= nearAlong)
                        return false;
                }
                if (at < plan.Past && Overlaps(box, origin, forward, plan.Side, cross, at, plan.Past,
                    plan.Offset - tolerance, plan.Offset + tolerance, z0, z1))
                    return false;
                if (Overlaps(box, origin, forward, plan.Side, cross, Math.Max(at, plan.Past), Math.Min(limit, Math.Max(at + stop, plan.Past) + 150),
                    Math.Min(0, Math.Min(side, side + sideDrift)) - tolerance, Math.Max(plan.Offset, Math.Max(side, side + sideDrift)) + tolerance, z0, z1))
                    return false;
            }
            return true;
        }

        // Upper-bound the time to clear one padded box face. Each spatial slab uses the smallest
        // target speed on that slab, so braking near the requested offset and the speed cap are both honored.
        private static double SecondsPastFace(double position, double speed, double face, double offset, Motion motion)
        {
            const double delay = 2;
            position += Math.Min(0, delay * speed - .5 * motion.MaxAcceleration * delay * delay);
            speed -= delay * motion.MaxAcceleration;
            double time = 0;
            if (speed < 0)
            {
                position -= speed * speed / (2 * motion.Drive);
                time = -speed / motion.Drive;
                speed = 0;
            }
            if (position >= face)
                return 0;
            const int slabs = 16;
            double step = (face - position) / slabs;
            for (int i = 1; i <= slabs; i++)
            {
                double remaining = Math.Max(0, offset - (position + i * step));
                double floor = Math.Min(motion.SideSpeed, Math.Sqrt(1.45 * motion.Brake * remaining))
                    - .5 * motion.Drive - motion.Brake / 30; // Allow two flight ticks of discrete braking.
                if (!(floor > 0))
                    return double.PositiveInfinity;
                speed = Math.Min(speed, floor);
                double next = Math.Min(floor, Math.Sqrt(speed * speed + 2 * motion.Drive * step));
                double acceleratingDistance = (next * next - speed * speed) / (2 * motion.Drive);
                time += (next - speed) / motion.Drive + Math.Max(0, step - acceleratingDistance) / next;
                speed = next;
            }
            return time;
        }

        // An existing field park can start between the hull margin and the preferred 500m buffer.
        // Allow only departures that move monotonically out through an already separating face.
        internal static bool SeparatingDeparture(BoundingBoxD rock, Vector3D origin, Vector3D position,
            Vector3D target, Vector3D velocity, double hull)
        {
            var hard = rock;
            hard.Inflate(hull);
            var preferred = hard;
            preferred.Inflate(500);
            if (preferred.Contains(origin) != ContainmentType.Contains
                || preferred.Contains(position) != ContainmentType.Contains)
                return false;
            for (int axis = 0; axis < 3; axis++)
            {
                if (origin.GetDim(axis) > hard.Max.GetDim(axis) && position.GetDim(axis) > hard.Max.GetDim(axis)
                    && target.GetDim(axis) > preferred.Max.GetDim(axis) && velocity.GetDim(axis) >= -0.01)
                    return true;
                if (origin.GetDim(axis) < hard.Min.GetDim(axis) && position.GetDim(axis) < hard.Min.GetDim(axis)
                    && target.GetDim(axis) < preferred.Min.GetDim(axis) && velocity.GetDim(axis) <= 0.01)
                    return true;
            }
            return false;
        }

        internal static string ParkWitness(long id, BoundingBoxD box)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:R}:{2:R}:{3:R}:{4:R}:{5:R}:{6:R}",
                id, box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
        }

        internal static bool ReturnToPark(string witness, long id, BoundingBoxD rock, Vector3D park, Vector3D station,
            Vector3D position, Vector3D velocity, Vector3D drift, double hull, double brake, out double cap)
        {
            cap = 0;
            if (witness != ParkWitness(id, rock) || !SeparatingDeparture(rock, park, park, station, Vector3D.Zero, hull) || !(brake > 0))
                return false;
            // Use the same supporting face as the verified straight departure. The whole reverse segment
            // stays outside this face, including transverse braking drift and the carrier's turning hull.
            var hard = rock;
            hard.Inflate(hull);
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    double face = (sign > 0 ? hard.Max.GetDim(axis) : hard.Min.GetDim(axis)) * sign;
                    double endpoint = park.GetDim(axis) * sign - face;
                    double stationGap = station.GetDim(axis) * sign - face;
                    double gap = position.GetDim(axis) * sign - face + Math.Min(0, drift.GetDim(axis) * sign);
                    if (!(endpoint > 1 && stationGap > 500 && gap > 1))
                        continue;
                    double incoming = Math.Max(0, -velocity.GetDim(axis) * sign);
                    if (incoming * 1.5 + incoming * incoming / (2 * brake) >= gap - 1)
                        continue;
                    // Inside the original soft buffer, creep toward the park. Outside it retain the
                    // braking distance needed to reach this terminal speed before entering the buffer.
                    double terminal = Math.Min(2, Math.Sqrt(36 * brake * brake + 2 * brake * (endpoint - 1)) - 6 * brake);
                    double outside = Math.Max(0, gap - 500);
                    cap = Math.Max(cap, Math.Sqrt(Math.Pow(terminal + 6 * brake, 2) + 2 * brake * outside) - 6 * brake);
                }
            return cap > 0;
        }

        internal static Vector3D TransverseDrift(Vector3D velocity, Vector3D direction, double brake)
        {
            var transverse = velocity - direction * Vector3D.Dot(velocity, direction);
            return transverse * (1.5 + transverse.Length() / (2 * Math.Max(.0001, brake)));
        }

        internal static string Choose(Vector3D origin, Vector3D end, Vector3D position, Vector3D velocity,
            double clearance, double brake, Vector3D[] sides, double[] acceleration, IList<BoundingBoxD> rocks, out Plan plan, double horizon = MaxHorizon, double driftBrake = 0, Motion? motion = null)
        {
            plan = new Plan();
            double length = (end - origin).Length();
            if (!(length >= 1))
                return "hold";
            var forward = (end - origin) / length;
            double at = Vector3D.Dot(position - origin, forward);
            var line = origin + forward * at;
            double limit = Math.Min(horizon, length - at);
            var off = position - line;
            var future = off + TransverseDrift(velocity, forward, driftBrake > 0 ? driftBrake : brake);
            var lowOffset = Vector3D.Min(Vector3D.Zero, Vector3D.Min(off, future));
            var highOffset = Vector3D.Max(Vector3D.Zero, Vector3D.Max(off, future));
            BoundingBoxD hit = default(BoundingBoxD);
            double first = double.PositiveInfinity;
            foreach (var raw in rocks)
            {
                var box = raw;
                box.Inflate(clearance);
                // Cover all intermediate positions as the normal flight controller recenters.
                // Sweeping the rock by the negative transverse offset turns this into a single ray test.
                var swept = new BoundingBoxD(box.Min - highOffset, box.Max - lowOffset);
                var entry = swept.Intersects(new RayD(line, forward));
                double nearest = entry.HasValue && entry.Value <= limit ? entry.Value : double.PositiveInfinity;
                if (nearest < first)
                {
                    first = nearest;
                    hit = box;
                }
            }
            if (double.IsPositiveInfinity(first))
                return "clear";
            if (!(brake > 0.0001) || limit <= 0)
                return "hold";
            double speed = Math.Max(0, Vector3D.Dot(velocity, forward));
            double best = double.PositiveInfinity;
            for (int i = 0; i < sides.Length; i++)
            {
                // Input pairs are port/starboard and dorsal/ventral, so both the push and capture need effective thrust.
                double counter = acceleration[i ^ 1];
                if (!(acceleration[i] > 0.0001 && counter > 0.0001))
                    continue;
                var side = sides[i] - forward * Vector3D.Dot(sides[i], forward);
                if (side.LengthSquared() < 0.01)
                    continue;
                side.Normalize();
                double offset = Vector3D.Dot(hit.Center - origin, side) + Radius(hit.HalfExtents, side) + 75;
                double past = Vector3D.Dot(hit.Center - origin, forward) + Radius(hit.HalfExtents, forward) + 75;
                if (offset < 1 || past >= length || past <= at)
                    continue;
                double travel = Math.Max(0, offset - Vector3D.Dot(position - origin, side));
                double lateral = Vector3D.Dot(velocity, side), accel = acceleration[i];
                if (lateral > 0 && lateral * lateral / (2 * counter) > travel + 25)
                    continue;
                double peak = Math.Sqrt((2 * accel * counter * travel + counter * lateral * lateral) / (accel + counter));
                // Compare time to the padded box face. The additional 75m is stopping margin, so
                // a strong accelerating bank can clear an equal-distance face sooner than its opposite.
                double switchDistance = Math.Max(0, (peak * peak - lateral * lateral) / (2 * accel));
                double edge = Math.Max(0, travel - 75);
                double seconds = edge <= switchDistance ? (Math.Sqrt(lateral * lateral + 2 * accel * edge) - lateral) / accel
                    : Math.Max(0, (peak - lateral) / accel) + (peak - Math.Sqrt(Math.Max(0, peak * peak - 2 * counter * (edge - switchDistance)))) / counter;
                if (seconds >= best)
                    continue;
                var candidate = new Plan { Side = side, Offset = offset, Past = past };
                if (!Corridor(candidate, origin, end, position, velocity, clearance, brake, rocks, horizon, driftBrake, motion))
                    continue;
                plan = candidate;
                best = seconds;
            }
            return double.IsPositiveInfinity(best) ? "hold" : "evade";
        }
    }
}
