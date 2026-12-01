IMyBroadcastListener minerFleetInbox;
long fleetRegistrationNonce, fleetChosenCarrier, fleetRegistrationTarget;
int fleetRegistrationWait, fleetClientRetry;
bool fleetRegistering, fleetRegistrationAmbiguous;
bool fleetResuming, fleetSetupEnabled, fleetSetupResume;
long fleetCarrierBoot, fleetRecoveryBoot;
string fleetCarrierHold = "";
bool fleetCarrierTrafficPaused;
long fleetHoldProbe, fleetHomeBayNonce;
void ReadFleetHold(MyIni packet)
{
    fleetCarrierHold = packet.Get("Fleet", "hold").ToString("");
    fleetCarrierTrafficPaused = packet.Get("Fleet", "paused").ToBoolean(false);
    fleetHoldProbe = 0;
}
int fleetRecoveryWait;
bool fleetRecoveryConflict;
long fleetWaitingCarrier;
string fleetChosenIdentity = "";
string fleetWaitingReason = "", fleetRegistrationFeedback = "";

void ReportRegistration(string text)
{
    if (fleetRegistrationFeedback == text) return;
    fleetRegistrationFeedback = text;
    CommandFeedback(text);
    ScriptLog(text);
}
string minerFleetRadioTag { get { return shipNames.Channel("EMMA-FLEET/0.9.00/1"); } }
void InitializeFleetClient()
{
    minerFleetInbox = IGC.RegisterBroadcastListener(minerFleetRadioTag);
    if (fleetRegistering) fleetRegistrationWait = 120;
    RefreshFleetCommandListener();
    ScriptLog("Fleet startup: " + (fleetIdentity.Length > 0 ? fleetIdentity : "unregistered") + "; Carrier " + fleetCarrierCommander
        + "; Commander " + Me.EntityId + "; Pilot " + (modulePeer == null ? 0 : modulePeer.EntityId) + "; Grid " + Me.CubeGrid.EntityId
        + "; Connector " + (minerConnector == null ? 0 : minerConnector.EntityId) + "; Remote " + (rc == null ? 0 : rc.EntityId));
    if (fleetIdentity.Length > 0 && !fleetRegistering)
    {
        fleetResuming = true; fleetRegistrationNonce = ++moduleSequence;
        fleetChosenCarrier = fleetCarrierCommander; fleetChosenIdentity = fleetCarrierIdentity; SaveState();
    }
}
void RefreshFleetCommandListener()
{
    if (minerCommandListener != null) IGC.DisableBroadcastListener(minerCommandListener);
    minerCommandListener = IGC.RegisterBroadcastListener(minerCommandTag);
}
void SendMinerFleetPacket(long recipient, string kind, MyIni payload)
{
    IGC.SendBroadcastMessage(minerFleetRadioTag, new MyTuple<long, string, string>(recipient, kind, payload.ToString()));
}
MyIni FleetClientEndpoint(bool resume)
{
    IMyTimerBlock path = FindPathTimer();
    if (!ModuleReady() || minerConnector == null || rc == null || path == null || minerPluginInfoTimer == null) return null;
    var ini = new MyIni();
    FleetWire.Write(ini, new FleetMember { Identity = resume ? fleetIdentity : "", Commander = Me.EntityId,
        Pilot = modulePeer.EntityId, Grid = Me.CubeGrid.EntityId, Connector = minerConnector.EntityId,
        Remote = rc.EntityId, PathTimer = path.EntityId, InfoTimer = minerPluginInfoTimer.EntityId });
    ini.Set("Fleet", "position", V3ToString(minerConnector.GetPosition()));
    ini.Set("Fleet", "nonce", fleetRegistrationNonce);
    if (!resume) ini.Set("Fleet", "autoStore", true);
    ini.Set("Fleet", "storeOperation", pilotHangarOperation);
    return ini;
}
void BeginFleetRegistration(long target = 0)
{
    fleetRegistrationTarget = target;
    fleetRecoveryConflict = false; fleetRecoveryBoot = 0; fleetRecoveryWait = 0;
    MyIni endpoint = FleetClientEndpoint(false);
    fleetRegistrationNonce = ++moduleSequence; fleetRegistering = true; fleetResuming = false;
    fleetChosenCarrier = 0; fleetChosenIdentity = ""; fleetRegistrationAmbiguous = false;
    fleetWaitingCarrier = 0; fleetWaitingReason = ""; fleetSetupEnabled = true;
    fleetRegistrationWait = 120; fleetClientRetry = 0;
    SaveState();
    ReportRegistration(endpoint == null ? "Registration queued. Waiting for the Miner Pilot and required blocks. Use RegisterStatus for details."
        : "Registration requested. Waiting for " + shipNames.Carrier + " to reply. Keep the Miner within 50 m of Dock Pose 2.");
    CommandFeedback(fleetRegistrationFeedback);
}
void UpdateFleetClient()
{
    if (minerFleetInbox == null) return;
    PumpSlotBlockNames();
    if (minerFleetInbox.HasPendingMessage)
    {
        MyIGCMessage message = minerFleetInbox.AcceptMessage();
        if (message.Data is MyTuple<long, string, string>)
        {
            var packet = (MyTuple<long, string, string>)message.Data;
            var payload = new MyIni();
            if ((packet.Item1 == Me.EntityId || packet.Item1 == 0 && packet.Item2 == "hello") && packet.Item3.Length <= 8192 && payload.TryParse(packet.Item3))
                ReadMinerFleetPacket(message.Source, packet.Item2, payload);
        }
    }
    if (fleetRegistrationWait > 0) fleetRegistrationWait--;
    if (fleetRecoveryWait > 0) fleetRecoveryWait--;
    if (fleetClientRetry > 0) { fleetClientRetry--; return; }
    fleetClientRetry = 60;
    if (fleetStopPending > 0 && !fleetResuming) { PumpFleetStop(); return; }
    if (fleetRegistering)
    {
        MyIni endpoint = FleetClientEndpoint(false);
        if (endpoint == null)
        { ReportRegistration("Registration pending. Waiting for the Miner Pilot and required blocks."); return; }
        if (fleetRegistrationAmbiguous)
        {
            fleetRegistering = false; SaveState();
            ReportRegistration("Registration rejected. Multiple Carrier docking bubbles overlap."); return;
        }
        // Count the overlap-detection window from an actual eligible request.
        if (fleetChosenCarrier == 0) fleetRegistrationWait = 120;
        if (fleetChosenCarrier > 0 && fleetRegistrationWait == 0) SendMinerFleetPacket(fleetChosenCarrier, "accept", endpoint);
        else SendMinerFleetPacket(fleetRegistrationTarget, "register", endpoint);
        return;
    }
    if (fleetIdentity.Length == 0 || fleetCarrierCommander <= 0) return;
    if (fleetSetupResume && !fleetResuming && fleetSetupEnabled && !scriptPaused && ModuleReady() && !pilotRecoveryBlocked && PrepareRegistrationDock())
    { fleetSetupResume = false; QueuePilotControl("resume"); }
    if (fleetResuming)
    {
        MyIni resume = FleetClientEndpoint(true);
        if (resume != null)
        {
            resume.Set("Fleet", "carrier", fleetCarrierIdentity);
            if (!fleetRecoveryConflict) SendMinerFleetPacket(fleetCarrierCommander, "resume", resume);
            SendMinerFleetPacket(0, "discover", resume);
            if (fleetRecoveryBoot > 0 && fleetRecoveryWait == 0 && !fleetRecoveryConflict)
            { resume.Set("Fleet", "boot", fleetRecoveryBoot); SendMinerFleetPacket(fleetChosenCarrier, "recoverAccept", resume); }
        }
        return;
    }
    UpdateFleetTravel();
    var contact = new MyIni(); contact.Set("Fleet", "identity", fleetIdentity);
    fleetHomeBayNonce = DateTime.UtcNow.Ticks;
    contact.Set("Fleet", "homeBayNonce", fleetHomeBayNonce);
    contact.Set("Fleet", "gridName", Me.CubeGrid.CustomName);
    contact.Set("Fleet", "blockSlot", completedBlockSlot);
    contact.Set("Fleet", "status", pilotStatus); contact.Set("Fleet", "cargo", _cachedCargoPercent);
    contact.Set("Fleet", "fuel", HasMinerHydrogenTank() ? GetMinerHydrogenPercent() : 0);
    contact.Set("Fleet", "plane", pilotPlane); contact.Set("Fleet", "planes", pilotPlanes);
    contact.Set("Fleet", "lane", pilotFleetArea ? pilotLane : 0); contact.Set("Fleet", "lanes", pilotLanes);
    contact.Set("Fleet", "drilled", pilotDrilled);
    contact.Set("Fleet", "runtimeCommander", GetRuntimeReport()); contact.Set("Fleet", "runtimePilot", pilotRuntimeReport);
    contact.Set("Fleet", "registerStatus", !fleetSetupEnabled || fleetSetupResume || !ModuleReady() || pilotRecoveryBlocked || scriptPaused ? 0 : IsMinerDocked() && dockingState == DockingState.None && minerDockPowerReady ? 2 : 1);
    if (pilotOuterClear != 0 && !scriptPaused && !pilotRecoveryBlocked && ModuleReady()) contact.Set("Fleet", "outerClear", pilotOuterClear);
    contact.Set("Fleet", "pilotEpoch", pilotFleetEpoch); contact.Set("Fleet", "pilotGrant", pilotFleetGrant);
    contact.Set("Fleet", "travel", pilotFleetTravel); contact.Set("Fleet", "area", pilotFleetArea);
    if (minerConnector != null) contact.Set("Fleet", "position", V3ToString(minerConnector.GetPosition()));
    contact.Set("Fleet", "leaseCleared", pilotLeaseCleared);
    contact.Set("Fleet", "completedPlanes", pilotFleetCompleted); contact.Set("Fleet", "mission", pilotFleetMission);
    contact.Set("Fleet", "remainingWork", pilotPlanes > 0 && pilotFleetCompleted >= pilotPlanes ? 0 : FleetWorkEstimate.Remaining(pilotRouteLength, pilotRouteMeters));
    if (moduleOperation.Verb == "park" && moduleOperation.Result == "undocked" && pilotFleetUndocked
        && ModuleReady() && !pilotRecoveryBlocked && !pilotFleetTravel && !IsMinerDocked())
        contact.Set("Fleet", "parked", pilotHangarOperation);
    SendMinerFleetPacket(fleetCarrierCommander, "contact", contact);
}
void ReadMinerFleetPacket(long source, string kind, MyIni payload)
{
    if (kind == "homeBay")
    {
        if (!fleetRegistering && !fleetResuming && !fleetRetired && source == fleetCarrierCommander
            && fleetHomeBayNonce > 0 && payload.Get("Fleet", "nonce").ToInt64(0) == fleetHomeBayNonce
            && payload.Get("Fleet", "carrier").ToString("") == fleetCarrierIdentity
            && payload.Get("Fleet", "identity").ToString("") == fleetIdentity
            && payload.Get("Fleet", "boot").ToInt64(0) == fleetCarrierBoot)
            ApplyFleetGridName(payload);
        return;
    }
    if (kind == "retired" && source == fleetCarrierCommander && payload.Get("Fleet", "identity").ToString("") == fleetIdentity)
    {
        fleetRetired = true; fleetResuming = false;
        if (fleetStopPending > 0) fleetStopAck = true;
        SaveState();
        if (pilotFleetGrant != 0) SendModule("fleetGrant", -Math.Abs(pilotFleetGrant) + "|" + pilotFleetEpoch);
        QueuePilotControl("stop"); return;
    }
    if (ReadFleetStopReply(source, kind, payload)) return;
    if (kind == "route") { ReadFleetRoutePacket(source, payload); return; }
    if (ReadFleetTravelReply(source, kind, payload)) return;
    long nonce = payload.Get("Fleet", "nonce").ToInt64(0);
    if (fleetRegistering && fleetRegistrationTarget > 0 && source != fleetRegistrationTarget) return;
    if (kind == "hello" && fleetIdentity.Length > 0 && !fleetRegistering && !fleetResuming
        && payload.Get("Fleet", "carrier").ToString("") == fleetCarrierIdentity && payload.Get("Fleet", "commander").ToInt64(0) == source)
    {
        if (source == fleetCarrierCommander && payload.Get("Fleet", "boot").ToInt64(0) == fleetCarrierBoot)
        {
            if (payload.ContainsKey("Fleet", "hold")) ReadFleetHold(payload);
            else if (fleetCarrierHold.Length > 0)
            {
                MyIni probe = FleetClientEndpoint(true);
                if (probe != null)
                {
                    fleetHoldProbe = ++moduleSequence;
                    probe.Set("Fleet", "nonce", fleetHoldProbe);
                    SendMinerFleetPacket(source, "resume", probe);
                }
            }
            return;
        }
        fleetHoldProbe = 0;
        fleetResuming = true; fleetRegistrationNonce = ++moduleSequence;
        fleetChosenCarrier = fleetCarrierCommander; fleetChosenIdentity = fleetCarrierIdentity;
        fleetRecoveryBoot = 0; fleetRecoveryWait = 0; fleetRecoveryConflict = false; SaveState();
    }
    if (kind == "recoverOffer" && fleetResuming && nonce == fleetRegistrationNonce && source > 0
        && payload.Get("Fleet", "carrier").ToString("") == fleetCarrierIdentity && payload.Get("Fleet", "commander").ToInt64(0) == source)
    {
        long boot = payload.Get("Fleet", "boot").ToInt64(0); if (boot <= 0) return;
        if (fleetRecoveryBoot == 0) { fleetRecoveryBoot = boot; fleetRecoveryWait = 120; fleetChosenCarrier = source; }
        else if (source != fleetChosenCarrier) fleetRecoveryConflict = true;
        else if (boot != fleetRecoveryBoot && !fleetRecoveryConflict)
        {
            fleetRegistrationNonce = ++moduleSequence; fleetRecoveryBoot = 0; fleetRecoveryWait = 0;
            SaveState(); return;
        }
        if (fleetRecoveryConflict) ReportRegistration("Duplicate Carrier identity; reconnect held.");
        return;
    }
    if (kind == "range" && fleetRegistering && nonce == fleetRegistrationNonce && source > 0
        && payload.Get("Fleet", "commander").ToInt64(0) == source
        && (fleetChosenCarrier == 0 || fleetChosenCarrier == source) && (fleetWaitingCarrier == 0 || fleetWaitingCarrier == source))
    {
        Vector3D pose;
        if (minerConnector != null && TryParseV3(payload.Get("Fleet", "reason").ToString(""), out pose))
            ReportRegistration("Outside registration range. Dock Pose 2 distance: " + Vector3D.Distance(minerConnector.GetPosition(), pose).ToString("0.0") + " m; required: 50 m.");
        return;
    }
    if (kind == "busy" && (fleetRegistering || fleetResuming) && nonce == fleetRegistrationNonce && source > 0 && payload.Get("Fleet", "commander").ToInt64(0) == source)
    {
        if (fleetResuming && (source != fleetChosenCarrier || payload.Get("Fleet", "carrier").ToString("") != fleetChosenIdentity)) return;
        string reason = payload.Get("Fleet", "reason").ToString("");
        if (reason.Length == 0) reason = "Carrier setup busy or not ready.";
        if (fleetWaitingCarrier != source || fleetWaitingReason != reason) ReportRegistration("Registration waiting: " + reason);
        fleetWaitingReason = reason;
        if (fleetResuming) { fleetWaitingCarrier = source; return; }
        if (fleetChosenCarrier > 0 && fleetChosenCarrier != source || fleetWaitingCarrier > 0 && fleetWaitingCarrier != source) fleetRegistrationAmbiguous = true;
        if (fleetChosenCarrier == source) { fleetChosenCarrier = 0; fleetChosenIdentity = ""; fleetRegistrationWait = 120; }
        fleetWaitingCarrier = source; return;
    }
    if (kind == "offer" && fleetRegistering && nonce == fleetRegistrationNonce)
    {
        if (source <= 0 || payload.Get("Fleet", "commander").ToInt64(0) != source) return;
        if (fleetChosenCarrier > 0 && fleetChosenCarrier != source || fleetWaitingCarrier > 0 && fleetWaitingCarrier != source) fleetRegistrationAmbiguous = true;
        fleetChosenCarrier = source; fleetChosenIdentity = payload.Get("Fleet", "carrier").ToString("");
        ReportRegistration("Carrier found. Waiting for registration confirmation.");
        return;
    }
    if (kind == "binding" && !fleetRegistering && !fleetResuming && fleetHoldProbe > 0 && nonce == fleetHoldProbe
        && source == fleetCarrierCommander && payload.Get("Fleet", "carrier").ToString("") == fleetCarrierIdentity
        && payload.Get("Fleet", "boot").ToInt64(0) == fleetCarrierBoot && payload.Get("Fleet", "identity").ToString("") == fleetIdentity)
    {
        ReadFleetHold(payload);
        ApplyFleetGridName(payload);
        return;
    }
    if (kind == "binding" && !fleetRecoveryConflict && (fleetRegistering || fleetResuming) && nonce == fleetRegistrationNonce && source == fleetChosenCarrier
        && payload.Get("Fleet", "carrier").ToString("") == fleetChosenIdentity && payload.Get("Fleet", "carrierCommander").ToInt64(0) == source
        && (!fleetResuming || payload.Get("Fleet", "identity").ToString("") == fleetIdentity) && ApplyFleetBinding(payload.ToString()))
    {
        // A confirmed binding is issued only for a current roster member, including when the identity is unchanged.
        fleetRetired = false;
        fleetCarrierBoot = payload.Get("Fleet", "boot").ToInt64(0);
        fleetRecoveryBoot = 0; fleetRecoveryWait = 0;
        fleetRegistering = fleetResuming = false; RefreshFleetCommandListener(); SaveState();
        ApplyFleetGridName(payload);
        SendModule("fleetBinding", FleetBindingDocument());
        ReadFleetHold(payload);
        string hold = fleetCarrierHold;
        bool autoStore = fleetSetupEnabled && payload.Get("Fleet", "autoStore").ToBoolean(false);
        if (hold.Length > 0) { fleetSetupResume = false; SaveState(); }
        else if (autoStore) { scriptPaused = false; fleetSetupResume = true; SaveState(); }
        ReportRegistration("Registered to Carrier: " + fleetIdentity
            + (hold.Length > 0 ? "\nCarrier hold: " + hold : autoStore ? "\nDocking and storage pending." : ""));
        long connector = payload.Get("Fleet", "carrierConnector").ToInt64(0);
        if (connector > 0) QueuePilotControl("endpoint:DockEndpoint|" + connector, source);
        if (payload.Get("Fleet", "deployed").ToBoolean(false)) QueuePilotControl("fleetdeployed");
    }
    else if (kind == "rejected" && fleetRegistering && nonce == fleetRegistrationNonce && source == fleetChosenCarrier)
    {
        fleetRegistering = false; SaveState();
        ReportRegistration(payload.Get("Fleet", "reason").ToString("Registration rejected."));
    }
}

