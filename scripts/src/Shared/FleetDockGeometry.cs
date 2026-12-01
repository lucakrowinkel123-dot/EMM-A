class FleetDockGeometry
{
    public const double Gate = 50, Inner = 5, Outer = 200, PoseOffset = -1.25;
    public static VRageMath.Vector3D OuterPoint(VRageMath.Vector3D connector, VRageMath.Vector3D forward,
        VRageMath.Vector3D up, double broadcastOffset, double extra)
    {
        return connector + forward * (broadcastOffset - PoseOffset + Inner) + up * (Outer + extra);
    }
}
