// Sequential, retryable route transfer. A receipt acknowledges only a persisted
// prefix; a completed route is immutable until the mission/assignment changes.
class FleetRouteBuffer
{
    public const int Chunk = 1800;
    public const int Limit = 61000;
    public string Mission = "", Assignment = "", Text = "";
    public int Length;
    public uint Checksum;
    public bool Complete { get { return Text.Length == Length && Length > 0 && Hash(Text) == Checksum; } }
    // MyIni normalizes line endings and removes a trailing newline. Encode the
    // UTF-16 code units so both wire chunks and checkpoints remain exact.
    public static string Encode(string text)
    {
        byte[] bytes = new byte[text.Length * 2];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(text[i / 2] >> (i % 2 * 8));
        return System.Convert.ToBase64String(bytes);
    }
    public static bool Decode(string encoded, out string text)
    {
        text = "";
        try
        {
            byte[] bytes = System.Convert.FromBase64String(encoded);
            if ((bytes.Length & 1) != 0 || bytes.Length > Limit * 2) return false;
            char[] chars = new char[bytes.Length / 2];
            for (int i = 0; i < chars.Length; i++) chars[i] = (char)(bytes[i * 2] | bytes[i * 2 + 1] << 8);
            text = new string(chars); return true;
        }
        catch (System.FormatException) { return false; }
    }
    public static uint Hash(string text)
    {
        uint hash = 2166136261;
        unchecked { foreach (char ch in text) { hash ^= ch; hash *= 16777619; } }
        return hash;
    }
    public bool Begin(string mission, string assignment, int length, uint hash)
    {
        if (string.IsNullOrEmpty(mission) || mission.Length > 256 || string.IsNullOrEmpty(assignment) || assignment.Length > 256 || length <= 0 || length > Limit) return false;
        if (Mission == mission && Assignment == assignment) return Length == length && Checksum == hash;
        Mission = mission; Assignment = assignment; Length = length; Checksum = hash; Text = "";
        return true;
    }
    public bool Append(int offset, string chunk)
    {
        if (chunk == null || chunk.Length == 0 || chunk.Length > Chunk || offset < 0 || offset > Text.Length || offset + chunk.Length > Length) return false;
        if (offset < Text.Length) return offset + chunk.Length <= Text.Length && Text.Substring(offset, chunk.Length) == chunk;
        Text += chunk;
        if (Text.Length == Length && !Complete) { Text = ""; return false; }
        return true;
    }
    public void Write(MyIni ini)
    {
        ini.Set("FleetRoute", "mission", Mission); ini.Set("FleetRoute", "assignment", Assignment);
        ini.Set("FleetRoute", "length", Length); ini.Set("FleetRoute", "hash", (long)Checksum); ini.Set("FleetRoute", "text64", Encode(Text));
    }
    public bool Read(MyIni ini)
    {
        string mission = ini.Get("FleetRoute", "mission").ToString("");
        if (mission.Length == 0) return true;
        long hash = ini.Get("FleetRoute", "hash").ToInt64(-1);
        if (hash < 0 || hash > uint.MaxValue || !Begin(mission, ini.Get("FleetRoute", "assignment").ToString(""), ini.Get("FleetRoute", "length").ToInt32(0), (uint)hash)) return false;
        string text;
        if (ini.ContainsKey("FleetRoute", "text64")) { if (!Decode(ini.Get("FleetRoute", "text64").ToString(""), out text)) return false; }
        else
        {
            text = ini.Get("FleetRoute", "text").ToString("");
            // An old partial prefix cannot be verified: preserve the recovery hold.
            if (text.Length > 0 && text.Length < Length) return false;
        }
        if (text.Length > Length) return false;
        Text = text; return Text.Length < Length || Complete;
    }
}
