bool FleetFlightInterlock() { return false; }
int ConfirmedFullResetGeneration() { return -1; }
bool FreshMaintenanceInspection() { return false; }
bool ScopedTrafficStage(FleetTraffic.Trip trip) { return false; }
bool WriteScopedApproach(FleetTraffic.Trip trip, MyIni reply) { return true; }
bool UseLegacyFleetStage() { return true; }
void PumpScopedFleetStage() { }
int fleetGrantReplay;
long issuedGrant, issuedEpoch;
double FleetTripRemainingWork(FleetTraffic.Trip trip)
{
    MinerSlot slot = FindFleetSlot(trip.Miner);
    return !LiveMiner(slot) || slot.FleetUnloaded ? 0 : Math.Max(0, slot.FleetRemainingWork);
}
bool FleetTripEligible(FleetTraffic.Trip trip)
{
    FleetMember member = fleetState.Roster.Find(trip.Miner);
    if (member == null || member.Lost || carrierConnector == null) return false;
    bool occupied = GetCarrierConnectorStatus() == MyShipConnectorStatus.Connected && carrierConnector.OtherConnector != null;
    bool ownsConnector = occupied && carrierConnector.OtherConnector.EntityId == member.Connector;
    if (!FleetBorderGrant(trip.Miner, trip.Kind, trip.Scope, false)) return false;
    var traffic = fleetState.Traffic;
    if (traffic.Stage == trip)
    {
        if (trip.Kind == "Deploy") return !occupied || ownsConnector;
        if (ScopedTrafficStage(trip)) return trip.Kind == "Return" && !occupied;
        var lead = fleetState.Roster.Find(traffic.StageLead);
        if (lead != null && !lead.Lost && lead.StoredBay < 0 && (fullAutoEnabled || occupied || fleetBayKind == "Store")) return false;
    }
    if (trip.Kind == "Store") return fleetBayKind == "Store" && fleetBayMember == trip.Miner && (fleetBayStep == "Prepare" || fleetBayStep == "Move") && ownsConnector;
    if (trip.Kind == "Deploy") return fleetBayKind == "Deploy" && fleetBayMember == trip.Miner && fleetBayStep == "Token" && !occupied;
    if (trip.Kind == "Return") return !occupied;
    if (fleetPhase == FleetPhase.HaulDrain) return false;
    if (trip.Kind == "Depart") return ownsConnector;
    if (trip.Kind == "Plane") return !ownsConnector && member.StoredBay < 0;
    return false;
}
void PumpFleetTraffic()
{
    if (FleetFlightInterlock() || fleetState == null || fleetRecoveryError.Length > 0 || scriptPaused || cockpitAbortPaused || !ModuleReady() || pilotRecoveryBlocked) return;
    if (runtime % 30 == 0) PumpScopedFleetStage();
    bool granted = fleetState.Grant(FleetTripEligible, FleetTripRemainingWork);
    if (granted)
    {
        var issued = fleetState.Traffic;
        FleetBorderGrant(issued.Owner, issued.OwnerKind, issued.OwnerScope, true);
        SaveState();
        if (fleetState.Traffic.OwnerKind == "Store" && fleetBayStep == "Prepare" && fleetBayMember == fleetState.Traffic.Owner)
            FleetBayIssue("RefreshPose");
    }
    if (!granted && fleetGrantReplay > 0) { fleetGrantReplay--; return; }
    fleetGrantReplay = 60;
    if (fleetState.Traffic.Owner.Length > 0) ReplayFleetGrant();
    if (fleetState.Traffic.Stage != null) ReplayFleetGrant(stage: true);
}
string lastTokenSent = "";
void LogTokenSent(FleetTraffic traffic, long epoch)
{
    var line = "Token sent " + traffic.Owner + " " + traffic.OwnerKind + " grant=" + traffic.GrantId + " request=" + traffic.OwnerRequest + " epoch=" + epoch;
    if (line != lastTokenSent) { lastTokenSent = line; ScriptLog(line); }
}
void ReplayFleetGrant(long replyTo = 0, long seen = 0, bool stage = false)
{
    FleetTraffic traffic = fleetState.Traffic;
    // Reserve the corridor first, then capture the departure pose before authorizing movement.
    if (!stage && traffic.OwnerKind == "Store" && fleetBayKind == "Store" && fleetBayStep != "Move") return;
    var trip = traffic.Stage;
    var identity = stage ? trip.Miner : traffic.Owner;
    MinerSlot slot = FindFleetSlot(identity);
    if (!LiveMiner(slot) || slot.FleetPilotEpoch <= 0 || stage && slot.Fleet.StoredBay >= 0) return;
    var reply = new MyIni(); reply.Set("Fleet", "identity", identity);
    reply.Set("Fleet", "request", stage ? trip.Request : traffic.OwnerRequest); reply.Set("Fleet", "grant", stage ? traffic.StageGrant : traffic.GrantId);
    reply.Set("Fleet", "kind", stage ? trip.Kind : traffic.OwnerKind); reply.Set("Fleet", "scope", stage ? trip.Scope : traffic.OwnerScope);
    reply.Set("Fleet", "pilotEpoch", slot.FleetPilotEpoch);
    if (replyTo > 0) { reply.Set("Fleet", "replyTo", replyTo); reply.Set("Fleet", "seenReturn", seen); }
    if (stage && !WriteScopedApproach(trip, reply)) return;
    SendFleetPacket(slot.Fleet.Commander, stage ? "approach" : "grant", reply);
    if (!stage) { issuedGrant = traffic.GrantId; issuedEpoch = slot.FleetPilotEpoch; LogTokenSent(traffic, issuedEpoch); }
}
void ReadFleetTravelPacket(long source, string kind, MyIni payload)
{
    var identity = payload.Get("Fleet", "identity").ToString("");
    long request = payload.Get("Fleet", "request").ToInt64(0), epoch = payload.Get("Fleet", "pilotEpoch").ToInt64(0);
    if (!fleetState.Authenticate(identity, source) || request <= 0 || epoch <= 0) return;
    MinerSlot slot = FindFleetSlot(identity); if (slot == null) return;
    long seen = payload.Get("Fleet", "seenReturn").ToInt64(0);
    if (seen > 0 && kind == "request")
    {
        FleetTraffic t = fleetState.Traffic;
        long floor = payload.Get("Fleet", "pilotGrant").ToInt64(0);
        if (fullAutoEnabled || scriptPaused || cockpitAbortPaused || !ModuleReady() || pilotRecoveryBlocked
            || epoch != slot.FleetPilotEpoch || floor != slot.FleetPilotGrant || floor == long.MinValue || floor == long.MaxValue || floor == -long.MaxValue
            || !slot.FleetTravelRequested || slot.FleetAreaActive || slot.Fleet.StoredBay >= 0 || fleetBayKind.Length != 0
            || t.Owner != identity || t.OwnerKind != "Return" || seen != t.GrantId || payload.Get("Fleet","kind").ToString("") != "Return"
            || carrierConnector == null || GetCarrierConnectorStatus() == MyShipConnectorStatus.Connected) return;
        if (floor > seen || floor <= -seen) { t.GrantId = Math.Abs(floor) + 1; SaveState(); }
        ReplayFleetGrant(request, seen); return;
    }
    slot.FleetPilotEpoch = epoch;
    if (kind == "request")
    {
        if (request <= slot.FleetStopSequence) return;
        var scope = payload.Get("Fleet", "scope").ToString("");
        if (fullAutoEnabled && emma3MissionId.Length > 0 && !scope.StartsWith(emma3MissionId + "/", StringComparison.Ordinal)) return;
        var before = fleetState.Traffic.Save();
        if (!fleetState.Request(identity, source, request, payload.Get("Fleet", "kind").ToString(""), scope)) return;
        if (before != fleetState.Traffic.Save()) SaveState();
        if (fleetState.Traffic.Owner == identity) ReplayFleetGrant();
        return;
    }
    long grant = payload.Get("Fleet", "grant").ToInt64(0);
    if (grant <= 0) return;
    bool finished = fleetState.Traffic.Completed(identity, request);
    if (!finished)
    {
        if (fleetState.Traffic.Owner != identity || fleetState.Traffic.OwnerRequest != request || fleetState.Traffic.GrantId != grant
            || payload.Get("Fleet", "pilotGrant").ToInt64(0) != -grant) return;
        var proof = payload.Get("Fleet", "proof").ToString("");
        bool physicallyDocked = FleetConnected(slot);
        bool valid = proof == "dock" && physicallyDocked
            || proof == "plane" && payload.Get("Fleet", "area").ToBoolean(false) && FleetPlaneArrivalAllowed(slot, payload)
            || proof == "undocked" && !physicallyDocked && fleetState.Traffic.OwnerKind == "Depart";
        if (!valid) return;
    }
    if (!fleetState.Release(identity, source, request, grant)) return;
    if (!finished) SaveState();
    var ack = new MyIni(); ack.Set("Fleet", "identity", identity); ack.Set("Fleet", "request", request);
    ack.Set("Fleet", "grant", grant); ack.Set("Fleet", "pilotEpoch", epoch);
    SendFleetPacket(source, "released", ack);
}
bool FleetPlaneArrivalAllowed(MinerSlot slot, MyIni payload)
{
    FleetTraffic traffic = fleetState.Traffic;
    if (traffic.OwnerKind != "Plane" && traffic.OwnerKind != "Depart" && traffic.OwnerKind != "Deploy") return false;
    int ordinal = payload.Get("Fleet", "plane").ToInt32(0), expected = 1;
    var scope = traffic.OwnerScope.Split('/');
    if (traffic.OwnerKind != "Deploy" && (scope.Length < 3 || !int.TryParse(scope[scope.Length - 2], out expected))) return false;
    if (ordinal != expected || ordinal <= 0) return false;
    // A verified arrival retires an existing corridor grant even after its mining ledger was discarded.
    if (!fullAutoEnabled || fleetWork == null && (fleetPhase == FleetPhase.Resetting || fleetPhase == FleetPhase.Securing)) return true;
    if (fleetWork == null || !slot.FleetPathStarted || !slot.FleetRouteAck) return false;
    return FleetHasWork(slot.Fleet.Identity, ordinal);
}
