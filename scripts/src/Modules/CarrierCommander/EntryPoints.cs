
public Program()
{
    InitializeShipNames(true, false);
    EnsureMinerSlots();
    rc = GridTerminalSystem.GetBlockWithName(carrierRemoteName) as IMyRemoteControl;
    if (rc == null || rc.CubeGrid != Me.CubeGrid)
        throw new Exception("Missing local remote: " + carrierRemoteName);
    flightCache = new CommanderShipCache(rc);
    RefreshTickPose();
    carrierConnector = GridTerminalSystem.GetBlockWithName(carrierConnectorName) as IMyShipConnector;
    InitializeCarrierUnloading();

    RefreshTimerCache();
    CacheNamedTimerReferences();
    carrierResourcesTimer = GridTerminalSystem.GetBlockWithName(carrierResourcesTimerName) as IMyTimerBlock;
    emma3BridgeTimer = GridTerminalSystem.GetBlockWithName(emma3BridgeTimerName) as IMyTimerBlock;
    carrierPluginInfoTimer = GridTerminalSystem.GetBlockWithName(carrierPluginInfoTimerName) as IMyTimerBlock;
    oreNameTimer = GridTerminalSystem.GetBlockWithName(oreNameTimerTag) as IMyTimerBlock;
    itemsTimer = GridTerminalSystem.GetBlockWithName(Ca("Items")) as IMyTimerBlock;
    hangarBlock = GridTerminalSystem.GetBlockWithName(hangarBlockName);
    hangarManagerTimer = GridTerminalSystem.GetBlockWithName(hangarManagerTimerName) as IMyTimerBlock;
    emma3CompletedAsteroidsTimer = GridTerminalSystem.GetBlockWithName(emma3CompletedAsteroidsTimerName) as IMyTimerBlock;
    ActiveMiner().Pb = GridTerminalSystem.GetBlockWithName(ActiveMiner().PbName) as IMyProgrammableBlock;
    GridTerminalSystem.GetBlocksOfType<IMyShipController>(carrierControllers, c => c != null && c.CubeGrid != null && rc.CubeGrid != null && c.CubeGrid.EntityId == rc.CubeGrid.EntityId);
    if (carrierResourcesTimer == null)
        ScriptLog("Missing '" + carrierResourcesTimerName + "': no resource telemetry.");
    if (tickSpeed == UpdateFrequency.Update10)
        secondsPerTick = 10.0 / 60.0;
    else if (tickSpeed == UpdateFrequency.Update100)
        secondsPerTick = 100.0 / 60.0;
    LoadState();
    MyIni setupBridge;
    if (!moduleRestored && TryReadEmma3Bridge(out setupBridge) && setupBridge.Get("EMMA3", "setupCheckState").ToString("") == "ready")
        minerUseCount = 1;
    InitializeModule();
    InitializeCarrierService();
    InitializeHauling();
    if (legacyFleetCheckpoint != null && fleetSeed.Length == 0) fleetSeed = BuildLegacyFleetSeed(legacyFleetCheckpoint);
    legacyFleetCheckpoint = null;
    if (timerPersistenceEnabled && (_cachedStateIniTimer == null || _cachedStateRouteTimer == null || _cachedStateReportsTimer == null))
        ScriptLog("Internal saves.");
    InitializeCarrierSaveWork();
    PublishEmma3CarrierRouteCompletion();
    if (reportMission.Length == 0 && emma3MissionState == Emma3MissionState.WaitingMiner && emma3MissionId.Length > 0)
        StartAsteroidReport();
    MinerSlot miner = ActiveMiner();
    if (miner.PathCompleteListener == null) miner.PathCompleteListener = IGC.RegisterBroadcastListener(miner.CompleteTag);
    if (miner.ProgressListener == null) miner.ProgressListener = IGC.RegisterBroadcastListener(miner.ProgressTag);
    UpdateEmma3BridgeStatus();
    LoadCarrierItems();
    if (emma3CompletedAsteroidsTimer == null)
        ScriptLog("Missing '" + emma3CompletedAsteroidsTimerName + "': no asteroid history.");
    ScriptLog("Carrier Commander 0.10.30B.");
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
}


