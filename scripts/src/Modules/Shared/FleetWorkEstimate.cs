static class FleetWorkEstimate
{
    public static double Remaining(double total, double done)
    {
        if (double.IsNaN(total) || double.IsInfinity(total) || total < 0
            || double.IsNaN(done) || double.IsInfinity(done) || done < 0) return -1;
        return System.Math.Max(0, total - done);
    }
}
