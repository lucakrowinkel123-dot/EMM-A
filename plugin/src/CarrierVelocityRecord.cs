using System;
using System.Globalization;

internal static class CarrierVelocityRecord
{
    internal const string Reserved = "; EMM-A velocity ";
    internal const string Prefix = Reserved + "1|";
    internal const string Required = "; EMM-A Flip & Burn velocity required\n";

    internal static string SetRequired(string original, bool required)
    {
        original = original ?? "";
        bool marked = original.StartsWith(Required, StringComparison.Ordinal);
        if (marked == required) return original;
        if (!required) return original.Substring(Required.Length);
        return original.Length + Required.Length <= 64000 ? Required + original : null;
    }

    static string[] ParseHeader(string original)
    {
        if (!original.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        int end = original.IndexOf('\n');
        if (end < 0) end = original.Length;
        if (end > 260) return null;
        string[] fields = original.Substring(Prefix.Length, end - Prefix.Length).TrimEnd('\r').Split('|');
        if (fields.Length != 8 && fields.Length != 11) return null;
        for (int i = 0; i < 7; i++)
            if (!long.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) || n <= 0) return null;
        if (fields.Length == 8) return fields[7] == "U" || fields[7] == "N" ? fields : null;
        if (fields[7] != "V") return null;
        for (int i=8;i<11;i++)
            if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                || double.IsNaN(n) || double.IsInfinity(n)) return null;
        return fields;
    }

    internal static bool OtherPublisherIsLive(string original, long identity, long now)
    {
        var fields = ParseHeader(original);
        if (fields == null) return false;
        long stamp = long.Parse(fields[6], CultureInfo.InvariantCulture);
        return long.Parse(fields[3], CultureInfo.InvariantCulture) != identity
            && stamp >= now - TimeSpan.TicksPerSecond && stamp <= now + 2 * TimeSpan.TicksPerSecond;
    }

    // A remote can also contain third-party settings. Never truncate, repair or reorder them.
    internal static string Replace(string original, string fields)
    {
        original = original ?? "";
        if (original.Length > 4096 || original.IndexOf("\n"+Reserved,StringComparison.Ordinal)>=0) return null;
        string rest = original;
        if (original.StartsWith(Reserved,StringComparison.Ordinal))
        {
            if (ParseHeader(original) == null) return null;
            int end = original.IndexOf('\n');
            rest = end < 0 ? "" : original.Substring(end+1);
        }
        string updated = Prefix + fields + "\n" + rest;
        return updated.Length <= 4096 ? updated : null;
    }
}
