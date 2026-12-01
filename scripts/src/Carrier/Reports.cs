IMyTextPanel reportLcd;
MiningReportData asteroidReport = new MiningReportData();
MiningReportData miningTotals = new MiningReportData();
string reportMission = "";
long reportAsteroid;
int reportCompleted;
bool reportVisible, reportFrozen, finishAndHold;
int reportRefreshTicks = 43;
int reportTotalsScroll;
readonly MiningReportRotation reportPages = new MiningReportRotation();
double reportApproachSeconds;
Vector3D reportPark, reportBoxMin, reportBoxMax;
bool reportHasBox;
Vector3D plannedReportBoxMin, plannedReportBoxMax;
bool plannedReportHasBox;
bool reportParked, reportCompletionCounted, reportTimeDirty;
string reportLastText;
string reportLastNativeText;
IMyTextPanel reportLastPanel;

void InitializeReportLcd()
{
    if (reportLcd == null) return;
    reportLastText = null;
    reportLastNativeText = null;
    reportLastPanel = null;
    reportLcd.ContentType = ContentType.TEXT_AND_IMAGE;
    reportLcd.Font = "Debug";
    reportLcd.FontSize = 1.225f;
    reportLcd.TextPadding = 0f;
    reportLcd.Alignment = TextAlignment.LEFT;
}
bool ShowFinishAndHold()
{
    return fullAutoEnabled && emma3ActiveEntityId != 0 &&
        (emma3MissionState == Emma3MissionState.WaitingStationary
        || emma3MissionState == Emma3MissionState.WaitingMiner
        || emma3MissionState == Emma3MissionState.WaitingHangarDeploy);
}
int FinishAndHoldIndex() { return ShowContinueMenuItem() || ShowRecallMinerMenuItem() ? 4 : 3; }
void StartAsteroidReport(bool show = true)
{
    if (reportMission != emma3MissionId)
    {
        MyIni bridge;
        if (TryReadEmma3Bridge(out bridge))
            plannedReportHasBox = TryParseV3(bridge.Get("EMMA3", "asteroidBoxMin").ToString(""), out plannedReportBoxMin)
                && TryParseV3(bridge.Get("EMMA3", "asteroidBoxMax").ToString(""), out plannedReportBoxMax);
        reportMission = emma3MissionId;
        reportAsteroid = emma3ActiveEntityId;
        asteroidReport = new MiningReportData();
        asteroidReport.Travel = reportApproachSeconds;
        asteroidReport.Elapsed = reportApproachSeconds;
        reportParked = true;
        reportCompletionCounted = false;
        reportApproachSeconds = 0;
        reportFrozen = false;
        reportPark = GetControlledPosition();
        reportHasBox = plannedReportHasBox;
        reportBoxMin = plannedReportBoxMin;
        reportBoxMax = plannedReportBoxMax;
    }
    if (show) reportVisible = true;
    MarkProgressStateDirty();
}

void CompleteAsteroidReport()
{
    if (reportMission != emma3MissionId || reportCompletionCounted) return;
    reportCompletionCounted = true;
    reportCompleted++;
    MarkProgressStateDirty();
    // Parked time continues through servicing/Finish & Hold until actual departure.
}

void StopParkedReportClock()
{
    if (!reportParked) return;
    reportParked = false;
    reportFrozen = true;
    reportTimeDirty = true;
    MarkProgressStateDirty();
}

