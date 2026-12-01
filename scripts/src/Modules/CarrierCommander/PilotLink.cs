int pilotRouteCount;
const string moduleRole = "CarrierCommander", modulePeerRole = "CarrierPilot";
string modulePeerName { get { return Ca("Prog. Block (Pilot)"); } }
bool pilotRecoveryBlocked=true, pilotCalibrationValid, carrierLcdModuleReady;
double pilotMaxThrust;
string pilotSettingsSent = "", pilotControlPending = "";

void CommanderRemoteCommand(string command)
{
    var normalized = (command ?? "").Trim().ToLowerInvariant();
    if (normalized == "help") { CommandFeedback("Use Status, FullAuto, FullAutoStop, RecheckHangars, HangarStore, HangarDeploy, RecallMiner, Pause, Resume, Stop or Home. FullReset requires confirmation."); return; }
    if (normalized == "status") { CommandFeedback("AM " + (fullAutoEnabled ? "on" : "off") + ". " + (fleetRecoveryError.Length > 0 ? fleetRecoveryError : !fleetOnline ? "Waiting for the fleet control block." : "Mission: " + emma3MissionState) + (fleetPendingCommand.Length > 0 ? ". Waiting for: " + fleetPendingCommand : "")); return; }
    if (normalized == "fullreset" || normalized == "fullreset confirm" || normalized == "fullreset cancel")
    {
        RequestFleetControl(normalized == "fullreset" ? "full-reset-prepare"
            : normalized == "fullreset confirm" ? "full-reset-confirm" : "full-reset-cancel");
        return;
    }
    if (normalized.StartsWith("reassignbay ", StringComparison.Ordinal))
    {
        var fields = normalized.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 3 || fields[1].Length != 1 || fields[2].Length != 1
            || fields[1][0] < 'a' || fields[1][0] > 'd' || fields[2][0] < 'a' || fields[2][0] > 'd')
        { CommandFeedback("Use ReassignBay A D."); return; }
        RequestFleetControl("reassign:" + fields[1] + fields[2]); return;
    }
    if (normalized == "rejoin") { RequestFleetControl("rejoin"); return; }
    if (normalized == "recheckhangars") { RecheckHangars(); return; }
    if (normalized.StartsWith("reportlost ", StringComparison.Ordinal))
    {
        var label = command.Trim().Substring(11).Trim();
        for (int i = 0; i < fleetRegistered; i++)
        {
            string section = "UiFleet" + i;
            string identity = fleetProjection.Get(section, "identity").ToString("");
            if (identity == label || fleetProjection.Get(section, "name").ToString("").Equals(label, StringComparison.OrdinalIgnoreCase))
            { ReportFleetLost(identity); return; }
        }
        ScriptLog("Report lost: miner was not found."); return;
    }
    var control = "";
    if (normalized == "pause" || normalized == "pathpause" || normalized == "plugincockpitpause")
    {
        control = "pause";
    }
    else if (normalized == "resume" || normalized == "start" || normalized == "pathcontinue" || normalized == "plugincockpitresume"
        || (normalized == "plugincontinue" && cockpitAbortPaused && !scriptPaused))
    {
        if (fleetRecoveryError.Length > 0) { ScriptLog(fleetRecoveryError); return; }
        control = "resume";
    }
    if (normalized != "pathpause" && normalized != "pathcontinue") LegacyCommanderCommand(command);
    // Capture the updated local hold state in the control checkpoint before sending.
    if (control.Length > 0) { QueueCarrierControl(control); if (normalized != "pause") RequestFleetControl(control); }
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
}

void RemoteCommand(string command) { CommanderRemoteCommand(command); }

