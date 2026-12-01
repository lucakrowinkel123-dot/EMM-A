CommanderShipCache flightCache;
long CarrierFleetAddress() { return servicePeer == null ? 0 : servicePeer.EntityId; }
bool FleetTrafficVerified() { return fleetOnline && CarrierServiceReady() && hostSettingsReady && FleetServiceConnector(); }
bool ModuleReady() { return CarrierServiceReady() && hostPilotReady && !hostHold; }

void SendFleetPacket(long recipient, string kind, MyIni payload)
{
    SendCarrierService("fleetRadio", recipient + "\n" + kind + "\n" + payload.ToString());
}

bool FleetSend(MinerSlot slot, string command)
{
    if (!LiveMiner(slot) || !CarrierServiceReady()) return false;
    SendCarrierService("minerRadio", slot.Fleet.Identity + "\n" + command);
    return true;
}

void ReceiveCarrierService(string kind, string data)
{
    if (kind == "seed" && !fleetOnline && Storage.Length == 0)
    {
        StartFleetHost(data);
        if (fleetOnline) SendCarrierService("online", moduleIdentity);
        return;
    }
    if (!fleetOnline || publicFleetHeld) return;
    if (kind == "haulReply") { ReceiveFleetConsoleReply(data); return; }
    if (kind == "host")
    {
        var ini = new MyIni();
        if (!ini.TryParse(data) || ini.Get("Host", "identity").ToString("") != moduleIdentity) { hostSettingsReady = false; return; }
        hostSettingsReady = true;
        hostPilotReady = ini.Get("Host", "pilot").ToBoolean(false);
        hostPilotBusy = ini.Get("Host", "busy").ToBoolean(true);
        hostHold = ini.Get("Host", "hold").ToBoolean(true);
        cockpitAbortPaused = ini.Get("Host", "cockpitHold").ToBoolean(true);
        autopilotEnabled = ini.Get("Host", "autopilot").ToBoolean(true);
        hasTarget = ini.Get("Host", "target").ToBoolean(true);
        emma3AllowMovement = ini.Get("Host", "movement").ToBoolean(false);
        minerHangarEnabled = ini.Get("Host", "hangar").ToBoolean(true);
        minerUseCount = 1;
        minerRouteStartExtra = ini.Get("Host", "routeExtra").ToDouble(0);
        emma3ItemsMode = ini.Get("Host", "items").ToBoolean(false);
        emma3ScriptLogging = ini.Get("Host", "logging").ToBoolean(true);
        var accepted = ini.Get("Host", "flightAccepted").ToString("");
        if (fleetPendingFlight.Length > 0 && accepted == FlightMission()) { fleetPendingFlight = ""; SaveState(); }
        var result = ini.Get("Host", "flightResult").ToString("");
        if (emma3MissionState == Emma3MissionState.FlyingCarrierRoute && accepted == emma3MissionId)
        {
            if (result == "parked") { emma3MissionState = Emma3MissionState.WaitingStationary; mineStationaryTicks = 0; SaveState(); }
            else if (result.StartsWith("error:", StringComparison.Ordinal)) AbortEmma3Mission(result);
        }
        return;
    }
    if (kind != "control" || !hostSettingsReady) return;
    int end = data.IndexOf('\n');
    if (end < 1) return;
    var id = data.Substring(0, end);
    if (!id.StartsWith(moduleIdentity + "/", StringComparison.Ordinal) || !ModuleOperationJournal.IsNewer(id, lastFleetControl)) return;
    lastFleetControl = id;
    lastFleetResult = "";
    captureCommandFeedback = true;
    try { ApplyFleetControl(data.Substring(end + 1)); }
    finally { captureCommandFeedback = false; }
    if (lastFleetResult.Length == 0) lastFleetResult = fleetRecoveryError.Length > 0 ? fleetRecoveryError : "Fleet received " + data.Substring(end + 1) + ". Fleet phase: " + fleetPhase + ".";
    SaveState();
}

