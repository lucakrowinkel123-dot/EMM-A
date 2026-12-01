const string BridgeSection = "EMMA3";
const string RunSection = "Haul";
readonly MyIni bridge = new MyIni();
readonly List<IMyTerminalBlock> matches = new List<IMyTerminalBlock>();
readonly List<string> route = new List<string>();
IMyRemoteControl remote;
IMyProgrammableBlock commander;
IMyShipConnector stationConnector, serviceConnector;
IMyTimerBlock timer;
string carrier = "", fault = "", phase, serial = "", plan = "", previousReceipt = "", hold = "";
int index, legSent, lastGain, tick, transfer, nextHardwareLookup, stationMinerIndex;
string stationMinerRoster = "";
double bestDistance = double.PositiveInfinity;
bool resume, homeResumeSent;
string homeOriginalOrigin = "", homeTripDestination = "", homeBerthPlan = "", homeReplanOrigin = "", homeOriginalResponse = "";
long homeReplanRequest;
bool homeRolling, homeForwardBack;
int homeCheckpointVersion;
readonly long runtimeEpoch = DateTime.UtcNow.Ticks;
long runtimeSamples;
double runtimeAverage;

void InitializeHauling()
{
    carrier = HaulingCarrierName();
    if (carrier.Length == 0) { fault = "Missing Carrier name."; return; }
    var saved = new MyIni();
    if (!ReadHaulingCheckpoint(saved)) return;
    phase = saved.Get(RunSection, "phase").ToString();
    serial = saved.Get(RunSection, "serial").ToString();
    plan = saved.Get(RunSection, "plan").ToString();
    hold = saved.Get(RunSection, "hold").ToString();
    previousReceipt = saved.Get(RunSection, "priorReceipt").ToString();
    index = saved.Get(RunSection, "index").ToInt32(-1);
    transfer = saved.Get(RunSection, "transfer").ToInt32(-1);
    stationMinerIndex = saved.Get(RunSection, "minerIndex").ToInt32(0);
    stationMinerRoster = saved.Get(RunSection, "minerRoster").ToString("");
    homeCheckpointVersion = saved.Get(RunSection, "rollingVersion").ToInt32(0);
    homeOriginalOrigin = saved.Get(RunSection, "origin").ToString();
    homeTripDestination = saved.Get(RunSection, "destination").ToString();
    homeBerthPlan = saved.Get(RunSection, "berthPlan").ToString();
    homeOriginalResponse = saved.Get(RunSection, "originalResponse").ToString();
    homeReplanOrigin = saved.Get(RunSection, "replanOrigin").ToString();
    homeReplanRequest = saved.Get(RunSection, "replan").ToInt64(0);
    homeRolling = saved.Get(RunSection, "rolling").ToBoolean(false);
    homeForwardBack = saved.Get(RunSection, "forwardBack").ToBoolean(false);
    Vector3D checkedPoint;
    if (homeCheckpointVersion != 0 && (homeCheckpointVersion != 1 || !ReadVec(homeOriginalOrigin, out checkedPoint)
        || !ReadVec(homeTripDestination, out checkedPoint) || homeBerthPlan.Length == 0 || homeOriginalResponse.Length == 0
        || homeReplanRequest < 0 || homeReplanRequest > 0 && !ReadVec(homeReplanOrigin, out checkedPoint))
        || (phase == "replanOut" || phase == "replanBack") && (homeCheckpointVersion != 1 || !homeRolling))
        fault = "Preserve the invalid Fleet checkpoint.";
    if (phase != "out" && phase != "dock" && phase != "transfer" && phase != "miners" && phase != "back" && phase != "replanOut" && phase != "replanBack"
        || serial.Length == 0 || plan.Length == 0 || index < 0 || transfer < 0)
        fault = "Preserve the invalid Fleet checkpoint.";
}

void SaveHauling()
{
    if (fault.Length != 0) return;
    if (string.IsNullOrEmpty(phase)) { WriteHaulingCheckpoint(""); return; }
    var saved = new MyIni();
    saved.Set(RunSection, "phase", phase);
    saved.Set(RunSection, "serial", serial);
    saved.Set(RunSection, "plan", plan);
    saved.Set(RunSection, "hold", hold);
    saved.Set(RunSection, "priorReceipt", previousReceipt);
    saved.Set(RunSection, "index", index);
    saved.Set(RunSection, "transfer", transfer);
    saved.Set(RunSection, "minerIndex", stationMinerIndex);
    saved.Set(RunSection, "minerRoster", stationMinerRoster);
    if (homeCheckpointVersion == 1)
    {
        saved.Set(RunSection, "rollingVersion", 1);
        saved.Set(RunSection, "origin", homeOriginalOrigin);
        saved.Set(RunSection, "destination", homeTripDestination);
        saved.Set(RunSection, "berthPlan", homeBerthPlan);
        saved.Set(RunSection, "originalResponse", homeOriginalResponse);
        saved.Set(RunSection, "replanOrigin", homeReplanOrigin);
        saved.Set(RunSection, "replan", homeReplanRequest);
        saved.Set(RunSection, "rolling", homeRolling);
        saved.Set(RunSection, "forwardBack", homeForwardBack);
    }
    WriteHaulingCheckpoint(saved.ToString());
}

