enum HaulPhase { Normal, Outward, Pass, Return }
HaulPhase haulPhase;
string haulJob = "", haulKey = "", haulDirective = "", haulNotice = "";
Vector3D haulStart, haulAxis, haulSide;
double haulLength, haulOffset, haulPast;
long haulStamp, haulControlledUtc, haulRetryAfter;
int haulPoll;
IMyTimerBlock haulBridge;
bool haulBlocked, haulReentry;
double haulSpeed, haulDrive, haulBrake, haulSideSpeed;
double haulWatchTime;
Vector3D haulWatchStart, haulWatchChange, haulPreviousDemand;
double haulMinimumSide, haulWatchMinimum, haulMinRequired, haulMaxRequired;
Vector3D haulDemandMin, haulDemandMax, haulRotationError;
MatrixD haulWatchBasis;
double haulInitialSkew, haulLastSkew, haulSkewTravel, haulWeakestSkewBrake;
double haulLastAlong, haulPriorAlongBank, haulPriorAlongRotation, haulAlongExcess, haulAlongShortfall;
string haulDriveFault = "";
bool haulLostDrive, haulWatching;
string hopKey = "", hopProofKey = "";
long hopProofUtc;
int hopPoll;
double hopRange, hopProofDistance, hopSpeedCap = -1, hopBrakeAcceleration;
bool hopProofToTarget, hopGrant, hopBraking;
Vector3D hopBrakeForward, hopBrakeUp;

static bool ReadHopGrant(MyIni bridge, string key, long now, out double range, out double distance, out bool toTarget)
{
    const string section = "EMMA3";
    range = distance = 0; toTarget = false;
    long stamp = bridge.Get(section, "homeLegCheckedUtc").ToInt64(0);
    if (key.Length == 0 || bridge.Get(section, "homeLegRequest").ToString() != key
        || bridge.Get(section, "homeLegClear").ToString() != key
        || bridge.Get(section, "homeLegObstructed").ToBoolean(false)
        || stamp <= 0 || stamp > now || now - stamp > 5 * TimeSpan.TicksPerSecond) return false;
    range = bridge.Get(section, "homeLegVisibilityRange").ToDouble(-1);
    distance = bridge.Get(section, "homeLegVerifiedDistance").ToDouble(-1);
    toTarget = bridge.Get(section, "homeLegVerifiedToTarget").ToBoolean(false);
    return range >= 0 && range < double.MaxValue && distance >= 0 && distance < double.MaxValue
        && (range == 0 || distance <= range);
}

bool ApplyHopVisibility()
{
    hopPoll -= UpdateTickDelta();
    if (hopPoll <= 0)
    {
        hopPoll = 10; hopGrant = false; hopProofKey = ""; hopProofUtc = 0;
        if (haulBridge == null || haulBridge.Closed || haulBridge.CubeGrid != Me.CubeGrid || haulBridge.CustomName != Ca("Plugin Bridge"))
            haulBridge = GridTerminalSystem.GetBlockWithName(Ca("Plugin Bridge")) as IMyTimerBlock;
        var proof = new MyIni();
        if (haulBridge != null && haulBridge.CubeGrid == Me.CubeGrid && haulBridge.IsFunctional
            && proof.TryParse(haulBridge.CustomData)
            && ReadHopGrant(proof, hopKey, DateTime.UtcNow.Ticks, out hopRange, out hopProofDistance, out hopProofToTarget))
        {
            hopGrant = true; hopProofKey = hopKey;
            hopProofUtc = proof.Get("EMMA3", "homeLegCheckedUtc").ToInt64(0);
        }
    }
    double age = (DateTime.UtcNow.Ticks - hopProofUtc) / (double)TimeSpan.TicksPerSecond;
    bool fresh = hopGrant && age >= 0 && age <= 5;
    var velocity = flightCache.LinearVelocity;
    // During departure the precision target holds the current pose. Use the
    // actual remote waypoint for the stopped bearing and budget for the turn.
    bool departing = carrierDepartureStage != CarrierDepartureStage.None;
    var axis = velocity.LengthSquared() > .01 ? velocity : departing
        ? orientedLegGoal - _tickRcPosition : targetPosition - GetControlledPosition();
    hopBrakeAcceleration = GetHaulVisibilityBrake(axis, departing || cruiseHaulProfile && carrierAutopilotMode != CarrierAutopilotMode.Precision);
    hopSpeedCap = !fresh ? 0 : hopRange == 0 || hopProofToTarget ? -1
        : GetHaulVisibilitySpeed(hopProofDistance, age, hopBrakeAcceleration);
    stationVisibilitySpeed = hopSpeedCap < 0 ? double.MaxValue : hopSpeedCap;
    if (!fresh || hopSpeedCap == 0 || hopSpeedCap > 0 && velocity.Length() > hopSpeedCap + .1)
    {
        movementResetApplied = false;
        if (!hopBraking)
        { hopBrakeForward = _tickRcMatrix.Forward; hopBrakeUp = _tickRcMatrix.Up; gyros.ResetController(); }
        hopBraking = true;
        rc.DampenersOverride = false;
        gyros.FaceVectors(_tickRcMatrix, hopBrakeForward, hopBrakeUp);
        ApplyCarrierAccel(thrust.ControlVelocity(Vector3D.Zero), true);
        HaulEvent(!fresh ? "waiting for fresh hop clearance" : "braking for visible stopping room");
        return true;
    }
    if (hopBraking) { hopBraking = false; gyros.ResetController(); }
    return false;
}

