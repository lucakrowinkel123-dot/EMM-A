const string moduleRole = "MinerCommander", modulePeerRole = "MinerPilot";
string modulePeerName { get { return Mi("Prog. Block (Pilot)"); } }
bool pilotRecoveryBlocked=true, commanderRecoveryBlocked, pilotServiceEligible, pilotFuelEligible, pilotStoneHold, pilotPathLoaded, pilotPathComplete;
string pilotStatus = "Waiting for Pilot", pendingPilotControl = "", pilotControlId = "";
string resumeSaveId = "", capturedResumeSaveId = "";
long pilotDockGeneration, pilotDockOther, pilotUnloadRequest, acceptedUnloadRequest, acceptedUnloadGeneration;
long pilotDeployRequest, checkedDeployRequest;
int deployCargoBaseline, pilotPlane, pilotPlanes, pilotLane, pilotLanes;
bool deployReady, deployNeedsService = true;
double pilotRouteMeters, pilotRouteLength;
string featureReply = "PluginFeatures|0|0|0";

public Program()
{
    InitializeShipNames(false, false);
    rc = GetRequiredMinerRemoteControl();
    flightCache = new CommanderShipCache(rc);
    minerConnector = GetBlock<IMyShipConnector>(minerConnectorName, true);
    carrierConnector = GetBlock<IMyShipConnector>(carrierConnectorName, true);
    minerMerger = GetBlock<IMyShipMergeBlock>(minerMergerName, true);
    hydrogenTanks = GetBlocks<IMyGasTank>();
    RefreshMinerCargoStatsBlocks(); CacheOreTransferBlocks();
    RefreshTimerCache(); CacheNamedTimerReferences();
    carrierMinerSettingsTimer = GetBlock<IMyTimerBlock>(carrierMinerSettingsTimerName, true);
    minerPluginInfoTimer = GetBlock<IMyTimerBlock>(minerPluginInfoTimerName);
    carrierStatusListener = IGC.RegisterBroadcastListener(carrierStatusTag);
    minerCommandListener = IGC.RegisterBroadcastListener(minerCommandTag);
    LoadState(); InitializeModule(); InitializeFleetClient(); LoadCarrierMinerSettings();
    RefreshTickPose(); PublishMinerPlannerSettings();
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
    ScriptLog("Ready. Miner Commander v0.10.30B.");
}

public void Main(string argument, UpdateType updateSource)
{
    pbRuntimeAverage.Observe(Runtime.LifetimeTicks, Runtime.LastRunTimeMs);
    RefreshTickPose();
    if (!string.IsNullOrWhiteSpace(argument) || (updateSource & UpdateType.Update1) == 0) { RunCommandWithFeedback(argument); return; }
    minerHeavyWorkClaimed = false;
    UpdateModule();
    UpdateFleetClient();
    UpdateRuntimeMetrics();
    UpdatePluginServiceAges();
    UpdateMinerHydrogenCache();
    if (!PluginRemoteTelemetryFresh()) UpdateMinerCargoStatsScan();
    PollMinerCommands(); PollCarrierStatus();
    if(!scriptPaused)PumpCommanderRoute();
    if (ModuleReady() && !pilotRecoveryBlocked)
    {
        UpdateCommanderUnload();
        if (!scriptPaused) UpdateCommanderServicePolicy();
        if (runtime % 900 == 0) BroadcastMinerStatus();
    }
    PublishPluginServiceRequests();
    PumpMinerSaveWork();
    if (resumeSaveId.Length != 0 || IsMinerRoutineSaveDue()) RequestMinerSave(true);
    UpdateScriptLogFlush();
    if (manualDockId.Length > 0 && runtime % 60 == 0) UpdateDockFeedback();
    EchoCommandFeedback();
    runtime++;
}



void RefreshTickPose()
{
    InvalidateMinerConnectionStatus();
    flightCache.BeginInvocation(runtime);
    _tickRcMatrix = flightCache.Matrix; _tickRcPosition = flightCache.Position;
}