void UpdateHauling(string argument)
{
    runtimeSamples++;
    runtimeAverage += (Runtime.LastRunTimeMs - runtimeAverage) / Math.Min(runtimeSamples, 60);
    try { Step(argument); }
    finally { if (runtimeSamples % 6 == 0) PublishRuntime(); }
}

string haulNotice = "";
void HaulNotice(string message) { haulNotice = message; }
void Step(string argument)
{
    haulNotice = homeFlightNotice = "";
    tick++;
    if (fault.Length != 0) { HaulNotice(fault); return; }
    if (tick < nextHardwareLookup && string.IsNullOrEmpty(argument)) return;
    if (!FindHardware())
    {
        nextHardwareLookup = tick + 6;
        HaulNotice("Fleet requires its Carrier controls and bridge.");
        return;
    }
    if (!bridge.TryParse(timer.CustomData)) { HaulNotice("Invalid Carrier Plugin Bridge."); return; }
    string command = (argument ?? "").Trim().ToLowerInvariant();
    bool active = !string.IsNullOrEmpty(phase);
    if (command == "stop" && active) { Hold("Fleet Stop requested."); return; }
    if (command == "cancel")
    {
        if (phase == "transfer" || bridge.Get(BridgeSection, "stationTransferTicket").ToString().Length != 0
            || stationConnector.Status == MyShipConnectorStatus.Connected)
        { HaulNotice("Finish the docked transfer before cancelling."); return; }
        if (active && (!Still() || !RunHomeCommanderAction("stop")))
        { Hold("Stop the Carrier before cancelling the Home trip."); return; }
        phase = "";
        ClearRun("cancelled");
        HaulNotice("Home trip cancelled.");
        return;
    }
    if (!active && command.Length == 0) ContinueRejoinedCarrier();
    bool full = bridge.Get(BridgeSection, "homeHaulEnabled").ToBoolean(false)
        && bridge.Get(BridgeSection, "homeStartAtFull").ToBoolean(false)
        && (bridge.Get(BridgeSection, "homeLoadState").ToString() == "full" || bridge.Get(BridgeSection, "homeHandoff").ToBoolean(false))
        && bridge.Get(BridgeSection, "homeRunRouteUsed").ToString() != bridge.Get(BridgeSection, "homeRouteResponse").ToString();
    if (!active && (command == "home" || command.Length == 0 && full)) { StartHome(); if (string.IsNullOrEmpty(phase)) return; }
    if (string.IsNullOrEmpty(phase)) { HaulNotice("No Home trip is active."); return; }

    bool replanning = phase == "replanOut" || phase == "replanBack";
    if (!replanning && (!ReadRoute() || index >= route.Count || plan != CurrentPlan()))
    { Hold("The saved berth or route changed."); return; }
    if (command == "resume" && phase == "miners")
    {
        bridge.Delete(BridgeSection, "homeMinerServiceError");
        WriteBridge();
        RunHomeCommanderAction("resume");
    }
    if (command == "resume") { hold = ""; resume = true; homeResumeSent = false; legSent = lastGain = 0; bestDistance = double.PositiveInfinity; SaveHauling(); }
    if (hold.Length > 0) { HaulNotice(hold); return; }
    if (!bridge.Get(BridgeSection, "allowMovement").ToBoolean(false)
        || (phase == "miners" ? bridge.Get(BridgeSection, "autonomousMining").ToBoolean(true) || !CorrectStation() || !Still() : !Secured()))
    { Hold("Verify Allow movement, AM off and all Miners stored."); return; }
    if (homeCheckpointVersion == 1 && (homeBerthPlan != CurrentBerthPlan() || homeOriginalResponse != bridge.Get(BridgeSection, "homeRouteResponse").ToString()))
    { Hold("The saved berth or route changed."); return; }
    PublishRun();
    if (replanning) PumpHomeReplan();
    else if (phase == "out" || phase == "back") PumpFlight();
    else if (phase == "dock") PumpDock();
    else if (phase == "transfer") PumpTransfer();
    else if (phase == "miners") PumpStationMiners();
    if (hold.Length > 0) HaulNotice(hold);
    else if (homeFlightNotice.Length > 0) HaulNotice(homeFlightNotice);
    else if (!string.IsNullOrEmpty(phase)) HaulNotice(bridge.Get(BridgeSection, "homeRunState").ToString() + " | waypoint " + index + "/" + (route.Count - 1));
    else HaulNotice("Home trip finished.");
}

