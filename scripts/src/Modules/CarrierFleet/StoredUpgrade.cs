bool storedUpgradeActive;
bool StoredUpgradeActive()
{
    MyIni upgrade;
    if (!TryReadEmma3Bridge(out upgrade)) return storedUpgradeActive;
    string mode = upgrade.Get("EMMA3", "setupUpgradeMode").ToString("");
    storedUpgradeActive = mode == "inspect" || mode == "apply";
    return storedUpgradeActive;
}

void PumpStoredUpgrade()
{
    const string section = "EMMA3";
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) return;
    string mode = bridge.Get(section, "setupUpgradeMode").ToString("");
    storedUpgradeActive = mode == "inspect" || mode == "apply";
    if (!storedUpgradeActive) return;
    string selected = bridge.Get(section, "setupUpgradeMiner").ToString("");
    string step = bridge.Get(section, "setupUpgradeStep").ToString("");
    long request = bridge.Get(section, "setupUpgradeRequest").ToInt64(0);
    string pinned = bridge.Get(section, "setupUpgradeRoster").ToString("");
    string previousHold = bridge.Get(section, "setupUpgradeHold").ToString("");
    string roster = "", busyReason = "";
    MinerSlot target = null;
    bool allStored = true, othersStored = true;
    foreach (MinerSlot slot in minerSlots)
    {
        if (!LiveMiner(slot)) continue;
        var member = slot.Fleet;
        if (member.HomeBay < 0 || member.HomeBay >= fleetBays.Length || FleetBayBlock(member.HomeBay) == null)
        { busyReason = "A registered Miner has no accessible assigned bay."; break; }
        if (roster.Length > 0) roster += ";";
        roster += member.Identity + "|" + member.HomeBay;
        bool stored = member.StoredBay == member.HomeBay && fleetBays[member.HomeBay].Count == 1
            && fleetBays[member.HomeBay].Stored == member.Identity;
        allStored &= stored;
        if (member.Identity == selected) target = slot;
        else othersStored &= stored;
    }
    if (fullAutoEnabled || fullAutoEnableStationaryTicks > 0 || fleetReassignIdentity != "" || FleetFullResetBusy()
        || !ModuleReady() || cockpitAbortPaused || autopilotEnabled || hasTarget || FleetFlightInterlock()
        || !(flightCache.LinearVelocity.LengthSquared() <= 0.01 && flightCache.AngularVelocity.LengthSquared() <= 0.0001)
        || bridge.Get(section, "homeRunActive").ToBoolean() || bridge.Get(section, "homeHandoff").ToBoolean()
        || bridge.Get(section, "stationTransferTicket").ToString("") != "" || bridge.Get(section, "unloadIntent").ToString("") != ""
        || bridge.Get(section, "unloadDelivery").ToString("") != bridge.Get(section, "unloadDeliveryAck").ToString(""))
        busyReason = "Stop Carrier movement and other operations before upgrading.";
    if (fleetRecoveryError != "") busyReason = fleetRecoveryError;
    if (pinned != "" && pinned != roster) busyReason = "Registered identities or assigned bays changed.";
    if (pinned != "" && selected != "" && !LiveMiner(target)) busyReason = "The selected upgrade Miner is unavailable.";

    bool idle = busyReason == "" && fleetStartupBay >= fleetBays.Length && fleetBayKind == ""
        && !ManualFleetOperationPending() && fleetCycleMiner == "" && fleetState.Traffic.Owner == "" && fleetState.Traffic.Stage == null;
    string status = "waiting";
    if (idle && allStored && roster != "") status = "stored";
    else if (idle && LiveMiner(target) && othersStored && target.ManualParked && target.StatusAgeSeconds <= 5
        && target.Fleet.StoredBay < 0 && !target.FleetTravelRequested && !target.FleetAreaActive
        && FleetServiceConnector() && GetCarrierConnectorStatus() != MyShipConnectorStatus.Connected)
        status = "parked";
    bridge.Set(section, "setupUpgradeNativeTime", DateTime.UtcNow.Ticks);
    bridge.Set(section, "setupUpgradeNativeAck", request);
    bridge.Set(section, "setupUpgradeNativeRoster", roster);
    bridge.Set(section, "setupUpgradeNativeStatus", status);
    bridge.Set(section, "setupUpgradeNativeMiner", selected);
    bridge.Set(section, "setupUpgradeNativeCommander", status == "parked" ? target.Fleet.Commander : 0);
    bridge.Set(section, "setupUpgradeNativePilot", status == "parked" ? target.Fleet.Pilot : 0);
    bridge.Set(section, "setupUpgradeNativeGrid", status == "parked" ? target.Fleet.Grid : 0);
    bridge.Set(section, "setupUpgradeNativeRemote", status == "parked" ? target.Fleet.Remote : 0);
    bridge.Set(section, "setupUpgradeNativePort", status == "parked" ? target.Fleet.Connector : 0);
    if (busyReason != "" && previousHold == "") bridge.Set(section, "setupUpgradeHold", busyReason);
    WriteEmma3Bridge(bridge);
    if (!idle || previousHold != "" || pinned == "" || pinned != roster || request <= 0 || !LiveMiner(target)
        || !bridge.Get(section, "allowMovement").ToBoolean()) return;
    if (step == "deploy" && status == "stored") RequestMinerHangarAction(selected, true);
    else if (step == "store" && status == "parked") RequestMinerHangarAction(selected, false);
}