void ResetMiningReports()
{
    string receipt = miningTotals.DeliveryReceipt.Length > 0 ? miningTotals.DeliveryReceipt : asteroidReport.DeliveryReceipt;
    miningTotals = new MiningReportData { DeliveryReceipt = receipt };
    asteroidReport = new MiningReportData { DeliveryReceipt = asteroidReport.DeliveryReceipt };
    reportCompleted = 0;
    reportApproachSeconds = 0;
    reportTotalsScroll = 0;
    reportTimeDirty = false;
    // Preserve the active park/completion identity; reset is not a new mission.
    MarkProgressStateDirty();
}
void UpdateMiningReports()
{
    Vector3D position = GetControlledPosition();
    bool leftPark = Vector3D.DistanceSquared(position, reportPark) > 25;
    bool autoRunning = fullAutoEnabled && !scriptPaused && !cockpitAbortPaused;
    if (leftPark) StopParkedReportClock();
    else if (reportFrozen && autoRunning && !reportCompletionCounted && emma3MissionState == Emma3MissionState.WaitingMiner
        && reportAsteroid != 0 && reportAsteroid == emma3ActiveEntityId && reportMission == emma3MissionId)
    {
        // A hold can outlive a recompile. Count only future parked time for the same mining job.
        reportParked = true;
        reportFrozen = false;
        MarkProgressStateDirty();
    }
    if (reportParked)
    {
        asteroidReport.Mining += secondsPerTick;
        asteroidReport.Elapsed += secondsPerTick;
        miningTotals.Mining += secondsPerTick;
    }
    if (autoRunning || reportParked)
    {
        miningTotals.Elapsed += secondsPerTick;
        if (emma3MissionState == Emma3MissionState.FlyingCarrierRoute)
        {
            reportApproachSeconds += secondsPerTick;
            miningTotals.Travel += secondsPerTick;
        }
        reportTimeDirty = true;
    }
    if (reportVisible && leftPark
        && (!reportHasBox || new BoundingBoxD(reportBoxMin, reportBoxMax).Contains(position) == ContainmentType.Disjoint))
    {
        reportVisible = false;
        MarkProgressStateDirty();
    }
    reportRefreshTicks -= UpdateTickDelta();
    if (reportRefreshTicks > 0) return;
    reportRefreshTicks = 300;
    if (reportTimeDirty)
    {
        reportTimeDirty = false;
        MarkProgressStateDirty();
    }
    UpdateReportLcd();
}
bool UpdateLegacyReportPage()
{
    return reportPages.Update(Runtime.LifetimeTicks, fullAutoEnabled, emma3MissionState,
        reportVisible, reportAsteroid, emma3ActiveEntityId);
}

void UpdateReportLcd()
{
    if (reportLcd == null) return;
    UpdateLegacyReportPage();
    int nextScroll = reportTotalsScroll;
    string text = reportPages.Render(shipNames.Carrier, asteroidReport, miningTotals, reportAsteroid, reportCompleted, ref nextScroll);
    if (!string.Equals(reportLastText, text, StringComparison.Ordinal))
    {
        reportLastText = text;
        UpdatePluginLcdPayload(pluginLcdMainText, text);
    }
    if (!PluginLcdTakeoverActive() && (reportLastPanel != reportLcd || !string.Equals(reportLastNativeText, text, StringComparison.Ordinal)))
    {
        if (!TryClaimCarrierHeavyWork()) return;
        if (reportLcd.WriteText(text, false))
        {
            reportLastNativeText = text;
            reportLastPanel = reportLcd;
        }
    }
    reportTotalsScroll = nextScroll;
}
void SaveMiningReports(MyIni ini, string section)
{
    ini.Set(section, "reportMission", reportMission);
    ini.Set(section, "reportAsteroid", reportAsteroid);
    ini.Set(section, "reportCompleted", reportCompleted);
    ini.Set(section, "reportVisible", reportVisible);
    ini.Set(section, "reportFrozen", reportFrozen);
    ini.Set(section, "finishAndHold", finishAndHold);
    ini.Set(section, "asteroidReport", asteroidReport.Encode());
    ini.Set(section, "miningTotals", miningTotals.Encode());
    ini.Set(section, "reportApproachSeconds", NumberR(reportApproachSeconds));
    SetCarrierProgressVector(ini, section, 6, reportPark, false);
    ini.Set(section, "reportHasBox", reportHasBox);
    SetCarrierProgressVector(ini, section, 7, reportBoxMin, false);
    SetCarrierProgressVector(ini, section, 8, reportBoxMax, false);
    ini.Set(section, "reportTimingVersion", 2);
    ini.Set(section, "reportParked", reportParked);
    ini.Set(section, "reportCompletionCounted", reportCompletionCounted);
}
void LoadMiningReports(MyIni ini)
{
    reportMission = StateString(ini, "reportMission", "");
    long.TryParse(StateString(ini, "reportAsteroid", "0"), out reportAsteroid);
    int.TryParse(StateString(ini, "reportCompleted", "0"), out reportCompleted);
    reportVisible = StateBool(ini, "reportVisible", false);
    reportFrozen = StateBool(ini, "reportFrozen", false);
    finishAndHold = StateBool(ini, "finishAndHold", false);
    asteroidReport = MiningReportData.Decode(StateString(ini, "asteroidReport", ""));
    miningTotals = MiningReportData.Decode(StateString(ini, "miningTotals", ""));
    MiningReportData.Number(StateString(ini, "reportApproachSeconds", "0"), out reportApproachSeconds);
    TryParseV3(StateString(ini, "reportPark", ""), out reportPark);
    reportHasBox = StateBool(ini, "reportHasBox", false);
    TryParseV3(StateString(ini, "reportBoxMin", ""), out reportBoxMin);
    TryParseV3(StateString(ini, "reportBoxMax", ""), out reportBoxMax);
    reportCompletionCounted = StateBool(ini, "reportCompletionCounted", reportFrozen);
    reportParked = StateBool(ini, "reportParked", reportVisible && Vector3D.DistanceSquared(GetControlledPosition(), reportPark) <= 25);
    if (reportParked) reportFrozen = false; // .48 upgrades keep totals and resume only future parked time.
    reportTimeDirty = false;
}

