// Durable arbitration only. Missing/contact age never changes travel authority.
class FleetTraffic
{
    public sealed class Trip
    {
        public readonly string Miner, Kind, Scope;
        public readonly long Request, Order;
        public Trip(string miner, long request, string kind, long order, string scope)
        { Miner = miner; Request = request; Kind = kind; Order = order; Scope = scope; }
    }
    readonly System.Collections.Generic.List<Trip> queue = new System.Collections.Generic.List<Trip>();
    readonly System.Collections.Generic.SortedDictionary<string, long> finished = new System.Collections.Generic.SortedDictionary<string, long>(System.StringComparer.Ordinal);
    public string Owner = "", OwnerKind = "", OwnerScope = "";
    public long GrantId, OwnerRequest;
    public Trip Stage;
    public string StageLead;
    public long StageGrant;
    public Trip FirstQueued(System.Func<Trip, bool> available)
    {
        foreach (Trip trip in queue) if (available(trip)) return trip;
        return null;
    }

    public bool StageNext(string lead, long grant, string kind, System.Func<Trip,bool> eligible, bool scoped = false)
    {
        if (Stage != null || Owner != lead || grant != GrantId || lead.Length == 0
            || !(kind == "Return" && (OwnerKind == "Return" || scoped && (OwnerKind == "Deploy" || OwnerKind == "Depart" || OwnerKind == "Plane")) || kind == "Deploy" && (OwnerKind == "Deploy" || OwnerKind == "Depart" || OwnerKind == "Plane"))) return false;
        foreach (Trip trip in queue)
            if (trip.Kind == kind && eligible(trip))
            { Stage = trip; StageLead = lead; StageGrant = grant; return true; }
        return false;
    }
    void ForgetStage() { Stage = null; StageLead = null; StageGrant = 0; }
    public bool Staging(string miner) { return Stage != null && Stage.Miner == miner; }
    long serial;
    public long NextRequest(string miner, long proposed)
    {
        long value; if (finished.TryGetValue(miner, out value)) proposed = System.Math.Max(proposed, value);
        if (Owner == miner) proposed = System.Math.Max(proposed, OwnerRequest);
        foreach (Trip trip in queue) if (trip.Miner == miner) proposed = System.Math.Max(proposed, trip.Request);
        return proposed == long.MaxValue ? 0 : proposed + 1;
    }
    public bool Request(string miner, long request, string kind, string scope = "")
    {
        if (!Valid(miner) || request <= 0 || !Kind(kind) || !ScopeValid(scope)) return false;
        long done;
        if (finished.TryGetValue(miner, out done) && request <= done) return false;
        if (Owner == miner) return OwnerRequest == request && OwnerKind == kind && OwnerScope == scope;
        foreach (Trip trip in queue)
            if (trip.Miner == miner) return trip.Request == request && trip.Kind == kind && trip.Scope == scope;
        if (queue.Count >= 4 || serial == long.MaxValue) return false;
        queue.Add(new Trip(miner, request, kind, ++serial, scope));
        return true;
    }
    public bool Grant(System.Func<Trip, bool> eligible)
    { return Grant(eligible, trip => 0); }
    public bool Grant(System.Func<Trip, bool> eligible, System.Func<Trip, double> remainingWork)
    {
        if (Owner.Length != 0 || GrantId == long.MaxValue) return false;
        int selected = -1; double most = -1;
        for (int i = 0; i < queue.Count; i++)
        {
            Trip trip = queue[i];
            if (Stage != null && trip != Stage)
            {
                bool clearingConnector = trip.Miner == StageLead && (trip.Kind == "Store" || Stage.Kind == "Return" && trip.Kind == "Depart");
                if (!clearingConnector) continue;
            }
            if (!eligible(trip)) continue;
            double work = remainingWork(trip);
            if (double.IsNaN(work) || double.IsInfinity(work) || work < 0) work = 0;
            if (selected < 0 || work > most) { selected = i; most = work; }
        }
        if (selected < 0) return false;
        Trip winner = queue[selected];
        Owner = winner.Miner; OwnerKind = winner.Kind; OwnerScope = winner.Scope; OwnerRequest = winner.Request;
        if (winner == Stage) ForgetStage();
        GrantId++; queue.RemoveAt(selected);
        return true;
    }
    public bool Release(string miner, long grant) { return ReleaseTrafficOwner(miner, grant); }
    bool ReleaseTrafficOwner(string miner, long grant)
    {
        if (Owner.Length == 0 || Owner != miner || grant != GrantId) return false;
        Finish(Owner, OwnerRequest);
        Owner = ""; OwnerKind = ""; OwnerScope = ""; OwnerRequest = 0;
        return true;
    }
    // Called after the Carrier has independently verified physical storage or docking.
    public void RetireSecuredMiningTrips()
    {
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            Trip trip = queue[i];
            if ((trip.Kind == "Plane" || trip.Kind == "Depart") && !trip.Scope.StartsWith("manual/", System.StringComparison.Ordinal))
            {
                Finish(trip.Miner, trip.Request);
                queue.RemoveAt(i);
            }
        }
    }
    // Explicit Stop keeps the exclusive owner reserved for a safe return.
    public bool StopForReturn(string miner)
    {
        if (Owner == miner)
        {
            if (GrantId == long.MaxValue) return false;
            // Once a following deployment is underway the stopped leader must
            // request its return behind it, not reverse through the occupied approach.
            if (Stage != null && StageLead == miner && Stage.Kind == "Deploy") ReleaseTrafficOwner(miner, GrantId);
            else { GrantId++; OwnerKind = "Return"; }
        }
        CancelQueued(miner);
        return true;
    }
    public void ReportLost(string miner)
    {
        if (Owner == miner)
        {
            ReleaseTrafficOwner(miner, GrantId);
            if (GrantId < long.MaxValue) GrantId++;
        }
        CancelQueued(miner);
    }
    void CancelQueued(string miner)
    {
        if (Staging(miner)) ForgetStage();
        for (int i = queue.Count - 1; i >= 0; i--)
            if (queue[i].Miner == miner) { Finish(miner, queue[i].Request); queue.RemoveAt(i); }
    }
    void Finish(string miner, long request)
    {
        long old;
        if (!finished.TryGetValue(miner, out old) || request > old) finished[miner] = request;
    }
    public bool Completed(string miner, long request)
    {
        long value;
        return request > 0 && finished.TryGetValue(miner, out value) && request <= value;
    }
    public void RetainHistory(System.Func<string, bool> current)
    {
        var remove = new System.Collections.Generic.List<string>();
        foreach (string identity in finished.Keys) if (!current(identity)) remove.Add(identity);
        foreach (string identity in remove) finished.Remove(identity);
    }
    public bool ValidateMembers(System.Func<string, bool> current)
    {
        if (Owner.Length > 0 && !current(Owner)) return false;
        foreach (Trip trip in queue) if (!current(trip.Miner)) return false;
        return true;
    }
    static bool Valid(string value)
    {
        return !string.IsNullOrEmpty(value) && value.Length <= 116 && value.IndexOfAny(new[] { '|', '\r', '\n' }) < 0;
    }
    static bool Kind(string kind)
    {
        return kind == "Plane" || kind == "Return" || kind == "Depart" || kind == "Store" || kind == "Deploy";
    }
    static bool ScopeValid(string value)
    { return value != null && value.Length <= 256 && value.IndexOfAny(new[] { '|', '\r', '\n' }) < 0; }
    static string N(long value) { return value.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    public string Save()
    {
        var text = new System.Text.StringBuilder();
        text.Append("fleet|2|").Append(N(serial)).Append('|').Append(N(GrantId)).Append('|').Append(Owner).Append('|').Append(N(OwnerRequest)).Append('|').Append(OwnerKind).Append('|').Append(OwnerScope);
        foreach (Trip trip in queue)
            text.Append("\nq|").Append(trip.Miner).Append('|').Append(N(trip.Request)).Append('|').Append(N(trip.Order)).Append('|').Append(trip.Kind).Append('|').Append(trip.Scope);
        foreach (var pair in finished)
            text.Append("\nd|").Append(pair.Key).Append('|').Append(N(pair.Value));
        if (Stage != null) text.Append("\ns|").Append(Stage.Miner).Append('|').Append(StageLead).Append('|').Append(N(StageGrant));
        return text.ToString();
    }
    public static bool TryLoad(string raw, out FleetTraffic value)
    {
        value = null;
        if (string.IsNullOrEmpty(raw) || raw.Length > 16384) return false;
        string[] lines = raw.Replace("\r", "").Split('\n'), header = lines[0].Split('|');
        var result = new FleetTraffic();
        if (header.Length != 8 || header[0] != "fleet" || header[1] != "2"
            || !Number(header[2], out result.serial) || !Number(header[3], out result.GrantId)
            || !Number(header[5], out result.OwnerRequest)) return false;
        result.Owner = header[4]; result.OwnerKind = header[6]; result.OwnerScope = header[7];
        if (!ScopeValid(result.OwnerScope)) return false;
        if (result.Owner.Length == 0 ? result.OwnerRequest != 0 || result.OwnerKind.Length != 0 || result.OwnerScope.Length != 0
            : !Valid(result.Owner) || result.OwnerRequest <= 0 || result.GrantId <= 0 || !Kind(result.OwnerKind)) return false;
        long lastOrder = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] fields = lines[i].Split('|');
            if (fields.Length == 3 && fields[0] == "d")
            {
                long completed;
                if (!Valid(fields[1]) || !Number(fields[2], out completed) || completed <= 0 || result.finished.ContainsKey(fields[1])) return false;
                result.finished.Add(fields[1], completed);
            }
            else if (fields.Length == 6 && fields[0] == "q")
            {
                long request, order;
                if (!Valid(fields[1]) || !Kind(fields[4]) || !ScopeValid(fields[5]) || fields[1] == result.Owner || result.queue.Count >= 4
                    || !Number(fields[2], out request) || request <= 0
                    || !Number(fields[3], out order) || order <= lastOrder || order > result.serial) return false;
                var trip = new Trip(fields[1], request, fields[4], order, fields[5]);
                foreach (Trip existing in result.queue) if (existing.Miner == trip.Miner) return false;
                lastOrder = trip.Order; result.queue.Add(trip);
            }
            else if (fields.Length == 4 && fields[0] == "s" && i == lines.Length - 1 && Valid(fields[2]) && fields[1] != fields[2])
            {
                foreach (Trip trip in result.queue) if (trip.Miner == fields[1] && (trip.Kind == "Return" || trip.Kind == "Deploy")) result.Stage = trip;
                if (result.Stage == null || !Number(fields[3], out result.StageGrant) || result.StageGrant <= 0 || result.StageGrant > result.GrantId) return false;
                result.StageLead = fields[2];
            }
            else return false;
        }
        long done;
        if (result.Owner.Length > 0 && result.finished.TryGetValue(result.Owner, out done) && result.OwnerRequest <= done) return false;
        foreach (Trip trip in result.queue)
            if (result.finished.TryGetValue(trip.Miner, out done) && trip.Request <= done) return false;
        value = result;
        return true;
    }
    static bool Number(string text, out long number)
    {
        return long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number);
    }
}
