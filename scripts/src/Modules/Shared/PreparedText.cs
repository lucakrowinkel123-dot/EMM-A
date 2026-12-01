// MyIni normalizes multiline whitespace. Frozen timer data must round-trip exactly.
static class PreparedText
{
    public static string Encode(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }
    public static string Decode(string text)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
        catch (Exception) { return null; }
    }
}