bool HaulVector(MyIni ini, string section, string key, out Vector3D value)
{
    return TryParseV3(ini.Get(section, key).ToString(), out value) && value.IsValid();
}

void ReadHaulPlan()
{
    haulJob = moduleOperation.Id; haulControlledUtc = haulRetryAfter = 0;
    haulPhase = HaulPhase.Normal;
    haulKey = haulDirective = haulNotice = "";
    haulBlocked = false;
    haulPoll = 0; ResetHaulWatch(); haulLostDrive = false; haulDriveFault = "";
    hopKey = hopProofKey = ""; hopProofUtc = 0; hopPoll = 0; hopGrant = hopBraking = false;
    hopSpeedCap = -1; stationVisibilitySpeed = double.MaxValue;
    MyIni plan = new MyIni();
    if (!plan.TryParse(moduleOperation.Payload)) return;
    hopKey = plan.Get("Nav", "hopKey").ToString("");
    haulKey = plan.Get("Nav", "corridorKey").ToString("");
    if (haulKey.Length == 0) return;
    haulLength = 0;
    Vector3D end;
    if (!HaulVector(plan, "Nav", "lineStart", out haulStart) || !HaulVector(plan, "Nav", "lineEnd", out end)) return;
    haulAxis = end - haulStart;
    haulLength = haulAxis.Length();
    if (haulLength > 0.001) haulAxis /= haulLength;
}

bool HaulGeometry(Vector3D side, double offset, double past)
{
    if (!side.IsValid() || Math.Abs(side.LengthSquared() - 1) > .02 || Math.Abs(Vector3D.Dot(side, haulAxis)) > .01
        || !(offset > 0 && offset < double.MaxValue && past >= 0 && past < haulLength)) return false;
    side -= haulAxis * Vector3D.Dot(side, haulAxis);
    haulSide = Vector3D.Normalize(side);
    haulOffset = offset;
    haulPast = past;
    return true;
}

void PollHaulBridge()
{
    haulDirective = "";
    if (haulBridge == null || haulBridge.Closed || haulBridge.CubeGrid != Me.CubeGrid || haulBridge.CustomName != Ca("Plugin Bridge"))
        haulBridge = GridTerminalSystem.GetBlockWithName(Ca("Plugin Bridge")) as IMyTimerBlock;
    if (haulBridge == null || haulBridge.CubeGrid != Me.CubeGrid || !haulBridge.IsFunctional) return;
    MyIni bridge = new MyIni();
    const string section = "EMMA3";
    if (!bridge.TryParse(haulBridge.CustomData)
        || bridge.Get(section, "homeLegRequest").ToString() != haulKey
        || bridge.Get(section, "homeLegClear").ToString() != haulKey) return;
    haulStamp = bridge.Get(section, "homeLegCheckedUtc").ToInt64(0);
    long now = DateTime.UtcNow.Ticks;
    if (haulStamp <= haulRetryAfter || haulStamp > now || haulStamp < now - 6 * TimeSpan.TicksPerSecond) return;
    haulSpeed = bridge.Get(section, "homeAvoidSpeed").ToDouble(-1);
    if (!(haulSpeed > 0 && haulSpeed < double.PositiveInfinity)) return;
    haulSpeed = Math.Min(CarrierTravelSpeedCeiling(), haulSpeed);
    haulReentry = bridge.Get(section, "homeAvoidReentry").ToBoolean(false);
    string directive = bridge.Get(section, "homeAvoid").ToString();
    haulDrive = haulBrake = haulSideSpeed = 0;
    if (directive == "evade" && bridge.ContainsKey(section, "homeAvoidDrive"))
    {
        haulDrive = bridge.Get(section, "homeAvoidDrive").ToDouble(0);
        haulBrake = bridge.Get(section, "homeAvoidBrake").ToDouble(0);
        haulSideSpeed = bridge.Get(section, "homeAvoidSideSpeed").ToDouble(0);
        if (haulStamp < now - 2 * TimeSpan.TicksPerSecond || !(haulDrive > 0 && haulDrive < double.MaxValue && haulBrake > 0 && haulBrake < double.MaxValue
            && haulSideSpeed > 0 && haulSideSpeed <= .250001 * haulSpeed)) return;
    }
    if (directive == "evade")
    {
        Vector3D side;
        double previousPast = haulPast;
        if (!HaulVector(bridge, section, "homeAvoidSide", out side)
            || !HaulGeometry(side, bridge.Get(section, "homeAvoidOffset").ToDouble(-1), bridge.Get(section, "homeAvoidPast").ToDouble(-1))) return;
        // A plugin scan may recapture the line and find the next asteroid in
        // the same publication. Each new obstacle has its own rear boundary.
        if (haulPhase == HaulPhase.Return && haulPast > previousPast + .01)
            haulPhase = HaulPhase.Outward;
    }
    if (directive == "evade" || directive == "clear")
    {
        haulDirective = directive;
        haulRetryAfter = 0;
    }
}

