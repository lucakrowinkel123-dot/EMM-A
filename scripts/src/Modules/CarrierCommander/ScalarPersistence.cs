// Generated prototype: stable legacy indexes; retain original bounded save engine.
readonly string[] _carrierSaveKeys = "|scriptPaused||cockpitAbortPaused|cockpitAbortResumeAutopilot||||||||||||||||maxSpeed|orientationToleranceDeg|arrivalTolerance|shortRangeDistanceMeters|cruiseOffsetMeters|thrustLimitKn|thrustUsePercent|caThrustStepIndex|accelerationLimit|turnTestEnabled|lcdRefreshIntervalTicks|||||||||||||||mineRecallFailedTicks|mineStationaryTicks|fullAutoEnabled|emma3IceReserveEnabled|emma3IceReserveMillionLiters|emma3ItemsMode|emma3EnabledItems|emma3AllowSeatExitDuringMining|emma3WaitForSeatBeforeNextPlan|fullAutoEnableStationaryTicks|emma3MissionState|emma3RequestSequence|emma3ResetSequence|emma3CompletionSequence|emma3ActiveEntityId|emma3MissionId|||||||||||||||reportMission|reportAsteroid|reportCompleted|reportVisible|reportFrozen|finishAndHold|asteroidReport|miningTotals|reportApproachSeconds|reportPark|reportHasBox|reportBoxMin|reportBoxMax|reportTimingVersion|reportParked|reportCompletionCounted||||thrustBackwardKn".Split('|');
bool OwnsSaveIndex(int index) { return index >= 0 && index < _carrierSaveKeys.Length && _carrierSaveKeys[index].Length > 0; }
void CaptureCarrierSaveSnapshot(bool full = true) {
CaptureModuleState();
MinerSlot miner=ActiveMiner();
CaptureCarrierSave(47, fullAutoEnabled ? "1" : "0");
CaptureCarrierSave(52, emma3AllowSeatExitDuringMining ? "1" : "0");
CaptureCarrierSave(53, emma3WaitForSeatBeforeNextPlan ? "1" : "0");
CaptureCarrierSave(55, (int)emma3MissionState);
CaptureCarrierSave(56, emma3RequestSequence);
CaptureCarrierSave(57, emma3ResetSequence);
CaptureCarrierSave(58, emma3CompletionSequence);
CaptureCarrierSave(59, emma3ActiveEntityId);
CaptureCarrierSave(60, emma3MissionId);
CaptureCarrierSave(75, reportMission);
CaptureCarrierSave(76, reportAsteroid);
CaptureCarrierSave(77, reportCompleted);
CaptureCarrierSave(78, reportVisible);
CaptureCarrierSave(79, reportFrozen);
CaptureCarrierSave(80, finishAndHold);
CaptureCarrierSave(81, asteroidReport.CaptureSnapshot());
CaptureCarrierSave(82, miningTotals.CaptureSnapshot());
CaptureCarrierSave(83, reportApproachSeconds, 8);
CaptureCarrierSave(84, reportPark, false);
CaptureCarrierSave(85, reportHasBox);
CaptureCarrierSave(86, reportBoxMin, false);
CaptureCarrierSave(87, reportBoxMax, false);
CaptureCarrierSave(88, 2);
CaptureCarrierSave(89, reportParked);
CaptureCarrierSave(90, reportCompletionCounted);
if (!full) return;
CaptureCarrierSave(1, scriptPaused ? "1" : "0");
CaptureCarrierSave(3, cockpitAbortPaused ? "1" : "0");
CaptureCarrierSave(4, cockpitAbortResumeAutopilot ? "1" : "0");
CaptureCarrierSave(20, maxSpeed, 1);
CaptureCarrierSave(21, orientationToleranceDeg, 1);
CaptureCarrierSave(22, arrivalTolerance, 1);
CaptureCarrierSave(23, shortRangeDistanceMeters, 1);
CaptureCarrierSave(24, cruiseOffsetMeters, 1);
CaptureCarrierSave(25, thrustLimitKn, 1);
CaptureCarrierSave(94, thrustBackwardKn, 1);
CaptureCarrierSave(26, thrustUsePercent, 1);
CaptureCarrierSave(27, caThrustStepIndex);
CaptureCarrierSave(28, accelerationLimit, 1);
CaptureCarrierSave(29, turnTestEnabled ? "1" : "0");
CaptureCarrierSave(30, lcdRefreshIntervalTicks);
CaptureCarrierSave(45, miner.RecallFailedTicks);
CaptureCarrierSave(46, mineStationaryTicks);
CaptureCarrierSave(48, emma3IceReserveEnabled);
CaptureCarrierSave(49, emma3IceReserveMillionLiters, 8);
CaptureCarrierSave(50, emma3ItemsMode);
CaptureCarrierSave(51, emma3EnabledItems);
CaptureCarrierSave(54, fullAutoEnableStationaryTicks);
}
void PumpCarrierSaveWork(bool force = false)
{
    if (!_carrierSavePending || (!force && (runtime == _carrierSaveLastWorkTick)))
        return;
    if (!force && (carrierPlanLoadJob != null))
        return;
    if (!force && ((_carrierSaveStage == 2 || _carrierSaveStage == 3 || _carrierSaveStage == 5 || _carrierSaveStage == 6) && !TryClaimCarrierHeavyWork()))
        return;
    _carrierSaveLastWorkTick = runtime;
    long started = StartUnloadSaveStep(_carrierSaveRevision);
    try
    {
        var section = _carrierSaveFull ? StateIniSection : ProgressIniSection;
        if (_carrierSaveStage == 0)
        {
            _carrierPendingSaveIni.Clear();
            _carrierPendingRouteIni.Clear();
            _carrierPendingReportsIni.Clear();
            if (_carrierSaveFull)
            {
                // Only full snapshots touch the timer. Keep unrelated user sections.
                if (!string.IsNullOrWhiteSpace(_internalCore))
                {
                    MyIniParseResult result;
                    if (!_carrierPendingSaveIni.TryParse(_internalCore, out result))
                        _carrierPendingSaveIni.Clear();
                }

                _carrierPendingSaveIni.GetKeys(StateIniSection, _carrierPreviousSaveKeys);
                _carrierSaveClearIndex = 0;
            }

            _carrierSaveStage = _carrierSaveFull && _carrierPreviousSaveKeys.Count > 0 ? 4 : 1;
            return;
        }

        if (_carrierSaveStage == 4)
        {
            // Game MyIni.DeleteSection matches item NAME rather than section when
            // deleting keys. Explicit section keys avoid that bug and bound cleanup.
            int end = Math.Min(_carrierPreviousSaveKeys.Count, _carrierSaveClearIndex + carrierSaveFieldsPerTick);
            while (_carrierSaveClearIndex < end)
                _carrierPendingSaveIni.Delete(_carrierPreviousSaveKeys[_carrierSaveClearIndex++]);
            if (_carrierSaveClearIndex == _carrierPreviousSaveKeys.Count)
                _carrierSaveStage = 1;
            return;
        }

        if (_carrierSaveStage == 1)
        {
            int count = _carrierSaveFull ? _carrierSaveKeys.Length : _carrierProgressSaveIndexes.Length;
            int start = _carrierSaveIndex;
            int end = Math.Min(count, start + carrierSaveFieldsPerTick);
            while (_carrierSaveIndex < end)
            {
                int index = _carrierSaveFull ? _carrierSaveIndex : _carrierProgressSaveIndexes[_carrierSaveIndex];
                // Each report receives a separate work invocation, so its ore batch
                // is not piled on top of seven other formatted fields.
                if (_carrierSaveValues[index].Kind == 6 && _carrierSaveIndex != start)
                    return;
                if (!SetPendingCarrierSaveField(index))
                    return;
                _carrierSaveIndex++;
                if (_carrierSaveValues[index].Kind == 6)
                    return;
            }

            if (_carrierSaveIndex == count)
                _carrierSaveStage = 2;
            return;
        }

        if (_carrierSaveStage == 2)
        {
            _carrierPendingSaveIni.Set(section, "snapshotGeneration", _carrierSaveGeneration);
            _carrierSaveSerialized = _carrierPendingSaveIni.ToString();
            _carrierSaveStage = _carrierSaveFull ? 5 : 3;
            return;
        }

        if (_carrierSaveStage == 5)
        {
            _carrierPendingRouteIni.Set(section, "snapshotGeneration", _carrierSaveGeneration);
            _carrierRouteSaveSerialized = _carrierPendingRouteIni.ToString();
            _carrierSaveStage = 6;
            return;
        }

        if (_carrierSaveStage == 6)
        {
            _carrierPendingReportsIni.Set(section, "snapshotGeneration", _carrierSaveGeneration);
            _carrierReportsSaveSerialized = _carrierPendingReportsIni.ToString();
            _carrierSaveStage = 3;
            return;
        }

        // Internal publication is the commit. Optional timer mirrors follow on
        // later invocations, so interruption or missing timers cannot lose the save.
        if (_carrierSaveFull)
        {
            if (_carrierSavePublishStage == 0)
            {
                PublishInternalState(_carrierSaveSerialized, _carrierRouteSaveSerialized, _carrierReportsSaveSerialized);
                _carrierStateGeneration = _carrierSaveGeneration;
                for (int i = 0; i < _carrierSaveVectorSlots.Length; i++)
                {
                    int slot = _carrierSaveVectorSlots[i];
                    if (slot < 0)
                        continue;
                    _carrierProgressVectors[slot] = _carrierSaveValues[i].Vector;
                    _carrierProgressVectorValid[slot] = true;
                }

                _hasProgressState = false;
                _progressIni.Clear();
                _carrierSavePublishStage = 1;
                _carrierCommittedRevision = Math.Max(_carrierCommittedRevision, _carrierSaveRevision);
                if (timerPersistenceEnabled)
                    return;
            }

            if (timerPersistenceEnabled)
            {
                IMyTimerBlock timer = FindStateIniTimer();
                if (timer == null || _cachedStateRouteTimer == null || _cachedStateReportsTimer == null)
                {
                    ScriptLog("INI timer mirror unavailable; complete internal checkpoint was saved.");
                }
                else if (_carrierSavePublishStage == 1)
                {
                    _cachedStateRouteTimer.CustomData = _carrierRouteSaveSerialized ?? "";
                    _carrierSavePublishStage = 2;
                    return;
                }
                else if (_carrierSavePublishStage == 2)
                {
                    _cachedStateReportsTimer.CustomData = _carrierReportsSaveSerialized ?? "";
                    _carrierSavePublishStage = 3;
                    return;
                }
                else
                    timer.CustomData = _carrierSaveSerialized;
            }
        }
        else
        {
            if (!PublishInternalProgress(_carrierSaveSerialized))
            {
                CancelCarrierSaveWork();
                return;
            }

            _hasProgressState = true;
        }

        _carrierCommittedRevision = Math.Max(_carrierCommittedRevision, _carrierSaveRevision);
        _carrierSavePending = false;
    }
    finally { FinishUnloadSaveStep(started); }
}
bool SetPendingCarrierSaveField(int index)
{
    if (!OwnsSaveIndex(index))
        return true;
    CarrierSaveValue value = _carrierSaveValues[index];
    int slot = _carrierSaveVectorSlots[index];
    if (!_carrierSaveFull && slot >= 0 && _carrierProgressVectorValid[slot] && value.Vector == _carrierProgressVectors[slot])
        return true;
    string text;
    if (value.Kind == 6)
    {
        if (!value.Report.Prepare(carrierSaveFieldsPerTick))
            return false;
        text = value.Report.Text;
    }
    else
    {
        CarrierSaveValue previous = _carrierFormattedValues[index];
        bool unchanged = _carrierFormattedText[index] != null && previous.Kind == value.Kind && (value.Kind == 0 || value.Kind == 5 ? previous.Integer == value.Integer : value.Kind == 1 || value.Kind == 7 || value.Kind == 8 ? previous.Number == value.Number : value.Kind == 2 || value.Kind == 3 ? previous.Vector == value.Vector : string.Equals(previous.Text, value.Text, StringComparison.Ordinal));
        if (!unchanged)
        {
            _carrierFormattedText[index] = value.Kind == 0 ? value.Integer.ToString(System.Globalization.CultureInfo.InvariantCulture) : value.Kind == 1 ? Number2(value.Number) : value.Kind == 7 ? Number3(value.Number) : value.Kind == 8 ? NumberR(value.Number) : value.Kind == 2 ? V3ToString(value.Vector) : value.Kind == 3 ? DirectionToString(value.Vector) : value.Kind == 4 ? value.Text ?? "" : value.Integer != 0 ? "true" : "false";
            _carrierFormattedValues[index] = value;
        }

        text = _carrierFormattedText[index];
    }

    MyIni destination = _carrierSaveFull ? CarrierFullSaveDestination(index) : _carrierPendingSaveIni;
    destination.Set(_carrierSaveFull ? StateIniSection : ProgressIniSection, _carrierSaveKeys[index], text);
    return true;
}
void SaveState() { CancelCarrierSaveWork(); RequestCarrierSave(true); while(_carrierSavePending) PumpCarrierSaveWork(true); }
void SaveStateProgressOnly() { CancelCarrierSaveWork(); progressStateDirty=true; RequestCarrierSave(false); while(_carrierSavePending) PumpCarrierSaveWork(true); }
bool ReadSavedNumber(MyIni ini, int index, double fallback, out double value)
{
    return TryParseNumber(StateString(ini, _carrierSaveKeys[index], NumberR(fallback)), out value);
}
bool ReadSavedInteger(MyIni ini, int index, int fallback, out int value)
{
    return int.TryParse(StateString(ini, _carrierSaveKeys[index], fallback.ToString()), out value);
}
void LoadOwnedScalarFields(MyIni ini) { int n; double d; Vector3D v; long emma3LoadedEntity; 
scriptPaused = StateBool(ini, _carrierSaveKeys[1], scriptPaused);
cockpitAbortPaused = StateBool(ini, _carrierSaveKeys[3], cockpitAbortPaused);
cockpitAbortResumeAutopilot = StateBool(ini, _carrierSaveKeys[4], cockpitAbortResumeAutopilot);
if (ReadSavedNumber(ini, 20, maxSpeed, out d))
    maxSpeed = MathHelper.Clamp(d, 1, 50000);
if (ReadSavedNumber(ini, 21, orientationToleranceDeg, out d))
    orientationToleranceDeg = d;
if (ReadSavedNumber(ini, 22, arrivalTolerance, out d))
    arrivalTolerance = d;
if (ReadSavedNumber(ini, 23, shortRangeDistanceMeters, out d))
    shortRangeDistanceMeters = Math.Max(100, d);
if (ReadSavedNumber(ini, 24, cruiseOffsetMeters, out d))
    cruiseOffsetMeters = Math.Max(100, d);
if (ReadSavedNumber(ini, 25, thrustLimitKn, out d))
    thrustLimitKn = Math.Max(1, d);
thrustBackwardKn = ReadSavedNumber(ini,94,thrustLimitKn,out d) ? Math.Max(1,d) : thrustLimitKn;
if (ReadSavedNumber(ini, 26, thrustUsePercent, out d))
    thrustUsePercent = MathHelper.Clamp(d, 1, 100);
if (ReadSavedInteger(ini, 27, caThrustStepIndex, out n))
    caThrustStepIndex = Math.Max(0, Math.Min(GetCarrierThrustStepCount() - 1, n));
if (ReadSavedNumber(ini, 28, accelerationLimit, out d))
    accelerationLimit = Math.Max(0.1, d);
turnTestEnabled = StateBool(ini, _carrierSaveKeys[29], turnTestEnabled);
if (ReadSavedInteger(ini, 30, lcdRefreshIntervalTicks, out n))
    lcdRefreshIntervalTicks = Math.Max(lcdRefreshMinTicks, n);
if (ReadSavedInteger(ini, 45, ActiveMiner().RecallFailedTicks, out n))
    ActiveMiner().RecallFailedTicks = Math.Max(0, n);
if (ReadSavedInteger(ini, 46, mineStationaryTicks, out n))
    mineStationaryTicks = n;
fullAutoEnabled = StateBool(ini, _carrierSaveKeys[47], fullAutoEnabled);
emma3IceReserveEnabled = StateBool(ini, _carrierSaveKeys[48], false);
if (TryParseNumber(StateString(ini, _carrierSaveKeys[49], "1"), out d))
    emma3IceReserveMillionLiters = ClampIceReserveMillionLiters(d);
emma3ItemsMode = StateBool(ini, _carrierSaveKeys[50], false);
emma3EnabledItems = StateString(ini, _carrierSaveKeys[51], "");
emma3AllowSeatExitDuringMining = StateBool(ini, _carrierSaveKeys[52], emma3AllowSeatExitDuringMining);
emma3WaitForSeatBeforeNextPlan = StateBool(ini, _carrierSaveKeys[53], emma3WaitForSeatBeforeNextPlan);
if (ReadSavedInteger(ini, 54, fullAutoEnableStationaryTicks, out n))
    fullAutoEnableStationaryTicks = n;
if (ReadSavedInteger(ini, 55, ((int)emma3MissionState), out n) && n >= 0 && n <= (int)Emma3MissionState.WaitingMinerStart)
    emma3MissionState = (Emma3MissionState)n;
if (ReadSavedInteger(ini, 56, 0, out n))
    emma3RequestSequence = Math.Max(0, n);
if (ReadSavedInteger(ini, 57, 0, out n))
    emma3ResetSequence = Math.Max(0, n);
if (ReadSavedInteger(ini, 58, 0, out n))
    emma3CompletionSequence = Math.Max(0, n);
if (long.TryParse(StateString(ini, _carrierSaveKeys[59], "0"), out emma3LoadedEntity))
    emma3ActiveEntityId = emma3LoadedEntity;
emma3MissionId = StateString(ini, _carrierSaveKeys[60], emma3MissionId);
}