int nextReconnect;
void ContinueRejoinedCarrier()
{
    if (tick < nextReconnect || !bridge.Get(BridgeSection, "allowMovement").ToBoolean(false)
        || !bridge.Get(BridgeSection, "autonomousMining").ToBoolean(false)) return;
    string request = bridge.Get(BridgeSection, "rejoinRequest").ToString();
    if (request.Length != 32 || request != bridge.Get(BridgeSection, "rejoinContinue").ToString()
        || request + "1" != bridge.Get(BridgeSection, "rejoinProof").ToString()) return;
    long age = DateTime.UtcNow.Ticks - bridge.Get(BridgeSection, "rejoinCheckedUtc").ToInt64(0);
    if (age < -20000000 || age > 60000000) return;
    var seat = Exact<IMyShipController>(bridge.Get(BridgeSection, "rejoinSeat").ToString(), true);
    if (seat == null || !seat.IsUnderControl) return;
    nextReconnect = tick + 30;
    RunHomeCommanderAction("rejoin");
}

bool FindHardware()
{
    if (timer != null && !timer.Closed && commander != null && !commander.Closed && remote != null && !remote.Closed
        && stationConnector != null && !stationConnector.Closed && serviceConnector != null && !serviceConnector.Closed
        && timer.CubeGrid == Me.CubeGrid && commander.CubeGrid == Me.CubeGrid && stationConnector.CubeGrid == Me.CubeGrid
        && serviceConnector.CubeGrid == Me.CubeGrid && remote.CubeGrid == Me.CubeGrid
        && stationConnector.CustomName == carrier + " Station Connector" && timer.CustomName == carrier + " Plugin Bridge") return true;
    timer = Exact<IMyTimerBlock>("Plugin Bridge");
    commander = Exact<IMyProgrammableBlock>("Prog. Block (Commander)");
    remote = Exact<IMyRemoteControl>("Remote Control");
    stationConnector = Exact<IMyShipConnector>("Station Connector");
    serviceConnector = Exact<IMyShipConnector>("Connector (Hangar)");
    return timer != null && commander != null && remote != null && stationConnector != null && serviceConnector != null;
}

T Exact<T>(string suffix, bool fullName = false) where T : class, IMyTerminalBlock
{
    string name = fullName ? suffix : carrier + " " + suffix;
    matches.Clear();
    GridTerminalSystem.GetBlocksOfType<IMyTerminalBlock>(matches,
        block => !block.Closed && block.CubeGrid == Me.CubeGrid && block.CustomName == name && block is T);
    return matches.Count == 1 ? matches[0] as T : null;
}

bool Secured()
{
    if (!HaulingFleetVerified() || bridge.Get(BridgeSection, "autonomousMining").ToBoolean(true) || serviceConnector.Status == MyShipConnectorStatus.Connected)
        return false;
    int members = bridge.Get(BridgeSection, "fleetCount").ToInt32(-1);
    if (members < 1 || members > 4) return false;
    for (int i = 0; i < members; i++) if (!bridge.Get(BridgeSection, "fleetStored" + i).ToBoolean(false)) return false;
    return true;
}

void StartHome()
{
    Vector3D origin;
    if (!Secured()) { HaulNotice("Home held. Switch AM off, store the Miners and clear the hangar connector."); return; }
    if (!Still()) { HaulNotice("Home held. Stop carrier motion first."); return; }
    if (stationConnector.Status == MyShipConnectorStatus.Connected) { HaulNotice("Home held. The station connector is already connected."); return; }
    if (!bridge.Get(BridgeSection, "allowMovement").ToBoolean(false)) { HaulNotice("Home held. Enable Allow movement."); return; }
    if (bridge.Get(BridgeSection, "homeRouteRequest").ToInt32() != bridge.Get(BridgeSection, "homeRouteResponse").ToInt32()
        || !ReadRoute() || !ReadVec(route[0], out origin)) { HaulNotice("Home held. Waiting for a valid station route preview."); return; }
    if (Vector3D.DistanceSquared(origin, remote.GetPosition()) > 25) { HaulNotice("Home held. The carrier is more than 5 m from the route origin."); return; }
    homeRolling = bridge.Get(BridgeSection, "homeRouteDirection").ToString() == "out";
    homeOriginalOrigin = route[0];
    homeTripDestination = bridge.Get(BridgeSection, "homeRouteDestination").ToString();
    if (homeTripDestination.Length == 0 && !bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false)) homeTripDestination = route[route.Count - 3];
    Vector3D destination;
    if (!ReadVec(homeTripDestination, out destination)) { HaulNotice("Home held. Missing stable route destination."); return; }
    homeBerthPlan = CurrentBerthPlan();
    homeOriginalResponse = bridge.Get(BridgeSection, "homeRouteResponse").ToString();
    homeReplanRequest = 0; homeReplanOrigin = ""; homeForwardBack = false; homeCheckpointVersion = 1;
    resume = homeResumeSent = false;
    phase = "out";
    serial = DateTime.UtcNow.Ticks.ToString();
    plan = CurrentPlan();
    index = 1;
    hold = previousReceipt = "";
    transfer = legSent = lastGain = stationMinerIndex = 0;
    stationMinerRoster = "";
    bestDistance = double.PositiveInfinity;
    bridge.Set(BridgeSection, "homeRunRouteUsed", bridge.Get(BridgeSection, "homeRouteResponse").ToString());
    SaveHauling();
    PublishRun();
}