void RemoteCommand(string command, bool fromCarrier = false)
{
    string text = (command ?? "").Trim();
    if (text.Length == 0) return;
    if (text.Equals("Help", StringComparison.OrdinalIgnoreCase)) { CommandFeedback("Use Register, RegisterStatus, Dock, Undock, Recall, Pause, Resume, Stop or Status. Set mining limits with SPEEDF, SPEEDB, MINEH and MINEW."); return; }
    if (text.Equals("Status", StringComparison.OrdinalIgnoreCase)) { CommandFeedback(!ModuleReady() ? "Waiting for Miner Pilot. " + moduleError : pilotRecoveryBlocked ? "Pilot recovery held. " + pilotStatus : "Pilot: " + pilotStatus + (pendingPilotControl.Length > 0 ? ". Control awaiting acknowledgement." : "")); return; }
    if (HoldStoppedHangarCommand(text)) { if (captureCommandFeedback) CommandFeedback("Hangar request was cancelled by Stop. Request a new operation on the Carrier."); return; }
    if (QueueAfterFleetStop(text)) return;
    if (text.Equals("RegisterStatus", StringComparison.OrdinalIgnoreCase)) { RegistrationStatus(); return; }
    if (text.StartsWith("RegisterTo ", StringComparison.OrdinalIgnoreCase))
    {
        long target;
        if (fromCarrier) return;
        if (!long.TryParse(text.Substring(11), out target) || target <= 0) CommandFeedback("Use RegisterTo followed by the Carrier Commander block ID.");
        else if (fleetIdentity.Length != 0 || fleetStopPending != 0 || fleetRegistering) RegistrationStatus();
        else BeginFleetRegistration(target);
        return;
    }
    if (text.Equals("Register", StringComparison.OrdinalIgnoreCase)) { BeginFleetRegistration(); return; }
    if (text.Equals("dumpgps", StringComparison.OrdinalIgnoreCase)) { DumpCurrentGpsToCustomData(); return; }
    if (text.StartsWith("PluginFeatures|", StringComparison.OrdinalIgnoreCase))
    { HandlePluginFeatures(text); featureReply = text; SendModule("callback", text); return; }
    if (text.StartsWith("PluginUnload|", StringComparison.OrdinalIgnoreCase)) { HandlePluginUnloadResult(text); return; }
    if (text.StartsWith("PluginRemoteStatus|", StringComparison.OrdinalIgnoreCase) || text.StartsWith("PluginPartialStatus|", StringComparison.OrdinalIgnoreCase)) { HandlePluginRemoteStatus(text); return; }
    if (text.StartsWith("Plugin", StringComparison.OrdinalIgnoreCase)) { SendModule("callback", text); return; }
    if (text.StartsWith("HaulStow|", StringComparison.Ordinal))
    {
        if (!fromCarrier || text.Substring(9) != activeMissionId || activeMissionId == "") return;
        if (!IsMinerDocked() && !oreTransferActive && acceptedUnloadRequest == 0 && activeMissionId != retiredHaulCargo)
        { retainedHaulCargo = activeMissionId; SaveState(); }
        text = "recall";
    }
    if (fromCarrier && retainedHaulCargo != "" && text.StartsWith("HangarCycleReturnDock|", StringComparison.Ordinal))
    {
        retiredHaulCargo = retainedHaulCargo;
        retainedHaulCargo = "";
        SaveState();
    }
    if(HandleCommanderSetting(text))return;
    string verb, mission; SplitMissionCommand(text, out verb, out mission);
    string lower = verb.ToLowerInvariant();
    if (!fromCarrier && captureCommandFeedback && text.StartsWith("Hangar", StringComparison.OrdinalIgnoreCase))
    { CommandFeedback("Run HangarStore or HangarDeploy on the Carrier Commander."); return; }
    if ((lower == "pause" || lower == "resume" || lower == "start" || lower == "pathpause" || lower == "stop" || lower == "reset")
        && !AcceptFleetPause(lower, fromCarrier && mission == "am")) return;
    if (lower == "stop" || lower == "reset") BeginFleetStop();
    if (lower == "pause" || lower == "pathpause" || lower == "stop" || lower == "reset") fleetSetupEnabled = fleetSetupResume = false;
    if (lower == "resume" || lower == "start") fleetSetupEnabled = true;
    if (lower == "pathstart") { SubmitMinerPath(mission); return; }
    if(lower=="pause"||lower=="stop"||lower=="reset"||lower=="recall"||lower=="pathpause"||lower=="dock"||lower=="undock"||text.StartsWith("Hangar",StringComparison.OrdinalIgnoreCase))CancelCommanderRoute();
    if (lower == "pause") scriptPaused = true;
    if (lower == "resume" || lower == "start" || lower == "stop" || lower == "reset") scriptPaused = false;
    if (lower == "recall" || lower == "dock" || lower == "undock" || text.StartsWith("Hangar", StringComparison.OrdinalIgnoreCase))
    {
        if(text.StartsWith("Hangar",StringComparison.OrdinalIgnoreCase))LoadCarrierMinerSettings();
        string action = lower == "recall" ? "recall" : lower == "undock" ? "undock"
            : (text.StartsWith("HangarStore|", StringComparison.OrdinalIgnoreCase) || text.StartsWith("HangarPrepare|", StringComparison.OrdinalIgnoreCase)) ? "hangar"
            : text.StartsWith("HangarPark|", StringComparison.OrdinalIgnoreCase) ? "park" : "dock";
        MyIni job = new MyIni(); job.Set("Job", "command", text);
        if (SubmitMinerJob(action, job, action != "undock"))
        {
            if (captureCommandFeedback && (lower == "dock" || lower == "undock")) BeginDockFeedback(lower);
            else if (captureCommandFeedback) CommandFeedback("Requested " + action + ". Waiting for Pilot.");
            if (action == "park" && scriptPaused) { scriptPaused = false; SaveState(); }
        }
        else if (captureCommandFeedback && ModuleReady() && !pilotRecoveryBlocked)
            CommandFeedback("Command held by the current Pilot operation: " + moduleOperation.Verb + ".");
        return;
    }
    if (!fromCarrier && captureCommandFeedback)
    {
        if (lower.StartsWith("nav;") || lower.StartsWith("pathrecord") || lower == "pathclear" || lower == "appendpath"
            || lower.StartsWith("adjust corner") || lower.StartsWith("minearea;") || lower.StartsWith("minelane;"))
        { CommandFeedback("Manual route recording was retired. Use the Carrier planner."); return; }
        if (lower != "pause" && lower != "start" && lower != "resume" && lower != "stop" && lower != "reset"
            && lower != "cancelmine" && lower != "nexthole" && lower != "nexthole all" && lower != "pathpause"
            && lower != "pathcontinue" && lower != "pathstop")
        { CommandFeedback("Unknown Miner Commander command. Run Help."); return; }
    }
    QueuePilotControl(lower == "stop" || lower == "reset" ? lower : text);
    if ((lower == "stop" || lower == "reset") && fleetStopPending > 0)
        CommandFeedback("Stop requested. Waiting for Carrier storage cancellation.");
}