class MiningReportRotation
{
    const int PageTicks = 15 * 60;
    long startTick = -1;
    int page, restoredElapsed;
    bool currentTime;
    readonly List<string> reportOreNames = new List<string>();
    readonly List<string> oreRows = new List<string>();
    readonly StringBuilder builder = new StringBuilder(512);
    MiningReportData oreSource;
    long oreRevision = -1;

    public bool Update(long tick, bool autoEnabled, Emma3MissionState phase,
                       bool reportVisible, long reportAsteroid, long activeAsteroid)
    {
        if (startTick < 0 || tick < startTick) startTick = tick;
        int nextPage = CaptureElapsed(tick) / PageTicks;
        bool showCurrentTime = reportVisible && reportAsteroid != 0 && phase != Emma3MissionState.FlyingCarrierRoute
            && (!autoEnabled || activeAsteroid == reportAsteroid);
        bool changed = nextPage != page || (nextPage == 0 && currentTime != showCurrentTime);
        page = nextPage;
        currentTime = showCurrentTime;
        return changed;
    }

    public int CaptureElapsed(long tick)
    {
        return (int)((restoredElapsed + (startTick < 0 || tick < startTick ? 0 : tick - startTick)) % (3 * PageTicks));
    }

    public void RestoreElapsed(int elapsed)
    {
        restoredElapsed = elapsed >= 0 && elapsed < 3 * PageTicks ? elapsed : 0;
        startTick = -1;
    }

    public string Render(string carrier, MiningReportData asteroid, MiningReportData totals,
                         long asteroidId, int completed, ref int oreScroll)
    {
        builder.Clear();
        builder.Append(' ').Append(carrier).AppendLine(page == 0 ? " | Time" : page == 1 ? " | Ore totals" : " | Asteroid total");
        builder.AppendLine("—————————————————");
        int rows = 0;
        MiningReportData time = currentTime ? asteroid : totals;
        if (page == 0)
        {
            builder.Append("   Travelling: ").AppendLine(Duration(time.Travel));
            builder.Append("   Mining: ").AppendLine(Duration(time.Mining));
            rows = 2;
        }
        else if (page == 1)
        {
            PrepareOreRows(totals);
            int scroll = oreRows.Count <= 9 ? 0 : oreScroll % oreRows.Count;
            rows = Math.Min(9, oreRows.Count);
            for (int i = 0; i < rows; i++) builder.Append("   ").AppendLine(oreRows[(scroll + i) % oreRows.Count]);
            oreScroll = oreRows.Count <= 9 ? 0 : scroll + 1;
        }
        else
        {
            builder.Append("   Asteroids completed: ").AppendLine(completed.ToString());
            rows = 1;
        }
        for (int i = rows; i < 9; i++) builder.AppendLine("   ");
        builder.AppendLine("—————————————————");
        builder.AppendLine(page == 0 ? currentTime ? " Asteroid ID: " + asteroidId : " Total time" : " ");
        builder.AppendLine(page == 0 ? " " + Duration(time.Elapsed) : " ");
        return builder.ToString();
    }

    void PrepareOreRows(MiningReportData data)
    {
        if (oreSource == data && oreRevision == data.OreRevision) return;
        oreRows.Clear();
        reportOreNames.Clear();
        reportOreNames.AddRange(data.Ores.Keys);
        reportOreNames.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (string name in reportOreNames)
            oreRows.Add(name + " " + data.Ores[name].ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.') + " Kg");
        if (oreRows.Count == 0) oreRows.Add("No ore delivered yet");
        oreSource = data;
        oreRevision = data.OreRevision;
    }

    static string Duration(double seconds)
    {
        long value = Math.Max(0, (long)seconds);
        return value >= 3600 ? (value / 3600) + ":" + ((value / 60) % 60).ToString("00") + ":" + (value % 60).ToString("00")
            : (value / 60) + ":" + (value % 60).ToString("00");
    }
}