public void Main(string argument, UpdateType updateSource)
{
    pbRuntimeAverage.Observe(Runtime.LifetimeTicks, Runtime.LastRunTimeMs);
    if (string.IsNullOrWhiteSpace(argument) && (updateSource & (UpdateType.Update1 | UpdateType.Update10 | UpdateType.Update100)) != 0)
    {
        UpdateModule();
        UpdateCommanderFleetService();
        if (runtime % 10 == 0 && runtime > 0) UpdateHauling("");
        carrierHeavyWorkClaimed = false;
        carrierMissionTransitionThisTick = false;
        if (pluginLcdHeartbeatAgeTicks < int.MaxValue - UpdateTickDelta())
            pluginLcdHeartbeatAgeTicks += UpdateTickDelta();
        UpdateRuntimeMetrics();
        LogPreviousCarrierSpikeTrace(carrierRuntimeWorkMask);
        carrierRuntimeWorkMask = 0;
        BeginRuntimeProfile();
        if (runtime % 3600 == 0)
            LogPreviousTickTrace();
        carrierRuntimeWorkMask |= 1;
        long runtimeDetail = BeginRuntimeDetail();
        RefreshTickPose();
        EndRuntimeDetail(0, runtimeDetail);
        carrierRuntimeWorkMask |= 4;
        runtimeDetail = BeginRuntimeDetail();

        EndRuntimeDetail(3, runtimeDetail);
        MinerSlot miner = ActiveMiner();

        MarkRuntimeProfileSection(0);
        if (_carrierFullSaveRequested && !_carrierSavePending)
        {
            runtimeDetail = BeginRuntimeDetail();
            RequestCarrierSave(true);
            EndRuntimeDetail(6, runtimeDetail);
        }
        else
        {
            if (_carrierSavePending) carrierRuntimeWorkMask |= 8;
            runtimeDetail = BeginRuntimeDetail();
            PumpCarrierSaveWork();
            EndRuntimeDetail(7, runtimeDetail);
        }
        if (progressSaveTicks > 0)
            progressSaveTicks--;
        else
        {
            progressSaveTicks = progressSaveIntervalTicks - 1;
            runtimeDetail = BeginRuntimeDetail();
            if (HasVolatileProgressState() && HasCarrierProgressStateChanged())
                MarkProgressStateDirty();
            RequestCarrierSave(false);
            EndRuntimeDetail(8, runtimeDetail);
        }

        MarkRuntimeProfileSection(1);
        MarkRuntimeProfileSection(2);
        if (emma3BridgeStatusTicks > 0)
            emma3BridgeStatusTicks--;
        else
        {
            emma3BridgeStatusTicks = emma3BridgeStatusIntervalTicks - 1;
            runtimeDetail = BeginRuntimeDetail();
            UpdateEmma3BridgeStatus();
            EndRuntimeDetail(13, runtimeDetail);
        }

        runtimeDetail = BeginRuntimeDetail();
        UpdateCommanderPilotOperation();
        EndRuntimeDetail(18, runtimeDetail);
        if (carrierUnloadRequest != null) carrierRuntimeWorkMask |= 64;
        runtimeDetail = BeginRuntimeDetail();
        UpdateCarrierUnloading();
        EndRuntimeDetail(20, runtimeDetail);
        if (reportRefreshTicks <= 0) carrierRuntimeWorkMask |= 128;
        runtimeDetail = BeginRuntimeDetail();
        UpdateMiningReports();
        EndRuntimeDetail(21, runtimeDetail);
        MarkRuntimeProfileSection(3);

        runtimeDetail = BeginRuntimeDetail();
        UpdateMinerRecallRequestTimeout();
        EndRuntimeDetail(24, runtimeDetail);
        if (miner.RecallFailedTicks > 0)
            miner.RecallFailedTicks--;
        // Rendering belongs to Carrier LCD. Preserve Commander trace counters and slots
        // without dispatching its inert renderer or comparing its constant fingerprint.
        runtimeDetail = BeginRuntimeDetail();
        EndRuntimeDetail(25, runtimeDetail);
        lcdRefreshTicks = lcdRefreshIntervalTicks - 1;
        carrierRuntimeWorkMask |= 256;
        runtimeDetail = BeginRuntimeDetail();
        EndRuntimeDetail(26, runtimeDetail);

        MarkRuntimeProfileSection(4);
        runtimeDetail = BeginRuntimeDetail();
        PublishPluginLcdPayload();
        EndRuntimeDetail(27, runtimeDetail);
        runtimeDetail = BeginRuntimeDetail();
        UpdateScriptLogFlush();
        EndRuntimeDetail(28, runtimeDetail);
        EchoCommandFeedback();
        runtime++;
    }
    else
    {
        BeginRuntimeProfile();
        RefreshTickPose();
        RunCommandWithFeedback(argument);
        MarkRuntimeProfileSection(3);
        RequestCarrierSave(true);
        MarkRuntimeProfileSection(1);
        MarkRuntimeProfileSection(4);
    }
}

