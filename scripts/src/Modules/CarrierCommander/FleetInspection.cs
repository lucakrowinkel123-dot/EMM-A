int fleetStartupBay;
void BeginFleetInspection()
{
    while (fleetStartupBay < fleetBays.Length && FleetBayBlock(fleetStartupBay) == null)
    {
        if (fleetBays[fleetStartupBay].Stored.Length > 0 && !fleetBays[fleetStartupBay].Retired) { FleetBayFail("A tracked hangar is missing."); return; }
        fleetStartupBay++;
    }
    if (fleetStartupBay >= fleetBays.Length) return;
    fleetBayIndex = fleetStartupBay; fleetBayMember = ""; fleetBayKind = "Inspect";
    StartContentsInspection();
}
void StartContentsInspection()
{
    MyIni baseline = new MyIni();
    fleetRecheckRevision = baseline.TryParse(FleetBayBlock(fleetBayIndex).CustomData ?? "") ? baseline.Get("HangarManagerInventory", "Revision").ToString("") : "";
    FleetBayIssue("RefreshContents");
}
bool FreshInspectionReceipt(MyIni ini, IMyTerminalBlock block, int count, string revision)
{
    return revision.Length > 0 && revision != fleetRecheckRevision
        && InspectionReceiptMatches(ini, block) && HangarJournalMatches(ini, block, "Inspecting")
        && ini.Get("HangarManagerResult", "Message").ToString("") == "Fresh hangar contents published: " + count + ".";
}
bool ReadFleetInventory(IMyTerminalBlock block, out int count, out string revision)
{
    var inventory = new MyIni();
    count = -1; revision = "";
    if (block == null || !inventory.TryParse(block.CustomData ?? "") || inventory.Get("HangarManagerInventory", "Status").ToString("") != "Ready") return false;
    count = inventory.Get("HangarManagerInventory", "Count").ToInt32(-1);
    revision = inventory.Get("HangarManagerInventory", "Revision").ToString("");
    return true;
}
void PumpFleetInspection()
{
    MyIni ini = new MyIni(); if (!ReadHangarTimer(ini)) { if (fleetBayClock >= 3600) FleetBayFail(StartupHangarTimeout); return; }
    int current = ini.Get("HangarManager", "RequestId").ToInt32(0);
    if (current > fleetBayRequest) { FleetBayFail("Startup inventory request was replaced externally."); return; }
    var status = ini.Get("HangarManagerResult", "Status").ToString("");
    if (ini.Get("HangarManagerResult", "RequestId").ToInt32(0) != fleetBayRequest || WaitingForHangar(status))
    {
        if (current < fleetBayRequest) WriteFleetBayRequest(ini);
        if (fleetBayClock >= 3600) FleetBayFail(StartupHangarTimeout); return;
    }
    if (status != "Success") { FleetBayFail(ini.Get("HangarManagerResult", "Message").ToString("Startup hangar check failed")); return; }
    FleetBay bay = fleetBays[fleetBayIndex]; IMyTerminalBlock block = FleetBayBlock(fleetBayIndex);
    int count; string revision;
    if (!ReadFleetInventory(block, out count, out revision))
    { FleetBayFail("Startup hangar contents remain Unknown."); return; }
    if ((fleetRechecking || FreshMaintenanceInspection()) && !FreshInspectionReceipt(ini, block, count, revision))
    { FleetBayFail("Fresh contents receipt does not match the recheck."); return; }
    bay.Count = count;
    if (bay.Retired && bay.Count == 0)
    {
        // A reported-lost ship keeps its bay until the server verifies it is empty.
        // An interrupted inspection has no local revision baseline. Request a new one.
        if (fleetRecheckRevision == null) { BeginFleetInspection(); return; }
        if (!FreshInspectionReceipt(ini, block, count, revision))
        { FleetBayFail("Invalid contents receipt."); return; }
        foreach (FleetMember member in fleetState.Roster.Members)
            if (!member.Lost && (member.StoredBay == fleetBayIndex || member.Identity == bay.Stored))
            { FleetBayFail("Hangar inventory disagrees with its tracked miner."); return; }
        FleetMember lost = fleetState.Roster.Find(bay.Stored);
        if (lost != null && lost.StoredBay == fleetBayIndex) lost.StoredBay = -1;
        bay.Retired = false; bay.Stored = ""; bay.StoreOperation = 0;
    }
    if (!bay.Retired && bay.Count != (bay.Stored.Length > 0 ? 1 : 0)) { FleetBayFail("Hangar inventory disagrees with its tracked miner."); return; }
    // A restored request can finish at B or C before this session has checked A.
    // Advance the startup scan only when its next bay was actually inspected.
    if (fleetStartupBay == fleetBayIndex) fleetStartupBay++;
    FinishFleetBay();
}
