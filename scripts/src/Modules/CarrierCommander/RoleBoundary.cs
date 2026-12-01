const string serviceLocalRole = "Commander", servicePeerRole = "Fleet";
string fleetSeed = "", fleetPendingCommand = "", fleetPendingCommandId = "";
string fleetFlightMission = "", fleetFlightResult = "";
string fleetConsoleRequestNotice = "", fleetUiReceiptId = "";
string fleetRecoveryError = "Waiting for Fleet", fleetBayKind = "";
bool fleetOnline, fleetBusy = true, fleetSecured, fleetHandoffComplete;
int navigationPermitSequence;
MyIni fleetProjection = new MyIni();
long fleetStateFrame;
int fleetRegistered;

void UpdateCommanderFleetService()
{
    UpdateCarrierService();
    if (fleetOnline && (!CarrierServiceReady() || Runtime.LifetimeTicks - fleetStateFrame > 180))
    {
        fleetOnline = false;
        fleetBusy = true;
        fleetSecured = false;
        fleetRecoveryError = "Fleet contact lost";
        QueueCarrierControl("pause");
    }
    if (runtime % 15 == 0) PublishFleetHostSettings();
    if (runtime % 30 == 0) SendPendingFleetControl();
}

void PublishFleetHostSettings()
{
    var ini = new MyIni();
    const string section = "Host";
    ini.Set(section, "identity", moduleIdentity);
    ini.Set(section, "pilot", ModuleReady() && !pilotRecoveryBlocked);
    ini.Set(section, "busy", moduleOperation.State == "accepted" || CarrierStopPending());
    ini.Set(section, "hold", scriptPaused && !fullAutoEnabled && fleetPendingCommand == "stop");
    ini.Set(section, "cockpitHold", cockpitAbortPaused);
    ini.Set(section, "autopilot", autopilotEnabled);
    ini.Set(section, "target", hasTarget);
    ini.Set(section, "movement", emma3AllowMovement);
    ini.Set(section, "hangar", minerHangarEnabled);
    ini.Set(section, "miners", minerUseCount);
    ini.Set(section, "routeExtra", minerRouteStartExtra);
    ini.Set(section, "items", emma3ItemsMode);
    ini.Set(section, "logging", emma3ScriptLogging);
    ini.Set(section, "flightAccepted", fleetFlightMission);
    ini.Set(section, "flightResult", fleetFlightResult);
    SendCarrierService("host", ini.ToString());
}

void ReceiveCarrierService(string kind, string data)
{
    if (kind == "seed")
    {
        if (fleetHandoffComplete)
        {
            fleetRecoveryError = "Fleet checkpoint missing after handoff.";
            return;
        }
        if (fleetSeed.Length == 0) fleetSeed = BuildLegacyFleetSeed(new MyIni());
        SendCarrierService("seed", fleetSeed);
        return;
    }
    if (kind == "online")
    {
        if (data == moduleIdentity) PublishFleetHostSettings();
        return;
    }
    if (kind == "state")
    {
        var projection = new MyIni();
        if (!projection.TryParse(data) || projection.Get("FleetService", "identity").ToString("") != moduleIdentity) return;
        fleetProjection = projection;
        fleetStateFrame = Runtime.LifetimeTicks;
        AcceptFleetSnapshot();
        return;
    }
    if (!fleetOnline) return;
    if (kind == "pilotControl")
    {
        if (data == "pause" || data == "resume" || data == "stop") QueueCarrierControl(data);
        return;
    }
    if (kind == "flight") { AcceptFleetFlight(data); return; }
    if (kind == "haulCommand") { UpdateHauling(data); return; }
    if (kind == "haulRequest")
    {
        int split = data.IndexOf('\n');
        long ticket;
        if (split <= 0 || !long.TryParse(data.Substring(0, split), out ticket) || ticket <= 0) return;
        UpdateHauling(data.Substring(split + 1));
        SendCarrierService("haulReply", data.Substring(0, split + 1) + haulNotice);
        return;
    }
    if (kind == "rejoinPermit") { CommanderRemoteCommand("plugincontinue"); return; }
    if (kind == "feedback") { CommandFeedback(data); ScriptLog(data); return; }
    int first = data.IndexOf('\n');
    if (first < 1) return;
    if (kind == "minerRadio")
    {
        string identity = data.Substring(0, first);
        if (!identity.StartsWith(moduleIdentity + "/", StringComparison.Ordinal)) return;
        IGC.SendBroadcastMessage(shipNames.Channel("EMM_A_MINER_COMMAND/Fleet/" + identity), data.Substring(first + 1));
    }
    else if (kind == "fleetRadio")
    {
        int second = data.IndexOf('\n', first + 1);
        long recipient;
        if (second <= first + 1 || !long.TryParse(data.Substring(0, first), out recipient)) return;
        IGC.SendBroadcastMessage(shipNames.Channel("EMMA-FLEET/0.9.00/1"),
            new MyTuple<long, string, string>(recipient, data.Substring(first + 1, second - first - 1), data.Substring(second + 1)));
    }
}

