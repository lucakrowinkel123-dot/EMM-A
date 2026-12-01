bool fleetRechecking, fleetRecheckPending, fleetStartupRetryUsed;
int fleetRetryAfter;
// Null after loading a checkpoint: the inventory baseline belongs to this session.
string fleetRecheckRevision;
const string StartupHangarTimeout = "Startup hangar check timed out.";
readonly Dictionary<long, long> fleetRecheckRequests = new Dictionary<long, long>();

bool FleetRecheckIdle()
{
    return FleetRecheckBlocker() == "";
}
string FleetRecheckBlocker(bool dockedRead = false)
{
    if (fleetState == null || fleetState.Roster.Carrier != moduleIdentity) return "Carrier identity";
    if (fullAutoEnabled) return "AM is on";
    if (autopilotEnabled || hasTarget) return "navigation active";
    // Securing and carrier planning can be paused before any Miner has work.
    if (!(fleetWork == null && (fleetPhase == FleetPhase.Idle && emma3MissionId.Length == 0
        || fleetPhase == FleetPhase.Securing || fleetPhase == FleetPhase.Resetting || fleetPhase == FleetPhase.CarrierPlan)
        || fleetWork != null && (fleetPhase == FleetPhase.Mining || fleetPhase == FleetPhase.Completion)
        && (fleetRecoveryError.Contains("timed out") || fleetRecheckPending && DockedPoseHold()))) return "mission active";
    if (!(flightCache.LinearVelocity.Length() <= Math.Max(0, mineStationarySpeedMps))) return "Carrier moving";
    if (!fleetRecoveryError.StartsWith("Hangar operation held: ", StringComparison.Ordinal)) return "no startup hangar hold";
    if (!dockedRead && (fleetBayMember.Length != 0 || !(fleetBayKind == "Inspect" && fleetBayStep == "RefreshContents"
            || fleetRecheckPending && fleetBayKind == "" && fleetBayStep == ""))) return "bay operation active";
    return "";
}

void RetryRegistrationHangars(long source, long nonce)
{
    long attempted;
    if (fleetRecheckRequests.TryGetValue(source, out attempted) ? nonce <= attempted : fleetRecheckRequests.Count >= 16) return;
    if (fleetRechecking || TryRecheckHangars()) fleetRecheckRequests[source] = nonce;
}

bool DockedPoseHold()
{
    return fleetRecoveryError == "Hangar operation held: Interrupted operation could not be confirmed. Contents refreshed; command was not repeated."
        || fleetRecoveryError == "Hangar operation held: Hangar zone pose is unavailable: hangar logic is not ready";
}

// Called only after a newly authenticated Stop has cancelled this miner's pre-store job.
void InspectAfterDockedStop(MinerSlot slot)
{
    if (!DockedPoseHold() || fleetRecheckPending || fleetBayKind != "" || fleetBayStopping
        || !FleetConnected(slot) || slot.Fleet.Lost || slot.Fleet.StoredBay >= 0
        || fleetBayOperation <= 0 || slot.FleetStopOperation != fleetBayOperation) return;
    var block = FleetBayBlock(fleetBayIndex);
    var receipt = new MyIni();
    if (block == null || !ReadHangarTimer(receipt) || !InspectionReceiptMatches(receipt, block, "RefreshPose")
        || receipt.Get("HangarManagerResult", "Status").ToString() != "Error"
        || receipt.Get("HangarManagerPose", "RequestId").ToInt32(0) != fleetBayRequest
        || receipt.Get("HangarManagerPose", "Hangar").ToString() != block.CustomName
        || receipt.Get("HangarManagerPose", "Status").ToString() != "Error") return;
    ValidateFleetRecovery();
    fleetRecheckPending = true;
    if (!DockedPoseHold() || !FleetRecheckIdle()) { fleetRecheckPending = false; return; }
    var traffic = fleetState.Traffic;
    if (traffic.Owner == slot.Fleet.Identity && traffic.OwnerKind == "Return")
        fleetState.Release(traffic.Owner, slot.Fleet.Commander, traffic.OwnerRequest, traffic.GrantId);
    // The normal held save preserves its original authority. Record this authenticated Stop for reload.
    fleetRestoreRaw = fleetState.Save();
    fleetStartupBay = 0;
    scriptPaused = fleetRechecking = true;
    BeginFleetInspection();
    if (fleetRechecking) ScriptLog("Checking " + InspectionLabel());
}