string FlightMission()
{
    var ini = new MyIni();
    return ini.TryParse(fleetPendingFlight) ? ini.Get("EMMA3", "missionId").ToString("") : "";
}

void ApplyFleetControl(string action)
{
    if (FleetRenamePending())
    {
        if (action != "off" && action != "stop" && action != "pause") { CommandFeedback("Fleet rename is pending."); return; }
        MyIni rename;
        if (TryReadEmma3Bridge(out rename))
        { rename.Delete("EMMA3", "setupRenameRequest"); rename.Delete("EMMA3", "setupRenameConfirm"); WriteEmma3Bridge(rename); }
    }
    if (StoredUpgradeActive())
    {
        if (action != "off" && action != "stop" && action != "pause") { CommandFeedback("Stored fleet upgrade is active."); return; }
        MyIni blocked;
        if (TryReadEmma3Bridge(out blocked))
        {
            blocked.Set("EMMA3", "setupUpgradeHold", "Stopped by the Carrier.");
            WriteEmma3Bridge(blocked);
        }
    }
    if (fleetReassignIdentity.Length > 0)
    {
        if (action != "off" && action != "stop") { CommandFeedback("Bay reassignment is checking hangars."); return; }
        fleetReassignIdentity = "";
    }
    if (action == "full-reset-prepare") { PrepareFleetFullReset(); return; }
    if (action == "full-reset-cancel") { CancelFleetFullReset(); return; }
    if (action == "full-reset-confirm") { ConfirmFleetFullReset(); return; }
    if (FleetFullResetBusy())
    {
        if (action != "off" && action != "stop") { CommandFeedback("Full reset is pending."); return; }
        CancelFleetFullReset();
    }
    if (action.StartsWith("reassign:", StringComparison.Ordinal) && action.Length == 11)
        BeginFleetReassignment(action[9] - 'a', action[10] - 'a');
    else if (action == "off") SetFullAutoEnabledFromUi(false);
    else if (action == "on") SetFullAutoEnabledFromUi(true);
    else if (action == "pause")
    {
        stationMinerSafetyPause = false;
        scriptPaused = true; fullAutoEnableStationaryTicks = 0; fleetPendingDeploy = "";
        foreach (MinerSlot slot in minerSlots) FleetSend(slot, "pause");
        SaveState();
    }
    else if (action == "resume" && fleetRecoveryError.Length > 0) CommandFeedback("Resume held. " + fleetRecoveryError);
    else if (action == "resume")
    {
        scriptPaused = false;
        foreach (MinerSlot slot in minerSlots) FleetSend(slot, "resume");
        SaveState();
    }
    else if (action == "stop")
    {
        stationMinerSafetyPause = false;
        fullAutoEnabled = false; scriptPaused = true; fullAutoEnableStationaryTicks = 0; fleetPendingDeploy = "";
        finishAndHold = false; fleetPendingFlight = "";
        foreach (MinerSlot slot in minerSlots) FleetSend(slot, "stop");
        StopCarrierStorage(); WriteEmma3Settings(); SaveState();
    }
    else if (action.StartsWith("abort:", StringComparison.Ordinal)) AbortEmma3Mission(action.Substring(6));
    else if (action == "recheck") RecheckHangars();
    else if (action == "recall") StartMinerRecall();
    else if (action == "reset") RequestEmma3Reset();
    else if (action == "soft-reset") RequestSoftReset();
    else if (action == "rejoin")
    {
        if (CanReconnectFleet()) { SendCarrierService("rejoinPermit", ""); CommandFeedback("Rejoin approved."); }
        else CommandFeedback("Rejoin held. Check Miner recovery, traffic and bay status.");
    }
    else if (action == "dimensions") RemoveMinerDimensions();
    else if (action == "store") StartManualHangarStore();
    else if (action == "cycle") StartManualHangarCycle();
    else if (action == "unstore") StartManualHangarDeploy();
    else if (action == "finish:1" || action == "finish:0") { finishAndHold = action == "finish:1"; SaveState(); }
    else if (action.StartsWith("lost:", StringComparison.Ordinal)) ReportFleetLost(action.Substring(5));
    else if (action.StartsWith("deploy:", StringComparison.Ordinal)) RequestMinerHangarAction(action.Substring(7), true);
    else if (action.StartsWith("return:", StringComparison.Ordinal)) RequestMinerHangarAction(action.Substring(7), false);
    nextFleetReport = 0;
}

