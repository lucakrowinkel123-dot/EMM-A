string stationVisit = "", stationVisitStage = "";
bool stationMinerSafetyPause;

void FenceStationMinerService()
{
    if (runtime % 15 != 0 || stationVisit == "" || fleetBayMember == "") return;
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || !bridge.Get("EMMA3", "homeRunActive").ToBoolean()
        || bridge.Get("EMMA3", "homeMinerServiceRequest").ToString("") != stationVisit
        || !stationVisit.EndsWith("|" + fleetBayMember, StringComparison.Ordinal)) return;
    bool safe = bridge.Get("EMMA3", "homeRunState").ToString("") == "Servicing Miners"
        && StationServiceBerthMatches(bridge, stationVisit);
    var slot = FindFleetSlot(fleetBayMember);
    if (!safe)
    {
        if (!scriptPaused) { scriptPaused = stationMinerSafetyPause = true; SaveState(); }
        if (stationMinerSafetyPause) FleetSend(slot, "pause|am");
    }
    else if (stationMinerSafetyPause && !cockpitAbortPaused && fleetRecoveryError == "")
    {
        scriptPaused = stationMinerSafetyPause = false;
        SaveState(); FleetSend(slot, "resume|am");
    }
}

void PumpStationMinerService()
{
    const string section = "EMMA3";
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge) || !bridge.Get(section, "homeRunActive").ToBoolean()
        || bridge.Get(section, "homeRunState").ToString("") != "Servicing Miners") return;
    string request = bridge.Get(section, "homeMinerServiceRequest").ToString("");
    if (request == "" || bridge.Get(section, "homeMinerServiceDone").ToString("") == request) return;
    string[] fields = request.Split('|');
    if (fields.Length != 3 || fields[0] != bridge.Get(section, "homeRunSerial").ToString("") || request.Length > 256) return;
    var slot = FindFleetSlot(fields[2]);
    string error = fleetRecoveryError;
    if (!LiveMiner(slot)) error = "Station service Miner unavailable.";
    if (error != "")
    {
        bridge.Set(section, "homeMinerServiceError", request + "|" + error); WriteEmma3Bridge(bridge); return;
    }
    if (fullAutoEnabled || !ModuleReady() || cockpitAbortPaused || FleetFlightInterlock() || storedUpgradeActive
        || fleetStartupBay < fleetBays.Length || !bridge.Get(section, "allowMovement").ToBoolean()
        || !StationServiceBerthMatches(bridge, request) || fleetBayKind != "" || fleetState.Traffic.Owner != "" || fleetState.Traffic.Stage != null) return;
    if (stationVisit != request)
    {
        if (!FleetAllSecured() || slot.Fleet.StoredBay != slot.Fleet.HomeBay) return;
        stationVisit = request; stationVisitStage = "deploy"; SaveState();
    }
    if (stationVisitStage == "deploy")
    {
        if (slot.Fleet.StoredBay < 0)
        {
            if (!FleetConnected(slot)) return;
            stationVisitStage = "store"; SaveState();
        }
        else
        {
            scriptPaused = false;
            StartFleetBay(slot, slot.Fleet.HomeBay, "Deploy", true);
            return;
        }
    }
    if (stationVisitStage != "store") return;
    if (slot.Fleet.StoredBay == slot.Fleet.HomeBay && FleetAllSecured())
    {
        bridge.Set(section, "homeMinerServiceDone", request);
        bridge.Delete(section, "homeMinerServiceError");
        WriteEmma3Bridge(bridge);
    }
    else if (FleetConnected(slot)) EnsureFleetStored(slot);
}

bool StationServiceBerthMatches(MyIni bridge, string request)
{
    const string section = "EMMA3";
    var port = GridTerminalSystem.GetBlockWithName(Ca("Station Connector")) as IMyShipConnector;
    if (port == null || port.CubeGrid != Me.CubeGrid || port.Status != MyShipConnectorStatus.Connected) return false;
    var other = port.OtherConnector;
    if (other == null || other.CubeGrid == Me.CubeGrid || other.CubeGrid.CustomName != bridge.Get(section, "homeStationName").ToString("")
        || other.CustomName != bridge.Get(section, "homeStationConnector").ToString("") || other.OtherConnector != port) return false;
    long age = DateTime.UtcNow.Ticks - bridge.Get(section, "homeMinerServiceCheckedUtc").ToInt64(0);
    return age >= 0 && age <= 5 * TimeSpan.TicksPerSecond
        && bridge.Get(section, "homeMinerServiceProof").ToString("") == request + "|" + port.EntityId + "|" + other.EntityId
        && flightCache.LinearVelocity.LengthSquared() <= 0.01 && flightCache.AngularVelocity.LengthSquared() <= 0.0001;
}
