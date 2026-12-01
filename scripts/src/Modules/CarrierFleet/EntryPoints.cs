const string moduleRole = "CarrierFleet";
const string serviceLocalRole = "Fleet", servicePeerRole = "Commander";
string fleetPendingFlight = "", lastFleetControl = "", lastFleetResult = "";
bool publicFleetHeld;
bool fleetOnline, hostPilotReady, hostPilotBusy, hostSettingsReady, hostHold = true;
long nextFleetReport, fleetFlightFence;
bool pilotRecoveryBlocked { get { return !hostPilotReady; } }

public Program()
{
    InitializeShipNamesForRole(true, true, "Fleet");
    InitializeCarrierService();
    Echo("Carrier Operations 0.10.30B.");
    rc = GridTerminalSystem.GetBlockWithName(carrierRemoteName) as IMyRemoteControl;
    if (rc == null || rc.CubeGrid != Me.CubeGrid) throw new Exception("Fleet requires its Carrier remote control.");
    flightCache = new CommanderShipCache(rc);
    carrierConnector = GridTerminalSystem.GetBlockWithName(carrierConnectorName) as IMyShipConnector;
    var lights = new List<IMyLightingBlock>();
    GridTerminalSystem.GetBlocksOfType(lights, block => !block.Closed && block.CubeGrid == Me.CubeGrid && block.CustomName == carrierConnectorLightName);
    if (lights.Count == 1) carrierConnectorLight = lights[0];
    UpdateCarrierConnectorLight();
    hangarManagerTimer = GridTerminalSystem.GetBlockWithName(hangarManagerTimerName) as IMyTimerBlock;
    emma3BridgeTimer = GridTerminalSystem.GetBlockWithName(emma3BridgeTimerName) as IMyTimerBlock;
    dockDemandListener = IGC.RegisterBroadcastListener(shipNames.Channel("EMM_A_MINER_COMMAND") + "_DOCK_V2");
    EnsureMinerSlots();
    if (Storage.Length > 0) StartFleetHost(Storage);
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
}

public void Main(string argument, UpdateType updateSource)
{
    if (publicFleetHeld && !string.IsNullOrEmpty(argument)) { Echo(fleetRecoveryError); return; }
    if (!string.IsNullOrEmpty(argument))
    {
        if ((updateSource & UpdateType.Script) != 0)
        {
            if (argument.StartsWith("EMMA-CARRIER-CARGO/1\n", StringComparison.Ordinal))
            {
                var cargo = new MyIni();
                if (CarrierServiceReady() && argument.Length < 1000 && cargo.TryParse(argument.Substring("EMMA-CARRIER-CARGO/1\n".Length))) MoveFleetCargo(cargo);
            }
            else VerifyFleetNavigation(argument);
        }
        else if ((updateSource & (UpdateType.Terminal | UpdateType.Trigger)) != 0) RunFleetConsole(argument);
        return;
    }
    if ((updateSource & UpdateType.Update1) == 0) { if ((updateSource & (UpdateType.Terminal | UpdateType.Trigger)) != 0) RunFleetConsole("Help"); return; }
    if (fleetConsoleTicket.Length > 0 && Runtime.LifetimeTicks > fleetConsoleDeadline)
    {
        fleetConsoleTicket = "";
        fleetConsoleNotice = "Commander did not confirm the Home command. Check trip status before retrying.";
    }
    if (fleetConsoleNotice.Length > 0) Echo(fleetConsoleNotice);
    pbRuntimeAverage.Observe(Runtime.LifetimeTicks, Runtime.LastRunTimeMs);
    flightCache.BeginInvocation(runtime);
    _tickRcMatrix = flightCache.Matrix;
    _tickRcPosition = flightCache.Position;
    UpdateCarrierService();
    if (publicFleetHeld)
    {
        Echo(fleetRecoveryError);
        if (CarrierServiceReady() && Runtime.LifetimeTicks >= nextFleetReport)
        { nextFleetReport = Runtime.LifetimeTicks + 60; SendCarrierService("state", BuildFleetSnapshot()); }
        return;
    }
    if (fleetOnline && CarrierServiceReady() && hostSettingsReady)
    {
        FenceStationMinerService();
        UpdateFleetServer();
        PollFleetMessages();
        if (fleetState != null && !hostHold && !FleetFlightInterlock())
        {
            PumpRegistrationStore();
            PumpFleetBay();
            if (runtime % 30 == 0) { PumpFleetReassignment(); PumpFleetFullReset(); PumpStoredUpgrade(); PumpStationMinerService(); PublishFleetRenameScope(); }
            if (runtime % 60 == 0) PublishPartialHaulHandoff();
            if (!fullAutoEnabled && fleetPhase == FleetPhase.Resetting && runtime % 60 == 0) FleetResetAcknowledged();
        }
        if (fullAutoEnableStationaryTicks > 0 && fleetRecoveryError.Length == 0 && fleetStartupBay >= fleetBays.Length && ModuleReady())
            UpdateFullAutoEnableStationaryGate();
        if (fleetState != null && !cockpitAbortPaused && !scriptPaused && ModuleReady()) UpdateFullAuto();
        if (runtime % 10 == 0)
        {
            carrierConnectionStatusValid = false;
            UpdateCarrierConnectorLight();
            if (fleetState != null && !FleetFlightInterlock()) UpdateCarrierDockPoses(10);
        }
        if (runtime % 60 == 0 && fleetPendingFlight.Length > 0 && ModuleReady()) SendCarrierService("flight", fleetPendingFlight);
        if (Runtime.LifetimeTicks >= nextFleetReport)
        {
            nextFleetReport = Runtime.LifetimeTicks + 15;
            SendCarrierService("state", BuildFleetSnapshot());
        }
    }
    else if (runtime % 60 == 0)
    {
        SendCarrierService(fleetOnline ? "online" : "seed", fleetOnline ? moduleIdentity : "");
        dockLeaseTicks = 0;
    }
    UpdateScriptLogFlush();
    runtime++;
}

