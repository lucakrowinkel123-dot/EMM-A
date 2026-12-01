const string moduleRole = "CarrierPilot", modulePeerRole = "CarrierCommander";
string modulePeerName { get { return Ca("Prog. Block (Commander)"); } }
bool moduleRecoveryBlocked;
string pilotLastControl = "";
bool carrierFlightThrustersPrepared;
readonly CarrierVelocityFeed carrierVelocity = new CarrierVelocityFeed();
bool pilotVelocityReady;
const int stationVelocityTimeoutTicks = 90;
int stationVelocityMissingTicks;
int velocitySource = -1;
long nativeCapacityUntil;
bool capacityHold;
void ReceiveVelocityCapacity(string argument)
{
    if (argument == "velocity capacity native") nativeCapacityUntil = DateTime.UtcNow.Ticks + 20000000L;
    else { nativeCapacityUntil = 0; if (!capacityHold) ScriptLog("Flight held: no space for live velocity on the remote or Pilot."); }
    capacityHold = nativeCapacityUntil == 0;
    if (capacityHold) ResetMovement();
}

void ReadTravelVelocity()
{
    string pilotData = Me.CustomData, remoteData = rc.CustomData;
    bool fullPilot = !pilotData.StartsWith(CarrierVelocityFeed.Required, StringComparison.Ordinal)
        && pilotData.Length > 64000 - CarrierVelocityFeed.Required.Length;
    bool noChannel = fullPilot && (remoteData.Length > 4096 - 260 || capacityHold);
    pilotVelocityReady = carrierVelocity.Read(remoteData, Me.CubeGrid.EntityId, rc.EntityId, Me.EntityId,
        DateTime.UtcNow.Ticks, id => Me.HasPlayerAccess(id) && rc.HasPlayerAccess(id),
        pilotData.StartsWith(CarrierVelocityFeed.Required, StringComparison.Ordinal));
    bool validVirtual = pilotVelocityReady && carrierVelocity.Virtual;
    if (noChannel && !(validVirtual || pilotVelocityReady && carrierVelocity.Native))
        pilotVelocityReady = nativeCapacityUntil >= DateTime.UtcNow.Ticks;
    if (!fullPilot || pilotVelocityReady) capacityHold = false;
    int source = !pilotVelocityReady ? 0 : validVirtual ? 2 : 1;
    if (source == 2) flightCache.SetLinearVelocity(carrierVelocity.Velocity);
    if (source == velocitySource) return;
    velocitySource = source;
    ScriptLog(source == 2 ? "Flight velocity: Flip & Burn, " + carrierVelocity.Velocity.Length().ToString("0.00") + " m/s."
        : source == 1 ? "Flight velocity: native." : "Flight held: waiting for live Flip & Burn velocity.");
}

public Program()
{
    InitializeShipNames(true, true);
    rc = GridTerminalSystem.GetBlockWithName(carrierRemoteName) as IMyRemoteControl;
    if (rc == null || rc.CubeGrid != Me.CubeGrid) throw new Exception("Carrier Pilot: missing local remote control");
    flightCache = new FlightDataCache(rc);
    allThrusters = GetBlocks<IMyThrust>().FindAll(b => b.CubeGrid == Me.CubeGrid && HasCarrierTag(b));
    allGyros = GetBlocks<IMyGyro>().FindAll(b => b.CubeGrid == Me.CubeGrid && HasCarrierTag(b));
    flightCache.SetBlocks(allThrusters, allGyros);
    thrust = new ThrusterControl(flightCache, tickSpeed, allThrusters);
    gyros = new GyroControl(flightCache, tickSpeed, allGyros);
    RefreshTickPose();
    RefreshTimerCache();
    LoadState();
    // An idle Pilot owns no flight output. Leave the pilot's manual settings
    // alone during startup and while the Commander reconnects.
    movementResetApplied = scriptPaused || !autopilotEnabled || !hasTarget;
    var indicators = new List<IMyLightingBlock>();
    GridTerminalSystem.GetBlocksOfType(indicators, block => IsCarrierIndicator(block));
    if (indicators.Count == 1) indicatorLight = indicators[0];
    SetIndicatorOffNow();
    InitializeModule();
    lcdRelayInbox = IGC.RegisterBroadcastListener(shipNames.Channel(moduleProtocol + "/CarrierLcdRelay"));
    ResetMovement();
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
    ScriptLog("Ready. Carrier Pilot v0.10.30B.");
}