void RecheckHangars()
{
    if (fleetRecoveryError == LostBayHold && fleetBayStep == "Disable")
    {
        var block = FleetBayBlock(fleetBayIndex);
        var receipt = new MyIni();
        if (block != null && ReadHangarTimer(receipt) && InspectionReceiptMatches(receipt, block, "Disable")
            && receipt.Get("HangarManagerResult", "Status").ToString("") == "Error")
        { fleetRecoveryError = ""; FleetBayIssue("Disable"); ScriptLog("Retrying bay power confirmation."); }
        else ScriptLog("Recheck held. Waiting for the original bay power receipt.");
        return;
    }
    if (fleetRechecking) { ScriptLog("Hangar recheck already running."); return; }
    if (!RetryHeldDeploy()) TryRecheckHangars(true);
}
bool HeldDeployTimeout()
{
    return fleetBayKind == "Deploy" && fleetBayStep == "Deploy"
        && (fleetRecoveryError == DeployTimeoutHold || fleetRecoveryError.StartsWith("Hangar operation held: " + ContentsTimeout));
}
bool PreDeployInspection()
{
    return fleetBayKind == "Deploy" && fleetBayStep == "RefreshContents" && fleetBayCommand == fleetBayStep
        && fleetBayMove == "" && fleetDeployRequest == 0 && !fleetBayStopping;
}
bool RetryHeldDeploy()
{
    if (HeldDeployTimeout() && !fullAutoEnabled && !autopilotEnabled && !hasTarget)
    {
        var block = FleetBayBlock(fleetBayIndex);
        var ini = new MyIni();
        var m = "";
        if (block != null && ReadHangarTimer(ini) && InspectionReceiptMatches(ini, block, fleetBayCommand)
            && ini.Get("HangarManagerResult","Status").ToString("") == "Error"
            && (fleetBayCommand == "Deploy" && (HangarJournalMatches(ini, block, "Issued")
                && ini.Get("HangarManagerRecovery","InitialContents").ToInt32(-1) == 1
                || HangarJournalMatches(ini, block, "Inspecting") && ini.Get("HangarManagerRecovery","InitialContents").ToInt32(-2) == -1)
                && HeldDeployTimeout() && ((m = ini.Get("HangarManagerResult","Message").ToString("")).StartsWith(ContentsTimeout)
                    || fleetRecoveryError.EndsWith(m))
                || fleetBayCommand == "RefreshContents" && SameInspectedBay(ini, block) && HangarJournalMatches(ini, block, "Inspecting")))
        {
            ValidateFleetRecovery();
            if (!HeldDeployTimeout()) return false;
            // An inspection before issue cannot account for a missing ship.
            if (fleetBayCommand == "Deploy" && HangarJournalMatches(ini, block, "Inspecting")) fleetBayStopping = true;
            int count;
            ReadFleetInventory(block, out count, out fleetRecheckRevision);
            fleetBayMove = block.EntityId.ToString();
            FleetBayIssue("RefreshContents", "Deploy");
            fleetRetryAfter = runtime + 3600;
            return true;
        }
    }
    return false;
}

