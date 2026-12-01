long returnProgressSample = -1, returnLastProgress;
int returnProgressWaypoint;
double returnBestDistance;
Vector3D returnProgressTarget;
string returnProgressMission = "";

void CheckMiningReturnProgress()
{
    bool returning = fleetLocalExit || fleetCompletedPlanes > 0 && (pathMode || recallActive);
    if (!returning || activeMissionId.Length == 0 || !autopilotEnabled || !hasTarget
        || miningEnabled || pathDrillApproachActive || pathPaused && !recallActive)
    {
        returnProgressSample = -1;
        return;
    }

    long tick = Runtime.LifetimeTicks;
    int waypoint = recallActive ? recallIndex : pathIndex;
    bool newSegment = returnProgressSample < 0 || tick < returnProgressSample || tick - returnProgressSample > 120
        || returnProgressWaypoint != waypoint || returnProgressTarget != targetPosition || returnProgressMission != activeMissionId;
    if (!newSegment && tick - returnProgressSample < 60) return;

    Vector3D position = GetTargetControlPointPosition();
    double distance = Vector3D.Distance(position, targetPosition);
    returnProgressSample = tick;
    bool waitingAtBoundary = scopedRoute != null && scopedNext == scopedHoldIndex && !FleetInnerAllowed() && distance <= .25;
    if (newSegment || waitingAtBoundary || returnBestDistance - distance >= 0.5)
    {
        returnProgressTarget = targetPosition;
        returnProgressWaypoint = waypoint;
        returnProgressMission = activeMissionId;
        returnBestDistance = distance;
        returnLastProgress = tick;
    }
    if (tick - returnLastProgress < 7200) return;

    ScriptLog("Return held: " + activeMissionId + " waypoint " + (waypoint + 1)
        + " at " + V3ToString(position) + " to " + V3ToString(targetPosition)
        + ", " + Number2(distance) + " m remaining, " + Number2(flightCache.LinearVelocity.Length())
        + " m/s, available thrust " + Number2(GetEffectiveThrustInDirection(position - targetPosition)) + " N.");
    PilotRemoteCommand("pause");
    // Keep the accepted operation, route, target and corridor ownership for Resume.
    RequestMinerSave(true);
    PublishModuleStatus();
    returnProgressSample = -1;
}