public void Main(string argument, UpdateType updateSource)
{
    pbRuntimeAverage.Observe(Runtime.LifetimeTicks, Runtime.LastRunTimeMs);
    if (!string.IsNullOrWhiteSpace(argument) || (updateSource & UpdateType.Update1) == 0)
    {
        string key = (argument ?? "").Trim().ToLowerInvariant();
        if ((updateSource & UpdateType.Mod) != 0 && (key == "velocity capacity hold" || key == "velocity capacity native")) { ReceiveVelocityCapacity(key); return; }
        if (key == "stop") { PilotControl("stop"); CommandFeedback("Carrier Pilot stopped."); }
        else if (key == "status" && ModuleReady() && !scriptPaused && !moduleRecoveryBlocked && HaulStatus().Length > 0) CommandFeedback(HaulStatus());
        else if (key == "status") CommandFeedback(moduleRecoveryBlocked ? "Carrier Pilot recovery is held." : !ModuleReady() ? "Waiting for Carrier Commander. " + moduleError : scriptPaused ? "Carrier Pilot paused." : autopilotEnabled && hasTarget ? "Carrier Pilot flying." : "Carrier Pilot idle.");
        else CommandFeedback((key.Length == 0 || key == "help" ? "" : "Unknown Pilot command. ") + "Use Stop or Status here. Run flight commands on Carrier Commander.");
        EchoCommandFeedback();
        return;
    }
    UpdateRuntimeMetrics();
    RefreshTickPose();
    ReadTravelVelocity();
    carrierHeavyWorkClaimed=false;
    UpdateCarrierLcdRelay();
    UpdateModule();
    bool flying = false;
    // Count actual control updates on this active flight. A stalled game frame advances no timeout.
    bool waitingStation = !pilotVelocityReady && IsStationFlight() && moduleOperation.State == "accepted"
        && !scriptPaused && !moduleRecoveryBlocked && ModuleReady();
    stationVelocityMissingTicks = waitingStation ? Math.Min(stationVelocityMissingTicks + 1, stationVelocityTimeoutTicks) : 0;
    if (!pilotVelocityReady)
    {
        carrierFlightThrustersPrepared = false;
        ResetMovement();
        ResetHaulWatch();
        hopGrant = false; hopPoll = haulPoll = 0;
        hopProofKey = ""; hopProofUtc = 0;
        if (stationVelocityMissingTicks == 1) InvalidateStationTurnMeasurement();
        Echo("Waiting for live Flip & Burn velocity");
        if (runtime >= 90 && moduleOperation.State == "accepted"
            && (!IsStationFlight() || stationVelocityMissingTicks == stationVelocityTimeoutTicks))
        {
            carrierDepartureStage = CarrierDepartureStage.None;
            autopilotEnabled = hasTarget = false;
            FinishPilotOperation("error: live Flip & Burn velocity unavailable");
        }
    }
    else if (!ModuleReady() || moduleRecoveryBlocked || scriptPaused)
    {
        carrierFlightThrustersPrepared = false;
        ResetMovement();
        ResetHaulWatch();
        Echo(moduleRecoveryBlocked ? "Pilot recovery needs attention" : scriptPaused ? "Paused" : moduleError);
    }
    else
    {
        // A finished calibration releases its temporary target one tick before
        // departure resumes. Its next orientation still requires live clearance.
        bool stationDeparting = IsStationFlight() && carrierDepartureStage != CarrierDepartureStage.None;
        bool handledHaul = (autopilotEnabled && hasTarget || stationDeparting) && FlyHaulAvoidance();
        bool departing = !handledHaul && moduleOperation.State == "accepted" && AdvanceCarrierDeparture();
        if (handledHaul) flying = !haulBlocked;
        else if (autopilotEnabled && hasTarget)
        {
            flying = true;
            PrepareCarrierFlightThrusters();
            MoveWithHaulCap();
        }
        else
        {
            carrierFlightThrustersPrepared = false;
            ResetMovement();
        }
        if (!handledHaul && !departing && moduleOperation.State == "accepted")
        {
            if (moduleOperation.Verb == "route") UpdateEmma3CarrierRoute();
            else if (moduleOperation.Verb == "path")
            {
                UpdatePathRunner();
                if (!pathMode && !hasTarget) FinishPilotOperation("arrived");
            }
            else if ((moduleOperation.Verb == "navigate" || IsStationFlight()) && carrierAutopilotMode == CarrierAutopilotMode.Precision && IsAtTargetPose(targetPosition, desiredForward, desiredUp)
                && flightCache.LinearVelocity.LengthSquared() <= carrierStoppedSpeedMps * carrierStoppedSpeedMps
                && flightCache.AngularVelocity.LengthSquared() <= carrierStoppedAngularSpeedRad * carrierStoppedAngularSpeedRad)
            {
                autopilotEnabled = false; hasTarget = false;
                ResetMovement(); FinishPilotOperation("arrived");
            }
        }
    }
    UpdateIndicatorLightThrottled(flying && hasTarget);
    EchoCommandFeedback();
    UpdatePilotThrustLog(flying);
    if(runtime%60==0) { MarkProgressStateDirty();RequestCarrierSave(false); }
    PumpCarrierSaveWork();
    UpdateScriptLogFlush();
    runtime++;
}



