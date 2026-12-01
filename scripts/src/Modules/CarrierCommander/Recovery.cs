MyIni legacyFleetCheckpoint;
void LoadState()
{
    MyIni ini;
    if (!ReadStateIni(out ini)) return;
    LoadCarrierProgressVectorBaseline(ini);
    _hasProgressState = ReadProgressState();
    RestoreModuleCheckpoint(ini);
    MyIni moduleSource = _hasProgressState && _progressIni.ContainsKey("Module", "role") ? _progressIni : ini;
    if (!moduleRestored && !modulePairChanged && !moduleVersionChanged && moduleSource.Get("Module", "version").ToString("") == moduleProtocol)
    {
        ReadRoleModuleState(moduleSource); legacyFleetCheckpoint = moduleSource;
        fleetRecoveryError = "Carrier checkpoint journal is invalid; fleet authority retained for inspection";
    }
    if (modulePairChanged)
    {
        // Only behavior settings cross a rename. Never replay the previous pair's jobs.
        MyIni settings = new MyIni();
        foreach (int index in new int[] {20,21,22,23,24,25,26,27,28,29,30,48,49,50,51,52,53,94})
        {
            var key = _carrierSaveKeys[index];
            settings.Set(StateIniSection, key, StateString(ini, key, ""));
        }
        ini = settings; _hasProgressState = false;
        ScriptLog("Names changed. AM stopped.");
    }
    LoadOwnedScalarFields(ini);
    LoadMiningReports(ini);
    if (!moduleRestored)
    {
        fullAutoEnabled = false;
        fullAutoEnableStationaryTicks = 0;
        emma3MissionState = Emma3MissionState.None;
        manualHangarCycleState = ManualHangarCycleState.None;
        ActiveMiner().HangarManagerPending = HangarManagerPendingCommand.None;
        ScriptLog("Upgrade. AM off.");
    }
    RecoverEmma3CarrierRouteAfterLoad();
    progressStateDirty = false;
}

void WriteRoleModuleState(MyIni ini)
{
    ini.Set("Module", "fullResetApplied", fullResetApplied);
    ini.Set("Module", "haul", carrierHaulingCheckpoint);
    ini.Set("Module", "minerUseCount", minerUseCount);
    ini.Set("Module", "fleetSeed", fleetSeed);
    ini.Set("Module", "fleetHandoff", fleetHandoffComplete);
    ini.Set("Module", "fleetControl", fleetPendingCommand);
    ini.Set("Module", "fleetControlId", fleetPendingCommandId);
    ini.Set("Module", "fleetConsoleNotice", fleetConsoleRequestNotice);
    ini.Set("Module", "fleetUiReceipt", fleetUiReceiptId);
    ini.Set("Module", "fleetFlightMission", fleetFlightMission);
    ini.Set("Module", "fleetFlightResult", fleetFlightResult);
    ini.Set("Module", "pendingControl", pilotControlPending);
    ini.Set("Module","closedUnload",closedUnloadPrefix);
    ini.Set("Module","uiPendingId",uiPendingId);ini.Set("Module","uiPendingInput",uiPendingInput);
    ini.Set("Module","uiDirectReceipt",uiDirectReceipt);
    ini.Set("Module","uiGeneration",uiGeneration);
}

void ReadRoleModuleState(MyIni ini)
{
    fullResetApplied = ini.Get("Module", "fullResetApplied").ToInt32(0);
    carrierHaulingCheckpoint = ini.Get("Module", "haul").ToString("");
    minerUseCount = 1;
    fleetSeed = ini.Get("Module", "fleetSeed").ToString("");
    fleetHandoffComplete = ini.Get("Module", "fleetHandoff").ToBoolean(false);
    if (fleetSeed.Length == 0) legacyFleetCheckpoint = ini;
    fleetPendingCommand = ini.Get("Module", "fleetControl").ToString("");
    fleetPendingCommandId = ini.Get("Module", "fleetControlId").ToString("");
    fleetConsoleRequestNotice = ini.Get("Module", "fleetConsoleNotice").ToString();
    fleetUiReceiptId = ini.Get("Module", "fleetUiReceipt").ToString();
    if (fleetPendingCommandId.Length > 0 && fleetConsoleRequestNotice.Length > 0) CommandFeedback(fleetConsoleRequestNotice);
    fleetFlightMission = ini.Get("Module", "fleetFlightMission").ToString("");
    fleetFlightResult = ini.Get("Module", "fleetFlightResult").ToString("");
    if (fleetFlightMission.Length == 0 && moduleOperation.Verb == "route")
    {
        var existingRoute = new MyIni();
        if (existingRoute.TryParse(moduleOperation.Payload))
        {
            fleetFlightMission = existingRoute.Get("EMMA3", "missionId").ToString("");
            fleetFlightResult = moduleOperation.Result;
        }
    }
    uiPendingId=ini.Get("Module","uiPendingId").ToString("");uiPendingInput=ini.Get("Module","uiPendingInput").ToString("");
    uiDirectReceipt=ini.Get("Module","uiDirectReceipt").ToString("");
    uiGeneration=ini.Get("Module","uiGeneration").ToString("");
    pilotControlPending = ini.Get("Module", "pendingControl").ToString("");
    closedUnloadPrefix=ini.Get("Module","closedUnload").ToString("");
}