bool ReadRoute()
{
    route.Clear();
    int count = bridge.Get(BridgeSection, "homeWaypointCount").ToInt32(0);
    bool partial = bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false);
    bool inbound = bridge.Get(BridgeSection, "homeRouteDirection").ToString() == "back";
    if (bridge.Get(BridgeSection, "homeRouteMode").ToString() == "hops-v1")
    {
        int outside = bridge.Get(BridgeSection, "homeOutsideIndex").ToInt32(-1);
        if ((!partial && !inbound && outside < 0) || outside >= count - 1 || outside < -1) return false;
    }
    if (count < 2 || count > 128 || bridge.Get(BridgeSection, "homeRouteMode").ToString() == "direct-v1" && count != 2 || bridge.Get(BridgeSection, "homeRouteState").ToString() != "preview"
        || bridge.Get(BridgeSection, "homeRouteResponse").ToInt32(0) <= 0) return false;
    for (int i = 0; i < count; i++) route.Add(bridge.Get(BridgeSection, "homeWaypoint" + i).ToString());
    if (!partial && !inbound)
    {
        route.Add(bridge.Get(BridgeSection, "homeDockPose1").ToString());
        route.Add(bridge.Get(BridgeSection, "homeDockFinal").ToString());
    }
    Vector3D ignored;
    foreach (string point in route) if (!ReadVec(point, out ignored)) return false;
    return ReadVec(bridge.Get(BridgeSection, "homeDockRemoteUp").ToString(), out ignored)
        && ReadVec(bridge.Get(BridgeSection, "homeDockRemoteForward").ToString(), out ignored);
}

bool DirectHaulTransit()
{
    return bridge.Get(BridgeSection, "homeRouteMode").ToString() == "direct-v1" && route.Count == 4
        && (phase == "out" && index == 1 || phase == "back" && index == 0);
}

string CurrentPlan()
{
    var stamp = new StringBuilder(2048);
    string mode = bridge.Get(BridgeSection, "homeRouteMode").ToString();
    if (mode.Length > 0) stamp.Append(mode).Append('|');
    if (mode == "hops-v1" && bridge.ContainsKey(BridgeSection, "homeHopClearance"))
        stamp.Append("turnClearance=").Append(bridge.Get(BridgeSection, "homeHopClearance").ToString()).Append('|');
    if (mode == "hops-v1" && bridge.ContainsKey(BridgeSection, "homeLastAsteroidIndex"))
        stamp.Append("lastAsteroid=").Append(bridge.Get(BridgeSection, "homeLastAsteroidIndex").ToString()).Append('|');
    foreach (string key in new[] { "homeRouteResponse", "homeOutsideIndex", "homeBerth", "homeStationName", "homeStationConnector",
        "homeBerthPosition", "homeBerthForward", "homeBerthUp", "homeDockRemoteForward", "homeDockRemoteUp" })
        stamp.Append(bridge.Get(BridgeSection, key).ToString()).Append('|');
    if (bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false)) stamp.Append("partial|");
    foreach (string key in new[] { "homeRouteDirection", "homeRouteDestination", "homeRouteStrategy" })
        if (bridge.ContainsKey(BridgeSection, key)) stamp.Append(key).Append('=').Append(bridge.Get(BridgeSection, key).ToString()).Append('|');
    if (bridge.ContainsKey(BridgeSection, "homeRouteReplanSerial") && bridge.Get(BridgeSection, "homeRouteReplanSerial").ToString() == serial)
        stamp.Append("replan=").Append(bridge.Get(BridgeSection, "homeReplanResponse").ToString()).Append('|');
    foreach (string point in route) stamp.Append(point).Append('|');
    return stamp.ToString();
}

string CurrentBerthPlan()
{
    var stamp = new StringBuilder();
    foreach (string key in new[] { "homeBerth", "homeStationName", "homeStationConnector", "homeBerthPosition", "homeBerthForward", "homeBerthUp", "homeDockRemoteForward", "homeDockRemoteUp", "homeDockPose1", "homeDockFinal" })
        stamp.Append(bridge.Get(BridgeSection, key).ToString()).Append('|');
    return stamp.ToString();
}

string HomeLegKey()
{
    return serial + "|" + (bridge.Get(BridgeSection, "homeRouteStrategy").ToString().Length > 0
        ? bridge.Get(BridgeSection, "homeReplanResponse").ToInt64(0) + "|" : "") + index + "|" + route[index];
}

void BeginHomeReplan()
{
    phase = phase == "back" ? "replanBack" : "replanOut";
    homeReplanRequest = 0; homeReplanOrigin = "";
    resume = homeResumeSent = false;
    legSent = lastGain = 0; bestDistance = double.PositiveInfinity;
    bridge.Delete(BridgeSection, "homeLegRequest");
    bridge.Delete(BridgeSection, "homeLegClear");
    bridge.Set(BridgeSection, "homeReplanStopped", false);
    SaveHauling(); PublishRun();
    PumpHomeReplan();
}