// Imported ships may have their main drives switched off. Take ownership of
// tagged local propulsion only when a valid, unpaused flight actually starts.
void PrepareCarrierFlightThrusters()
{
    if (carrierFlightThrustersPrepared) return;
    bool changed = false;
    foreach (var block in allThrusters)
    {
        if (block == null || block.CubeGrid != Me.CubeGrid || !HasCarrierTag(block)
            || !block.IsFunctional || block.Enabled) continue;
        // A saved override must never fire while bringing a drive online.
        block.ThrustOverride = 0;
        block.Enabled = true;
        changed = true;
    }
    if (changed) flightCache.InvalidateCapabilities();
    carrierFlightThrustersPrepared = true;
}

string moduleLastStop="";
void ReceiveModule(string kind, string payload)
{
    if (RelayUiMessage(kind, payload)) return;
    if (kind == "consume")
    {
        if (moduleOperation.Acknowledge(payload)) SaveState();
        return;
    }
    if (kind == "control") {
        MyIni control=new MyIni();if(!control.TryParse(payload))return;
        string id=control.Get("Control","id").ToString("");
        if(!ModuleOperationJournal.IsNewer(id,pilotLastControl)){PublishModuleStatus();return;}
        string command=control.Get("Control","command").ToString("");
        if(command=="stop")moduleLastStop=id;
        pilotLastControl=id;PilotControl(command);return;
    }
    if (kind == "settings")
    {
        MyIni settings = new MyIni();
        if (settings.TryParse(payload)) ApplyPilotSettings(settings);
        return;
    }
    if (kind != "job" || moduleRecoveryBlocked) return;
    var incoming = new ModuleOperationJournal();
    if (!incoming.Restore(payload) || incoming.State != "accepted") return;
    if (incoming.Id == moduleOperation.Id) { PublishModuleStatus(); return; }
    MyIni plan = new MyIni();
    bool validPlan = plan.TryParse(incoming.Payload);
    bool consumed = validPlan && moduleOperation.State == "finished"
        && plan.Get("Module", "previous").ToString("") == moduleOperation.Id;
    if(moduleLastStop.Length>0 && !ModuleOperationJournal.IsNewer(incoming.Id,moduleLastStop)) {
        if(moduleOperation.Accept(incoming.Id,incoming.Verb,incoming.Payload,consumed)) {
            moduleOperation.Finish(incoming.Id,"cancelled");SaveState();
        }
        PublishModuleStatus();return;
    }
    if (!validPlan || !pilotVelocityReady && (runtime < 90 || incoming.Verb == "stationLeg")) return;
    if (incoming.Verb != "route" && incoming.Verb != "navigate" && incoming.Verb != "stationLeg" && incoming.Verb != "path") return;
    // Only a matching finished predecessor may be consumed by a successor.
    // Active work is never overwritten, including after an independent reload.
    if (!moduleOperation.Accept(incoming.Id, incoming.Verb, incoming.Payload, consumed)) return;
    if (!pilotVelocityReady) { FinishPilotOperation("error: live Flip & Burn velocity unavailable"); return; }
    stationSpeedUnlimited = IsStationFlight();
    stationVisibilitySpeed = double.MaxValue;
    ApplyPilotSettings(plan);
    // A retry older than the latest Pause must not release that hold.
    scriptPaused = scriptPaused && !ModuleOperationJournal.IsNewer(incoming.Id, pilotLastControl);
    if (incoming.Verb == "route")
    {
        if (!LoadEmma3ReadyPlan(plan)) { FinishPilotOperation("error:invalid route"); return; }
        emma3MissionState = Emma3MissionState.FlyingCarrierRoute;
        BeginCarrierTransitFlightCache();
        StartNextEmma3CarrierRoutePoint();
    }
    else if (incoming.Verb == "path") StartPathFromTimer();
    else
    {
        Vector3D position, forward, up;
        string raw = plan.Get("Nav", "raw").ToString("");
        bool valid = raw.Length > 0 ? TryParseGpsCommand(raw, out position, out forward, out up)
            : TryReadNavigationPose(plan, out position, out forward, out up);
        if (!valid)
        { FinishPilotOperation("error:invalid navigation pose"); return; }
        ConfigureStationCruise(plan);
        BeginOrientedLeg(position, forward, up, plan.Get("Nav", "cruise").ToBoolean(false), plan.Get("Nav", "berthFacing").ToBoolean(false));
    }
    // Starting a target can write flight controls before the first Move tick.
    if (autopilotEnabled && hasTarget) movementResetApplied = false;
    if (scriptPaused)
    {
        pauseResumeAutopilot = autopilotEnabled;
        autopilotEnabled = false;
        ResetMovement();
    }
    SaveState();
    PublishModuleStatus();
}
bool TryReadNavigationPose(MyIni plan, out Vector3D position, out Vector3D forward, out Vector3D up)
{
    position = forward = up = Vector3D.Zero;
    return TryParseV3(plan.Get("Nav", "position").ToString(), out position)
        && TryParseV3(plan.Get("Nav", "forward").ToString(), out forward)
        && TryParseV3(plan.Get("Nav", "up").ToString(), out up);
}