void HaulEvent(string message)
{
    if (haulNotice == message) return;
    haulNotice = message;
    ScriptLog("Station corridor " + message);
    MarkProgressStateDirty();
    RequestCarrierSave(false);
}

bool FlyHaulAvoidance()
{
    haulBlocked = false; haulControlledUtc = 0;
    if (!IsStationFlight() || moduleOperation.State != "accepted") return false;
    if (haulJob != moduleOperation.Id) ReadHaulPlan();
    // A revoked hop must intercept the entire tick, including departure progression and arrival credit.
    if (hopKey.Length > 0) return ApplyHopVisibility();
    if (haulKey.Length == 0) return false;
    if (GetShipMass() <= 0)
    {
        ResetHaulWatch();
        haulBlocked = true;
        ResetMovement();
        HaulEvent("waiting for ship physics mass");
        return true;
    }
    long now = DateTime.UtcNow.Ticks;
    if (haulPoll-- <= 0 || (haulDirective.Length > 0 && haulStamp < now - (haulDrive > 0 ? 2 : 6) * TimeSpan.TicksPerSecond))
    {
        haulPoll = 9;
        PollHaulBridge();
        now = DateTime.UtcNow.Ticks;
    }
    if (!(haulLength > .001) || haulDirective.Length == 0 || haulStamp > now || haulStamp < now - (haulDrive > 0 ? 2 : 6) * TimeSpan.TicksPerSecond)
    {
        ResetHaulWatch();
        haulBlocked = true;
        ResetMovement();
        HaulEvent("held for fresh matching clearance");
        return true;
    }
    // This stage holds the ship around its departure center while it turns. A
    // box ahead does not authorize skipping the initial turn and recenter.
    if (carrierDepartureStage != CarrierDepartureStage.None) return false;
    if (haulDirective == "evade" && haulPhase == HaulPhase.Return && !haulReentry)
    {
        ResetHaulWatch();
        haulBlocked = true;
        ResetMovement();
        HaulEvent("held for reentry clearance");
        return true;
    }
    if (haulDirective == "evade" && haulPhase == HaulPhase.Normal) haulPhase = HaulPhase.Outward;
    if (haulDirective == "clear") haulLostDrive = false;
    if (haulLostDrive) return HoldHaulDrive();
    if (haulPhase == HaulPhase.Normal) return false;

    PrepareCarrierFlightThrusters();
    movementResetApplied = false;
    rc.DampenersOverride = false;
    Vector3D displacement = _tickRcPosition - haulStart;
    double along = Vector3D.Dot(displacement, haulAxis);
    double bounded = MathHelper.Clamp(along, 0, haulLength);
    Vector3D cross = displacement - haulAxis * bounded;
    Vector3D velocity = flightCache.LinearVelocity;
    double outSpeed = Vector3D.Dot(velocity, haulSide);
    double outDistance = Vector3D.Dot(cross, haulSide);
    double reverse = GetPlannedAcceleration(_tickRcMatrix.Forward);
    double forward = GetPlannedAcceleration(-_tickRcMatrix.Forward);
    double outBrake = GetPlannedAcceleration(haulSide);
    double margin = MathHelper.Clamp(arrivalTolerance, .25, 2);
    if (haulPhase == HaulPhase.Outward && (outDistance >= haulOffset
        || outSpeed > 0 && haulOffset - outDistance <= outSpeed * outSpeed / (1.2 * Math.Max(.001, outBrake)) + outSpeed / 3))
        haulPhase = HaulPhase.Pass;
    if (haulPhase == HaulPhase.Pass && HaulLaw.ReturnAllowed(along, haulPast, haulDirective == "clear" || haulReentry))
        haulPhase = HaulPhase.Return;
    HaulEvent(haulPhase.ToString());

    Vector3D facing = haulSide;
    Vector3D force;
    if (haulPhase == HaulPhase.Outward)
    {
        double dot = Vector3D.Dot(_tickRcMatrix.Forward, haulSide);
        Vector3D sideForce = haulSide - _tickRcMatrix.Forward * dot;
        if (sideForce.LengthSquared() > .0001) sideForce = Vector3D.Normalize(sideForce);
        double bank = HaulLaw.TurnDrive(dot, forward, reverse, velocity.Length(), haulSpeed);
        if (bank < 0 && Vector3D.Dot(velocity, _tickRcMatrix.Forward) <= 0) bank = 0;
        double sidePower = GetPlannedAcceleration(-sideForce);
        if (bank > 0) sidePower = Math.Min(sidePower, Math.Sqrt(Math.Max(0, forward * forward - bank * bank)));
        force = _tickRcMatrix.Forward * bank + sideForce * sidePower;
    }
    else if (haulPhase == HaulPhase.Pass)
    {
        // Brake outward drift first. Once at the required offset, the inward-facing side
        // jets can restart longitudinal travel even if the initial reverse burn stopped us.
        Vector3D error = haulSide * haulOffset - (displacement - haulAxis * along);
        double alongSpeed = Vector3D.Dot(velocity, haulAxis);
        double stopAt = Math.Min(haulLength, haulPast + 2);
        double cruise = HaulLaw.Approach(Math.Max(0, stopAt - along), GetPlannedAcceleration(haulAxis), haulSpeed);
        if (outDistance < haulOffset - margin || Math.Abs(outSpeed) > .5)
            cruise = Math.Min(cruise, Math.Max(0, alongSpeed));
        force = HaulVelocity(error, cruise * haulAxis, velocity);
    }
    else
    {
        if (cross.LengthSquared() > .01) facing = Vector3D.Normalize(cross);
        if (haulDirective == "clear" && cross.LengthSquared() <= margin * margin && velocity.LengthSquared() <= carrierStoppedSpeedMps * carrierStoppedSpeedMps)
        {
            haulPhase = HaulPhase.Normal;
            ResetMovement();
            HaulEvent("line regained");
            return true;
        }
        // Face away from the projected line. Reverse jets carry us inward.
        force = HaulVelocity(-cross, Vector3D.Zero, velocity);
    }
    // Before reaching the offset never accelerate toward the blocking box.
    // Add only transverse-bank force here to preserve the 45-degree axial cutoff.
    if (haulPhase == HaulPhase.Outward || haulPhase == HaulPhase.Pass && outDistance < haulOffset - margin)
    {
        double advance = Vector3D.Dot(force, haulAxis);
        Vector3D transverse = haulAxis - _tickRcMatrix.Forward * Vector3D.Dot(haulAxis, _tickRcMatrix.Forward);
        double leverage = transverse.LengthSquared();
        if (advance > 0 && leverage > .001) force -= transverse * (advance / leverage);
    }
    gyros.FaceVectors(_tickRcMatrix, facing, DepartureUp(facing, desiredUp));
    double remaining = haulOffset - outDistance;
    if (haulDrive > 0 && haulPhase != HaulPhase.Return && remaining > 25)
    {
        Vector3D physical;
        double minimum;
        if (!HaulCertifiedForce(force, velocity, remaining, outSpeed, out physical, out minimum))
        {
            ScriptLog("Haul allocation failed. Velocity " + DirectionToString(velocity) + " available " + DirectionToString(physical)
                + " m/s2. Side " + DirectionToString(haulSide) + " required " + NumberR(minimum));
            return HoldHaulDrive("Thrust allocation failed");
        }
        if (!HaulWatch(velocity)) return HoldHaulDrive("Thrust response outside clearance");
        haulPreviousDemand = physical;
        haulMinimumSide = minimum;
        ApplyCarrierAccel(flightCache.Gravity - physical, false);
        haulControlledUtc = now;
        return true;
    }
    ResetHaulWatch();
    // Controllers take exhaust acceleration, opposite the physical force.
    if (velocity.LengthSquared() > .001)
    {
        Vector3D heading = Vector3D.Normalize(velocity);
        double outward = Vector3D.Dot(force, heading);
        double allowable = (haulSpeed - velocity.Length()) * 2;
        if (outward > allowable) force -= heading * (outward - allowable);
    }
    Vector3D exhaust = flightCache.Gravity - force;
    if (haulPhase == HaulPhase.Outward)
    {
        Vector3D nose = _tickRcMatrix.Forward;
        double cap = HaulLaw.TurnForwardLimit(Vector3D.Dot(nose, haulSide), forward);
        double excess = -Vector3D.Dot(exhaust, nose) - cap;
        if (excess > 0) exhaust += nose * excess;
    }
    ApplyCarrierAccel(HaulLimit(exhaust, reverse, forward), false);
    haulControlledUtc = now;
    return true;
}

