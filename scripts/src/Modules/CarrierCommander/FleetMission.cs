enum FleetPhase { Idle, Securing, CarrierPlan, Transit, TemplateDeploy, WorkPlan, Mining, Completion, Resetting, HaulDrain, HaulReturn, RecoverWork }
FleetPhase fleetPhase;
FleetWorkLedger fleetWork;
int fleetPartialHaulRoute, fleetPlannedMinerLimit;
int fleetMissionPoll;
MinerSlot FirstFleetMiner()
{ foreach (MinerSlot slot in minerSlots) if (LiveMiner(slot)) return slot; return null; }
bool FleetHasWork(string identity, int ordinal = 1)
{
    if (fleetWork != null)
        for (int i = 0; i < fleetWork.Count; i++) if (fleetWork.Owner(i) == identity && --ordinal == 0) return true;
    return false;
}
void CompleteFleetPlanes(string identity, int count)
{
    for (int i = 0; i < fleetWork.Count && count > 0; i++) if (fleetWork.Owner(i) == identity)
    { fleetWork.CompletePlane(fleetWork.Mission, identity, i); count--; }
}
bool LiveMiner(MinerSlot slot) { return slot != null && slot.Fleet != null && !slot.Fleet.Lost; }
bool FleetDimensionsReady()
{
    MyIni bridge;
    return TryReadEmma3Bridge(out bridge) && bridge.Get("EMMA3", "minerDimensions").ToString("").Length > 0
        && bridge.Get("EMMA3", "minerDimensionsStatus").ToString("") == "ready";
}
void RemoveMinerDimensions()
{
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) { ScriptLog("Plugin Bridge unavailable."); return; }
    bridge.Delete("EMMA3", "minerDimensions");
    bridge.Delete("EMMA3", "minerDimensionsCaptureIdentity");
    bridge.Set("EMMA3", "minerDimensionsStatus", "missing");
    bridge.Set("EMMA3", "minerDimensionsCapture", 0);
    WriteEmma3Bridge(bridge);
    ScriptLog("Miner dimensions removed.");
}
bool FleetAllUnloaded()
{ foreach (MinerSlot slot in minerSlots) if (LiveMiner(slot) && !slot.FleetUnloaded) return false; return true; }
bool FleetAllSecured()
{
    if (fleetStartupBay < fleetBays.Length) return false;
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot)) continue;
        if (slot.Fleet.StoredBay >= 0 ? fleetBays[slot.Fleet.StoredBay].Count != 1 : minerHangarEnabled || !FleetConnected(slot)) return false;
    }
    return fleetBayKind.Length == 0 && fleetState.Traffic.Owner.Length == 0;
}
bool CanReconnectFleet()
{
    if (!fullAutoEnabled || scriptPaused || !ModuleReady() || pilotRecoveryBlocked || fleetRecoveryError != ""
        || fleetStartupBay < fleetBays.Length || fleetState == null || fleetBayKind != "" || fleetState.Traffic.Owner != "" || fleetState.Traffic.Stage != null) return false;
    foreach (MinerSlot slot in minerSlots)
        if (LiveMiner(slot) && (slot.Fleet.StoredBay >= 0 ? fleetBays[slot.Fleet.StoredBay].Count != 1
            : slot.FleetPilotEpoch <= 0 || slot.StatusAgeSeconds > 10)) return false;
    return FirstFleetMiner() != null;
}
string FleetRuntime() { return ""; }
void WriteFleetPresence(MyIni bridge)
{
    int count = 0;
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot)) continue;
        bridge.Set("EMMA3", "fleetId" + count, slot.Fleet.Identity); bridge.Set("EMMA3", "fleetCommander" + count, slot.Fleet.Commander);
        bridge.Set("EMMA3", "fleetHomeBay" + count, slot.Fleet.HomeBay);
        bridge.Set("EMMA3", "fleetRemote" + count, slot.Fleet.Remote);
        bridge.Set("EMMA3", "fleetGrid" + count, slot.Fleet.Grid);
        bridge.Set("EMMA3", "fleetPilot" + count, slot.Fleet.Pilot); bridge.Set("EMMA3", "fleetStored" + count, slot.Fleet.StoredBay >= 0);
        bridge.Set("EMMA3", "fleetLabel" + count, slot.Name);
        bridge.Set("EMMA3", "fleetRuntimeCommander" + count, slot.FleetRuntimeCommander); bridge.Set("EMMA3", "fleetRuntimePilot" + count, slot.FleetRuntimePilot);
        count++;
    }
    bridge.Set("EMMA3", "fleetCount", count);
    bridge.Set("EMMA3", "homeSecuringFleet", fleetPhase == FleetPhase.HaulDrain);
    bridge.Set("EMMA3", "homeRuntime", FleetRuntime());
    string proof = bridge.Get("EMMA3", "rejoinRequest").ToString();
    if (proof.Length == 32)
        bridge.Set("EMMA3", "rejoinProof", CanReconnectFleet() ? proof + (cockpitAbortPaused ? "1" : "0") : "");
}
void ObserveFleetWork(MinerSlot slot, MyIni packet)
{
    if (fleetWork == null || packet.Get("Fleet", "mission").ToString("") != fleetWork.Mission) return;
    bool advanced = fleetWork.ObserveLane(slot.Fleet.Identity, packet.Get("Fleet", "plane").ToInt32(), packet.Get("Fleet", "lane").ToInt32(), packet.Get("Fleet", "drilled").ToDouble());
    int completed = packet.Get("Fleet", "completedPlanes").ToInt32(0);
    if (completed <= slot.FleetCompletedPlanes || !FleetHasWork(slot.Fleet.Identity, completed)) { if (advanced) _carrierFullSaveRequested = true; return; }
    CompleteFleetPlanes(slot.Fleet.Identity, completed);
    slot.FleetCompletedPlanes = completed; SaveState();
}
void ReportFleetLost(string identity)
{
    if (fleetState == null || !fleetState.ReportLost(identity)) return;
    if (fleetWork != null) fleetWork.ReportLost(identity);
    ClearMinerOrders(identity);
    foreach (FleetBay bay in fleetBays) if (bay.Stored == identity) bay.Retired = true;
    // Explicit retirement changes authority even while another operation remains held.
    fleetRestoreRaw = fleetState.Save();
    SaveState(); ScriptLog("Lost: " + identity + ". Unfinished work retained.");
}
void ActivateLoadedEmma3Plan()
{
    if (!FleetAllSecured()) { AbortEmma3Mission("Secure Miners before transit."); return; }
    fleetPhase = FleetPhase.Transit; emma3MissionState = Emma3MissionState.FlyingCarrierRoute;
    BeginCarrierTransitFlightCache(); StartNextEmma3CarrierRoutePoint();
}
void RequestEmma3Reset()
{
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) { ScriptLog("Plugin bridge unavailable."); return; }
    emma3ResetSequence = Math.Max(emma3ResetSequence, bridge.Get("EMMA3", "resetSequence").ToInt32()) + 1;
    if (emma3ActiveEntityId != 0) bridge.Set("EMMA3", "resetSkipAsteroid", emma3ActiveEntityId);
    bool flying = fleetPhase == FleetPhase.Transit;
    fleetPhase = FleetPhase.Resetting;
    StopParkedReportClock(); EndCarrierTransitFlightCache();
    carrierPlanLoadJob = null; fleetWork = null; fleetPartialHaulRoute = fleetPlannedMinerLimit = 0;
    fleetUnfinishedWork = fleetFuelRequest = fleetFuelBinding = emma3MissionId = emma3PlanIntent = "";
    emma3MissionState = Emma3MissionState.None; emma3ActiveEntityId = 0; finishAndHold = false;
    emma3CarrierRoutePositions.Clear(); emma3CarrierRouteForwards.Clear(); emma3CarrierRouteUps.Clear();
    foreach (MinerSlot slot in minerSlots)
    {
        slot.FleetAssignment = ""; slot.FleetRouteOffset = slot.FleetCompletedPlanes = 0;
        slot.FleetRemainingWork = -1; slot.FleetRouteAck = false; slot.FleetUnloaded = false;
        slot.RecallRequested = false;
        // An active miner still needs its return path to leave the cut safely.
        if (slot.Fleet == null || slot.Fleet.StoredBay >= 0) slot.FleetPathStarted = false;
    }
    if (flying) QueueCarrierControl("stop");
    SaveState();
    PublishFleetReset(bridge);
    ScriptLog("Clean reset requested.");
}
void RequestSoftReset()
{
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || fleetBayKind != "" && fleetBayKind != "Inspect"
        || bridge.Get("EMMA3", "homeRunActive").ToBoolean() || bridge.Get("EMMA3", "homeHandoff").ToBoolean()
        || fleetPhase == FleetPhase.Completion && bridge.Get("EMMA3", "completionAck").ToInt32(0) < emma3CompletionSequence)
    { CommandFeedback("Soft reset held by an active operation."); return; }
    SetFullAutoEnabledFromUi(false);
    RequestEmma3Reset();
    fleetStartupBay = 0;
    CommandFeedback("Soft reset. Checking hangars.");
}
void PublishFleetReset(MyIni bridge)
{
    bridge.Set("EMMA3", "resetSequence", emma3ResetSequence);
    if (ConfirmedFullResetGeneration() == emma3ResetSequence)
    {
        bridge.Set("EMMA3", "fleetFullReset", emma3ResetSequence);
        bridge.Delete("EMMA3", "fleetCleanReset");
        bridge.Delete("EMMA3", "resetSkipAsteroid");
    }
    else bridge.Set("EMMA3", "fleetCleanReset", emma3ResetSequence);
    bridge.Delete("EMMA3", "homeMiningRescan"); bridge.Delete("EMMA3", "lossMission");
    bridge.Set("EMMA3", "command", "reset"); bridge.Set("EMMA3", "state", "requested");
    WriteEmma3Bridge(bridge);
}
void SecureMissionMiners()
{
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot) || slot.Fleet.StoredBay >= 0) continue;
        if (FleetConnected(slot)) { if (minerHangarEnabled) EnsureFleetStored(slot); }
        else if (fleetBayMember != slot.Fleet.Identity && (!slot.RecallRequested || runtime % 600 == 0))
        { if (!SendFleetEndpoint(slot)) continue; slot.RecallRequested = true; FleetSend(slot, slot.FleetPathStarted ? "recall" : "dock"); SaveState(); }
    }
}
void UpdateFullAuto()
{
    if (!fullAutoEnabled || scriptPaused || fleetRecoveryError.Length > 0) return;
    // Inventory is deliberately unknown after reload until every bay is inspected.
    // Keep the ready plan and incremental loader intact while that check runs.
    if (fleetStartupBay < fleetBays.Length) return;
    if (fleetPhase == FleetPhase.Resetting)
    {
        if (!FleetResetAcknowledged()) return;
    }
    if (fleetPhase == FleetPhase.HaulDrain) { PumpPartialHaulDrain(); return; }
    if (fleetPhase == FleetPhase.HaulReturn)
    {
        if (!TryReplanAfterHaul()) return;
    }
    if (fleetPhase == FleetPhase.RecoverWork)
    {
        SecureMissionMiners();
        MyIni resume;
        if (FleetAllSecured() && fleetWork != null && FleetDimensionsReady() && TryReadEmma3Bridge(out resume))
        {
            fleetState.Traffic.RetireSecuredMiningTrips();
            fleetUnfinishedWork = fleetWork.Save();
            RequestRemainingWork(resume);
        }
        return;
    }
    if (carrierPlanLoadJob != null)
    {
        int loaded = PumpEmma3ReadyPlanLoad();
        if (loaded < 0) AbortEmma3Mission("Invalid Carrier route."); else if (loaded > 0) ActivateLoadedEmma3Plan();
        return;
    }
    if (fleetPhase == FleetPhase.Transit)
    {
        if (emma3MissionState != Emma3MissionState.WaitingStationary) return;
        if (flightCache.LinearVelocity.Length() > Math.Max(0, mineStationarySpeedMps)) { mineStationaryTicks = 0; return; }
        if (++mineStationaryTicks < Math.Max(1, mineStationaryConfirmTicks)) return;
        fleetPhase = FleetPhase.TemplateDeploy; SaveState();
    }
    if (fleetPhase == FleetPhase.TemplateDeploy)
    {
        if (FirstFleetMiner() == null) { AbortEmma3Mission("No registered miners remain."); return; }
        if (fleetBayKind.Length > 0 || !FleetDimensionsReady()) return;
        fleetPhase = FleetPhase.WorkPlan; RequestEmma3Plan(false, emma3ActiveEntityId, true); SaveState(); return;
    }
    if (fleetPhase == FleetPhase.Mining)
    {
        if (runtime % 60 == 0 && TryStartPartialHaul()) return;
        foreach (MinerSlot slot in minerSlots)
        {
            if (!LiveMiner(slot) || slot.FleetUnloaded || !slot.FleetRouteAck || slot.FleetPathStarted) continue;
            MyIni fuelBridge;
            if (!TryReadEmma3Bridge(out fuelBridge) || !FleetEnsureFuel(slot, fuelBridge)) return;
            if (runtime % 60 == 0) FleetSend(slot, "PathStart|" + fleetWork.Mission);
            return; // Wait for this miner's start acknowledgement before releasing the next one.
        }
        PumpFleetRoutes();
        foreach (MinerSlot slot in minerSlots)
        {
            if (!LiveMiner(slot)) continue;
            if (slot.FleetUnloaded && minerHangarEnabled && slot.Fleet.StoredBay < 0) EnsureFleetStored(slot);
        }
        if (!FleetAllUnloaded()) return;
        if (fleetWork == null || !fleetWork.Finished) { AbortEmma3Mission("Unload and mining ledger differ."); return; }
        if (!fleetWork.Complete || fleetWork.StopAfterAsteroid)
        {
            if (!FleetAllSecured()) return;
            fleetUnfinishedWork = fleetWork.Save(); SetFullAutoEnabledFromUi(false);
            MyIni partial; if (TryReadEmma3Bridge(out partial)) { partial.Set("EMMA3", "state", "partial"); partial.Set("EMMA3", "message", "Stopped: reported-lost miner has unfinished planes"); WriteEmma3Bridge(partial); }
            ScriptLog("AM stopped: reported-lost miner has unfinished planes."); return;
        }
        CompleteEmma3Mission(); return;
    }
    if (fleetPhase == FleetPhase.Completion)
    {
        SecureMissionMiners();
        MyIni completion;
        if (!TryReadEmma3Bridge(out completion)) return;
        if (completion.Get("EMMA3", "completionAck").ToInt32(0) < emma3CompletionSequence)
        {
            if (completion.Get("EMMA3","completionSequence").ToInt32() != emma3CompletionSequence ||
                completion.Get("EMMA3","completedEntityId").ToInt64() != fleetWork.Asteroid) PublishFleetCompletion(completion);
            return;
        }
        if (!FleetAllSecured()) return;
        if (finishAndHold) { finishAndHold = false; SetFullAutoEnabledFromUi(false); return; }
        if (HaulOnCompletion(completion)) return;
        fleetWork = null; emma3MissionId = fleetFuelRequest = fleetFuelBinding = ""; emma3ActiveEntityId = 0; fleetPhase = FleetPhase.Securing; emma3MissionState = Emma3MissionState.None; SaveState();
    }
    if (fleetPhase == FleetPhase.Securing || fleetPhase == FleetPhase.Resetting)
    {
        SecureMissionMiners();
        if (!FleetAllSecured()) return;
        if (!FleetDimensionsReady())
        {
            if (runtime % 600 == 0) ScriptLog("Register a Miner to capture dimensions.");
            return;
        }
        MyIni presence; if (!TryReadEmma3Bridge(out presence)) { AbortEmma3Mission("Plugin bridge unavailable."); return; }
        if (fleetPhase == FleetPhase.Resetting) fleetState.Traffic.RetireSecuredMiningTrips();
        WriteFleetPresence(presence); WriteEmma3Bridge(presence);
        fleetPhase = FleetPhase.CarrierPlan; RequestEmma3Plan(true, 0, true); SaveState(); return;
    }
    if (fleetPhase != FleetPhase.CarrierPlan && fleetPhase != FleetPhase.WorkPlan) return;
    if (--fleetMissionPoll > 0) return; fleetMissionPoll = 60;
    MyIni bridge; if (!TryReadEmma3Bridge(out bridge)) return;
    if (!EnsureFleetPlanRequest(bridge)) return;
    var state = bridge.Get("EMMA3", "state").ToString("");
    if (state == "error" || state == "aborted")
    {
        var reason = bridge.Get("EMMA3", "message").ToString("Planning failed");
        if (bridge.Get("EMMA3","planningExhausted").ToBoolean(false)) { SetFullAutoEnabledFromUi(false); ScriptLog(reason); }
        else AbortEmma3Mission(reason);
        return;
    }
    if (state != "ready" || !emma3AllowMovement) return;
    if (fleetPhase == FleetPhase.CarrierPlan)
    {
        if (!BeginEmma3ReadyPlanLoad(bridge)) AbortEmma3Mission("Invalid Carrier transit plan.");
        return;
    }
    var mission = bridge.Get("EMMA3", "fleetAssignmentMission").ToString("");
    var owners = bridge.Get("EMMA3", "fleetOwners").ToString("").Split(',');
    int members = bridge.Get("EMMA3", "fleetAssignmentCount").ToInt32(0);
    long asteroid = bridge.Get("EMMA3", "asteroidEntityId").ToInt64(0);
    if (mission.Length == 0 || mission != bridge.Get("EMMA3", "missionId").ToString("") || asteroid != emma3ActiveEntityId
        || !fleetState.Roster.AcceptsAssignment(members, bridge.Get("EMMA3", "fleetAssignment0").ToString("")) || owners.Length != bridge.Get("EMMA3", "planeCount").ToInt32(0))
    { AbortEmma3Mission("Invalid fleet assignment manifest."); return; }
    var assigned = new string[owners.Length];
    for (int i = 0; i < owners.Length; i++)
    {
        int owner; if (!int.TryParse(owners[i], out owner) || owner < -1 || owner >= members) { AbortEmma3Mission("Invalid plane owner."); return; }
        assigned[i] = owner < 0 ? "" : bridge.Get("EMMA3", "fleetAssignment" + owner).ToString("");
        if (owner >= 0 && FindFleetSlot(assigned[i]) == null) { AbortEmma3Mission("Unknown fleet assignment identity."); return; }
    }
    if (!InstallFleetBorderPlan(bridge.Get("EMMA3", "fleetBorderMap").ToString(""), assigned.Length))
    { AbortEmma3Mission("Invalid Ice border lease manifest."); return; }
    fleetPartialHaulRoute = 0; fleetPlannedMinerLimit = members;
    bridge.Delete("EMMA3", "homeMiningRescan");
    WriteEmma3Bridge(bridge);
    fleetWork = FleetWorkLedger.Create(mission, asteroid, assigned); emma3MissionId = mission;
    foreach (MinerSlot slot in minerSlots)
    {
        // A pending planner result can retain an owner reported lost before this ledger existed.
        if (slot.Fleet != null && slot.Fleet.Lost && FleetHasWork(slot.Fleet.Identity)) fleetWork.ReportLost(slot.Fleet.Identity);
        slot.FleetAssignment = ""; slot.FleetRouteOffset = slot.FleetCompletedPlanes = 0;
        slot.FleetRemainingWork = -1;
        slot.FleetCargoDeferred = false;
        slot.FleetPathStarted = slot.FleetRouteAck = false; slot.FleetUnloaded = slot.Fleet == null || !FleetHasWork(slot.Fleet.Identity);
    }
    for (int i = 0; i < members; i++)
    {
        MinerSlot slot = FindFleetSlot(bridge.Get("EMMA3", "fleetAssignment" + i).ToString(""));
        if (slot != null) slot.FleetRemainingWork = FleetWorkEstimate.Remaining(bridge.Get("EMMA3", "fleetWorkMeters" + i).ToDouble(-1), 0);
    }
    fleetPhase = FleetPhase.Mining; emma3MissionState = Emma3MissionState.WaitingMiner; StartAsteroidReport(); SaveState();
}
bool TryStartPartialHaul()
{
    const string section = "EMMA3";
    MyIni load;
    if (fleetWork == null || fleetWork.Finished || fleetWork.StopAfterAsteroid || finishAndHold
        || !minerHangarEnabled || !TryReadEmma3Bridge(out load) || !load.Get(section, "allowMovement").ToBoolean()
        || !load.Get(section, "homeHaulEnabled").ToBoolean() || !load.Get(section, "homeStartAtFull").ToBoolean()
        || load.Get(section, "homeLoadState").ToString("") != "full"
        || load.Get(section, "homeStationName").ToString("") == "" || load.Get(section, "homeBerthPosition").ToString("") == "") return false;
    long age = DateTime.UtcNow.Ticks - load.Get(section, "homeLoadMeasuredUtc").ToInt64(0);
    if (age < 0 || age > 5 * TimeSpan.TicksPerSecond) return false;
    fleetPhase = FleetPhase.HaulDrain;
    SaveState();
    ScriptLog("Carrier at load limit. Securing Miners before hauling.");
    return true;
}
void PumpPartialHaulDrain()
{
    if (fleetWork == null || fleetWork.StopAfterAsteroid)
    { AbortEmma3Mission("Hauling held. Unfinished Miner work needs recovery."); return; }
    // A working Miner needs a verified unload or an intact, sealed hold for the station.
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot) || slot.Fleet.StoredBay >= 0) continue;
        if (FleetConnected(slot)) { if (!slot.FleetPathStarted || slot.FleetUnloaded || slot.FleetCargoDeferred) EnsureFleetStored(slot); }
        else if (fleetBayMember != slot.Fleet.Identity && (!slot.RecallRequested || runtime % 600 == 0))
        {
            if (!SendFleetEndpoint(slot)) continue;
            slot.RecallRequested = true;
            FleetSend(slot, slot.FleetPathStarted ? "HaulStow|" + fleetWork.Mission : "dock");
            SaveState();
        }
    }
    if (!FleetAllSecured()) return;
    if (fleetWork.Complete && FleetAllUnloaded()) { CompleteEmma3Mission(); return; }

    MyIni load;
    if (!TryReadEmma3Bridge(out load) || !load.Get("EMMA3", "homeLoadSecured").ToBoolean()) return;
    int lastRoute = Math.Max(load.Get("EMMA3", "homeRouteRequest").ToInt32(0), load.Get("EMMA3", "homeRouteResponse").ToInt32(0));
    if (lastRoute == int.MaxValue) { AbortEmma3Mission("Station route sequence exhausted."); return; }
    fleetUnfinishedWork = fleetWork.Save();
    fleetState.Traffic.RetireSecuredMiningTrips();
    fleetPartialHaulRoute = Math.Max(0, lastRoute) + 1;
    fleetPhase = FleetPhase.HaulReturn;
    SetFullAutoEnabledFromUi(false);
    PublishPartialHaulHandoff();
}
void PublishPartialHaulHandoff()
{
    const string section = "EMMA3";
    if (fleetPhase != FleetPhase.HaulReturn || fullAutoEnabled || !FleetAllSecured()) return;
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || bridge.Get(section, "homeRunActive").ToBoolean()
        || bridge.Get(section, "homeRunRouteUsed").ToInt32(0) >= fleetPartialHaulRoute
        || bridge.Get(section, "homeRouteRequest").ToInt32(0) >= fleetPartialHaulRoute) return;
    bridge.Set(section, "homeHandoff", true);
    bridge.Set(section, "homeResumeMining", true);
    bridge.Set(section, "homeRouteRequest", fleetPartialHaulRoute);
    WriteEmma3Bridge(bridge);
}
bool PartialHaulReturned(MyIni bridge)
{
    return fleetPartialHaulRoute > 0 && bridge.Get("EMMA3", "homeRunState").ToString("") == "complete"
        && !bridge.Get("EMMA3", "homeRunActive").ToBoolean() && !bridge.Get("EMMA3", "homeHandoff").ToBoolean()
        && bridge.Get("EMMA3", "homeRunRouteUsed").ToInt32(0) == fleetPartialHaulRoute
        && bridge.Get("EMMA3", "homeRouteResponse").ToInt32(0) == fleetPartialHaulRoute;
}
bool TryReplanAfterHaul()
{
    MyIni bridge;
    if (!FleetAllSecured() || !TryReadEmma3Bridge(out bridge) || !PartialHaulReturned(bridge)
        || fleetWork == null || !FleetDimensionsReady()) return false;
    if (fleetWork.Complete)
    {
        foreach (MinerSlot slot in minerSlots) if (slot.FleetCargoDeferred)
        { slot.FleetCargoDeferred = false; slot.FleetUnloaded = true; }
        if (FleetAllUnloaded())
        {
            fleetPartialHaulRoute = 0;
            CompleteEmma3Mission();
            return false;
        }
    }
    return RequestRemainingWork(bridge);
}
bool RequestRemainingWork(MyIni bridge)
{
    long asteroid = fleetWork.Asteroid;
    int request = Math.Max(emma3RequestSequence, bridge.Get("EMMA3", "request").ToInt32(0));
    if (request == int.MaxValue) { AbortEmma3Mission("Planning sequence exhausted."); return false; }
    bridge.Delete("EMMA3", "lossMission");
    if (fleetPhase == FleetPhase.RecoverWork && fleetWork.StopAfterAsteroid)
    {
        if (bridge.Get("EMMA3","fleetAssignmentMission").ToString() != fleetWork.Mission)
        { AbortEmma3Mission("Lost Miner recovery needs the original fleet assignment."); return false; }
        bridge.Set("EMMA3","lossMission",fleetWork.Mission);
        int members = bridge.Get("EMMA3","fleetAssignmentCount").ToInt32();
        for (int i = 0; i < members; i++)
            bridge.Set("EMMA3","lossRows" + i,fleetWork.RecoveryRows(bridge.Get("EMMA3","fleetAssignment" + i).ToString()));
    }
    bridge.Set("EMMA3", "homeMiningRescan", request + 1);
    WriteFleetPresence(bridge); WriteEmma3Bridge(bridge);
    emma3ActiveEntityId = asteroid;
    fleetPhase = FleetPhase.WorkPlan;
    RequestEmma3Plan(false, asteroid, true);
    SaveState();
    return true;
}
bool HaulOnCompletion(MyIni bridge)
{
    const string section = "EMMA3";
    if (!bridge.Get(section, "homeHaulEnabled").ToBoolean() || !bridge.Get(section, "homeStartAtFull").ToBoolean()) return false;
    if (!bridge.Get(section, "homeLoadSecured").ToBoolean()) return true;
    if (bridge.Get(section, "homeLoadState").ToString() != "full") return false;
    bridge.Set(section, "homeHandoff", true);
    bridge.Set(section, "homeResumeMining", true);
    bridge.Set(section, "homeRouteRequest", bridge.Get(section, "homeRouteResponse").ToInt32() + 1);
    WriteEmma3Bridge(bridge);
    SetFullAutoEnabledFromUi(false);
    return true;
}
bool FleetResetAcknowledged()
{
    MyIni reset;
    if (!TryReadEmma3Bridge(out reset)) return false;
    if (reset.Get("EMMA3", "resetSequence").ToInt32() < emma3ResetSequence) PublishFleetReset(reset);
    return reset.Get("EMMA3", "resetAck").ToInt32() == emma3ResetSequence;
}
bool EnsureFleetPlanRequest(MyIni bridge)
{
    int request = bridge.Get("EMMA3", "request").ToInt32(0);
    if (request > emma3RequestSequence || (request == emma3RequestSequence && bridge.Get("EMMA3", "command").ToString("") != "plan")) return false;
    bool carrier = fleetPhase == FleetPhase.CarrierPlan;
    var kind = carrier ? "carrier" : "full";
    long target = carrier ? 0 : emma3ActiveEntityId;
    if (emma3PlanIntent.Length == 0) { emma3PlanIntent = Me.EntityId + "/" + emma3RequestSequence + "/" + DateTime.UtcNow.Ticks; SaveState(); }
    var state = bridge.Get("EMMA3", "state").ToString("");
    bool terminal = state == "ready" || state == "ready_dryrun" || state == "error" || state == "aborted";
    if (request == emma3RequestSequence && bridge.Get("EMMA3", "planIntent").ToString("") == emma3PlanIntent
        && bridge.Get("EMMA3", "planType").ToString("") == kind && bridge.Get("EMMA3", "requestedAsteroidEntityId").ToInt64(0) == target
        && (!terminal || (bridge.Get("EMMA3", "planResultRequest").ToInt32(0) == emma3RequestSequence
            && bridge.Get("EMMA3", "planResultIntent").ToString("") == emma3PlanIntent
            && bridge.Get("EMMA3", "planResultType").ToString("") == kind && bridge.Get("EMMA3", "planResultTarget").ToInt64(0) == target))) return true;
    bridge.Set("EMMA3", "request", emma3RequestSequence); bridge.Set("EMMA3", "command", "plan");
    bridge.Set("EMMA3", "planIntent", emma3PlanIntent); bridge.Set("EMMA3", "planType", kind);
    bridge.Set("EMMA3", "requestedAsteroidEntityId", target); bridge.Set("EMMA3", "projectMinerDockPose", !carrier);
    bridge.Set("EMMA3", "state", "requested"); bridge.Set("EMMA3", "message", "Awaiting correlated planning response");
    WriteEmma3Bridge(bridge); return false;
}
void CompleteEmma3Mission()
{
    if (fleetWork == null || !fleetWork.Complete || !FleetAllUnloaded()) return;
    MyIni bridge; if (!TryReadEmma3Bridge(out bridge)) { AbortEmma3Mission("Completion bridge unavailable."); return; }
    CompleteAsteroidReport(); EndCarrierTransitFlightCache();
    emma3CompletionSequence = Math.Max(emma3CompletionSequence, bridge.Get("EMMA3", "completionSequence").ToInt32(0)) + 1;
    fleetPhase = FleetPhase.Completion; emma3MissionState = Emma3MissionState.WaitingCompletionAck; SaveState(); PublishFleetCompletion(bridge);
}
void PublishFleetCompletion(MyIni bridge)
{
    if (fleetWork == null || !fleetWork.Complete) return;
    bridge.Set("EMMA3", "completionSequence", emma3CompletionSequence); bridge.Set("EMMA3", "completedEntityId", fleetWork.Asteroid);
    bridge.Set("EMMA3", "state", "completed"); bridge.Set("EMMA3", "message", "Mining and unloading complete."); WriteEmma3Bridge(bridge);
}
void AbortEmma3Mission(string reason, bool pauseMiners = true)
{
    fullAutoEnabled = false; StopParkedReportClock(); EndCarrierTransitFlightCache(); QueueCarrierControl("pause");
    if (pauseMiners) foreach (MinerSlot slot in minerSlots) FleetSend(slot, "pause|am");
    MyIni bridge; if (TryReadEmma3Bridge(out bridge)) { bridge.Set("EMMA3", "state", "aborted"); bridge.Set("EMMA3", "message", reason); bridge.Set("EMMA3", "autonomousMining", false); WriteEmma3Bridge(bridge); }
    SaveState(); ScriptLog("AM held: " + reason);
}
void StartManualHangarStore(bool cycle = false)
{
    if (!ManualFleetEnabled()) return;
    if (fleetRecoveryError != "")
    {
        var message = fleetRecoveryError == StoreContainmentHold ? "Run Stop on the Miner, then HangarStore." : fleetRecoveryError;
        CommandFeedback(message); ScriptLog(message); return;
    }
    foreach (MinerSlot slot in minerSlots) if (FleetConnected(slot))
    {
        YieldQueuedDeployment();
        if (ManualBayAvailable() && EnsureFleetStored(slot) && fleetRecoveryError == "")
        {
            if (cycle) fleetCycleMiner = slot.Fleet.Identity;
            ResumeManualFleet(slot); SaveState();
            ScriptLog("Storage requested for " + slot.Name + ". Waiting for bay confirmation.");
        }
        else ScriptLog(ManualBayWait());
        return;
    }
    ScriptLog("Dock a registered Miner to store it.");
}
void StartManualHangarDeploy()
{
    if (!ManualFleetEnabled()) return;
    foreach (MinerSlot slot in minerSlots) if (LiveMiner(slot) && slot.Fleet.StoredBay >= 0)
    {
        if (ManualBayAvailable() && StartFleetBay(slot, slot.Fleet.StoredBay, "Deploy", true) && fleetRecoveryError == "")
        { ResumeManualFleet(slot); SaveState(); ScriptLog("Deployment requested for " + slot.Name + ". Waiting for bay confirmation."); }
        else ScriptLog(ManualBayWait());
        return;
    }
    ScriptLog("No registered Miner is available in storage.");
}
string fleetPendingDeploy = "";
bool ManualFleetOperationPending()
{
    return fleetRegisterMiner != "" || fleetPendingDeploy != "" || fleetBayPark && fleetBayKind == "Deploy";
}
void RequestMinerHangarAction(string identity, bool deploy)
{
    MinerSlot slot = FindFleetSlot(identity);
    if (!LiveMiner(slot)) { ScriptLog("Miner unavailable."); return; }
    if (!deploy && (!slot.ManualParked || fullAutoEnabled))
    {
        if (slot.Fleet.StoredBay < 0) { slot.RecallRequested = true; FleetSend(slot, "recall"); ScriptLog("Recall requested."); }
        else ScriptLog("Miner is already stored.");
        return;
    }
    if (fullAutoEnabled || ManualFleetOperationPending() || fleetCycleMiner != "" || fleetState.Traffic.Owner.Length > 0
        || (fleetBayKind != "" && (!deploy || fleetBayKind != "Inspect")) || autopilotEnabled || hasTarget || cockpitAbortPaused)
    { ScriptLog("Stop AM and finish fleet operations."); return; }
    if (deploy)
    {
        if (slot.Fleet.StoredBay < 0) { ScriptLog("Miner is already deployed."); return; }
        if (minerSlots.Exists(miner => miner.ManualParked && LiveMiner(miner)))
        { ScriptLog("Recall the Miner at Dock Pose 2."); return; }
        if (fleetRecoveryError != "" && !TryRecheckHangars()) { ScriptLog(fleetRecoveryError); return; }
        fleetPendingDeploy = identity;
        SaveState();
        ScriptLog("Deploy requested.");
        PumpSelectedDeploy();
    }
    else if (slot.Fleet.StoredBay < 0 && RegistrationStoreBlocker(slot.Fleet.HomeBay) == "")
    {
        fleetRegisterMiner = identity;
        ResumeManualFleet(slot);
        SaveState();
        ScriptLog("Recall requested.");
    }
    else ScriptLog("Recall needs an empty bay.");
}
void PumpSelectedDeploy()
{
    if (fleetPendingDeploy == "" || fullAutoEnabled || RegistrationHangarBlocker() != "" || fleetState.Traffic.Owner != "") return;
    MinerSlot slot = FindFleetSlot(fleetPendingDeploy);
    fleetPendingDeploy = "";
    bool paused = scriptPaused;
    scriptPaused = false;
    // The transaction's first checkpoint must already contain its manual wake state.
    if (LiveMiner(slot) && slot.Fleet.StoredBay >= 0
        && StartFleetBay(slot, slot.Fleet.StoredBay, "Deploy", true, true)) return;
    scriptPaused = paused;
    SaveState();
    ScriptLog("Deploy needs a stored Miner.");
}
void StartManualHangarCycle() { StartManualHangarStore(true); }
bool ManualFleetEnabled()
{
    if (fullAutoEnabled) ScriptLog("Stop AM first.");
    return !fullAutoEnabled;
}
string ManualBayWait()
{
    if (fleetRecoveryError.Length > 0) return fleetRecoveryError;
    if (fleetRechecking) return "Checking " + InspectionLabel() + ".";
    if (fleetBayKind.Length > 0) return "Bay operation active: " + fleetBayKind + " / " + fleetBayStep;
    if (cockpitAbortPaused) return "Traffic held after leaving the cockpit.";
    return "Bay unavailable. Check the assigned bay, Miner and traffic status.";
}
bool ManualBayAvailable() { return !fleetRechecking && fleetBayKind == "" && fleetRecoveryError == "" && !cockpitAbortPaused; }
void ResumeManualFleet(MinerSlot slot){scriptPaused=false;FleetSend(slot,"resume");}
void UpdateManualHangarCycle() { }
void EnsureHangarManagerConfiguration() { }
bool TryGetFreshHangarInventoryCount(out int count) { count = -1; return false; }
void UpdateHangarManagerRefreshPoseResult() { }
void UpdateHangarManagerRefreshContentsResult() { }
void UpdateHangarManagerEnableResult() { }
void UpdateHangarManagerStoreResult() { }
void UpdateHangarManagerDisableResult() { }
void UpdateHangarManagerDeployResult() { }
void UpdateHangarInventorySnapshot() { }
void PollMinerPathCompletion() { }
void PollMinerProgress() { }
