IMyProgrammableBlock fleetTrafficPeer;
readonly List<IMyProgrammableBlock> fleetTrafficPeers = new List<IMyProgrammableBlock>();
int fleetTrafficCall;
int nextFleetPeerLookup;
readonly string fleetTrafficBoot = DateTime.UtcNow.Ticks.ToString();

bool FleetArbitratorAvailable()
{
    if (fleetTrafficPeer == null || fleetTrafficPeer.Closed || fleetTrafficPeer.CubeGrid != Me.CubeGrid
        || fleetTrafficPeer.CustomName != Ca("Prog. Block (Fleet)"))
    {
        fleetTrafficPeer = null;
        if (runtime < nextFleetPeerLookup) return false;
        nextFleetPeerLookup = runtime + 60;
        GridTerminalSystem.GetBlocksOfType(fleetTrafficPeers,
            block => block.CubeGrid == Me.CubeGrid && block.CustomName == Ca("Prog. Block (Fleet)"));
        if (fleetTrafficPeers.Count == 1) fleetTrafficPeer = fleetTrafficPeers[0];
    }
    return fleetTrafficPeer != null && fleetTrafficPeer.IsWorking;
}

string RunFleetArbitration(string action, MyIni packet)
{
    if (!FleetArbitratorAvailable()) return null;
    fleetTrafficCall++;
    string challenge = fleetTrafficBoot + ":" + Me.EntityId + ":" + fleetTrafficCall;
    string prefix = challenge + "\n";
    if (!fleetTrafficPeer.TryRun("EMMA-FLEET-TRAFFIC/1\n" + prefix + action + "\n" + packet.ToString())) return null;
    var response = fleetTrafficPeer.CustomData;
    return response.StartsWith(prefix, StringComparison.Ordinal) ? response.Substring(prefix.Length) : null;
}