string fleetConsoleNotice = "", fleetConsoleTicket = "";
long fleetConsoleDeadline;
void RunFleetConsole(string argument)
{
    if (publicFleetHeld) { Echo(fleetRecoveryError); return; }
    string command = (argument ?? "").Trim().ToLowerInvariant();
    if (command == "status") fleetConsoleNotice = !CarrierServiceReady() ? "Waiting for Carrier Commander." : !fleetOnline || !hostSettingsReady ? "Waiting for fleet settings." : fleetRecoveryError.Length > 0 ? fleetRecoveryError : "Fleet " + fleetPhase + ". AM " + (fullAutoEnabled ? "on." : "off.");
    else if (command != "home" && command != "stop" && command != "resume" && command != "cancel")
        fleetConsoleNotice = (command == "help" || command.Length == 0 ? "" : "Unknown command. ") + "Home trip controls: Home, Stop, Resume, Cancel. Run Status for fleet status.";
    else if (fleetConsoleTicket.Length > 0 && command != "stop") fleetConsoleNotice = "Command held. Waiting for the previous Home command acknowledgement.";
    else if (!CarrierServiceReady() || !fleetOnline || !hostSettingsReady) fleetConsoleNotice = "Command held. Waiting for the Carrier Commander link and settings.";
    else
    {
        bool superseded = fleetConsoleTicket.Length > 0;
        fleetConsoleTicket = DateTime.UtcNow.Ticks.ToString();
        fleetConsoleDeadline = Runtime.LifetimeTicks + 600;
        SendCarrierService("haulRequest", fleetConsoleTicket + "\n" + argument.Trim());
        fleetConsoleNotice = (superseded ? "Stop supersedes the previous request. " : "") + command + " sent. Waiting for Commander confirmation.";
    }
    Echo(fleetConsoleNotice);
}
void ReceiveFleetConsoleReply(string data)
{
    if (fleetConsoleTicket.Length == 0 || !data.StartsWith(fleetConsoleTicket + "\n", StringComparison.Ordinal)) return;
    fleetConsoleNotice = data.Substring(fleetConsoleTicket.Length + 1);
    fleetConsoleTicket = "";
    Echo(fleetConsoleNotice);
}
void StartFleetHost(string raw)
{
    var ini = new MyIni();
    if (!ini.TryParse(raw) || ini.Get("FleetHost", "pair").ToString("") != shipNames.Pair)
    {
        ScriptLog("Fleet checkpoint invalid or from another carrier.");
        return;
    }
    moduleIdentity = ini.Get("FleetHost", "identity").ToString("");
    if (moduleIdentity.Length == 0) return;
    moduleSequence = Math.Max(0, ini.Get("FleetHost", "sequence").ToInt64(0));
    fullAutoEnabled = ini.Get("FleetHost", "am").ToBoolean(false);
    scriptPaused = ini.Get("FleetHost", "paused").ToBoolean(false);
    finishAndHold = ini.Get("FleetHost", "finishAndHold").ToBoolean(false);
    fleetPendingFlight = ini.Get("FleetHost", "flight").ToString("");
    lastFleetControl = ini.Get("FleetHost", "lastControl").ToString("");
    lastFleetResult = ini.Get("FleetHost", "controlResult").ToString("");
    emma3MissionId = ini.Get("FleetHost", "mission").ToString("");
    emma3ActiveEntityId = ini.Get("FleetHost", "asteroid").ToInt64(0);
    emma3MissionState = (Emma3MissionState)ini.Get("FleetHost", "phase").ToInt32(0);
    emma3RequestSequence = ini.Get("FleetHost", "plan").ToInt32(0);
    fleetScopedStage = ini.Get("FleetHost", "scopedStage").ToString("");
    stationMinerSafetyPause = ini.Get("FleetHost", "stationSafetyPause").ToBoolean(false);
    stationVisit = ini.Get("FleetHost", "stationVisit").ToString("");
    stationVisitStage = ini.Get("FleetHost", "stationVisitStage").ToString("");
    fleetFullResetGeneration = Math.Max(0, ini.Get("FleetHost", "fullReset").ToInt32(0));
    emma3ResetSequence = ini.Get("FleetHost", "reset").ToInt32(0);
    emma3CompletionSequence = ini.Get("FleetHost", "completion").ToInt32(0);
    ReadFleetServerState(ini);
    ReadFleetMission(ini);
    publicFleetHeld = fleetState != null && fleetState.Roster.ActiveCount > 1 || fleetWork != null && fleetWork.HasMultipleOwners();
    if (publicFleetHeld)
    {
        fleetOnline = true; fullAutoEnabled = false; scriptPaused = true;
        fleetRecoveryError = "Public edition holds this multi-Miner checkpoint. Open it in Main.";
        SyncFleetSlots();
        if (Storage.Length == 0) Storage = raw;
        Echo(fleetRecoveryError);
        return;
    }
    InitializeFleetServer();
    fleetOnline = true;
    SaveState();
    WriteEmma3Settings();
}