void PumpHomeReplan()
{
    bridge.Set(BridgeSection, "homeReplanStopped", false);
    if (!Still())
    {
        RunHomeCommanderAction("home-replan-pause");
        homeFlightNotice = "Stopping before checking the next route segment.";
        WriteBridge(); return;
    }
    if (!RunHomeCommanderAction("home-replan-ready"))
    {
        RunHomeCommanderAction("home-replan-stop");
        homeFlightNotice = "Waiting for the stopped flight acknowledgement.";
        WriteBridge(); return;
    }
    if (homeReplanRequest == 0)
    {
        long prior = Math.Max(bridge.Get(BridgeSection, "homeReplanRequest").ToInt64(0), bridge.Get(BridgeSection, "homeReplanResponse").ToInt64(0));
        if (prior < 0 || prior == long.MaxValue) { Hold("Home route sequence exhausted."); return; }
        homeReplanRequest = prior + 1;
        var at = remote.GetPosition();
        homeReplanOrigin = at.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + at.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + at.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        SaveHauling();
    }
    bool inbound = phase == "replanBack";
    string direction = inbound ? "back" : "out";
    string destination = inbound ? homeOriginalOrigin : homeTripDestination;
    bridge.Set(BridgeSection, "homeReplanRequest", homeReplanRequest);
    bridge.Set(BridgeSection, "homeReplanOrigin", homeReplanOrigin);
    bridge.Set(BridgeSection, "homeReplanSerial", serial);
    bridge.Set(BridgeSection, "homeReplanDirection", direction);
    bridge.Set(BridgeSection, "homeReplanDestination", destination);
    bridge.Set(BridgeSection, "homeReplanStopped", true);
    WriteBridge();
    if (bridge.Get(BridgeSection, "homeReplanResponse").ToInt64(0) != homeReplanRequest
        || bridge.Get(BridgeSection, "homeRouteReplanSerial").ToString() != serial
        || bridge.Get(BridgeSection, "homeRouteDirection").ToString() != direction
        || bridge.Get(BridgeSection, "homeRouteDestination").ToString() != destination || !ReadRoute()) return;
    Vector3D start, requested, goal, end;
    if (!ReadVec(route[0], out start) || !ReadVec(homeReplanOrigin, out requested)
        || Vector3D.DistanceSquared(start, requested) > 25 || Vector3D.DistanceSquared(start, remote.GetPosition()) > 25) return;
    int goalIndex = inbound || bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false) ? route.Count - 1 : route.Count - 3;
    if (!ReadVec(destination, out goal) || !ReadVec(route[goalIndex], out end)
        || !bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false) && Vector3D.DistanceSquared(goal, end) > 0.01) return;
    phase = inbound ? "back" : "out";
    resume = homeResumeSent = false;
    homeForwardBack = inbound;
    index = 1; plan = CurrentPlan();
    legSent = lastGain = 0; bestDistance = double.PositiveInfinity;
    bridge.Delete(BridgeSection, "homeLegRequest"); bridge.Delete(BridgeSection, "homeLegClear");
    bridge.Delete(BridgeSection, "homeLegObstructed"); bridge.Delete(BridgeSection, "homeLegCheckedUtc");
    bridge.Set(BridgeSection, "homeReplanStopped", false);
    SaveHauling(); PublishRun();
}

