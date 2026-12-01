class FleetTrafficDecision
{
    const string Section = "Traffic";

    public static bool Apply(string action, string checkpoint, VRage.Game.ModAPI.Ingame.Utilities.MyIni criteria, out string result)
    {
        result = null;
        FleetTraffic traffic;
        if (!FleetTraffic.TryLoad(checkpoint, out traffic)) return false;
        string miner = criteria.Get(Section, "miner").ToString();
        long number = criteria.Get(Section, "number").ToInt64();
        string kind = criteria.Get(Section, "kind").ToString();
        bool accepted;
        switch (action)
        {
            case "request":
                accepted = traffic.Request(miner, number, kind, criteria.Get(Section, "scope").ToString());
                break;
            case "grant":
                accepted = traffic.Grant(trip => criteria.ContainsKey(Section, "work" + trip.Order),
                    trip => criteria.Get(Section, "work" + trip.Order).ToDouble(0));
                break;
            case "stage":
                accepted = traffic.StageNext(miner, number, kind,
                    trip => criteria.ContainsKey(Section, "work" + trip.Order));
                break;
            case "release":
                accepted = traffic.Release(miner, number);
                break;
            case "stop":
                if (miner.Length == 0) return false;
                accepted = traffic.StopForReturn(miner);
                break;
            default:
                return false;
        }
        if (!accepted) return false;
        result = traffic.Save();
        return true;
    }
}