bool SubmitPilotJob(string verb, MyIni payload)
{
    if (ManualFleetOperationPending()) { ScriptLog("Navigation held by Hangar."); return false; }
    if (!ModuleReady() || pilotRecoveryBlocked || fleetRecoveryError.Length > 0)
    {
        ScriptLog(fleetRecoveryError.Length > 0 ? "Navigation held: " + fleetRecoveryError : "Pilot unavailable: " + (pilotRecoveryBlocked ? "recovery held" : moduleError));
        return false;
    }
    if (CarrierStopPending() || moduleOperation.State == "accepted" || moduleOperation.State == "finished")
    { if (captureCommandFeedback) CommandFeedback(CarrierStopPending() ? "Navigation held. Waiting for Stop acknowledgement." : "Navigation held by the current Pilot job: " + moduleOperation.Verb); return false; }
    if (!VerifyFleetNavigation(verb)) { ScriptLog("Navigation held by Fleet."); return false; }
    AddPilotSettings(payload);
    // A successor durably proves that this Commander consumed the old result.
    payload.Set("Module", "previous", moduleOperation.Id);
    var id = NextModuleId();
    if (!moduleOperation.Accept(id, verb, payload.ToString(), false)) { if (captureCommandFeedback) CommandFeedback("Pilot job could not be queued. Check Status."); return false; }
    SaveState();
    SendModule("job", moduleOperation.Serialize());
    if (captureCommandFeedback) CommandFeedback(verb + " submitted to Carrier Pilot.");
    return true;
}

void PublishModuleStatus()
{
    PublishUiInput();
    if (pilotControlPending.Length > 0) SendModule("control", pilotControlPending);
    if (moduleOperation.State == "accepted") SendModule("job", moduleOperation.Serialize());
    else if (moduleOperation.State == "acknowledged") SendModule("consume", moduleOperation.Id);
    MyIni settings = new MyIni();
    AddPilotSettings(settings);
    var text = settings.ToString();
    SendModule("settings", text);
}

void ReceiveModule(string kind, string payload)
{
    if(ReceiveUiMessage(kind,payload))return;
    if (kind != "status") return;
    MyIni status = new MyIni();
    if (!status.TryParse(payload)) return;
    homePilotAvoidVersion = status.Get("Pilot", "haulAvoidanceVersion").ToInt32(0);
    homeCapabilityUntil = tick + 36;
    pilotRuntimeReport = status.Get("Pilot", "runtime").ToString("");
    pilotRecoveryBlocked = status.Get("Pilot", "recoveryBlocked").ToBoolean(true);
    carrierLcdModuleReady = status.Get("Pilot", "lcdReady").ToBoolean(false);
    MyIni pending=new MyIni();
    if(pending.TryParse(pilotControlPending) && status.Get("Pilot","control").ToString("")==pending.Get("Control","id").ToString("-")) {pilotControlPending="";MarkProgressStateDirty();}
    autopilotEnabled = status.Get("Pilot", "autopilot").ToBoolean(false);
    hasTarget = status.Get("Pilot", "target").ToBoolean(false);
    Vector3D value;
    if (TryParseV3(status.Get("Pilot", "position").ToString(), out value)) targetPosition = value;
    if (TryParseV3(status.Get("Pilot", "forward").ToString(), out value)) desiredForward = value;
    if (TryParseV3(status.Get("Pilot", "up").ToString(), out value)) desiredUp = value;
    carrierAutopilotMode = (CarrierAutopilotMode)status.Get("Pilot", "mode").ToInt32(0);
    carrierMotionPhase = (CarrierMotionPhase)status.Get("Pilot", "phase").ToInt32(0);
    emma3CarrierRouteIndex = status.Get("Pilot", "routeIndex").ToInt32(0);
    pilotRouteCount = status.Get("Pilot", "routeCount").ToInt32(0);
    emma3CarrierParkAligning = status.Get("Pilot", "aligning").ToBoolean(false);
    pathMode = status.Get("Pilot", "path").ToBoolean(false);
    pathPaused = status.Get("Pilot", "pathPaused").ToBoolean(false);
    pathIndex = status.Get("Pilot", "pathIndex").ToInt32(0);
    pilotMaxThrust = status.Get("Pilot", "maxThrust").ToDouble(0);
    measuredFlipSeconds = status.Get("Pilot", "flipSeconds").ToDouble(0);
    measuredFlipMass = status.Get("Pilot", "flipMass").ToDouble(0);
    measuredFlipGyroAuthority = status.Get("Pilot", "gyroAuthority").ToDouble(0);
    pilotCalibrationValid = status.Get("Pilot", "calibrationValid").ToBoolean(false);
    var id = status.Get("Pilot", "id").ToString("");
    homeControlledKey = "";
    if (id != moduleOperation.Id) return;
    if (moduleOperation.Verb == "stationLeg")
    {
        homeCruisePhase = status.Get("Pilot", "haulCruisePhase").ToString();
        homeTurnRawSeconds = status.Get("Pilot", "haulTurnRawSeconds").ToDouble(0);
        homeTurnReserveSeconds = status.Get("Pilot", "haulTurnReserveSeconds").ToDouble(0);
        homePilotHopProofKey = status.Get("Pilot", "hopProofKey").ToString("");
        homePilotHopProofUtc = status.Get("Pilot", "hopProofUtc").ToInt64(0);
        homePilotVisibilitySpeed = status.Get("Pilot", "hopSpeedCap").ToDouble(0);
        homePilotVisibilityBrake = status.Get("Pilot", "hopBrakeAcceleration").ToDouble(0);
        homePilotVerifiedDistance = status.Get("Pilot", "hopProofDistance").ToDouble(0);
        homePilotVerifiedToTarget = status.Get("Pilot", "hopProofToTarget").ToBoolean(false);
        homeControlledKey = status.Get("Pilot","haulControlledLeg").ToString();
        homeControlledUtc = status.Get("Pilot","haulControlledUtc").ToInt64(0);
        homeAlignId = status.Get("Pilot", "stationAligning").ToBoolean(false) ? id : "";
        homeAlignUntil = tick + 36;
        homeAvoidId = status.Get("Pilot", "stationAvoiding").ToBoolean(false) ? id : "";
        homeAvoidPhase = status.Get("Pilot", "stationAvoidPhase").ToString();
    }
    if (status.Get("Pilot", "state").ToString("") == "finished")
    {
        moduleOperation.Finish(id, status.Get("Pilot", "result").ToString(""));
        UpdateCommanderPilotOperation();
    }
}