string homeFlightNotice = "", previousAvoidState = "";
Vector3D homeAvoidPosition, homeAvoidFacing;
void PumpFlight()
{
    Vector3D point;
    if (!ReadVec(route[index], out point)) { Hold("Invalid saved flight point."); return; }
    string failure;
    string flight = HomePilotLegState(out failure);
    if (flight.Length > 0 && legSent == 0) legSent = lastGain = tick;
    if (failure.Length > 0 && !resume) { Hold(failure); return; }
    if (!ClearLeg()) return;
    if (stationConnector.Status == MyShipConnectorStatus.Connected)
    {
        if (phase != "back" || !CorrectStation()) { Hold("A station connector is occupied."); return; }
        stationConnector.Disconnect();
        return;
    }

    if (resume && !homeResumeSent) homeResumeSent = RunHomeCommanderAction("resume");
    if (flight.Length > 0 && homeResumeSent) resume = false;
    double distance = Vector3D.Distance(point, remote.GetPosition());
    if (flight.StartsWith("avoiding ", StringComparison.Ordinal))
    {
        homeFlightNotice = flight.Substring(9);
        var facing = remote.WorldMatrix.Forward;
        if (previousAvoidState != flight || Vector3D.DistanceSquared(homeAvoidPosition, remote.GetPosition()) > 1
            || Vector3D.Dot(facing, homeAvoidFacing) < 0.9998)
        {
            lastGain = tick;
            homeAvoidPosition = remote.GetPosition();
            homeAvoidFacing = facing;
            previousAvoidState = flight;
        }
        if (tick - lastGain > 720) Hold(homeFlightNotice.StartsWith("Thrust ", StringComparison.Ordinal) ? homeFlightNotice : "Asteroid avoidance made no progress for two minutes.");
        bestDistance = distance;
        return;
    }
    previousAvoidState = "";
    if (flight == "aligning") { lastGain = tick; bestDistance = distance; return; }
    if (flight.Length == 0 && distance <= (index == route.Count - 1 ? 2.5 : 4.0) && Still())
    {
        resume = false;
        legSent = lastGain = 0;
        bestDistance = double.PositiveInfinity;
        if (homeRolling && (bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false) && index == route.Count - 1
            || phase == "back" && !homeForwardBack && index == route.Count - 3))
        { BeginHomeReplan(); return; }
        if (phase == "out" && index == route.Count - 1) phase = "dock";
        else if (phase == "back" && (homeForwardBack ? index == route.Count - 1 : index == 0))
        {
            bool restart = bridge.Get(BridgeSection, "homeResumeMining").ToBoolean(false);
            phase = "";
            ClearRun("complete");
            if (restart) RunHomeCommanderAction("fullauto");
            return;
        }
        else index += phase == "back" && !homeForwardBack ? -1 : 1;
        SaveHauling();
        return;
    }
    if (distance < bestDistance - 0.5) { bestDistance = distance; lastGain = tick; }
    if (legSent > 0)
    {
        if (tick - lastGain > 720) Hold("Carrier flight made no progress for two minutes.");
        return;
    }
    string axes = "Faceup,Faceforward";
    if (!bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false) && !homeForwardBack && index >= route.Count - 3 && !DirectHaulTransit())
        axes = bridge.Get(BridgeSection, "homeDockRemoteUp").ToString().Replace(':', ',') + ","
            + bridge.Get(BridgeSection, "homeDockRemoteForward").ToString().Replace(':', ',');
    if (RunHomeCommanderAction("Nav;GPS:Haul:" + route[index] + ":|" + axes))
    { resume = false; legSent = lastGain = tick; bestDistance = distance; }
}

bool ClearLeg()
{
    if (homeRolling && (phase == "out" || phase == "back") && bridge.Get(BridgeSection, "homeLegObstructed").ToBoolean(false))
    { BeginHomeReplan(); return false; }
    string key = HomeLegKey();
    if (bridge.Get(BridgeSection, "homeLegRequest").ToString() != key)
    {
        bridge.Set(BridgeSection, "homeLegRequest", key);
        bridge.Delete(BridgeSection, "homeLegHold");
        bridge.Delete(BridgeSection, "homeLegClear");
        homeFlightNotice = "Waiting for the plugin to check the station corridor.";
        WriteBridge();
        return false;
    }
    long age = DateTime.UtcNow.Ticks - bridge.Get(BridgeSection, "homeLegCheckedUtc").ToInt64(0);
    bool clear = bridge.Get(BridgeSection, "homeLegClear").ToString() == key && age >= -20000000 && age < 60000000;
    if (!clear)
    {
        homeFlightNotice = bridge.Get(BridgeSection, "homeLegHold").ToString();
        if (homeFlightNotice.Length == 0) homeFlightNotice = legSent > 0 ? "Station corridor confirmation expired." : "Waiting for the plugin to check the station corridor.";
        if (legSent > 0 && !resume) Hold(homeFlightNotice);
    }
    return clear;
}

void PumpDock()
{
    if (!ClearLeg()) return;
    if (stationConnector.Status == MyShipConnectorStatus.Connected)
    {
        if (!CorrectStation()) { Hold("Wrong connected station berth."); return; }
        previousReceipt = bridge.Get(BridgeSection, "stationTransferComplete").ToString();
        int prior = Math.Max(bridge.Get(BridgeSection, "stationTransferRequest").ToInt32(0), bridge.Get(BridgeSection, "stationTransferResponse").ToInt32(0));
        if (prior == int.MaxValue) { Hold("Station sequence exhausted."); return; }
        transfer = prior + 1;
        phase = "transfer";
        SaveHauling();
        return;
    }
    if (stationConnector.Status != MyShipConnectorStatus.Connectable || !CorrectStation() || !Still())
    { Hold("Station connector cannot latch at the recorded berth."); return; }
    stationConnector.Connect();
}