bool PrepareRegistrationDock()
{
    CancelCommanderRoute();
    var job = new MyIni(); job.Set("Job", "command", "dock");
    return SubmitMinerJob("dock", job, true);
}

string manualDockId = "", manualDockLabel = "", manualDockLast = "", manualDockPilot = "";
int manualDockSince;
bool manualDockTerminal;
void BeginDockFeedback(string verb)
{
    if (manualDockId != moduleOperation.Id)
    {
        manualDockSince = moduleTick;
        manualDockPilot = "";
        manualDockTerminal = false;
    }
    manualDockId = moduleOperation.Id;
    manualDockLabel = verb == "dock" ? "Dock" : "Undock";
    manualDockLast = lastCommandFeedback;
    UpdateDockFeedback();
}

void ReadDockFeedback(MyIni status)
{
    if (manualDockId.Length == 0 || status.Get("Pilot", "id").ToString("") != manualDockId) return;
    string state = status.Get("Pilot", "state").ToString("");
    if (state == "finished" || state == "acknowledged")
    {
        string result = status.Get("Pilot", "result").ToString("");
        manualDockTerminal = true;
        manualDockPilot = result == "docked" ? "Docked." : result == "undocked" ? "Undocked."
            : manualDockLabel + " stopped. " + (result.StartsWith("error:", StringComparison.Ordinal) ? result.Substring(6) : result);
    }
    else if (state == "accepted" && !manualDockTerminal)
        manualDockPilot = status.Get("Pilot", "dockFeedback").ToString(status.Get("Pilot", "status").ToString("Pilot accepted the command."));
    UpdateDockFeedback();
}

