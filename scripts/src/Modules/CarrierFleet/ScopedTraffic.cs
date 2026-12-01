// Stage shares a transport message with the serial Dock Pose 2 handoff.
// A scoped Stage is keyed to the exact queued request and the current lead grant.
string fleetScopedStage = "";
long scopedCandidateOrder;
void ClearFleetScopedStageForReset() { fleetScopedStage = ""; scopedCandidateOrder = 0; }

void UpdateScopedFleetTraffic()
{
    if (!fullAutoEnabled || fleetPhase != FleetPhase.Mining || fleetWork == null || fleetState.Traffic.Owner == "") return;
    var traffic = fleetState.Traffic;
    var lead = FindFleetSlot(traffic.Owner);
    const double radius = 30;
    if (!ScopedLeadOwnsGrant(lead, traffic)) return;
    bool returning = traffic.OwnerKind == "Return";
    bool departing = traffic.OwnerKind == "Plane" || traffic.OwnerKind == "Depart" || traffic.OwnerKind == "Deploy";
    if (!returning && !departing) return;
    var dock = FleetDockPose2();
    bool allowDeploy = departing && lead.ScopedTrafficClear == traffic.GrantId && lead.FleetPathStarted
        && lead.FleetCompletedPlanes == 0 && lead.StatusPlane <= 1
        && Vector3D.DistanceSquared(lead.ScopedTrafficPosition, dock) > (100 + radius) * (100 + radius);
    if (!lead.FleetRouteAck || traffic.Stage != null && (traffic.StageLead != traffic.Owner || !ScopedTrafficStage(traffic.Stage))) return;
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || bridge.Get("EMMA3", "fleetAssignmentMission").ToString("") != fleetWork.Mission) return;
    var next = traffic.Stage;
    if (next == null)
    {
        Func<FleetTraffic.Trip, bool> eligible = trip => ScopedCandidateEligible(trip, allowDeploy) && ScopedPathHash(bridge, trip.Miner) != "";
        next = traffic.FirstQueued(trip => trip.Order >= scopedCandidateOrder && eligible(trip)) ?? traffic.FirstQueued(eligible);
        if (next == null) return;
        if (bridge.Get("EMMA3","trafficGeometryState").ToString("") == "held"
            && bridge.Get("EMMA3","trafficGeometryResponse").ToString("") == ScopedGeometryKey(next))
        {
            long deniedOrder = next.Order;
            next = traffic.FirstQueued(trip => trip.Order > deniedOrder && eligible(trip)) ?? traffic.FirstQueued(eligible);
        }
        scopedCandidateOrder = next.Order;
    }
    else if (next.Kind == "Return" ? !ScopedCandidateEligible(next, false) : !allowDeploy || !LiveMiner(FindFleetSlot(next.Miner))) return;
    var follower = FindFleetSlot(next.Miner);
    var leadHash = ScopedPathHash(bridge, traffic.Owner);
    var nextHash = ScopedPathHash(bridge, next.Miner);
    if (leadHash == "" || nextHash == "") return;
    string key = ScopedGeometryKey(next);
    if (ScopedGeometryApproved(bridge, next))
    {
        if (traffic.Stage == null && traffic.StageNext(traffic.Owner, traffic.GrantId, next.Kind, trip => trip == next, true))
        {
            fleetScopedStage = next.Miner + "/" + next.Request;
            fleetGrantReplay = 0;
            SaveState();
            ScriptLog("Scoped outer approach for " + next.Miner + " behind " + traffic.Owner + "; grant " + traffic.GrantId + ".");
        }
    }
    const string section = "EMMA3";
    bridge.Set(section, "trafficGeometryRequest", key);
    bridge.Set(section, "trafficGeometryLive", true);
    bridge.Set(section, "trafficGeometryMission", fleetWork.Mission);
    bridge.Set(section, "trafficLead", traffic.Owner);
    bridge.Set(section, "trafficFollower", next.Miner);
    bridge.Set(section, "trafficFollowerRequest", next.Request);
    bridge.Set(section, "trafficLeadHash", leadHash);
    bridge.Set(section, "trafficFollowerHash", nextHash);
    bridge.Set(section, "trafficLeadDirection", returning ? "return" : "depart");
    bridge.Set(section, "trafficFollowerDirection", next.Kind == "Return" ? "return" : "depart");
    bridge.Set(section, "trafficDockPose", V3ToString(dock));
    bridge.Set(section, "trafficLeadPosition", V3ToString(lead.ScopedTrafficPosition));
    bridge.Set(section, "trafficFollowerPosition", V3ToString(follower.ScopedTrafficPosition));
    bridge.Set(section, "trafficGeometryObservedUtc", DateTime.UtcNow.Ticks);
    bridge.Set(section, "trafficLeadRadius", radius);
    bridge.Set(section, "trafficFollowerRadius", radius);
    bridge.Set(section, "trafficSpeedVersion", 2);
    bridge.Set(section, "trafficFollowerSpeed", 10);
    bridge.Set(section, "trafficFollowerBraking", 0.5);
    WriteEmma3Bridge(bridge);
}
bool ScopedCandidateEligible(FleetTraffic.Trip trip, bool allowDeploy)
{
    var slot = FindFleetSlot(trip.Miner);
    if (trip.Kind == "Return") return ScopedTrafficContact(slot) && slot.FleetRouteAck && FleetBorderGrant(trip.Miner, trip.Kind, trip.Scope, false);
    return allowDeploy && trip.Kind == "Deploy" && LiveMiner(slot) && FleetTripEligible(trip);
}
bool ScopedLeadOwnsGrant(MinerSlot lead, FleetTraffic traffic)
{
    return ScopedTrafficContact(lead) && issuedEpoch > 0 && issuedGrant == traffic.GrantId
        && lead.FleetPilotEpoch == issuedEpoch && lead.FleetPilotGrant == issuedGrant;
}
bool ScopedTrafficContact(MinerSlot slot)
{
    return LiveMiner(slot) && slot.StatusAgeSeconds <= 3 && slot.ScopedTrafficPositionValid && slot.Fleet.StoredBay < 0;
}
string ScopedPathHash(MyIni bridge, string miner)
{
    for (int i = 0; i < 4; i++) if (bridge.Get("EMMA3", "fleetAssignment" + i).ToString("") == miner)
        return bridge.Get("EMMA3", "fleetPathHash" + i).ToString("");
    return "";
}
string ScopedGeometryKey(FleetTraffic.Trip next)
{
    var t = fleetState.Traffic;
    return fleetBoot + "|" + t.Owner + "|" + t.GrantId + "|" + next.Miner + "|" + next.Request;
}
bool ScopedGeometryApproved(MyIni bridge, FleetTraffic.Trip next)
{
    const string section = "EMMA3";
    long now = DateTime.UtcNow.Ticks;
    long age = now - bridge.Get(section, "trafficGeometryCheckedUtc").ToInt64(0);
    long sourceAge = now - bridge.Get(section, "trafficGeometryProofObserved").ToInt64(0);
    Vector3D dock;
    if (fleetWork == null || bridge.Get(section, "fleetAssignmentMission").ToString("") != fleetWork.Mission) return false;
    string expectedPlan = fleetWork.Mission + "|" + ScopedPathHash(bridge, fleetState.Traffic.Owner) + "|" + ScopedPathHash(bridge, next.Miner);
    return bridge.Get(section, "trafficGeometryProofPlan").ToString("") == expectedPlan && age >= 0 && age <= 2 * TimeSpan.TicksPerSecond && sourceAge >= 0 && sourceAge <= 2 * TimeSpan.TicksPerSecond
        && bridge.Get(section, "trafficGeometryState").ToString("") == "clear"
        && bridge.Get(section, "trafficGeometryRequest").ToString("") == ScopedGeometryKey(next)
        && bridge.Get(section, "trafficGeometryResponse").ToString("") == ScopedGeometryKey(next)
        && TryParseV3(bridge.Get(section, "trafficGeometryProofDock").ToString(""), out dock)
        && Vector3D.DistanceSquared(dock, FleetDockPose2()) <= .01;
}
bool WriteScopedFleetPermit(FleetTraffic.Trip next, MyIni reply)
{
    var traffic = fleetState.Traffic;
    if (!ScopedTrafficStage(next) || traffic.Stage != next || traffic.Owner == "" || traffic.StageLead != traffic.Owner
        || !ScopedLeadOwnsGrant(FindFleetSlot(traffic.Owner), traffic) || next.Kind == "Return" && !ScopedTrafficContact(FindFleetSlot(next.Miner))) return false;
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || !ScopedGeometryApproved(bridge, next)) return false;
    if (next.Kind != "Return") return next.Kind == "Deploy";
    string route = bridge.Get("EMMA3", "trafficReturnRoute").ToString("");
    double braking = bridge.Get("EMMA3", "trafficReturnBraking").ToDouble(0);
    if (route.Length == 0 || route.Length > 7000 || !(braking > 0 && braking < 10000)
        || bridge.Get("EMMA3", "trafficReturnBrakingProof").ToString("") != ScopedGeometryKey(next) + "|" + bridge.Get("EMMA3", "trafficGeometryCheckedUtc").ToString("")) return false;
    reply.Set("Fleet", "returnSpeedVersion", 2);
    reply.Set("Fleet", "returnRoute", route + "|b:" + braking.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    return true;
}
