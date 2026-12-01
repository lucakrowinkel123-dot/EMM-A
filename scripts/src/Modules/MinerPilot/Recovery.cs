void LoadState()
{
    MyIni ini;
    if (!ReadStateIni(out ini)) { moduleRecoveryBlocked = !string.IsNullOrWhiteSpace(Storage); return; }
    LoadFullProgressVectorBaseline(ini);
    _hasProgressState = ReadProgressState();
    if (!RestoreModuleCheckpoint(ini)) { moduleRecoveryBlocked = !modulePairChanged && !moduleVersionChanged; return; }
    LoadOwnedScalarFields(ini);
    carrierConnectorPos = carrierConnectorForward = carrierConnectorUp = Vector3D.Zero;
    carrierPoseAgeSeconds = 9999;
    RecoverPathRecordsAfterLoad(); RecoverAreaLanesAfterLoad();
    RecoverDockPoseAfterLoad(); RecoverDerivedRoutesAfterLoad(); RecoverPathFacingAfterLoad();
    if (leaseExitIndex >= 0 && (leaseExitMission != activeMissionId || !ReadFleetLeaseExit(leaseExitIndex))) leaseExitIndex = -1;
    if (autoServiceState == AutoServiceState.WaitingService || autoServiceState == AutoServiceState.Undocking
        || autoServiceState == AutoServiceState.ReturningToWork) pathPaused = true;
    if (!undockClear && autoServiceState == AutoServiceState.ReturningToWork)
        FailDockingMotion("DockPose2 departure not confirmed.");
    // Readiness is a fresh Commander decision after every reload.
    moduleServiceReady = false; oreTransferSucceeded = false; moduleDeployDecisionReady = false;
    if (hangarState == HangarState.PostDeployCheck) moduleDeployRequest = ++moduleSequence;
    if(modulePathLoadPending && moduleOperation.State=="accepted" && moduleOperation.Verb=="path") {
        MyIni accepted=new MyIni();if(accepted.TryParse(moduleOperation.Payload))StartPathFromTimer(accepted.Get("Job","mission").ToString(""));
        else moduleRecoveryBlocked=true;
    }
    fullStateDirty = false; progressStateDirty = false;
}

void WriteRoleModuleState(MyIni ini)
{
    WriteFleetBindingState(ini);
    ini.Set("Module", "fleetGrant", fleetPermit.Grant);
    ini.Set("Module", "fleetCompleted", fleetCompletedPlanes);
    ini.Set("Module", "recallPreparing", recallPreparing);
    if (scopedRoute != null)
    {
        ini.Set("Module", "scopedReturn", scopedMission + "|" + scopedHoldIndex + "|" + scopedNext + "|" + scopedWire);
    }
    ini.Set("Module", "leaseCleared", leaseClearedPlane);
    ini.Set("Module", "leaseExitIndex", leaseExitIndex);
    ini.Set("Module", "leaseExitMission", leaseExitMission);
    ini.Set("Module", "fleetLocalExit", fleetLocalExit);
    ini.Set("Module", "planeServicePending", fleetPlaneServicePending);
    ini.Set("Module","lastStop",moduleLastStop);
    ini.Set("Module","pathLoadPending",modulePathLoadPending);
    ini.Set("Module", "route", moduleRoutePayload);
    ini.Set("Module", "dockGeneration", moduleDockGeneration);
    ini.Set("Module", "dockOther", moduleDockOther);
    ini.Set("Module", "wasDocked", moduleWasDocked);
    ini.Set("Module", "unloadRequest", moduleUnloadRequest);
    ini.Set("Module", "deployRequest", moduleDeployRequest);
    ini.Set("Module", "lastControl", moduleLastControl);
    ini.Set("Module", "controlReply", moduleControlReply);
    ini.Set("Module", "pathComplete", modulePathComplete);
}
void ReadRoleModuleState(MyIni ini)
{
    ReadFleetBindingState(ini);
    if (!fleetPermit.Load(ini.Get("Module", "fleetGrant").ToInt64(0))) moduleRecoveryBlocked = true;
    fleetCompletedPlanes = ini.Get("Module", "fleetCompleted").ToInt32(0);
    string savedScope = ini.Get("Module", "scopedReturn").ToString("");
    if (savedScope.Length > 0)
    {
        string[] fields = savedScope.Split('|'); int next;
        if (fields.Length != 4 || !int.TryParse(fields[2], out next) || !ReadScopedRoute(fields[0], fields[1], fields[3], next))
            moduleRecoveryBlocked = true;
    }
    leaseClearedPlane = ini.Get("Module", "leaseCleared").ToInt32(0);
    leaseExitIndex = ini.Get("Module", "leaseExitIndex").ToInt32(-1);
    leaseExitMission = ini.Get("Module", "leaseExitMission").ToString("");
    fleetLocalExit = ini.Get("Module", "fleetLocalExit").ToBoolean(false);
    fleetPlaneServicePending = ini.Get("Module", "planeServicePending").ToBoolean(false);
    moduleLastStop=ini.Get("Module","lastStop").ToString("");
    modulePathLoadPending=ini.Get("Module","pathLoadPending").ToBoolean(false);
    moduleRoutePayload = ini.Get("Module", "route").ToString("");
    moduleDockGeneration = ini.Get("Module", "dockGeneration").ToInt64(0);
    moduleDockOther = ini.Get("Module", "dockOther").ToInt64(0);
    moduleWasDocked = ini.Get("Module", "wasDocked").ToBoolean(false);
    moduleUnloadRequest = ini.Get("Module", "unloadRequest").ToInt64(0);
    moduleDeployRequest = ini.Get("Module", "deployRequest").ToInt64(0);
    moduleLastControl = ini.Get("Module", "lastControl").ToString("");
    moduleControlReply = ini.Get("Module", "controlReply").ToString("");
    modulePathComplete = ini.Get("Module", "pathComplete").ToBoolean(false);
}