void UpdateDockFeedback()
{
    if (manualDockId.Length == 0) return;
    if (lastCommandFeedback != manualDockLast) { manualDockId = ""; return; }
    string message;
    if (manualDockTerminal) message = manualDockPilot;
    else if (moduleOperation.Id != manualDockId) { message = manualDockLabel + " was superseded."; manualDockTerminal = true; }
    else if (!ModuleReady()) message = manualDockLabel + " waiting for the Pilot link.";
    else if (pilotRecoveryBlocked) message = manualDockLabel + " held by Pilot recovery.";
    else if ((fleetCarrierHold.Length > 0 || fleetCarrierTrafficPaused) && (manualDockPilot == "" || manualDockPilot == "traffic" || manualDockPilot == "Pilot paused."))
        message = fleetCarrierHold.Length > 0 ? manualDockLabel + " held by Carrier. " + fleetCarrierHold
            : manualDockLabel + " held. Run Resume on the Carrier Commander to release traffic.";
    else if (manualDockPilot == "traffic")
    {
        message = scriptPaused ? manualDockLabel + " held. Miner Commander is paused." : manualDockLabel + " waiting for Carrier traffic clearance.";
        if (!scriptPaused && moduleTick - manualDockSince >= 300) message += "\n" + DockTrafficTrace();
    }
    else if (manualDockPilot.Length > 0) message = manualDockLabel + ": " + manualDockPilot;
    else message = moduleTick - manualDockSince > 180 ? manualDockLabel + ": Pilot has not acknowledged this request." : manualDockLabel + " sent to Pilot.";
    if (message != manualDockLast) { manualDockLast = message; CommandFeedback(message); ScriptLog(message); }
    if (manualDockTerminal) manualDockId = "";
}

bool SubmitMinerJob(string verb, MyIni payload, bool interrupt)
{
    if (!ModuleReady()) { ScriptLog("Miner Pilot unavailable: " + moduleError); return false; }
    if (pilotRecoveryBlocked) { ScriptLog("Pilot recovery is holding the command."); return false; }
    MyIni previous=new MyIni();
    if((moduleOperation.State=="accepted" || moduleOperation.State=="acknowledged"
        && (verb=="hangar" && moduleOperation.Result=="store_ready" || verb=="park")) && moduleOperation.Verb==verb && previous.TryParse(moduleOperation.Payload)
        && previous.Get("Job","command").ToString("")==payload.Get("Job","command").ToString(""))return true;
    if(!payload.ContainsKey("Settings","SPEEDF"))AddMinerSettings(payload);
    if (!moduleOperation.Accept(NextModuleId(), verb, payload.ToString(), interrupt)) return false;
    SaveState(); SendModule("job", moduleOperation.Serialize());
    return true;
}

readonly Queue<string> pilotControlQueue=new Queue<string>();
string pendingEndpoint="", consolePilotCommand="", consolePilotNotice="";
void QueuePilotControl(string command, long source = 0)
{
    if(command.StartsWith("endpoint:",StringComparison.Ordinal)) {
        MyIni endpoint=new MyIni();endpoint.Set("Endpoint","source",source);endpoint.Set("Endpoint","text",command.Substring(9));
        pendingEndpoint=endpoint.ToString();SendModule("endpoint",pendingEndpoint);return;
    }
    if(command=="stop"||command=="reset")pilotControlQueue.Clear();
    if (pendingPilotControl.Length > 0 && command != "stop" && command != "reset")
    {
        if (captureCommandFeedback) { consolePilotCommand = command; consolePilotNotice = command + " is in the Miner Pilot queue."; CommandFeedback(consolePilotNotice); }
        MyIni pending=new MyIni();
        if(pending.TryParse(pendingPilotControl)&&pending.Get("Control","command").ToString("")==command)return;
        if(!pilotControlQueue.Contains(command)) {
            if(pilotControlQueue.Count>=32) {ScriptLog("Pilot control queue full.");return;}
            pilotControlQueue.Enqueue(command);
            if (resumeSaveId.Length != 0) fullStateDirty = true; else SaveState();
        }
        return;
    }
    MyIni control = new MyIni();
    pilotControlId = NextModuleId();
    control.Set("Control", "id", pilotControlId); control.Set("Control", "command", command);
    control.Set("Control", "source", source);
    pendingPilotControl = control.ToString();
    resumeSaveId = IsResumeControl(command) ? pilotControlId : "";
    if (resumeSaveId.Length == 0) { SaveState(); SendModule("control", pendingPilotControl); }
    if (captureCommandFeedback)
    {
        consolePilotCommand = command;
        consolePilotNotice = resumeSaveId.Length > 0 ? "Saving Resume before sending to Pilot."
            : ModuleReady() ? command + " sent. Waiting for Pilot acknowledgement." : command + " saved. Waiting for the Pilot link.";
        CommandFeedback(consolePilotNotice);
    }
}

