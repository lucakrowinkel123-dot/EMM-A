enum CarrierDepartureStage { None, FaceTravel, CenterTravel, FaceRoute, CenterRoute, MeasureTurn }
CarrierDepartureStage carrierDepartureStage;
Vector3D carrierDepartureCenter, carrierDepartureTravelForward, carrierDepartureTravelUp;
double carrierDepartureSweep;
int carrierDepartureTicks;
Vector3D orientedLegGoal, orientedLegForward, stationLegUp;
bool orientedLegCruise, orientationWaitingForBrake;
bool stationMeasureTurn, stationTurnMeasured;

void ConfigureStationCruise(MyIni plan)
{
    stationSpeedUnlimited = IsStationFlight();
    stationVisibilitySpeed = double.MaxValue;
    stationMeasureTurn = IsStationFlight() && plan.Get("Nav", "measureTurn").ToBoolean(false);
    stationTurnMeasured = false;
}

void InvalidateStationTurnMeasurement()
{
    if (carrierDepartureStage != CarrierDepartureStage.MeasureTurn) return;
    cruiseCalibrationStarted = cruiseCalibrationFinished = cruiseCalibrationSucceeded = false;
    cruiseTurnElapsedSeconds = measuredFlipRawSeconds = measuredFlipSeconds = 0;
}

bool IsStationFlight() { return moduleOperation.Verb == "stationLeg"; }

void BeginOrientedLeg(Vector3D position, Vector3D forward, Vector3D up, bool cruise = false, bool keepBerthFacing = false)
{
    bool station = IsStationFlight();
    orientedLegGoal = position;
    orientedLegCruise = cruise;
    orientedLegForward = forward.LengthSquared() > 0.001 ? Vector3D.Normalize(forward) : station ? _tickRcMatrix.Forward : Vector3D.Zero;
    stationLegUp = up.LengthSquared() > 0.001 ? Vector3D.Normalize(up) : Vector3D.Zero;
    if (station) stationLegUp = DepartureUp(orientedLegForward, stationLegUp == Vector3D.Zero ? _tickRcMatrix.Up : stationLegUp);
    Vector3D travel = position - (station ? _tickRcPosition : GetControlledPosition());
    bool turnInPlace = keepBerthFacing || travel.LengthSquared() <= arrivalTolerance * arrivalTolerance;
    Vector3D face = turnInPlace ? orientedLegForward : travel;
    if (turnInPlace && face == Vector3D.Zero && stationLegUp != Vector3D.Zero) face = _tickRcMatrix.Forward;
    BeginDepartureSequence(face, turnInPlace && stationLegUp != Vector3D.Zero ? stationLegUp : _tickRcMatrix.Up);
}

Vector3D GetCarrierPhysicalCenter()
{
    var grid = rc.CubeGrid;
    return (grid.GridIntegerToWorld(grid.Min) + grid.GridIntegerToWorld(grid.Max)) * 0.5;
}

void BeginCarrierDeparture(int index)
{
    Vector3D travel = emma3CarrierRoutePositions[index] - GetControlledPosition();
    bool turnInPlace = emma3CarrierParkAligning || travel.LengthSquared() <= arrivalTolerance * arrivalTolerance;
    BeginDepartureSequence(turnInPlace ? emma3CarrierRouteForwards[index] : travel, turnInPlace ? emma3CarrierRouteUps[index] : _tickRcMatrix.Up);
}

void BeginDepartureSequence(Vector3D direction, Vector3D up)
{
    if (direction.LengthSquared() < 0.000001)
    { StartCarrierRouteLeg(emma3CarrierRouteIndex - 1); return; }
    orientationWaitingForBrake = flightCache.LinearVelocity.LengthSquared() > carrierStoppedSpeedMps * carrierStoppedSpeedMps;
    carrierDepartureCenter = GetCarrierPhysicalCenter();
    // The hull rotates about its mass center. A heavy asymmetric load can move that pivot away from the remote.
    carrierDepartureSweep = 2 * Math.Max(Vector3D.Distance(carrierDepartureCenter, _tickRcPosition), Vector3D.Distance(carrierDepartureCenter, rc.CenterOfMass)) + 10;
    carrierDepartureTravelForward = Vector3D.Normalize(direction);
    carrierDepartureTravelUp = DepartureUp(carrierDepartureTravelForward, up);
    SetCarrierDepartureStage(CarrierDepartureStage.FaceTravel, carrierDepartureTravelForward, carrierDepartureTravelUp);
}