void SaveState()
{
    if (!fleetOnline || publicFleetHeld) return;
    var ini = new MyIni();
    ini.Set("FleetHost", "pair", shipNames.Pair);
    ini.Set("FleetHost", "identity", moduleIdentity);
    ini.Set("FleetHost", "sequence", moduleSequence);
    ini.Set("FleetHost", "am", fullAutoEnabled);
    ini.Set("FleetHost", "paused", scriptPaused);
    ini.Set("FleetHost", "finishAndHold", finishAndHold);
    ini.Set("FleetHost", "flight", fleetPendingFlight);
    ini.Set("FleetHost", "lastControl", lastFleetControl);
    ini.Set("FleetHost", "controlResult", lastFleetResult);
    ini.Set("FleetHost", "mission", emma3MissionId);
    ini.Set("FleetHost", "asteroid", emma3ActiveEntityId);
    ini.Set("FleetHost", "phase", (int)emma3MissionState);
    ini.Set("FleetHost", "plan", emma3RequestSequence);
    ini.Set("FleetHost", "scopedStage", fleetScopedStage);
    ini.Set("FleetHost", "stationSafetyPause", stationMinerSafetyPause);
    ini.Set("FleetHost", "stationVisit", stationVisit);
    ini.Set("FleetHost", "stationVisitStage", stationVisitStage);
    ini.Set("FleetHost", "fullReset", fleetFullResetGeneration);
    ini.Set("FleetHost", "reset", emma3ResetSequence);
    ini.Set("FleetHost", "completion", emma3CompletionSequence);
    WriteFleetServerState(ini);
    WriteFleetMission(ini);
    Storage = ini.ToString();
}

