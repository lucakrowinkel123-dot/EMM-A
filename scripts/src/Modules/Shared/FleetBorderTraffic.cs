class FleetBorderTraffic
{
    readonly string[] miners = new string[3];
    readonly int[] ordinals = new int[3];

    public bool CanReserve(int mask, string miner, int plane)
    {
        if (mask < 0 || mask > 7 || string.IsNullOrEmpty(miner) || plane <= 0) return false;
        for (int i = 0; i < 3; i++)
            if ((mask & (1 << i)) != 0 && !string.IsNullOrEmpty(miners[i]) && (miners[i] != miner || ordinals[i] != plane)) return false;
        return true;
    }

    public bool TryReserve(int mask, string miner, int plane)
    {
        if (!CanReserve(mask, miner, plane)) return false;
        for (int i = 0; i < 3; i++)
            if ((mask & (1 << i)) != 0) { miners[i] = miner; ordinals[i] = plane; }
        return true;
    }

    public int OwnedPlane(string miner)
    {
        for (int i = 0; i < 3; i++) if (miners[i] == miner) return ordinals[i];
        return 0;
    }

    public bool Release(string miner, int plane)
    {
        if (string.IsNullOrEmpty(miner) || plane <= 0) return false;
        bool released = false;
        for (int i = 0; i < 3; i++)
            if (miners[i] == miner && ordinals[i] == plane) { miners[i] = null; ordinals[i] = 0; released = true; }
        return released;
    }

    public string Save()
    {
        var result = new System.Text.StringBuilder();
        for (int i = 0; i < 3; i++) if (!string.IsNullOrEmpty(miners[i]))
        { if (result.Length > 0) result.Append(';'); result.Append(i).Append('|').Append(miners[i]).Append('|').Append(ordinals[i]); }
        return result.ToString();
    }

    public bool Read(string raw)
    {
        if (raw.Length > 512) return false;
        var loaded = new FleetBorderTraffic();
        if (raw.Length > 0)
            foreach (string row in raw.Split(';'))
            {
                string[] fields = row.Split('|');
                int bit, plane;
                if (fields.Length != 3 || !int.TryParse(fields[0], out bit) || bit < 0 || bit > 2
                    || !int.TryParse(fields[2], out plane) || string.IsNullOrEmpty(fields[1]) || fields[1].Length > 116
                    || !string.IsNullOrEmpty(loaded.miners[bit]) || !loaded.TryReserve(1 << bit, fields[1], plane)) return false;
            }
        System.Array.Copy(loaded.miners, miners, 3); System.Array.Copy(loaded.ordinals, ordinals, 3);
        return true;
    }
}
