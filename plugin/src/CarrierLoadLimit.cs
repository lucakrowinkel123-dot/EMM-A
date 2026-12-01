namespace EMMA3.Client
{
    internal static class CarrierLoadLimit
    {
        internal static bool TryAssess(double capacity, double filled, double cargoMass,
            double shipMass, double iceDensity, double baseline, out double limit, out string reason)
        {
            limit = 0;
            reason = "";
            if (!Nonnegative(capacity) || capacity == 0 || !Nonnegative(filled) || filled > capacity * 1.001
                || !Nonnegative(cargoMass) || !Nonnegative(shipMass) || shipMass < cargoMass
                || !Nonnegative(iceDensity) || iceDensity == 0 || !Nonnegative(baseline))
                return false;
            if (baseline == 0) baseline = shipMass - cargoMass;
            limit = baseline + capacity * iceDensity;
            if (!(limit > 0 && limit < double.PositiveInfinity)) return false;
            if (filled >= capacity * 0.90) reason = "volume";
            else if (shipMass >= limit) reason = "mass";
            return true;
        }

        private static bool Nonnegative(double number) { return number >= 0 && number < double.PositiveInfinity; }
    }
}
