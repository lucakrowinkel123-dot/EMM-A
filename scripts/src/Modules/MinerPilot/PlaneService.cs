int fleetPlaneServiceScanTick = -10000;
void FleetPlaneFinished()
{
    ArmFleetLeaseExit();
    int plane, total; GetCurrentMiningPlane(out plane, out total);
    fleetCompletedPlanes = Math.Max(fleetCompletedPlanes, plane);
    fleetPlaneServicePending = plane > 0 && plane < total && autoServiceReturnEnabled && autoServiceState == AutoServiceState.None;
    if (fleetPlaneServicePending) { ResetMinerCargoStatsScan(); fleetPlaneServiceScanTick = moduleTick; }
}
bool FleetPlaneServiceReturn()
{
    if (!fleetPlaneServicePending || FleetLeaseExitPending()) return false;
    if (!autoServiceReturnEnabled || autoServiceState != AutoServiceState.None || fleetCompletedPlanes >= miningPlaneTotal)
    { fleetPlaneServicePending = false; fullStateDirty = true; return false; }
    // UpdatePathRunner reaches this only after the existing local withdrawal.
    // Fresh cargo is explicitly requested when the plane finishes; never decide
    // using the preceding mission's supply or an incomplete detail scan.
    if (!ModuleReady()) return true;
    if (moduleTick < moduleSupplyTick || moduleTick - moduleSupplyTick > 180 || moduleSupplyMission != activeMissionId || !cargoDetailsCurrent
        || double.IsNaN(_cachedCargoPercent) || double.IsInfinity(_cachedCargoPercent) || _cachedCargoPercent < 0 || _cachedCargoPercent > 100)
    {
        if (moduleTick - fleetPlaneServiceScanTick >= 600) { ResetMinerCargoStatsScan(); fleetPlaneServiceScanTick = moduleTick; }
        return true;
    }
    if (!ShouldCheckAutoServiceReturn()) { fleetPlaneServicePending = false; fullStateDirty = true; return false; }
    bool cargo = !double.IsNaN(_cachedCargoPercent) && !double.IsInfinity(_cachedCargoPercent)
        && _cachedCargoPercent >= Math.Max(0, autoServiceCargoTriggerPercent - 5);
    double fuel = GetMinerHydrogenPercent();
    bool lowFuel = HasMinerHydrogenTank() && !double.IsNaN(fuel) && !double.IsInfinity(fuel)
        && fuel >= 0 && fuel <= Math.Min(100, autoServiceHydrogenTriggerPercent + 5);
    fleetPlaneServicePending = false; fullStateDirty = true;
    if (!cargo && !lowFuel) return false;
    StartAutoServiceReturn(cargo ? "cargo near cutoff after plane" : "fuel near cutoff after plane");
    return autoServiceState != AutoServiceState.None;
}

bool ShouldCheckAutoServiceReturn()
{
    return autoServiceReturnEnabled && !FleetLeaseExitPending() && ShouldCheckFuelSafety();
}
