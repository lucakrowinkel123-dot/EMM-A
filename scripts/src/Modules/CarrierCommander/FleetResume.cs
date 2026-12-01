bool ReplyFleetRetirement(long source, string identity)
{
    if (fleetState == null || fleetState.Roster.Carrier != moduleIdentity
        || !identity.StartsWith(moduleIdentity + "/", StringComparison.Ordinal)) return false;
    FleetMember member = fleetState.Roster.Find(identity);
    if (member != null && (!member.Lost || member.Commander != source)) return false;
    // Unknown old identities have no authority to cancel. Reply only to the claimant.
    var retired = new MyIni(); retired.Set("Fleet", "identity", identity);
    SendFleetPacket(source, "retired", retired);
    return true;
}
bool SameFleetEndpoint(FleetMember a, FleetMember b)
{
    return SameFleetShip(a, b) && a.PathTimer == b.PathTimer && a.InfoTimer == b.InfoTimer;
}
bool SameFleetShip(FleetMember a, FleetMember b)
{
    return a.Commander == b.Commander && a.Pilot == b.Pilot && a.Grid == b.Grid && a.Connector == b.Connector && a.Remote == b.Remote;
}
void WriteFleetHold(MyIni packet)
{
    packet.Set("Fleet", "hold", fleetRecoveryError);
    packet.Set("Fleet", "paused", scriptPaused || cockpitAbortPaused);
}
void ReplyFleetBinding(long source, long nonce, FleetMember bound, bool autoStore, bool deployed)
{
    var reply = new MyIni(); FleetWire.Write(reply, bound); reply.Set("Fleet", "carrier", moduleIdentity);
    reply.Set("Fleet", "homeBay", bound.HomeBay);
    reply.Set("Fleet", "carrierCommander", CarrierFleetAddress()); reply.Set("Fleet", "nonce", nonce);
    reply.Set("Fleet", "boot", fleetBoot); reply.Set("Fleet", "deployed", deployed); reply.Set("Fleet", "autoStore", autoStore);
    WriteFleetHold(reply); reply.Set("Fleet", "carrierConnector", carrierConnector.EntityId);
    SendFleetPacket(source, "binding", reply);
}
void ReplyFleetHomeBay(FleetMember member, MyIni contact)
{
    long nonce = contact.Get("Fleet", "homeBayNonce").ToInt64(0);
    string slot = ((char)('A' + member.HomeBay)).ToString();
    if (nonce <= 0 || contact.Get("Fleet", "gridName").ToString("") == shipNames.Carrier + "-Mi " + slot
        && (!contact.ContainsKey("Fleet", "blockSlot") || contact.Get("Fleet", "blockSlot").ToString("") == slot)) return;
    var reply = new MyIni();
    FleetWire.Write(reply, member);
    reply.Set("Fleet", "carrier", moduleIdentity);
    reply.Set("Fleet", "boot", fleetBoot);
    reply.Set("Fleet", "nonce", nonce);
    reply.Set("Fleet", "homeBay", member.HomeBay);
    SendFleetPacket(member.Commander, "homeBay", reply);
}
bool FleetBindingConnector(long source, long nonce)
{
    return FleetServiceConnector() || RegistrationBusy(source, nonce, "Carrier service connector unavailable.");
}
bool FleetServiceConnector()
{
    if (carrierConnector != null && !carrierConnector.Closed && carrierConnector.CustomName == carrierConnectorName && carrierConnector.CubeGrid == Me.CubeGrid) return true;
    carrierConnector = GridTerminalSystem.GetBlockWithName(carrierConnectorName) as IMyShipConnector;
    if (carrierConnector != null && (carrierConnector.Closed || carrierConnector.CubeGrid != Me.CubeGrid)) carrierConnector = null;
    return carrierConnector != null;
}
bool SendFleetEndpoint(MinerSlot slot)
{
    return FleetServiceConnector() && FleetSend(slot, "DockEndpoint|" + carrierConnector.EntityId);
}
void ReadFleetResume(long source, MyIni payload)
{
    FleetMember endpoint = FleetWire.Read(payload); if (endpoint == null || endpoint.Commander != source) return;
    if (ReplyFleetRetirement(source, endpoint.Identity)) return;
    MinerSlot slot = FindFleetSlot(endpoint.Identity); if (!LiveMiner(slot)) return;
    long nonce = payload.Get("Fleet", "nonce").ToInt64(0); if (nonce <= 0) return;
    if (!FleetBindingConnector(source, nonce)) return;
    bool held = fleetRecoveryError.Length > 0;
    if (held && (fleetState.Roster.Carrier != moduleIdentity || slot.Fleet.StoredBay >= 0 || !SameFleetEndpoint(slot.Fleet, endpoint))) { RegistrationBusy(source, nonce); return; }
    bool deployed = !held && !fleetBayStopping && fleetBayKind == "Deploy" && fleetBayMember == endpoint.Identity && fleetBayIndex >= 0 && fleetBayIndex < fleetBays.Length
        && (fleetBayStep == "Deploy" || fleetBayStep == "Disable") && slot.Fleet.StoredBay == fleetBayIndex;
    if (deployed)
    {
        FleetBay bay = fleetBays[fleetBayIndex]; Vector3D position;
        if (bay.Stored != endpoint.Identity || bay.StoreOperation <= 0 || payload.Get("Fleet", "storeOperation").ToInt32(0) != bay.StoreOperation
            || !TryParseV3(payload.Get("Fleet", "position").ToString(""), out position) || !position.IsValid()) return;
        Vector3D delta = position - bay.Center, right = Vector3D.Cross(bay.Forward, bay.Up);
        if (Math.Abs(Vector3D.Dot(delta, right)) > bay.Half.X || Math.Abs(Vector3D.Dot(delta, bay.Up)) > bay.Half.Y
            || Math.Abs(Vector3D.Dot(delta, bay.Forward)) > bay.Half.Z) return;
    }
    else if (!SameFleetShip(slot.Fleet, endpoint) || slot.Fleet.StoredBay >= 0) return;
    FleetMember bound = slot.Fleet;
    if (held) fleetState.Roster.Observe(bound.Identity, source);
    else { if (!fleetState.Register(endpoint, false, deployed, out bound)) return; SyncFleetSlots(); SaveState(); }
    fleetObserved[bound.Identity] = Runtime.LifetimeTicks;
    ReplyFleetBinding(source, nonce, bound, false, deployed);
}