void LegacyCommanderCommand(string command)
{
    if (string.IsNullOrWhiteSpace(command))
        return;
    var trimmed = command.Trim();
    if (HomeConsoleCommand(trimmed)) return;
    var lower = trimmed.ToLowerInvariant();
    if (lower.StartsWith("pluginunloadreport|", StringComparison.Ordinal))
    {
        HandlePluginUnloadReport(trimmed);
        return;
    }
    if (lower == "report reset")
    {
        ResetMiningReports();
        ScriptLog("Reports reset.");
        return;
    }
    if (TryHandleCarrierLcdCommand(trimmed))
        return;
    if (lower.StartsWith("nav;", StringComparison.Ordinal)) { SubmitRawNavigation(trimmed.Substring(4).Trim(), false); return; }
    if (lower.StartsWith("cruise;", StringComparison.Ordinal)) { SubmitRawNavigation(trimmed.Substring(7).Trim(), true); return; }
    if (lower.StartsWith("toff ", StringComparison.Ordinal))
    {
        Vector3D off;
        if (TryParseVector3(trimmed.Substring(5).Trim(), out off))
        {
            TOFFR = off.X;
            TOFFU = off.Y;
            TOFFF = off.Z;
            ScriptLog("TOFF: " + V3ToString(off));
        }
        else
            ScriptLog("Use TOFF r,u,f.");
        return;
    }

    if (TryHandleOreNameStateCommand(trimmed))
        return;
    switch (lower)
    {
        case "recall miner":
        case "recallminer":
            StartMinerRecall();
            break;
        case "pause":
            fullAutoEnableStationaryTicks = 0;
            RequestFleetControl("pause");
            pauseResumeAutopilot = autopilotEnabled;
            scriptPaused = true;
            Runtime.UpdateFrequency = UpdateFrequency.Update1;
            ResetMovement();
            autopilotEnabled = false;
            ScriptLog("Commander paused. Check Status for fleet confirmation.");
            break;
        case "resume":
        case "start":
            autopilotEnabled = scriptPaused ? pauseResumeAutopilot : hasTarget;
            scriptPaused = false;
            Runtime.UpdateFrequency = tickSpeed;
            pauseResumeAutopilot = false;
            ScriptLog("Commander resumed. Pilot and Fleet confirmation pending.");
            break;
        case "stop":
        case "clear":
        case "reset":
            CancelCarrierUnloading();
            if (lower == "reset") ResetMiningReports();
            StopParkedReportClock();
            reportApproachSeconds = 0;
            finishAndHold = false;
            scriptPaused = true;
            pauseResumeAutopilot = false;
            Runtime.UpdateFrequency = tickSpeed;
            autopilotEnabled = false;
            hasTarget = false;
            targetPosition = Vector3D.Zero;
            desiredForward = Vector3D.Zero;
            desiredUp = Vector3D.Zero;
            carrierAutopilotMode = CarrierAutopilotMode.Precision;
            ResetMinerPathCompleteState();
            ResetMinerRecallState();
            mineStationaryTicks = 0;
            fullAutoEnabled = false;
            fullAutoEnableStationaryTicks = 0;
            pathMode = false;
            pathPaused = false;
            pathRecords.Clear();
            pathIndex = 0;
            cockpitAbortPaused = cockpitAbortResumeAutopilot = false;
            CancelPendingUiInput();
            QueueCarrierControl("stop");
            RequestFleetControl("stop");

            ScriptLog("Commander stopped. Waiting for Pilot and Fleet confirmation.");
            break;
        case "dumpgps":
            DumpCurrentGpsToCustomData();
            break;
        case "pathstart":
            StartPathFromTimer();
            break;
        case "pathstop":
            StopPathExecution();
            ScriptLog("Path mode stopped.");
            break;
        case "toffreset":
            TOFFR = 0;
            TOFFU = 0;
            TOFFF = 0;
            ScriptLog("TOFF: 0.");
            break;
        case "setallopen":
            RequestEmma3Reset();
            break;
        case "fullauto":
            SetFullAutoEnabledFromUi(true);
            break;
        case "fullautostop":
            SetFullAutoEnabledFromUi(false);
            break;
        case "removeminerdimensions":
        case "remove miner dimensions":
            RemoveMinerDimensions();
            break;
        case "hangarcycle":
            StartManualHangarCycle();
            break;
        case "hangarstore":
        case "hangar store":
            StartManualHangarStore();
            break;
        case "hangardeploy":
        case "hangar deploy":
            StartManualHangarDeploy();
            break;
        case "pluginabort":
            {
                MyIni pluginAbortIni;
                var reason = TryReadEmma3Bridge(out pluginAbortIni) ? pluginAbortIni.Get("EMMA3", "message").ToString() : "";
                AbortEmma3Mission(string.IsNullOrWhiteSpace(reason) ? "Planner aborted." : reason);
                break;
            }

        case "plugincockpitabort":
            if (!cockpitAbortPaused)
            {
                cockpitAbortResumeAutopilot = autopilotEnabled;
                cockpitAbortPaused = true;
                autopilotEnabled = false;
                ResetMovement();
                ScriptLog("Cockpit lost.");
            }

            break;
        case "plugincontinue":
            if (cockpitAbortPaused)
            {
                cockpitAbortPaused = false;
                if (!scriptPaused && cockpitAbortResumeAutopilot && hasTarget)
                    autopilotEnabled = true;
                cockpitAbortResumeAutopilot = false;
                SaveState();
                ScriptLog("Mission resumed.");
            }

            break;
        default:
            if (captureCommandFeedback) CommandFeedback("Unknown Carrier Commander command. Run Help.");
            break;
    }
}
