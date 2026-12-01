string fleetIdentity = "", fleetCarrierIdentity = "";
long fleetCarrierCommander;
void FleetPlaneEntered() { }
void FleetPlaneFinished() { }
bool FleetPlaneServiceReturn() { return false; }
void FleetBindingReplaced() { }
void HoldInvalidRecall()
{
    scriptPaused = true;
    hasTarget = autopilotEnabled = false;
    ResetMovement();
    ScriptLog("Recall held: mining withdrawal geometry is unverified.");
}
void FleetLocalPlaneExit() { }
bool FleetInnerAllowed() { return true; }
bool FleetDepartureAllowed() { return true; }
string FleetMinerChannel(string tag)
{
    return shipNames.Channel(fleetIdentity.Length == 0 ? tag : tag + "/Fleet/" + fleetIdentity);
}

Vector3D FleetOuterApproachTarget(Vector3D nominal) { return nominal; }
bool FleetScopedDockAllowed() { return false; }
bool FleetScopedHolding() { return false; }
bool FollowScopedReturn(double speedSquared, Vector3D forward, Vector3D up) { return false; }
