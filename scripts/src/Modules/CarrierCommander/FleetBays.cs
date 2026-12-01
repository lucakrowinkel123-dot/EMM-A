class FleetBay
{
    public string Stored = "", Revision = "";
    public int Count = -1, StoreOperation;
    public bool Retired;
    public Vector3D Center, Forward, Up, Half;
}
readonly FleetBay[] fleetBays = { new FleetBay(), new FleetBay(), new FleetBay(), new FleetBay() };
string fleetBayMember = "", fleetBayKind = "", fleetBayStep = "", fleetBayCommand = "", fleetBayMove = "";
int fleetBayIndex, fleetBayRequest, fleetBayOperation, fleetBayClock, fleetBayPoll;
int fleetBaySequence;
long fleetDeployRequest;
bool fleetBayManual, fleetBayPark, fleetBayStopping, fleetBayRequestUnissued;
const string DeployTimeoutHold = "Hangar operation held: Timed out waiting for Hangar mod confirmation.";
const string StoreContainmentHold = "Hangar operation held: ERROR: Grids must be entirely within the hangar zone.";
const string NativeStoreSaved = "Hangar contents saved successfully.";
const string ConfirmationTimeout = "HangarManager confirmation timed out (60 simulation seconds).";
const string ContentsTimeout = "Server contents refresh timed out; occupancy remains unknown.";
string fleetCycleMiner = "";
IMyTerminalBlock FleetBayBlock(int index)
{
    IMyTerminalBlock block = GridTerminalSystem.GetBlockWithName(Ca("Hangar - " + (char)('A' + index)));
    return block != null && block.CubeGrid == Me.CubeGrid ? block : null;
}
bool FleetConnected(MinerSlot slot)
{
    return slot != null && slot.Fleet != null && carrierConnector != null && GetCarrierConnectorStatus() == MyShipConnectorStatus.Connected
        && carrierConnector.OtherConnector != null && carrierConnector.OtherConnector.EntityId == slot.Fleet.Connector;
}
bool FleetSend(MinerSlot slot, string command)
{
    if (!LiveMiner(slot)) return false;
    IGC.SendBroadcastMessage(slot.CommandTag, command); return true;
}
bool ReadHangarTimer(MyIni ini)
{
    return hangarManagerTimer != null && ini.TryParse(hangarManagerTimer.CustomData ?? "");
}
bool WaitingForHangar(string status)
{
    return status == "Pending" || status == "Requested" || status.Length == 0;
}
void FleetBayIssue(string command, string step = null)
{
    fleetBayCommand = command; fleetBayStep = step ?? command; fleetBayClock = 0;
    fleetBayRequestUnissued = true;
    MyIni ini = new MyIni();
    if (!ReadHangarTimer(ini)) { FleetBayFail("HangarManager timer is unavailable or invalid."); return; }
    fleetBayRequest = Math.Max(fleetBayRequest, Math.Max(ini.Get("HangarManager", "RequestId").ToInt32(0), ini.Get("HangarManagerResult", "RequestId").ToInt32(0))) + 1;
    if (fleetBayRequest <= 0) { FleetBayFail("Hangar request sequence exhausted."); return; }
    fleetBayRequestUnissued = false;
    SaveState(); WriteFleetBayRequest(ini);
}
void WriteFleetBayRequest(MyIni ini)
{
    IMyTerminalBlock block = FleetBayBlock(fleetBayIndex); if (block == null) { FleetBayFail("Selected hangar is missing."); return; }
    ini.Set("HangarManager", "Hangar", block.CustomName); ini.Set("HangarManager", "Command", fleetBayCommand);
    ini.Set("HangarManager", "RequestId", fleetBayRequest); ini.Set("HangarManager", "Slot", 1);
    hangarManagerTimer.CustomData = ini.ToString();
}
void FleetBayFail(string reason)
{
    fleetRechecking = false;
    fleetRecoveryError = "Hangar operation held: " + reason;
    fleetRetryAfter = runtime + 3600;
    if (((fleetBayKind == "Inspect" || PreDeployInspection()) && reason.Contains("timed out") || HeldDeployTimeout()) && !fleetBayManual)
    {
        if (fullAutoEnabled && fleetWork != null) fullAutoEnableStationaryTicks = 1;
    }
    else fullAutoEnableStationaryTicks = 0;
    // A read-only idle startup check has no motion to abort on the Miner.
    AbortEmma3Mission(fleetRecoveryError, !FleetRecheckIdle());
}
bool StartFleetBay(MinerSlot slot, int bay, string kind, bool manual = false, bool park = false)
{
    if (fleetBayKind.Length > 0) return fleetBayMember == slot.Fleet.Identity && fleetBayKind == kind;
    if (bay != slot.Fleet.HomeBay || bay < 0 || bay >= fleetBays.Length || FleetBayBlock(bay) == null) return false;
    fleetBayMember = slot.Fleet.Identity; fleetBayIndex = bay; fleetBayKind = kind;
    fleetBayManual = manual; fleetBayPark = park;
    slot.HangarStoreReadyReceived = slot.HangarStoreAcceptedReceived = slot.HangarOnlineReceived = false;
    if (kind == "Store")
    {
        if (!FleetConnected(slot) || fleetBays[bay].Stored.Length > 0) { fleetBayKind = fleetBayMember = ""; return false; }
        if (fleetBaySequence == int.MaxValue) { FleetBayFail("Hangar operation sequence exhausted."); return false; }
        fleetBayOperation = ++fleetBaySequence; slot.HangarOperationId = fleetBayOperation;
    }
    else fleetBayOperation = fleetBays[bay].StoreOperation;
    fleetBayMove = ""; fleetDeployRequest = 0; StartContentsInspection(); return true;
}
bool EnsureFleetStored(MinerSlot slot)
{
    if (slot.Fleet.StoredBay >= 0) return true;
    if (!FleetConnected(slot)) return false;
    YieldQueuedDeployment();
    MyIni reference;
    if (TryReadEmma3Bridge(out reference) && reference.Get("EMMA3", "minerDimensions").ToString("").Length == 0
        && reference.Get("EMMA3", "minerDimensionsCapture").ToBoolean(false)
        && reference.Get("EMMA3", "minerDimensionsCaptureIdentity").ToString("") == slot.Fleet.Identity) return false;
    int bay = slot.Fleet.HomeBay;
    if (VerifiedEmptyBay(bay)) return StartFleetBay(slot, bay, "Store");
    return fleetRegisterMiner != slot.Fleet.Identity && bay >= 0 && bay < fleetBays.Length
        && !fleetBays[bay].Retired && fleetBays[bay].Stored.Length == 0 && fleetBays[bay].Count < 0
        && StartFleetBay(slot, bay, "Store");
}
void YieldQueuedDeployment()
{
    // A returned ship needs the connector-to-bay path before the next launch.
    // Token is before Enable/Deploy; never cancel issued or staged movement.
    if (fleetBayKind != "Deploy" || fleetBayStep != "Token" || fleetBayCommand != "RefreshPose"
        || fleetBayMove != "" || fleetBayManual || fleetBayPark || fleetRecoveryError != "") return;
    var slot = FindFleetSlot(fleetBayMember);
    var traffic = fleetState.Traffic;
    if (!LiveMiner(slot) || slot.Fleet.StoredBay != fleetBayIndex || fleetBays[fleetBayIndex].Stored != fleetBayMember
        || traffic.Owner == fleetBayMember || traffic.Staging(fleetBayMember)) return;
    traffic.StopForReturn(fleetBayMember);
    FinishFleetBay(false);
}
bool EnsureFleetDeployed(MinerSlot slot)
{
    return slot.Fleet.StoredBay < 0 || StartFleetBay(slot, slot.Fleet.StoredBay, "Deploy");
}
void PumpFleetBay()
{
    MinerSlot slot = fleetBayMember == "" ? null : FindFleetSlot(fleetBayMember);
    bool lost = slot != null && slot.Fleet.Lost;
    if (fleetRechecking)
    {
        if (!scriptPaused || !FleetRecheckIdle()) { fleetRechecking = false; return; }
        if (fleetBayKind.Length == 0 && fleetStartupBay >= fleetBays.Length)
        {
            MyIni bridge;
            if (TryReadEmma3Bridge(out bridge) && bridge.Get("EMMA3","state").ToString() == "aborted"
                && bridge.Get("EMMA3","message").ToString() == fleetRecoveryError)
            {
                bridge.Set("EMMA3","state","idle"); bridge.Delete("EMMA3","message"); WriteEmma3Bridge(bridge);
            }
            fleetRechecking = fleetRecheckPending = false; fleetRecoveryError = ""; SaveState();
            fleetRecheckRequests.Clear();
            ScriptLog("Hangars verified."); return;
        }
    }
    else if (fleetRecoveryError.Length > 0)
    {
        if (lost && fleetRecoveryError.StartsWith("Hangar operation held: ", StringComparison.Ordinal))
        {
            if (fleetRecoveryError != LostBayHold) { fleetRecoveryError = ""; SaveState(); }
            fleetBayClock += UpdateTickDelta();
            if (runtime % 60 == 0) DrainLostFleetBay(slot);
            return;
        }
        if (fleetBayKind == "Deploy" && fleetBayStep == "Deploy" && fleetBayCommand == "RefreshContents")
        {
            if (runtime % 60 == 0 && HeldDeployTimeout())
            {
                CheckHeldDeployment();
                if (HeldDeployTimeout() && runtime >= fleetRetryAfter) RetryHeldDeploy();
            }
            return;
        }
        if (runtime % 60 == 0 && fleetBayKind == "Store" && fleetBayCommand == "Store" && fleetBayStep == "Store"
            && (fleetRecoveryError == "Hangar operation held: " + NativeStoreSaved
                || fleetBayStopping && fleetRecoveryError == StoreContainmentHold && FleetConnected(slot)))
        {
            var receipt = new MyIni();
            var block = FleetBayBlock(fleetBayIndex);
            if (block != null && ReadHangarTimer(receipt) && InspectionReceiptMatches(receipt, block, "Store")
                && receipt.Get("HangarManagerResult", "Status").ToString("") == "Error"
                && "Hangar operation held: " + receipt.Get("HangarManagerResult", "Message").ToString("") == fleetRecoveryError)
            {
                if (fleetRecoveryError == StoreContainmentHold)
                {
                    fleetRecoveryError = ""; scriptPaused = false;
                    FleetBayIssue("RefreshContents");
                }
                else VerifyReportedStore(receipt, block);
            }
        }
        if (runtime % 60 == 0 && (fleetRecoveryError.Contains("timed out") || fleetRecheckPending && DockedPoseHold()))
        {
            if (HeldDeployTimeout() && runtime >= fleetRetryAfter) RetryHeldDeploy();
            else TryRecheckHangars(false, true);
        }
        return;
    }
    else if (!lost
        && (cockpitAbortPaused || scriptPaused && fleetBayKind != "" && fleetBayKind != "Inspect")
        && !(fleetBayKind == "Deploy" && fleetBayStep == "Disable" && (fleetBayStopping || !fleetBayManual && fleetBayMove != ""))
        && !(fleetBayKind == "Store" && (fleetBayStep == "Store" && fleetBayCommand == "RefreshContents"
            || fleetBayStep == "Disable" && fleetBays[fleetBayIndex].Stored == fleetBayMember))) return;
    if (fleetBayKind.Length == 0)
    {
        MinerSlot cycle = FindFleetSlot(fleetCycleMiner);
        if (!scriptPaused && LiveMiner(cycle) && cycle.Fleet.StoredBay >= 0) StartFleetBay(cycle, cycle.Fleet.StoredBay, "Deploy", true);
        else BeginFleetInspection();
        PumpSelectedDeploy();
        return;
    }
    fleetBayClock += UpdateTickDelta();
    if (--fleetBayPoll > 0) return; fleetBayPoll = 60;
    if (fleetBayKind == "Inspect") { PumpFleetInspection(); return; }
    if (slot == null) { FleetBayFail("Hangar transaction has no registered identity."); return; }
    if (lost) { DrainLostFleetBay(slot); return; }
    FleetBay bay = fleetBays[fleetBayIndex];
    if (fleetBayStep == "ReturnDock")
    {
        if (fleetBayPark)
        {
            if (FleetConnected(slot)) fleetBayClock = 0;
            else if (slot.HangarOnlineReceived && slot.StatusAgeSeconds <= 10 && fleetState.Traffic.Owner != fleetBayMember)
            { slot.ManualParked = true; FinishFleetBay(); return; }
            if (!SendFleetEndpoint(slot)) { FleetBayFail("Carrier service connector unavailable."); return; }
        }
        else if (FleetConnected(slot)) { if (fleetCycleMiner == slot.Fleet.Identity) fleetCycleMiner = ""; FinishFleetBay(); return; }
        FleetSend(slot, fleetBayMove);
        if (fleetBayClock >= 36000) FleetBayFail("Deployed miner did not finish its docking or parking approach.");
        return;
    }
    if (fleetBayStep == "Move" || fleetBayStep == "Prepare")
    {
        if (fleetBayStep == "Move" && slot.HangarStoreReadyReceived && fleetState.Traffic.Owner == slot.Fleet.Identity && fleetState.Traffic.OwnerKind == "Store"
            && slot.FleetPilotGrant == -fleetState.Traffic.GrantId) { FleetBayIssue("Enable"); return; }
        if (FleetConnected(slot) && slot.HangarStoreAcceptedReceived) fleetBayClock = 0;
        if (!slot.HangarStoreAcceptedReceived) FleetSend(slot, fleetBayMove);
        if (fleetBayClock >= 36000) FleetBayFail("Miner did not reach its hangar (10 simulation minutes).");
        return;
    }
    if (fleetBayStep == "Delay") { if (fleetBayClock >= 60) FleetBayIssue(fleetBayKind); return; }
    if (fleetBayStep == "Token")
    {
        if (fleetDeployRequest == 0)
        {
            fleetDeployRequest = fleetState.Traffic.NextRequest(slot.Fleet.Identity, moduleSequence);
            if (fleetDeployRequest <= 0 || !fleetState.Request(slot.Fleet.Identity, slot.Fleet.Commander, fleetDeployRequest, "Deploy", (emma3MissionId.Length == 0 ? "manual" : emma3MissionId) + "/deploy"))
            { FleetBayFail("Deployment token request was rejected."); return; }
            SaveState();
        }
        if (fleetState.Traffic.Owner == slot.Fleet.Identity && fleetState.Traffic.OwnerKind == "Deploy" || fleetState.Traffic.Staging(slot.Fleet.Identity)) FleetBayIssue("Enable");
        return;
    }
    MyIni result = new MyIni(); if (!ReadHangarTimer(result)) { if (fleetBayClock >= 3600) FleetBayFail(ConfirmationTimeout); return; }
    int current = result.Get("HangarManager", "RequestId").ToInt32(0);
    if (current > fleetBayRequest) { FleetBayFail("HangarManager command was replaced externally."); return; }
    var status = "";
    if (result.Get("HangarManagerResult", "RequestId").ToInt32(0) == fleetBayRequest && result.Get("HangarManagerResult", "Command").ToString("") == fleetBayCommand)
        status = result.Get("HangarManagerResult", "Status").ToString("");
    else if (current < fleetBayRequest) WriteFleetBayRequest(result);
    if (WaitingForHangar(status))
    { if (fleetBayClock >= 3600) FleetBayFail(ConfirmationTimeout); return; }
    if (status != "Success")
    {
        var reason = result.Get("HangarManagerResult", "Message").ToString("HangarManager failed");
        if (status == "Error" && reason == NativeStoreSaved && fleetBayKind == "Store" && fleetBayStep == "Store" && fleetBayCommand == "Store")
        {
            var block = FleetBayBlock(fleetBayIndex);
            if (block != null && InspectionReceiptMatches(result, block, "Store") && VerifyReportedStore(result, block)) return;
        }
        FleetBayFail(reason); return;
    }
    if (fleetBayCommand == "RefreshContents")
    {
        IMyTerminalBlock block = FleetBayBlock(fleetBayIndex);
        if (!ReadFleetInventory(block, out bay.Count, out bay.Revision))
        { FleetBayFail("Hangar contents remain Unknown."); return; }
        bool verifying = fleetBayStep == "Store";
        if (bay.Count != (fleetBayKind == "Store" && !verifying ? 0 : 1)) { FleetBayFail("Hangar contents do not match the tracked operation."); return; }
        if (fleetBayStopping || verifying)
        {
            if (!InspectionReceiptMatches(result, block) || bay.Revision.Length == 0) { FleetBayFail("Invalid contents receipt."); return; }
            if (verifying)
            {
                if (!SameInspectedBay(result, block) || !HangarJournalMatches(result, block, "Inspecting")
                    || result.Get("HangarManagerResult", "Message").ToString("") != "Fresh hangar contents published: 1.")
                { FleetBayFail("Invalid contents receipt."); return; }
                CommitStoredMiner(slot, bay); return;
            }
            FleetBayIssue("Disable"); return;
        }
        if (fleetBayKind == "Store")
        {
            fleetBayStep = "Prepare"; fleetBayClock = 0;
            fleetBayMove = "HangarPrepare|" + fleetBayOperation;
            SaveState(); FleetSend(slot, fleetBayMove); return;
        }
        FleetBayIssue("RefreshPose"); return;
    }
    if (fleetBayStep == "RefreshPose")
    {
        var block = FleetBayBlock(fleetBayIndex);
        if (block == null || result.Get("HangarManagerPose", "RequestId").ToInt32(0) != fleetBayRequest
            || result.Get("HangarManagerPose", "Hangar").ToString("") != block.CustomName
            || !TryParseV3(result.Get("HangarManagerPose", "Center").ToString(""), out bay.Center)
            || !TryParseV3(result.Get("HangarManagerPose", "Forward").ToString(""), out bay.Forward)
            || !TryParseV3(result.Get("HangarManagerPose", "Up").ToString(""), out bay.Up)
            || !TryParseV3(result.Get("HangarManagerPose", "HalfExtent").ToString(""), out bay.Half)
            || bay.Forward.LengthSquared() < 0.9 || bay.Up.LengthSquared() < 0.9 || bay.Half.X <= 0 || bay.Half.Y <= 0 || bay.Half.Z <= 0)
        { FleetBayFail("Fresh hangar pose is invalid."); return; }
        if (!bay.Center.IsValid() || !bay.Half.IsValid() || !bay.Forward.IsValid() || !bay.Up.IsValid() || Math.Abs(Vector3D.Dot(bay.Forward, bay.Up)) > 0.001)
        { FleetBayFail("Fresh hangar axes are invalid."); return; }
        if (fleetBayKind == "Deploy") { fleetBayStep = "Token"; fleetBayClock = 0; SaveState(); return; }
        fleetBayMove = "HangarStore|" + FleetBayPosePacket(bay);
        slot.HangarStoreAcceptedReceived = false;
        fleetBayStep = "Move"; fleetBayClock = 0; SaveState();
        if (!SendFleetEndpoint(slot)) { FleetBayFail("Carrier service connector unavailable."); return; }
        FleetSend(slot, fleetBayMove); return;
    }
    if (fleetBayStep == "Enable") { if (fleetBayStopping) { FleetBayIssue("Disable"); return; } fleetBayStep = "Delay"; fleetBayClock = 0; SaveState(); return; }
    if (fleetBayStep == "Store")
    {
        CommitStoredMiner(slot, bay); return;
    }
    if (fleetBayStep == "Deploy") { bay.Count = 0; FleetBayIssue("Disable"); return; }
    if (fleetBayStep != "Disable") return;
    if (fleetBayKind == "Store")
    {
        FleetTraffic traffic = fleetState.Traffic;
        if (fleetBayStopping && slot.Fleet.StoredBay < 0)
        {
            if (FleetConnected(slot) && traffic.Owner == fleetBayMember && traffic.OwnerKind == "Store")
                fleetState.Release(fleetBayMember, slot.Fleet.Commander, traffic.OwnerRequest, traffic.GrantId);
            ClearStoppedFleetBay(); return;
        }
        if (traffic.Owner != slot.Fleet.Identity || traffic.OwnerKind != "Store") { FleetBayFail("Storage completed without its travel token."); return; }
        fleetState.Release(slot.Fleet.Identity, slot.Fleet.Commander, traffic.OwnerRequest, traffic.GrantId);
        slot.ManualParked = false;
    }
    else if (fleetBayStopping)
    {
        if (slot.Fleet.StoredBay != fleetBayIndex || !(fleetState.Traffic.Staging(fleetBayMember)
            ? fleetState.Traffic.StopForReturn(fleetBayMember)
            : fleetState.Traffic.OwnerKind == "Deploy" && fleetState.Release(fleetBayMember, slot.Fleet.Commander, fleetDeployRequest, fleetState.Traffic.GrantId)))
        { FleetBayFail("Deployment token changed."); return; }
        fleetCycleMiner = ""; FinishFleetBay(); ScriptLog("Miner still stored. Ready to retry."); return;
    }
    else if (slot.Fleet.StoredBay >= 0) return; // Fresh deployed endpoint must rebind before the transaction ends.
    else
    {
        bay.Stored = ""; slot.HangarStored = false;
        if (fleetBayManual)
        {
            fleetBayStep = "ReturnDock"; fleetBayClock = 0;
            fleetBayMove = (fleetBayPark ? "HangarPark|" : "HangarCycleReturnDock|") + FleetBayPosePacket(bay);
            SaveState(); FleetSend(slot, fleetBayMove); return;
        }
    }
    FinishFleetBay();
}
string FleetBayPosePacket(FleetBay bay)
{
    return V3ToString(bay.Center) + "|" + V3ToString(bay.Forward) + "|" + V3ToString(bay.Up) + "|" + NumberR(bay.Half.Y) + "|" + fleetBayOperation;
}
bool HangarJournalMatches(MyIni receipt, IMyTerminalBlock block, string phase)
{
    if (block == null || fleetBayRequest <= 0 || receipt.Get("HangarManagerRecovery", "RequestId").ToInt32(0) != fleetBayRequest
        || receipt.Get("HangarManagerRecovery", "Phase").ToString("") != phase) return false;
    var token = receipt.Get("HangarManagerRecovery", "OperationToken").ToString("");
    if (token == "") return receipt.Get("HangarManagerRecovery", "HangarEntityId").ToInt64(-1) == block.EntityId;
    var bay = new MyIni();
    return bay.TryParse(block.CustomData ?? "") && token == bay.Get("HangarManagerRecovery", "OperationToken").ToString("");
}
bool SameInspectedBay(MyIni receipt, IMyTerminalBlock block)
{
    return block.EntityId.ToString() == fleetBayMove || receipt.Get("HangarManagerRecovery", "HangarEntityId").ToString("") == fleetBayMove
        && receipt.Get("HangarManagerRecovery", "OperationToken").ToString("") != "";
}
void CheckHeldDeployment()
{
    var block = FleetBayBlock(fleetBayIndex);
    var ini = new MyIni();
    if (block == null || !ReadHangarTimer(ini) || !SameInspectedBay(ini, block)
        || ini.Get("HangarManagerResult","Status").ToString("") != "Success") return;
    var bay = fleetBays[fleetBayIndex];
    int count; string revision;
    var slot = FindFleetSlot(fleetBayMember);
    var traffic = fleetState.Traffic;
    if (!ReadFleetInventory(block, out count, out revision) || count < 0 || count > 1 || !FreshInspectionReceipt(ini, block, count, revision)
        || !LiveMiner(slot) || bay.Stored != fleetBayMember || bay.StoreOperation != fleetBayOperation
        || !(traffic.Owner == fleetBayMember && traffic.OwnerKind == "Deploy" && traffic.OwnerRequest == fleetDeployRequest || traffic.Staging(fleetBayMember) && traffic.Stage.Request == fleetDeployRequest)
        || fleetBayStopping && count == 0 || count == 1 && slot.Fleet.StoredBay != fleetBayIndex) return;
    bay.Count = count;
    fleetBayStopping = count == 1;
    fleetRecoveryError = "";
    FleetBayIssue("Disable");
}
bool VerifyReportedStore(MyIni receipt, IMyTerminalBlock block)
{
    MinerSlot slot = FindFleetSlot(fleetBayMember);
    if (!LiveMiner(slot) || slot.Fleet.StoredBay >= 0 || fleetBays[fleetBayIndex].Stored.Length != 0
        || fleetState.Traffic.Owner != fleetBayMember || fleetState.Traffic.OwnerKind != "Store"
        || !HangarJournalMatches(receipt, block, "Issued") || receipt.Get("HangarManagerRecovery", "InitialContents").ToInt32(-1) != 0) return false;
    // Keep the original Store phase and miner. Only its read-only confirmation can be replayed.
    fleetRecoveryError = ""; fleetBayMove = block.EntityId.ToString(); FleetBayIssue("RefreshContents", "Store"); return true;
}
void CommitStoredMiner(MinerSlot slot, FleetBay bay)
{
    fleetBorders.Release(slot.Fleet.Identity, fleetBorders.OwnedPlane(slot.Fleet.Identity));
    bay.Stored = slot.Fleet.Identity; bay.StoreOperation = fleetBayOperation; bay.Count = 1;
    slot.Fleet.StoredBay = fleetBayIndex; slot.HangarStored = true; FleetBayIssue("Disable");
}
void FinishFleetBay(bool complete = true)
{
    if (complete) CompleteRegistrationStore();
    fleetBayStopping = false; fleetBayKind = fleetBayStep = fleetBayMember = fleetBayCommand = fleetBayMove = ""; fleetBayClock = 0; SaveState();
}
const string LostBayReason = "Lost Miner bay shutdown unconfirmed.";
const string LostBayHold = "Hangar operation held: " + LostBayReason;
void DrainLostFleetBay(MinerSlot slot)
{
    FleetBay bay = fleetBays[fleetBayIndex]; bay.Stored = slot.Fleet.Identity; bay.Count = -1; bay.Retired = true;
    // Reporting lost releases traffic immediately. The bay remains reserved;
    // already-issued physical commands are reconciled separately from mining.
    if (fleetBayStep == "Move" || fleetBayStep == "Token" || fleetBayStep == "Delay" || fleetBayStep == "Prepare" || fleetBayStep == "ReturnDock")
    { FleetBayIssue("Disable"); return; }
    var result = new MyIni();
    var block = FleetBayBlock(fleetBayIndex);
    var status = block != null && ReadHangarTimer(result) && InspectionReceiptMatches(result, block, fleetBayCommand)
        ? result.Get("HangarManagerResult", "Status").ToString("") : "";
    if (WaitingForHangar(status))
    { if (fleetBayClock >= 3600 && fleetRecoveryError == "") FleetBayFail(LostBayReason); return; }
    if (fleetBayStep == "Disable")
    {
        if (status == "Success") { fleetRecoveryError = ""; FinishFleetBay(); }
        else if (fleetRecoveryError == "") FleetBayFail(LostBayReason);
        return;
    }
    if (fleetBayCommand == "Store" && fleetBayStep == "Store" && status == "Success")
    {
        slot.Fleet.StoredBay = fleetBayIndex; bay.StoreOperation = fleetBayOperation;
        fleetBorders.Release(slot.Fleet.Identity, fleetBorders.OwnedPlane(slot.Fleet.Identity));
    }
    fleetRecoveryError = ""; FleetBayIssue("Disable");
}
void WriteFleetBays(MyIni ini)
{
    ini.Set("FleetBay", "recheck", fleetRecheckPending);
    ini.Set("FleetBay", "unissued", fleetBayRequestUnissued);
    ini.Set("FleetBay", "member", fleetBayMember); ini.Set("FleetBay", "kind", fleetBayKind); ini.Set("FleetBay", "step", fleetBayStep);
    ini.Set("FleetBay", "bay", fleetBayIndex); ini.Set("FleetBay", "request", fleetBayRequest); ini.Set("FleetBay", "operation", fleetBayOperation);
    ini.Set("FleetBay", "stopping", fleetBayStopping);
    ini.Set("FleetBay", "clock", fleetBayClock); ini.Set("FleetBay", "command", fleetBayCommand); ini.Set("FleetBay", "move", fleetBayMove); ini.Set("FleetBay", "deployRequest", fleetDeployRequest);
    ini.Set("FleetBay", "sequence", fleetBaySequence);
    ini.Set("FleetBay", "manual", fleetBayManual);
    ini.Set("FleetBay", "park", fleetBayPark);
    ini.Set("FleetBay", "pendingDeploy", fleetPendingDeploy);
    ini.Set("FleetBay", "cycle", fleetCycleMiner);
    for (int i = 0; i < fleetBays.Length; i++)
    {
        FleetBay bay = fleetBays[i]; string section = "FleetBay" + i;
        ini.Set(section, "stored", bay.Stored); ini.Set(section, "operation", bay.StoreOperation);
        ini.Set(section, "retired", bay.Retired);
        ini.Set(section, "center", V3ToString(bay.Center)); ini.Set(section, "forward", V3ToString(bay.Forward));
        ini.Set(section, "up", V3ToString(bay.Up)); ini.Set(section, "half", V3ToString(bay.Half));
    }
}
void ReadFleetBays(MyIni ini)
{
    fleetBayStopping = ini.Get("FleetBay", "stopping").ToBoolean(false);
    fleetBayRequestUnissued = ini.Get("FleetBay", "unissued").ToBoolean(false);
    fleetRecheckPending = ini.Get("FleetBay", "recheck").ToBoolean(false);
    fleetBayMember = ini.Get("FleetBay", "member").ToString(""); fleetBayKind = ini.Get("FleetBay", "kind").ToString("");
    fleetBayStep = ini.Get("FleetBay", "step").ToString(""); fleetBayCommand = ini.Get("FleetBay", "command").ToString(""); fleetBayMove = ini.Get("FleetBay", "move").ToString("");
    fleetBayIndex = ini.Get("FleetBay", "bay").ToInt32(0); fleetBayRequest = ini.Get("FleetBay", "request").ToInt32(0);
    fleetBayOperation = ini.Get("FleetBay", "operation").ToInt32(0); fleetBayClock = ini.Get("FleetBay", "clock").ToInt32(0); fleetDeployRequest = ini.Get("FleetBay", "deployRequest").ToInt64(0);
    fleetBaySequence = ini.Get("FleetBay", "sequence").ToInt32(0);
    fleetBayManual = ini.Get("FleetBay", "manual").ToBoolean(false);
    fleetBayPark = ini.Get("FleetBay", "park").ToBoolean(false);
    fleetPendingDeploy = ini.Get("FleetBay", "pendingDeploy").ToString("");
    fleetCycleMiner = ini.Get("FleetBay", "cycle").ToString("");
    if (fleetBayIndex < 0 || fleetBayIndex >= fleetBays.Length || fleetBayClock < 0 || fleetBayKind.Length > 0 && (fleetBayKind != "Inspect" && fleetBayKind != "Store" && fleetBayKind != "Deploy" || fleetBayKind != "Inspect" && fleetBayMember.Length == 0)) fleetRecoveryError = "Invalid saved hangar transaction";
    if (fleetRecoveryError == "" && fleetState != null && fleetBayKind == "Store" && !fleetState.Roster.MatchPendingStore(fleetBayMember, fleetBayIndex))
        fleetRecoveryError = "Saved Store conflicts with assigned hangar.";
    for (int i = 0; i < fleetBays.Length; i++)
    {
        FleetBay bay = fleetBays[i]; string section = "FleetBay" + i;
        bay.Stored = ini.Get(section, "stored").ToString(""); bay.StoreOperation = ini.Get(section, "operation").ToInt32(0);
        bay.Retired = ini.Get(section, "retired").ToBoolean(false);
        fleetBaySequence = Math.Max(fleetBaySequence, bay.StoreOperation);
        TryParseV3(ini.Get(section, "center").ToString(""), out bay.Center); TryParseV3(ini.Get(section, "forward").ToString(""), out bay.Forward);
        TryParseV3(ini.Get(section, "up").ToString(""), out bay.Up); TryParseV3(ini.Get(section, "half").ToString(""), out bay.Half);
    }
}

