bool fleetRenameActive;
bool FleetRenamePending()
{
    MyIni data;
    if (TryReadEmma3Bridge(out data))
    {
        long issued = data.Get("EMMA3", "setupRenameRequest").ToInt64(0);
        fleetRenameActive = issued > 0 && DateTime.UtcNow.Ticks - issued <= 5 * TimeSpan.TicksPerMinute;
    }
    return fleetRenameActive;
}
void PublishFleetRenameScope()
{
    if (!FleetRenamePending() || storedUpgradeActive) return;
    MyIni data;
    if (!FleetMaintenanceReady() || !TryReadEmma3Bridge(out data) || fleetBayKind != "" || fleetStartupBay < fleetBays.Length
        || !FleetFullResetRevisions(false) || fleetState.Roster.Members.Exists(member => !member.Lost && !FullResetMinerStopped(member))) return;
    var request = data.Get("EMMA3", "setupRenameRequest").ToInt64(0);
    data.Set("EMMA3", "setupRenameNativeAck", request);
    data.Set("EMMA3", "setupRenameNativeTime", DateTime.UtcNow.Ticks);
    data.Set("EMMA3", "setupRenameEndpoints", FullResetEndpointList());
    WriteFleetPresence(data);
    WriteEmma3Bridge(data);
}