int ConfirmedFullResetGeneration() { return fleetFullResetGeneration; }
bool FreshMaintenanceInspection() { return fleetReassignIdentity.Length > 0 || fleetFullResetProof.Length > 0 || storedUpgradeActive || fleetRenameActive; }
string fleetReassignIdentity = "", fleetReassignFromRevision = "", fleetReassignToRevision = "";
int fleetReassignFrom, fleetReassignTo;

bool FleetMaintenanceReady()
{
    MyIni bridge;
    return fleetState != null && !fullAutoEnabled && fullAutoEnableStationaryTicks == 0
        && ModuleReady() && !FleetFlightInterlock() && !cockpitAbortPaused && fleetRecoveryError == ""
        && !ManualFleetOperationPending()
        && fleetCycleMiner == "" && fleetState.Traffic.Owner == "" && fleetState.Traffic.Stage == null
        && flightCache.LinearVelocity.LengthSquared() <= 0.01 && flightCache.AngularVelocity.LengthSquared() <= 0.0001
        && TryReadEmma3Bridge(out bridge) && !bridge.Get("EMMA3", "homeRunActive").ToBoolean()
        && bridge.Get("EMMA3", "stationTransferTicket").ToString("") == ""
        && bridge.Get("EMMA3", "completionAck").ToInt32(0) >= emma3CompletionSequence
        && !bridge.Get("EMMA3", "homeHandoff").ToBoolean() && bridge.Get("EMMA3", "unloadIntent").ToString("") == ""
        && bridge.Get("EMMA3", "unloadDelivery").ToString("") == bridge.Get("EMMA3", "unloadDeliveryAck").ToString("");
}
bool FleetReassignmentReady()
{
    return FleetMaintenanceReady() && (fleetPhase == FleetPhase.Idle || fleetPhase == FleetPhase.Resetting) && fleetWork == null;
}
readonly List<IMyTerminalBlock> maintenanceBayMatches = new List<IMyTerminalBlock>();
int MaintenanceBayCount(int bay)
{
    string name = Ca("Hangar - " + (char)('A' + bay));
    maintenanceBayMatches.Clear();
    GridTerminalSystem.GetBlocksOfType(maintenanceBayMatches, block => !block.Closed && block.CubeGrid == Me.CubeGrid && block.CustomName == name);
    return maintenanceBayMatches.Count;
}
string ReassignmentRevision(int bay)
{
    if (MaintenanceBayCount(bay) != 1) return "";
    int count; string revision;
    return VerifiedEmptyBay(bay) && ReadFleetInventory(FleetBayBlock(bay), out count, out revision) && count == 0 ? revision : "";
}
void BeginFleetReassignment(int source, int destination)
{
    if (source < 0 || source >= fleetBays.Length || destination < 0 || destination >= fleetBays.Length
        || !FleetReassignmentReady() || fleetBayKind != "" || fleetStartupBay < fleetBays.Length
        || fleetState.Roster.HomeBayOwned(destination))
    { CommandFeedback("Bay reassignment requires Holding and an unassigned destination bay."); return; }
    var slot = minerSlots.Find(item => LiveMiner(item) && item.Fleet.HomeBay == source);
    if (!FleetReassignmentDocked(slot))
    { CommandFeedback("Dock that Miner on the Carrier connector and stop it first."); return; }
    fleetReassignFromRevision = ReassignmentRevision(source);
    fleetReassignToRevision = ReassignmentRevision(destination);
    if (fleetReassignFromRevision == "" || fleetReassignToRevision == "")
    { CommandFeedback("Both hangars must be present and verified empty."); return; }
    fleetReassignIdentity = slot.Fleet.Identity;
    fleetReassignFrom = source; fleetReassignTo = destination;
    scriptPaused = true; fleetStartupBay = 0;
    BeginFleetInspection();
    CommandFeedback("Bay reassignment. Refreshing hangar contents.");
}
bool FleetReassignmentDocked(MinerSlot slot)
{
    return LiveMiner(slot) && slot.Fleet.StoredBay < 0 && slot.StatusAgeSeconds <= 5 && FleetConnected(slot)
        && !slot.RecallRequested && !slot.FleetPathStarted && !slot.FleetAreaActive && !slot.FleetTravelRequested;
}
void PumpFleetReassignment()
{
    if (fleetReassignIdentity == "") return;
    var slot = FindFleetSlot(fleetReassignIdentity);
    if (!FleetReassignmentReady() || !FleetReassignmentDocked(slot))
    {
        fleetReassignIdentity = "";
        CommandFeedback("Bay reassignment cancelled. Check the docked Miner and hangars.");
        return;
    }
    if (fleetBayKind != "" || fleetStartupBay < fleetBays.Length) return;
    string from = ReassignmentRevision(fleetReassignFrom), to = ReassignmentRevision(fleetReassignTo);
    bool changed = from != "" && to != "" && from != fleetReassignFromRevision && to != fleetReassignToRevision
        && slot.Fleet.HomeBay == fleetReassignFrom
        && fleetState.Roster.ReassignBay(fleetReassignIdentity, fleetReassignTo, VerifiedEmptyBay);
    fleetReassignIdentity = "";
    if (!changed) { CommandFeedback("Bay reassignment refused. Fresh empty-bay receipts required."); return; }
    SyncFleetSlots(); SaveState();
    CommandFeedback(slot.Name + " now owns Hangar " + (char)('A' + slot.Fleet.HomeBay) + ".");
}