void ApplyFleetGridName(MyIni binding)
{
    int bay = binding.Get("Fleet", "homeBay").ToInt32(-1);
    var grid = Me.CubeGrid;
    if (bay < 0 || bay >= 4 || binding.Get("Fleet", "grid").ToInt64(0) != grid.EntityId
        || binding.Get("Fleet", "commander").ToInt64(0) != Me.EntityId) return;
    string slot = ((char)('A' + bay)).ToString();
    if (slot == pendingBlockSlot || (slot == completedBlockSlot && shipNames.Slot == slot && grid.CustomName == shipNames.MinerPrefix)) return;
    pendingBlockSlot = slot;
    completedBlockSlot = "";
    slotNameIndex = 0;
    slotAnchors.Clear(); slotAnchorNames.Clear(); slotBlocks.Clear();
    GridTerminalSystem.GetBlocksOfType(slotBlocks, block => block.CubeGrid == grid && !block.Closed);
    slotNamesCommitted = false;
}

// Keep each name needed during startup on the old prefix until the entire set
// can switch in one invocation. Cosmetic and repeated equipment names are
// applied in bounded batches, which can be replayed after a native reload.
string pendingBlockSlot = "", completedBlockSlot = "";
long slotNamingPilotId;
int slotNameIndex;
bool slotNamesCommitted;
readonly List<IMyTerminalBlock> slotBlocks = new List<IMyTerminalBlock>(), slotAnchors = new List<IMyTerminalBlock>();
readonly List<string> slotAnchorNames = new List<string>();
readonly HashSet<string> slotAnchorSuffixes = new HashSet<string> { "Prog. Block (Commander)", "Prog. Block (Pilot)",
    "Remote Control", "Connector", "Merger", "Path", "Plugin Info", "INI Core", "INI Route", "INI Pilot Core",
    "INI Pilot Route", "Script Log", "Gravity Generator", "Indicator light" };

