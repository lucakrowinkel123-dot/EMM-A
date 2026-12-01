// Preparing a reset never changes roster/report data. A fresh copy of the exact
// endpoint list and per-bay receipts must still agree when the player confirms.
string fleetFullResetProof = "";
readonly string[] fleetFullResetBayBaseline = new string[4];
long fleetFullResetExpiry;
int fleetFullResetGeneration;
bool fleetFullResetReady;

bool FleetFullResetBusy()
{
    return fleetFullResetProof != "" || fleetPhase == FleetPhase.Resetting
        && fleetFullResetGeneration > 0 && fleetFullResetGeneration == emma3ResetSequence;
}
bool FleetFullResetRevisions(bool fresh, bool capture = false)
{
    foreach (FleetMember member in fleetState.Roster.Members)
        if (!member.Lost && (member.HomeBay < 0 || member.StoredBay >= 0 || FleetBayBlock(member.HomeBay) == null)) return false;
    for (int bay = 0; bay < fleetBays.Length; bay++)
    {
        string revision = MaintenanceBayCount(bay) == 0 ? "-" : ReassignmentRevision(bay);
        if (revision == "" || fresh && (revision == "-" ? fleetFullResetBayBaseline[bay] != "-" : revision == fleetFullResetBayBaseline[bay])) return false;
        if (capture) fleetFullResetBayBaseline[bay] = revision;
    }
    return true;
}
string FullResetEndpointList()
{
    var listed = new StringBuilder();
    foreach (FleetMember member in fleetState.Roster.Members)
        if (!member.Lost) listed.Append(member.Identity).Append(',').Append(member.Grid).Append(',').Append(member.Commander)
            .Append(',').Append(member.Pilot).Append(',').Append(member.Remote).Append(',').Append(member.Connector).Append(';');
    return listed.ToString();
}
bool FullResetMinerStopped(FleetMember member)
{
    var slot = FindFleetSlot(member.Identity);
    return LiveMiner(slot) && slot.StatusAgeSeconds <= 5 && !slot.RecallRequested
        && !slot.FleetAreaActive && !slot.FleetTravelRequested
        && !slot.FleetPathStarted;
}
void PrepareFleetFullReset()
{
    if (FleetFullResetBusy() || !FleetMaintenanceReady() || fleetBayKind != "" || fleetStartupBay < fleetBays.Length
        || !FleetFullResetRevisions(false, true) || !fleetState.Roster.Members.TrueForAll(member => member.Lost || FullResetMinerStopped(member)))
    { CommandFeedback("Full Reset requires AM off, every Miner recovered and all hangars verified empty."); return; }
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) return;
    fleetFullResetProof = moduleIdentity + "/" + DateTime.UtcNow.Ticks;
    fleetFullResetExpiry = Runtime.LifetimeTicks + 24000;
    fleetFullResetReady = false;
    bridge.Set("EMMA3", "fullResetProof", fleetFullResetProof);
    bridge.Set("EMMA3", "fullResetProofExpiresUtc", DateTime.UtcNow.Ticks + 5 * TimeSpan.TicksPerMinute);
    bridge.Set("EMMA3", "fullResetEndpoints", FullResetEndpointList());
    WriteEmma3Bridge(bridge);
    scriptPaused = true; fleetStartupBay = 0;
    BeginFleetInspection();
    CommandFeedback("Full Reset preflight. Checking Miners and hangars.");
}
void CancelFleetFullReset()
{
    if (fleetFullResetProof == "") return;
    fleetFullResetReady = false;
    fleetFullResetProof = "";
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) return;
    foreach (var key in new[] { "fullResetProof", "fullResetEndpoints", "fullResetProofAck", "fullResetProofTime", "fullResetProofExpiresUtc" })
        bridge.Delete("EMMA3", key);
    WriteEmma3Bridge(bridge);
}
bool FullResetReceipts(MyIni bridge)
{
    long age = DateTime.UtcNow.Ticks - bridge.Get("EMMA3", "fullResetProofTime").ToInt64(0);
    return fleetFullResetProof != "" && fleetStartupBay >= fleetBays.Length && fleetBayKind == ""
        && age >= 0 && age <= TimeSpan.TicksPerSecond * 5
        && bridge.Get("EMMA3", "fullResetProofAck").ToString("") == fleetFullResetProof
        && bridge.Get("EMMA3", "fullResetEndpoints").ToString("") == FullResetEndpointList()
        && FleetFullResetRevisions(true);
}
void PumpFleetFullReset()
{
    if (fleetFullResetProof == "")
    {
        if (FleetFullResetBusy() && FleetResetAcknowledged())
        {
            MyIni completed;
            if (!TryReadEmma3Bridge(out completed) || completed.Get("EMMA3", "fullResetHostAck").ToInt32(0) != fleetFullResetGeneration) return;
            fleetPhase = FleetPhase.Idle;
            SaveState(); CommandFeedback("Full Reset complete. Register recovered Miners to start again.");
        }
        return;
    }
    if (Runtime.LifetimeTicks >= fleetFullResetExpiry || !FleetMaintenanceReady())
    { CancelFleetFullReset(); CommandFeedback("Full Reset cancelled during preflight."); return; }
    MyIni bridge;
    if (fleetFullResetReady || !TryReadEmma3Bridge(out bridge) || !FullResetReceipts(bridge)) return;
    fleetFullResetReady = true;
    CommandFeedback("Full Reset ready. Confirm to erase this Carrier's totals, settings and fleet.");
}
void ConfirmFleetFullReset()
{
    MyIni bridge;
    if (!fleetFullResetReady || !FleetMaintenanceReady() || !TryReadEmma3Bridge(out bridge) || !FullResetReceipts(bridge))
    { CommandFeedback("Full Reset awaits current proof of empty bays and recovered Miners."); return; }
    int previous = Math.Max(emma3ResetSequence, bridge.Get("EMMA3", "resetSequence").ToInt32(0));
    if (previous == int.MaxValue || !fleetState.ResetRecoveredFleet(FullResetMinerStopped, VerifiedEmptyBay))
    { CommandFeedback("Full Reset held. Check recovered Miners and the traffic token."); return; }

    foreach (MinerSlot slot in minerSlots)
    {
        if (slot.PathCompleteListener != null) IGC.DisableBroadcastListener(slot.PathCompleteListener);
        if (slot.ProgressListener != null) IGC.DisableBroadcastListener(slot.ProgressListener);
    }
    minerSlots.Clear(); EnsureMinerSlots();
    fleetOffers.Clear(); registrationWaits.Clear();
    InstallFleetBorderPlan("", 0);
    ClearFleetScopedStageForReset();
    fleetRegisterMiner = fleetCycleMiner = fleetPendingDeploy = fleetPendingFlight = "";
    fullAutoEnabled = false; scriptPaused = true;
    fleetFullResetProof = ""; fleetFullResetReady = false;
    fleetFullResetGeneration = previous + 1;
    // The generation is checkpointed with the emptied roster before plugin effects.
    RequestEmma3Reset();
    CommandFeedback("Full Reset confirmed. Clearing this Carrier's reports.");
}