Vector3D HaulLimit(Vector3D exhaust, double reverse, double forward)
{
    double axial = Vector3D.Dot(exhaust, _tickRcMatrix.Forward);
    double bankLimit = axial > 0 ? reverse : forward;
    double scale = Math.Abs(axial) > bankLimit ? bankLimit / Math.Abs(axial) : 1;
    scale = Math.Min(scale, HaulBankScale(exhaust, _tickRcMatrix.Right));
    scale = Math.Min(scale, HaulBankScale(exhaust, _tickRcMatrix.Up));
    double limit = Math.Min(accelerationLimit, GetPlannedThrustLimitN(exhaust) / GetShipMass());
    double length = exhaust.Length();
    if (length > limit) scale = Math.Min(scale, limit / length);
    return exhaust * scale;
}

void RetryHaulDrive()
{
    if (!haulLostDrive || !IsStationFlight() || moduleOperation.State != "accepted" || haulJob != moduleOperation.Id) return;
    haulRetryAfter = Math.Max(haulStamp, DateTime.UtcNow.Ticks);
    haulLostDrive = false;
    haulDriveFault = "";
    haulDirective = "";
    haulPoll = 0;
    ResetHaulWatch();
}

bool HoldHaulDrive(string reason = "")
{
    if (reason.Length > 0) haulDriveFault = reason;
    haulBlocked = haulLostDrive = true;
    ResetMovement();
    HaulEvent("held: " + (haulDriveFault.Length == 0 ? "check thrust" : haulDriveFault));
    return true;
}

