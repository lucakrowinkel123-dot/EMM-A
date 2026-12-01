string carrierHaulingCheckpoint = "";
readonly CarrierVelocityFeed haulVelocityFeed = new CarrierVelocityFeed();
int haulVelocitySource = -1;
bool ReadHaulVelocity()
{
    if (modulePeer == null || rc == null) return false;
    bool ready = haulVelocityFeed.Read(rc.CustomData, Me.CubeGrid.EntityId, rc.EntityId, modulePeer.EntityId,
        DateTime.UtcNow.Ticks, id => rc.HasPlayerAccess(id) && modulePeer.HasPlayerAccess(id),
        modulePeer.CustomData.StartsWith(CarrierVelocityFeed.Required, StringComparison.Ordinal));
    int source = !ready ? 0 : haulVelocityFeed.Virtual ? 2 : 1;
    if (source != haulVelocitySource)
    {
        haulVelocitySource = source;
        ScriptLog(source == 2 ? "Haul velocity: Flip & Burn." : source == 1 ? "Haul velocity: native." : "Haul held: waiting for live Flip & Burn velocity.");
    }
    return ready;
}

bool Still()
{
    if (remote != rc || !ReadHaulVelocity()) return false;
    var native = remote.GetShipVelocities();
    var velocity = haulVelocityFeed.Virtual ? haulVelocityFeed.Velocity : native.LinearVelocity;
    return velocity.LengthSquared() <= 0.04 && native.AngularVelocity.LengthSquared() <= 0.0004;
}
string HaulingCarrierName() { return shipNames.Carrier; }

bool ReadHaulingCheckpoint(MyIni saved)
{
    if (carrierHaulingCheckpoint.Length == 0) return false;
    if (saved.TryParse(carrierHaulingCheckpoint)) return true;
    fault = "Preserve the invalid home checkpoint.";
    return false;
}

void WriteHaulingCheckpoint(string raw)
{
    carrierHaulingCheckpoint = raw;
    SaveState();
}

bool HaulingFleetVerified() { return fleetOnline && FleetAllSecured() && !cockpitAbortPaused; }

bool RunHomeCommanderAction(string command)
{
    if (command == "home-replan-ready")
        return ModuleReady() && !pilotRecoveryBlocked && pilotControlPending.Length == 0
            && moduleOperation.State != "accepted" && moduleOperation.State != "finished";
    if (command == "home-replan-pause" || command == "home-replan-stop")
    {
        // Only cancel this trip's station flight. Fleet and mining state belong to their own operation.
        var prior = new MyIni();
        if (moduleOperation.State == "accepted" && (moduleOperation.Verb != "stationLeg"
            || !prior.TryParse(moduleOperation.Payload) || !prior.Get("Nav", "stationKey").ToString().StartsWith(serial + "|", StringComparison.Ordinal))) return false;
        // The revoked hop proof drives active braking with true velocity. Pausing would disable it.
        if (command == "home-replan-pause" && bridge.Get(BridgeSection, "homeRouteMode").ToString() == "hops-v1"
            && bridge.Get(BridgeSection, "homeRouteStrategy").ToString().Length > 0) return true;
        if (moduleOperation.State == "accepted" || pilotControlPending.Length > 0)
            QueueCarrierControl(command == "home-replan-pause" ? "pause" : "stop");
        return true;
    }
    if (command.StartsWith("Nav;", StringComparison.Ordinal))
    {
        var job = new MyIni();
        job.Set("Nav", "raw", command.Substring(4));
        job.Set("Nav", "stationKey", HomeStationKey());
        if (bridge.Get(BridgeSection, "homeRouteMode").ToString() == "hops-v1") job.Set("Nav", "hopKey", HomeLegKey());
        if (bridge.Get(BridgeSection, "homeRouteMode").ToString() == "hops-v1" && phase == "out")
        {
            int outside = bridge.Get(BridgeSection, "homeOutsideIndex").ToInt32(-1);
            int lastAsteroid = bridge.Get(BridgeSection, "homeLastAsteroidIndex").ToInt32(-1);
            job.Set("Nav", "measureTurn", lastAsteroid >= 0 && index - 1 == lastAsteroid);
            job.Set("Nav", "cruise", outside >= 0 && index > outside && index == route.Count - 3);
        }
        if (DirectHaulTransit())
        {
            job.Set("Nav", "corridorKey", serial + "|" + index + "|" + route[index]);
            job.Set("Nav", "lineStart", route[1-index]);
            job.Set("Nav", "lineEnd", route[index]);
        }
        // Inside the final connector corridor the ship must slide along the recorded berth axis.
        job.Set("Nav", "berthFacing", !bridge.Get(BridgeSection, "homeRoutePartial").ToBoolean(false)
            && bridge.Get(BridgeSection, "homeRouteDirection").ToString() != "back"
            && (phase == "out" && index == route.Count - 1 || phase == "back" && index == route.Count - 2));
        return SubmitPilotJob("stationLeg", job);
    }
    CommanderRemoteCommand(command);
    return true;
}

