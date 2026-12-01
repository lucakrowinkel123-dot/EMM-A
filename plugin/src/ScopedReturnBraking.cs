using System;
using System.Collections.Generic;
using VRageMath;
namespace EMMA3.Client
{
    // Capacities are acceleration after physical mass and the configured thrust-use
    // percentage. Each required stop must be supportable in the current orientation.
    internal static class ScopedReturnBraking
    {
        internal static bool TryAcceleration(IList<Vector3D> route, Vector3D velocity, Vector3D[] axes,
            double[] positive, double[] negative, Vector3D gravity, double limit, out double acceleration)
        {
            acceleration = limit;
            if (route == null || route.Count < 2 || axes.Length != 3 || positive.Length != 3 || negative.Length != 3
                || !velocity.IsValid() || !gravity.IsValid() || !(limit > 0 && limit < 10000)) return false;
            for (int axis = 0; axis < 3; axis++)
            {
                double g = Vector3D.Dot(gravity, axes[axis]);
                if (!axes[axis].IsValid() || !(positive[axis] >= 0 && positive[axis] < 1e9)
                    || !(negative[axis] >= 0 && negative[axis] < 1e9) || -g > positive[axis] || g > negative[axis]) return false;
            }
            for (int i = 0; i < route.Count; i++)
            {
                if (!route[i].IsValid()) return false;
                Vector3D away = i == 0 ? -velocity : route[i - 1] - route[i];
                if (away.LengthSquared() < 1e-12) continue;
                away.Normalize();
                for (int axis = 0; axis < 3; axis++)
                {
                    double d = Vector3D.Dot(away, axes[axis]), g = Vector3D.Dot(gravity, axes[axis]);
                    if (d > 1e-9) acceleration = Math.Min(acceleration, (positive[axis] + g) / d);
                    else if (d < -1e-9) acceleration = Math.Min(acceleration, (negative[axis] - g) / -d);
                }
            }
            return acceleration > 0 && !double.IsNaN(acceleration);
        }

        internal static bool CanStop(IList<Vector3D> remaining, Vector3D velocity, double acceleration)
        {
            if (remaining == null || remaining.Count < 2 || !velocity.IsValid() || !(acceleration > 0 && acceleration < 10000)) return false;
            double speed = velocity.Length();
            // Every waypoint is still a required stop. Do not borrow braking room
            // beyond the next bend from the rest of the path to the bubble.
            return speed <= 11 && Vector3D.Distance(remaining[0], remaining[1]) + .25
                >= speed * speed / (2 * acceleration) + 2 * speed;
        }
    }
}