int nextReportReset;
void TryResetSettledStationReport(string ticket)
{
    if (tick < nextReportReset || !Still() || bridge.Get(BridgeSection, "stationTransferReset").ToString() != ticket) return;
    var transferTimer = Exact<IMyTimerBlock>("Station Transfer");
    var reportTimer = Exact<IMyTimerBlock>("INI Reports");
    if (transferTimer == null || reportTimer == null) return;
    var receipt = new MyIni();
    var report = new MyIni();
    const string section = "StationTransfer";
    if (!receipt.TryParse(transferTimer.CustomData) || !report.TryParse(reportTimer.CustomData)
        || receipt.Get(section, "receipt").ToString() != ticket || receipt.Get(section, "request").ToString() != ticket
        || receipt.Get(section, "station").ToString() != bridge.Get(BridgeSection, "homeStationName").ToString()
        || receipt.Get(section, "berth").ToString() != bridge.Get(BridgeSection, "homeBerth").ToString()
        || receipt.Get(section, "status").ToString() != "committed") return;
    const string saved = "state";
    int count = report.Get(saved, "reportCompleted").ToInt32(-1);
    string signature = count.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "|" + report.Get(saved, "miningTotals").ToString() + "|" + report.Get(saved, "asteroidReport").ToString();
    if (count < 0 || signature != bridge.Get(BridgeSection, "stationTransferReport").ToString()) return;
    nextReportReset = tick + 30;
    RunHomeCommanderAction("report reset");
}


void PumpTransfer()
{
    if (!CorrectStation() || stationConnector.Status != MyShipConnectorStatus.Connected)
    { Hold("Reconnect to the original berth before continuing transfer."); return; }
    int request = bridge.Get(BridgeSection, "stationTransferRequest").ToInt32(0);
    if (request < transfer)
    {
        bridge.Delete(BridgeSection, "stationTransferMessage");
        bridge.Set(BridgeSection, "stationTransferRequest", transfer);
        WriteBridge();
        return;
    }
    if (request != transfer) { Hold("Station Transfer request was replaced."); return; }
    if (bridge.Get(BridgeSection, "stationTransferResponse").ToInt32(0) != transfer) return;
    string ticket = bridge.Get(BridgeSection, "stationTransferTicket").ToString();
    if (ticket.Length != 0) { TryResetSettledStationReport(ticket); return; }
    string receipt = bridge.Get(BridgeSection, "stationTransferComplete").ToString();
    if (receipt.Length == 0 || receipt == previousReceipt) return;
    if (stationMinerRoster == "")
    {
        int count = bridge.Get(BridgeSection, "fleetCount").ToInt32(0);
        var visited = new HashSet<string>();
        var miners = new List<string>();
        for (int i = 0; i < count && i < 4; i++)
        {
            string identity = bridge.Get(BridgeSection, "fleetId" + i).ToString("");
            if (identity == "" || identity.IndexOf('|') >= 0 || !visited.Add(identity)) break;
            miners.Add(identity);
        }
        stationMinerRoster = miners.Count == count && count > 0 ? string.Join("|", miners) : "-";
    }
    if (stationMinerRoster != "-" && stationMinerIndex < stationMinerRoster.Split('|').Length)
        phase = "miners";
    else { phase = "back"; index = route.Count - 2; }
    SaveHauling();
}

void PumpStationMiners()
{
    string[] roster = stationMinerRoster.Split('|');
    if (stationMinerIndex < 0 || stationMinerIndex >= roster.Length)
    { Hold("Invalid saved station Miner service roster."); return; }
    string request = serial + "|" + stationMinerIndex + "|" + roster[stationMinerIndex];
    if (bridge.Get(BridgeSection, "homeMinerServiceRequest").ToString("") != request)
    {
        bridge.Set(BridgeSection, "homeMinerServiceRequest", request); WriteBridge(); return;
    }
    string failure = bridge.Get(BridgeSection, "homeMinerServiceError").ToString("");
    if (failure.StartsWith(request + "|", StringComparison.Ordinal))
    { Hold(failure.Substring(request.Length + 1)); return; }
    if (bridge.Get(BridgeSection, "homeMinerServiceDone").ToString("") != request || !Secured()) return;
    int prior = Math.Max(transfer, bridge.Get(BridgeSection, "stationTransferRequest").ToInt32(0));
    if (prior == int.MaxValue) { Hold("Station sequence exhausted."); return; }
    previousReceipt = bridge.Get(BridgeSection, "stationTransferComplete").ToString();
    stationMinerIndex++; transfer = prior + 1;
    phase = "transfer";
    SaveHauling();
}

bool CorrectStation()
{
    var other = stationConnector.OtherConnector;
    return other != null && other.CubeGrid != Me.CubeGrid
        && other.CubeGrid.CustomName == bridge.Get(BridgeSection, "homeStationName").ToString()
        && other.CustomName == bridge.Get(BridgeSection, "homeStationConnector").ToString();
}

