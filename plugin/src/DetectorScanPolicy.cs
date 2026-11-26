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
    }
}