void PilotControl(string command)
{
    if (command == "resume") RetryHaulDrive();

    if (command == "pause" && !scriptPaused)
    {
        InvalidateStationTurnMeasurement();
        pauseResumeAutopilot = autopilotEnabled;
        scriptPaused = true; autopilotEnabled = false; ResetMovement();
        SetIndicatorOffNow();
    }
    else if (command == "resume" && scriptPaused)
    {
        scriptPaused = false; autopilotEnabled = pauseResumeAutopilot && hasTarget;
        pauseResumeAutopilot = false;
    }
    else if (command == "stop")
    {
        carrierDepartureStage = CarrierDepartureStage.None;
        StopPathExecution(); emma3MissionState = Emma3MissionState.None;
        SetIndicatorOffNow();
        scriptPaused = pauseResumeAutopilot = false;
        FinishPilotOperation("cancelled");
    }
    SaveState(); PublishModuleStatus();
}

void FinishPilotOperation(string result)
{
    if (!moduleOperation.Finish(moduleOperation.Id, result)) return;
    SaveState(); PublishModuleStatus();
}

void StartNextEmma3CarrierRoutePoint()
{
    if (emma3CarrierRouteIndex >= emma3CarrierRoutePositions.Count)
    {
        EndCarrierTransitFlightCache();
        emma3MissionState = Emma3MissionState.WaitingStationary;
        FinishPilotOperation("parked");
        return;
    }
    int index = emma3CarrierRouteIndex++;
    emma3CarrierParkAligning = false;
    BeginCarrierDeparture(index);
}