void PublishRun()
{
    bridge.Set(BridgeSection, "homeRunActive", true);
    bridge.Set(BridgeSection, "homeRunSerial", serial);
    bridge.Set(BridgeSection, "homeLegPhase", phase);
    PublishHaulFlightSettings();
    bridge.Delete(BridgeSection, "homeRunHold");
    int outside = bridge.Get(BridgeSection, "homeOutsideIndex").ToInt32(0);
    string pilotResult;
    string pilotState = DirectHaulTransit() ? HomePilotLegState(out pilotResult) : "";
    bridge.Set(BridgeSection, "homeRunState", pilotState.StartsWith("avoiding ", StringComparison.Ordinal) ? pilotState.Substring(9)
        : phase == "replanOut" || phase == "replanBack" ? "Stopping and replanning"
        : phase == "dock" ? "Docking" : phase == "transfer" ? "Unloading"
        : phase == "miners" ? "Servicing Miners"
        : bridge.Get(BridgeSection, "homeRouteMode").ToString() == "direct-v1" ? (phase == "back" ? "Returning to field" : "To station")
        : bridge.Get(BridgeSection,"homeFieldStatus").ToString()=="Past known forward field" ? (phase=="back" ? "Returning toward known field" : "To station, past known field")
        : bridge.Get(BridgeSection,"homeFieldStatus").ToString()=="No known forward field" ? (phase=="back" ? "Returning" : "To station")
        : phase == "back" ? index < outside ? "Re-entering known field" : "Returning"
        : index <= outside ? "Leaving known field" : "To station");
    WriteBridge();
}

void Hold(string why)
{
    HaulNotice(why);
    if (hold == why) return;
    hold = why;
    // A held Fleet never sends a successor flight job until explicitly resumed.
    if (legSent > 0 || phase == "out" || phase == "back") RunHomeCommanderAction("pause");
    bridge.Set(BridgeSection, "homeRunActive", true);
    bridge.Set(BridgeSection, "homeRunState", "Holding");
    bridge.Set(BridgeSection, "homeRunHold", why);
    bridge.Delete(BridgeSection, "homeLegClear");
    SaveHauling();
    WriteBridge();
}

void PublishRuntime()
{
    if (timer == null || timer.Closed || timer.CubeGrid != Me.CubeGrid || !bridge.TryParse(timer.CustomData)) return;
    bridge.Set(BridgeSection, "homeRuntime", "EMMA3_RUNTIME|1|CarrierFleet|" + Me.EntityId + "|"
        + runtimeEpoch + "|" + runtimeSamples + "|" + runtimeAverage.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture));
    WriteBridge();
}

void WriteBridge()
{
    string data = bridge.ToString();
    if (timer.CustomData != data) timer.CustomData = data;
}

void ClearRun(string state)
{
    bridge.Delete(BridgeSection, "homeLegRequest");
    bridge.Delete(BridgeSection, "homeLegClear");
    bridge.Delete(BridgeSection, "homeRunHold");
    bridge.Delete(BridgeSection, "homeLegPhase");
    foreach (string key in new[] { "homeReplanOrigin", "homeReplanSerial", "homeReplanDirection", "homeReplanStopped", "homeReplanDestination" }) bridge.Delete(BridgeSection, key);
    bridge.Delete(BridgeSection, "homePilotAvoidanceVersion");
    bridge.Delete(BridgeSection, "homeFlightOwner");
    bridge.Delete(BridgeSection, "homePilotControlledLeg");
    bridge.Delete(BridgeSection, "homePilotControlledUtc");
    bridge.Set(BridgeSection, "homeRunActive", false);
    foreach (string key in new[] { "homeMinerServiceRequest", "homeMinerServiceProof", "homeMinerServiceDone", "homeMinerServiceError" })
        bridge.Delete(BridgeSection, key);
    bridge.Delete(BridgeSection, "homeHandoff");
    bridge.Delete(BridgeSection, "homeResumeMining");
    bridge.Set(BridgeSection, "homeRunState", state);
    SaveHauling(); WriteBridge();
}

bool Still()
{
    var velocity = remote.GetShipVelocities();
    return velocity.LinearVelocity.LengthSquared() <= 0.04 && velocity.AngularVelocity.LengthSquared() <= 0.0004;
}

static bool ReadVec(string raw, out Vector3D point)
{
    point = Vector3D.Zero;
    var fields = raw.Split(':');
    double x, y, z;
    if (fields.Length != 3 || !double.TryParse(fields[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
        || !double.TryParse(fields[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)
        || !double.TryParse(fields[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out z)) return false;
    point = new Vector3D(x, y, z);
    return point.IsValid();
}

string HaulingCarrierName()
{
    const string suffix = " Prog. Block (Fleet)";
    return Me.CustomName.EndsWith(suffix, StringComparison.Ordinal) ? Me.CustomName.Substring(0, Me.CustomName.Length - suffix.Length) : "";
}
bool ReadHaulingCheckpoint(MyIni saved)
{
    if (string.IsNullOrEmpty(Storage)) return false;
    if (saved.TryParse(Storage)) return true;
    fault = "Preserve the invalid Fleet checkpoint.";
    return false;
}
void WriteHaulingCheckpoint(string raw) { Storage = raw; }
bool RunHomeCommanderAction(string command) { return command == "home-replan-ready" || commander != null && commander.TryRun(command == "home-replan-pause" ? "pause" : command == "home-replan-stop" ? "stop" : command); }
string HomePilotLegState(out string failure) { failure = ""; return ""; }
void PublishHaulFlightSettings() { }
bool HaulingFleetVerified() { return true; }
public void Save() { SaveHauling(); }