void ResetHaulWatch()
{
    haulWatchTime = 0; haulWatching = false;
    haulMinimumSide = haulWatchMinimum = 0;
    haulPreviousDemand = haulWatchChange = Vector3D.Zero;
}

bool HaulWatch(Vector3D speed)
{
    Vector3D orthogonal = Vector3D.Cross(haulAxis, haulSide);
    double skew = Vector3D.Dot(speed, orthogonal);
    double along = Vector3D.Dot(speed, haulAxis);
    double skewBrake = (.45/.70) * haulDrive;
    if (!haulWatching)
    {
        haulWatching = true; haulWatchStart = speed; haulWatchBasis = _tickRcMatrix;
        haulInitialSkew = haulLastSkew = skew; haulSkewTravel = 0; haulWeakestSkewBrake = skewBrake;
        haulDemandMin = haulDemandMax = haulRotationError = Vector3D.Zero;
        haulMinRequired = haulMaxRequired = 0;
        haulLastAlong = along;
        haulPriorAlongBank = haulPriorAlongRotation = haulAlongExcess = haulAlongShortfall = 0;
        return true;
    }
    double dt = MathHelper.Clamp(Runtime.TimeSinceLastRun.TotalSeconds, 0, .1);
    haulSkewTravel += .5 * (haulLastSkew + skew) * dt;
    haulLastSkew = skew; haulWeakestSkewBrake = Math.Min(haulWeakestSkewBrake, skewBrake);
    // A one-frame delayed bank exchanges the two endpoint impulses of a
    // window. Its largest possible signed difference is the observed range
    // of commands on that axis times one 60 Hz simulation frame.
    Vector3D demand = HaulComponents(haulPreviousDemand, orthogonal);
    haulDemandMin = Vector3D.Min(haulDemandMin, demand);
    haulDemandMax = Vector3D.Max(haulDemandMax, demand);
    haulMinRequired = Math.Min(haulMinRequired, haulMinimumSide);
    haulMaxRequired = Math.Max(haulMaxRequired, haulMinimumSide);
    // The delayed body-frame bank also follows the hull as it rotates.
    Vector3D gravity = flightCache.Gravity;
    Vector3D local = Vector3D.TransformNormal(haulPreviousDemand - gravity, MatrixD.Transpose(haulWatchBasis));
    Vector3D rotated = Vector3D.TransformNormal(local, _tickRcMatrix) + gravity;
    Vector3D rotation = HaulComponents(rotated - haulPreviousDemand, orthogonal);
    haulRotationError += new Vector3D(Math.Abs(rotation.X), Math.Abs(rotation.Y), Math.Abs(rotation.Z)) * dt;
    // Toward the box, a pulse at the window boundary cannot excuse an
    // unrelated gain earlier in the window. Each sample must be consistent
    // with the bank applied this frame or its immediate predecessor.
    double turn = Math.Max(haulPriorAlongRotation, Math.Abs(rotation.X));
    double alongChange = along - haulLastAlong;
    haulAlongExcess += Math.Max(0, alongChange - (Math.Max(demand.X, haulPriorAlongBank) + turn) * dt);
    haulAlongShortfall += Math.Max(0, (Math.Min(demand.X, haulPriorAlongBank) - turn) * dt - alongChange);
    haulLastAlong = along;
    haulPriorAlongBank = demand.X + rotation.X;
    haulPriorAlongRotation = Math.Abs(rotation.X);
    haulWatchBasis = _tickRcMatrix;
    haulWatchTime += dt;
    haulWatchChange += haulPreviousDemand * dt;
    haulWatchMinimum += haulMinimumSide * dt;
    if (haulWatchTime < 1) return true;
    Vector3D error = speed - haulWatchStart - haulWatchChange;
    Vector3D lag = (haulDemandMax - haulDemandMin) / 60 + haulRotationError;
    double actualSide = Vector3D.Dot(speed - haulWatchStart, haulSide);
    double requestedSide = Vector3D.Dot(haulWatchChange, haulSide);
    // The geometry budgets the minimum side impulse. Optional faster escape may
    // fall short of its setpoint provided the ship still clears at the certified
    // rate. An overshoot on braking or extra travel toward the box still matters.
    // Keep a single cross-track travel budget for the entire certified burn.
    // Allow existing skew its physical stopping distance, the proof's two
    // seconds of response time, and 1 m of the 25 m corridor margin.
    double drift = haulInitialSkew * Math.Abs(haulInitialSkew) / (2 * haulWeakestSkewBrake) + 2 * haulInitialSkew;
    bool withinSkew = haulSkewTravel >= Math.Min(0, drift) - 1 && haulSkewTravel <= Math.Max(0, drift) + 1;
    // Only the change in the required impulse may relax its minimum. An
    // optional higher burn cannot buy a grace period for a dead side bank.
    double minimumLag = (haulMaxRequired - haulMinRequired)/60 + haulRotationError.Y;
    double alongTolerance = .002 + .06 * Math.Abs(Vector3D.Dot(haulWatchChange, haulAxis));
    bool alongTracked = HaulTracked(error, haulAxis, 0)
        || HaulTracked(error, haulAxis, lag.X) && Math.Max(haulAlongExcess, haulAlongShortfall) <= alongTolerance;
    bool sideEnough = actualSide >= haulWatchMinimum - (.002 + .06 * Math.Abs(haulWatchMinimum)) - minimumLag;
    bool sideWithinCap = actualSide <= requestedSide + (.002 + .06 * Math.Abs(requestedSide)) + lag.Y;
    bool skewTracked = HaulTracked(error, orthogonal, lag.Z);
    bool tracked = withinSkew && sideEnough && sideWithinCap && alongTracked && skewTracked;
    if (!tracked) ScriptLog("Haul response over " + Number3(haulWatchTime) + "s. Velocity change " + DirectionToString(speed - haulWatchStart)
        + " requested " + DirectionToString(haulWatchChange) + " m/s. Side " + DirectionToString(haulSide)
        + " measured " + NumberR(actualSide) + " minimum " + NumberR(haulWatchMinimum)
        + " frame allowance (along/side/skew) " + DirectionToString(lag) + " skew travel m " + Number3(haulSkewTravel)
        + " failed" + (alongTracked ? "" : " along") + (sideEnough ? "" : " side minimum")
        + (sideWithinCap ? "" : " side maximum") + (skewTracked ? "" : " skew thrust") + (withinSkew ? "" : " skew drift"));
    haulWatchTime = 0;
    haulWatchChange = Vector3D.Zero;
    haulDemandMin = haulDemandMax = demand; haulRotationError = Vector3D.Zero;
    haulMinRequired = haulMaxRequired = haulMinimumSide;
    haulAlongExcess = haulAlongShortfall = 0;
    haulWatchMinimum = 0;
    haulWatchStart = speed;
    return tracked;
}

