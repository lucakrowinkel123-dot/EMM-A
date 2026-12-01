readonly string[] uiSnapshotKeys = "maxSpeed|arrivalTolerance|orientationToleranceDeg|emma3SearchRadius|emma3ParkingHeight|emma3PlaneClearance|emma3TravelClearance|emma3Visualization|emma3AllowMovement|emma3ScriptLogging|emma3AllowSeatExitDuringMining|emma3IceReserveEnabled|emma3IceReserveMillionLiters|emma3PluginOreTransfer|emma3PluginPowerTransitions|emma3PluginRemoteLink|emma3PluginLcdOutput|emma3ItemsMode|emma3EnabledItems|itemsMenuError|emma3ProductionStatus|minerStandardDepth|minerLaneWidth|minerLaneHeight|minerForwardSpeed|minerReturnSpeed|minerAutoServiceEnabled|minerAutoServiceCargoPercent|minerAutoServiceHydrogenPercent|minerStopAtOnePercentFuel|minerRouteStartExtra|minerMergeAssistedDocking|minerHangarEnabled|shortRangeDistanceMeters|cruiseOffsetMeters|thrustLimitKn|thrustUsePercent|accelerationLimit|turnTestEnabled|measuredFlipSeconds|measuredFlipMass|pluginLcdHeartbeatAgeTicks|pluginLcdReady|lcdRefreshIntervalTicks|fullAutoEnabled|emma3MissionState|manualHangarCycleState|emma3ActiveEntityId|emma3PluginState|emma3PluginMessage|emma3ContinueAvailable|emma3CompletedCount|emma3CarrierRouteIndex|fullAutoEnableStationaryTicks|reportAsteroid|reportCompleted|reportVisible|finishAndHold|timerPersistenceEnabled|fleetCount|mission|routeCount|asteroidReport|miningTotals|minerUseCount|hold|asteroidsScanned|surveyPulse|thrustBackwardKn|asteroidOres|completionRecorded".Split('|');
void WriteUiSnapshot(MyIni ini) {
    ini.Set("Ui", "generation", uiGeneration);
    object[] values = {
        maxSpeed,
        arrivalTolerance,
        orientationToleranceDeg,
        emma3SearchRadius,
        emma3ParkingHeight,
        emma3PlaneClearance,
        emma3TravelClearance,
        emma3Visualization,
        emma3AllowMovement,
        emma3ScriptLogging,
        emma3AllowSeatExitDuringMining,
        emma3IceReserveEnabled,
        emma3IceReserveMillionLiters,
        emma3PluginOreTransfer,
        emma3PluginPowerTransitions,
        emma3PluginRemoteLink,
        emma3PluginLcdOutput,
        emma3ItemsMode,
        emma3EnabledItems,
        itemsMenuError,
        emma3ProductionStatus,
        minerStandardDepth,
        minerLaneWidth,
        minerLaneHeight,
        minerForwardSpeed,
        minerReturnSpeed,
        minerAutoServiceEnabled,
        minerAutoServiceCargoPercent,
        minerAutoServiceHydrogenPercent,
        minerStopAtOnePercentFuel,
        minerRouteStartExtra,
        minerMergeAssistedDocking,
        minerHangarEnabled,
        shortRangeDistanceMeters,
        cruiseOffsetMeters,
        thrustLimitKn,
        thrustUsePercent,
        accelerationLimit,
        turnTestEnabled,
        measuredFlipSeconds,
        measuredFlipMass,
        pluginLcdHeartbeatAgeTicks,
        pluginLcdReady,
        lcdRefreshIntervalTicks,
        fullAutoEnabled,
        (int)emma3MissionState,
        (int)manualHangarCycleState,
        emma3ActiveEntityId,
        emma3PluginState,
        emma3PluginMessage,
        emma3ContinueAvailable,
        emma3CompletedCount,
        emma3CarrierRouteIndex,
        fullAutoEnableStationaryTicks,
        reportAsteroid,
        reportCompleted,
        reportVisible,
        finishAndHold,
        timerPersistenceEnabled,
        fleetRegistered,
        emma3MissionId,
        pilotRouteCount,
        asteroidReport.Encode(),
        miningTotals.Encode(),
        minerUseCount,
        fleetRecoveryError,
        _bridgeStatusIni.Get("EMMA3","asteroidsScanned").ToInt32(-1),
        _bridgeStatusIni.Get("EMMA3","surveyPulse").ToInt32(0),
        thrustBackwardKn,
        emma3ActiveEntityId != 0 && _bridgeStatusIni.Get("EMMA3","asteroidEntityId").ToInt64() == emma3ActiveEntityId ?
            _bridgeStatusIni.Get("EMMA3","asteroidOres").ToString("") : "",
        emma3MissionState == Emma3MissionState.WaitingCompletionAck && emma3CompletionSequence > 0 && _bridgeStatusIni.Get("EMMA3","completionAck").ToInt32() >= emma3CompletionSequence
    };
    for(int i=0;i<values.Length;i++) ini.Set("Ui",uiSnapshotKeys[i],values[i] is double ? NumberR((double)values[i]) : Convert.ToString(values[i],System.Globalization.CultureInfo.InvariantCulture));
var keys = new List<MyIniKey>();
fleetProjection.GetKeys(keys);
foreach (var key in keys)
    if (key.Section.StartsWith("UiFleet", StringComparison.Ordinal)) ini.Set(key, fleetProjection.Get(key).ToString());
}
void ApplyUiEdits(MyIni ini) {
maxSpeed=ReadUiNumber(ini,"maxSpeed",maxSpeed);
arrivalTolerance=ReadUiNumber(ini,"arrivalTolerance",arrivalTolerance);
orientationToleranceDeg=ReadUiNumber(ini,"orientationToleranceDeg",orientationToleranceDeg);
emma3SearchRadius=ReadUiNumber(ini,"emma3SearchRadius",emma3SearchRadius);
emma3ParkingHeight=MathHelper.Clamp(ReadUiNumber(ini,"emma3ParkingHeight",emma3ParkingHeight),25,5000);
emma3PlaneClearance=MathHelper.Clamp(ReadUiNumber(ini,"emma3PlaneClearance",emma3PlaneClearance),25,100);
emma3TravelClearance=MathHelper.Clamp(ReadUiNumber(ini,"emma3TravelClearance",emma3TravelClearance),10,1000);
emma3Visualization=ReadUiFlag(ini,"emma3Visualization",emma3Visualization);
emma3AllowMovement=ReadUiFlag(ini,"emma3AllowMovement",emma3AllowMovement);
emma3ScriptLogging=ReadUiFlag(ini,"emma3ScriptLogging",emma3ScriptLogging);
emma3AllowSeatExitDuringMining=ReadUiFlag(ini,"emma3AllowSeatExitDuringMining",emma3AllowSeatExitDuringMining);
emma3IceReserveEnabled=ReadUiFlag(ini,"emma3IceReserveEnabled",emma3IceReserveEnabled);
emma3IceReserveMillionLiters=ReadUiNumber(ini,"emma3IceReserveMillionLiters",emma3IceReserveMillionLiters);
emma3PluginOreTransfer=ReadUiFlag(ini,"emma3PluginOreTransfer",emma3PluginOreTransfer);
emma3PluginPowerTransitions=ReadUiFlag(ini,"emma3PluginPowerTransitions",emma3PluginPowerTransitions);
emma3PluginRemoteLink=ReadUiFlag(ini,"emma3PluginRemoteLink",emma3PluginRemoteLink);
emma3PluginLcdOutput=ReadUiFlag(ini,"emma3PluginLcdOutput",emma3PluginLcdOutput);
emma3ItemsMode=ReadUiFlag(ini,"emma3ItemsMode",emma3ItemsMode);
emma3EnabledItems=ReadUiText(ini,"emma3EnabledItems",emma3EnabledItems);
minerStandardDepth=ReadUiNumber(ini,"minerStandardDepth",minerStandardDepth);
minerLaneWidth=ReadUiNumber(ini,"minerLaneWidth",minerLaneWidth);
minerLaneHeight=ReadUiNumber(ini,"minerLaneHeight",minerLaneHeight);
minerForwardSpeed=ReadUiNumber(ini,"minerForwardSpeed",minerForwardSpeed);
minerReturnSpeed=ReadUiNumber(ini,"minerReturnSpeed",minerReturnSpeed);
minerAutoServiceEnabled=ReadUiFlag(ini,"minerAutoServiceEnabled",minerAutoServiceEnabled);
minerAutoServiceCargoPercent=ReadUiNumber(ini,"minerAutoServiceCargoPercent",minerAutoServiceCargoPercent);
minerAutoServiceHydrogenPercent=ReadUiNumber(ini,"minerAutoServiceHydrogenPercent",minerAutoServiceHydrogenPercent);
minerStopAtOnePercentFuel=ReadUiFlag(ini,"minerStopAtOnePercentFuel",minerStopAtOnePercentFuel);
minerRouteStartExtra=ReadUiNumber(ini,"minerRouteStartExtra",minerRouteStartExtra);
minerMergeAssistedDocking=ReadUiFlag(ini,"minerMergeAssistedDocking",minerMergeAssistedDocking);
minerHangarEnabled=ReadUiFlag(ini,"minerHangarEnabled",minerHangarEnabled);
shortRangeDistanceMeters=ReadUiNumber(ini,"shortRangeDistanceMeters",shortRangeDistanceMeters);
cruiseOffsetMeters=ReadUiNumber(ini,"cruiseOffsetMeters",cruiseOffsetMeters);
thrustBackwardKn=Math.Max(1,ReadUiNumber(ini,"thrustBackwardKn",thrustBackwardKn));
thrustLimitKn=ReadUiNumber(ini,"thrustLimitKn",thrustLimitKn);
thrustUsePercent=ReadUiNumber(ini,"thrustUsePercent",thrustUsePercent);
accelerationLimit=ReadUiNumber(ini,"accelerationLimit",accelerationLimit);
turnTestEnabled=ReadUiFlag(ini,"turnTestEnabled",turnTestEnabled);
lcdRefreshIntervalTicks=ini.Get("UiEdit","lcdRefreshIntervalTicks").ToInt32(lcdRefreshIntervalTicks);
bool requestedFinish = ReadUiFlag(ini,"finishAndHold",finishAndHold);
if (requestedFinish != finishAndHold) RequestFleetControl(requestedFinish ? "finish:1" : "finish:0");
minerUseCount=1;
SetTimerPersistence(ReadUiFlag(ini,"timerPersistenceEnabled",timerPersistenceEnabled));
}

double ReadUiNumber(MyIni ini,string key,double fallback) { return ini.Get("UiEdit",key).ToDouble(fallback); }

bool ReadUiFlag(MyIni ini,string key,bool fallback) { return ini.Get("UiEdit",key).ToBoolean(fallback); }

string ReadUiText(MyIni ini,string key,string fallback) { return ini.Get("UiEdit",key).ToString(fallback); }