void ClearStoppedFleetBay()
{
    if (fleetBayStopping && !fleetState.Traffic.StopForReturn(fleetBayMember)) return;
    FinishFleetBay(false);
}
void CancelFleetStorage(long source, MyIni payload)
{
    var identity = payload.Get("Fleet", "identity").ToString("");
    long stop = payload.Get("Fleet", "stop").ToInt64(0);
    if (stop <= 0 || fleetState == null) return;
    if (ReplyFleetRetirement(source, identity)) return;
    if (!fleetState.Authenticate(identity, source)) return;
    MinerSlot slot = FindFleetSlot(identity); if (slot == null) return;
    if (stop > slot.FleetStopSequence)
    {
        if (!CancelFleetStorageIntent(slot))
        {
            if (fleetBayStopping) { slot.FleetStopSequence = stop; SaveState(); }
            return;
        }
        slot.FleetStopSequence = stop;
        InspectAfterDockedStop(slot);
        // This authenticated acknowledgement changes durable traffic authority
        // even while a separate hangar fault preserves the recovery checkpoint.
        fleetRestoreRaw = fleetState.Save();
        SaveState();
        ScriptLog("Miner stopped; pending storage cancelled.");
    }
    if (fleetBayStopping && fleetBayMember == identity) return;
    var reply = new MyIni(); reply.Set("Fleet", "identity", identity); reply.Set("Fleet", "stop", stop);
    reply.Set("Fleet", "operation", slot.FleetStopOperation);
    FleetTraffic traffic = fleetState.Traffic;
    bool owns = traffic.Owner == identity;
    reply.Set("Fleet", "grant", owns ? traffic.GrantId : 0);
    reply.Set("Fleet", "request", owns ? traffic.OwnerRequest : 0);
    reply.Set("Fleet", "scope", owns ? traffic.OwnerScope : "");
    reply.Set("Fleet", "next", traffic.NextRequest(identity, stop));
    SendFleetPacket(source, "storeCancelled", reply);
    if (owns) LogTokenSent(traffic, slot.FleetPilotEpoch);
}