void PumpSlotBlockNames()
{
    if (pendingBlockSlot.Length == 0) return;
    if (modulePeer == null || slotNamingPilotId != modulePeer.EntityId || !ModuleReady())
    {
        ReportRegistration("Miner block naming pending. Waiting for a linked Pilot with slot-name support.");
        return;
    }
    string prefix = shipNames.Carrier + "-Mi " + pendingBlockSlot;
    var grid = Me.CubeGrid;
    int stop = Math.Min(slotNameIndex + 24, slotBlocks.Count);
    while (slotNameIndex < stop)
    {
        var block = slotBlocks[slotNameIndex++];
        if (block.Closed || block.CubeGrid != grid) continue;
        string name = shipNames.SlottedBlockName(block.CustomName, pendingBlockSlot);
        if (!slotNamesCommitted)
        {
            if (name.Length <= prefix.Length || !slotAnchorSuffixes.Contains(name.Substring(prefix.Length + 1))) continue;
            if (slotAnchorNames.Contains(name))
            {
                ReportRegistration("Miner block naming held. Duplicate " + name + " on this grid.");
                pendingBlockSlot = ""; return;
            }
            slotAnchors.Add(block); slotAnchorNames.Add(name);
        }
        else if (block.CustomName != name)
        {
            try { block.CustomName = name; }
            catch (Exception error) { HoldSlotNaming("Could not rename " + block.EntityId + ". " + error.Message); return; }
            if (block.CustomName != name) { HoldSlotNaming("Name change refused for " + block.EntityId + "."); return; }
        }
    }
    if (slotNameIndex < slotBlocks.Count) return;
    if (!slotNamesCommitted)
    {
        if (!CommitSlotAnchors(prefix)) return;
        slotNamesCommitted = true; slotNameIndex = 0;
        return;
    }
    if (grid.CustomName != prefix) grid.CustomName = prefix;
    completedBlockSlot = pendingBlockSlot; pendingBlockSlot = "";
    slotBlocks.Clear(); slotAnchors.Clear(); slotAnchorNames.Clear();
    RefreshMinerCargoStatsBlocks(); CacheOreTransferBlocks();
    SendModule("blockNamesReady", completedBlockSlot);
    ScriptLog("Miner block names verified for " + prefix + ".");
}

