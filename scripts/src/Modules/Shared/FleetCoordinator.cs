// The only game-facing entry to the roster and travel queue. Authenticate before
// arbitration, and publish their state together before transmitting any grant.
class FleetCoordinator
{
    public FleetRoster Roster;
    public FleetTraffic Traffic;
    public FleetCoordinator(string carrier)
    { Roster = new FleetRoster(carrier); Traffic = new FleetTraffic(); }
    bool Current(string identity)
    {
        FleetMember member = Roster.Find(identity);
        return member != null && !member.Lost;
    }
    public bool Authenticate(string identity, long source)
    {
        FleetMember member = Roster.Find(identity);
        return member != null && !member.Lost && source == member.Commander;
    }
    public bool Register(FleetMember candidate, bool inGate, bool trackedDeployment, out FleetMember member)
    {
        if (!Roster.Register(candidate, inGate, trackedDeployment, out member)) return false;
        Traffic.RetainHistory(Current);
        return true;
    }
    public bool Request(string identity, long source, long request, string kind, string scope = "")
    {
        return Authenticate(identity, source) && Traffic.Request(identity, request, kind, scope);
    }
    public bool Grant(System.Func<FleetTraffic.Trip, bool> eligible)
    { return Grant(eligible, trip => 0); }
    public bool Grant(System.Func<FleetTraffic.Trip, bool> eligible, System.Func<FleetTraffic.Trip, double> remainingWork)
    {
        return Traffic.Grant(trip => Current(trip.Miner) && eligible(trip), remainingWork);
    }
    public bool Granted(string identity, long source, long request, out long grant)
    {
        grant = 0;
        if (!Authenticate(identity, source) || Traffic.Owner != identity || Traffic.OwnerRequest != request) return false;
        grant = Traffic.GrantId;
        return true;
    }
    public bool Release(string identity, long source, long request, long grant)
    {
        if (!Authenticate(identity, source)) return false;
        if (Traffic.Owner == identity && Traffic.OwnerRequest == request && Traffic.Release(identity, grant)) return true;
        // A duplicated old release is acknowledged without touching a newer grant.
        return grant > 0 && grant <= Traffic.GrantId && Traffic.Completed(identity, request);
    }
    public bool ResetRecoveredFleet(System.Func<FleetMember, bool> recovered, System.Func<int, bool> verifiedEmpty)
    {
        if (Traffic.Owner != "" || Traffic.Stage != null) return false;
        foreach (FleetMember member in Roster.Members)
            if (!member.Lost && (member.StoredBay >= 0 || !verifiedEmpty(member.HomeBay) || !recovered(member))) return false;
        long registrations = Roster.Sequence, grants = Traffic.GrantId;
        Roster = new FleetRoster(Roster.Carrier) { Sequence = registrations };
        Traffic = new FleetTraffic { GrantId = grants };
        return true;
    }

    public bool ReportLost(string identity)
    {
        if (!Roster.ReportLost(identity)) return false;
        Traffic.ReportLost(identity); Traffic.RetainHistory(Current);
        return true;
    }
    static string Encode(string text)
    { return System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)); }
    public string Save()
    { return "coordinator|1\n" + Encode(Roster.Save()) + "\n" + Encode(Traffic.Save()); }
    public static bool TryLoad(string raw, out FleetCoordinator value)
    {
        value = null;
        if (string.IsNullOrEmpty(raw) || raw.Length > 32768) return false;
        string[] lines = raw.Replace("\r", "").Split('\n');
        if (lines.Length != 3 || lines[0] != "coordinator|1") return false;
        try
        {
            FleetRoster roster; FleetTraffic traffic;
            if (!FleetRoster.TryLoad(System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(lines[1])), out roster)
                || !FleetTraffic.TryLoad(System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(lines[2])), out traffic)) return false;
            var result = new FleetCoordinator(roster.Carrier) { Roster = roster, Traffic = traffic };
            if (!traffic.ValidateMembers(result.Current)) return false;
            traffic.RetainHistory(result.Current);
            value = result;
            return true;
        }
        catch (System.FormatException) { return false; }
    }
}
