string fleetOriginalCheckpoint = "", fleetUnfinishedWork = "";
void ValidateFleetRecovery()
{
    if (fleetState == null) return;
    FleetMember registering = fleetState.Roster.Find(fleetRegisterMiner);
    if (registering != null && registering.Lost)
    {
        fleetRegisterMiner = "";
        if (fleetRecoveryError == "Registration Miner unavailable") fleetRecoveryError = "";
    }
    if (fleetRegisterMiner != "" && registering == null) fleetRecoveryError = "Registration Miner unavailable";
    if ((fleetPhase == FleetPhase.Mining || fleetPhase == FleetPhase.Completion)
        && (fleetWork == null || fleetWork.Mission != emma3MissionId || fleetWork.Asteroid != emma3ActiveEntityId)) fleetRecoveryError = "Fleet mission and plane ledger disagree";
    foreach (FleetMember member in fleetState.Roster.Members)
        if (!member.Lost && member.StoredBay >= 0 && fleetBays[member.StoredBay].Stored != member.Identity) fleetRecoveryError = "Stored miner has no matching bay journal";
    for (int i = 0; i < fleetBays.Length; i++)
    {
        FleetBay bay = fleetBays[i];
        if (bay.Stored.Length == 0 || bay.Retired) continue;
        FleetMember member = fleetState.Roster.Find(bay.Stored);
        bool deploying = fleetBayMember == bay.Stored && fleetBayKind == "Deploy" && fleetBayIndex == i;
        if (member == null || member.StoredBay != i && !deploying) fleetRecoveryError = "Bay journal has no matching stored miner";
        for (int j = 0; j < i; j++) if (fleetBays[j].Stored == bay.Stored) fleetRecoveryError = "Miner appears in two bays";
    }
    if (fleetBayKind.Length == 0) return;
    if (fleetBayKind != "Inspect" && fleetState.Roster.Find(fleetBayMember) == null) fleetRecoveryError = "Hangar transaction identity is absent";
    if (fleetBayStep != "RefreshContents" && fleetBayStep != "RefreshPose" && fleetBayStep != "Move" && fleetBayStep != "Token"
        && fleetBayStep != "Prepare" && fleetBayStep != "Delay" && fleetBayStep != "Enable" && fleetBayStep != "Store" && fleetBayStep != "Deploy" && fleetBayStep != "Disable" && fleetBayStep != "ReturnDock") fleetRecoveryError = "Invalid saved hangar phase";
}
