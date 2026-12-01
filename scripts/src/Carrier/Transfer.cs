string carrierUnloadCargoTag { get { return Ca("Cargo Container"); } }
readonly List<IMyTerminalBlock> carrierUnloadTargets = new List<IMyTerminalBlock>();
readonly List<IMyInventory> carrierUnloadSources = new List<IMyInventory>();
readonly List<string> carrierUnloadSlots = new List<string>();
IMyBroadcastListener carrierUnloadListener;
DockUnloadRequest carrierUnloadRequest;
long carrierUnloadPeer;
bool carrierUnloadPeerVerified;
const int carrierUnloadPhaseNone = 0, carrierUnloadPhaseDelay = 1, carrierUnloadPhasePeer = 2, carrierUnloadPhaseResolve = 3, carrierUnloadPhaseRead = 4, carrierUnloadPhaseTransfer = 5, carrierUnloadPhaseVerify = 6, carrierUnloadPhaseBlocked = 7, carrierUnloadPhaseComplete = 8, carrierUnloadPhaseCancelled = 9, carrierUnloadPhaseSaving = 10;
int carrierUnloadPhase;
int carrierUnloadDelay, carrierUnloadLease, carrierUnloadPollTicks = 4, carrierUnloadWorkTicks;
int carrierUnloadResolveIndex, carrierUnloadResolveAttempts, carrierUnloadSourceIndex, carrierUnloadTargetIndex, carrierUnloadTargetAttempts;
bool carrierUnloadMovedThisPass;
long carrierUnloadSaveRevision;
string pendingPluginIntent = "";
string closedUnloadPrefix = "";
string carrierUnloadPrefix = "";
MyInventoryItem? carrierUnloadItem;
MyInventoryItem? carrierUnloadBeforeItem;

