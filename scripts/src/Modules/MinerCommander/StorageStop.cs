long fleetStopPending;
int fleetStoppedOperation;
bool fleetStopAck;
string fleetAfterStop = "";
void BeginFleetStop()
{
    seenReturn = 0;
    fleetSetupEnabled = fleetSetupResume = fleetRegistering = false;
    fleetAfterStop = "";
    if (fleetRetired) { fleetStopPending = 0; fleetStopAck = false; SaveState(); return; }
    if (fleetIdentity.Length == 0 || fleetCarrierCommander <= 0) return;
    fleetStopPending = ++moduleSequence; fleetStopAck = false; fleetClientRetry = 0;
    SaveState();
    CommandFeedback("Stop requested. Cancelling pending storage on Carrier.");
}
void PumpFleetStop()
{
    if (fleetStopPending <= 0) return;
    if (fleetStopAck && pendingPilotControl.Length == 0)
    {
        fleetStopPending = 0;
        string next = fleetAfterStop; fleetAfterStop = ""; SaveState();
        CommandFeedback("Stopped. Carrier storage cancellation confirmed.");
        if (next.Length > 0) { RemoteCommand(next); if (next.Equals("Dock", StringComparison.OrdinalIgnoreCase)) { scriptPaused = false; QueuePilotControl("resume"); } }
        return;
    }
    CommandFeedback((fleetStopAck ? "Carrier cancelled storage. Waiting for Pilot to confirm Stop." : "Stop requested. Waiting for Carrier storage cancellation.")
        + (fleetAfterStop.Length > 0 ? " " + fleetAfterStop + " queued." : ""));
    var packet = new MyIni(); packet.Set("Fleet", "identity", fleetIdentity); packet.Set("Fleet", "stop", fleetStopPending);
    SendMinerFleetPacket(fleetCarrierCommander, "cancelStore", packet);
}
bool ReadFleetStopReply(long source, string kind, MyIni payload)
{
    if (kind != "storeCancelled") return false;
    if (source != fleetCarrierCommander || fleetStopPending <= 0
        || payload.Get("Fleet", "identity").ToString("") != fleetIdentity
        || payload.Get("Fleet", "stop").ToInt64(0) != fleetStopPending) return true;
    fleetStoppedOperation = Math.Max(fleetStoppedOperation, payload.Get("Fleet", "operation").ToInt32(0));
    if (!fleetStopAck)
    {
        fleetTravelGrant = payload.Get("Fleet", "grant").ToInt64(0);
        fleetTravelRequest = payload.Get("Fleet", "request").ToInt64(0);
        fleetTravelScope = payload.Get("Fleet", "scope").ToString("");
        fleetTravelKind = fleetTravelGrant > 0 ? "Return" : "";
        fleetGrantEpoch = pilotFleetEpoch; fleetReleasing = false;
        moduleSequence = Math.Max(moduleSequence, payload.Get("Fleet", "next").ToInt64(0));
        if (fleetTravelGrant > 0 && pilotFleetEpoch > 0) ForwardTravelToken();
        else if (pilotFleetGrant > 0 && pilotFleetEpoch > 0) SendModule("fleetGrant", -pilotFleetGrant + "|" + pilotFleetEpoch);
        fleetStopAck = true; SaveState();
    }
    return true;
}
bool HoldStoppedHangarCommand(string command)
{
    if (!command.StartsWith("Hangar", StringComparison.OrdinalIgnoreCase)) return false;
    if (fleetStopPending > 0) return true;
    if (!command.StartsWith("HangarStore|", StringComparison.OrdinalIgnoreCase) && !command.StartsWith("HangarPrepare|", StringComparison.OrdinalIgnoreCase)) return false;
    string[] fields = command.Split('|'); int operation;
    return fields.Length > 1 && int.TryParse(fields[fields.Length - 1], out operation)
        && operation > 0 && operation <= fleetStoppedOperation;
}

bool QueueAfterFleetStop(string command)
{
    if (fleetStopPending <= 0 || !command.Equals("Dock", StringComparison.OrdinalIgnoreCase) && !command.Equals("Register", StringComparison.OrdinalIgnoreCase)) return false;
    fleetAfterStop = command; SaveState(); CommandFeedback(command + " queued until Carrier confirms storage cancellation."); return true;
}
