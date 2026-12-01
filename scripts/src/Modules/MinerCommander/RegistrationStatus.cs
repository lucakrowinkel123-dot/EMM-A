void RegistrationStatus()
{
    IMyTimerBlock path = FindPathTimer();
    string text = "Register status\nIdentity: " + (fleetIdentity.Length == 0 ? "unregistered" : fleetIdentity)
        + "\nRegistering: " + fleetRegistering + "; reconnecting: " + fleetResuming
        + "\nPilot link: " + ModuleReady() + "; recovery held: " + pilotRecoveryBlocked
        + "\nCommander: " + Me.EntityId + "; Pilot: " + (modulePeer == null ? 0 : modulePeer.EntityId)
        + "\nGrid: " + Me.CubeGrid.EntityId + "; Connector: " + (minerConnector == null ? 0 : minerConnector.EntityId)
        + "\nRemote: " + (rc == null ? 0 : rc.EntityId) + "; Path: " + (path == null ? 0 : path.EntityId)
        + "; Plugin Info: " + (minerPluginInfoTimer == null ? 0 : minerPluginInfoTimer.EntityId)
        + "\nCarrier: " + fleetCarrierCommander + "; waiting for: " + fleetWaitingCarrier
        + "\n" + (fleetRegistrationFeedback.Length > 0 ? fleetRegistrationFeedback
            : fleetWaitingReason.Length > 0 ? fleetWaitingReason : fleetRegistering || fleetResuming ? "Waiting for Carrier reply." : "No registration request pending.");
    CommandFeedback(text);
}