void AcceptFleetSnapshot()
{
    const string section = "FleetService";
    var before = emma3MissionState;
    var missionBefore = emma3MissionId;
    var asteroidBefore = emma3ActiveEntityId;
    fleetOnline = true;
    if (!fleetHandoffComplete)
    {
        fleetHandoffComplete = true;
        SaveState();
    }
    fleetBusy = fleetProjection.Get(section, "busy").ToBoolean(true);
    fleetSecured = fleetProjection.Get(section, "secured").ToBoolean(false);
    fleetRegistered = Math.Max(0, Math.Min(4, fleetProjection.Get(section, "registered").ToInt32(0)));
    fleetBayKind = fleetProjection.Get(section, "bay").ToString("");
    fleetRecoveryError = fleetProjection.Get(section, "hold").ToString("");
    fullAutoEnabled = fleetProjection.Get(section, "am").ToBoolean(false);
    fullAutoEnableStationaryTicks = fleetProjection.Get(section, "pending").ToInt32(0);
    finishAndHold = fleetProjection.Get(section, "finish").ToBoolean(false);
    emma3MissionState = (Emma3MissionState)fleetProjection.Get(section, "phase").ToInt32(0);
    emma3MissionId = fleetProjection.Get(section, "mission").ToString("");
    emma3ActiveEntityId = fleetProjection.Get(section, "asteroid").ToInt64(0);
    emma3RequestSequence = fleetProjection.Get(section, "plan").ToInt32(0);
    emma3ResetSequence = fleetProjection.Get(section, "reset").ToInt32(0);
    emma3CompletionSequence = fleetProjection.Get(section, "completion").ToInt32(0);
    ApplyFullResetCheckpoint(fleetProjection.Get(section, "fullReset").ToInt32(0));
    // Completion can be replayed after reload. The local report has its own receipt.
    if (emma3MissionState == Emma3MissionState.WaitingStationary && before == Emma3MissionState.FlyingCarrierRoute)
    {
        PublishEmma3CarrierRouteCompletion();
        StartAsteroidReport(false);
    }
    if (emma3MissionState == Emma3MissionState.WaitingMiner
        && (before != emma3MissionState || missionBefore != emma3MissionId || reportMission != emma3MissionId))
        StartAsteroidReport();
    if (emma3MissionState == Emma3MissionState.WaitingCompletionAck && !reportCompletionCounted)
    {
        CompleteAsteroidReport();
        SaveState();
    }
    if (!fullAutoEnabled || before != emma3MissionState && emma3MissionState == Emma3MissionState.FlyingCarrierRoute
        || asteroidBefore != 0 && asteroidBefore != emma3ActiveEntityId) StopParkedReportClock();
    var receipt = fleetProjection.Get(section, "command").ToString("");
    if (fleetPendingCommandId.Length > 0 && receipt == fleetPendingCommandId)
    {
        var result = fleetProjection.Get(section, "commandResult").ToString("");
        if (result.Length > 0)
        {
            if (fleetConsoleRequestNotice.Length > 0 && lastCommandFeedback == fleetConsoleRequestNotice) CommandFeedback(result);
            if (fleetUiReceiptId.Length > 0 && uiDirectReceipt.StartsWith(fleetUiReceiptId + "\n", StringComparison.Ordinal))
                uiDirectReceipt = fleetUiReceiptId + "\n" + result;
        }
        fleetConsoleRequestNotice = fleetUiReceiptId = "";
        fleetPendingCommandId = fleetPendingCommand = "";
        SaveState();
    }
}

void AcceptFleetFlight(string data)
{
    var route = new MyIni();
    if (!route.TryParse(data)) return;
    string mission = route.Get("EMMA3", "missionId").ToString("");
    if (mission.Length == 0 || mission == fleetFlightMission || CarrierStopPending() || !emma3AllowMovement) return;
    if (fleetPendingCommand == "stop" || fleetPendingCommand == "off" || cockpitAbortPaused) return;
    string previousMission = fleetFlightMission, previousResult = fleetFlightResult;
    fleetFlightMission = mission; fleetFlightResult = "";
    if (!SubmitPilotJob("route", route)) { fleetFlightMission = previousMission; fleetFlightResult = previousResult; }
    PublishFleetHostSettings();
}

