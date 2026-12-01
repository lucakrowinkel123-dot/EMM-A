// Commanders read ship state. Capability sampling and every actuator stay in Pilot.
class CommanderShipCache
{
    readonly IMyShipController controller;
    bool velocitiesValid, gravityValid;
    Vector3D linear, angular, gravity;
    public MatrixD Matrix { get; private set; }
    public Vector3D Position { get; private set; }
    public CommanderShipCache(IMyShipController source) { controller = source; }
    public void BeginInvocation(int tick)
    {
        Matrix = controller.WorldMatrix; Position = controller.GetPosition();
        velocitiesValid = gravityValid = false;
    }
    void ReadVelocities()
    {
        if (velocitiesValid) return;
        var current = controller.GetShipVelocities(); linear = current.LinearVelocity; angular = current.AngularVelocity;
        velocitiesValid = true;
    }
    public void SetLinearVelocity(Vector3D value) { ReadVelocities(); linear = value; }
    public Vector3D LinearVelocity { get { ReadVelocities(); return linear; } }
    public Vector3D AngularVelocity { get { ReadVelocities(); return angular; } }
    public Vector3D Gravity
    {
        get { if (!gravityValid) { gravity = controller.GetNaturalGravity(); gravityValid = true; } return gravity; }
    }
    public void Invalidate() { }
    public void SetThrustRefreshInterval(int interval) { }
}