void UpdateCommanderPilotOperation()
{
    if (moduleOperation.State != "finished") return;
    var result = moduleOperation.Result;
    if (moduleOperation.Verb == "route")
    {
        fleetFlightResult = result;
        PublishFleetHostSettings();
    }
    else if (moduleOperation.Verb != "stationLeg" && result.StartsWith("error:", StringComparison.Ordinal)) AbortEmma3Mission(result);
    moduleOperation.Acknowledge(moduleOperation.Id);
    SaveState();
    SendModule("consume", moduleOperation.Id);
}

void AddPilotSettings(MyIni ini)
{
    ini.Set("Flight", "miningMiners", HasMiningMiners());
    ini.Set("Flight", "speed", maxSpeed);
    ini.Set("Flight","arrival",arrivalTolerance);ini.Set("Flight","orientation",orientationToleranceDeg);
    ini.Set("Flight","turnTest",turnTestEnabled);ini.Set("Flight","lcdTicks",lcdRefreshIntervalTicks);
    ini.Set("Flight","logging",emma3ScriptLogging);
    ini.Set("Flight","timerPersistence",timerPersistenceEnabled);
    ini.Set("Flight", "thrust", thrustLimitKn);
    ini.Set("Flight", "reverse", thrustBackwardKn);
    ini.Set("Flight", "use", thrustUsePercent);
    ini.Set("Flight", "acceleration", accelerationLimit);
    ini.Set("Flight", "offset", cruiseOffsetMeters);
    ini.Set("Flight", "right", TOFFR);
    ini.Set("Flight", "up", TOFFU);
    ini.Set("Flight", "forward", TOFFF);
}

bool HasMiningMiners()
{
    if (!fleetOnline) return false;
    for (int i = 0; i < fleetRegistered; i++)
    {
        string section = "UiFleet" + i;
        double age = fleetProjection.Get(section, "age").ToDouble(-1);
        if (age < 0 || age > 30 || fleetProjection.Get(section, "identity").ToString("").Length == 0
            || fleetProjection.Get(section, "lost").ToBoolean(true)
            || fleetProjection.Get(section, "missing").ToBoolean(true)
            || fleetProjection.Get(section, "stored").ToBoolean(true)) continue;
        if (fleetProjection.Get(section, "status").ToString("") == "Miner mining") return true;
    }
    return false;
}

void StartNextEmma3CarrierRoutePoint()
{
    if (moduleOperation.State == "accepted" && moduleOperation.Verb == "route") return;
    MyIni route = new MyIni();
    route.Set("EMMA3", "missionId", emma3MissionId);
    route.Set("EMMA3", "asteroidEntityId", emma3ActiveEntityId);
    route.Set("EMMA3", "carrierRouteCount", emma3CarrierRoutePositions.Count);
    for (int i = 0; i < emma3CarrierRoutePositions.Count; i++)
        route.Set("EMMA3", "carrierRoute" + i, V3ToString(emma3CarrierRoutePositions[i]) + "|"
            + V3ToString(emma3CarrierRouteForwards[i]) + "|" + V3ToString(emma3CarrierRouteUps[i]));
    if (!SubmitPilotJob("route", route)) AbortEmma3Mission("Carrier Pilot did not accept a route request.");
}

