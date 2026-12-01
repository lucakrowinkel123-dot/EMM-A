readonly FleetPermit fleetPermit = new FleetPermit(DateTime.UtcNow.Ticks);
int fleetCompletedPlanes;
bool fleetLocalExit;
bool fleetPlaneServicePending;
int leaseExitIndex = -1, leaseClearedPlane;
string leaseExitMission = "";
Vector3D leaseExitTarget;
void ArmFleetLeaseExit()
{
    leaseExitIndex = -1;
    int gate = activeMineAreaRecordIndex + 3;
    if (fleetIdentity.Length == 0 || !pathMode || activeMissionId.Length == 0 || activeMineAreaRecordIndex < 0
        || pathIndex != activeMineAreaRecordIndex + 1 || !ReadFleetLeaseExit(gate)) return;
    leaseExitIndex = gate;
    leaseExitMission = activeMissionId;
}
bool ReadFleetLeaseExit(int gate)
{
    if (gate < 3 || gate >= pathRecords.Count || !pathRecords[gate-3].StartsWith("M|")
        || !pathRecords[gate-2].StartsWith("00;C|") || pathRecords[gate-1] != "00;leaseExit"
        || !pathRecords[gate].StartsWith("reverse;")) return false;
    Vector3D forward, up;
    if (!TryParsePathPointLine(pathRecords[gate].Substring(8), pathAnchorPos, out leaseExitTarget, out forward, out up)
        || !leaseExitTarget.IsValid() || !(forward.LengthSquared() > .99 && forward.LengthSquared() < 1.01)) return false;
    forward.Normalize();
    Vector3D offset = leaseExitTarget - areaMineEntryPos;
    double depth = Vector3D.Dot(offset, forward);
    return depth < 0 && (offset - forward * depth).LengthSquared() <= 9;
}
bool FleetLeaseExitPending()
{
    if (leaseExitIndex < 0 || activeMissionId != leaseExitMission || !pathMode || scriptPaused || pathPaused || recallActive
        || dockingState != DockingState.None || autoServiceState != AutoServiceState.None) return false;
    if (pathIndex >= leaseExitIndex - 2 && pathIndex <= leaseExitIndex) return true;
    if (pathIndex != leaseExitIndex + 1 || Vector3D.DistanceSquared(targetPosition, leaseExitTarget) > .0001) return false;
    if (hasTarget) return true;
    if (Vector3D.DistanceSquared(GetTargetControlPointPosition(), leaseExitTarget) <= 9)
    {
        leaseClearedPlane = fleetCompletedPlanes;
        leaseExitIndex = -1;
        fullStateDirty = true;
    }
    return false;
}
void HoldInvalidRecall()
{
    moduleRecoveryBlocked = true;
    hasTarget = autopilotEnabled = false;
    ResetMovement();
    ScriptLog("Recall held: mining withdrawal geometry is unverified.");
}
void FleetLocalPlaneExit() { fleetLocalExit = true; }
void FleetBindingReplaced() { minerDockConnectorId = 0; fleetPermit.Load(0); leaseExitIndex = -1; leaseClearedPlane = 0; approachKind = ""; scopedRoute = null; approachGrant = outerClear = 0; outerArmed = false; fleetLocalExit = fleetPlaneServicePending = false; }
bool FleetLocalPlaneMotion()
{
    if (fleetLocalExit && (!hasTarget || targetPosition != areaMineEntryPos)) fleetLocalExit = false;
    return areaMiningMode || fleetLocalExit || FleetLeaseExitPending() && (!hasTarget || targetPosition == areaMineEntryPos || pathIndex == leaseExitIndex + 1 && Vector3D.DistanceSquared(targetPosition, leaseExitTarget) <= .0001);
}
long approachGrant, outerGrant, outerClear;
int approachTick;
string approachKind = "";
Vector3D outerStart;
Vector3D[] scopedRoute;
string scopedWire, scopedMission;
Vector3D scopedForward, scopedUp;
int scopedHoldIndex, scopedNext;
double scopedBraking, scopedSpeed = 5;
bool outerArmed;
void ApplyFleetApproach(string payload)
{
    if (payload.Length > 7200) return;
    string[] parts = payload.Split('|'); long grant, epoch;
    if (parts.Length != 3 && parts.Length != 6 && parts.Length != 7 || !long.TryParse(parts[0], out grant) || !long.TryParse(parts[1], out epoch)
        || epoch != fleetPermit.Epoch || grant <= Math.Abs(fleetPermit.Grant) || grant < approachGrant
        || grant == approachGrant && approachKind != parts[2] || parts[2] != "Return" && parts[2] != "Deploy") return;
    double braking = .5;
    if (parts.Length == 7 && (!parts[6].StartsWith("b:") || !TryParseNumber(parts[6].Substring(2), out braking) || !(braking > 0 && braking < 10000))) return;
    if (parts.Length >= 6)
    {
        if (parts[2] != "Return" || parts[3] != activeMissionId) return;
        bool same = scopedRoute != null && scopedMission == parts[3] && scopedWire == parts[5]
            && parts[4] == scopedHoldIndex.ToString();
        if (!same)
        {
            if (scopedRoute != null && grant == approachGrant || !ReadScopedRoute(parts[3], parts[4], parts[5], 1)) return;
            fullStateDirty = true;
        }
    }
    else
    {
        if (scopedRoute != null && grant == approachGrant) return;
        scopedRoute = null;
    }
    scopedBraking = braking; scopedSpeed = parts.Length == 7 ? 10 : 5;
    approachKind = parts[2]; approachGrant = grant; approachTick = moduleTick;
}
bool ReadScopedRoute(string mission, string index, string wire, int next)
{
    if (wire.Length > 7000) return false;
    string[] points = wire.Split(';');
    int hold;
    if (points.Length < 3 || points.Length > 128 || !int.TryParse(index, out hold) || hold <= 0
        || hold >= points.Length - 1 || next < 1 || next >= points.Length) return false;
    var route = new Vector3D[points.Length];
    for (int i = 0; i < points.Length; i++)
        if (!TryParseV3(points[i], out route[i]) || !route[i].IsValid()) return false;
    // Millimetre tolerance covers decimal wire coordinates at a sphere intersection.
    for (int i = 1; i <= hold; i++)
        if (DockRetrySegmentDistanceSquared(route[route.Length - 1], route[i - 1], route[i]) < 99.999 * 99.999) return false;
    scopedRoute = route; scopedHoldIndex = hold; scopedNext = next; scopedWire = wire; scopedMission = mission;
    scopedForward = scopedUp = Vector3D.Zero;
    return true;
}
bool ScopedReturnReady()
{
    if (scopedRoute == null || scopedMission != activeMissionId || !HasFreshCarrierPose() || minerConnector == null) return false;
    bool full = FleetInnerAllowed();
    if (!full && (scopedNext > scopedHoldIndex || scopedBraking <= 0 || approachGrant <= Math.Abs(fleetPermit.Grant) || moduleTick - approachTick > 180)) return false;
    Vector3D center = scopedRoute[scopedRoute.Length - 1];
    if (ScopedDockMoved()) return false;
    Vector3D current = GetTargetControlPointPosition();
    if (!full && Vector3D.DistanceSquared(current, center) < 99.999 * 99.999) return false;
    return DockRetrySegmentDistanceSquared(current, scopedRoute[scopedNext - 1], scopedRoute[scopedNext]) <= 16;
}
bool ScopedDockMoved() { return Vector3D.DistanceSquared(GetOuterDockPosePosition(), scopedRoute[scopedRoute.Length - 1]) > .01; }
Vector3D FleetOuterApproachTarget(Vector3D nominal) { return ScopedReturnReady() ? scopedRoute[scopedNext] : nominal; }
bool FleetScopedDockAllowed() { return ScopedReturnReady(); }
bool FleetScopedHolding()
{
    return scopedRoute != null && (dockingState == DockingState.DockingToPose || dockingState == DockingState.DockingAlignAtOuterPose);
}
void StartScopedDock()
{
    if (scopedRoute == null || dockingState != DockingState.None || FleetLocalPlaneMotion()
        || !OnFinalFleetReturn() && !PreparedServiceRecall() || !FleetScopedDockAllowed()) return;
    StartDock();
    if (recallActive && dockingState == DockingState.DockingToPose) recallWaitingForDock = true;
}
bool PreparedServiceRecall() { return autoServiceState == AutoServiceState.Returning && recallActive && !recallPreparing && !recallWaitingForAreaExit && recallRecords.Count > 0; }
bool OnFinalFleetReturn() { return !FleetLeaseExitPending() && pathMode && !pathPaused && !recallActive && autoServiceState == AutoServiceState.None && miningPlaneTotal > 0 && fleetCompletedPlanes >= miningPlaneTotal; }
bool FollowScopedReturn(double speedSquared, Vector3D forward, Vector3D up)
{
    if (scopedRoute == null) return false;
    if (!ScopedReturnReady())
    {
        if (FleetInnerAllowed() && HasFreshCarrierPose() && ScopedDockMoved())
        { scopedRoute = null; return false; }
        autopilotEnabled = false;
        return true;
    }
    if (Vector3D.DistanceSquared(GetTargetControlPointPosition(), scopedRoute[scopedNext]) <= .0625 && speedSquared <= .04)
    {
        if (scopedNext == scopedRoute.Length - 1)
        {
            if (OnFinalFleetReturn()) { pathIndex = pathRecords.Count; pathDockPending = false; }
            scopedRoute = null;
            fullStateDirty = true;
            return false;
        }
        if (scopedNext < scopedHoldIndex || FleetInnerAllowed()) { scopedNext++; fullStateDirty = true; }
    }
    targetPosition = scopedRoute[scopedNext];
    if (scopedForward == Vector3D.Zero) { scopedForward = forward; scopedUp = up; }
    desiredForward = scopedForward; desiredUp = scopedUp;
    activeMaxSpeed = Math.Min(scopedSpeed, GetPointToPointSafeSpeed(targetPosition - GetTargetControlPointPosition(), .25, FleetInnerAllowed() ? double.MaxValue : scopedBraking));
    autopilotEnabled = hasTarget = true;
    return true;
}
bool FleetInnerAllowed() { return fleetIdentity.Length == 0 || fleetPermit.Allowed && (scopedRoute == null || fleetPermit.Grant > approachGrant); }
bool FleetDepartureAllowed()
{
    if (FleetInnerAllowed()) return true;
    if (approachKind == "" || approachGrant <= Math.Abs(fleetPermit.Grant) || moduleTick - approachTick > 300) return false;
    if (approachKind == "Deploy")
        return dockingState == DockingState.UndockingToOuterPose || !undockClear && (pendingUndock || IsMinerDocked()
            || IsUndockSequenceActive() || hangarState == HangarState.PostDeployDocking);
    if (pendingUndock || IsMinerDocked() || (scopedRoute != null ? !ScopedReturnReady() : autoServiceState == AutoServiceState.Returning)) return false;
    return dockingState == DockingState.DockingToPose || dockingState == DockingState.DockingAlignAtOuterPose
        || dockingState == DockingState.None && (dockRetryPending || moduleOperation.Verb == "dock"
            || (scopedRoute == null ? recallActive || pathDockPending || pathMode && !pathPaused && miningPlaneTotal > 0 && fleetCompletedPlanes >= miningPlaneTotal
                : OnFinalFleetReturn() || PreparedServiceRecall()));
}
bool FleetDeparturePoseNeeded()
{
    return scopedRoute != null || outerArmed && outerClear == 0 && fleetPermit.Allowed && undockClear && !areaMiningMode
        && (pathMode && !pathPaused || autoServiceState == AutoServiceState.ReturningToWork);
}
void ObserveOuterMotion()
{
    if (outerGrant != fleetPermit.Grant || !fleetPermit.Allowed)
    { outerGrant = fleetPermit.Grant; outerArmed = false; outerClear = 0; }
    bool inward = dockingState == DockingState.DockingToInnerPose;
    bool outbound = dockingState == DockingState.None && undockClear && !recallActive && !pathDockPending && !areaMiningMode
        && (pathMode && !pathPaused && autoServiceState == AutoServiceState.None || autoServiceState == AutoServiceState.ReturningToWork);
    if (!inward && !outbound) outerClear = 0;
    if (!fleetPermit.Allowed || minerConnector == null || rc == null || outerClear != 0 || !HasFreshCarrierPose()
        || !inward && !outbound && dockingState != DockingState.DockingAlignAtOuterPose && dockingState != DockingState.UndockingToOuterPose) return;
    Vector3D outer = GetOuterDockPosePosition(), relative = minerConnector.GetPosition() - outer;
    if (!outerArmed && relative.LengthSquared() > 1) return;
    // A rotating miner can swing its connector clear without flying away.
    Vector3D center = rc.CenterOfMass - outer;
    if (!outerArmed) { outerStart = center; outerArmed = true; }
    if (!hasTarget || !autopilotEnabled || !(inward && activeMaxSpeed > 0 || outbound && routeTranslationCommanded))
    { outerStart = center; return; }
    Vector3D direction = (inward ? GetInnerDockPosePosition() : targetPosition) - outer;
    if (relative.LengthSquared() > 1 && direction.LengthSquared() > 1 && Vector3D.Dot(center - outerStart, Vector3D.Normalize(direction)) > 1)
    {
        outerClear = inward ? -outerGrant : outerGrant;
        PublishModuleStatus();
    }
}
bool FleetNeedsTransit()
{
    return !FleetLocalPlaneMotion() && (autopilotEnabled && hasTarget || pendingUndock || dockRetryPending || dockingState != DockingState.None);
}
bool HoldFleetMotion()
{
    ObserveOuterMotion();
    if (FleetDepartureAllowed() || FleetLocalPlaneMotion() || IsMinerDocked() || !FleetNeedsTransit()) return false;
    ResetMovement();
    if (moduleTick % 60 == 0) PublishModuleStatus();
    runtime++;
    return true;
}
void FleetPlaneEntered()
{
    if (!fleetPermit.Consume()) return;
    ScriptLog("Token consumed " + fleetPermit.Grant + " epoch=" + fleetPermit.Epoch);
    SaveStateProgressOnly(); PublishModuleStatus();
}
string lastPilotTokenLog = "";
void ApplyFleetGrant(string payload)
{
    string[] fields = payload.Split('|'); long grant, epoch;
    string result = "rejected malformed";
    long previous = fleetPermit.Grant;
    if (fields.Length == 2 && long.TryParse(fields[0], out grant) && grant != 0 && grant != long.MinValue && long.TryParse(fields[1], out epoch))
    {
        if (epoch != fleetPermit.Epoch) result = "rejected epoch";
        else if (fleetPermit.Allowed && grant == previous) return;
        else if (fleetPermit.Apply(grant, epoch))
        {
            result = grant > 0 ? "accepted" : "revoked";
            SaveStateProgressOnly(); PublishModuleStatus();
        }
        else result = grant == -previous ? "rejected consumed" : "rejected older";
    }
    string line = "Token " + result + " received=" + payload + " previous=" + previous + " epoch=" + fleetPermit.Epoch;
    if (line != lastPilotTokenLog) { lastPilotTokenLog = line; ScriptLog(line); }
}
