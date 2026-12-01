int fullResetApplied;

void ApplyFullResetCheckpoint(int generation)
{
    MyIni reset;
    if (generation <= 0 || generation < fullResetApplied || !TryReadEmma3Bridge(out reset)
        || reset.Get("EMMA3", "fleetFullReset").ToInt32(0) != generation
        || reset.Get("EMMA3", "fullResetHostAck").ToInt32(0) == generation) return;
    if (generation > fullResetApplied)
    {
        ResetMiningReports();
        reportMission = ""; reportAsteroid = 0; reportCompletionCounted = reportParked = reportHasBox = false;
        reportVisible = reportFrozen = false;
        phase = serial = plan = previousReceipt = hold = "";
        carrierHaulingCheckpoint = fleetSeed = "";
        fleetFlightMission = fleetFlightResult = "";
        fullAutoEnabled = false; scriptPaused = true; fullAutoEnableStationaryTicks = 0;
        emma3SearchRadius = 50000; emma3ParkingHeight = 400; emma3PlaneClearance = 25; emma3TravelClearance = 75;
        emma3AllowMovement = false; emma3ItemsMode = emma3IceReserveEnabled = false;
        emma3Visualization = emma3ScriptLogging = emma3AllowSeatExitDuringMining = true;
        emma3PluginOreTransfer = emma3PluginPowerTransitions = emma3PluginRemoteLink = emma3PluginLcdOutput = true;
        emma3IceReserveMillionLiters = 1; emma3EnabledItems = "";
        minerUseCount = 1; minerHangarEnabled = minerMergeAssistedDocking = false;
        minerStandardDepth = 30; minerLaneWidth = 17.5; minerLaneHeight = 12.5;
        minerForwardSpeed = 0.67; minerReturnSpeed = 2.38; minerRouteStartExtra = 0;
        minerAutoServiceEnabled = minerStopAtOnePercentFuel = true;
        minerAutoServiceCargoPercent = 90; minerAutoServiceHydrogenPercent = 20;
        maxSpeed = 500; orientationToleranceDeg = 1; arrivalTolerance = 2.5;
        shortRangeDistanceMeters = 50000; cruiseOffsetMeters = 2000;
        thrustLimitKn = thrustBackwardKn = 5000000; thrustUsePercent = 80;
        accelerationLimit = 2; turnTestEnabled = true;
        fullResetApplied = generation;
        SaveState();
    }
    WriteEmma3Settings();
    WriteMinerBehaviorSettings();
    if (!TryReadEmma3Bridge(out reset)) return;
    reset.Set("EMMA3", "fullResetHostAck", generation);
    WriteEmma3Bridge(reset);
}
