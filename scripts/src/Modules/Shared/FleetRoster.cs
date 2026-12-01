// Names stay identical. Registration identity survives replacement PB/grid IDs.
class FleetMember
{
    public string Identity = "";
    public long Commander, Pilot, Grid, Connector, Remote, PathTimer, InfoTimer, Age;
    public int StoredBay = -1, HomeBay = -1;
    public bool Lost;
    public bool Missing { get { return !Lost && StoredBay < 0 && Age >= 18000; } }
    public void Bind(FleetMember source)
    {
        Commander = source.Commander; Pilot = source.Pilot; Grid = source.Grid;
        Connector = source.Connector; Remote = source.Remote;
        PathTimer = source.PathTimer; InfoTimer = source.InfoTimer; Age = 0;
    }
}
class FleetRoster
{
    public readonly System.Collections.Generic.List<FleetMember> Members = new System.Collections.Generic.List<FleetMember>();
    public readonly string Carrier;
    public long Sequence;
    bool legacyHomeBays;
    public FleetRoster(string carrier) { Carrier = carrier; }
    public int ActiveCount { get { int count = 0; foreach (FleetMember member in Members) if (!member.Lost) count++; return count; } }
    public bool AcceptsAssignment(int count, string identity)
    {
        var miner = Find(identity);
        return count == 1 && miner != null && !miner.Lost && ActiveCount == 1;
    }
    public FleetMember Find(string identity)
    {
        foreach (FleetMember member in Members) if (member.Identity == identity) return member;
        return null;
    }
    public bool Register(FleetMember candidate, bool inGate, bool trackedDeployment, out FleetMember bound)
    {
        bound = null;
        if (ActiveCount > 1 || !Valid(Carrier, 96) || !Addresses(candidate)) return false;
        FleetMember existing = null;
        if (candidate.Identity.Length > 0)
        {
            existing = Find(candidate.Identity);
            if (existing == null || existing.Lost) return false;
            if (existing.Commander != candidate.Commander && !(trackedDeployment && existing.StoredBay >= 0)) return false;
        }
        else
        {
            if (!inGate) return false;
            foreach (FleetMember member in Members)
                if (!member.Lost && member.Commander == candidate.Commander) existing = member;
        }
        foreach (FleetMember member in Members)
            if (member != existing && !member.Lost && (member.Grid == candidate.Grid || member.Commander == candidate.Commander)) return false;
        if (existing == null)
        {
            if (ActiveCount != 0 || Sequence == long.MaxValue) return false;
            int bay = candidate.HomeBay < 0 ? FirstFreeHomeBay() : candidate.HomeBay;
            if (bay < 0 || bay > 3 || HomeBayOwned(bay)) return false;
            foreach (FleetMember member in Members) if (member.Lost) { existing = member; break; }
            if (existing == null)
            {
                if (Members.Count == 4) return false;
                existing = new FleetMember(); Members.Add(existing);
            }
            existing.Identity = Carrier + "/" + (++Sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
            existing.Lost = false; existing.StoredBay = -1; existing.HomeBay = bay;
        }
        existing.Bind(candidate);
        if (trackedDeployment) existing.StoredBay = -1;
        bound = existing;
        return true;
    }
    public bool ReassignBay(string identity, int destination, System.Func<int, bool> verifiedEmpty)
    {
        FleetMember member = Find(identity);
        if (member == null || member.Lost || member.StoredBay >= 0 || member.HomeBay < 0
            || destination < 0 || destination > 3 || HomeBayOwned(destination)
            || !verifiedEmpty(member.HomeBay) || !verifiedEmpty(destination)) return false;
        member.HomeBay = destination;
        return true;
    }
    public bool HomeBayOwned(int bay)
    { foreach (FleetMember member in Members) if (!member.Lost && member.HomeBay == bay) return true; return false; }
    int FirstFreeHomeBay()
    { for (int bay = 0; bay < 4; bay++) if (!HomeBayOwned(bay)) return bay; return -1; }
    public bool MatchPendingStore(string identity, int bay)
    {
        FleetMember storing = Find(identity);
        if (storing == null || storing.Lost || storing.HomeBay == bay) return true;
        if (!legacyHomeBays || storing.StoredBay >= 0) return false;
        foreach (FleetMember member in Members)
        {
            if (member.Lost || member.HomeBay != bay) continue;
            if (member.StoredBay >= 0) return false;
            member.HomeBay = storing.HomeBay;
        }
        storing.HomeBay = bay;
        return true;
    }
    public bool Rebind(FleetMember candidate)
    {
        if (!Addresses(candidate)) return false;
        FleetMember existing = Find(candidate.Identity);
        if (existing == null || existing.Lost || existing.StoredBay >= 0) return false;
        foreach (FleetMember member in Members)
            if (member != existing && !member.Lost && (member.Grid == candidate.Grid || member.Commander == candidate.Commander
                || member.Pilot == candidate.Pilot || member.Connector == candidate.Connector)) return false;
        existing.Bind(candidate); return true;
    }
    public bool Observe(string identity, long source)
    {
        FleetMember member = Find(identity);
        if (member == null || member.Lost || member.Commander != source) return false;
        member.Age = 0;
        return true;
    }
    public void Advance(long frames)
    {
        if (frames <= 0) return;
        foreach (FleetMember member in Members)
            member.Age = member.Age > long.MaxValue - frames ? long.MaxValue : member.Age + frames;
    }
    public bool ReportLost(string identity)
    {
        FleetMember member = Find(identity);
        if (member == null || member.Lost) return false;
        member.Lost = true;
        return true;
    }
    static bool Valid(string value, int limit = 116)
    {
        return !string.IsNullOrEmpty(value) && value.Length <= limit && value.IndexOfAny(new[] { '|', '\n', '\r' }) < 0;
    }
    static bool Addresses(FleetMember member)
    {
        return member != null && member.Identity != null && member.Commander > 0 && member.Pilot > 0 && member.Grid > 0
            && member.Connector > 0 && member.Remote > 0 && member.PathTimer > 0 && member.InfoTimer > 0;
    }
    public string Save()
    {
        var text = new System.Text.StringBuilder("roster|2|" + Carrier + "|" + N(Sequence));
        foreach (FleetMember member in Members)
            text.Append("\nm|").Append(member.Identity).Append('|').Append(N(member.Commander)).Append('|').Append(N(member.Pilot))
                .Append('|').Append(N(member.Grid)).Append('|').Append(N(member.Connector)).Append('|').Append(N(member.Remote))
                .Append('|').Append(N(member.PathTimer)).Append('|').Append(N(member.InfoTimer)).Append('|').Append(N(member.StoredBay))
                .Append('|').Append(N(member.Age)).Append('|').Append(member.Lost ? '1' : '0').Append('|').Append(N(member.HomeBay));
        return text.ToString();
    }
    static string N(long value) { return value.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    static bool Number(string raw, out long value)
    {
        return long.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);
    }
    public static bool TryLoad(string raw, out FleetRoster value)
    {
        value = null;
        if (string.IsNullOrEmpty(raw) || raw.Length > 8192) return false;
        string[] lines = raw.Replace("\r", "").Split('\n'), header = lines[0].Split('|');
        long sequence;
        if (header.Length != 4 || header[0] != "roster" || header[1] != "1" && header[1] != "2" || !Valid(header[2], 96) || !Number(header[3], out sequence)) return false;
        bool legacy = header[1] == "1";
        var result = new FleetRoster(header[2]); result.Sequence = sequence; result.legacyHomeBays = legacy;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] fields = lines[i].Split('|');
            var member = new FleetMember(); long bay, registration, home = -1;
            if (result.Members.Count == 4 || fields.Length != (legacy ? 12 : 13) || fields[0] != "m" || !Valid(fields[1])
                || !fields[1].StartsWith(result.Carrier + "/", System.StringComparison.Ordinal)
                || !Number(fields[1].Substring(result.Carrier.Length + 1), out registration) || registration <= 0 || registration > sequence
                || !Number(fields[2], out member.Commander) || !Number(fields[3], out member.Pilot) || !Number(fields[4], out member.Grid)
                || !Number(fields[5], out member.Connector) || !Number(fields[6], out member.Remote)
                || !Number(fields[7], out member.PathTimer) || !Number(fields[8], out member.InfoTimer)
                || !(fields[9] == "-1" ? (bay = -1) == -1 : Number(fields[9], out bay)) || bay < -1 || bay > 3
                || !Number(fields[10], out member.Age) || (fields[11] != "0" && fields[11] != "1")
                || !legacy && (!Number(fields[12], out home) || home > 3 || bay >= 0 && bay != home)) return false;
            member.Identity = fields[1]; member.StoredBay = (int)bay; member.Lost = fields[11] == "1";
            member.HomeBay = legacy ? member.StoredBay : (int)home;
            if (!Addresses(member)) return false;
            foreach (FleetMember other in result.Members)
                if (member.Identity == other.Identity || !member.Lost && !other.Lost && (member.Commander == other.Commander || member.Grid == other.Grid
                    || member.HomeBay >= 0 && member.HomeBay == other.HomeBay)) return false;
            result.Members.Add(member);
        }
        if (legacy)
        {
            // Confirmed physical bay ownership wins over historical roster order.
            foreach (FleetMember member in result.Members)
                if (member.HomeBay < 0) member.HomeBay = member.Lost ? 0 : result.FirstFreeHomeBay();
        }
        value = result;
        return true;
    }
}
