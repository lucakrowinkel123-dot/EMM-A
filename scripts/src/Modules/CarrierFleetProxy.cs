// These implementations replace only the Commander role's mutating traffic methods.
// Its existing v2 checkpoint format remains the owner of the last committed result.
class FleetTraffic
{
    public System.Func<string, MyIni, string> Dispatch;

    public bool Request(string miner, long request, string kind, string scope = "")
    {
        return ApplyTrafficDecision("request", miner, request, kind, scope);
    }

    public bool Grant(System.Func<Trip, bool> eligible, System.Func<Trip, double> remainingWork)
    {
        if (Owner.Length != 0 || GrantId == long.MaxValue || queue.Count == 0) return false;
        var criteria = new MyIni();
        bool any = false;
        foreach (Trip trip in queue)
        {
            if (!eligible(trip)) continue;
            criteria.Set("Traffic", "work" + trip.Order, remainingWork(trip));
            any = true;
        }
        return any && ApplyTrafficDecision("grant", "", 0, "", "", criteria);
    }

    public bool StageNext(string lead, long grant, string kind, System.Func<Trip, bool> eligible)
    {
        if (Stage != null || Owner != lead || GrantId != grant || queue.Count == 0) return false;
        var criteria = new MyIni();
        bool any = false;
        foreach (Trip trip in queue)
        {
            if (trip.Kind != kind || !eligible(trip)) continue;
            criteria.Set("Traffic", "work" + trip.Order, 0);
            any = true;
        }
        return any && ApplyTrafficDecision("stage", lead, grant, kind, "", criteria);
    }

    public bool Release(string miner, long grant)
    {
        return ApplyTrafficDecision("release", miner, grant);
    }

    public bool StopForReturn(string miner)
    {
        return ApplyTrafficDecision("stop", miner, 0);
    }

    bool ApplyTrafficDecision(string action, string miner, long number, string kind = "", string scope = "", MyIni criteria = null)
    {
        if (Dispatch == null) return false;
        if (criteria == null) criteria = new MyIni();
        criteria.Set("Traffic", "miner", miner);
        criteria.Set("Traffic", "number", number);
        criteria.Set("Traffic", "kind", kind);
        criteria.Set("Traffic", "scope", scope);
        criteria.Set("Traffic", "checkpoint", Save());
        FleetTraffic next;
        if (!TryLoad(Dispatch(action, criteria), out next)) return false;
        serial = next.serial;
        GrantId = next.GrantId;
        Owner = next.Owner;
        OwnerKind = next.OwnerKind;
        OwnerScope = next.OwnerScope;
        OwnerRequest = next.OwnerRequest;
        Stage = next.Stage;
        StageLead = next.StageLead;
        StageGrant = next.StageGrant;
        queue.Clear();
        queue.AddRange(next.queue);
        finished.Clear();
        foreach (var done in next.finished) finished.Add(done.Key, done.Value);
        return true;
    }
}