string HomeStationKey()
{
    return serial + "|" + phase + "|" + index + (bridge.Get(BridgeSection, "homeRouteReplanSerial").ToString() == serial
        ? "|" + bridge.Get(BridgeSection, "homeReplanResponse").ToInt64(0) : "");
}

string homeJobId = "", homeJobKey = "", homeAlignId = "";
int homeAlignUntil, homeCapabilityUntil, homePilotAvoidVersion;
string homeAvoidId = "", homeAvoidPhase = "";
string homeControlledKey = "";
long homeControlledUtc;
string homeCruisePhase = "";
double homeTurnRawSeconds, homeTurnReserveSeconds;
string homePilotHopProofKey = "";
long homePilotHopProofUtc;
double homePilotVisibilitySpeed, homePilotVisibilityBrake, homePilotVerifiedDistance;
bool homePilotVerifiedToTarget;
void PublishHaulFlightSettings()
{
    bool current = ModuleReady() && !pilotRecoveryBlocked && tick <= homeCapabilityUntil;
    bool hopCurrent = current && homePilotHopProofKey.Length > 0
        && homePilotHopProofKey == bridge.Get(BridgeSection, "homeLegRequest").ToString();
    bridge.Set(BridgeSection, "homePilotHopProofKey", hopCurrent ? homePilotHopProofKey : "");
    bridge.Set(BridgeSection, "homePilotHopProofUtc", hopCurrent ? homePilotHopProofUtc : 0);
    bridge.Set(BridgeSection, "homePilotVisibilitySpeed", hopCurrent ? homePilotVisibilitySpeed : 0);
    bridge.Set(BridgeSection, "homePilotVisibilityBrake", hopCurrent ? homePilotVisibilityBrake : 0);
    bridge.Set(BridgeSection, "homePilotVerifiedDistance", hopCurrent ? homePilotVerifiedDistance : 0);
    bridge.Set(BridgeSection, "homePilotVerifiedToTarget", hopCurrent && homePilotVerifiedToTarget);
    string activeKey = current && DirectHaulTransit() ? serial + "|" + index + "|" + route[index] : "";
    bool controlled = activeKey.Length > 0 && activeKey == homeControlledKey;
    bridge.Set(BridgeSection, "homePilotControlledLeg", controlled ? activeKey : "");
    bridge.Set(BridgeSection, "homePilotControlledUtc", controlled ? homeControlledUtc : 0);
    bridge.Set(BridgeSection, "homeFlightOwner", moduleIdentity);
    bridge.Set(BridgeSection, "homePilotAvoidanceVersion", current ? homePilotAvoidVersion : 0);
    bridge.Set(BridgeSection, "homeFlightThrustKn", thrustLimitKn);
    bridge.Set(BridgeSection, "homeFlightReverseKn", thrustBackwardKn);
    bridge.Set(BridgeSection, "homeFlightUsePercent", thrustUsePercent);
    bridge.Set(BridgeSection, "homeFlightAcceleration", accelerationLimit);
    bridge.Set(BridgeSection, "homeFlightSpeed", maxSpeed);
    bridge.Set(BridgeSection, "homeFlightSpeedLimited", false);
    bridge.Set(BridgeSection, "homeCruisePhase", current ? homeCruisePhase : "");
    bridge.Set(BridgeSection, "homeTurnRawSeconds", current ? homeTurnRawSeconds : 0);
    bridge.Set(BridgeSection, "homeTurnReserveSeconds", current ? homeTurnReserveSeconds : 0);
}
string HomePilotLegState(out string failure)
{
    failure = "";
    if (moduleOperation.Verb != "stationLeg") return "";
    if (homeJobId != moduleOperation.Id)
    {
        var job = new MyIni();
        homeJobKey = job.TryParse(moduleOperation.Payload) ? job.Get("Nav", "stationKey").ToString("") : "";
        homeJobId = moduleOperation.Id;
    }
    if (homeJobKey != HomeStationKey()) return "";
    if (moduleOperation.State == "accepted")
        return tick <= homeAlignUntil && homeAvoidId == homeJobId ? "avoiding " + homeAvoidPhase
            : homeAlignId == homeJobId && tick <= homeAlignUntil ? "aligning" : "flying";
    if (moduleOperation.Result != "arrived") failure = "Station flight held: " + moduleOperation.Result;
    return "";
}

bool HomeConsoleCommand(string argument)
{
    string command = (argument ?? "").Trim();
    if (!command.Equals("home", StringComparison.OrdinalIgnoreCase) && !command.Equals("cancel home", StringComparison.OrdinalIgnoreCase)) return false;
    UpdateHauling(command.Equals("cancel home", StringComparison.OrdinalIgnoreCase) ? "cancel" : command);
    CommandFeedback(haulNotice);
    return true;
}

void UpdateHauling(string argument) { Step(argument); }
