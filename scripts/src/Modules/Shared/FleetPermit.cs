// Signed generation: positive means granted, negative means durably consumed.
// A new Pilot boot must receive confirmation addressed to its fresh nonce.
class FleetPermit
{
    public readonly long Epoch;
    public long Grant { get; private set; }
    bool fresh;
    public bool Allowed { get { return fresh && Grant > 0; } }
    public FleetPermit(long epoch) { Epoch = epoch; }
    public bool Load(long grant)
    {
        fresh = false;
        if (grant == long.MinValue) return false;
        Grant = grant;
        return true;
    }
    public bool Apply(long grant, long epoch)
    {
        if (grant == 0 || grant == long.MinValue || epoch != Epoch) return false;
        long generation = System.Math.Abs(grant), previous = System.Math.Abs(Grant);
        if (generation < previous || generation == previous && Grant < 0 && grant > 0) return false;
        if (Grant == grant && fresh) return false;
        Grant = grant; fresh = true;
        return true;
    }
    public bool Consume()
    {
        if (!Allowed) return false;
        Grant = -Grant;
        return true;
    }
}
