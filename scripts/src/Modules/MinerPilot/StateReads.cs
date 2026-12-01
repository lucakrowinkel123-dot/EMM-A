double OwnedNumber(MyIni ini, int index, double fallback)
{ double value; return TryParseNumber(StateString(ini, _minerSaveKeys[index], NumberR(fallback)), out value) ? value : fallback; }
double OwnedMinimum(MyIni ini, int index, double fallback, double minimum)
{ double value; return TryParseNumber(StateString(ini, _minerSaveKeys[index], NumberR(fallback)), out value) ? Math.Max(minimum, value) : fallback; }
double OwnedClamped(MyIni ini, int index, double fallback, double minimum, double maximum)
{ double value; return TryParseNumber(StateString(ini, _minerSaveKeys[index], NumberR(fallback)), out value) ? MathHelper.Clamp(value, minimum, maximum) : fallback; }
Vector3D OwnedVector(MyIni ini, int index, Vector3D fallback)
{ Vector3D value; return TryParseV3(StateString(ini, _minerSaveKeys[index], V3ToString(fallback)), out value) ? value : fallback; }
int OwnedInteger(MyIni ini, int index, int fallback)
{ int value; return int.TryParse(StateString(ini, _minerSaveKeys[index], fallback.ToString()), out value) ? value : fallback; }
