using Sandbox.ModAPI.Ingame;

namespace EMMA3.Client
{
    internal static class FlightMass
    {
        internal static double ForMotion(MyShipMass reading)
        {
            float mass = reading.PhysicalMass;
            return mass > 0 && !float.IsInfinity(mass) ? mass : 0;
        }
    }
}