bool IsResumeControl(string command)
{
    string verb, mission;
    SplitMissionCommand(command, out verb, out mission);
    return verb.Equals("resume", StringComparison.OrdinalIgnoreCase) || verb.Equals("start", StringComparison.OrdinalIgnoreCase);
}

void PublishModuleStatus()
{
    if (completedBlockSlot.Length != 0) SendModule("blockNamesReady", completedBlockSlot);
    if (fleetIdentity.Length > 0) SendModule("fleetBinding", FleetBindingDocument());
    PublishCompletedRecall();
    PublishMinerSettings();
    if(pendingEndpoint.Length>0)SendModule("endpoint",pendingEndpoint);
    PublishPendingPilotControl();
    if (moduleOperation.State == "accepted") SendModule("job", moduleOperation.Serialize());
    else if (moduleOperation.State == "acknowledged") SendModule("consume", moduleOperation.Id);
    SendModule("callback", featureReply);
    PublishCommanderSupply();
}

void PublishPendingPilotControl()
{
    if (pendingPilotControl.Length > 0 && resumeSaveId.Length == 0)
        SendModule("control", pendingPilotControl);
}

void ReceiveModule(string kind, string payload)
{
    if (kind == "plugin")
    {
        int split = payload.IndexOf('|'), slot;
        if (split > 0 && int.TryParse(payload.Substring(0, split), out slot) && slot >= 2 && slot <= 4)
        { SetPluginInfoMessage(slot, payload.Substring(split + 1)); FlushPluginInfoMessages(); }
        return;
    }
    if (kind == "freshCargo") { commanderFreshCargoRequested = true; ResetMinerCargoStatsScan(); return; }
    if (kind == "progress") { IGC.SendBroadcastMessage(minerProgressTag, payload); return; }
    if (kind == "completion")
    {
        if (payload.StartsWith("RecallComplete|" + activeMissionId + "|", StringComparison.Ordinal))
            IGC.SendBroadcastMessage(minerPathCompleteTag, payload);
        return;
    }
    if (kind != "status") return;
    MyIni status = new MyIni(); if (!status.TryParse(payload)) return;
    pilotRuntimeReport = status.Get("Pilot", "runtime").ToString("");
    pilotRecoveryBlocked = commanderRecoveryBlocked || status.Get("Pilot", "recoveryBlocked").ToBoolean(true);
    pilotStatus = status.Get("Pilot", "status").ToString("Unknown");
    if (pendingPilotControl.Length>0 && resumeSaveId.Length == 0 && status.Get("Pilot", "control").ToString("") == pilotControlId) {
        MyIni acknowledged = new MyIni();
        bool wasResume = acknowledged.TryParse(pendingPilotControl) && IsResumeControl(acknowledged.Get("Control", "command").ToString(""));
        if (consolePilotCommand.Length > 0 && lastCommandFeedback == consolePilotNotice && acknowledged.Get("Control","command").ToString("") == consolePilotCommand)
        { CommandFeedback(status.Get("Pilot","controlReply").ToString("Pilot acknowledged " + consolePilotCommand + ". Status: " + pilotStatus)); consolePilotCommand = ""; }
        pendingPilotControl="";
        if(pilotControlQueue.Count>0)QueuePilotControl(pilotControlQueue.Dequeue());
        else if (wasResume) fullStateDirty = true;
        else SaveState();
    }
    activeMissionId = status.Get("Pilot", "mission").ToString("");
    pilotServiceEligible = status.Get("Pilot", "serviceEligible").ToBoolean(false);
    pilotFuelEligible = status.Get("Pilot", "fuelEligible").ToBoolean(false);
    autoServiceState = (AutoServiceState)status.Get("Pilot", "service").ToInt32(0);
    hangarState = (HangarState)status.Get("Pilot", "hangar").ToInt32(0);
    dockingState = (DockingState)status.Get("Pilot", "docking").ToInt32(0);
    minerPowerGoal = status.Get("Pilot", "powerGoal").ToInt32(0);
    minerDockPowerReady = status.Get("Pilot", "powerReady").ToBoolean(false);
    pilotDockGeneration = status.Get("Pilot", "dockGeneration").ToInt64(0);
    pilotDockOther = status.Get("Pilot", "dockOther").ToInt64(0);
    pilotUnloadRequest = status.Get("Pilot", "unloadRequest").ToInt64(0);
    pilotDeployRequest = status.Get("Pilot", "deployRequest").ToInt64(0);
    pilotPreflightRequest = status.Get("Pilot", "preflightRequest").ToInt64(0);
    pilotStoneHold = status.Get("Pilot", "hold").ToBoolean(false);
    pilotPathLoaded = status.Get("Pilot", "pathLoaded").ToBoolean(false);
    pilotPathComplete = status.Get("Pilot", "pathComplete").ToBoolean(false);
    minerDockSession = status.Get("Pilot", "dockSession").ToInt64(0);
    minerDockConnectorId = status.Get("Pilot", "dockConnector").ToInt64(0);
    pilotPlane = status.Get("Pilot", "plane").ToInt32(0); pilotPlanes = status.Get("Pilot", "planes").ToInt32(0);
    pilotLane = status.Get("Pilot", "lane").ToInt32(0); pilotLanes = status.Get("Pilot", "lanes").ToInt32(0);
    pilotRouteMeters = status.Get("Pilot", "progress").ToDouble(0); pilotRouteLength = status.Get("Pilot", "length").ToDouble(0);
    ReadFleetPilotTraffic(status);
    ReadDockFeedback(status);
    if (status.Get("Pilot", "id").ToString("") == moduleOperation.Id
        && status.Get("Pilot", "state").ToString("") == "finished")
    {
        moduleOperation.Finish(moduleOperation.Id, status.Get("Pilot", "result").ToString(""));
        if (moduleOperation.Result == "path_complete" && !CanConfirmFinalUnload()) return;
        if (moduleOperation.Result == "path_complete") SendPathCompleteBroadcast();
        PublishCompletedRecall();
        if(moduleOperation.Result.StartsWith("error:",StringComparison.Ordinal))ScriptLog("Pilot "+moduleOperation.Result);
        moduleOperation.Acknowledge(moduleOperation.Id);
        SaveState(); SendModule("consume", moduleOperation.Id);
    }
}

