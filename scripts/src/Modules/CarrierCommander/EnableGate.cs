void SetFullAutoEnabledFromUi(bool enabled)
{
    if (enabled)
    {
        if (fleetState == null || fleetState.Roster.ActiveCount != 1) { CommandFeedback("AM requires one registered Miner."); return; }
        MyIni hauling;
        bool bridgeReady = TryReadEmma3Bridge(out hauling);
        if (fleetPhase == FleetPhase.HaulReturn && (!bridgeReady || !PartialHaulReturned(hauling)))
        { ScriptLog("AM held until this Carrier returns from its partial haul."); return; }
        if (bridgeReady && (hauling.Get("EMMA3", "homeRunActive").ToBoolean() || hauling.Get("EMMA3", "homeHandoff").ToBoolean()))
        { ScriptLog("AM held during hauling."); return; }
        if (emma3ItemsMode) RefreshCarrierItems();
        if (!FleetTrafficVerified()) { ScriptLog("AM held. Check the Commander link, fleet settings and hangar connector."); return; }
        var hold = ManualFleetOperationPending() ? "Fleet operation pending." : fleetRecoveryError;
        if (hold == "" && (!ModuleReady() || pilotRecoveryBlocked)) hold = "Pilot unavailable.";
        if (hold == "" && FirstFleetMiner() == null) hold = "Register a Miner at Dock Pose 2.";
        if (hold != "")
        {
            fullAutoEnableStationaryTicks = hold.Contains("timed out") && (FleetRecheckIdle() || HeldDeployTimeout() || PreDeployInspection()) ? 1 : 0;
            ScriptLog(hold); SaveState(); return;
        }
    }
    if (enabled && !fullAutoEnabled)
    {
        if (flightCache.LinearVelocity.Length() > Math.Max(0, mineStationarySpeedMps)) { fullAutoEnableStationaryTicks = 0; ScriptLog("AM requires a stationary Carrier."); return; }
        if (fleetStartupBay < fleetBays.Length || fleetBayKind == "Deploy" && fleetBayStep == "Disable" && fleetBayMove != "" || fullAutoEnableStationaryTicks < Math.Max(1, mineStationaryConfirmTicks)) { fullAutoEnableStationaryTicks = 1; if (captureCommandFeedback) CommandFeedback(fleetStartupBay < fleetBays.Length ? "AM queued. Checking hangars." : fleetBayKind == "Deploy" ? "AM queued. Finishing bay operation." : "AM queued. Confirming the Carrier is stationary."); return; }
        int active = 0; foreach (MinerSlot slot in minerSlots) if (LiveMiner(slot)) active++;
        if (active > 1 && !minerHangarEnabled) { fullAutoEnableStationaryTicks = 0; ScriptLog("Enable hangars for multi-Miner AM."); return; }
        if (fleetPhase == FleetPhase.Idle) fleetPhase = FleetPhase.Securing;
        if (fleetWork != null && (fleetWork.Finished && fleetWork.StopAfterAsteroid
            || fleetPhase == FleetPhase.Mining && fleetPlannedMinerLimit > 0 && Math.Min(active, minerUseCount) != fleetPlannedMinerLimit))
        {
            fleetUnfinishedWork = fleetWork.Save();
            fleetPhase = FleetPhase.RecoverWork;
        }
        QueueCarrierControl("resume"); foreach (MinerSlot slot in minerSlots) { slot.ManualParked = false; FleetSend(slot, "resume|am"); }
        if(fleetPhase==FleetPhase.CarrierPlan||fleetPhase==FleetPhase.WorkPlan)RequestEmma3Plan(fleetPhase==FleetPhase.CarrierPlan, fleetPhase==FleetPhase.CarrierPlan?0:emma3ActiveEntityId,true);
    }
    fullAutoEnableStationaryTicks = 0; fullAutoEnabled = enabled;scriptPaused=!enabled;
    if (!enabled) { fleetPendingDeploy = ""; QueueCarrierControl("pause"); foreach (MinerSlot slot in minerSlots) FleetSend(slot, "pause|am"); StopParkedReportClock(); }
    WriteEmma3Settings(); SaveState(); ScriptLog("AM " + (enabled ? "enabled." : "stopped; fleet retained."));
}