Vector3D HaulComponents(Vector3D value, Vector3D orthogonal)
{
    return new Vector3D(Vector3D.Dot(value, haulAxis), Vector3D.Dot(value, haulSide), Vector3D.Dot(value, orthogonal));
}

bool HaulTracked(Vector3D error, Vector3D axis, double lag)
{
    return Math.Abs(Vector3D.Dot(error, axis)) <= .002 + .06 * Math.Abs(Vector3D.Dot(haulWatchChange, axis)) + lag;
}

bool HaulCertifiedForce(Vector3D nominal, Vector3D velocity, double remaining, double sideSpeed, out Vector3D actual, out double required)
{
    actual = Vector3D.Zero;
    double goal = Math.Min(haulSideSpeed, Math.Sqrt(1.45 * haulBrake * remaining));
    double servo = 2 * (goal - sideSpeed);
    required = MathHelper.Clamp(servo, -haulBrake, haulDrive);
    double alongSpeed = Vector3D.Dot(velocity, haulAxis);
    Vector3D skew = velocity - haulSide * sideSpeed - haulAxis * alongSpeed;
    double reverse = GetPlannedAcceleration(_tickRcMatrix.Forward);
    double forward = GetPlannedAcceleration(-_tickRcMatrix.Forward);
    double alongBrake = Math.Min(Math.Max(0, alongSpeed * 60), (.18/.70) * haulDrive);
    double skewSpeed = skew.Length();
    Vector3D skewForce = skewSpeed > .000001 ? -skew * Math.Min(60, (.45/.70) * haulDrive / skewSpeed) : Vector3D.Zero;
    // Try the requested banks first. Reserve the signed *total* thrust needed
    // for the proven sideways acceleration before assigning additional braking.
    for (int attempt = 0; attempt < 2; attempt++)
    {
        double side = attempt == 0 ? MathHelper.Clamp(Vector3D.Dot(nominal, haulSide), required, Math.Max(required, servo)) : required;
        double along = Math.Min(-alongBrake, Vector3D.Dot(nominal, haulAxis));
        // Keep a small reverse component on a forward-facing carrier if there is
        // available thrust. At the speed limit reserve room for the next side step.
        if (attempt == 1) along = -alongBrake;
        double nextSide = sideSpeed + side / 60;
        double room = haulSpeed * haulSpeed - nextSide * nextSide - (skew + skewForce / 60).LengthSquared();
        if (room < 0) continue;
        along = Math.Min(along, (Math.Sqrt(room) - alongSpeed) * 60);
        Vector3D request = haulSide * side + haulAxis * along + skewForce;
        double bankCap = double.MaxValue;
        if (haulPhase == HaulPhase.Outward)
        {
            Vector3D nose = _tickRcMatrix.Forward;
            bankCap = HaulLaw.TurnForwardLimit(Vector3D.Dot(nose, haulSide), forward);
            double excess = Vector3D.Dot(request - flightCache.Gravity, nose) - bankCap;
            if (excess > 0)
            {
                // Additional braking along the route preserves both the side and skew guarantees.
                double leverage = Vector3D.Dot(haulAxis, nose);
                if (leverage > .000001) request -= haulAxis * (excess / leverage);
                else if (excess > .000001) continue;
            }
        }
        Vector3D exhaust = flightCache.Gravity - request;
        actual = flightCache.Gravity - HaulLimit(exhaust, reverse, forward);
        double projected = Vector3D.Dot(actual, haulSide);
        double longitudinal = Vector3D.Dot(actual, haulAxis);
        Vector3D skewError = actual - haulSide * projected - haulAxis * longitudinal - skewForce;
        if (Vector3D.Dot(actual - flightCache.Gravity, _tickRcMatrix.Forward) <= bankCap + .000001
            && skewError.LengthSquared() < .00000001 && projected >= required - .000001 && projected <= Math.Max(required, servo) + .000001
            && longitudinal <= -alongBrake + .000001
            && (velocity + actual / 60).LengthSquared() <= haulSpeed * haulSpeed + .00001) return true;
    }
    return false;
}

