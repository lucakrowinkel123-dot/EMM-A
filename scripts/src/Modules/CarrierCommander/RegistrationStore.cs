string fleetRegisterMiner = "";
readonly Dictionary<long,string> registrationWaits = new Dictionary<long,string>();
bool RegistrationBusy(long source, long nonce, string reason = "", string kind = "busy")
{
    var reply = new MyIni(); reply.Set("Fleet", "nonce", nonce); reply.Set("Fleet", "commander", CarrierFleetAddress());
    reply.Set("Fleet", "carrier", moduleIdentity);
    if (reason == "") reason = fleetRechecking ? "Checking Hangar contents." : fleetRecoveryError;
    reply.Set("Fleet", "reason", reason);
    string previous;
    if (kind == "busy" && (!registrationWaits.TryGetValue(source, out previous) || previous != reason))
    {
        if (registrationWaits.Count >= 16 && !registrationWaits.ContainsKey(source)) registrationWaits.Clear();
        registrationWaits[source] = reason; ScriptLog("Register " + source + ": " + reason);
    }
    SendFleetPacket(source, kind, reply);
    return false;
}
string RegistrationHangarBlocker()
{
    if (fleetRecoveryError != "") return fleetRecoveryError;
    if (!FleetTrafficVerified()) return "Fleet PB unavailable.";
    if (fleetBayKind != "") return "Hangar " + (char)('A' + fleetBayIndex) + " " + fleetBayKind + " / " + fleetBayCommand;
    if (fleetStartupBay < fleetBays.Length) return "Checking Hangar " + (char)('A' + fleetStartupBay);
    if (cockpitAbortPaused) return "Carrier cockpit hold";
    if (!ModuleReady() || pilotRecoveryBlocked) return "Carrier Pilot is not ready";
    if (autopilotEnabled || hasTarget) return "Carrier navigation active";
    if (!(flightCache.LinearVelocity.Length() <= Math.Max(0, mineStationarySpeedMps))) return "Carrier moving";
    return "";
}
bool VerifiedEmptyBay(int bay)
{
    return bay >= 0 && bay < fleetBays.Length && FleetBayBlock(bay) != null
        && !fleetBays[bay].Retired && fleetBays[bay].Stored == "" && fleetBays[bay].Count == 0;
}
int AvailableRegistrationBay()
{
    for (int bay = 0; bay < fleetBays.Length; bay++)
        if (VerifiedEmptyBay(bay) && !fleetState.Roster.HomeBayOwned(bay)) return bay;
    return -1;
}
string RegistrationStoreBlocker(int homeBay)
{
    if (fleetPendingDeploy != "") return "Hangar deployment queued";
    var reason = RegistrationHangarBlocker();
    if (reason != "" || VerifiedEmptyBay(homeBay)) return reason;
    reason = "Hangars:";
    for (int i = 0; i < fleetBays.Length; i++)
    {
        FleetBay bay = fleetBays[i];
        reason += " " + (char)('A' + i) + " " + (FleetBayBlock(i) == null ? "missing" : bay.Retired ? "reserved" : bay.Stored != "" || bay.Count > 0 ? "occupied" : "unverified");
    }
    return reason;
}
void PumpRegistrationStore()
{
    if (fleetRegisterMiner == "" || fleetState == null || fullAutoEnabled || scriptPaused || cockpitAbortPaused
        || fleetRecoveryError != "" || !ModuleReady() || pilotRecoveryBlocked || fleetStartupBay < fleetBays.Length) return;
    MinerSlot slot = FindFleetSlot(fleetRegisterMiner);
    if (!LiveMiner(slot)) { fleetRecoveryError = "Registration Miner unavailable"; SaveState(); ScriptLog(fleetRecoveryError); return; }
    if (slot.Fleet.StoredBay >= 0 || fleetBayKind != "" || slot.FleetPilotEpoch <= 0 || slot.StatusAgeSeconds > 10 || slot.FleetRegisterStatus < 1 || slot.FleetRegisterStatus > 2) return;
    if (FleetConnected(slot)) { if (slot.FleetRegisterStatus == 2) EnsureFleetStored(slot); return; }
    if (runtime % 60 == 0 && SendFleetEndpoint(slot)) FleetSend(slot, "dock");
}
void CompleteRegistrationStore()
{
    if (fleetRegisterMiner == "" || fleetBayKind != "Store" || fleetBayStep != "Disable" || fleetBayMember != fleetRegisterMiner) return;
    MinerSlot slot = FindFleetSlot(fleetRegisterMiner);
    if (!LiveMiner(slot) || slot.Fleet.StoredBay != fleetBayIndex || fleetBays[fleetBayIndex].Stored != fleetRegisterMiner || fleetBays[fleetBayIndex].Count != 1) return;
    fleetRegisterMiner = "";
    var message = slot.Name + " stored in Hangar " + (char)('A' + fleetBayIndex) + ".";
    CommandFeedback(message);
    ScriptLog(message);
}