// Each peak is the sum of measured work in one Commander update. Waiting between updates is excluded.
struct UnloadTiming
{
    int tick, calls;
    long elapsed, peak;
    public void Add(int now, long start)
    {
        long duration = Math.Max(0L, DateTime.UtcNow.Ticks - start);
        elapsed = now == tick ? elapsed + duration : duration;
        tick = now;
        peak = Math.Max(peak, elapsed);
        calls++;
    }
    public override string ToString()
    {
        return (peak / 10000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "ms/" + calls;
    }
}
UnloadTiming cargoTiming, oreSaveTiming;
long unloadTimingSession, firstUnloadRevision, lastUnloadRevision;
bool pluginUnloadTiming;

void StartUnloadTiming(long session, bool plugin)
{
    cargoTiming = oreSaveTiming = new UnloadTiming();
    firstUnloadRevision = lastUnloadRevision = 0;
    unloadTimingSession = session;
    pluginUnloadTiming = plugin;
}
void FinishUnloadTiming()
{
    if (unloadTimingSession == 0) return;
    ScriptLog("UNLOAD-PERF " + unloadTimingSession + " peak ms/update, calls: cargo="
        + (pluginUnloadTiming ? "plugin" : cargoTiming.ToString()) + " ore-save=" + oreSaveTiming);
    unloadTimingSession = firstUnloadRevision = lastUnloadRevision = 0;
}
void NoteUnloadRevision(long revision)
{
    if (firstUnloadRevision == 0) firstUnloadRevision = revision;
    lastUnloadRevision = revision;
}
long StartUnloadSaveStep(long revision)
{
    return unloadTimingSession != 0 && firstUnloadRevision > 0 && revision >= firstUnloadRevision ? DateTime.UtcNow.Ticks : 0;
}
void FinishUnloadSaveStep(long start)
{
    if (start == 0) return;
    oreSaveTiming.Add(runtime, start);
    if (_carrierCommittedRevision < lastUnloadRevision) return;
    firstUnloadRevision = lastUnloadRevision = 0;
    if (pluginUnloadTiming) FinishUnloadTiming();
}

void InitializeCarrierUnloading()
{
    GridTerminalSystem.GetBlocksOfType(carrierUnloadTargets, b => b.HasInventory && b.IsSameConstructAs(Me)
        && b.CustomName.IndexOf(carrierUnloadCargoTag, StringComparison.OrdinalIgnoreCase) >= 0);
    carrierUnloadListener = IGC.RegisterBroadcastListener(unloadRequestTag);
}
bool CarrierUnloadDockMatches(DockUnloadRequest request)
{
    var other = carrierConnector == null ? null : carrierConnector.OtherConnector;
    return request != null && other != null
        && carrierConnector.EntityId == request.CarrierConnector
        && GetCarrierConnectorStatus() == MyShipConnectorStatus.Connected
        && other.EntityId == request.MinerConnector
        && other.OtherConnector != null && other.OtherConnector.EntityId == carrierConnector.EntityId;
}
void ReplyCarrierUnload(string state)
{
    if (carrierUnloadRequest == null) return;
    IGC.SendUnicastMessage(carrierUnloadPeer, unloadReplyTag, "UnloadState|" + carrierUnloadRequest.Session
        + "|" + carrierUnloadRequest.CarrierConnector + "|" + carrierUnloadRequest.MinerConnector + "|" + state);
}
void CancelCarrierUnloading()
{
    if (carrierUnloadRequest == null || carrierUnloadPhase == carrierUnloadPhaseCancelled) return;
    carrierUnloadPhase = carrierUnloadPhaseCancelled;
    ClearCarrierUnloadSources();
    carrierUnloadItem = null;
    carrierUnloadBeforeItem = null;
    ReplyCarrierUnload("cancelled");
    if (!pluginUnloadTiming) FinishUnloadTiming();
}
void AcceptCarrierUnload(long sender, string text)
{
    if (string.IsNullOrEmpty(text) || text.Length > 8192) return;
    if (text.StartsWith("Cancel|", StringComparison.Ordinal))
    {
        if (carrierUnloadRequest != null && sender == carrierUnloadPeer
            && text == "Cancel|" + carrierUnloadRequest.Session + "|" + carrierUnloadRequest.CarrierConnector
                + "|" + carrierUnloadRequest.MinerConnector)
            CancelCarrierUnloading();
        return;
    }
    DockUnloadRequest request;
    if (!DockUnloadRequest.TryParse(text, out request) || !CarrierUnloadDockMatches(request)) return;
    if (carrierUnloadPeerVerified && carrierUnloadPhase != carrierUnloadPhaseComplete
        && carrierUnloadPhase != carrierUnloadPhaseCancelled && sender != carrierUnloadPeer
        && CarrierUnloadDockMatches(carrierUnloadRequest)) return;
    if (carrierUnloadRequest != null && sender == carrierUnloadPeer)
    {
        if (request.Session < carrierUnloadRequest.Session) return;
        if (request.Session == carrierUnloadRequest.Session)
        {
            if (request.CarrierConnector != carrierUnloadRequest.CarrierConnector
                || request.MinerConnector != carrierUnloadRequest.MinerConnector
                || request.Mission != carrierUnloadRequest.Mission) return;
            carrierUnloadLease = 900;
            if (carrierUnloadPhase == carrierUnloadPhaseBlocked)
            {
                if (carrierUnloadTargets.Count == 0 || carrierUnloadResolveAttempts < 0)
                {
                    ReplyCarrierUnload("blocked");
                    return;
                }
                if (pendingPluginIntent.Length == 0 && carrierUnloadResolveIndex >= carrierUnloadRequest.Sources.Count && carrierUnloadSources.Count > 0)
                {
                    carrierUnloadSourceIndex = carrierUnloadTargetAttempts = 0;
                    carrierUnloadMovedThisPass = false;
                    carrierUnloadPhase = carrierUnloadPhaseRead;
                }
                else
                {
                    // Retry only advertised IDs; never enumerate the connected grids.
                    carrierUnloadResolveAttempts = 0;
                    DelayCarrierUnload();
                }
            }
            ReplyCarrierUnload(carrierUnloadPhase == carrierUnloadPhaseComplete ? "complete"
                : carrierUnloadPhase == carrierUnloadPhaseCancelled ? "cancelled" : "busy");
            return;
        }
    }
    StartUnloadTiming(request.Session, false);
    carrierUnloadRequest = request;
    carrierUnloadPrefix = "PluginUnloadReport|" + request.Session + "|" + request.Mission + "|";
    carrierUnloadPeer = sender;
    carrierUnloadPeerVerified = false;
    carrierUnloadLease = 900;
    carrierUnloadResolveAttempts = 0;
    carrierUnloadWorkTicks = 0;
    DelayCarrierUnload();
    carrierUnloadItem = null;
    carrierUnloadBeforeItem = null;
    ReplyCarrierUnload("busy");
    ScriptLog("Carrier unloading: 2s delay; " + request.Sources.Count + " sources.");
}
void BlockCarrierUnload(string reason)
{
    carrierUnloadPhase = carrierUnloadPhaseBlocked;
    carrierUnloadItem = null;
    ReplyCarrierUnload("blocked");
    ScriptLog("Carrier unloading blocked: " + reason);
}
bool RecoverPluginUnload(IMyTerminalBlock block)
{
    if (!pendingPluginIntent.StartsWith(block.EntityId + "|", StringComparison.Ordinal)) return true;
    var intent = pendingPluginIntent.Split(new[] {'|'}, 6);
    if (intent.Length != 6) return false;
    int slot;
    uint item;
    double before;
    if (!int.TryParse(intent[1], out slot) || slot < 0 || slot >= block.InventoryCount
        || !uint.TryParse(intent[2], out item) || !TryParseNumber(intent[3], out before)) return false;
    var inventory = block.GetInventory(slot);
    if (inventory == null) return false;
    var remaining = inventory.GetItemByID(item);
    double moved = before - (remaining.HasValue ? (double)remaining.Value.Amount : 0);
    return SettleCarrierUnloadIntent(moved);
}
bool SettleCarrierUnloadIntent(double moved)
{
    MyIni ini;
    if (!TryReadEmma3Bridge(out ini) || ini.Get("EMMA3","unloadIntent").ToString("") != pendingPluginIntent) return false;
    var intent = pendingPluginIntent.Split(new[] {'|'}, 6);
    double credited;
    if (intent.Length != 6 || !TryParseNumber(intent[4], out credited)) return false;
    if (moved > 0)
    {
        var delivery = intent[5] + NumberR(credited + moved);
        if (!HandlePluginUnloadReport(delivery, true)) return false;
        ini.Set("EMMA3","unloadDelivery",miningTotals.DeliveryReceipt);
    }
    pendingPluginIntent = "";
    ini.Delete("EMMA3","unloadIntent");
    WriteEmma3Bridge(ini);
    return true;
}
void ReadCarrierUnloadIntent(MyIni ini)
{
    pendingPluginIntent = ini.Get("EMMA3","unloadIntent").ToString("");
    var fields = pendingPluginIntent.Split(new[] {'|'}, 6);
    // This exact unload finished an empty pass and was checkpointed before release.
    // Never infer completion from the source disappearing or from session ordering.
    if (closedUnloadPrefix.Length == 0 || !HasCarrierProgressCheckpoint(carrierUnloadSaveRevision) || fields.Length != 6
        || !fields[5].StartsWith(closedUnloadPrefix, StringComparison.Ordinal)) return;
    pendingPluginIntent = "";
    ini.Delete("EMMA3","unloadIntent");
    WriteEmma3Bridge(ini);
}
bool AcknowledgeCarrierDelivery(MyIni ini, string delivery)
{
    if (!(miningTotals.DeliveryReceipt == delivery && HasCarrierProgressCheckpoint(pluginDeliveryRevision)
        || closedUnloadPrefix.Length > 0 && delivery.StartsWith(closedUnloadPrefix, StringComparison.Ordinal)
            && HasCarrierProgressCheckpoint(carrierUnloadSaveRevision))) return false;
    ini.Set("EMMA3", "unloadDeliveryAck", delivery);
    WriteEmma3Bridge(ini);
    return true;
}

bool CarrierUnloadFinalized()
{
    MyIni ini;
    if (!TryReadEmma3Bridge(out ini)) return carrierUnloadRequest.Mission.Length == 0 && pendingPluginIntent.Length == 0;
    ReadCarrierUnloadIntent(ini);
    if (pendingPluginIntent.Length != 0) return false;
    string delivery = ini.Get("EMMA3", "unloadDelivery").ToString("");
    return delivery == ini.Get("EMMA3", "unloadDeliveryAck").ToString("") || delivery.Length == 0
        || AcknowledgeCarrierDelivery(ini, delivery);
}
bool PrepareCarrierUnloadIntent(MyInventoryItem item)
{
    if (carrierUnloadRequest.Mission.Length == 0 || !item.Type.TypeId.EndsWith("_Ore", StringComparison.Ordinal)) return true;
    MyIni ini;
    if (!TryReadEmma3Bridge(out ini)) return false;
    // A delayed client bridge write can restore a journal after Resolve finished.
    // Remember it before blocking so the next request resolves its source again.
    ReadCarrierUnloadIntent(ini);
    if (pendingPluginIntent.Length != 0)
    { BlockCarrierUnload("Recovering unload record."); return false; }
    var receipt = miningTotals.DeliveryReceipt;
    if (!receipt.StartsWith(carrierUnloadPrefix, StringComparison.Ordinal) && !HasCarrierProgressCheckpoint(pluginDeliveryRevision))
    {
        RequestCarrierSave(false);
        return false;
    }
    double credited = 0;
    var report = new StringBuilder(carrierUnloadPrefix);
    if (receipt.StartsWith(carrierUnloadPrefix, StringComparison.Ordinal))
    {
        foreach (string row in receipt.Substring(carrierUnloadPrefix.Length).Split(';'))
        {
            int equals = row.IndexOf('=');
            if (equals <= 0) continue;
            if (row.Substring(0, equals) == item.Type.SubtypeId) TryParseNumber(row.Substring(equals + 1), out credited);
            else report.Append(row).Append(';');
        }
    }
    report.Append(item.Type.SubtypeId).Append('=');
    pendingPluginIntent = carrierUnloadSlots[carrierUnloadSourceIndex] + "|" + item.ItemId + "|"
        + NumberR((double)item.Amount) + "|" + NumberR(credited) + "|" + report;
    ini.Set("EMMA3","unloadIntent",pendingPluginIntent);
    WriteEmma3Bridge(ini);
    return true;
}

void UpdateCarrierUnloading()
{
    bool acceptedNew = false;
    carrierUnloadPollTicks -= UpdateTickDelta();
    if (carrierUnloadPollTicks <= 0)
    {
        carrierUnloadPollTicks = 10;
        long previousSession = carrierUnloadRequest == null ? 0 : carrierUnloadRequest.Session;
        int previousPhase = carrierUnloadPhase;
        for (int i = 0; i < 2 && carrierUnloadListener != null && carrierUnloadListener.HasPendingMessage; i++)
        {
            MyIGCMessage message = carrierUnloadListener.AcceptMessage();
            AcceptCarrierUnload(message.Source, message.Data as string);
        }
        acceptedNew = carrierUnloadRequest != null && (previousSession != carrierUnloadRequest.Session
            || previousPhase != carrierUnloadPhaseDelay && carrierUnloadPhase == carrierUnloadPhaseDelay);
    }
    if (carrierUnloadRequest == null || carrierUnloadPhase == carrierUnloadPhaseCancelled
        || carrierUnloadPhase == carrierUnloadPhaseComplete) return;
    if (!CarrierUnloadDockMatches(carrierUnloadRequest))
    {
        CancelCarrierUnloading();
        return;
    }
    if (carrierUnloadPhase == carrierUnloadPhaseBlocked) return;
    carrierUnloadLease -= UpdateTickDelta();
    if (carrierUnloadLease <= 0)
    {
        BlockCarrierUnload("Request expired; awaiting retry.");
        return;
    }
    if (acceptedNew) return; // Do not charge the incoming request for time before it arrived.
    if (carrierUnloadPhase == carrierUnloadPhaseSaving)
    {
        if (!HasCarrierProgressCheckpoint(carrierUnloadSaveRevision))
        {
            RequestCarrierSave(false);
            return;
        }
        if (!CarrierUnloadFinalized()) return;
        carrierUnloadPhase = carrierUnloadPhaseComplete;
        ReplyCarrierUnload("complete");
        ScriptLog("Carrier unloading complete.");
        if (!pluginUnloadTiming) FinishUnloadTiming();
        return;
    }
    if (carrierUnloadPhase == carrierUnloadPhaseDelay)
    {
        carrierUnloadDelay -= UpdateTickDelta();
        if (carrierUnloadDelay > 0) return;
        carrierUnloadPhase = carrierUnloadPhasePeer;
    }
    if (carrierUnloadPhase == carrierUnloadPhasePeer)
    {
        var pb = GridTerminalSystem.GetBlockWithId(carrierUnloadPeer) as IMyProgrammableBlock;
        if (pb == null)
        {
            RetryCarrierUnloadResolution("Miner Commander unavailable.");
            return;
        }
        if (!pb.IsSameConstructAs(carrierConnector.OtherConnector)
            || !shipNames.MatchesMinerBlock(pb.CustomName,"Prog. Block (Commander)"))
        {
            CancelCarrierUnloading();
            return;
        }
        MyIni delivery;
        pendingPluginIntent = "";
        if (TryReadEmma3Bridge(out delivery))
        {
            var record = delivery.Get("EMMA3","unloadDelivery").ToString("");
            if (record.Length > 0 && record != delivery.Get("EMMA3","unloadDeliveryAck").ToString(""))
                HandlePluginUnloadReport(record);
            ReadCarrierUnloadIntent(delivery);
        }
        carrierUnloadPhase = closedUnloadPrefix == carrierUnloadPrefix
            ? carrierUnloadPhaseSaving : carrierUnloadPhaseResolve;
        carrierUnloadPeerVerified = true;
        return;
    }
    if (carrierUnloadPhase == carrierUnloadPhaseResolve)
    {
        if (carrierUnloadResolveIndex >= carrierUnloadRequest.Sources.Count)
        {
            if (pendingPluginIntent.Length > 0)
            { HoldMissingUnloadSource(); return; }
            if (carrierUnloadTargets.Count == 0 || carrierUnloadSources.Count == 0)
            {
                BlockCarrierUnload("Missing cargo targets/sources.");
                return;
            }
            carrierUnloadSourceIndex = carrierUnloadTargetIndex = carrierUnloadTargetAttempts = 0;
            carrierUnloadMovedThisPass = false;
            carrierUnloadItem = null;
            carrierUnloadBeforeItem = null;
            carrierUnloadPhase = carrierUnloadPhaseRead;
            ScriptLog("Unloading (" + carrierUnloadSources.Count + " sources, "
                + carrierUnloadTargets.Count + " targets).");
            return;
        }
        var block = GridTerminalSystem.GetBlockWithId(carrierUnloadRequest.Sources[carrierUnloadResolveIndex]);
        if (block == null)
        {
            RetryCarrierUnloadResolution("Advertised cargo unavailable.");
            return;
        }
        if (!block.HasInventory || !block.IsSameConstructAs(carrierConnector.OtherConnector)
            || !shipNames.TaggedMinerBlock(block.CustomName,"")
            || block is IMyConveyorSorter
            || block is IMyShipConnector && shipNames.TaggedMinerBlock(block.CustomName,"Ejector")
            || block.InventoryCount > 16)
        {
            BlockCarrierUnload("Rejected cargo " + block.EntityId + ".");
            return;
        }
        if (!RecoverPluginUnload(block)) { BlockCarrierUnload("Pending cargo not settled."); return; }
        for (int i = 0; i < block.InventoryCount; i++)
        {
            var inventory = block.GetInventory(i);
            if (inventory == null) { BlockCarrierUnload("Cargo inaccessible."); return; }
            carrierUnloadSources.Add(inventory);
            carrierUnloadSlots.Add(block.EntityId + "|" + i);
        }
        carrierUnloadResolveIndex++;
        return; // At most one advertised source block is resolved per update.
    }
    carrierUnloadWorkTicks -= UpdateTickDelta();
    if (carrierUnloadWorkTicks > 0) return;
    carrierUnloadWorkTicks = 10;
    if (carrierUnloadPhase == carrierUnloadPhaseRead)
    {
        if (carrierUnloadSourceIndex >= carrierUnloadSources.Count)
        {
            if (carrierUnloadMovedThisPass)
            {
                carrierUnloadMovedThisPass = false;
                carrierUnloadSourceIndex = 0; // Verify an empty pass after the last actual delivery.
                return;
            }
            // The miner must not finish its path until the delivered totals are
            // durable, but serialization no longer runs inside this transfer tick.
            carrierUnloadPhase = carrierUnloadPhaseSaving;
            closedUnloadPrefix = carrierUnloadPrefix;
            NoteUnloadRevision(_carrierProgressRevision + 1);
            carrierUnloadSaveRevision = RequestCarrierProgressCheckpoint();
            return;
        }
        carrierUnloadItem = carrierUnloadSources[carrierUnloadSourceIndex].GetItemAt(0);
        if (!carrierUnloadItem.HasValue) { carrierUnloadSourceIndex++; return; }
        carrierUnloadTargetAttempts = 0;
        carrierUnloadPhase = carrierUnloadPhaseTransfer;
        return;
    }
    if (carrierUnloadPhase == carrierUnloadPhaseVerify)
    {
        if (!carrierUnloadBeforeItem.HasValue)
        {
            carrierUnloadPhase = carrierUnloadPhaseRead;
            return;
        }
        var verifySource = carrierUnloadSources[carrierUnloadSourceIndex];
        MyInventoryItem beforeItem = carrierUnloadBeforeItem.Value;
        MyInventoryItem? after = verifySource.GetItemByID(beforeItem.ItemId);
        double delivered = (double)beforeItem.Amount - (after.HasValue ? (double)after.Value.Amount : 0);
        bool journalled = pendingPluginIntent.Length > 0;
        if (journalled && !SettleCarrierUnloadIntent(delivered))
        { BlockCarrierUnload("Delivery record mismatch."); return; }
        carrierUnloadBeforeItem = null;
        if (delivered > 0)
        {
            carrierUnloadMovedThisPass = true;
            carrierUnloadPhase = carrierUnloadPhaseRead;
            return;
        }
        AdvanceCarrierUnloadTarget();
        return;
    }
    if (carrierUnloadPhase != carrierUnloadPhaseTransfer) return;
    if (!TryClaimCarrierHeavyWork()) return;
    var source = carrierUnloadSources[carrierUnloadSourceIndex];
    MyInventoryItem? before = source.GetItemByID(carrierUnloadItem.Value.ItemId);
    if (!before.HasValue) { carrierUnloadPhase = carrierUnloadPhaseRead; return; }
    var targetBlock = carrierUnloadTargets[carrierUnloadTargetIndex];
    if (targetBlock != null && targetBlock.HasInventory)
    {
        var destination = targetBlock.GetInventory(0);
        if (destination != null && destination != source)
        {
            // The game's transfer checks conveyor connectivity and caps to available space.
            // One attempt per step, with no nested target loop or partial-fit probes.
            carrierUnloadBeforeItem = before;
            if (!PrepareCarrierUnloadIntent(before.Value)) return;
            long started = DateTime.UtcNow.Ticks;
            // The transfer or its reply can fail after moving cargo. Verify the
            // actual source delta before any subsequent attempt.
            carrierUnloadPhase = carrierUnloadPhaseVerify;
            try { TransferCarrierCargo(destination, source, before.Value); }
            catch (Exception problem) { ScriptLog("Cargo transfer interrupted; verifying source. " + problem.Message); }
            cargoTiming.Add(runtime, started);
            return;
        }
    }
    AdvanceCarrierUnloadTarget();
}
void TransferCarrierCargo(IMyInventory destination, IMyInventory source, MyInventoryItem item)
{
    destination.TransferItemFrom(source, item);
}
void RetryCarrierUnloadResolution(string reason)
{
    carrierUnloadResolveAttempts++;
    if (carrierUnloadResolveAttempts >= 3)
    {
        if (carrierUnloadPhase == carrierUnloadPhaseResolve && pendingPluginIntent.Length > 0) HoldMissingUnloadSource();
        else BlockCarrierUnload(reason);
        return;
    }
    DelayCarrierUnload();
}
void HoldMissingUnloadSource()
{
    carrierUnloadResolveAttempts = -1;
    string[] fields = pendingPluginIntent.Split(new[] { '|' }, 6);
    BlockCarrierUnload(fields.Length == 6
        ? "Source " + fields[0] + " unavailable. Recorded " + fields[3] + " kg before transfer. Delivered amount unknown."
        : "Source unavailable. Unresolved transfer journal retained.");
}
void DelayCarrierUnload()
{
    ClearCarrierUnloadSources();
    carrierUnloadResolveIndex = 0;
    carrierUnloadDelay = 120;
    carrierUnloadPhase = carrierUnloadPhaseDelay;
}

void ClearCarrierUnloadSources()
{
    carrierUnloadSources.Clear();
    carrierUnloadSlots.Clear();
}
void AdvanceCarrierUnloadTarget()
{
    carrierUnloadTargetIndex = (carrierUnloadTargetIndex + 1) % carrierUnloadTargets.Count;
    carrierUnloadTargetAttempts++;
    if (carrierUnloadTargetAttempts >= carrierUnloadTargets.Count)
        BlockCarrierUnload("Cargo full/conveyor blocked.");
    else
        carrierUnloadPhase = carrierUnloadPhaseTransfer;
}
