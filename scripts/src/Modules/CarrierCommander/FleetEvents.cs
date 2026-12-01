void PollFleetMessages()
{
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot)) continue;
        if (slot.PathCompleteListener != null && slot.PathCompleteListener.HasPendingMessage)
        {
            MyIGCMessage message = slot.PathCompleteListener.AcceptMessage(); string raw = message.Data as string;
            if (fleetRecoveryError.Length == 0 && message.Source == slot.Fleet.Commander && raw != null && fleetWork != null && FleetConnected(slot)
                && slot.FleetPathStarted && !slot.FleetUnloaded)
            {
                bool fullPath = raw == "PathComplete|" + fleetWork.Mission + "|1";
                if (fleetPhase == FleetPhase.HaulDrain && raw == "HaulCargoSealed|" + fleetWork.Mission + "|1")
                {
                    if (!slot.FleetCargoDeferred) { slot.FleetCargoDeferred = true; SaveState(); }
                }
                else if (fullPath || fleetPhase == FleetPhase.HaulDrain && raw == "HaulReady|" + fleetWork.Mission + "|1")
                {
                    if (fullPath) CompleteFleetPlanes(slot.Fleet.Identity, fleetWork.Count);
                    slot.FleetUnloaded = true; slot.PathCompleteReceived = fullPath;
                    slot.PathCompleteKind = fullPath ? "path" : "haul recall"; SaveState();
                }
            }
        }
        if (slot.ProgressListener == null || !slot.ProgressListener.HasPendingMessage) continue;
        MyIGCMessage progress = slot.ProgressListener.AcceptMessage(); string payload = progress.Data as string;
        if (fleetRecoveryError.Length > 0 || progress.Source != slot.Fleet.Commander || payload == null || payload.Length > 4096) continue;
        if (fleetWork != null && payload == "path_started|" + fleetWork.Mission && slot.FleetRouteAck)
        { if (!slot.FleetPathStarted) { slot.FleetPathStarted = true; SaveState(); } continue; }
        var fields = payload.Split('|'); int operation;
        if (fields.Length >= 3 && fields[0] == "hangar" && int.TryParse(fields[fields.Length - 1], out operation)
            && operation > 0 && slot.Fleet.Identity == fleetBayMember && operation == fleetBayOperation)
        {
            if (fields[1] == "store_ready" && fleetBayStep == "Move") slot.HangarStoreReadyReceived = true;
            else if ((fields[1] == "store_accepted" && fleetBayStep == "Move" || fields[1] == "prepare_accepted" && fleetBayStep == "Prepare")) slot.HangarStoreAcceptedReceived = true;
            else if (fields[1] == "dock_pose_request") SendFleetEndpoint(slot);
            else if (fields[1] == "failed") FleetBayFail(fields.Length > 3 ? fields[2] : "Miner hangar movement failed");
            continue;
        }
        if (payload.StartsWith("route:", StringComparison.Ordinal))
        {
            var parts = payload.Split(':'); double done, total;
            if (parts.Length == 3 && TryParseNumber(parts[1], out done) && TryParseNumber(parts[2], out total))
            { slot.ProgressMeters = Math.Max(0, done); slot.ProgressTotalMeters = Math.Max(0, total); }
        }
    }
}
void WriteFleetMission(MyIni ini)
{
    ini.Set("FleetMission", "planIntent", emma3PlanIntent);
    ini.Set("FleetMission", "phase", (int)fleetPhase); ini.Set("FleetMission", "work", fleetWork == null ? "" : fleetWork.Save());
    ini.Set("FleetMission", "error", fleetRecoveryError);
    WriteFleetBorderState(ini);
    ini.Set("FleetMission", "plannedMinerLimit", fleetPlannedMinerLimit);
    ini.Set("FleetMission", "partialHaul", fleetPartialHaulRoute);
    ini.Set("FleetMission", "unfinished", fleetUnfinishedWork);
    if (fleetRecoveryError.Length > 0 && fleetOriginalCheckpoint.Length > 0) ini.Set("FleetRecovery", "original", fleetOriginalCheckpoint);
    foreach (MinerSlot slot in minerSlots)
    {
        if (slot.Fleet == null) continue; string section = "FleetSortie/" + slot.Fleet.Identity;
        ini.Set(section, "assignment", slot.FleetAssignment); ini.Set(section, "offset", slot.FleetRouteOffset);
        ini.Set(section, "ack", slot.FleetRouteAck); ini.Set(section, "started", slot.FleetPathStarted);
        ini.Set(section, "retainedCargo", slot.FleetCargoDeferred);
        ini.Set(section, "unloaded", slot.FleetUnloaded); ini.Set(section, "completed", slot.FleetCompletedPlanes);
        ini.Set(section, "remainingWork", slot.FleetRemainingWork);
        ini.Set(section, "recall", slot.RecallRequested);
        ini.Set(section, "parked", slot.ManualParked);
        ini.Set(section, "stop", slot.FleetStopSequence); ini.Set(section, "stopOperation", slot.FleetStopOperation);
    }
    WriteFleetBays(ini);
}
void ReadFleetMission(MyIni ini)
{
    emma3PlanIntent = ini.Get("FleetMission", "planIntent").ToString("");
    fleetOriginalCheckpoint = ini.Get("FleetRecovery", "original").ToString(ini.ToString());
    fleetPlannedMinerLimit = Math.Max(0, Math.Min(4, ini.Get("FleetMission", "plannedMinerLimit").ToInt32(0)));
    fleetPartialHaulRoute = ini.Get("FleetMission", "partialHaul").ToInt32(0);
    fleetUnfinishedWork = ini.Get("FleetMission", "unfinished").ToString("");
    fleetPhase = (FleetPhase)ini.Get("FleetMission", "phase").ToInt32(0);
    if ((int)fleetPhase < 0 || (int)fleetPhase > (int)FleetPhase.RecoverWork) fleetRecoveryError = "Invalid saved fleet phase";
    var work = ini.Get("FleetMission", "work").ToString("");
    if (work.Length > 0 && !FleetWorkLedger.TryLoad(work, out fleetWork)) fleetRecoveryError = "Invalid saved plane ledger";
    if (fleetPhase == FleetPhase.HaulReturn && fleetPartialHaulRoute <= 0) fleetRecoveryError = "Saved partial haul has no route receipt.";
    if ((fleetPhase == FleetPhase.Mining || fleetPhase == FleetPhase.Completion || fleetPhase == FleetPhase.HaulDrain || fleetPhase == FleetPhase.HaulReturn || fleetPhase == FleetPhase.RecoverWork) && fleetWork == null) fleetRecoveryError = "Saved fleet mission has no plane ledger";
    ReadFleetBorderState(ini);
    var error = ini.Get("FleetMission", "error").ToString(""); if (error.Length > 0) fleetRecoveryError = error;
    SyncFleetSlots();
    foreach (MinerSlot slot in minerSlots)
    {
        if (slot.Fleet == null) continue; string section = "FleetSortie/" + slot.Fleet.Identity;
        slot.FleetAssignment = ini.Get(section, "assignment").ToString(""); slot.FleetRouteOffset = ini.Get(section, "offset").ToInt32(0);
        slot.FleetRouteAck = ini.Get(section, "ack").ToBoolean(false); slot.FleetPathStarted = ini.Get(section, "started").ToBoolean(false);
        slot.FleetCargoDeferred = ini.Get(section, "retainedCargo").ToBoolean(false);
        slot.FleetUnloaded = ini.Get(section, "unloaded").ToBoolean(false); slot.FleetCompletedPlanes = ini.Get(section, "completed").ToInt32(0);
        slot.RecallRequested = ini.Get(section, "recall").ToBoolean(false);
        slot.ManualParked = ini.Get(section, "parked").ToBoolean(false);
        slot.FleetStopSequence = ini.Get(section, "stop").ToInt64(0); slot.FleetStopOperation = ini.Get(section, "stopOperation").ToInt32(0);
        slot.FleetRemainingWork = FleetWorkEstimate.Remaining(ini.Get(section, "remainingWork").ToDouble(-1), 0);
        if (slot.FleetRouteOffset < 0 || slot.FleetRouteOffset > FleetRouteBuffer.Limit || slot.FleetCompletedPlanes < 0) fleetRecoveryError = "Invalid saved miner progress";
    }
    ReadFleetBays(ini);
}
