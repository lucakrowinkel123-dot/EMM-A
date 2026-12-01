using System;
using System.Collections.Generic;
using System.Globalization;
using VRage.Game.ModAPI.Ingame.Utilities;

sealed class StationDelivery
{
    public readonly string Carrier, Nonce;
    public readonly long Sequence, Asteroids;
    public StationDelivery(string carrier, long sequence, string nonce, long asteroids)
    { Carrier = carrier; Sequence = sequence; Nonce = nonce; Asteroids = asteroids; }

    public bool Valid()
    {
        if (string.IsNullOrEmpty(Carrier) || Carrier.Length > 96 || Sequence <= 0 || Asteroids < 0
            || Nonce == null || Nonce.Length != 32) return false;
        foreach (char c in Nonce)
            if ((c < '0' || c > '9') && (c < 'a' || c > 'f')) return false;
        foreach (char c in Carrier)
            if (c < ' ' || c == '|' || c == '\u007f') return false;
        return Carrier.Trim() == Carrier;
    }

    public bool Same(StationDelivery other)
    {
        return other != null && Carrier.Equals(other.Carrier, StringComparison.OrdinalIgnoreCase)
            && Sequence == other.Sequence && Nonce == other.Nonce && Asteroids == other.Asteroids;
    }

    public string Encode()
    {
        return Carrier + "|" + Sequence.ToString(CultureInfo.InvariantCulture)
            + "|" + Nonce + "|" + Asteroids.ToString(CultureInfo.InvariantCulture);
    }

    public static StationDelivery Decode(string text)
    {
        string[] fields = text.Split('|');
        long sequence, asteroids;
        if (fields.Length != 4 || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out sequence)
            || !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out asteroids)) return null;
        var delivery = new StationDelivery(fields[0], sequence, fields[2], asteroids);
        return delivery.Valid() ? delivery : null;
    }
}

sealed class StationAccounting
{
    const string Ledger = "StationLedger", StockSection = "StationStock";
    readonly Dictionary<string, StationDelivery> receipts = new Dictionary<string, StationDelivery>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, long> Stock = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    public long Asteroids { get; private set; }

    public string Status(StationDelivery delivery)
    {
        if (!delivery.Valid()) return "invalid";
        StationDelivery prior;
        if (!receipts.TryGetValue(delivery.Carrier, out prior)) return receipts.Count < 5 ? "new" : "full";
        if (delivery.Sequence < prior.Sequence) return "expired";
        if (delivery.Sequence == prior.Sequence) return prior.Same(delivery) ? "committed" : "conflict";
        return "new";
    }

    public bool Commit(StationDelivery delivery, Dictionary<string, long> received)
    {
        string status = Status(delivery);
        if (status == "committed") return true;
        if (status != "new" || long.MaxValue - Asteroids < delivery.Asteroids || received.Count > 64) return false;
        var next = new Dictionary<string, long>(Stock, StringComparer.OrdinalIgnoreCase);
        foreach (var item in received)
        {
            long prior;
            next.TryGetValue(item.Key, out prior);
            if (!ValidType(item.Key) || item.Value <= 0 || long.MaxValue - prior < item.Value) return false;
            next[item.Key] = prior + item.Value;
        }
        if (next.Count > 64) return false;
        foreach (var item in next) Stock[item.Key] = item.Value;
        Asteroids += delivery.Asteroids;
        receipts[delivery.Carrier] = delivery;
        return true;
    }

    public void Write(MyIni ini)
    {
        ini.Set(Ledger, "version", 1);
        ini.Set(Ledger, "asteroids", Asteroids);
        int index = 0;
        foreach (var item in receipts.Values) ini.Set(Ledger, "receipt" + index++, item.Encode());
        ini.Set(Ledger, "count", index);
        WriteStock(ini, StockSection, Stock);
    }

    public static void WriteStock(MyIni ini, string section, Dictionary<string, long> stock)
    {
        foreach (var item in stock) ini.Set(section, item.Key, item.Value);
    }

    public static bool TryRead(MyIni ini, out StationAccounting book)
    {
        book = new StationAccounting();
        int count = ini.Get(Ledger, "count").ToInt32(-1);
        book.Asteroids = ini.Get(Ledger, "asteroids").ToInt64(-1);
        if (ini.Get(Ledger, "version").ToInt32() != 1 || book.Asteroids < 0 || count < 0 || count > 5
            || !ReadStock(ini, StockSection, book.Stock)) return false;
        for (int i = 0; i < count; i++)
        {
            var receipt = StationDelivery.Decode(ini.Get(Ledger, "receipt" + i).ToString());
            if (receipt == null || receipt.Asteroids > book.Asteroids || book.receipts.ContainsKey(receipt.Carrier)) return false;
            book.receipts.Add(receipt.Carrier, receipt);
        }
        return true;
    }

    public static bool ReadStock(MyIni ini, string section, Dictionary<string, long> stock)
    {
        var keys = new List<MyIniKey>();
        ini.GetKeys(section, keys);
        if (keys.Count > 64) return false;
        foreach (var key in keys)
        {
            long amount = ini.Get(key).ToInt64(-1);
            if (amount <= 0 || !ValidType(key.Name) || stock.ContainsKey(key.Name)) return false;
            stock.Add(key.Name, amount);
        }
        return true;
    }

    public static bool ValidType(string type)
    {
        if (string.IsNullOrEmpty(type) || type.Length > 120 || !(type.StartsWith("MyObjectBuilder_Ore/", StringComparison.Ordinal)
            || type.StartsWith("MyObjectBuilder_Ingot/", StringComparison.Ordinal))) return false;
        int slash = type.IndexOf('/');
        if (slash == type.Length - 1) return false;
        for (int i = slash + 1; i < type.Length; i++)
        {
            char c = type[i];
            if (c < ' ' || c == '\u007f' || c == '=' || c == '|' || c == '[' || c == ']' || c == ';') return false;
        }
        return true;
    }
}

static class StationTransferDelta
{
    // Both sides must independently establish the exact same forward movement.
    public static long Read(long beforeSource, long beforeDestination, long source, long destination)
    {
        if (source < 0 || beforeDestination < 0 || source > beforeSource || destination < beforeDestination) return -1;
        long taken = beforeSource - source;
        return taken == destination - beforeDestination ? taken : -1;
    }
}