bool UseLegacyFleetStage() { return false; }
void PumpScopedFleetStage() { UpdateScopedFleetTraffic(); }
bool ScopedTrafficStage(FleetTraffic.Trip trip)
{
    return trip != null && fleetScopedStage == trip.Miner + "/" + trip.Request;
}
bool WriteScopedApproach(FleetTraffic.Trip trip, MyIni reply) { return WriteScopedFleetPermit(trip, reply); }

void StartMinerRecall()
{
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot) || slot.Fleet.StoredBay >= 0 || !SendFleetEndpoint(slot)) continue;
        slot.RecallRequested = true;
        FleetSend(slot, slot.FleetPathStarted ? "recall" : "dock");
    }
    SaveState();
}

void StartNextEmma3CarrierRoutePoint()
{
    if (hostPilotBusy) { AbortEmma3Mission("Carrier Pilot is busy."); return; }
    var route = new MyIni();
    route.Set("EMMA3", "missionId", emma3MissionId);
    route.Set("EMMA3", "asteroidEntityId", emma3ActiveEntityId);
    route.Set("EMMA3", "carrierRouteCount", emma3CarrierRoutePositions.Count);
    for (int i = 0; i < emma3CarrierRoutePositions.Count; i++)
        route.Set("EMMA3", "carrierRoute" + i, V3ToString(emma3CarrierRoutePositions[i]) + "|"
            + V3ToString(emma3CarrierRouteForwards[i]) + "|" + V3ToString(emma3CarrierRouteUps[i]));
    fleetPendingFlight = route.ToString();
    SaveState();
    SendCarrierService("flight", fleetPendingFlight);
}

