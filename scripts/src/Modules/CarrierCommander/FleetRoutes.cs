int fleetRouteRetry;
string fleetFuelRequest = "", fleetFuelBinding = "";
bool FleetEnsureFuel(MinerSlot slot, MyIni bridge)
{
    var binding = fleetWork.Mission + "|" + slot.Fleet.Identity + "|" + slot.Fleet.Commander;
    if (fleetFuelRequest.Length == 0 || fleetFuelBinding != binding)
    {
        if (moduleSequence == long.MaxValue) { AbortEmma3Mission("Fuel-check sequence exhausted."); return false; }
        fleetFuelBinding = binding; fleetFuelRequest = NextModuleId() + "|" + binding;
        SaveState();
    }
    if (bridge.Get("EMMA3", "fReq").ToString("") != fleetFuelRequest)
    {
        bridge.Set("EMMA3", "fReq", fleetFuelRequest);
        WriteEmma3Bridge(bridge); return false;
    }
    var result = bridge.Get("EMMA3", "fResult").ToString("");
    if (result == fleetFuelRequest + "|blocked") { AbortEmma3Mission(bridge.Get("EMMA3", "fWarning").ToString("Miner fuel connection blocked.")); return false; }
    return result == fleetFuelRequest + "|ready";
}
void PumpFleetRoutes()
{
    if (fleetRouteRetry > 0) { fleetRouteRetry--; return; } fleetRouteRetry = 15;
    if (fleetWork == null || fleetWork.Finished) return;
    MyIni bridge; if (!TryReadEmma3Bridge(out bridge) || bridge.Get("EMMA3", "fleetAssignmentMission").ToString("") != fleetWork.Mission) return;
    int index = bridge.Get("EMMA3", "fleetPublishSlot").ToInt32(-1), count = bridge.Get("EMMA3", "fleetAssignmentCount").ToInt32(0);
    if (index != 0 || !fleetState.Roster.AcceptsAssignment(count, bridge.Get("EMMA3", "fleetAssignment0").ToString(""))) return;
    MinerSlot slot = FindFleetSlot(bridge.Get("EMMA3", "fleetAssignment" + index).ToString(""));
    if (slot == null) return;
    if (slot.Fleet.Lost) { bridge.Set("EMMA3", "fleetPathAck", index); WriteEmma3Bridge(bridge); return; }
    if (slot.Fleet.StoredBay >= 0) { EnsureFleetDeployed(slot); return; }
    if (!FleetEnsureFuel(slot, bridge)) return;
    var assignment = fleetWork.Mission + "/" + index;
    if (slot.FleetRouteAck && slot.FleetAssignment == assignment)
    { bridge.Set("EMMA3", "fleetPathAck", index); WriteEmma3Bridge(bridge); return; }
    long hash = bridge.Get("EMMA3", "fleetPublishHash").ToInt64(-1);
    int length = bridge.Get("EMMA3", "fleetPublishLength").ToInt32(0);
    int offset = slot.FleetAssignment == assignment ? slot.FleetRouteOffset : 0;
    var packet = new MyIni();
    packet.Set("FleetRoute", "length", length);
    packet.Set("FleetRoute", "hash", hash);
    packet.Set("FleetRoute", "offset", offset);
    string chunk = PrepareFleetRoute(packet);
    if (chunk == "-") { AbortEmma3Mission("Missing or duplicate Fleet Path timer."); return; }
    if (chunk == "+") { fleetRouteRetry = 1; return; }
    if (string.IsNullOrEmpty(chunk)) return;
    if (slot.FleetAssignment != assignment) { slot.FleetAssignment = assignment; slot.FleetRouteOffset = 0; slot.FleetRouteAck = false; SaveState(); }
    packet.Set("Fleet", "identity", slot.Fleet.Identity);
    packet.Set("FleetRoute", "mission", fleetWork.Mission);
    packet.Set("FleetRoute", "assignment", assignment);
    packet.Set("FleetRoute", "version", emma3RequestSequence);
    packet.Set("FleetRoute", "chunk", chunk);
    SendFleetPacket(slot.Fleet.Commander, "route", packet);
}
void ReadFleetRouteAck(long source, MyIni payload)
{
    MinerSlot slot = FindFleetSlot(payload.Get("Fleet", "identity").ToString(""));
    if (!LiveMiner(slot) || slot.Fleet.Commander != source || fleetWork == null
        || payload.Get("FleetRoute", "mission").ToString("") != fleetWork.Mission
        || payload.Get("FleetRoute", "assignment").ToString("") != slot.FleetAssignment) return;
    int offset = payload.Get("FleetRoute", "offset").ToInt32(-1);
    if (payload.Get("FleetRoute", "version").ToInt64(-1) != emma3RequestSequence
        || payload.Get("FleetRoute", "sent").ToInt32(-1) != slot.FleetRouteOffset || offset < 0
        || offset > slot.FleetRouteOffset + FleetRouteBuffer.Chunk || slot.FleetRouteAck) return;
    bool complete = payload.Get("FleetRoute", "complete").ToBoolean(false);
    if (complete)
    {
        MyIni bridge;
        if (!TryReadEmma3Bridge(out bridge) || offset != bridge.Get("EMMA3", "fleetPublishLength").ToInt32(-1)) return;
    }
    slot.FleetRouteOffset = offset; slot.FleetRouteAck = complete;
    SaveState();
}