Vector3D DepartureUp(Vector3D forward, Vector3D up)
{
    Vector3D result = up - forward * Vector3D.Dot(up, forward);
    if (result.LengthSquared() < 0.0001)
    {
        up = Math.Abs(forward.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
        result = up - forward * Vector3D.Dot(up, forward);
    }
    return Vector3D.Normalize(result);
}

void SetCarrierDepartureStage(CarrierDepartureStage stage, Vector3D forward, Vector3D up)
{
    carrierDepartureStage = stage;
    carrierDepartureTicks = 0;
    bool recenter = stage == CarrierDepartureStage.CenterTravel || stage == CarrierDepartureStage.CenterRoute;
    Vector3D position = GetControlledPosition();
    if (recenter) position += carrierDepartureCenter - GetCarrierPhysicalCenter();
    activeMaxSpeed = recenter ? 1 : 0;
    StartPrecisionTarget(position, forward, up);
    MarkProgressStateDirty();
    ScriptLog("Orienting for " + moduleOperation.Verb + (moduleOperation.Verb == "route" ? " waypoint " + emma3CarrierRouteIndex : "") + " (" + stage + ").");
}

double CarrierBrakingRadius(double distance)
{
    // Brake toward the interior of the permitted hull-center sphere. The outer
    // radius stays the acceptance gate and still requires a fully settled pose.
    bool recenter = carrierDepartureStage == CarrierDepartureStage.CenterTravel || carrierDepartureStage == CarrierDepartureStage.CenterRoute;
    if (recenter) return arrivalTolerance * 0.5;
    if (distance >= 2 * arrivalTolerance) return arrivalTolerance;
    // Ramp in the margin across the last radius, only at low speed. Ignore
    // sensor noise below 1 cm/s; full margin is reached at 10 cm/s disagreement.
    double near = Math.Min(1, 2 - distance / arrivalTolerance);
    double slow = Math.Max(0, Math.Min(1, 2 - flightCache.LinearVelocity.Length()));
    double difference = Vector3D.Distance(flightCache.LinearVelocity, flightCache.NativeLinearVelocity);
    double weight = Math.Max(0, Math.Min(1, (difference - 0.01) / 0.09));
    return arrivalTolerance * (1 - 0.5 * near * slow * weight);
}

bool AdvanceCarrierDeparture()
{
    if (carrierDepartureStage == CarrierDepartureStage.None) return false;
    if (carrierDepartureStage == CarrierDepartureStage.MeasureTurn)
    {
        if (!cruiseCalibrationFinished) return true;
        stationTurnMeasured = cruiseCalibrationSucceeded;
        stationMeasureTurn = false;
        // A calibration turn can move the hull around its mass centre. Reuse
        // the ordinary orientation/recenter sequence before permitting travel.
        Vector3D measuredAtCenter = carrierDepartureCenter;
        carrierDepartureStage = CarrierDepartureStage.None;
        BeginOrientedLeg(orientedLegGoal, orientedLegForward, stationLegUp, orientedLegCruise);
        carrierDepartureCenter = measuredAtCenter;
        MarkProgressStateDirty();
        return true;
    }
    // A new command can arrive while still coasting. The turn starts where braking finishes.
    if (orientationWaitingForBrake)
    {
        carrierDepartureCenter = GetCarrierPhysicalCenter();
        if (flightCache.LinearVelocity.LengthSquared() <= carrierStoppedSpeedMps * carrierStoppedSpeedMps)
        { orientationWaitingForBrake = false; MarkProgressStateDirty(); }
    }
    Vector3D error = carrierDepartureCenter - GetCarrierPhysicalCenter();
    if (!error.IsValid() || error.LengthSquared() > carrierDepartureSweep * carrierDepartureSweep || ++carrierDepartureTicks > 18000)
    {
        string cause = !error.IsValid() ? "invalid center" : error.LengthSquared() > carrierDepartureSweep * carrierDepartureSweep ? "sweep exceeded" : "timed out";
        string failed = carrierDepartureStage.ToString();
        bool centering = carrierDepartureStage == CarrierDepartureStage.CenterTravel || carrierDepartureStage == CarrierDepartureStage.CenterRoute;
        string summary = "departure " + (centering ? "recentering " : "orientation ") + cause + " (" + failed + ")";
        ScriptLog(summary + " operation=" + moduleOperation.Id + " waypoint=" + emma3CarrierRouteIndex
            + " ticks=" + carrierDepartureTicks + " phase=" + carrierMotionPhase + " aligned=" + IsOrientationAligned(desiredForward, desiredUp, orientationToleranceDeg)
            + " centerError=" + V3ToString(error) + " meters=" + error.Length().ToString("0.000") + " arrival=" + arrivalTolerance
            + " brakingRadius=" + CarrierBrakingRadius(error.Length()) + " sweep=" + carrierDepartureSweep.ToString("0.00")
            + " feedbackVelocity=" + V3ToString(flightCache.LinearVelocity) + " nativeVelocity=" + V3ToString(flightCache.NativeLinearVelocity)
            + " angularSpeed=" + flightCache.AngularVelocity.Length().ToString("0.0000"));
        carrierDepartureStage = CarrierDepartureStage.None;
        autopilotEnabled = hasTarget = false;
        ResetMovement();
        FinishPilotOperation("error: " + summary);
        return true;
    }
    bool recenter = carrierDepartureStage == CarrierDepartureStage.CenterTravel || carrierDepartureStage == CarrierDepartureStage.CenterRoute;
    targetPosition = GetControlledPosition() + (recenter ? error : Vector3D.Zero);
    if (carrierMotionPhase != CarrierMotionPhase.Translating
        || !IsOrientationAligned(desiredForward, desiredUp, orientationToleranceDeg)
        || flightCache.LinearVelocity.LengthSquared() > carrierStoppedSpeedMps * carrierStoppedSpeedMps
        || flightCache.AngularVelocity.LengthSquared() > carrierStoppedAngularSpeedRad * carrierStoppedAngularSpeedRad
        || recenter && error.LengthSquared() > arrivalTolerance * arrivalTolerance) return true;

    switch (carrierDepartureStage)
    {
        case CarrierDepartureStage.FaceTravel:
            SetCarrierDepartureStage(CarrierDepartureStage.CenterTravel, desiredForward, desiredUp);
            break;
        case CarrierDepartureStage.CenterTravel:
            int index = emma3CarrierRouteIndex - 1;
            // The approach flies nose-first. The final parking attitude belongs to the orientation after arrival.
            if (moduleOperation.Verb == "route" && emma3CarrierRouteIndex == emma3CarrierRoutePositions.Count && !emma3CarrierParkAligning)
            { StartCarrierRouteLeg(index); break; }
            Vector3D forward = moduleOperation.Verb == "route" ? emma3CarrierRouteForwards[index] : orientedLegForward;
            Vector3D up = moduleOperation.Verb == "route" ? emma3CarrierRouteUps[index] : stationLegUp;
            if (forward.LengthSquared() < 0.01) forward = carrierDepartureTravelForward;
            if (up.LengthSquared() < 0.01) up = carrierDepartureTravelUp;
            if (Vector3D.Dot(Vector3D.Normalize(forward), desiredForward) > 0.99999
                && Vector3D.Dot(DepartureUp(forward, up), desiredUp) > 0.99999)
                StartCarrierRouteLeg(index);
            else SetCarrierDepartureStage(CarrierDepartureStage.FaceRoute, forward, DepartureUp(forward, up));
            break;
        case CarrierDepartureStage.FaceRoute:
            SetCarrierDepartureStage(CarrierDepartureStage.CenterRoute, desiredForward, desiredUp);
            break;
        case CarrierDepartureStage.CenterRoute:
            StartCarrierRouteLeg(emma3CarrierRouteIndex - 1);
            break;
    }
    return true;
}

void StartCarrierRouteLeg(int index)
{
    carrierDepartureStage = CarrierDepartureStage.None;
    activeMaxSpeed = 0;
    if (IsStationFlight())
    {
        // The berth planner specifies a remote-control pose. Flight controls a configurable offset from that remote.
        MatrixD arrival = MatrixD.CreateWorld(Vector3D.Zero, orientedLegForward, stationLegUp);
        Vector3D goal = orientedLegGoal + GetTargetOffsetWorld(arrival);
        if (stationMeasureTurn)
        {
            carrierDepartureStage = CarrierDepartureStage.MeasureTurn;
            StartCruiseTarget(goal, orientedLegForward, stationLegUp, true, true);
        }
        else if (orientedLegCruise) StartCruiseTarget(goal, orientedLegForward, stationLegUp, true);
        else StartPrecisionTarget(goal, orientedLegForward, stationLegUp);
    }
    else if (moduleOperation.Verb != "route")
    {
        if (orientedLegCruise) StartCruiseTarget(orientedLegGoal, orientedLegForward, stationLegUp);
        else StartPrecisionTarget(orientedLegGoal, orientedLegForward, stationLegUp);
    }
    else if (emma3CarrierParkAligning)
        StartPrecisionTarget(emma3CarrierRoutePositions[index], emma3CarrierRouteForwards[index], emma3CarrierRouteUps[index]);
    else if (emma3CarrierRouteIndex == emma3CarrierRoutePositions.Count)
        StartPrecisionTarget(emma3CarrierRoutePositions[index], Vector3D.Zero, Vector3D.Zero);
    else StartCruiseTarget(emma3CarrierRoutePositions[index], emma3CarrierRouteForwards[index], emma3CarrierRouteUps[index]);
    MarkProgressStateDirty();
}

void WriteCarrierDepartureState(MyIni ini)
{
    if (carrierDepartureStage == CarrierDepartureStage.None) return;
    if (moduleOperation.Verb != "route")
    {
        string prefix = IsStationFlight() ? "departStation" : "departNav";
        ini.Set("Module", prefix + "Goal", V3ToString(orientedLegGoal));
        ini.Set("Module", prefix + "Forward", DirectionToString(orientedLegForward));
        ini.Set("Module", prefix + "Up", DirectionToString(stationLegUp));
        ini.Set("Module", "departCruise", orientedLegCruise);
    }
    ini.Set("Module", "departBraking", orientationWaitingForBrake);
    ini.Set("Module", "departStage", (int)carrierDepartureStage);
    ini.Set("Module", "departCenter", V3ToString(carrierDepartureCenter));
    ini.Set("Module", "departForward", DirectionToString(carrierDepartureTravelForward));
    ini.Set("Module", "departUp", DirectionToString(carrierDepartureTravelUp));
    ini.Set("Module", "departSweep", carrierDepartureSweep);
    ini.Set("Module", "departTicks", carrierDepartureTicks);
}

void ReadCarrierDepartureState(MyIni ini)
{
    int stage = ini.Get("Module", "departStage").ToInt32(0);
    if (stage == 0) return;
    carrierDepartureSweep = ini.Get("Module", "departSweep").ToDouble(0);
    carrierDepartureTicks = ini.Get("Module", "departTicks").ToInt32(-1);
    if (stage < 1 || stage > (int)CarrierDepartureStage.MeasureTurn || carrierDepartureTicks < 0
        || !(carrierDepartureSweep > 0 && carrierDepartureSweep < double.PositiveInfinity)
        || !TryParseV3(ini.Get("Module", "departCenter").ToString(), out carrierDepartureCenter) || !carrierDepartureCenter.IsValid()
        || !TryParseV3(ini.Get("Module", "departForward").ToString(), out carrierDepartureTravelForward)
        || !(Math.Abs(carrierDepartureTravelForward.LengthSquared() - 1) < 0.01)
        || !TryParseV3(ini.Get("Module", "departUp").ToString(), out carrierDepartureTravelUp)
        || !(Math.Abs(carrierDepartureTravelUp.LengthSquared() - 1) < 0.01))
    { moduleRecoveryBlocked = true; return; }
    bool station = IsStationFlight();
    if (station || moduleOperation.Verb == "navigate" || moduleOperation.Verb == "path")
    {
        string prefix = station ? "departStation" : "departNav";
        if (!TryParseV3(ini.Get("Module", prefix + "Goal").ToString(), out orientedLegGoal) || !orientedLegGoal.IsValid()
            || !TryParseV3(ini.Get("Module", prefix + "Forward").ToString(), out orientedLegForward) || !orientedLegForward.IsValid()
            || (station || orientedLegForward != Vector3D.Zero) && Math.Abs(orientedLegForward.LengthSquared() - 1) >= 0.01
            || !TryParseV3(ini.Get("Module", prefix + "Up").ToString(), out stationLegUp) || !stationLegUp.IsValid()
            || (station || stationLegUp != Vector3D.Zero) && Math.Abs(stationLegUp.LengthSquared() - 1) >= 0.01
            || station && Math.Abs(Vector3D.Dot(orientedLegForward, stationLegUp)) >= 0.01)
        { moduleRecoveryBlocked = true; return; }
        orientedLegCruise = ini.Get("Module", "departCruise").ToBoolean(false);
    }
    else if (moduleOperation.Verb != "route") { moduleRecoveryBlocked = true; return; }
    orientationWaitingForBrake = ini.Get("Module", "departBraking").ToBoolean(false);
    carrierDepartureStage = (CarrierDepartureStage)stage;
}

void SaveHaulCruise(MyIni ini)
{
    ini.Set("Module", "haulRawTurn", measuredFlipRawSeconds);
    ini.Set("Module", "haulCruise", cruiseHaulProfile);
    ini.Set("Module", "haulMeasureTurn", stationMeasureTurn);
    ini.Set("Module", "haulTurnMeasured", stationTurnMeasured);
    ini.Set("Module", "haulTurnFinished", cruiseCalibrationFinished);
    ini.Set("Module", "haulTurnSucceeded", cruiseCalibrationSucceeded);
}

void RestoreHaulCruise(MyIni ini)
{
    stationSpeedUnlimited = IsStationFlight();
    stationVisibilitySpeed = double.MaxValue;
    measuredFlipRawSeconds = ini.Get("Module", "haulRawTurn").ToDouble(0);
    if (!(measuredFlipRawSeconds >= 0 && measuredFlipRawSeconds <= 300))
    { measuredFlipRawSeconds = 0; moduleRecoveryBlocked = true; }
    cruiseHaulProfile = IsStationFlight() && ini.Get("Module", "haulCruise").ToBoolean(false);
    stationMeasureTurn = IsStationFlight() && ini.Get("Module", "haulMeasureTurn").ToBoolean(false);
    stationTurnMeasured = IsStationFlight() && ini.Get("Module", "haulTurnMeasured").ToBoolean(false);
    cruiseCalibrationFinished = ini.Get("Module", "haulTurnFinished").ToBoolean(false);
    cruiseCalibrationSucceeded = ini.Get("Module", "haulTurnSucceeded").ToBoolean(false);
    cruiseCalibrationOnly = carrierDepartureStage == CarrierDepartureStage.MeasureTurn && !cruiseCalibrationFinished;
    // A partial measurement restarts from the reloaded attitude; elapsed offline
    // time and a fraction of the old turn must never authorize the burn.
    if (cruiseCalibrationOnly) measuredFlipRawSeconds = 0;
}

void FinalizeHaulCruiseRecovery()
{
    if (carrierDepartureStage != CarrierDepartureStage.MeasureTurn || cruiseCalibrationFinished) return;
    if (!IsStationFlight() || !hasTarget)
    { moduleRecoveryBlocked = true; ScriptLog("Haul turn recovery held: saved calibration has no matching flight target."); return; }
    // Run after scalar restoration: an old snapshot could have captured
    // CruiseAccel immediately before the calibration-completion flag changed.
    cruiseCalibrationOnly = true;
    cruiseCalibrationStarted = false;
    cruiseTurnElapsedSeconds = measuredFlipRawSeconds = measuredFlipSeconds = 0;
    carrierAutopilotMode = CarrierAutopilotMode.CruiseTurnTest;
}

string HaulCruiseStatus()
{
    if (!IsStationFlight()) return "";
    if (hopBraking) return hopGrant ? "Braking for visible stopping room" : "Waiting for fresh hop clearance";
    if (carrierDepartureStage == CarrierDepartureStage.MeasureTurn) return "Measuring 180-degree turn";
    if (!cruiseHaulProfile || carrierAutopilotMode == CarrierAutopilotMode.Precision) return "Precision approach";
    if (carrierAutopilotMode == CarrierAutopilotMode.CruiseAccel) return "Accelerating";
    if (carrierAutopilotMode == CarrierAutopilotMode.CruiseFlip) return "Coasting for braking flip";
    return actualForwardKn > 0.01 ? "Braking with main engines" : "Facing backwards, coasting";
}
