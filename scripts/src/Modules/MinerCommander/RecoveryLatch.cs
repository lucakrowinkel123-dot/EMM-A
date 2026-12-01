string commanderRecoveryEvidence="";
void ReadCommanderRecovery(MyIni ini,bool routeValid)
{
    commanderRecoveryBlocked=ini.Get("Module","commanderRecoveryHeld").ToBoolean(false)||!routeValid;
    commanderRecoveryEvidence=ini.Get("FleetRecovery","original").ToString("");
    if(commanderRecoveryBlocked)
    {
        pilotRecoveryBlocked=true;
        if(commanderRecoveryEvidence.Length==0)commanderRecoveryEvidence=ini.ToString();
        ScriptLog("Commander recovery held; original checkpoint retained.");
    }
}
void WriteCommanderRecovery(MyIni ini)
{
    ini.Set("Module","commanderRecoveryHeld",commanderRecoveryBlocked);
    if(commanderRecoveryEvidence.Length>0)ini.Set("FleetRecovery","original",commanderRecoveryEvidence);
}
