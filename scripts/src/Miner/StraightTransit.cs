// Keep the mission cursor on the current waypoint. Only the speed/position controller aims ahead.
List<string> straightRoute;
readonly List<Vector3D> straightPoints = new List<Vector3D>();
int straightFirst, straightCursor;
Vector3D straightOrigin, straightAxis, straightAnchor;
bool straightEnded;

bool TryStraightWaypoint(string raw, out Vector3D point)
{
    string record = NormalizePathRecord(raw);
    Vector3D f, u;
    if (record.StartsWith("Nav;", StringComparison.OrdinalIgnoreCase))
        return TryParseGpsCommand(record.Substring(4).Trim(), out point, out f, out u);
    if (record.StartsWith("GPS:", StringComparison.OrdinalIgnoreCase))
        return TryParseGpsCommand(record, out point, out f, out u);
    point = Vector3D.Zero;
    return pathAnchorValid && TryParsePathPointLine(record, pathAnchorPos, out point, out f, out u);
}

Vector3D GetTransitAim(Vector3D position, double tolerance)
{
    if (!miningEnabled && dockingState == DockingState.None && hangarState == HangarState.None && desiredForward == Vector3D.Zero)
    {
        if (recallActive && !recallPreparing && !recallWaitingForDock && !recallWaitingForAreaExit)
        {
            int old = recallIndex;
            Vector3D aim = FollowStraightRoute(recallRecords, ref recallIndex, position, tolerance);
            if (old != recallIndex && recallIndex <= recallDisplayDone.Count)
                recallLastDone = recallDisplayDone[recallIndex - 1];
            return aim;
        }
        if (!recallActive && autoServiceState == AutoServiceState.ReturningToWork)
        {
            int old = autoServiceReturnRouteIndex;
            Vector3D aim = FollowStraightRoute(autoServiceReturnRouteRecords, ref autoServiceReturnRouteIndex, position, tolerance);
            if (old != autoServiceReturnRouteIndex) MarkProgressStateDirty();
            return aim;
        }
        if (!recallActive && autoServiceState == AutoServiceState.None && pathMode && !pathPaused && !pathDockPending && !pathDrillApproachActive)
            return FollowStraightRoute(pathRecords, ref pathIndex, position, tolerance);
    }
    straightRoute = null;
    return targetPosition;
}

Vector3D FollowStraightRoute(List<string> route, ref int index, Vector3D position, double tolerance)
{
    if (index <= 0 || index >= route.Count) { straightRoute = null; return targetPosition; }
    if (straightRoute != route || straightCursor != index || straightAnchor != pathAnchorPos
        || straightPoints.Count == 0 || straightPoints[index - straightFirst] != targetPosition)
    {
        straightRoute = route;
        straightFirst = straightCursor = index;
        straightAnchor = pathAnchorPos;
        straightOrigin = targetPosition;
        straightPoints.Clear();
        straightPoints.Add(straightOrigin);
        Vector3D current, next;
        straightEnded = !TryStraightWaypoint(route[index - 1], out current) || current != straightOrigin;
        if (!straightEnded)
        {
            straightEnded = !TryStraightWaypoint(route[index], out next) || Vector3D.DistanceSquared(next, current) < 0.01;
            if (!straightEnded)
            {
                straightAxis = Vector3D.Normalize(next - current);
                Vector3D approach = position;
                Vector3D previous;
                if (index > 1 && TryStraightWaypoint(route[index - 2], out previous)) approach = previous;
                Vector3D incoming = current - approach;
                // Stored positions are rounded to centimetres. Test against one fixed line for the whole run.
                straightEnded = Vector3D.Dot(incoming, straightAxis) <= 0
                    || Vector3D.Cross(incoming, straightAxis).LengthSquared() > 0.0025;
                if (!straightEnded) straightPoints.Add(next);
            }
        }
    }

    // Bound parsing cost even for a very long imported GPS route.
    for (int budget = 0; !straightEnded && budget < 2; budget++)
    {
        int read = straightFirst - 1 + straightPoints.Count;
        Vector3D next;
        if (read >= route.Count || !TryStraightWaypoint(route[read], out next)
            || Vector3D.Dot(next - straightPoints[straightPoints.Count - 1], straightAxis) <= 0.01
            || Vector3D.Cross(next - straightOrigin, straightAxis).LengthSquared() > 0.0025)
            straightEnded = true;
        else straightPoints.Add(next);
    }

    if (straightPoints.Count == 1 || Vector3D.Cross(position - straightOrigin, straightAxis).LengthSquared() > tolerance * tolerance)
        return targetPosition;
    int last = straightFirst + straightPoints.Count - 1;
    for (int passed = 0; index < last && passed < 8 && (Vector3D.Dot(position - targetPosition, straightAxis) >= 0
        || Vector3D.DistanceSquared(position, targetPosition) < tolerance * tolerance); passed++)
    {
        index++;
        targetPosition = straightPoints[index - straightFirst];
    }
    straightCursor = index;
    return straightPoints[straightPoints.Count - 1];
}
