using System;
using VRageMath;

namespace EMMA3.Client
{
    internal static class AsteroidSurveyCoverage
    {
        internal static bool Includes(BoundingSphereD? detector, BoundingBoxD box)
        {
            // Main supplies no detector constraint. A detector-required policy
            // supplies a zero-radius sphere when its detector is unavailable.
            if (!detector.HasValue)
                return true;

            BoundingSphereD sphere = detector.Value;
            double radius = sphere.Radius;
            if (!(radius > 0) || double.IsInfinity(radius))
                return false;

            Vector3D closest = Vector3D.Clamp(sphere.Center, box.Min, box.Max);
            return Vector3D.DistanceSquared(sphere.Center, closest) <= radius * radius;
        }
    }
}