void PublishModuleStatus()
{
    MyIni status = new MyIni();
    status.Set("Pilot", "runtime", RuntimeWithLcd());
    status.Set("Pilot", "id", moduleOperation.Id);
    status.Set("Pilot", "state", moduleOperation.State);
    status.Set("Pilot", "result", moduleOperation.Result);
    status.Set("Pilot", "control", pilotLastControl);
    status.Set("Pilot", "autopilot", autopilotEnabled);
    status.Set("Pilot", "target", hasTarget);
    status.Set("Pilot", "position", V3ToString(targetPosition));
    status.Set("Pilot", "forward", V3ToString(desiredForward));
    status.Set("Pilot", "up", V3ToString(desiredUp));
    status.Set("Pilot", "mode", (int)carrierAutopilotMode);
    status.Set("Pilot", "phase", (int)carrierMotionPhase);
    status.Set("Pilot", "routeIndex", emma3CarrierRouteIndex);
    status.Set("Pilot", "routeCount", emma3CarrierRoutePositions.Count);
    status.Set("Pilot", "haulAvoidanceVersion", 2);
    bool avoiding = IsStationFlight() && moduleOperation.State == "accepted" && (haulBlocked || haulPhase != HaulPhase.Normal);
    status.Set("Pilot", "stationAvoiding", avoiding);
    status.Set("Pilot", "stationAvoidPhase", HaulStatus());
    long now = DateTime.UtcNow.Ticks;
    bool controlled = avoiding && ModuleReady() && !haulBlocked && !moduleRecoveryBlocked && !scriptPaused
        && autopilotEnabled && hasTarget && haulJob == moduleOperation.Id && !rc.DampenersOverride
        && haulControlledUtc <= now && now - haulControlledUtc < TimeSpan.TicksPerSecond
        && haulStamp <= now && now - haulStamp < (haulDrive > 0 ? 2 : 6) * TimeSpan.TicksPerSecond;
    status.Set("Pilot", "haulControlledLeg", controlled ? haulKey : "");
    status.Set("Pilot", "haulControlledUtc", controlled ? haulControlledUtc : 0);
    status.Set("Pilot", "stationAligning", IsStationFlight() && carrierDepartureStage != CarrierDepartureStage.None);
    status.Set("Pilot", "aligning", emma3CarrierParkAligning);
    status.Set("Pilot", "orienting", carrierDepartureStage != CarrierDepartureStage.None);
    status.Set("Pilot", "path", pathMode);
    status.Set("Pilot", "pathPaused", pathPaused);
    status.Set("Pilot", "pathIndex", pathIndex);
    status.Set("Pilot", "maxThrust", GetDetectedMaxCarrierThrustN());
    status.Set("Pilot", "flipSeconds", measuredFlipSeconds);
    status.Set("Pilot", "haulCruiseVersion", 1);
    status.Set("Pilot", "haulTurnRawSeconds", measuredFlipRawSeconds);
    status.Set("Pilot", "haulTurnReserveSeconds", cruiseHaulProfile && measuredFlipRawSeconds > 0 ? GetCruisePlannedTurnSeconds() : 0);
    status.Set("Pilot", "haulCruisePhase", HaulCruiseStatus());
    status.Set("Pilot", "hopProofKey", hopProofKey);
    status.Set("Pilot", "hopProofUtc", hopProofUtc);
    status.Set("Pilot", "hopSpeedCap", hopSpeedCap);
    status.Set("Pilot", "hopBrakeAcceleration", hopBrakeAcceleration);
    status.Set("Pilot", "hopProofDistance", hopProofDistance);
    status.Set("Pilot", "hopProofToTarget", hopProofToTarget);
    status.Set("Pilot", "haulTurnMeasured", stationTurnMeasured);
    status.Set("Pilot", "flipMass", measuredFlipMass);
    status.Set("Pilot", "gyroAuthority", measuredFlipGyroAuthority);
    status.Set("Pilot", "calibrationValid", IsCruiseTurnMeasurementValid());
    status.Set("Pilot", "recoveryBlocked", moduleRecoveryBlocked);
    status.Set("Pilot", "lcdReady", CarrierLcdReady());
    SendModule("status", status.ToString());
}

