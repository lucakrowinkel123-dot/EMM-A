IMyBroadcastListener lcdRelayInbox;
IMyProgrammableBlock lcdPeer;
readonly List<IMyProgrammableBlock> lcdPeers = new List<IMyProgrammableBlock>();
int lcdRelayLastReady = -10000;
bool lcdRelayCompatible;
string lcdRuntimeReport = "";
string RuntimeWithLcd() { return GetRuntimeReport() + (CarrierLcdReady() && lcdRuntimeReport.Length > 0 ? "\n" + lcdRuntimeReport : ""); }

// UI traffic has its own bounded inbox. It cannot dispatch a Pilot flight job.
bool CarrierLcdReady()
{
    return lcdRelayCompatible && CarrierLcdPeerUsable() && runtime - lcdRelayLastReady <= 180;
}
bool CarrierLcdPeerUsable()
{
    return lcdPeer != null && !lcdPeer.Closed && lcdPeer.Enabled && lcdPeer.IsFunctional
        && lcdPeer.CubeGrid == Me.CubeGrid;
}
void SendCarrierLcd(string kind, string payload)
{
    if (lcdPeer == null || lcdPeer.Closed) return;
    IGC.SendBroadcastMessage(shipNames.Channel(moduleProtocol + "/CarrierLcd"),
        new MyTuple<long, string, string>(lcdPeer.EntityId, kind, payload), TransmissionDistance.CurrentConstruct);
}
void UpdateCarrierLcdRelay()
{
    if (runtime % 60 == 0)
    {
        lcdPeers.Clear();
        GridTerminalSystem.GetBlocksOfType(lcdPeers,
            block => block.CubeGrid == Me.CubeGrid && block.CustomName == Ca("Prog. Block (LCD)"));
        IMyProgrammableBlock found = lcdPeers.Count == 1 ? lcdPeers[0] : null;
        if (found != lcdPeer)
        {
            lcdPeer = found; lcdRelayCompatible = false; lcdRelayLastReady = -10000;
        }
        SendCarrierLcd("hello", moduleProtocol);
    }
    int budget = 4;
    while (lcdRelayInbox.HasPendingMessage && budget-- > 0)
        ReadCarrierLcdMessage(lcdRelayInbox.AcceptMessage());
}
void ReadCarrierLcdMessage(MyIGCMessage message)
{
    if (!CarrierLcdPeerUsable() || message.Source != lcdPeer.EntityId
        || !(message.Data is MyTuple<long, string, string>)) return;
    var data = (MyTuple<long, string, string>)message.Data;
    if (data.Item1 != Me.EntityId) return;
    if (data.Item2 == "hello")
    {
        lcdRelayCompatible = data.Item3 == moduleProtocol;
        if (!lcdRelayCompatible) lcdRelayLastReady = -10000;
        return;
    }
    if (!lcdRelayCompatible) return;
    if (data.Item2 == "uiReady") { lcdRelayLastReady = runtime; lcdRuntimeReport = data.Item3; }
    else if (data.Item2 == "uiRestoreRequest")
    {
        MyIni prior = new MyIni();
        prior.Set("Module", "uiLastInputId", uiLastInputId);
        prior.Set("Module", "uiLastReply", uiLastReply);
        prior.Set("Module", "uiDraft", uiSavedDraft);
        SendCarrierLcd("uiRestore", prior.ToString());
    }
    else if (CarrierLcdReady() && (data.Item2 == "uiReply" || data.Item2 == "uiDisplay" || data.Item2 == "uiDirect"))
        SendModule(data.Item2, data.Item3);
}
bool RelayUiMessage(string kind, string payload)
{
    if (kind == "uiAck")
    {
        if (CarrierLcdReady()) SendCarrierLcd(kind, payload);
        return true;
    }
    if (kind != "uiInput" && kind != "uiSnapshot") return false;
    if (!CarrierLcdReady()) return true;
    MyIni snapshot = new MyIni();
    if (!snapshot.TryParse(payload)) return true;
    // ReceiveModule is reached only after Shared/Link authenticates this peer.
    // Override any payload sender claim with the actual current Commander PB.
    if (!ModuleReady()) return true;
    snapshot.Set("Ui", "commanderEntityId", modulePeer.EntityId);
    snapshot.Set("UiFlight", "position", V3ToString(GetControlledPosition()));
    snapshot.Set("UiFlight", "target", V3ToString(targetPosition));
    if (hasTarget && emma3MissionState == Emma3MissionState.FlyingCarrierRoute)
        snapshot.Set("UiFlight", "waypoint", emma3CarrierRouteIndex);
    snapshot.Set("UiFlight", "forward", GetEffectiveThrustInDirection(_tickRcMatrix.Forward));
    snapshot.Set("UiFlight", "backward", GetEffectiveThrustInDirection(_tickRcMatrix.Backward));
    snapshot.Set("UiFlight", "max", GetDetectedMaxCarrierThrustN());
    snapshot.Set("UiFlight", "calibrated", IsCruiseTurnMeasurementValid());
    SendCarrierLcd(kind, snapshot.ToString());
    return true;
}
