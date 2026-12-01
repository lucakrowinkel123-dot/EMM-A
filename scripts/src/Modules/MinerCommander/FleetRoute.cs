FleetRouteBuffer fleetRoute = new FleetRouteBuffer();
long fleetRouteVersion;
void ReadFleetRoutePacket(long source, MyIni payload)
{
    if (source != fleetCarrierCommander || payload.Get("Fleet", "identity").ToString("") != fleetIdentity) return;
    string mission = payload.Get("FleetRoute", "mission").ToString(""), assignment = payload.Get("FleetRoute", "assignment").ToString("");
    long version = payload.Get("FleetRoute", "version").ToInt64(0);
    if (version <= 0 || version < fleetRouteVersion || version == fleetRouteVersion && fleetRoute.Assignment != assignment) return;
    if (fleetRoute.Mission != mission && (pilotFleetTravel || pilotFleetArea || !IsMinerDocked() && hangarState != HangarState.AwaitingStore && hangarState != HangarState.MissionReady)) return;
    long hash = payload.Get("FleetRoute", "hash").ToInt64(-1);
    if (hash < 0 || hash > uint.MaxValue || !fleetRoute.Begin(mission, assignment, payload.Get("FleetRoute", "length").ToInt32(0), (uint)hash)) return;
    int sent = payload.Get("FleetRoute", "offset").ToInt32(-1);
    string chunk;
    if (sent < 0 || !FleetRouteBuffer.Decode(payload.Get("FleetRoute", "chunk").ToString(""), out chunk) || chunk.Length == 0 || chunk.Length > FleetRouteBuffer.Chunk || sent > fleetRoute.Length - chunk.Length) return;
    bool accepted = fleetRoute.Append(sent, chunk);
    if (!accepted && sent < fleetRoute.Text.Length && !fleetRoute.Complete) fleetRoute.Text = "";
    int next = Math.Min(fleetRoute.Text.Length, sent + chunk.Length);
    fleetRouteVersion = version;
    if (fleetRoute.Complete)
    {
        IMyTimerBlock timer = FindPathTimer(); if (timer == null) return;
        timer.CustomData = fleetRoute.Text;
        if (timer.CustomData != fleetRoute.Text) return;
    }
    SaveState();
    var ack = new MyIni(); ack.Set("Fleet", "identity", fleetIdentity); ack.Set("FleetRoute", "mission", mission);
    ack.Set("FleetRoute", "assignment", assignment); ack.Set("FleetRoute", "offset", next);
    ack.Set("FleetRoute", "version", version); ack.Set("FleetRoute", "sent", sent);
    ack.Set("FleetRoute", "complete", fleetRoute.Complete && next == fleetRoute.Length);
    SendMinerFleetPacket(source, "routeAck", ack);
}