void ClearMinerOrders(string identity)
{
    if (fleetRegisterMiner == identity) fleetRegisterMiner = "";
    if (fleetCycleMiner == identity) fleetCycleMiner = "";
    if (fleetPendingDeploy == identity) fleetPendingDeploy = "";
}
bool CancelFleetStorageIntent(MinerSlot slot)
{
    var identity = slot.Fleet.Identity;
    ClearMinerOrders(identity);
    slot.RecallRequested = false;
    if (fleetBayMember == identity && fleetBayKind == "Store")
    {
        slot.FleetStopOperation = Math.Max(slot.FleetStopOperation, fleetBayOperation);
        if (fleetBayStopping) return false;
        if (fleetBayStep == "Enable" || fleetBayStep == "Delay" || fleetBayStep == "Store" || fleetBayStep == "Disable")
        {
            fleetBayStopping = true;
            if (fleetBayStep == "Delay") FleetBayIssue("Disable");
            return false;
        }
        if (fleetRecoveryError == "Hangar operation held: Miner did not reach its hangar (10 simulation minutes).")
        { fleetRecoveryError = ""; scriptPaused = false; }
        ClearStoppedFleetBay();
    }
    return fleetState.Traffic.StopForReturn(identity);
}
void StopCarrierStorage()
{
    fleetRegisterMiner = fleetCycleMiner = "";
    MinerSlot slot = FindFleetSlot(fleetBayMember);
    if (slot != null && slot.Fleet != null && fleetBayKind == "Store") CancelFleetStorageIntent(slot);
    // Stop ends the current work; unlike Pause it allows a later manual Dock.
    // An in-flight deployment or a different recovery error remains held.
    scriptPaused = fleetBayKind == "Deploy" || fleetRecoveryError.Length > 0;
    SaveState();
}
