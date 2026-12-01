// The radio pair survives changes to the visible Miner slot.
public sealed class ShipNames
{
    public string Carrier = "EMM-A Ca", Miner = "EMM-A Mi";
    public string StablePair = "";
    public string Slot = "";
    public string MinerPrefix { get { return Slot.Length == 0 ? Miner : Carrier + "-Mi " + Slot; } }
    public string Pair { get { return StablePair.Length == 0 ? Carrier.Length + ":" + Carrier + Miner.Length + ":" + Miner : StablePair; } }
    public string Ca(string suffix) { return Carrier + " " + suffix; }
    public string Mi(string suffix) { return MinerPrefix + " " + suffix; }
    public bool MatchesMinerBlock(string name, string suffix)
    {
        if (name == Miner + " " + suffix) return true;
        string lead = Carrier + "-Mi ";
        return name != null && name.Length == lead.Length + 2 + suffix.Length
            && name.StartsWith(lead, System.StringComparison.Ordinal)
            && name[lead.Length] >= 'A' && name[lead.Length] <= 'D' && name[lead.Length + 1] == ' '
            && name.EndsWith(suffix, System.StringComparison.Ordinal);
    }
    public bool TaggedMinerBlock(string name, string tag)
    {
        if (name == null) return false;
        if (name.StartsWith(Miner + " ", System.StringComparison.OrdinalIgnoreCase)
            && name.IndexOf(tag, Miner.Length + 1, System.StringComparison.OrdinalIgnoreCase) == Miner.Length + 1)
            return true;
        string lead = Carrier + "-Mi ";
        int start = lead.Length + 2;
        return name.Length >= start && name.StartsWith(lead, System.StringComparison.OrdinalIgnoreCase)
            && name[lead.Length] >= 'A' && name[lead.Length] <= 'D' && name[lead.Length + 1] == ' '
            && name.IndexOf(tag, start, System.StringComparison.OrdinalIgnoreCase) == start;
    }
    static bool ValidSlot(string value) { return value.Length == 1 && value[0] >= 'A' && value[0] <= 'D'; }

    // Only the local Miner Commander calls this while applying its verified bay binding.
    public string SlottedBlockName(string name, string targetSlot)
    {
        if (!ValidSlot(targetSlot)) throw new System.ArgumentException("Invalid MinerSlot");
        string canonical = Carrier + "-Mi";
        string suffix = name ?? "";
        // Longest first: an existing custom family can begin with the canonical family.
        string first = Miner.Length > canonical.Length ? Miner : canonical;
        string second = first == canonical ? Miner : canonical;
        string prefix = suffix == first || suffix.StartsWith(first + " ", System.StringComparison.Ordinal) ? first : second;
        if (suffix == prefix) suffix = "";
        else if (suffix.StartsWith(prefix + " ", System.StringComparison.Ordinal))
        {
            suffix = suffix.Substring(prefix.Length + 1);
            if (prefix == canonical && suffix.Length > 0 && suffix[0] >= 'A' && suffix[0] <= 'D'
                && (suffix.Length == 1 || suffix[1] == ' '))
                suffix = suffix.Length == 1 ? "" : suffix.Substring(2);
        }
        return canonical + " " + targetSlot + (suffix.Length == 0 ? "" : " " + suffix);
    }

    public static string WithMinerSlot(string customData, string slot)
    {
        if (!ValidSlot(slot)) throw new System.ArgumentException("Invalid MinerSlot");
        string data = customData ?? "";
        if (Read(data, false).Slot == slot) return data;
        string newline = data.IndexOf("\r\n", System.StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
        string field = "MinerSlot=" + slot;
        string[] lines = data.Split('\n');
        int header = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("[", System.StringComparison.Ordinal))
            {
                if (header >= 0) break;
                if (trimmed.Equals("[EMMA]", System.StringComparison.OrdinalIgnoreCase)) header = i;
                continue;
            }
            int equals = trimmed.IndexOf('=');
            if (header < 0 || equals < 0 || !trimmed.Substring(0, equals).Trim().Equals("MinerSlot", System.StringComparison.OrdinalIgnoreCase)) continue;
            lines[i] = field + (lines[i].EndsWith("\r", System.StringComparison.Ordinal) ? "\r" : "");
            return string.Join("\n", lines);
        }
        if (header < 0)
            return data + (data.Length > 0 && !data.EndsWith("\n", System.StringComparison.Ordinal) ? newline : "") + "[EMMA]" + newline + field;
        string carriage = lines[header].EndsWith("\r", System.StringComparison.Ordinal) ? "\r" : "";
        lines[header] = lines[header].TrimEnd('\r') + newline + field + carriage;
        return string.Join("\n", lines);
    }
    public string Channel(string tag) { return Pair == "8:EMM-A Ca8:EMM-A Mi" ? tag : tag + "|" + Pair; }
    public static bool HasCraftTag(string name, string own, string peer)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOf(own, System.StringComparison.OrdinalIgnoreCase) < 0) return false;
        return name.IndexOf(peer, System.StringComparison.OrdinalIgnoreCase) < 0
            || (own.Length > peer.Length && own.IndexOf(peer, System.StringComparison.OrdinalIgnoreCase) >= 0);
    }
    public static ShipNames Read(string text, bool carrier)
    {
        var result = new ShipNames();
        bool inside = false, seen = false, ownSeen = false, peerSeen = false;
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("[", System.StringComparison.Ordinal))
            {
                inside = line.Equals("[EMMA]", System.StringComparison.OrdinalIgnoreCase);
                if (inside && seen) throw new System.ArgumentException("Duplicate [EMMA] section");
                seen |= inside;
                continue;
            }
            if (!inside) continue;
            int split = line.IndexOf('=');
            if (split < 0) continue;
            string key = line.Substring(0, split).Trim(), value = line.Substring(split + 1).Trim();
            if (key.Equals("MinerSlot", System.StringComparison.OrdinalIgnoreCase))
            {
                if (carrier || !ValidSlot(value) || result.Slot.Length != 0) throw new System.ArgumentException("Invalid or duplicate MinerSlot");
                result.Slot = value;
                continue;
            }
            if (key.Equals("PairId", System.StringComparison.OrdinalIgnoreCase))
            {
                if (result.StablePair != "" || value.Length == 0 || value.Length > 210 || value.IndexOf('|') >= 0)
                    throw new System.ArgumentException("Invalid PairId");
                foreach (char character in value) if (char.IsControl(character)) throw new System.ArgumentException("Invalid PairId");
                result.StablePair = value;
                continue;
            }
            if (key.Equals(carrier ? "NameCarrier" : "NameMiner", System.StringComparison.OrdinalIgnoreCase))
                throw new System.ArgumentException("Wrong Commander naming role");
            bool own = key.Equals("NameShip", System.StringComparison.OrdinalIgnoreCase);
            bool peer = key.Equals(carrier ? "NameMiner" : "NameCarrier", System.StringComparison.OrdinalIgnoreCase);
            if (!own && !peer) continue;
            if (own && ownSeen || peer && peerSeen) throw new System.ArgumentException("Duplicate " + key);
            if (value.Length == 0 || value.Length > 96) throw new System.ArgumentException("Invalid " + key);
            foreach (char c in value) if (char.IsControl(c)) throw new System.ArgumentException("Invalid " + key);
            if (own) ownSeen = true; else peerSeen = true;
            if (own == carrier) result.Carrier = value; else result.Miner = value;
        }
        if (string.Equals(result.Carrier, result.Miner, System.StringComparison.OrdinalIgnoreCase)) throw new System.ArgumentException("Carrier and Miner names must differ");
        return result;
    }
}
