class FleetWire
{
    public static void Write(MyIni ini, FleetMember member)
    {
        ini.Set("Fleet", "identity", member.Identity);
        ini.Set("Fleet", "commander", member.Commander); ini.Set("Fleet", "pilot", member.Pilot);
        ini.Set("Fleet", "grid", member.Grid); ini.Set("Fleet", "connector", member.Connector);
        ini.Set("Fleet", "remote", member.Remote); ini.Set("Fleet", "path", member.PathTimer);
        ini.Set("Fleet", "info", member.InfoTimer);
    }
    public static FleetMember Read(MyIni ini)
    {
        var member = new FleetMember
        {
            Identity = ini.Get("Fleet", "identity").ToString(""),
            Commander = ini.Get("Fleet", "commander").ToInt64(0), Pilot = ini.Get("Fleet", "pilot").ToInt64(0),
            Grid = ini.Get("Fleet", "grid").ToInt64(0), Connector = ini.Get("Fleet", "connector").ToInt64(0),
            Remote = ini.Get("Fleet", "remote").ToInt64(0), PathTimer = ini.Get("Fleet", "path").ToInt64(0),
            InfoTimer = ini.Get("Fleet", "info").ToInt64(0)
        };
        return member.Identity.Length <= 116 && member.Identity.IndexOfAny(new[] { '|', '\r', '\n' }) < 0
            && member.Commander > 0 && member.Pilot > 0 && member.Grid > 0 && member.Connector > 0
            && member.Remote > 0 && member.PathTimer > 0 && member.InfoTimer > 0 ? member : null;
    }
}
