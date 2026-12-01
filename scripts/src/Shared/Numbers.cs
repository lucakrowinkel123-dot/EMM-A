string V3ToString(Vector3D v)
{
    return v.X.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
        + ":" + v.Y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
        + ":" + v.Z.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

string DirectionToString(Vector3D v)
{
    return v.X.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)
        + ":" + v.Y.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)
        + ":" + v.Z.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);
}

string Number2(double value)
{
    return value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

string Number3(double value)
{
    return value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
}

string NumberR(double value)
{
    return value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}

bool TryParseNumber(string text, out double value)
{
    return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
        && !double.IsNaN(value) && !double.IsInfinity(value);
}

bool TryParseV3(string s, out Vector3D v)
{
    v = Vector3D.Zero;
    if (string.IsNullOrWhiteSpace(s))
        return false;
    string[] p = s.Split(':');
    if (p.Length != 3)
        return false;
    double x, y, z;
    if (!TryParseNumber(p[0], out x) || !TryParseNumber(p[1], out y) || !TryParseNumber(p[2], out z))
        return false;
    v = new Vector3D(x, y, z);
    return true;
}
