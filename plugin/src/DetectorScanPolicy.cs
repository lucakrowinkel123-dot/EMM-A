using VRageMath;

namespace EMMA3.Client
{
    internal static class DetectorScanPolicy
    {
        internal static bool IsFinite(Vector3D position)
        {
            return position.IsValid();
        }

        internal static bool ValidRange(double radius)
        {
            return radius > 0 && !double.IsInfinity(radius);
        }

        internal static bool Overlaps(Vector3D position, double radius, BoundingBoxD box)
        {
            if (!ValidRange(radius) || !IsFinite(position) || !IsFinite(box.Min) || !IsFinite(box.Max)
                || box.Min.X > box.Max.X || box.Min.Y > box.Max.Y || box.Min.Z > box.Max.Z)
                return false;
            var nearest = Vector3D.Clamp(position, box.Min, box.Max);
            return Vector3D.DistanceSquared(position, nearest) <= radius * radius;
        }

        // Old ore may be published only if every location that could have supplied it
        // is still covered. Cache reuse additionally requires no newly visible area.
        internal static bool CoversPrevious(BoundingSphereD previous, BoundingSphereD current, BoundingBoxD box)
        {
            if (!Overlaps(previous.Center, previous.Radius, box) || !Overlaps(current.Center, current.Radius, box))
                return false;
            if (current.Contains(box) == ContainmentType.Contains) return true;
            double margin = current.Radius - previous.Radius;
            return margin >= 0 && Vector3D.DistanceSquared(previous.Center, current.Center) <= margin * margin;
        }

        internal static bool SameCoverage(BoundingSphereD previous, BoundingSphereD current, BoundingBoxD box)
        {
            return CoversPrevious(previous, current, box) && CoversPrevious(current, previous, box);
        }
    }
}