void QueueCarrierControl(string action) { SendCarrierService("pilotControl", action); }
void StartAsteroidReport(bool show = true) { nextFleetReport = 0; }
void StopParkedReportClock() { nextFleetReport = 0; }
void CompleteAsteroidReport() { nextFleetReport = 0; }
void BeginCarrierTransitFlightCache() { flightCache.Invalidate(); }
void EndCarrierTransitFlightCache() { flightCache.Invalidate(); }
void RefreshCarrierItems() { }
void MarkCarrierMissionTransition() { }
void MarkProgressStateDirty() { }
void CommandFeedback(string message) { if (captureCommandFeedback) lastFleetResult = message; else SendCarrierService("feedback", message); }
string FleetRuntime() { return GetRuntimeReport(); }

void WriteEmma3Settings()
{
    MyIni ini;
    if (!TryReadEmma3Bridge(out ini)) return;
    ini.Set("EMMA3", "autonomousMining", fullAutoEnabled);
    WriteEmma3Bridge(ini);
}

string BuildFleetSnapshot()
{
    var ini = new MyIni();
    const string section = "FleetService";
    ini.Set(section, "identity", moduleIdentity);
    ini.Set(section, "command", lastFleetControl);
    ini.Set(section, "commandResult", lastFleetResult);
    ini.Set(section, "am", fullAutoEnabled);
    ini.Set(section, "paused", scriptPaused);
    ini.Set(section, "pending", fullAutoEnableStationaryTicks);
    ini.Set(section, "finish", finishAndHold);
    ini.Set(section, "phase", (int)emma3MissionState);
    ini.Set(section, "mission", emma3MissionId);
    ini.Set(section, "asteroid", emma3ActiveEntityId);
    ini.Set(section, "plan", emma3RequestSequence);
    ini.Set(section, "reset", emma3ResetSequence);
    ini.Set(section, "completion", emma3CompletionSequence);
    ini.Set(section, "bay", fleetBayKind);
    ini.Set(section, "fullReset", fleetFullResetGeneration);
    ini.Set(section, "busy", FleetFullResetBusy() || fleetReassignIdentity.Length > 0 || fleetState == null || fleetBayKind.Length > 0 || ManualFleetOperationPending() || fleetState.Traffic.Owner.Length > 0);
    ini.Set(section, "secured", fleetState != null && !StoredUpgradeActive() && FleetAllSecured());
    ini.Set(section, "hold", fleetRechecking ? "Checking " + InspectionLabel() :
        fleetBayKind == "Inspect" && fleetRecoveryError.Length > 0 ? InspectionLabel() + ": " + fleetRecoveryError : fleetRecoveryError);
    int count = fleetState == null ? 0 : fleetState.Roster.Members.Count;
    ini.Set(section, "registered", count);
    for (int i = 0; i < count; i++) WriteFleetUiRow(ini, i);
    return ini.ToString();
}

int UpdateTickDelta() { return 1; }

bool FleetFlightInterlock() { return hostPilotBusy || autopilotEnabled || hasTarget || Runtime.LifetimeTicks < fleetFlightFence; }
void VerifyFleetNavigation(string argument)
{
    const string prefix = "EMMA-CARRIER-VERIFY/1\n";
    if (!argument.StartsWith(prefix, StringComparison.Ordinal) || argument.Length > 512) return;
    string[] fields = argument.Split(new[] { '\n' }, 4);
    if (fields.Length != 4 || !CarrierServiceReady() || !hostSettingsReady || fleetState == null
        || FleetFullResetBusy() || fleetReassignIdentity.Length > 0 || fields[2] != moduleIdentity || fleetRecoveryError.Length > 0 || cockpitAbortPaused) return;
    if (StoredUpgradeActive() || FleetRenamePending()) return;
    bool automatic = fields[3] == "route";
    bool allowed = automatic
        ? fleetPhase == FleetPhase.Transit && fleetPendingFlight.Length > 0 && FleetAllSecured()
        : !ManualFleetOperationPending() && fleetBayKind.Length == 0 && fleetState.Traffic.Owner.Length == 0;
    if (!allowed) return;
    fleetFlightFence = Runtime.LifetimeTicks + 180;
    Me.CustomData = fields[1] + "\nready";
}
