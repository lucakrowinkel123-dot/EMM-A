void WriteFleetUiRow(MyIni ini, int i)
{
    MinerSlot slot=minerSlots[i]; FleetMember member=slot.Fleet; string section="UiFleet"+i;
    ini.Set(section,"identity",member.Identity);ini.Set(section,"name",slot.Name);
    ini.Set(section,"token",fleetState.Traffic.Owner==member.Identity);ini.Set(section,"missing",member.Missing);ini.Set(section,"lost",member.Lost);
    ini.Set(section,"completed",slot.PathCompleteReceived);ini.Set(section,"meters",slot.ProgressMeters);ini.Set(section,"total",slot.ProgressTotalMeters);
    ini.Set(section,"area",slot.FleetAreaActive);
    ini.Set(section,"status",fleetBayMember==member.Identity ? (fleetBayKind=="Store"?"Storing":"Deploying")
        : slot.ManualParked && fleetRegisterMiner!=member.Identity ? "Parked at Dock Pose 2" : slot.StatusText);
    ini.Set(section,"cargo",slot.StatusCargoPercent);ini.Set(section,"fuel",slot.StatusWaterPercent);ini.Set(section,"age",member.Age/60.0);
    ini.Set(section,"recall",slot.RecallRequested);ini.Set(section,"stored",member.StoredBay>=0);
    var manual = fleetPendingDeploy==member.Identity || fleetBayPark && fleetBayKind=="Deploy" && fleetBayMember==member.Identity ? "Deploying"
        : slot.ManualParked && fleetRegisterMiner==member.Identity ? "Storing" : "";
    ini.Set(section,"manual",manual.Length>0 && fleetRecoveryError.Length>0 ? "Held" : manual);
    ini.Set(section,"contents",member.StoredBay>=0 ? (fleetBays[member.StoredBay].Count==1 ? "Filled":"Unknown") : "Empty");
}
