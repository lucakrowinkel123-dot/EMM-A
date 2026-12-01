// Original plane ownership never changes during an asteroid. Lost work remains
// explicit and cannot enter the completed-asteroid/exhaustion path.
class FleetWorkLedger
{
    public readonly string Mission;
    public readonly long Asteroid;
    readonly string[] owners;
    readonly byte[] states; // 0 pending, 1 completed, 2 unfinished/lost, 3 skipped
    public bool StopAfterAsteroid { get; private set; }
    readonly int[] lanes;
    readonly double[] depths;
    string saved;
    public bool ObserveLane(string miner, int ordinal, int lane, double depth)
    {
        if (ordinal <= 0 || lane <= 0 || lane > 100000 || double.IsNaN(depth) || double.IsInfinity(depth) || depth < 0) return false;
        for (int i = 0; i < owners.Length; i++) if (owners[i] == miner && --ordinal == 0)
        {
            if (states[i] != 0 || lane - 1 < lanes[i] || lane - 1 == lanes[i] && depth <= depths[i]) return false;
            lanes[i] = lane - 1; depths[i] = depth; saved = null; return true;
        }
        return false;
    }
    public string RecoveryRows(string owner)
    {
        var rows = new System.Collections.Generic.List<string>();
        for (int i = 0; i < Count; i++) if (owners[i] == owner)
            rows.Add(states[i] == 1 ? "done" : lanes[i] + "," + depths[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        return string.Join(";", rows);
    }
    FleetWorkLedger(string mission, long asteroid, string[] assigned)
    { Mission = mission; Asteroid = asteroid; owners = assigned; states = new byte[assigned.Length]; lanes = new int[assigned.Length]; depths = new double[assigned.Length]; }
    public int Count { get { return owners.Length; } }
    public string Owner(int plane) { return plane >= 0 && plane < owners.Length ? owners[plane] : ""; }
    public bool HasMultipleOwners()
    {
        string first = "";
        foreach (string owner in owners)
        {
            if (owner.Length == 0) continue;
            if (first.Length != 0 && first != owner) return true;
            first = owner;
        }
        return false;
    }
    public bool Finished
    {
        get { foreach (byte state in states) if (state == 0) return false; return true; }
    }
    public bool Complete
    {
        get { foreach (byte state in states) if (state == 0 || state == 2) return false; return true; }
    }
    public static FleetWorkLedger Create(string mission, long asteroid, string[] owners)
    {
        if (string.IsNullOrEmpty(mission) || mission.Length > 256 || asteroid <= 0 || owners == null || owners.Length == 0 || owners.Length > 10000)
            throw new System.ArgumentException("Invalid asteroid work ledger");
        var copy = (string[])owners.Clone();
        var distinct = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        for (int i = 0; i < copy.Length; i++)
        {
            if (copy[i] == null || copy[i].Length > 116 || copy[i].IndexOfAny(new[] { '|', '\r', '\n' }) >= 0)
                throw new System.ArgumentException("Invalid plane owner");
            if (copy[i].Length > 0) distinct.Add(copy[i]);
        }
        if (distinct.Count > 4) throw new System.ArgumentException("Too many plane owners");
        var result = new FleetWorkLedger(mission, asteroid, copy);
        for (int i = 0; i < copy.Length; i++) if (copy[i].Length == 0) result.states[i] = 3;
        return result;
    }
    public bool CompletePlane(string mission, string miner, int plane)
    {
        if (mission != Mission || string.IsNullOrEmpty(miner) || plane < 0 || plane >= owners.Length || owners[plane] != miner || states[plane] == 2) return false;
        if (states[plane] == 0) { states[plane] = 1; saved = null; }
        return states[plane] == 1;
    }
    public void ReportLost(string miner)
    {
        if (string.IsNullOrEmpty(miner)) return;
        for (int i = 0; i < owners.Length; i++) if (owners[i] == miner && states[i] == 0) { states[i] = 2; StopAfterAsteroid = true; saved = null; }
    }
    public string Save()
    {
        if (saved != null) return saved;
        var text = new System.Text.StringBuilder();
        text.Append("work|1|").Append(System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Mission)))
            .Append('|').Append(Asteroid.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(StopAfterAsteroid ? '1' : '0');
        for (int i = 0; i < owners.Length; i++)
        {
            text.Append('\n').Append(owners[i]).Append('|').Append((char)('0' + states[i]));
            if (lanes[i] > 0 || depths[i] > 0) text.Append('|').Append(lanes[i]).Append('|').Append(depths[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        return saved = text.ToString();
    }
    public static bool TryLoad(string raw, out FleetWorkLedger value)
    {
        value = null;
        if (string.IsNullOrEmpty(raw) || raw.Length > 2000000) return false;
        string[] lines = raw.Replace("\r", "").Split('\n'), header = lines[0].Split('|');
        long asteroid;
        if (lines.Length < 2 || lines.Length > 10001 || header.Length != 5 || header[0] != "work" || header[1] != "1"
            || !long.TryParse(header[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out asteroid)
            || (header[4] != "0" && header[4] != "1")) return false;
        try
        {
            var owners = new string[lines.Length - 1]; var states = new byte[owners.Length];
            for (int i = 0; i < owners.Length; i++)
            {
                string[] fields = lines[i + 1].Split('|');
                if (fields.Length != 2 && fields.Length != 4 || fields[1].Length != 1 || fields[1][0] < '0' || fields[1][0] > '3') return false;
                owners[i] = fields[0]; states[i] = (byte)(fields[1][0] - '0');
                if (owners[i].Length == 0 ? states[i] != 3 : states[i] == 3) return false;
                if (states[i] == 2 && header[4] != "1") return false;
            }
            var result = Create(System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(header[2])), asteroid, owners);
            for (int i = 0; i < states.Length; i++)
            {
                result.states[i] = states[i];
                string[] fields = lines[i + 1].Split('|');
                if (fields.Length == 4 && (!int.TryParse(fields[2], out result.lanes[i]) || result.lanes[i] < 0 || result.lanes[i] >= 100000
                    || !double.TryParse(fields[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result.depths[i])
                    || double.IsInfinity(result.depths[i]) || double.IsNaN(result.depths[i]) || result.depths[i] < 0)) return false;
            }
            result.StopAfterAsteroid = System.Array.IndexOf(states, (byte)2) >= 0;
            value = result;
            return true;
        }
        catch (System.ArgumentException) { return false; }
        catch (System.FormatException) { return false; }
    }
}