string HaulStatus()
{
    if (IsStationFlight() && hopKey.Length > 0 && haulJob == moduleOperation.Id && hopBraking)
        return hopGrant ? "Braking for visible stopping room" : "Waiting for fresh hop clearance";
    if (!IsStationFlight() || haulJob != moduleOperation.Id || moduleOperation.State != "accepted" || haulKey.Length == 0) return "";
    if (haulLostDrive) return (haulDriveFault.Length == 0 ? "Thrust held" : haulDriveFault) + ". Check thrusters, then Resume.";
    if (haulBlocked) return haulNotice == "waiting for ship physics mass" ? "Waiting for ship physics mass" : "Waiting for corridor clearance";
    if (haulPhase == HaulPhase.Outward) return "Moving clear of asteroid";
    if (haulPhase == HaulPhase.Pass) return "Passing asteroid";
    if (haulPhase == HaulPhase.Return) return "Returning to haul line";
    return "";
}
double HaulBankScale(Vector3D exhaust, Vector3D axis)
{
    double component = Vector3D.Dot(exhaust, axis);
    if (Math.Abs(component) < .000001) return 1;
    return Math.Min(1, GetPlannedAcceleration(component > 0 ? axis : -axis) / Math.Abs(component));
}

Vector3D HaulVelocity(Vector3D error, Vector3D feed, Vector3D velocity)
{
    double length = error.Length();
    if (length > .001)
    {
        Vector3D axis = error / length;
        feed += axis * HaulLaw.Approach(length, GetPlannedAcceleration(axis), haulSpeed);
    }
    if (feed.LengthSquared() > haulSpeed * haulSpeed) feed = Vector3D.Normalize(feed) * haulSpeed;
    return (feed - velocity) * 2;
}