void ApplyPilotSettings(MyIni ini)
{
    ReadMiningIndicatorSettings(ini);
    arrivalTolerance=Math.Max(0.1,ini.Get("Flight","arrival").ToDouble(arrivalTolerance));
    orientationToleranceDeg=Math.Max(0.1,ini.Get("Flight","orientation").ToDouble(orientationToleranceDeg));
    turnTestEnabled=ini.Get("Flight","turnTest").ToBoolean(turnTestEnabled);
    lcdRefreshIntervalTicks=Math.Max(60,ini.Get("Flight","lcdTicks").ToInt32(lcdRefreshIntervalTicks));
    emma3ScriptLogging=ini.Get("Flight","logging").ToBoolean(emma3ScriptLogging);
    SetTimerPersistence(ini.Get("Flight","timerPersistence").ToBoolean(timerPersistenceEnabled));
    maxSpeed = MathHelper.Clamp(ini.Get("Flight", "speed").ToDouble(maxSpeed), 1, 50000);
    thrustLimitKn = Math.Max(1, ini.Get("Flight", "thrust").ToDouble(thrustLimitKn));
    thrustBackwardKn = Math.Max(1, ini.Get("Flight","reverse").ToDouble(thrustLimitKn));
    thrustUsePercent = MathHelper.Clamp(ini.Get("Flight", "use").ToDouble(thrustUsePercent), 1, 100);
    accelerationLimit = Math.Max(0.1, ini.Get("Flight", "acceleration").ToDouble(accelerationLimit));
    cruiseOffsetMeters = Math.Max(100, ini.Get("Flight", "offset").ToDouble(cruiseOffsetMeters));
    TOFFR = ini.Get("Flight", "right").ToDouble(TOFFR);
    TOFFU = ini.Get("Flight", "up").ToDouble(TOFFU);
    TOFFF = ini.Get("Flight", "forward").ToDouble(TOFFF);
    if (!emma3ScriptLogging) loggedForwardLimit = -1;
    else if (ini.ContainsKey("Flight", "thrust") && (loggedForwardLimit != thrustLimitKn || loggedBackwardLimit != thrustBackwardKn || loggedThrustUse != thrustUsePercent))
    {
        FlushPilotThrustSamples();
        loggedForwardLimit = thrustLimitKn;
        loggedBackwardLimit = thrustBackwardKn;
        loggedThrustUse = thrustUsePercent;
        ScriptLog("Pilot thrust limits received: " + PilotThrustLimitsText());
    }
}

double loggedForwardLimit = -1, loggedBackwardLimit, loggedThrustUse;
bool thrustFlightLogged;
int thrustSampleDelay, thrustSamples;
double actualForwardKn, actualBackwardKn, peakForwardKn, peakBackwardKn;

string PilotThrustLimitsText()
{
    return "F=" + thrustLimitKn.ToString("0.###") + " B=" + thrustBackwardKn.ToString("0.###") + " kN; thrust use=" + thrustUsePercent.ToString("0.###") + "%";
}

void UpdatePilotThrustLog(bool flying)
{
    if (!emma3ScriptLogging || !flying)
    {
        if (emma3ScriptLogging) FlushPilotThrustSamples();
        else { thrustSamples = 0; peakForwardKn = peakBackwardKn = 0; }
        thrustFlightLogged = false;
        return;
    }
    if (!thrustFlightLogged)
    {
        thrustFlightLogged = true;
        thrustSampleDelay = 0;
        ScriptLog("Pilot thrust at flight start: " + PilotThrustLimitsText());
        // CurrentThrust is the last physics result. Start sampling on the next update.
        return;
    }
    if (thrustSampleDelay-- > 0) return;
    thrustSampleDelay = 9;
    var forward = rc.Orientation.Forward;
    var backward = Base6Directions.GetOppositeDirection(forward);
    actualForwardKn = actualBackwardKn = 0;
    foreach (var engine in allThrusters)
    {
        if (engine == null || engine.CubeGrid != Me.CubeGrid) continue;
        // A thruster produces force opposite its exhaust (block Forward).
        var exhaust = engine.Orientation.Forward;
        if (exhaust == backward) actualForwardKn += engine.CurrentThrust / 1000.0;
        else if (exhaust == forward) actualBackwardKn += engine.CurrentThrust / 1000.0;
    }
    peakForwardKn = Math.Max(peakForwardKn, actualForwardKn);
    peakBackwardKn = Math.Max(peakBackwardKn, actualBackwardKn);
    if (++thrustSamples == 30) FlushPilotThrustSamples();
}

void FlushPilotThrustSamples()
{
    if (thrustSamples == 0) return;
    ScriptLog("Pilot thrust actual (kN): F=" + actualForwardKn.ToString("0.###") + " B=" + actualBackwardKn.ToString("0.###")
        + "; sampled peak F=" + peakForwardKn.ToString("0.###") + " B=" + peakBackwardKn.ToString("0.###") + "; samples=" + thrustSamples);
    thrustSamples = 0; peakForwardKn = peakBackwardKn = 0;
}
