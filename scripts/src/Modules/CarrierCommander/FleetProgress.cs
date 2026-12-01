void StartMinerRecall()
{
    int sent = 0;
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot) || slot.Fleet.StoredBay >= 0) continue;
        if (!SendFleetEndpoint(slot)) continue; slot.RecallRequested = true;
        if (FleetSend(slot, slot.FleetPathStarted ? "recall" : "dock")) sent++;
    }
    if (captureCommandFeedback) CommandFeedback(sent > 0 ? "Recall sent to " + sent + " Miner(s)." : "No deployed Miner could be reached for recall.");
    SaveState();
}
void UpdateMinerRecallRequestTimeout() { }
bool HasCarrierProgressStateChanged() { return true; }
bool HasVolatileProgressState()
{ return fullAutoEnabled || fleetBayKind.Length > 0 || fleetState != null && fleetState.Traffic.Owner.Length > 0 || moduleOperation.State == "accepted" || cockpitAbortPaused; }
void SubmitRawNavigation(string raw, bool cruise) { TrySubmitRawNavigation(raw, cruise); }
bool TrySubmitRawNavigation(string raw, bool cruise)
{
    var gps = raw.Split('|')[0].Split(':'); double value;
    if (gps.Length < 5 || !TryParseNumber(gps[2], out value) || !TryParseNumber(gps[3], out value) || !TryParseNumber(gps[4], out value))
    { ScriptLog("Invalid navigation GPS."); return false; }
    var job = new MyIni(); job.Set("Nav", "raw", raw); job.Set("Nav", "cruise", cruise); return SubmitPilotJob("navigate", job);
}