void UpdateEmma3CarrierRoute() { UpdateCommanderPilotOperation(); }

void StartPrecisionTarget(Vector3D position, Vector3D forward, Vector3D up)
{ SubmitNavigation(position, forward, up, false); }
void StartCruiseTarget(Vector3D position, Vector3D forward, Vector3D up)
{ SubmitNavigation(position, forward, up, true); }

void SubmitNavigation(Vector3D position, Vector3D forward, Vector3D up, bool cruise)
{
    MyIni job = new MyIni();
    job.Set("Nav", "position", V3ToString(position)); job.Set("Nav", "forward", V3ToString(forward));
    job.Set("Nav", "up", V3ToString(up)); job.Set("Nav", "cruise", cruise);
    SubmitPilotJob("navigate", job);
}

void StartPathFromTimer()
{
    IMyTimerBlock timer = FindPathTimer();
    if (timer == null) { ScriptLog("Missing path timer."); return; }
    MyIni job = new MyIni(); job.Set("Path", "text", timer.CustomData ?? "");
    SubmitPilotJob("path", job);
}
void StartNextPathRecord() { QueueCarrierControl("resume"); }
void UpdatePathRunner() { UpdateCommanderPilotOperation(); }

void ResetMovement()
{
    QueueCarrierControl(scriptPaused || cockpitAbortPaused ? "pause" : "stop");
}

// Commander samples pose for dock broadcasts/UI. Pilot alone writes actuators.
void RefreshTickPose()
{
    carrierConnectionStatusValid = false;
    flightCache.BeginInvocation(runtime);
    if (ReadHaulVelocity() && haulVelocityFeed.Virtual) flightCache.SetLinearVelocity(haulVelocityFeed.Velocity);
    _tickRcMatrix = flightCache.Matrix;
    _tickRcPosition = flightCache.Position;
}
void BeginCarrierTransitFlightCache() { flightCache.Invalidate(); }
void EndCarrierTransitFlightCache() { flightCache.Invalidate(); }
double GetDetectedMaxCarrierThrustN() { return pilotMaxThrust; }
bool IsCruiseTurnMeasurementValid() { return ModuleReady() && pilotCalibrationValid; }

void RecoverEmma3CarrierRouteAfterLoad()
{
    // The Pilot restores its own immutable route and position. The Commander
    // waits for the persisted operation, never starts a leg based on an index.
    if (emma3MissionState == Emma3MissionState.FlyingCarrierRoute && moduleOperation.Id.Length == 0)
    {
        fullAutoEnabled = false;
        emma3MissionState = Emma3MissionState.None;
        ScriptLog("Stop the legacy mission before upgrading.");
    }
}
void RecoverPathRecordsAfterLoad() { }

void QueueCarrierControl(string command)
{
    MyIni pending=new MyIni();
    if(pending.TryParse(pilotControlPending) && (pending.Get("Control","command").ToString("")==command || pending.Get("Control","command").ToString("")=="stop")) return;
    pending.Clear();pending.Set("Control","id",NextModuleId());pending.Set("Control","command",command);
    pilotControlPending=pending.ToString();SaveState();SendModule("control",pilotControlPending);
}

// Do not let a newer job overtake an unacknowledged cancellation.
bool CarrierStopPending()
{
    MyIni pending = new MyIni();
    return pending.TryParse(pilotControlPending) && pending.Get("Control", "command").ToString("") == "stop";
}

void ReadCarrierRouteClearances(MyIni ini)
{
    // The client planner migrates old timer schemas before using these values.
    // Commander reads the published settings without repeating the migration.
    emma3ParkingHeight = MathHelper.Clamp(ini.Get("EMMA3", "parkingHeight").ToDouble(emma3ParkingHeight), 25, 5000);
    emma3PlaneClearance = MathHelper.Clamp(ini.Get("EMMA3", "planeClearance").ToDouble(emma3PlaneClearance), 25, 100);
    emma3TravelClearance = MathHelper.Clamp(ini.Get("EMMA3", "travelClearance").ToDouble(emma3TravelClearance), 10, 1000);
}