void PublishCompletedRecall()
{
    if(moduleOperation.Verb=="recall" && moduleOperation.Result=="docked"
        && (moduleOperation.State=="finished" || moduleOperation.State=="acknowledged")
        && ModuleReady() && !pilotRecoveryBlocked && IsMinerDocked() && minerDockPowerReady)
        IGC.SendBroadcastMessage(minerPathCompleteTag,"RecallComplete|"+activeMissionId+"|1");
}

void PollMinerCommands()
{
    if (minerCommandListener == null) return;
    for (int i = 0; i < 4 && minerCommandListener.HasPendingMessage; i++)
    {
        var message = minerCommandListener.AcceptMessage();
        if (fleetIdentity.Length > 0 && message.Source != fleetCarrierCommander) continue;
        string command = message.Data as string;
        if (command == null) continue;
        if (command.StartsWith("DockEndpoint|", StringComparison.OrdinalIgnoreCase)) QueuePilotControl("endpoint:" + command, message.Source);
        else RemoteCommand(command, fleetIdentity.Length > 0);
    }
}

void BroadcastMinerStatus()
{
    IGC.SendBroadcastMessage(minerProgressTag, "status|" + pilotStatus + "|" + Number2(_cachedCargoPercent)
        + "|" + Number2(HasMinerHydrogenTank() ? GetMinerHydrogenPercent() : 0)
        + "|" + pilotPlane + "|" + pilotPlanes + "|" + pilotLane + "|" + pilotLanes);
    if (pilotRouteLength > 0) IGC.SendBroadcastMessage(minerProgressTag, "route:" + Number2(pilotRouteMeters) + ":" + Number2(pilotRouteLength));
}

int moduleNextPluginPublish;
void PublishPluginServiceRequests()
{
    if(moduleTick<moduleNextPluginPublish)return;
    moduleNextPluginPublish=moduleTick+60;
    SetPluginInfoMessage(5, GetRuntimeReport() + "\n" + pilotRuntimeReport);
    SetPluginInfoMessage(0, "EMMA3_FEATURES_READY|1|" + pluginServiceSession);
    SetPluginInfoMessage(1, pluginUnloadRequestPending && minerUnloadPayload.Length > 0
        ? "EMMA3_UNLOAD|1|" + pluginUnloadRequestId + "|" + minerUnloadPayload : "");
    FlushPluginInfoMessages();
}

void ApplyDockedPowerState() { QueuePilotControl("power:docked"); }
void SetMergerEnabled(bool enabled) { PublishMinerSettings(); }
void WriteEcho() { Echo(pilotStatus); }
bool IsUndockBackgroundFrozen() { return false; }