bool ManualFleetOperationPending() { return !fleetOnline || fleetBusy; }
bool FleetAllSecured() { return fleetOnline && fleetSecured; }
bool HasVolatileProgressState()
{
    return fullAutoEnabled || fleetBusy || moduleOperation.State == "accepted" || cockpitAbortPaused;
}

void RequestFleetControl(string action)
{
    if (fleetPendingCommand == "stop" && action != "stop") { if (captureCommandFeedback) CommandFeedback("Command held. Waiting for Fleet to acknowledge Stop."); return; }
    if (fleetPendingCommand.Length > 0 && action != "stop" && action != "pause" && action != "off")
    {
        ScriptLog("Waiting for Fleet to acknowledge the previous command.");
        return;
    }
    if (captureCommandFeedback) CommandFeedback(action + (fleetOnline ? " requested. Waiting for Fleet confirmation." : " queued. Waiting for the Fleet link."));
    fleetConsoleRequestNotice = captureCommandFeedback ? lastCommandFeedback : "";
    fleetUiReceiptId = "";
    fleetPendingCommand = action;
    fleetPendingCommandId = NextModuleId();
    SaveState();
    SendPendingFleetControl();
}

void SendPendingFleetControl()
{
    if (fleetOnline && fleetPendingCommandId.Length > 0)
        SendCarrierService("control", fleetPendingCommandId + "\n" + fleetPendingCommand);
}

void SetFullAutoEnabledFromUi(bool enabled) { RequestFleetControl(enabled ? "on" : "off"); }
void StartMinerRecall() { RequestFleetControl("recall"); }
void RemoveMinerDimensions() { RequestFleetControl("dimensions"); }
void RequestEmma3Reset() { RequestFleetControl("reset"); }
void StartManualHangarStore(bool cycle = false) { RequestFleetControl(cycle ? "cycle" : "store"); }
void StartManualHangarCycle() { RequestFleetControl("cycle"); }
void StartManualHangarDeploy() { RequestFleetControl("unstore"); }
void RecheckHangars() { RequestFleetControl("recheck"); }
void ReportFleetLost(string identity) { RequestFleetControl("lost:" + identity); }
void RequestMinerHangarAction(string identity, bool deploy) { RequestFleetControl((deploy ? "deploy:" : "return:") + identity); }
void AbortEmma3Mission(string reason, bool pauseMiners = true)
{
    QueueCarrierControl("pause");
    RequestFleetControl("abort:" + reason);
}
void UpdateFullAuto() { }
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

string BuildLegacyFleetSeed(MyIni source)
{
    var ini = new MyIni();
    var keys = new List<MyIniKey>();
    source.GetKeys(keys);
    foreach (var key in keys)
        if (key.Section == "Module" && (key.Name == "fleet" || key.Name == "registerStore" || key.Name == "minerUseCount")
            || key.Section.StartsWith("Fleet", StringComparison.Ordinal))
            ini.Set(key, source.Get(key).ToString());
    ini.Set("FleetHost", "pair", shipNames.Pair);
    ini.Set("FleetHost", "identity", moduleIdentity);
    ini.Set("FleetHost", "sequence", moduleSequence);
    ini.Set("FleetHost", "am", fullAutoEnabled);
    ini.Set("FleetHost", "paused", scriptPaused);
    ini.Set("FleetHost", "finishAndHold", finishAndHold);
    ini.Set("FleetHost", "mission", emma3MissionId);
    ini.Set("FleetHost", "asteroid", emma3ActiveEntityId);
    ini.Set("FleetHost", "phase", (int)emma3MissionState);
    ini.Set("FleetHost", "plan", emma3RequestSequence);
    ini.Set("FleetHost", "reset", emma3ResetSequence);
    ini.Set("FleetHost", "completion", emma3CompletionSequence);
    return ini.ToString();
}

void PublishBridgeAutoSetting(MyIni ini) { }
void SyncBridgeAutoSetting(MyIni ini) { }

bool VerifyFleetNavigation(string verb)
{
    if (!fleetOnline || !CarrierServiceReady()) return false;
    navigationPermitSequence++;
    string challenge = Me.EntityId + ":" + Runtime.LifetimeTicks + ":" + navigationPermitSequence;
    return servicePeer.TryRun("EMMA-CARRIER-VERIFY/1\n" + challenge + "\n" + moduleIdentity + "\n" + verb)
        && servicePeer.CustomData == challenge + "\nready";
}
