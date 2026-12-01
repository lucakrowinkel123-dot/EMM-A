class FleetRoutePreparer
{
    string source;
    int checkedLength;
    uint checksum;
    public string Prepare(string text, int length, long expected, int offset)
    {
        if (text == null || text.Length != length || length <= 0 || length > FleetRouteBuffer.Limit
            || offset < 0 || offset >= length || expected < 0 || expected > uint.MaxValue) return "";
        if (source != text)
        {
            source = text;
            checkedLength = 0;
            checksum = 2166136261;
        }
        // A maximum-size route takes several invocations to verify. Each retry
        // does bounded work and returns no route data until the exact hash agrees.
        int next = Math.Min(checkedLength + 2048, length);
        unchecked
        {
            while (checkedLength < next)
            {
                checksum ^= source[checkedLength];
                checksum *= 16777619;
                checkedLength++;
            }
        }
        if (checkedLength != length) return "+";
        if (checksum != (uint)expected) return "";
        return FleetRouteBuffer.Encode(source.Substring(offset, Math.Min(FleetRouteBuffer.Chunk, length - offset)));
    }
}

readonly FleetRoutePreparer fleetRoutePreparation = new FleetRoutePreparer();
readonly List<IMyTimerBlock> fleetRouteTimers = new List<IMyTimerBlock>();

string PrepareFleetRoute(MyIni request)
{
    fleetRouteTimers.Clear();
    GridTerminalSystem.GetBlocksOfType(fleetRouteTimers, timer => !timer.Closed && timer.CubeGrid == Me.CubeGrid
        && timer.CustomName == Ca("Fleet Path"));
    if (fleetRouteTimers.Count != 1) return "-";
    const string section = "FleetRoute";
    return fleetRoutePreparation.Prepare(fleetRouteTimers[0].CustomData, request.Get(section, "length").ToInt32(0),
        request.Get(section, "hash").ToInt64(-1), request.Get(section, "offset").ToInt32(-1));
}