// Runtime addresses are rediscovered; durable mission/traffic identity is unchanged.
readonly long fleetBoot = DateTime.UtcNow.Ticks;
long fleetNextBoot = 300;
readonly Dictionary<string, long> fleetObserved = new Dictionary<string, long>();
class FleetRecoveryClaim
{
    public FleetMember Endpoint;
    public long Nonce, Ready, Expires;
    public bool Conflict;
}
readonly Dictionary<string, FleetRecoveryClaim> fleetClaims = new Dictionary<string, FleetRecoveryClaim>();
void AnnounceFleetBoot()
{
    if (Runtime.LifetimeTicks < fleetNextBoot) return;
    fleetNextBoot = Runtime.LifetimeTicks + 300;
    var p = new MyIni(); p.Set("Fleet", "carrier", moduleIdentity); p.Set("Fleet", "boot", fleetBoot);
    WriteFleetHold(p);
    p.Set("Fleet", "commander", CarrierFleetAddress()); SendFleetPacket(0, "hello", p);
}
void ReadFleetRecovery(long source, string kind, MyIni p)
{
    if (p.Get("Fleet", "carrier").ToString("") != moduleIdentity || fleetState.Roster.Carrier != moduleIdentity) return;
    FleetMember e = FleetWire.Read(p); long nonce = p.Get("Fleet", "nonce").ToInt64(0), now = Runtime.LifetimeTicks;
    if (e == null || e.Commander != source || nonce <= 0) return;
    MinerSlot slot = FindFleetSlot(e.Identity);
    if (!LiveMiner(slot)) return;
    FleetRecoveryClaim claim;
    if (kind == "discover")
    {
        if (!fleetClaims.TryGetValue(e.Identity, out claim) || now > claim.Expires)
            fleetClaims[e.Identity] = claim = new FleetRecoveryClaim { Endpoint = e, Nonce = nonce, Ready = now + 180, Expires = now + 1200 };
        if (claim.Endpoint.Commander != source) claim.Conflict = true;
        if (!claim.Conflict && nonce > claim.Nonce && SameFleetEndpoint(claim.Endpoint, e))
        { claim.Nonce = nonce; claim.Ready = now + 180; claim.Expires = now + 1200; }
        if (claim.Nonce != nonce || !SameFleetEndpoint(claim.Endpoint, e)) return;
        if (claim.Conflict) { RegistrationBusy(source, nonce, "Duplicate Miner identity; reconnect held."); return; }
        if (now < claim.Ready) return;
        var offer = new MyIni(); offer.Set("Fleet", "nonce", nonce); offer.Set("Fleet", "boot", fleetBoot);
        offer.Set("Fleet", "commander", CarrierFleetAddress()); offer.Set("Fleet", "carrier", moduleIdentity);
        SendFleetPacket(source, "recoverOffer", offer); return;
    }
    if (!fleetClaims.TryGetValue(e.Identity, out claim) || claim.Conflict || now < claim.Ready || now > claim.Expires
        || claim.Nonce != nonce || !SameFleetEndpoint(claim.Endpoint, e) || p.Get("Fleet", "boot").ToInt64(0) != fleetBoot) return;
    long observed;
    if (!SameFleetEndpoint(slot.Fleet, e) && fleetObserved.TryGetValue(e.Identity, out observed) && now - observed <= 300)
    { RegistrationBusy(source, nonce, "Original Miner is still in contact; reconnect held."); return; }
    // Stored payloads still require the existing exact deployment operation and bay proof.
    if (slot.Fleet.StoredBay >= 0) { ReadFleetResume(source, p); return; }
    if (!FleetBindingConnector(source, nonce)) return;
    bool changed = !SameFleetEndpoint(slot.Fleet, e);
    if (!fleetState.Roster.Rebind(e)) return;
    if (changed)
    {
        slot.FleetPilotEpoch = slot.FleetPilotGrant = 0;
        slot.FleetAreaActive = slot.FleetTravelRequested = false;
    }
    fleetObserved[e.Identity] = now;
    // Keep the refreshed addresses durable without clearing an independent hold.
    fleetRestoreRaw = fleetState.Save();
    SaveState();
    MyIni bridge; if (TryReadEmma3Bridge(out bridge)) { WriteFleetPresence(bridge); WriteEmma3Bridge(bridge); }
    ReplyFleetBinding(source, nonce, slot.Fleet, false, false);
}
