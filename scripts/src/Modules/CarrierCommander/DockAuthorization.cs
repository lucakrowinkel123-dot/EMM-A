int fleetPoseUpdateAt, fleetPoseConfirmedAt = -999;
bool FleetTrafficVerified() { return FleetArbitratorAvailable() && runtime - fleetPoseConfirmedAt < 180; }
long lastPoseOwner = -1, lastPoseStage = -1;
bool lastPoseLegacy;

void UpdateCarrierDockPoses()
{
    bool legacy = fleetState == null || fleetState.Roster.Members.Count == 0;
    var state = fleetState;
    var owner = state == null ? null : state.Roster.Find(state.Traffic.Owner);
    var stage = state == null || state.Traffic.Stage == null ? null : state.Roster.Find(state.Traffic.Stage.Miner);
    long ownerId = owner == null || owner.Lost ? 0 : owner.Pilot;
    long stageId = stage == null || stage.Lost ? 0 : stage.Pilot;
    if (runtime < fleetPoseUpdateAt && ownerId == lastPoseOwner && stageId == lastPoseStage && legacy == lastPoseLegacy) return;
    var packet = new MyIni();
    packet.Set("Dock", "owner", ownerId);
    packet.Set("Dock", "approach", stageId);
    packet.Set("Dock", "legacy", legacy);
    if (RunFleetArbitration("dock", packet) == "ready") fleetPoseConfirmedAt = runtime;
    fleetPoseUpdateAt = runtime + 60;
    lastPoseOwner = ownerId;
    lastPoseStage = stageId;
    lastPoseLegacy = legacy;
}
