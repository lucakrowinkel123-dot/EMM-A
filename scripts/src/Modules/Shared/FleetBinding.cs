void WriteFleetBindingState(MyIni ini)
{
    ini.Set("Module", "fleetIdentity", fleetIdentity);
    ini.Set("Module", "fleetCarrier", fleetCarrierIdentity);
    ini.Set("Module", "fleetCommander", fleetCarrierCommander);
}
void ReadFleetBindingState(MyIni ini)
{
    fleetIdentity = ini.Get("Module", "fleetIdentity").ToString("");
    fleetCarrierIdentity = ini.Get("Module", "fleetCarrier").ToString("");
    fleetCarrierCommander = ini.Get("Module", "fleetCommander").ToInt64(0);
}
string FleetBindingDocument()
{
    var ini = new MyIni(); ini.Set("Fleet", "identity", fleetIdentity);
    ini.Set("Fleet", "carrier", fleetCarrierIdentity); ini.Set("Fleet", "carrierCommander", fleetCarrierCommander);
    ini.Set("Fleet", "commander", Me.EntityId);
    return ini.ToString();
}
bool ApplyFleetBinding(string raw)
{
    var ini = new MyIni(); if (!ini.TryParse(raw)) return false;
    string identity = ini.Get("Fleet", "identity").ToString(""), carrier = ini.Get("Fleet", "carrier").ToString("");
    long commander = ini.Get("Fleet", "carrierCommander").ToInt64(0);
    long own = moduleRole == "MinerPilot" ? modulePeer == null ? 0 : modulePeer.EntityId : Me.EntityId;
    if (identity.Length == 0 || identity.Length > 116 || carrier.Length == 0 || commander <= 0
        || ini.Get("Fleet", "commander").ToInt64(0) != own || identity.IndexOfAny(new[] {'|','\n','\r'}) >= 0) return false;
    if (fleetIdentity == identity && fleetCarrierIdentity == carrier && fleetCarrierCommander == commander) return true;
    if (fleetIdentity != identity || fleetCarrierIdentity != carrier) FleetBindingReplaced();
    fleetIdentity = identity; fleetCarrierIdentity = carrier; fleetCarrierCommander = commander;
    SaveState();
    return true;
}