void HoldSlotNaming(string reason)
{
    ReportRegistration("Miner block naming held. " + reason);
    pendingBlockSlot = "";
}

bool CommitSlotAnchors(string prefix)
{
    if (slotAnchorNames.IndexOf(prefix + " Prog. Block (Commander)") != slotAnchors.IndexOf(Me)
        || !slotAnchors.Contains(Me) || !slotAnchors.Contains(modulePeer) || !slotAnchors.Contains(rc))
    { HoldSlotNaming("Commander, Pilot or remote changed during naming."); return false; }
    string previous = Me.CustomData;
    var originals = new List<string>();
    try
    {
        string data = ShipNames.WithMinerSlot(previous, pendingBlockSlot);
        for (int i = 0; i < slotAnchors.Count; i++)
        {
            var block = slotAnchors[i];
            if (block.Closed || block.CubeGrid != Me.CubeGrid) throw new Exception("Startup block disappeared.");
            originals.Add(block.CustomName);
            if (block.CustomName != slotAnchorNames[i]) block.CustomName = slotAnchorNames[i];
            if (block.CustomName != slotAnchorNames[i]) throw new Exception("Name change refused for " + block.EntityId + ".");
        }
        if (Me.CustomData != data) Me.CustomData = data;
        if (Me.CustomData != data) throw new Exception("Commander refused its slot.");
    }
    catch (Exception error)
    {
        for (int i = originals.Count - 1; i >= 0; i--)
            if (!slotAnchors[i].Closed && slotAnchors[i].CubeGrid == Me.CubeGrid && slotAnchors[i].CustomName != originals[i])
                slotAnchors[i].CustomName = originals[i];
        if (Me.CustomData != previous) Me.CustomData = previous;
        HoldSlotNaming(error.Message); return false;
    }
    shipNames.Slot = pendingBlockSlot;
    return true;
}
