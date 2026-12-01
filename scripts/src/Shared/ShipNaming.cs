ShipNames shipNames = new ShipNames();
string Ca(string suffix) { return shipNames.Ca(suffix); }
string Mi(string suffix) { return shipNames.Mi(suffix); }
void InitializeShipNames(bool carrier, bool pilot) { InitializeShipNamesForRole(carrier, pilot, "Pilot"); }
void InitializeShipNamesForRole(bool carrier, bool pilot, string panelRole)
{
    const string commanderSuffix = " Prog. Block (Commander)";
    string pilotSuffix = " Prog. Block (" + panelRole + ")";
    IMyProgrammableBlock commander = Me;
    var candidates = new List<IMyProgrammableBlock>();
    if (pilot)
    {
        if (!Me.CustomName.EndsWith(pilotSuffix, StringComparison.Ordinal)) throw new Exception("PB name must end with" + pilotSuffix);
        string name = Me.CustomName.Substring(0, Me.CustomName.Length - pilotSuffix.Length) + commanderSuffix;
        GridTerminalSystem.GetBlocksOfType(candidates, p => p.CubeGrid == Me.CubeGrid && p.CustomName == name);
        if (candidates.Count != 1) throw new Exception("Expected one local " + name);
        commander = candidates[0];
    }
    shipNames = ShipNames.Read(commander.CustomData, carrier);
    string own = carrier ? shipNames.Carrier : shipNames.MinerPrefix;
    if (commander.CustomName != own + commanderSuffix || Me.CustomName != own + (pilot ? pilotSuffix : commanderSuffix))
        throw new Exception("NameShip does not match PB name");
    string other = (carrier ? shipNames.Miner : shipNames.Carrier) + commanderSuffix;
    candidates.Clear();
    GridTerminalSystem.GetBlocksOfType(candidates, p => carrier ? shipNames.MatchesMinerBlock(p.CustomName, "Prog. Block (Commander)") : p.CustomName == other);
    if (!carrier && candidates.Count > 1) throw new Exception("Carrier/Miner naming mismatch");
    for (int i = 0; i < candidates.Count; i++)
    {
        if (ShipNames.Read(candidates[i].CustomData, !carrier).Pair != shipNames.Pair)
            throw new Exception("Carrier/Miner naming mismatch");
        for (int j = 0; j < i; j++)
            if (candidates[i].CubeGrid == candidates[j].CubeGrid)
                throw new Exception("Duplicate Commander on one grid");
    }
}
