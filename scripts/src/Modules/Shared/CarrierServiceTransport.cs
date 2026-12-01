// Names and IDs must match a unique programmable block on the same grid.
// Native fleet packets are relayed through Commander to keep its public source ID.
const string carrierServiceProtocol = "EMMA-CARRIER-SERVICE/1";
IMyProgrammableBlock servicePeer;
IMyBroadcastListener serviceInbox;
readonly List<IMyProgrammableBlock> serviceMatches = new List<IMyProgrammableBlock>();
long servicePeerFrame = -10000;
string serviceChannel(string role) { return shipNames.Channel(carrierServiceProtocol + "/" + role); }

void InitializeCarrierService()
{
    serviceInbox = IGC.RegisterBroadcastListener(serviceChannel(serviceLocalRole));
    FindCarrierServicePeer();
}

void FindCarrierServicePeer()
{
    string name = Ca("Prog. Block (" + servicePeerRole + ")");
    serviceMatches.Clear();
    GridTerminalSystem.GetBlocksOfType(serviceMatches, block => !block.Closed && block.CubeGrid == Me.CubeGrid && block.CustomName == name);
    var found = serviceMatches.Count == 1 ? serviceMatches[0] : null;
    if (servicePeer != found)
    {
        servicePeer = found;
        servicePeerFrame = -10000;
    }
}

bool CarrierServicePeerPinned()
{
    return servicePeer != null && !servicePeer.Closed && servicePeer.IsWorking && servicePeer.CubeGrid == Me.CubeGrid
        && servicePeer.CustomName == Ca("Prog. Block (" + servicePeerRole + ")");
}
bool CarrierServiceReady() { return CarrierServicePeerPinned() && Runtime.LifetimeTicks - servicePeerFrame <= 180; }

void SendCarrierService(string kind, string data)
{
    if (!CarrierServicePeerPinned()) return;
    IGC.SendBroadcastMessage(serviceChannel(servicePeerRole),
        new MyTuple<long, string, string>(servicePeer.EntityId, kind, data ?? ""), TransmissionDistance.CurrentConstruct);
}

void UpdateCarrierService()
{
    if (runtime % 60 == 0) FindCarrierServicePeer();
    if (!CarrierServicePeerPinned()) return;
    int budget = 8;
    while (budget-- > 0 && serviceInbox.HasPendingMessage)
    {
        var message = serviceInbox.AcceptMessage();
        if (message.Source != servicePeer.EntityId
            || !(message.Data is MyTuple<long, string, string>)) continue;
        var packet = (MyTuple<long, string, string>)message.Data;
        if (packet.Item1 != Me.EntityId || packet.Item2 == null || packet.Item3 == null || packet.Item3.Length > 240000) continue;
        servicePeerFrame = Runtime.LifetimeTicks;
        ReceiveCarrierService(packet.Item2, packet.Item3);
    }
}
