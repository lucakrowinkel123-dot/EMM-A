class FleetBorderPlane
{
    public int Mask;
    public Vector3D Stage, Forward;
    public double Margin;
    public bool Gate;
}
readonly FleetBorderTraffic fleetBorders = new FleetBorderTraffic();
readonly Dictionary<int, FleetBorderPlane> fleetBorderPlanes = new Dictionary<int, FleetBorderPlane>();
string fleetBorderSource = "";
readonly Dictionary<string,string> borderDenied = new Dictionary<string,string>();

bool InstallFleetBorderPlan(string raw, int planes)
{
    if (!ReadFleetBorderManifest(raw, planes)) return false;
    return fleetBorders.Read("");
}
bool ReadFleetBorderManifest(string raw, int planes)
{
    var decoded = new Dictionary<int, FleetBorderPlane>();
    if (raw.Length > 8192) return false;
    if (raw != "")
        foreach (string entry in raw.Split(';'))
        {
            string[] fields = entry.Split('|');
            int index, mask; Vector3D stage, forward; double margin;
            if (fields.Length != 5 && (fields.Length != 6 || fields[5] != "gate") || !int.TryParse(fields[0], out index) || index < 0 || index >= planes
                || !int.TryParse(fields[1], out mask) || mask < 1 || mask > 7 || decoded.Count == 28 || decoded.ContainsKey(index)
                || !TryParseV3(fields[2], out stage) || !TryParseV3(fields[3], out forward)
                || !stage.IsValid() || !(forward.LengthSquared() >= 0.99 && forward.LengthSquared() <= 1.01)
                || !TryParseNumber(fields[4], out margin) || !(margin > 0 && margin <= 120)) return false;
            decoded.Add(index, new FleetBorderPlane { Mask = mask, Stage = stage, Forward = forward, Margin = margin, Gate = fields.Length == 6 });
        }
    borderDenied.Clear();
    fleetBorderPlanes.Clear();
    foreach (var each in decoded) fleetBorderPlanes.Add(each.Key, each.Value);
    fleetBorderSource = raw;
    return true;
}
void WriteFleetBorderState(MyIni ini)
{
    ini.Set("FleetMission", "borderLayout", fleetBorderSource);
    ini.Set("FleetMission", "borders", fleetBorders.Save());
}
void ReadFleetBorderState(MyIni ini)
{
    if (!ReadFleetBorderManifest(ini.Get("FleetMission", "borderLayout").ToString(""), fleetWork == null ? 10000 : fleetWork.Count)
        || !fleetBorders.Read(ini.Get("FleetMission", "borders").ToString(""))) fleetRecoveryError = "Invalid saved Ice border leases.";
}
FleetBorderPlane BorderFor(string miner, int ordinal)
{
    if (fleetWork == null || ordinal <= 0) return null;
    for (int i = 0; i < fleetWork.Count; i++)
        if (fleetWork.Owner(i) == miner && --ordinal == 0)
        {
            FleetBorderPlane border;
            return fleetBorderPlanes.TryGetValue(i, out border) ? border : null;
        }
    return null;
}
bool FleetBorderGrant(string identity, string kind, string scope, bool commit)
{
    bool returning = kind == "Return";
    if (!fullAutoEnabled || fleetBorderSource == "" || fleetWork == null || !returning && kind != "Plane" && kind != "Depart" && kind != "Deploy") return true;
    // Final and recall trips have no return-to-work leg. New requests mark
    // that distinction; older mid-plane requests keep their ledger ordinal.
    if (returning && (fleetPhase != FleetPhase.Mining || !scope.StartsWith(fleetWork.Mission + "/", StringComparison.Ordinal)
        || scope.StartsWith(fleetWork.Mission + "/terminal/", StringComparison.Ordinal))) return true;
    int ordinal = 1;
    if (kind != "Deploy")
    {
        int end = scope.LastIndexOf('/');
        int start = end > 0 ? scope.LastIndexOf('/', end - 1) : -1;
        if (start < 0 || !int.TryParse(scope.Substring(start + 1, end - start - 1), out ordinal)) return false;
    }
    if (returning)
    {
        var slot = FindFleetSlot(identity);
        if (slot == null) return false;
        if (slot.RecallRequested) return true;
        if (ordinal != slot.FleetCompletedPlanes + 1) return false;
        if (!FleetHasWork(identity, ordinal)) return !scope.StartsWith(fleetWork.Mission + "/service/", StringComparison.Ordinal);
        if (!slot.FleetPathStarted) return false;
    }
    int owned = fleetBorders.OwnedPlane(identity);
    if (owned > 0 && owned != ordinal) return false;
    var border = BorderFor(identity, ordinal);
    if (border == null) return true;
    if (fleetBorders.CanReserve(border.Mask, identity, ordinal))
        return !commit || fleetBorders.TryReserve(border.Mask, identity, ordinal);
    string denied;
    if (!borderDenied.TryGetValue(identity, out denied) || denied != scope)
    {
        borderDenied[identity] = scope;
        ScriptLog("Holding " + kind + " " + identity + " " + scope + ": another Miner holds the Ice approach.");
    }
    return false;
}
void ObserveFleetBorderExit(MinerSlot slot, MyIni packet)
{
    string identity = slot.Fleet.Identity;
    int ordinal = fleetBorders.OwnedPlane(identity);
    if (ordinal <= 0) return;
    // Docking for supplies and a just-issued connected departure both resume
    // this same unfinished plane. Only its measured exit retires a live lease.
    if (FleetConnected(slot) || slot.Fleet.StoredBay >= 0) return;
    var border = BorderFor(identity, ordinal);
    Vector3D position;
    if (border == null || slot.FleetAreaActive || slot.FleetCompletedPlanes < ordinal
        || packet.Get("Fleet", "mission").ToString("") != fleetWork.Mission
        || (border.Gate ? packet.Get("Fleet", "leaseCleared").ToInt32(0) != ordinal
            : !TryParseV3(packet.Get("Fleet", "position").ToString(""), out position)
                || !(Vector3D.Dot(position - border.Stage, border.Forward) <= -border.Margin))) return;
    if (fleetBorders.Release(identity, ordinal)) SaveState();
}
