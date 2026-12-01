FleetCoordinator fleetState;
IMyBroadcastListener fleetInbox;
string fleetRecoveryError = "", fleetRestoreRaw = "";
long fleetLastFrame;
readonly Dictionary<long, MyTuple<long, long>> fleetOffers = new Dictionary<long, MyTuple<long, long>>();
string fleetRadioTag { get { return shipNames.Channel("EMMA-FLEET/0.9.00/1"); } }

long CarrierFleetAddress() { return Me.EntityId; }
void InitializeFleetServer()
{
    if (fleetState == null && fleetRecoveryError.Length == 0) fleetState = new FleetCoordinator(moduleIdentity);
    if (fleetState != null && fleetState.Roster.Carrier != moduleIdentity) fleetRecoveryError = "Fleet checkpoint belongs to another Carrier";
    ValidateFleetRecovery();
    if (fleetRecoveryError.Length > 0)
    {
        fullAutoEnabled = false; scriptPaused = true;
        ScriptLog(fleetRecoveryError);
    }
    fleetInbox = IGC.RegisterBroadcastListener(fleetRadioTag);
    fleetLastFrame = Runtime.LifetimeTicks;
    SyncFleetSlots();
}
void WriteFleetServerState(MyIni ini)
{
    if (fleetRecoveryError.Length == 0 && fleetState != null) fleetRestoreRaw = fleetState.Save();
    ini.Set("Module", "fleet", fleetRestoreRaw);
    ini.Set("Module", "registerStore", fleetRegisterMiner);
    ini.Set("Module", "minerUseCount", minerUseCount);
}
void ReadFleetServerState(MyIni ini)
{
    fleetRestoreRaw = ini.Get("Module", "fleet").ToString("");
    fleetRegisterMiner = ini.Get("Module", "registerStore").ToString("");
    minerUseCount = 1;
    if (fleetRestoreRaw.Length > 0 && !FleetCoordinator.TryLoad(fleetRestoreRaw, out fleetState))
        fleetRecoveryError = "Invalid fleet checkpoint; AM held for recovery";
}
void SendFleetPacket(long recipient, string kind, MyIni payload)
{
    IGC.SendBroadcastMessage(fleetRadioTag, new MyTuple<long, string, string>(recipient, kind, payload.ToString()));
}
Vector3D FleetDockPose2()
{
    MatrixD matrix = carrierConnector.WorldMatrix;
    return FleetDockGeometry.OuterPoint(carrierConnector.GetPosition(), matrix.Forward, matrix.Up, broadcastForwardOffset, minerRouteStartExtra);
}
bool FleetApproachPosePeer(long source)
{
    if (fleetState == null || fleetState.Traffic.Stage == null) return false;
    var member = fleetState.Roster.Find(fleetState.Traffic.Stage.Miner);
    return member != null && !member.Lost && member.Pilot == source;
}
bool FleetDockDemandAllowed(long source)
{
    if (fleetState == null || fleetState.Roster.Members.Count == 0) return true;
    FleetMember owner = fleetState.Roster.Find(fleetState.Traffic.Owner);
    return owner != null && !owner.Lost && owner.Pilot == source;
}
bool FleetRegistrationInGate(MyIni payload, long source, long nonce)
{
    Vector3D position;
    if (!FleetServiceConnector()
        || !TryParseV3(payload.Get("Fleet", "position").ToString(""), out position)
        || !(position.LengthSquared() < double.PositiveInfinity)) return false;
    return Vector3D.DistanceSquared(position, FleetDockPose2()) <= FleetDockGeometry.Gate * FleetDockGeometry.Gate
        || RegistrationBusy(source, nonce, V3ToString(FleetDockPose2()), "range");
}
void UpdateFleetServer()
{
    carrierConnectionStatusValid = false;
    long frame = Runtime.LifetimeTicks, delta = Math.Max(0, frame - fleetLastFrame); fleetLastFrame = frame;
    if (fleetState == null || fleetInbox == null) return;
    fleetState.Roster.Advance(delta);
    foreach (MinerSlot member in minerSlots) if (member.StatusAgeSeconds < 9999) member.StatusAgeSeconds += delta / 60.0;
    AnnounceFleetBoot();
    if (frame % 60 == 0)
    {
        MyIni presence; if (TryReadEmma3Bridge(out presence)) { WriteFleetPresence(presence); WriteEmma3Bridge(presence); }
    }
    PumpFleetTraffic();
    if (!fleetInbox.HasPendingMessage) return;
    MyIGCMessage message = fleetInbox.AcceptMessage();
    if (!(message.Data is MyTuple<long, string, string>)) return;
    var packet = (MyTuple<long, string, string>)message.Data;
    if (packet.Item1 != 0 && packet.Item1 != CarrierFleetAddress() || packet.Item3.Length > 8192) return;
    MyIni payload = new MyIni(); if (!payload.TryParse(packet.Item3)) return;
    if (packet.Item2 == "discover" || packet.Item2 == "recoverAccept") { ReadFleetRecovery(message.Source, packet.Item2, payload); return; }
    if (packet.Item2 == "resume") { ReadFleetResume(message.Source, payload); return; }
    if (packet.Item2 == "cancelStore") { CancelFleetStorage(message.Source, payload); return; }
    bool held = fleetRecoveryError.Length > 0;
    if (packet.Item2 == "routeAck") { if (!held) ReadFleetRouteAck(message.Source, payload); return; }
    if (packet.Item2 == "request" || packet.Item2 == "release") { if (!held) ReadFleetTravelPacket(message.Source, packet.Item2, payload); return; }
    if (packet.Item2 == "register" || packet.Item2 == "accept")
    {
        FleetMember candidate = FleetWire.Read(payload);
        long nonce = payload.Get("Fleet", "nonce").ToInt64(0);
        if (candidate == null || candidate.Commander != message.Source || nonce <= 0 || !FleetRegistrationInGate(payload, message.Source, nonce)) return;
        if (FreshMaintenanceInspection()) { RegistrationBusy(message.Source, nonce, "Fleet maintenance is in progress."); return; }
        FleetMember known = null;
        foreach (FleetMember member in fleetState.Roster.Members) if (!member.Lost && member.Commander == candidate.Commander) known = member;
        if (known == null && fleetState.Roster.ActiveCount != 0) { RegistrationBusy(message.Source, nonce, "One Miner is already registered."); return; }
        FleetMember registering = fleetState.Roster.Find(fleetRegisterMiner);
        bool autoStore = payload.Get("Fleet", "autoStore").ToBoolean(false);
        bool room = fleetState.Roster.Members.Count < 4 || fleetState.Roster.Members.Exists(m => m.Lost);
        if (known == null && fleetBayKind != "" && fleetBayMember != "" && fleetState.Roster.Members.Exists(m => m.Identity == fleetBayMember && m.Lost))
        { RegistrationBusy(message.Source, nonce, "Lost Miner bay shutdown pending."); return; }
        if (held && autoStore && fleetWork == null && (fleetRechecking || fleetRecoveryError.Contains("timed out")) && FleetRecheckIdle())
        {
            if (packet.Item2 == "register" && (known == null ? room : known.StoredBay < 0)
                && (fleetRegisterMiner == "" || registering != null && registering.Commander == message.Source))
                RetryRegistrationHangars(message.Source, nonce);
            RegistrationBusy(message.Source, nonce);
            return;
        }
        if (held && (fleetState.Roster.Carrier != moduleIdentity || known == null || known.StoredBay >= 0 || !SameFleetEndpoint(known, candidate))) { RegistrationBusy(message.Source, nonce); return; }
        if (!held && fleetRegisterMiner != "" && (registering == null || registering.Commander != message.Source))
        { RegistrationBusy(message.Source, nonce, "Another Miner is in registration."); return; }
        bool automatic = !held && autoStore && !fullAutoEnabled && (fleetWork == null || fleetWork.Finished);
        candidate.HomeBay = known == null ? AvailableRegistrationBay() : known.HomeBay;
        if (automatic && (known == null ? room : known.StoredBay < 0))
        {
            var reason = RegistrationStoreBlocker(candidate.HomeBay);
            if (reason != "") { RegistrationBusy(message.Source, nonce, reason); return; }
        }
        if (fullAutoEnabled || fleetWork != null && !fleetWork.Finished)
        {
            if (known == null) { RegistrationBusy(message.Source, nonce, "Carrier has an active mission. New registrations are held."); return; }
        }
        if (packet.Item2 == "register")
        {
            if (fleetOffers.Count >= 16 && !fleetOffers.ContainsKey(message.Source))
            {
                var expired = new List<long>();
                foreach (var pair in fleetOffers) if (pair.Value.Item2 < frame) expired.Add(pair.Key);
                foreach (long source in expired) fleetOffers.Remove(source);
                if (fleetOffers.Count >= 16) return;
            }
            fleetOffers[message.Source] = new MyTuple<long, long>(nonce, frame + 1800);
            var offer = new MyIni();
            offer.Set("Fleet", "nonce", nonce); offer.Set("Fleet", "carrier", moduleIdentity);
            offer.Set("Fleet", "commander", CarrierFleetAddress()); offer.Set("Fleet", "gate", FleetDockGeometry.Gate);
            offer.Set("Fleet", "pose2", V3ToString(FleetDockPose2()));
            SendFleetPacket(message.Source, "offer", offer);
            return;
        }
        MyTuple<long, long> pending;
        if (!fleetOffers.TryGetValue(message.Source, out pending) || pending.Item1 != nonce || pending.Item2 < frame) return;
        FleetMember bound = known;
        if (!held && !fleetState.Register(candidate, true, false, out bound))
        {
            var refused = new MyIni(); refused.Set("Fleet", "nonce", nonce);
            refused.Set("Fleet", "reason", "Registration rejected: fleet full or endpoint conflict");
            SendFleetPacket(message.Source, "rejected", refused);
            return;
        }
        if (held) fleetState.Roster.Observe(bound.Identity, message.Source);
        else
        {
        if (automatic && bound.StoredBay < 0) { fleetRegisterMiner = bound.Identity; scriptPaused = false; }
        SyncFleetSlots(); SaveState();
        MyIni dimensionsBridge;
        if (TryReadEmma3Bridge(out dimensionsBridge))
        {
            WriteFleetPresence(dimensionsBridge);
            if (dimensionsBridge.Get("EMMA3", "minerDimensions").ToString("").Length == 0)
            {
                dimensionsBridge.Set("EMMA3", "minerDimensionsCapture", 1);
                dimensionsBridge.Set("EMMA3", "minerDimensionsCaptureIdentity", bound.Identity);
            }
            WriteEmma3Bridge(dimensionsBridge);
        }
        }
        registrationWaits.Remove(message.Source);
        if (known == null) ScriptLog("Registered " + message.Source + " as " + bound.Identity);
        ReplyFleetBinding(message.Source, nonce, bound, !held && fleetRegisterMiner == bound.Identity, false);
        return;
    }
    if (packet.Item2 == "contact")
    {
        if (fleetState.Roster.Carrier != moduleIdentity) return;
        var identity = payload.Get("Fleet", "identity").ToString("");
        if (!fleetState.Roster.Observe(identity, message.Source))
        {
            FleetMember retired = fleetState.Roster.Find(identity);
            if (retired != null && retired.Lost && retired.Commander == message.Source) { var notice = new MyIni(); notice.Set("Fleet", "identity", identity); SendFleetPacket(message.Source, "retired", notice); }
            return;
        }
        fleetObserved[identity] = Runtime.LifetimeTicks;
        MinerSlot slot = FindFleetSlot(identity); if (slot == null) return;
        if(!held && FleetConnected(slot))slot.RecallRequested=false;
        slot.StatusAgeSeconds = 0;
        slot.StatusText = payload.Get("Fleet", "status").ToString("Unknown");
        slot.StatusCargoPercent = payload.Get("Fleet", "cargo").ToDouble(-1);
        slot.StatusWaterPercent = payload.Get("Fleet", "fuel").ToDouble(-1);
        slot.StatusPlane = payload.Get("Fleet", "plane").ToInt32(0); slot.StatusPlaneTotal = payload.Get("Fleet", "planes").ToInt32(0);
        slot.StatusLane = payload.Get("Fleet", "lane").ToInt32(0); slot.StatusLaneTotal = payload.Get("Fleet", "lanes").ToInt32(0);
        slot.FleetRuntimeCommander = payload.Get("Fleet", "runtimeCommander").ToString("");
        slot.FleetRuntimePilot = payload.Get("Fleet", "runtimePilot").ToString("");
        slot.FleetPilotEpoch = payload.Get("Fleet", "pilotEpoch").ToInt64(0);
        slot.FleetPilotGrant = payload.Get("Fleet", "pilotGrant").ToInt64(0);
        slot.FleetAreaActive = payload.Get("Fleet", "area").ToBoolean(false);
        slot.FleetTravelRequested = payload.Get("Fleet", "travel").ToBoolean(false);
        slot.FleetRegisterStatus = payload.Get("Fleet", "registerStatus").ToInt32(0);
        if (held) return;
        ReplyFleetHomeBay(slot.Fleet, payload);
        if (fleetBayPark && fleetBayStep == "ReturnDock" && fleetBayMember == identity)
            slot.HangarOnlineReceived = fleetBayOperation > 0 && payload.Get("Fleet", "parked").ToInt32(0) == fleetBayOperation;
        if (fleetWork != null && payload.Get("Fleet", "mission").ToString("") == fleetWork.Mission && slot.FleetRouteAck)
        {
            double remaining = payload.Get("Fleet", "remainingWork").ToDouble(-1);
            if (remaining >= 0 && !double.IsNaN(remaining) && !double.IsInfinity(remaining)) slot.FleetRemainingWork = remaining;
        }
        ObserveFleetWork(slot, payload);
        ObserveFleetBorderExit(slot, payload);
        long clear = payload.Get("Fleet", "outerClear").ToInt64(0);
        slot.ScopedTrafficClear = clear;
        slot.ScopedTrafficPositionValid = TryParseV3(payload.Get("Fleet", "position").ToString(""), out slot.ScopedTrafficPosition)
            && slot.ScopedTrafficPosition.IsValid();
        if (clear != 0 && clear != long.MinValue && issuedEpoch == slot.FleetPilotEpoch && issuedGrant == slot.FleetPilotGrant && Math.Abs(clear) == issuedGrant && fullAutoEnabled && minerHangarEnabled && !scriptPaused && !cockpitAbortPaused && !pilotRecoveryBlocked && ModuleReady()
            && (clear > 0 || fleetPhase == FleetPhase.Securing || fleetPhase == FleetPhase.Resetting || fleetPhase == FleetPhase.Completion
                || fleetWork != null && payload.Get("Fleet","mission").ToString("") == fleetWork.Mission && slot.StatusPlaneTotal > 0 && slot.FleetCompletedPlanes == slot.StatusPlaneTotal)
            && UseLegacyFleetStage() && fleetState.Traffic.StageNext(identity, slot.FleetPilotGrant, clear > 0 ? "Deploy" : "Return", FleetTripEligible))
        { SaveState(); fleetGrantReplay = 0; }
    }
}
MinerSlot FindFleetSlot(string identity)
{
    foreach (MinerSlot slot in minerSlots) if (slot.Fleet != null && slot.Fleet.Identity == identity) return slot;
    return null;
}
void SyncFleetSlots()
{
    if (fleetState == null || fleetState.Roster.Members.Count == 0) return;
    while (minerSlots.Count < fleetState.Roster.Members.Count) minerSlots.Add(new MinerSlot());
    for (int i = 0; i < fleetState.Roster.Members.Count; i++)
    {
        MinerSlot slot = minerSlots[i]; FleetMember member = fleetState.Roster.Members[i];
        var complete = shipNames.Channel("EMM_A_MINER_PATH_COMPLETE/Fleet/" + member.Identity);
        var progress = shipNames.Channel("EMM_A_MINER_PROGRESS/Fleet/" + member.Identity);
        if (slot.CompleteTag != complete)
        {
            if (slot.PathCompleteListener != null) IGC.DisableBroadcastListener(slot.PathCompleteListener);
            if (slot.ProgressListener != null) IGC.DisableBroadcastListener(slot.ProgressListener);
            slot = minerSlots[i] = new MinerSlot();
            slot.FleetUnloaded = !FleetHasWork(member.Identity);
            slot.CompleteTag = complete; slot.PathCompleteListener = IGC.RegisterBroadcastListener(complete);
            slot.ProgressTag = progress; slot.ProgressListener = IGC.RegisterBroadcastListener(progress);
        }
        slot.Fleet = member; slot.Name = "Miner " + (char)('A' + member.HomeBay); slot.PbName = minerPbTag;
        slot.CommandTag = shipNames.Channel("EMM_A_MINER_COMMAND/Fleet/" + member.Identity);
    }
}