void MoveWithHaulCap()
{
    stationSpeedUnlimited = IsStationFlight();
    if (IsStationFlight() && haulJob != moduleOperation.Id) ReadHaulPlan();
    if (!IsStationFlight() || haulKey.Length == 0 || haulJob != moduleOperation.Id) { Move(); return; }
    double saved = activeMaxSpeed;
    activeMaxSpeed = saved > 0 ? Math.Min(saved, haulSpeed) : haulSpeed;
    Move();
    activeMaxSpeed = saved;
}

void SaveHaul(MyIni ini)
{
    if (haulPhase == HaulPhase.Normal || haulJob != moduleOperation.Id) return;
    ini.Set("Module", "haulLostDrive", haulLostDrive);
    if (haulLostDrive) ini.Set("Module", "haulDriveFault", haulDriveFault);
    if (haulRetryAfter > 0) ini.Set("Module", "haulRetryAfter", haulRetryAfter);
    ini.Set("Module", "haulkey", haulKey);
    ini.Set("Module", "haulphase", (int)haulPhase);
    ini.Set("Module", "haulside", DirectionToString(haulSide));
    ini.Set("Module", "hauloffset", haulOffset);
    ini.Set("Module", "haulpast", haulPast);
}

void RestoreHaul(MyIni ini)
{
    if (!IsStationFlight() || moduleOperation.State != "accepted") return;
    ReadHaulPlan();
    if (!ini.ContainsKey("Module", "haulphase")) return;
    int phase = ini.Get("Module", "haulphase").ToInt32(-1);
    Vector3D side;
    if (haulKey.Length == 0 || ini.Get("Module", "haulkey").ToString() != haulKey || phase < 1 || phase > 3
        || !HaulVector(ini, "Module", "haulside", out side)
        || !HaulGeometry(side, ini.Get("Module", "hauloffset").ToDouble(-1), ini.Get("Module", "haulpast").ToDouble(-1)))
    { moduleRecoveryBlocked = true; return; }
    haulLostDrive = ini.Get("Module", "haulLostDrive").ToBoolean(false);
    haulDriveFault = ini.Get("Module", "haulDriveFault").ToString("");
    haulRetryAfter = ini.Get("Module", "haulRetryAfter").ToInt64(0);
    haulPhase = (HaulPhase)phase;
}

public static class HaulLaw
{
    const double turnCutoff = .7071067811865476;
    public static double TurnForwardLimit(double facingOut, double forward)
    {
        return facingOut < turnCutoff ? 0 : .5 * forward;
    }

    public static double TurnDrive(double facingOut, double forward, double reverse, double speed, double maxSpeed)
    {
        double limit = TurnForwardLimit(facingOut, forward);
        if (facingOut < turnCutoff) return -reverse;
        return speed < maxSpeed ? limit : 0;
    }

    public static double Approach(double error, double brake, double maxSpeed)
    {
        double distance = Math.Abs(error);
        return Math.Sign(error) * Math.Min(maxSpeed, Math.Min(distance, Math.Sqrt(1.2 * Math.Max(0, brake) * distance)));
    }

    public static bool ReturnAllowed(double along, double past, bool clear)
    {
        return clear && along >= past;
    }
}