bool InspectionReceiptMatches(MyIni ini, IMyTerminalBlock block, string command = "RefreshContents")
{
    return ini.Get("HangarManager", "RequestId").ToInt32(0) == fleetBayRequest
        && ini.Get("HangarManagerResult", "RequestId").ToInt32(0) == fleetBayRequest
        && ini.Get("HangarManager", "Command").ToString("") == command
        && ini.Get("HangarManagerResult", "Command").ToString("") == command
        && ini.Get("HangarManager", "Hangar").ToString("") == block.CustomName;
}
bool TryRecheckHangars(bool explain = false, bool automatic = false)
{
    // Neither initial read has issued a physical hangar command. Recheck all bays
    // without changing the existing ships, mining assignment or traffic grants.
    bool deployingRead = PreDeployInspection();
    bool dockedRead = (deployingRead || explain && fleetBayKind == "Store" && fleetBayStep == "RefreshContents" && fleetBayCommand == fleetBayStep
        && fleetBayMove == "" && !fleetBayStopping) && (fleetRecoveryError == "Hangar operation held: " + ConfirmationTimeout
            || fleetRecoveryError == "Hangar operation held: " + ContentsTimeout);
    if (dockedRead)
    {
        var slot = FindFleetSlot(fleetBayMember);
        dockedRead = LiveMiner(slot) && (deployingRead
            ? slot.Fleet.StoredBay == fleetBayIndex && fleetBays[fleetBayIndex].Stored == slot.Fleet.Identity
            : FleetConnected(slot) && slot.Fleet.StoredBay < 0 && fleetBays[fleetBayIndex].Stored == "");
    }
    var reason = FleetRecheckBlocker(dockedRead);
    bool lateSuccess = false;
    string rejected = "";
    if (reason == "")
    {
        IMyTerminalBlock block = FleetBayBlock(fleetBayIndex);
        if (block == null || hangarManagerTimer == null) reason = "bay or timer missing";
        else
        {
            var data = hangarManagerTimer.CustomData ?? "";
            MyIni ini = new MyIni();
            bool cleared = !dockedRead && string.IsNullOrWhiteSpace(data) && fleetBayRequest > 0 && fleetRecoveryError.Contains("timed out");
            bool unissued = fleetBayKind == "Inspect" && fleetBayStep == "RefreshContents"
                && fleetRecoveryError == "Hangar operation held: HangarManager timer is unavailable or invalid."
                && (fleetBayRequestUnissued || fleetBayRequest == 0) && ini.TryParse(data)
                && (ini.Get("HangarManager", "Command").ToString("") == ""
                    || ini.Get("HangarManagerResult", "RequestId").ToInt32(-1) == ini.Get("HangarManager", "RequestId").ToInt32(0)
                    && (ini.Get("HangarManagerResult", "Status").ToString("") == "Success" || ini.Get("HangarManagerResult", "Status").ToString("") == "Error"));
            if (!cleared && !unissued)
            {
                bool parsed = ini.TryParse(data);
                var status = parsed ? ini.Get("HangarManagerResult", "Status").ToString("") : "";
                if (!parsed) reason = "invalid timer Custom Data";
                else if (ini.Get("HangarManager", "RequestId").ToInt32(0) != fleetBayRequest) reason = "HangarManager.RequestId mismatch";
                else if (ini.Get("HangarManagerResult", "RequestId").ToInt32(0) != fleetBayRequest) reason = "waiting for contents receipt " + fleetBayRequest + " (HangarManagerResult.RequestId mismatch)";
                else if (status != "Success" && status != "Error") reason = "waiting for contents receipt " + fleetBayRequest;
                else if (!dockedRead && ini.Get("HangarManagerRecovery", "Phase").ToString("") == "Issued"
                    && ini.Get("HangarManagerRecovery", "RequestId").ToInt32(fleetBayRequest) == fleetBayRequest)
                    reason = "HangarManagerRecovery.Phase is Issued";
                else
                {
                    if (ini.Get("HangarManager", "Command").ToString("") != "RefreshContents") rejected = "HangarManager.Command";
                    else if (ini.Get("HangarManagerResult", "Command").ToString("") != "RefreshContents") rejected = "HangarManagerResult.Command";
                    else if (ini.Get("HangarManager", "Hangar").ToString("") != block.CustomName) rejected = "HangarManager.Hangar";
                    if (rejected != "" && (dockedRead || fleetBayKind != "Inspect" || fleetBayStep != "RefreshContents"
                        || fleetBayCommand != fleetBayStep || !fleetRecoveryError.Contains("timed out"))) reason = rejected + " mismatch";
                }
                if (dockedRead)
                {
                    int count; string revision;
                    if (ini.Get("HangarManagerRecovery", "InitialContents").ToInt32(-2) != -1
                        || !(status == "Error" && ini.Get("HangarManagerResult", "Message").ToString("") == ContentsTimeout && HangarJournalMatches(ini, block, "Inspecting")
                            || status == "Success" && ReadFleetInventory(block, out count, out revision) && count == (deployingRead ? 1 : 0) && FreshInspectionReceipt(ini, block, count, revision)))
                        reason = "invalid initial inspection";
                }
                lateSuccess = reason == "" && rejected == "" && status == "Success" && fleetBayKind == "Inspect" && (fleetRecheckPending || fleetBayIndex == 0) && fleetRecheckRevision != null
                    && fleetRecoveryError == "Hangar operation held: " + StartupHangarTimeout;
                if (lateSuccess)
                {
                    int count; string revision;
                    lateSuccess = ReadFleetInventory(block, out count, out revision) && FreshInspectionReceipt(ini, block, count, revision);
                    if (!lateSuccess) rejected = HangarJournalMatches(ini, block, "Inspecting") ? "inventory revision or count" : "inspection journal";
                }
            }
        }
    }
    if (automatic && fleetStartupRetryUsed && !lateSuccess && (fullAutoEnableStationaryTicks == 0 || runtime < fleetRetryAfter)) return false;
    if (reason == "") { ValidateFleetRecovery(); if (FleetRecheckBlocker(dockedRead) != "") reason = fleetRecoveryError; }
    if (reason != "")
    {
        if (explain) ScriptLog("Recheck held: " + reason);
        return false;
    }
    if (rejected.Length > 0) ScriptLog("Retry " + InspectionLabel() + ": invalid " + rejected);
    if (dockedRead || !fleetRecheckPending || fleetRecheckRevision == null) fleetStartupBay = 0;
    scriptPaused = true; fleetStartupRetryUsed = fleetRechecking = fleetRecheckPending = true;
    if (!lateSuccess) BeginFleetInspection();
    ScriptLog("Checking " + InspectionLabel());
    return true;
}
string InspectionLabel() { return "Hangar " + (char)('A' + fleetBayIndex) + " #" + fleetBayRequest; }
