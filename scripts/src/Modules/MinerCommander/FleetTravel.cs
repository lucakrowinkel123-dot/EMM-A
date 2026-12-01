int pilotLeaseCleared;
long pilotOuterClear, approachServiceRequest, approachServiceEpoch;
long pilotFleetEpoch, pilotFleetGrant, fleetTravelRequest, fleetTravelGrant, fleetGrantEpoch;
bool pilotFleetTravel, pilotFleetArea, pilotFleetUndocked, fleetReleasing;
int pilotFleetCompleted;
double pilotDrilled;
int pilotHangarOperation;
string pilotFleetMission = "";
string fleetTravelKind = "", fleetTravelScope = "";
bool fleetRetired, fleetAmPaused;
long seenReturn;
string lastTravelLog = "";
string DockTrafficTrace()
{
    string state = fleetRetired ? "retired" : fleetResuming ? "reconnecting" : fleetRegistering ? "registering" : "bound";
    return state + "; Commander " + Me.EntityId + "; Carrier " + fleetCarrierCommander
        + "\nRequest " + fleetTravelRequest + " " + fleetTravelKind + "; Pilot token " + pilotFleetGrant
        + "\n" + (lastTravelLog.Length == 0 ? "no grant received this session" : lastTravelLog);
}
bool WaitingManualDock()
{
    return fleetStopPending == 0 && fleetTravelRequest > 0 && moduleOperation.Verb == "dock"
        && pilotFleetTravel && !IsMinerDocked() && !pilotFleetArea && !pilotFleetUndocked && !scriptPaused && !pilotRecoveryBlocked;
}
void TravelLog(string action, long grant, long request, long epoch)
{
    string line = "Token " + action + " grant=" + grant + " request=" + request + " epoch=" + epoch;
    if (line != lastTravelLog) { lastTravelLog = line; ScriptLog(line); }
}
void ForwardTravelToken()
{
    SendModule("fleetGrant", fleetTravelGrant + "|" + pilotFleetEpoch);
    TravelLog("forwarded", fleetTravelGrant, fleetTravelRequest, pilotFleetEpoch);
}
void FleetBindingReplaced()
{
    approachServiceRequest = approachServiceEpoch = seenReturn = 0;
    fleetStopPending = 0; fleetStopAck = false; fleetStoppedOperation = 0; fleetAfterStop = "";
    fleetTravelRequest = fleetTravelGrant = fleetGrantEpoch = 0; fleetTravelKind = fleetTravelScope = "";
    fleetReleasing = fleetRetired = fleetAmPaused = false; fleetRoute = new FleetRouteBuffer(); fleetRouteVersion = 0;
}
bool AcceptFleetPause(string command, bool fromAuto)
{
    if (fromAuto && command == "pause")
    {
        if (scriptPaused || pilotStatus == "Paused") return false;
        fleetAmPaused = true;
        return true;
    }
    if (fromAuto && command == "resume" && !fleetAmPaused) return false;
    fleetAmPaused = false;
    return true;
}
void ReadFleetPilotTraffic(MyIni status)
{
    slotNamingPilotId = modulePeer != null && status.Get("Pilot", "blockNamesVersion").ToInt32(0) == 1 ? modulePeer.EntityId : 0;
    long epoch = status.Get("Pilot", "fleetEpoch").ToInt64(0);
    if (epoch != pilotFleetEpoch) { fleetGrantEpoch = 0; seenReturn = 0; }
    pilotFleetEpoch = epoch; pilotFleetGrant = status.Get("Pilot", "fleetGrant").ToInt64(0);
    long clear = status.Get("Pilot", "outerClear").ToInt64(0);
    if (clear != pilotOuterClear && clear != 0) fleetClientRetry = 0;
    pilotOuterClear = clear;
    pilotFleetTravel = status.Get("Pilot", "fleetTravel").ToBoolean(false);
    pilotFleetArea = status.Get("Pilot", "fleetArea").ToBoolean(false);
    pilotDrilled = status.Get("Pilot", "drilled").ToDouble(0);
    pilotLeaseCleared = status.Get("Pilot", "leaseCleared").ToInt32(0);
    pilotFleetCompleted = status.Get("Pilot", "fleetCompleted").ToInt32(0);
    pilotFleetMission = status.Get("Pilot", "mission").ToString("");
    pilotHangarOperation = status.Get("Pilot", "hangarOperation").ToInt32(0);
    pilotFleetUndocked = status.Get("Pilot", "result").ToString("") == "undocked";
    if (fleetTravelGrant > 0 && pilotFleetGrant == -fleetTravelGrant && !fleetReleasing)
    { fleetReleasing = true; SaveState(); }
}
bool FleetServiceDepartureAllowed()
{
    return fleetIdentity.Length == 0 || !fleetReleasing && (fleetTravelGrant > 0 && fleetGrantEpoch == pilotFleetEpoch
        || fleetTravelGrant == 0 && fleetStopPending == 0 && fleetTravelKind == "Deploy" && hangarState == HangarState.PostDeployService
        && fleetTravelRequest > 0 && approachServiceRequest == fleetTravelRequest && approachServiceEpoch == pilotFleetEpoch);
}
bool FleetServiceDepartureRequested()
{
    if (!IsMinerDocked()) return false;
    if (moduleOperation.Verb == "hangar" && HaulRetainedDockReady()) return true;
    if (!CommanderServiceReady()) return false;
    if (moduleOperation.Verb == "hangar" || hangarState == HangarState.FinalService)
        return CanConfirmFinalUnload();
    return autoServiceState == AutoServiceState.WaitingService || hangarState == HangarState.PostDeployService;
}
string FleetRequestedTripKind()
{
    if (moduleOperation.Verb == "hangar" || hangarState == HangarState.FinalService || hangarState == HangarState.UndockingForStore || hangarState == HangarState.MovingToHangar) return "Store";
    if (IsMinerDocked() || autoServiceState == AutoServiceState.Undocking || moduleOperation.Verb == "undock") return "Depart";
    if (autoServiceState == AutoServiceState.Returning || hangarState == HangarState.PostDeployDocking
        || moduleOperation.Verb == "recall" || moduleOperation.Verb == "dock" || pilotPlanes > 0 && pilotFleetCompleted >= pilotPlanes && !pilotFleetArea) return "Return";
    return "Plane";
}
void UpdateFleetTravel()
{
    if (fleetIdentity.Length == 0 || fleetRetired || pilotFleetEpoch <= 0 || !ModuleReady() || pilotRecoveryBlocked || scriptPaused) return;
    // A connected Pilot may still be finishing its docking approach. Only an
    // explicit undock or ready service/hangar departure can create a new trip.
    if (fleetTravelRequest == 0 && (pilotFleetTravel && (!IsMinerDocked() || moduleOperation.Verb == "undock") || FleetServiceDepartureRequested()))
    {
        fleetTravelRequest = ++moduleSequence; fleetTravelKind = FleetRequestedTripKind();
        int destination = autoServiceState == AutoServiceState.ReturningToWork && pilotPlane > 0 ? pilotPlane : pilotFleetCompleted + 1;
        string intent = fleetTravelKind != "Return" ? "" : autoServiceState == AutoServiceState.Returning
            && (pilotPlanes <= 0 || pilotFleetCompleted < pilotPlanes)
            && moduleOperation.Verb != "recall" && moduleOperation.Verb != "dock" ? "/service" : "/terminal";
        fleetTravelScope = (activeMissionId.Length == 0 ? "manual" : activeMissionId) + intent + "/" + destination + "/" + fleetTravelRequest;
        SaveState();
    }
    if (fleetTravelRequest == 0) return;
    var packet = new MyIni(); packet.Set("Fleet", "identity", fleetIdentity);
    packet.Set("Fleet", "request", fleetTravelRequest); packet.Set("Fleet", "pilotEpoch", pilotFleetEpoch);
    packet.Set("Fleet", "scope", fleetTravelScope); packet.Set("Fleet", "kind", fleetTravelKind);
    if (seenReturn > 0 && WaitingManualDock())
    {
        // Ask about the Carrier's Return reservation even if our saved trip was outbound.
        packet.Set("Fleet", "kind", "Return");
        packet.Set("Fleet", "seenReturn", seenReturn);
        packet.Set("Fleet", "pilotGrant", pilotFleetGrant);
        SendMinerFleetPacket(fleetCarrierCommander, "request", packet);
    }
    else if (fleetReleasing)
    {
        string proof = IsMinerDocked() ? "dock" : pilotFleetArea ? "plane" : pilotFleetUndocked ? "undocked" : "";
        if (proof.Length == 0) return;
        packet.Set("Fleet", "grant", fleetTravelGrant); packet.Set("Fleet", "pilotGrant", pilotFleetGrant);
        packet.Set("Fleet", "proof", proof); packet.Set("Fleet", "area", pilotFleetArea);
        packet.Set("Fleet", "plane", pilotPlane);
        SendMinerFleetPacket(fleetCarrierCommander, "release", packet);
    }
    else SendMinerFleetPacket(fleetCarrierCommander, "request", packet);
}
bool ReadFleetTravelReply(long source, string kind, MyIni payload)
{
    bool approach = kind == "approach";
    if (!approach && kind != "grant" && kind != "released") return false;
    long request = payload.Get("Fleet", "request").ToInt64(0), grant = payload.Get("Fleet", "grant").ToInt64(0);
    long epoch = payload.Get("Fleet", "pilotEpoch").ToInt64(0);
    string identity = payload.Get("Fleet", "identity").ToString("");
    if (source != fleetCarrierCommander || fleetRetired || identity != fleetIdentity || request <= 0 || grant <= 0)
    {
        if (kind == "grant")
            TravelLog("ignored from " + source + " for " + identity + (fleetRetired ? " (retired)" : ""), grant, request, epoch);
        return true;
    }
    if (epoch != pilotFleetEpoch) { TravelLog("held: Pilot epoch now " + pilotFleetEpoch, grant, request, epoch); return true; }
    if (kind == "grant" && payload.Get("Fleet", "kind").ToString("") == "Return" && WaitingManualDock())
    {
        string scope = payload.Get("Fleet", "scope").ToString("");
        bool stale = pilotFleetGrant > grant || pilotFleetGrant <= -grant;
        if (!stale && seenReturn > 0 && payload.Get("Fleet", "replyTo").ToInt64(0) == fleetTravelRequest
            && payload.Get("Fleet", "seenReturn").ToInt64(0) == seenReturn && grant >= seenReturn)
        {
            fleetTravelKind = "Return"; fleetTravelRequest = request; fleetTravelScope = scope; fleetReleasing = false; seenReturn = 0;
            moduleSequence = Math.Max(moduleSequence, request); SaveState();
        }
        else if (stale || fleetTravelKind != "Return" || request != fleetTravelRequest || scope != fleetTravelScope || fleetReleasing)
        {
            seenReturn = Math.Max(seenReturn, grant);
            TravelLog("held: waiting request " + fleetTravelRequest + " Pilot grant " + pilotFleetGrant, grant, request, epoch);
            return true;
        }
    }
    if ((kind == "grant" || approach) && payload.Get("Fleet", "kind").ToString("") == "Deploy" && request > fleetTravelRequest
        && grant > Math.Abs(pilotFleetGrant) && !pilotFleetArea && !IsMinerDocked())
    {
        fleetTravelRequest = request; fleetTravelGrant = 0; fleetGrantEpoch = 0; fleetReleasing = false;
        fleetTravelKind = "Deploy"; fleetTravelScope = payload.Get("Fleet", "scope").ToString("");
        moduleSequence = Math.Max(moduleSequence, request); SaveState();
    }
    if (request != fleetTravelRequest) { if (kind == "grant") TravelLog("held: waiting request " + fleetTravelRequest, grant, request, epoch); return true; }
    if (kind == "grant" || approach)
    {
        if (fleetReleasing || payload.Get("Fleet", "kind").ToString("") != fleetTravelKind
            || payload.Get("Fleet", "scope").ToString("") != fleetTravelScope)
        { TravelLog("held: releasing=" + fleetReleasing + " expected " + fleetTravelKind + " " + fleetTravelScope + " received " + payload.Get("Fleet","kind") + " " + payload.Get("Fleet","scope"), grant, request, epoch); return true; }
        if (grant < fleetTravelGrant) { TravelLog("held: older than " + fleetTravelGrant, grant, request, epoch); return true; }
        if (approach)
        {
            if (!scriptPaused && !pilotRecoveryBlocked && fleetStopPending == 0 && ModuleReady() && fleetTravelGrant == 0 && (fleetTravelKind == "Deploy" || fleetTravelKind == "Return"))
            {
                approachServiceRequest = request; approachServiceEpoch = epoch;
                string route = payload.Get("Fleet", "returnRoute").ToString("");
                if (route.Length > 7100 || payload.Get("Fleet", "returnSpeedVersion").ToInt32(0) == 2 && route.Length == 0) return true;
                SendModule("fleetApproach", grant + "|" + epoch + "|" + fleetTravelKind + (route == "" ? "" : "|" + route));
            }
            return true;
        }
        seenReturn = 0;
        if (fleetTravelGrant != grant || fleetGrantEpoch != pilotFleetEpoch)
        { fleetTravelGrant = grant; fleetGrantEpoch = pilotFleetEpoch; SaveState(); }
        ForwardTravelToken();
    }
    else if (fleetReleasing && fleetTravelGrant == grant)
    {
        fleetTravelRequest = fleetTravelGrant = fleetGrantEpoch = seenReturn = 0;
        fleetTravelKind = fleetTravelScope = ""; fleetReleasing = false; SaveState();
    }
    return true;
}
void WriteFleetTravelState(MyIni ini)
{
    ini.Set("Module", "amPaused", fleetAmPaused);
    ini.Set("Module", "stopPending", fleetStopPending); ini.Set("Module", "stopAck", fleetStopAck);
    ini.Set("Module", "stoppedOperation", fleetStoppedOperation); ini.Set("Module", "afterStop", fleetAfterStop);
    ini.Set("Module", "travelRequest", fleetTravelRequest); ini.Set("Module", "travelGrant", fleetTravelGrant);
    ini.Set("Module", "travelKind", fleetTravelKind); ini.Set("Module", "travelScope", fleetTravelScope);
    ini.Set("Module", "travelReleasing", fleetReleasing);
    ini.Set("Module", "fleetRetired", fleetRetired);
    ini.Set("Module", "registerEnabled", fleetSetupEnabled);
    ini.Set("Module", "registerResume", fleetSetupResume);
}
void ReadFleetTravelState(MyIni ini)
{
    fleetAmPaused = ini.Get("Module", "amPaused").ToBoolean(false);
    fleetStopPending = ini.Get("Module", "stopPending").ToInt64(0); fleetStopAck = ini.Get("Module", "stopAck").ToBoolean(false);
    fleetStoppedOperation = ini.Get("Module", "stoppedOperation").ToInt32(0); fleetAfterStop = ini.Get("Module", "afterStop").ToString("");
    fleetTravelRequest = ini.Get("Module", "travelRequest").ToInt64(0); fleetTravelGrant = ini.Get("Module", "travelGrant").ToInt64(0);
    fleetTravelKind = ini.Get("Module", "travelKind").ToString(""); fleetTravelScope = ini.Get("Module", "travelScope").ToString("");
    fleetReleasing = ini.Get("Module", "travelReleasing").ToBoolean(false);
    fleetRetired = ini.Get("Module", "fleetRetired").ToBoolean(false);
    fleetSetupEnabled = ini.Get("Module", "registerEnabled").ToBoolean(false);
    fleetSetupResume = ini.Get("Module", "registerResume").ToBoolean(false);
}
