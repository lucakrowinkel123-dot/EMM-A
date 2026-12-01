// The UI owns presentation and drafts. Commander authorizes every mission action.
class CarrierUi {
readonly Program uiHost;
ShipNames shipNames { get { return uiHost.shipNames; } }
string Ca(string suffix) { return shipNames.Ca(suffix); }
string Mi(string suffix) { return shipNames.Mi(suffix); }
IMyProgrammableBlock Me { get { return uiHost.Me; } }
IMyGridTerminalSystem GridTerminalSystem { get { return uiHost.GridTerminalSystem; } }
IMyGridProgramRuntimeInfo Runtime { get { return uiHost.Runtime; } }
void Echo(string text) { uiHost.Echo(text); }
public CarrierUi(Program host) {
 uiHost=host;
 carrierLcd=GridTerminalSystem.GetBlockWithName(carrierLcdName) as IMyTextPanel;
 reportLcd=GridTerminalSystem.GetBlockWithName(Ca("LCD Report")) as IMyTextPanel;
 if (reportLcd == null) uiHost.ScriptLog("Optional " + Ca("LCD Report") + " not found.");
 carrierResourcesTimer=GridTerminalSystem.GetBlockWithName(Ca("Resources")) as IMyTimerBlock;
 itemsTimer=GridTerminalSystem.GetBlockWithName(Ca("Items")) as IMyTimerBlock;
 hangarBlock=GridTerminalSystem.GetBlockWithName(hangarBlockName);
 LoadCarrierItems(); InitializeReportLcd(); RefreshCachedCarrierDimensions();
}
string carrierRemoteName { get { return Ca("Remote Control"); } }


string carrierPbTag { get { return Ca("Prog. Block (Commander)"); } }


double maxSpeed = 500;

double arrivalTolerance = 2.5;


double orientationToleranceDeg = 1.0;


// Storage owns recovery snapshots; these timers are optional INI mirrors.

string stateIniTimerTag { get { return Ca("INI Core"); } }


string stateRouteTimerTag { get { return Ca("INI Route"); } }


string stateReportsTimerTag { get { return Ca("INI Reports"); } }


string oreNameTimerTag { get { return Ca("Ores"); } } // exact name of timer storing ore P/Y/U/X rows


string carrierLcdName { get { return Ca("LCD Main"); } }


string emma3BridgeTimerName { get { return Ca("Plugin Bridge"); } }


string emma3CompletedAsteroidsTimerName { get { return Ca("Asteroid IDs"); } }


string hangarBlockName { get { return Ca("Hangar - A"); } }


string hangarManagerTimerName { get { return Ca("HangarManager"); } }


double emma3SearchRadius = 50000;


double emma3ParkingHeight = 400;

double emma3PlaneClearance = 25;

double emma3TravelClearance = 75;

bool emma3Visualization = true;

bool emma3AllowMovement = false; // v0.1 safety default


bool emma3ScriptLogging = true;


bool emma3AllowSeatExitDuringMining = true;


bool emma3IceReserveEnabled = false;


double emma3IceReserveMillionLiters = 1;


bool emma3PluginOreTransfer = true;


bool emma3PluginPowerTransitions = true;


bool emma3PluginRemoteLink = true;


bool emma3PluginLcdOutput = true;


bool emma3ItemsMode = false;


string emma3EnabledItems = "";


IMyTimerBlock itemsTimer;


List<string> itemNames = new List<string>();


List<string> itemBlueprints = new List<string>();


string itemsMenuError = "";


string emma3ProductionStatus = "";


double minerStandardDepth = 30.0;


double minerLaneWidth = 17.5;


double minerLaneHeight = 12.5;


double minerForwardSpeed = 0.7;


double minerReturnSpeed = 2.5;


bool minerAutoServiceEnabled = true;


double minerAutoServiceCargoPercent = 90.0;


double minerAutoServiceHydrogenPercent = 20.0;


bool minerStopAtOnePercentFuel = true;


double minerRouteStartExtra = 0.0;


bool minerMergeAssistedDocking = false;


bool minerHangarEnabled = false;
int minerUseCount = 1;


double shortRangeDistanceMeters = 50000;


double cruiseOffsetMeters = 2000;


double thrustLimitKn = 5000000;
double thrustBackwardKn = 5000000;


double thrustUsePercent = 80;


double accelerationLimit = 2.0;


bool turnTestEnabled = true;


// =============================================




IMyTextPanel carrierLcd;







Vector3D targetPosition = Vector3D.Zero;


double measuredFlipSeconds = 0;


double measuredFlipMass = 0;


int runtime = 0;


string carrierLcdLastText = "";


string carrierLcdLastNativeText = "";


string pluginLcdMainText = "";


string pluginLcdReportText = "";


int pluginLcdHeartbeatAgeTicks = int.MaxValue;


bool pluginLcdReady = false;


StringBuilder _lcdSb = new StringBuilder(1024);


string _lcdPluginStateText;


string _lcdPluginMessageText;


string _lcdMinerStatusText;


int _lcdPluginStateHash;


int _lcdPluginMessageHash;


int _lcdMinerStatusHash;


int lcdRefreshIntervalTicks = 60;
public int RefreshIntervalTicks { get { return lcdRefreshIntervalTicks; } }


const int lcdRefreshMinTicks = 60;


int carrierLcdStateFingerprint = int.MinValue;


int caMenuIndex = 0;
int selectorFirstRow;


int caBehaviorPage = 0;


int caMinerBehaviorPage = 0;


bool caEditingValue = false;

bool caRefineryReorderArmed = false;

bool caRefineryOreMoving = false;

int caRefineryMoveOriginalIndex = -1;

int caEditingIndex = -1;

double caEditValue = 0;


double caThrustEditLimitKn = 0;
double caThrustEditBackwardKn = 0;


double caThrustEditUsePercent = 0;


int caThrustStepIndex = 5;


double cachedCarrierShipHeight = 0;


double cachedCarrierShipWidth = 0;


double cachedCarrierShipLength = 0;


double cachedCarrierHydrogenPercent = -1;


double cachedCarrierCargoPercent = -1;


int carrierInfoRefreshTicks = 0;


const int carrierInfoRefreshIntervalTicks = 300;


IMyTimerBlock carrierResourcesTimer;




CaLcdMenu caLcdMenu = CaLcdMenu.Main;


const double minerContactTimeoutSeconds = 60;

bool fullAutoEnabled = false;




Emma3MissionState emma3MissionState = Emma3MissionState.None;




ManualHangarCycleState manualHangarCycleState = ManualHangarCycleState.None;


IMyTerminalBlock hangarBlock;


long emma3ActiveEntityId = 0;


string emma3PluginState = "idle";
string fleetRecoveryHold;
string currentAsteroidOres = "";
bool completionRecorded;
int asteroidsScanned = -1, surveyPulse = -1, lastSurveyTick = -1;


string emma3PluginMessage = "waiting for plugin";


bool emma3ContinueAvailable = false;


int emma3CompletedCount = 0;


List<Vector3D> emma3CarrierRoutePositions = new List<Vector3D>();


int emma3CarrierRouteIndex = 0;
double waypointRemainingMeters = -1;


int fullAutoEnableStationaryTicks = 0;


IMyTextPanel reportLcd;


MiningReportData asteroidReport = new MiningReportData();


MiningReportData miningTotals = new MiningReportData();


long reportAsteroid;


int reportCompleted;


bool reportVisible;


bool finishAndHold;


int reportTotalsScroll;
readonly MiningReportRotation reportPages = new MiningReportRotation();




string reportLastText;


string reportLastNativeText;


IMyTextPanel reportLastPanel;






string _lcdHangarInventoryData;


string _lcdHangarContentsLabel = "Unknown";




List<CarrierOreRow> _carrierOreRows = new List<CarrierOreRow>();


string[] _carrierOreLines = new string[0];


string _carrierOreRaw;


string _carrierOreDisplayedRaw;

string _carrierOreMoveOriginalRaw, _carrierOreMoveStaged;

// BEGIN INTERNAL PERSISTENCE

// Storage always owns a complete checkpoint. Timers are optional inspectable

// mirrors, never the commit record. Length-prefixed parts avoid duplicating INI

// sections and preserve existing multiline values without escaping/reparsing.

bool timerPersistenceEnabled = false;


bool carrierLcdConfigured;
MinerSlot uiMiner = new MinerSlot();
readonly List<MinerSlot> uiFleet = new List<MinerSlot>();
int uiSelectedMiner;
string uiMission = "";
string uiActions = "";


void AdjustCarrierEdit(int direction)
{
    double step = 1.0;
    if (caEditingIndex == 1)
        step = GetCarrierMaxSpeedEditStep(direction);
    else if (caEditingIndex == 2)
        step = 0.1;

    else if (caEditingIndex == 3)

        step = 0.5;

    else if (caEditingIndex == 9)

        step = 500;

    else if (caEditingIndex == 10)

        step = 250;

    else if (caEditingIndex == 11)

        step = 500;

    else if (caEditingIndex == 12)

        step = 5;

    else if (caEditingIndex == 13)

        step = 0.1;

    else if (caEditingIndex == 16)

        step = 1000;

    else if (caEditingIndex == 17)

        step = 25;

    else if (caEditingIndex == 18)

        step = 1;

    else if (caEditingIndex == 19)

        step = 5;

    else if (caEditingIndex == 101)

        step = 2.5;

    else if (caEditingIndex == 102 || caEditingIndex == 103)

        step = 0.5;

    else if (caEditingIndex == 104 || caEditingIndex == 105)

        step = 0.1;

    else if (caEditingIndex == 107 || caEditingIndex == 108)

        step = 2.5;

    else if (caEditingIndex == 109)
        step = 5;
    caEditValue = Math.Max(0, caEditValue + step * direction);
    if (caEditingIndex == 1)
        caEditValue = MathHelper.Clamp(caEditValue, 1, 50000);
    if (caEditingIndex == 25)
        caEditValue = Math.Max(1, Math.Min(1000000, caEditValue));

    if (caEditingIndex == 7)

        caEditValue = Math.Max(lcdRefreshMinTicks, caEditValue);

    else if (caEditingIndex == 9)

        caEditValue = Math.Max(100, caEditValue);

    else if (caEditingIndex == 10)

        caEditValue = Math.Max(100, caEditValue);

    else if (caEditingIndex == 11)

        caEditValue = Math.Max(1, caEditValue);

    else if (caEditingIndex == 12)

        caEditValue = MathHelper.Clamp(caEditValue, 1, 100);

    else if (caEditingIndex == 13)

        caEditValue = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 16)

        caEditValue = MathHelper.Clamp(caEditValue, 1000, 50000);

    else if (caEditingIndex == 17)

        caEditValue = MathHelper.Clamp(caEditValue, 25, 5000);

    else if (caEditingIndex == 18)

        caEditValue = MathHelper.Clamp(caEditValue, 25, 100);

    else if (caEditingIndex == 19)

        caEditValue = MathHelper.Clamp(caEditValue, 10, 1000);

    else if (caEditingIndex == 102 || caEditingIndex == 103 || caEditingIndex == 104 || caEditingIndex == 105)

        caEditValue = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 107 || caEditingIndex == 108)

        caEditValue = MathHelper.Clamp(caEditValue, 0, 100);

    else if (caEditingIndex == 109)

        caEditValue = MathHelper.Clamp(caEditValue, 0, 500);
}



void AdjustCarrierThrustLimitEdit(int direction)
{
    if (caEditingIndex == 11 || caEditingIndex == 201)
        caEditValue = Math.Max(1, caEditValue + GetCarrierThrustStepKn() * direction);
    else if (caEditingIndex == 12)
        caEditValue = MathHelper.Clamp(caEditValue + 5 * direction, 1, 100);
    else if (caEditingIndex == 15)
        caEditValue = MathHelper.Clamp(Math.Round(caEditValue) + direction, 0, GetCarrierThrustStepCount() - 1);
}



void AppendCarrierBehaviorThrustLimitRow(StringBuilder sb, int rowIndex)
{
    bool selected = caMenuIndex == rowIndex;
    sb.Append(selected ? "> " : "-  ");
    sb.AppendLine("Thrust limits (F / B)");
    sb.AppendLine("   " + FormatCompactThrustN(thrustLimitKn * 1000) + " / " + FormatCompactThrustN(thrustBackwardKn * 1000));
}




void AppendCarrierBehaviorToggleRow(StringBuilder sb, string label, int settingIndex, int rowIndex)
{
    bool selected = caMenuIndex == rowIndex;

    bool editSelected = caEditingValue && selected && caEditingIndex == settingIndex;

    if (selected)

        sb.Append(editSelected ? "< " : "> ");

    else

        sb.Append("-  ");

    sb.AppendLine(label);
}



void AppendCarrierBehaviorValueRow(StringBuilder sb, string label, int settingIndex, int rowIndex, string unit, string fmt)

{

    bool selected = caMenuIndex == rowIndex;

    bool editSelected = caEditingValue && selected && caEditingIndex == settingIndex;

    if (selected)

        sb.Append(editSelected ? "< " : "> ");

    else

        sb.Append("-  ");

    sb.Append(label);

    sb.Append(": ");

    sb.Append(GetCarrierValue(settingIndex).ToString(fmt));

    sb.AppendLine(unit);

}




readonly string[] fleetActivityLabels = "mining|servicing|travelling|stored|idle|paused|no contact|lost|preparing|unknown".Split('|');
readonly int[] fleetActivityCounts = new int[10];
void AppendFleetActivitySummary(StringBuilder sb, List<MinerSlot> slots)
{
    for (int i = 0; i < fleetActivityCounts.Length; i++) fleetActivityCounts[i] = 0;
    for (int i = 0; i < slots.Count; i++) fleetActivityCounts[FleetActivityIndex(slots[i])]++;
    bool any = false;
    for (int i = 0; i < fleetActivityCounts.Length; i++)
    {
        if (fleetActivityCounts[i] == 0) continue;
        if (any) sb.Append(" · ");
        sb.Append(fleetActivityCounts[i]).Append(' ').Append(fleetActivityLabels[i]);
        any = true;
    }
    if (!any) sb.Append("No registered miners");
}

int FleetActivityIndex(MinerSlot miner)
{
    if (miner == null) return 9;
    if (miner.FleetLost || (miner.Fleet != null && miner.Fleet.Lost)) return 7;
    if (miner.HangarStored || (miner.Fleet != null && miner.Fleet.StoredBay >= 0)) return 3;
    if (miner.FleetMissing || (miner.Fleet != null && miner.Fleet.Missing)
        || double.IsNaN(miner.StatusAgeSeconds) || double.IsInfinity(miner.StatusAgeSeconds)
        || miner.StatusAgeSeconds >= minerContactTimeoutSeconds) return 6;
    switch (miner.StatusText)
    {
        case "Miner mining": case "Miner ejecting stone": return 0;
        case "Servicing": case "Final service": case "Post-deploy service":
        case "Final unloading": case "Miner powering down": return 1;
        case "Miner returning": case "Miner docking": case "Miner undocking":
        case "Travelling": case "Entering hangar": case "Miner powering up": return 2;
        case "Idle": case "Ready": case "Docked": case "Parked at Dock Pose 2": return 4;
        case "Paused": return 5;
        case "Loading route": case "Checking after deploy": case "Deploying":
        case "Ready to store": case "Storing": return 8;
        default: return 9;
    }
}

void AppendCarrierFooter(StringBuilder sb)

{

    while (CountLines(sb) < 11)

        sb.AppendLine();

    sb.AppendLine("—————————————————");

    sb.Append(" ");

    sb.AppendLine(GetCarrierFooterInfo());

    sb.Append(" ");

    AppendFleetActivitySummary(sb, uiFleet);

}




void AppendCarrierHeader(StringBuilder sb)
{
    if (caLcdMenu == CaLcdMenu.AutonomousMining || caLcdMenu == CaLcdMenu.SelectOres || caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm || caLcdMenu == CaLcdMenu.StopAutoConfirm)
    {
        sb.Append(' ').Append(shipNames.Carrier).AppendLine(" | Auto-mining");
    }
    else if (caLcdMenu == CaLcdMenu.MinerA)
    {
        sb.Append(" EMM-A ").Append(uiMiner.Name).Append(" | Auto ");
        sb.AppendLine(fullAutoEnabled ? "On" : "Off");
    }
    else if (caLcdMenu == CaLcdMenu.MinerOverview)
    {
        sb.Append(" EMM-A Miner | Auto ");
        sb.AppendLine(fullAutoEnabled ? "On" : "Off");
    }
    else if (caLcdMenu == CaLcdMenu.ThrustLimit)
    {
        sb.Append(' ').Append(shipNames.Carrier).AppendLine(" | Thrust limit");
    }
    else
    {
        sb.Append(' ').Append(shipNames.Carrier).Append(" | Auto ");
        sb.AppendLine(fullAutoEnabled ? "On" : "Off");
    }
    sb.AppendLine("—————————————————");
}




readonly List<string> assemblerNames = new List<string>();
readonly List<string> assemblerBlueprints = new List<string>();
string productionDisplayRaw, assemblerDisplay;
int refinerySorterCount = -1;

string SorterCountLabel()
{
    return refinerySorterCount < 0 ? " [sorters ?]" : " [" + refinerySorterCount + " sorters]";
}

string AssemblerMenuMessage()
{
    if (itemsMenuError.Length > 0) return itemsMenuError;
    if (string.IsNullOrEmpty(assemblerDisplay)) return "Waiting for assembler list.";
    return assemblerDisplay.StartsWith("error:") ? assemblerDisplay.Substring(6) : "No assembler recipes available.";
}

void ReadProductionDisplay(string raw)
{
    if (productionDisplayRaw == raw) return;
    productionDisplayRaw = raw;
    var status = new MyIni();
    status.TryParse(raw ?? "");
    refinerySorterCount = status.Get("EMMA3", "refinerySorterCount").ToInt32(-1);
    string value = status.Get("EMMA3", "assemblerItems").ToString("");
    if (assemblerDisplay == value) return;
    assemblerDisplay = value;
    assemblerNames.Clear();
    assemblerBlueprints.Clear();
    if (value.StartsWith("1:"))
    {
        string[] pairs = value.Substring(2).Replace("%0A", "\n").Replace("%25", "%").Split('\n');
        for (int i = 0; i + 1 < pairs.Length; i += 2)
        {
            if (pairs[i].Length == 0 || pairs[i+1].Length == 0) continue;
            assemblerNames.Add(pairs[i]);
            assemblerBlueprints.Add("MyObjectBuilder_BlueprintDefinition/" + pairs[i+1]);
        }
    }
    if (emma3ItemsMode) caMenuIndex = Math.Min(caMenuIndex, 1 + assemblerNames.Count);
}

void AppendCarrierItemRows(StringBuilder sb)

{

    const int firstMenuIndex = 2; // Back and Mode stay visible.
    const int visibleRows = 9 - firstMenuIndex;
    selectorFirstRow = GetSelectorFirstRow(selectorFirstRow, caMenuIndex - firstMenuIndex, assemblerNames.Count, visibleRows);
    int end = Math.Min(assemblerNames.Count, selectorFirstRow + visibleRows);
    for (int i = selectorFirstRow; i < end; i++)
        AppendCarrierMenuRow(sb, "[" + (CarrierItemEnabled(assemblerBlueprints[i]) ? "Y" : "X") + "] " + assemblerNames[i], i + firstMenuIndex, false);

    if (assemblerNames.Count == 0)

        sb.AppendLine("   " + AssemblerMenuMessage());

}




void AppendCarrierMenuRow(StringBuilder sb, string text, int index, bool isBack)

{

    bool selected = caMenuIndex == index;

    bool editSelected = caEditingValue && selected;

    if (selected)

        sb.Append((isBack || editSelected) ? "< " : "> ");

    else

        sb.Append("-  ");

    sb.AppendLine(text);

}




void AppendCarrierOreRows(StringBuilder sb)

{

    RefreshCarrierOreCache();

    _carrierOreDisplayedRaw = _carrierOreRaw;

    if (_carrierOreRaw == null)

    {

        sb.AppendLine("   Ore timer missing.");

        return;

    }



    const int firstMenuIndex = 3; // Back, Mode and Refinery order stay visible.
    const int visibleRows = 9 - firstMenuIndex;
    selectorFirstRow = GetSelectorFirstRow(selectorFirstRow, caMenuIndex - firstMenuIndex, _carrierOreRows.Count, visibleRows);
    int end = Math.Min(_carrierOreRows.Count, selectorFirstRow + visibleRows);
    for (int i = selectorFirstRow; i < end; i++)
    {
        CarrierOreRow row = _carrierOreRows[i];
        int menuIndex = i + firstMenuIndex;
        if (caRefineryOreMoving && caMenuIndex == menuIndex)
            sb.AppendLine("< [" + row.Mode + "] " + row.Name);
        else
            AppendCarrierMenuRow(sb, "[" + row.Mode + "] " + row.Name, menuIndex, false);
    }
}



string AsteroidOresLabel()
{
    const string prefix = "Current: ";
    int valueWidth = 28 - prefix.Length;
    if (emma3ActiveEntityId == 0) return prefix + "No target";
    if (currentAsteroidOres.Length == 0) return prefix + "Unavailable";
    string pretty = currentAsteroidOres.Replace(",", ", ");
    if (pretty.Length <= valueWidth) return prefix + pretty;
    string[] ores = currentAsteroidOres.Split(',');
    string list = "";
    for (int i = 0; i < ores.Length; i++)
    {
        string ore = ores[i];
        switch (ore)
        {
            case "Iron": ore = "Fe"; break;
            case "Nickel": ore = "Ni"; break;
            case "Cobalt": ore = "Co"; break;
            case "Silicon": ore = "Si"; break;
            case "Magnesium": ore = "Mg"; break;
            case "Silver": ore = "Ag"; break;
            case "Gold": ore = "Au"; break;
            case "Uranium": ore = "U"; break;
            case "Platinum": ore = "Pt"; break;
        }
        int remaining = ores.Length - i - 1;
        string suffix = remaining > 0 ? " +" + remaining : "";
        if (list.Length + ore.Length + (i == 0 ? 0 : 1) + suffix.Length > valueWidth)
            return list.Length > 0 ? prefix + list + " +" + (remaining + 1) :
                prefix + ore.Substring(0, Math.Min(ore.Length, valueWidth - 3 - suffix.Length)) + "..." + suffix;
        list += (i == 0 ? "" : " ") + ore;
    }
    return prefix + list;
}

string ShortMiningDetail(string message)
{
    string text = (message ?? "").Replace('\r',' ').Replace('\n',' ').Trim();
    if (text.StartsWith("Hangar operation held: ", StringComparison.Ordinal))
        text = text.Substring("Hangar operation held: ".Length);
    if (text.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 &&
        text.IndexOf("hangar", StringComparison.OrdinalIgnoreCase) >= 0) return "Hangar check timed out";
    if (text.StartsWith("Server contents refresh timed out", StringComparison.OrdinalIgnoreCase)) return "Bay contents check timed out";
    int suffix = text.IndexOf(" in range (", StringComparison.Ordinal);
    if (suffix > 0 && text.StartsWith("Waiting for ", StringComparison.Ordinal)) text = text.Substring(0, suffix);
    if (text.Length <= 28) return text;
    int cut = text.LastIndexOf(' ', 25);
    return text.Substring(0, cut >= 15 ? cut : 25) + "...";
}

void AppendMiningStatus(StringBuilder sb)
{
    string hauling = ReadHaulingStatus();
    if (hauling.Length > 0)
    {
        sb.AppendLine("   State: Hauling");
        sb.AppendLine("   " + ShortMiningDetail(hauling));
        return;
    }
    bool hangarHold = !string.IsNullOrEmpty(fleetRecoveryHold);
    bool surveyLive = lastSurveyTick >= 0 && runtime - lastSurveyTick < 660;
    bool cleared = !hangarHold && emma3PluginState == "aborted"
        && emma3PluginMessage.StartsWith("Hangar operation held: ", StringComparison.Ordinal);
    bool stopped = hangarHold || emma3ContinueAvailable || emma3PluginState == "error"
        || emma3PluginState == "missing" || emma3PluginState == "aborted" && !cleared;
    string state = "Holding", detail = "";
    bool carrierTransit = false;
    if (stopped)
        detail = hangarHold ? fleetRecoveryHold : emma3PluginMessage;
    else if (emma3MissionState == Emma3MissionState.WaitingCompletionAck)
        detail = completionRecorded ? "Securing Miners" : "Recording completion";
    else if (fullAutoEnabled && emma3MissionState == Emma3MissionState.FlyingCarrierRoute)
    {
        state = "Transit";
        detail = "Carrier en route";
        carrierTransit = true;
    }
    else if (fullAutoEnabled && emma3MissionState == Emma3MissionState.WaitingStationary)
    {
        state = "Transit";
        detail = "Settling Carrier";
    }
    else if (fullAutoEnabled && emma3MissionState == Emma3MissionState.WaitingMiner)
    {
        foreach (MinerSlot slot in uiFleet)
        {
            if (slot.FleetLost || slot.FleetMissing || slot.HangarStored || slot.StatusAgeSeconds > 30) continue;
            if (slot.StatusText == "Miner mining")
            {
                state = "Mining";
                detail = "";
                break;
            }
            if (slot.StatusText == "Travelling" || slot.StatusText == "Miner returning"
                || slot.StatusText == "Miner docking" || slot.StatusText == "Miner undocking")
            {
                state = "Transit";
                detail = "Miners in transit";
            }
        }
        if (state == "Holding")
            detail = AllFleetMinersStored() ? "Waiting for deployment" : "Waiting for Miner progress";
    }
    else if (fullAutoEnabled && emma3MissionState == Emma3MissionState.WaitingHangarDeploy)
        detail = "Deploying Miner";
    else if (emma3PluginState == "scanning" && (surveyLive || fullAutoEnabled)
        || emma3PluginState == "waiting_ore" && fullAutoEnabled
        || emma3MissionState == Emma3MissionState.None && surveyLive && (emma3PluginState == "idle" || cleared))
    {
        state = "Surveying";
        if (emma3PluginState == "scanning" || emma3PluginState == "waiting_ore") detail = emma3PluginMessage;
    }
    else if (fullAutoEnabled && (emma3PluginState == "planning" || emma3PluginState == "requested"
        || emma3MissionState == Emma3MissionState.WaitingPlan || emma3MissionState == Emma3MissionState.WaitingMinerPlan))
    {
        state = "Planning";
        if (!cleared && (emma3PluginState == "planning" || emma3PluginState == "requested")) detail = emma3PluginMessage;
    }
    else if (!fullAutoEnabled) detail = "Auto-mining off";
    if (detail.Length == 0 && emma3ItemsMode) detail = emma3ProductionStatus;

    sb.AppendLine("   State: " + state);
    if (!string.IsNullOrWhiteSpace(detail)) sb.AppendLine("   " + ShortMiningDetail(detail));
    if (carrierTransit && emma3CarrierRoutePositions.Count > 0)
    {
        sb.AppendLine("   Waypoint " + Math.Min(emma3CarrierRouteIndex + 1, emma3CarrierRoutePositions.Count) + "/" + emma3CarrierRoutePositions.Count);
        if (waypointRemainingMeters >= 0 && !double.IsInfinity(waypointRemainingMeters))
            sb.Append("   Distance: ").AppendLine(waypointRemainingMeters < 1000
                ? waypointRemainingMeters.ToString("0") + " m"
                : (waypointRemainingMeters / 1000).ToString("0.#").Replace(',', '.') + " km");
    }
    else if (asteroidsScanned >= 0 && (state == "Surveying" || hangarHold && surveyLive))
        sb.AppendLine("   Asteroids Scanned: " + asteroidsScanned);
}

string ReadHaulingStatus()
{
    var timer = FindEmma3BridgeTimer();
    var ini = new MyIni();
    if (timer == null || timer.CubeGrid != Me.CubeGrid || !ini.TryParse(timer.CustomData)) return "";
    if (ini.Get("EMMA3", "homeSecuringFleet").ToBoolean()) return "Securing fleet";
    if (!ini.Get("EMMA3", "homeRunActive").ToBoolean())
        return ini.Get("EMMA3", "homeHandoff").ToBoolean()
            ? ini.Get("EMMA3", "homeRouteState").ToString() == "held" ? ini.Get("EMMA3", "homeRouteMessage").ToString() : "Preparing station route"
            : "";
    var state = ini.Get("EMMA3", "homeRunState").ToString();
    if (state == "Unloading" && ini.Get("EMMA3", "stationTransferMessage").ToString().Length > 0)
        return ini.Get("EMMA3", "stationTransferMessage").ToString();
    return state == "Holding" ? "Held: " + ini.Get("EMMA3", "homeRunHold").ToString() : state;
}

void AppendCarrierRows(StringBuilder sb)
{
    if (caLcdMenu == CaLcdMenu.Main)
    {
        AppendCarrierMenuRow(sb, "Autonomous mining", 0, false);
        AppendCarrierMenuRow(sb, "Miners", 1, false);
        AppendCarrierMenuRow(sb, "Behavior settings", 2, false);
        AppendCarrierMenuRow(sb, "Info", 3, false);
        return;
    }
    AppendCarrierMenuRow(sb, "Back", 0, true);
    if (caLcdMenu == CaLcdMenu.AutonomousMining)
    {
        bool starting = !fullAutoEnabled && fullAutoEnableStationaryTicks > 0
            && (string.IsNullOrEmpty(fleetRecoveryHold) || fleetRecoveryHold.StartsWith("Checking ", StringComparison.Ordinal));
        string fullAutoLabel = "Auto-mining [" + (fullAutoEnabled ? "On" : starting ? "Starting" : "Off") + "]";
        if (starting)
            fullAutoLabel += " " + GetLoadingSymbol();
        AppendCarrierMenuRow(sb, fullAutoLabel, 1, false);
        if (fullAutoEnabled)
            sb.Append("   ").AppendLine(AsteroidOresLabel());
        else
            AppendCarrierMenuRow(sb, "Select ore", 2, false);
        if (ShowContinueMenuItem())
            AppendCarrierMenuRow(sb, "Continue", MiningActionIndex(), false);
        else
        {
            MinerSlot recall = MiningRecallTarget();
            if (recall != null) AppendCarrierMenuRow(sb, (recall.RecallRequested ? "Recall sent: " : "Recall ") + recall.Name, MiningActionIndex(), false);
        }
        if (ShowFinishAndHold())
            AppendCarrierMenuRow(sb, "Finish & Hold [" + (finishAndHold ? "On" : "Off") + "]", FinishAndHoldIndex(), false);
        AppendMiningStatus(sb);
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerOverview)
    {
        for(int i=0;i<uiFleet.Count;i++) {
            MinerSlot slot=uiFleet[i];
            AppendCarrierMenuRow(sb,slot.Name+(slot.FleetToken?" *":"")+(slot.FleetLost?" Lost":slot.FleetMissing?" Missing":""),i+1,false);
            AppendFleetProgress(sb,slot);
        }
        if(uiFleet.Count==0)sb.AppendLine("   No registered miners");
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerA)
    {
        MinerSlot miner = ActiveMiner();
        AppendCarrierMenuRow(sb, MinerActionLabel(miner), 1, false);
        AppendCarrierMenuRow(sb, miner.FleetLost ? "Reported lost" : "Report lost", 2, false);
        sb.Append("   Status: ");
        sb.AppendLine(GetMinerDetailStatus());
        bool readingsAvailable = MinerDetailReadingsAvailable();
        sb.Append("   Cargo: ");
        sb.Append(readingsAvailable ? miner.StatusCargoPercent.ToString("0") : "-");
        sb.AppendLine("%");
        sb.Append("   H2O: ");
        sb.Append(readingsAvailable ? miner.StatusWaterPercent.ToString("0") : "-");
        sb.AppendLine("%");
        AppendMinerHangarContact(sb, GetMinerHangarContentsLabel(), miner, 3);
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerBehaviorSettings)
    {
        AppendCarrierMenuRow(sb, "Next page " + (caMinerBehaviorPage + 1) + "/3 Miner", 1, false);
        sb.AppendLine();
        if (caMinerBehaviorPage == 0)
        {
            AppendCarrierBehaviorValueRow(sb, "Standard depth", 101, 2, " m", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Lane width", 102, 3, " m", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Lane height", 103, 4, " m", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Forward speed", 104, 5, " m/s", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Return speed", 105, 6, " m/s", "0.0");
        }
        else if (caMinerBehaviorPage == 1)
        {
            AppendCarrierBehaviorToggleRow(sb, "Resupply [" + (minerAutoServiceEnabled ? "On" : "Off") + "]", 106, 2);
            AppendCarrierBehaviorValueRow(sb, "Resupply Cargo", 107, 3, "%", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Resupply H2", 108, 4, "%", "0.0");
            AppendCarrierBehaviorValueRow(sb, "Route start extra", 109, 5, " m", "0");
            AppendCarrierBehaviorToggleRow(sb, "Merge docking [" + (minerMergeAssistedDocking ? "On" : "Off") + "]", 110, 6);
            AppendCarrierBehaviorToggleRow(sb, "Stop at 1% fuel [" + (minerStopAtOnePercentFuel ? "On" : "Off") + "]", 112, 7);
        }
        else
        {
            AppendCarrierBehaviorToggleRow(sb, "Hangar storage [" + (minerHangarEnabled ? "On" : "Off") + "]", 111, 2);
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.SelectOres)
    {
        IMyTimerBlock bridge = FindEmma3BridgeTimer();
        ReadProductionDisplay(bridge == null ? "" : bridge.CustomData);
        AppendCarrierMenuRow(sb, emma3ItemsMode ? "Mode: Items" + SorterCountLabel() : "Mode: Ore", 1, false);
        if (emma3ItemsMode)
            AppendCarrierItemRows(sb);
        else
        {
            AppendCarrierMenuRow(sb, "Refinery order" + SorterCountLabel(), 2, false);
            AppendCarrierOreRows(sb);
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.StopAutoConfirm)
    {
        sb.AppendLine("   Turn off Auto-mining?");
        AppendCarrierMenuRow(sb, "Yes, turn off", 1, false);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm)
    {
        sb.AppendLine();
        if (caFullResetSelected)
        {
            sb.AppendLine("   Erase this Carrier's fleet and totals?");
            sb.AppendLine("   Recover Miners and empty bays first.");
            AppendCarrierMenuRow(sb, "Confirm full reset", 1, false);
            return;
        }
        sb.AppendLine("   Stop and clear current paths?");
        sb.AppendLine("   Fleet and totals are kept.");
        AppendCarrierMenuRow(sb, "Confirm soft reset", 1, false);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ThrustLimit)
    {
        AppendCarrierMenuRow(sb, "Save", 1, false);
        sb.AppendLine();
        AppendCarrierThrustLimitValueRow(sb, false);
        AppendCarrierThrustLimitValueRow(sb, true);
        sb.AppendLine();
        AppendCarrierThrustStepRow(sb);
        AppendCarrierThrustUseRow(sb);
        if ((caMenuIndex == 2 || caMenuIndex == 3) && caEditingValue)
            AppendCarrierThrustDirectionPercentRows(sb);
        if (caMenuIndex == 5)
            sb.AppendLine("   Reserve: " + FormatPercent(Math.Max(0, 100 - GetCarrierThrustUseEditPercent())));
        return;
    }
    if (caLcdMenu == CaLcdMenu.BehaviorSettings)
    {
        AppendCarrierMenuRow(sb, "Next page " + (caBehaviorPage + 1) + "/5 Carrier", 1, false);
        sb.AppendLine();
        if (caBehaviorPage == 0)
        {
            AppendCarrierBehaviorValueRow(sb, "Max speed", 1, 2, " m/s", "0");
            AppendCarrierBehaviorValueRow(sb, "Orientation tolerance", 2, 3, " deg", "0.#");
            AppendCarrierBehaviorValueRow(sb, "Arrival tolerance", 3, 4, " m", "0.#");
            AppendCarrierTurnCalibrationRows(sb);
            sb.AppendLine("   Miner limit: 1");
            sb.AppendLine("   Cross-instance coordination: WIP");
        }
        else if (caBehaviorPage == 1)
        {
            AppendCarrierBehaviorValueRow(sb, "LCD refresh", 7, 2, " ticks", "0");
            sb.AppendLine("   Transit: adaptive flip braking");
            AppendCarrierBehaviorValueRow(sb, "Cruise offset", 10, 4, " m", "0");
            AppendCarrierBehaviorThrustLimitRow(sb, 5);
        }
        else if (caBehaviorPage == 2)
        {
            AppendCarrierBehaviorValueRow(sb, "Acceleration limit", 13, 2, " m/s²", "0.0");
            AppendCarrierBehaviorToggleRow(sb, "Allow movement [" + (emma3AllowMovement ? "On" : "Off") + "]", 21, 4);
            AppendCarrierBehaviorToggleRow(sb, "Seat exit mining [" + (emma3AllowSeatExitDuringMining ? "On" : "Off") + "]", 23, 5);
            AppendCarrierBehaviorToggleRow(sb, "Ice reserve [" + (emma3IceReserveEnabled ? "On" : "Off") + "]", 24, 6);
            if (emma3IceReserveEnabled)
                AppendCarrierBehaviorValueRow(sb, "Ice reserve", 25, 7, " million L", "0");
        }
        else if (caBehaviorPage == 3)
        {
            AppendCarrierBehaviorValueRow(sb, "Search radius", 16, 2, " m", "0");
            AppendCarrierBehaviorValueRow(sb, "Parking height", 17, 3, " m", "0");
            AppendCarrierBehaviorValueRow(sb, "Plane clearance", 18, 4, " m", "0");
            AppendCarrierBehaviorValueRow(sb, "Travel clearance", 19, 5, " m", "0");
            AppendCarrierBehaviorToggleRow(sb, "Visualization [" + (emma3Visualization ? "On" : "Off") + "]", 20, 6);
            AppendCarrierBehaviorToggleRow(sb, "Script logging [" + (emma3ScriptLogging ? "On" : "Off") + "]", 22, 7);
        }
        else if (caBehaviorPage == 4)
        {
            AppendCarrierBehaviorToggleRow(sb, "Plugin ore transfer [" + (emma3PluginOreTransfer ? "On" : "Off") + "]", 26, 2);
            AppendCarrierBehaviorToggleRow(sb, "Plugin power transitions [" + (emma3PluginPowerTransitions ? "On" : "Off") + "]", 27, 3);
            AppendCarrierBehaviorToggleRow(sb, "Plugin remote link [" + (emma3PluginRemoteLink ? "On" : "Off") + "]", 28, 4);
            AppendCarrierBehaviorToggleRow(sb, "Plugin LCD output [" + (emma3PluginLcdOutput ? "On" : "Off") + "]", 29, 5);
            AppendCarrierBehaviorToggleRow(sb, "Timer persistence [" + (timerPersistenceEnabled ? "On" : "Off") + "]", 30, 6);
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.Info)
    {
        sb.AppendLine("   Length: " + cachedCarrierShipLength.ToString("0.0") + " m");
        sb.AppendLine("   Width / Height: " + cachedCarrierShipWidth.ToString("0.0") + " / " + cachedCarrierShipHeight.ToString("0.0") + " m");
        if (cachedCarrierHydrogenPercent < 0)
            sb.AppendLine("   Resource telemetry: Missing");
        else
        {
            sb.AppendLine("   Hydrogen: " + cachedCarrierHydrogenPercent.ToString("0.0") + "%");
            if (cachedCarrierCargoPercent >= 0)
                sb.AppendLine("   Cargo: " + cachedCarrierCargoPercent.ToString("0.0") + "%");
        }
        sb.AppendLine("   Plan: " + GetEmma3PluginStateLabel(emma3PluginState));
        AppendCarrierMenuRow(sb, "Soft reset / Recover", 1, false);
        AppendCarrierMenuRow(sb, "Full reset", 2, false);
        sb.AppendLine("   " + emma3CompletedCount + " completed entity IDs.");
    }
}




void AppendCarrierThrustDirectionPercentRows(StringBuilder sb)
{
    bool backward = caMenuIndex == 3;
    sb.Append("   Of available thrust: ");
    sb.AppendLine(FormatThrustRatioPercent(GetCarrierThrustLimitEditKn(backward) * 1000, backward ? uiHost.lcdForwardThrust : uiHost.lcdBackwardThrust));
}




void AppendCarrierThrustLimitValueRow(StringBuilder sb, bool backward)
{
    bool selected = caMenuIndex == (backward ? 3 : 2);
    bool editSelected = caEditingValue && selected && caEditingIndex == (backward ? 201 : 11);
    if (selected)
        sb.Append(editSelected ? "< " : "> ");
    else
        sb.Append("-  ");
    sb.Append(backward ? "B " : "F ");
    sb.Append(FormatWholeNumberWithCommas(GetCarrierThrustLimitEditKn(backward)));
    sb.AppendLine(" kN");
}




void AppendCarrierThrustStepRow(StringBuilder sb)
{
    bool selected = caMenuIndex == 4;
    bool editSelected = caEditingValue && selected && caEditingIndex == 15;
    if (selected)
        sb.Append(editSelected ? "< " : "> ");
    else
        sb.Append("-  ");
    sb.Append("Step: ");
    sb.AppendLine(GetCarrierThrustStepLabel(GetCarrierThrustStepEditIndex()));
}




void AppendCarrierThrustUseRow(StringBuilder sb)
{
    bool selected = caMenuIndex == 5;
    bool editSelected = caEditingValue && selected && caEditingIndex == 12;
    if (selected)
        sb.Append(editSelected ? "< " : "> ");
    else
        sb.Append("-  ");
    sb.Append("Thrust use: ");
    sb.Append(FormatPercent(GetCarrierThrustUseEditPercent()));
    sb.AppendLine();
}



void AppendCarrierTurnCalibrationRows(StringBuilder sb)
{
    sb.Append("   Turn test: ");
    sb.AppendLine(IsCruiseTurnMeasurementValid() ? "Ready" : "Needed");
    sb.Append("   Calibrated: ");
    if (measuredFlipMass <= 0 || measuredFlipSeconds <= 0)
    {
        sb.AppendLine("None");
        return;
    }

    sb.Append(FormatWholeNumberWithCommas(measuredFlipMass / 1000.0));
    sb.Append(" t / ");
    sb.Append(Math.Max(0, (measuredFlipSeconds - 2) / 2).ToString("0.0").Replace(',', '.'));
    sb.AppendLine("s");
}



void AppendMinerRouteProgressLine(StringBuilder sb) { AppendFleetProgress(sb,ActiveMiner()); }
void AppendFleetProgress(StringBuilder sb, MinerSlot slot)
{
    if (!fullAutoEnabled || emma3MissionState != Emma3MissionState.WaitingMiner) return;
    int activity = FleetActivityIndex(slot);
    // Mining, travelling and preparing all belong to the current asteroid's work.
    if (activity != 0 && activity != 2 && activity != 8) return;
    const int bullets = 30;
    double ratio = slot.ProgressTotalMeters > 0 ? MathHelper.Clamp(slot.ProgressMeters / slot.ProgressTotalMeters, 0, 1) : 0;
    int marker = (int)Math.Round(ratio * bullets);
    sb.Append("   ");
    for (int i = 0; i <= bullets; i++) sb.Append(i == marker ? '¤' : '•');
    sb.AppendLine();
}
void BackToCarrierAutonomousMiningMenu()

{

    OpenCarrierMenu(CaLcdMenu.AutonomousMining);

    caMenuIndex = fullAutoEnabled ? 1 : 2;

}




void BeginCarrierEdit(int index)

{

    if ((index < 1 || index > 23) && index != 25 && (index < 101 || index > 109))

        return;

    caEditingIndex = index;

    caEditValue = GetCarrierStoredValue(index);

    caEditingValue = true;

}



void BeginCarrierOreMove(int oreIndex)
{
    RefreshCarrierOreCache();
    IMyTimerBlock timer = FindOreTimer();
    if (timer == null || oreIndex < 0 || oreIndex >= _carrierOreRows.Count)
        return;
    if (!string.Equals(_carrierOreDisplayedRaw, _carrierOreRaw, StringComparison.Ordinal))
    {
        ScriptLog("Ore list changed; refreshed menu. Apply again.");
        return;
    }
    _carrierOreMoveOriginalRaw = _carrierOreMoveStaged = _carrierOreRaw;
    caRefineryMoveOriginalIndex = oreIndex;
    caRefineryOreMoving = true;
}



void BeginCarrierThrustLimitEdit(int index)
{
    if (index != 11 && index != 12 && index != 15 && index != 201)
        return;
    caEditingIndex = index;
    if (index == 11)
        caEditValue = caThrustEditLimitKn;
    else if (index == 201)
        caEditValue = caThrustEditBackwardKn;
    else if (index == 12)
        caEditValue = caThrustEditUsePercent;
    else
        caEditValue = caThrustStepIndex;
    caEditingValue = true;
}




void CancelCarrierEdit()

{

    caEditingValue = false;

    caEditingIndex = -1;

}



void CancelCarrierOreMove()
{
    if (caRefineryMoveOriginalIndex >= 0) caMenuIndex = caRefineryMoveOriginalIndex + 3;
    CancelCarrierOreReorder();
    _carrierOreRaw = null;
    RefreshCarrierOreCache();
    _carrierOreDisplayedRaw = _carrierOreRaw;
}

void CancelCarrierOreReorder()
{
    caRefineryOreMoving = false;
    caRefineryReorderArmed = false;
    caRefineryMoveOriginalIndex = -1;
    _carrierOreMoveOriginalRaw = _carrierOreMoveStaged = null;
}



bool CarrierItemEnabled(string id)

{

    return ("," + emma3EnabledItems + ",").IndexOf("," + id + ",", StringComparison.Ordinal) >= 0;

}




void CloseCarrierThrustLimitMenu()
{
    caLcdMenu = CaLcdMenu.BehaviorSettings;
    caBehaviorPage = 1;
    caMenuIndex = 5;
    CancelCarrierEdit();
}




int CountLines(StringBuilder sb)

{

    int count = 0;

    for (int i = 0; i < sb.Length; i++)

        if (sb[i] == '\n')

            count++;

    return count;

}



void EndCarrierOreMove()
{
    var timer = FindOreTimer();
    if (caRefineryOreMoving && timer != null && _carrierOreMoveStaged != null)
    {
        uiOreBefore = _carrierOreMoveOriginalRaw;
        uiOreDraft = _carrierOreMoveStaged;
        ScriptLog("Refinery ore order updated.");
    }
    caRefineryOreMoving = false;
    caRefineryReorderArmed = false;
    caRefineryMoveOriginalIndex = -1;
    _carrierOreMoveOriginalRaw = _carrierOreMoveStaged = null;
}



void EndCarrierThrustLimitEdit()
{
    if (caEditingIndex == 11)
        caThrustEditLimitKn = Math.Max(1, caEditValue);
    else if (caEditingIndex == 201)
        caThrustEditBackwardKn = Math.Max(1, caEditValue);
    else if (caEditingIndex == 12)
        caThrustEditUsePercent = MathHelper.Clamp(caEditValue, 1, 100);
    else if (caEditingIndex == 15)
        caThrustStepIndex = Math.Max(0, Math.Min(GetCarrierThrustStepCount() - 1, (int)Math.Round(caEditValue)));
    CancelCarrierEdit();
}


int MiningActionIndex() { return fullAutoEnabled ? 2 : 3; }
int FinishAndHoldIndex() { return MiningActionIndex() + (ShowContinueMenuItem() || ShowRecallMinerMenuItem() ? 1 : 0); }




string FormatCompactThrustN(double thrustN)

{

    double abs = Math.Abs(thrustN);

    double scaled;

    string unit;

    if (abs >= 1000000000.0)

    {

        scaled = thrustN / 1000000000.0;

        unit = "GN";

    }

    else if (abs >= 1000000.0)

    {

        scaled = thrustN / 1000000.0;

        unit = "MN";

    }

    else

    {

        scaled = thrustN / 1000.0;

        unit = "kN";

    }



    return scaled.ToString("000.0").Replace(',', '.') + " " + unit;

}




string FormatPercent(double value)

{

    return Math.Round(value, 1).ToString("0.#").Replace(',', '.') + "%";

}




string FormatThrustRatioPercent(double limitN, double availableN)

{

    if (availableN <= 0)

        return "---";

    return Math.Round(limitN / availableN * 100.0).ToString("0") + "%";

}




string FormatWholeNumberWithCommas(double value)

{

    long n = Math.Max(0, (long)Math.Round(value));

    string s = n.ToString();

    StringBuilder sb = new StringBuilder(s.Length + s.Length / 3);

    for (int i = 0; i < s.Length; i++)

    {

        if (i > 0 && (s.Length - i) % 3 == 0)

            sb.Append(',');

        sb.Append(s[i]);

    }



    return sb.ToString();

}




int GetCarrierBehaviorSettingIndexForRow(int rowIndex)

{

    if (rowIndex < 2)

        return -1;

    if (caBehaviorPage == 0 && rowIndex >= 2 && rowIndex <= 4)

        return rowIndex - 1;

    if (caBehaviorPage == 1)

    {

        if (rowIndex == 2)

            return 7;

        if (rowIndex == 3)

            return 9;

        if (rowIndex == 4)

            return 10;

        if (rowIndex == 5)

            return 11;

    }



    if (caBehaviorPage == 2)

    {

        if (rowIndex == 2)

            return 13;

        if (rowIndex == 3)

            return 14;

        if (rowIndex == 4)

            return 21;

        if (rowIndex == 5)

            return 23;

        if (rowIndex == 6)

            return 24;

        if (rowIndex == 7 && emma3IceReserveEnabled)

            return 25;

    }



    if (caBehaviorPage == 3)

    {

        if (rowIndex >= 2 && rowIndex <= 6)

            return rowIndex + 14;

        if (rowIndex == 7)

            return 22;

    }



    if (caBehaviorPage == 4)

    {

        if (rowIndex == 2)

            return 26;

        if (rowIndex == 3)

            return 27;

        if (rowIndex == 4)

            return 28;

        if (rowIndex == 5)

            return 29;

        if (rowIndex == 6)

            return 30;

    }



    return -1;

}




string GetCarrierFooterInfo()
{
    if (caLcdMenu == CaLcdMenu.StopAutoConfirm) return caMenuIndex == 0 ? "Keep Auto-mining on." : "Confirm shutdown.";
    string notice = uiHost.GetLcdMenuNotice();
    if (notice.Length > 0) return notice;
    if (caLcdMenu == CaLcdMenu.Main)
    {
        if (caMenuIndex == 0)
            return "Open auto-mining.";
        if (caMenuIndex == 1)
            return "Miner status and behavior.";
        if (caMenuIndex == 2)
            return "Adjust carrier behavior.";
        if (caMenuIndex == 3)
            return "Show carrier stats.";
    }
    if (caLcdMenu == CaLcdMenu.SelectOres && caMenuIndex == 0)
        return "Back to Auto-mining.";
    if (caMenuIndex == 0 && caLcdMenu != CaLcdMenu.ThrustLimit)
        return "Back to main menu.";
    if (caLcdMenu == CaLcdMenu.AutonomousMining)
    {
        if (caMenuIndex == 1)
            return fullAutoEnableStationaryTicks > 0 ? "Cancel pending start." : "Toggle asteroid mining.";
        if (!fullAutoEnabled && caMenuIndex == 2)
            return "Edit mining mode and filters.";
        if (ShowFinishAndHold() && caMenuIndex == FinishAndHoldIndex())
            return finishAndHold ? "Cancel Finish & Hold." : "Turn off AM when finished.";
        if (caMenuIndex == MiningActionIndex() && ShowContinueMenuItem())
            return "Continue the interrupted mission.";
        if (caMenuIndex == MiningActionIndex())
            return MiningRecallTarget() != null && MiningRecallTarget().RecallRequested ? "Waiting for recall." : "Call this Miner back to dock.";
    }
    if (caLcdMenu == CaLcdMenu.MinerOverview)
    {
        if (caMenuIndex>0 && caMenuIndex<=uiFleet.Count) return "Open "+uiFleet[caMenuIndex-1].Name+".";
    }
    if (caLcdMenu == CaLcdMenu.MinerA && caMenuIndex == 1)
        return MinerActionHelp(ActiveMiner());
    if (caLcdMenu == CaLcdMenu.MinerA && caMenuIndex == 2)
        return ActiveMiner().FleetLost ? "Already reported lost." : "Release token; leave its unfinished planes.";
    if (caLcdMenu == CaLcdMenu.MinerBehaviorSettings)
    {
        if (caMenuIndex == 1)
            return caMinerBehaviorPage < 2 ? "Show next miner settings page." : "Show Carrier settings page.";
        if (GetMinerBehaviorSettingIndexForCarrierRow(caMenuIndex) == 110)
            return minerMergeAssistedDocking ? "Require merge before connector." : "Dock using connector only.";
        if (GetMinerBehaviorSettingIndexForCarrierRow(caMenuIndex) == 111)
            return "Store Miner A between asteroids.";
        if (GetMinerBehaviorSettingIndexForCarrierRow(caMenuIndex) == 112)
            return "Stop Miner at 1% fuel during auto service.";
        return "Adjust all miner's behavior.";
    }
    if (caLcdMenu == CaLcdMenu.BehaviorSettings)
    {
        if (caMenuIndex == 1)
            return caBehaviorPage < 4 ? "Show next Carrier settings page." : "Show miner settings page.";
        int settingIndex = GetCarrierBehaviorSettingIndexForRow(caMenuIndex);
        if (settingIndex == 113)
            return "Next asteroid; current Miners finish.";
        if (settingIndex == 24)
            return "Prioritize ice when H2O falls below 50%.";
        if (settingIndex == 25)
            return "Stored ice target; minimum 1 million L.";
        if (settingIndex == 1)
            return "Set maximum flight speed.";
        if (settingIndex == 2)
            return "Set required facing accuracy.";
        if (settingIndex == 3)
            return "Set arrival distance.";
        if (settingIndex == 4)
            return "Set asteroid avoid radius.";
        if (settingIndex == 5)
            return "Set failed search retry delay.";
        if (settingIndex == 6)
            return "Set approach point distance.";
        if (settingIndex == 7)
            return "Set LCD update interval.";
        if (settingIndex == 8)
            return "Set safety checks per tick.";
        if (settingIndex == 9)
            return "Set cruise handoff distance.";
        if (settingIndex == 10)
            return "Set cruise stop offset.";
        if (settingIndex == 11)
            return "Set total thrust ceiling.";
        if (settingIndex == 12)
            return "Set normal thrust budget.";
        if (settingIndex == 13)
            return "Set acceleration cap.";
        if (settingIndex == 14)
            return "Test turn rate before cruise.";
        if (settingIndex == 22)
            return "Save Carrier/Miner logs through plugin.";
        if (settingIndex == 23)
            return "Allow leaving Carrier seat after mining starts.";
        if (settingIndex == 26)
            return "Plugin unloads ore; Carrier PB remains fallback.";
        if (settingIndex == 27)
            return "Plugin stages Miner power; Miner PB is fallback.";
        if (settingIndex == 28)
            return "Antenna plugin telemetry/docks; fallbacks remain.";
    }
    if (caLcdMenu == CaLcdMenu.ThrustLimit)
    {
        if (caMenuIndex == 0)
            return "Revert and exit.";
        if (caMenuIndex == 1)
            return "Save and exit.";
        if ((caMenuIndex == 2 || caMenuIndex == 3) && caEditingValue)
            return "Available: " + FormatCompactThrustN(caMenuIndex == 2 ? uiHost.lcdBackwardThrust : uiHost.lcdForwardThrust);
        if (caMenuIndex == 2) return "Set forward thrust ceiling.";
        if (caMenuIndex == 3) return "Set backward thrust ceiling.";
        if (caMenuIndex == 4) return "Set adjustment step.";
        if (caMenuIndex == 5) return "Set normal thrust budget.";
    }
    if (caLcdMenu == CaLcdMenu.SelectOres && caMenuIndex == 1)
        return "Switch between Ore and Items.";
    if (caLcdMenu == CaLcdMenu.SelectOres && emma3ItemsMode)
        return assemblerNames.Count == 0 ? AssemblerMenuMessage() : "Y continuously produce; X disabled.";
    if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryOreMoving)
        return "Move ore; Apply saves, Back cancels.";
    if (caLcdMenu == CaLcdMenu.SelectOres && caMenuIndex == 2)
        return caRefineryReorderArmed ? "Choose an ore to move." : "Reorder refinery priority.";
    if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryReorderArmed && caMenuIndex > 2)
        return "Apply to pick up this ore.";
    if (caLcdMenu == CaLcdMenu.SelectOres && caMenuIndex > 2)
        return "P first; Y target; U extra; X skip.";
    if (caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm)
    {
        if (caMenuIndex == 1)
            return caFullResetSelected ? "Erase this Carrier after preflight." : "Clear the active route and hold.";
    }
    if (caLcdMenu == CaLcdMenu.Info && caMenuIndex == 1)
        return "Keep fleet, history, and totals.";
    if (caLcdMenu == CaLcdMenu.Info && caMenuIndex == 2)
        return "Check recovery before erasing.";
    return "";
}




int GetCarrierItemCount()

{

    return assemblerNames.Count;

}




int GetCarrierLcdStateFingerprint()

{

    // Command-driven settings redraw immediately. Only fingerprint live fields

    // belonging to the visible page; periodic redraw still updates age/runtime.

    int hash = 17;

    hash = hash * 31 + (int)caLcdMenu;

    hash = hash * 31 + caMenuIndex;
    hash = hash * 31 + (caEditingValue ? 1 : 0);
    hash = hash * 31 + (caRefineryReorderArmed ? 1 : 0);
    hash = hash * 31 + (caRefineryOreMoving ? 1 : 0);
    hash = hash * 31 + (fullAutoEnabled ? 1 : 0);

    if (caLcdMenu == CaLcdMenu.AutonomousMining || caLcdMenu == CaLcdMenu.Info)

    {

        string stateText = emma3PluginState ?? "", messageText = emma3PluginMessage ?? "";

        if (!object.ReferenceEquals(stateText, _lcdPluginStateText))

        {

            _lcdPluginStateText = stateText;

            _lcdPluginStateHash = stateText.GetHashCode();

        }

        if (!object.ReferenceEquals(messageText, _lcdPluginMessageText))

        {

            _lcdPluginMessageText = messageText;

            _lcdPluginMessageHash = messageText.GetHashCode();

        }

        hash = hash * 31 + _lcdPluginStateHash;

        hash = hash * 31 + _lcdPluginMessageHash;

        if (caLcdMenu == CaLcdMenu.AutonomousMining)

        {

            hash = hash * 31 + (finishAndHold ? 1 : 0);

            hash = hash * 31 + (int)emma3MissionState;

        }

        else

        {

            hash = hash * 31 + (int)Math.Round(cachedCarrierHydrogenPercent);

            hash = hash * 31 + (int)Math.Round(cachedCarrierCargoPercent);

        }

    }

    else if (caLcdMenu == CaLcdMenu.MinerA)

    {

        MinerSlot miner = ActiveMiner();

        string minerText = miner.StatusText ?? "";

        if (!object.ReferenceEquals(minerText, _lcdMinerStatusText))

        {

            _lcdMinerStatusText = minerText;

            _lcdMinerStatusHash = minerText.GetHashCode();

        }

        hash = hash * 31 + _lcdMinerStatusHash;

        hash = hash * 31 + (int)Math.Round(miner.StatusCargoPercent);

        hash = hash * 31 + (int)Math.Round(miner.StatusWaterPercent);

        hash = hash * 31 + GetMinerDetailStatus().GetHashCode();

        hash = hash * 31 + GetMinerHangarContentsLabel().GetHashCode();

        hash = hash * 31 + (MinerDetailReadingsAvailable() ? 1 : 0);

        hash = hash * 31 + MinerActionLabel(miner).GetHashCode();

    }

    else if (caLcdMenu == CaLcdMenu.MinerBehaviorSettings && caMinerBehaviorPage == 2)
        hash = hash * 31 + GetMinerHangarMinerStateLabel().GetHashCode();
    // Route distances/ages are already rendered on the normal refresh cadence.

    return hash;

}



double GetCarrierMaxSpeedEditStep(int direction)
{
    // At a boundary, Down uses the preceding range so every boundary remains
    // reachable in both directions (for example 500 -> 475 -> 500).
    double value = caEditValue;
    if (direction < 0 && value > 1)
        value -= 0.000001;
    if (value < 100) return 5;
    if (value < 250) return 10;
    if (value < 500) return 25;
    if (value < 1000) return 50;
    if (value < 5000) return 1000;
    return 5000;
}



int GetCarrierMenuItemCount()
{
    if (caLcdMenu == CaLcdMenu.Main)
        return 4;
    if (caLcdMenu == CaLcdMenu.AutonomousMining)
        return FinishAndHoldIndex() + (ShowFinishAndHold() ? 1 : 0);
    if (caLcdMenu == CaLcdMenu.MinerOverview) return 1+uiFleet.Count;
    if (caLcdMenu == CaLcdMenu.MinerA) return 3;
    if (caLcdMenu == CaLcdMenu.MinerBehaviorSettings)
        return caMinerBehaviorPage == 2 ? 3 : (caMinerBehaviorPage == 1 ? 8 : 7);
    if (caLcdMenu == CaLcdMenu.SelectOres)
        return emma3ItemsMode ? 2 + GetCarrierItemCount() : 3 + GetCarrierOreCount();
    if (caLcdMenu == CaLcdMenu.BehaviorSettings)
    {
        if (caBehaviorPage == 0)
            return 6;
        if (caBehaviorPage == 1)
            return 6;
        if (caBehaviorPage == 2)
            return emma3IceReserveEnabled ? 8 : 7;
        if (caBehaviorPage == 3)
            return 8;
        return 7;
    }
    if (caLcdMenu == CaLcdMenu.ThrustLimit)
        return 6;
    if (caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm || caLcdMenu == CaLcdMenu.StopAutoConfirm)
        return 2;
    if (caLcdMenu == CaLcdMenu.Info)
        return 3;
    return 1;
}




int GetCarrierOreCount()

{

    RefreshCarrierOreCache();

    return _carrierOreRows.Count;

}




double GetCarrierStoredValue(int index)

{

    if (index == 1)

        return maxSpeed;

    if (index == 2)

        return orientationToleranceDeg;

    if (index == 3)

        return arrivalTolerance;

    if (index == 7)

        return lcdRefreshIntervalTicks;

    if (index == 9)

        return shortRangeDistanceMeters;

    if (index == 10)

        return cruiseOffsetMeters;

    if (index == 11)

        return thrustLimitKn;

    if (index == 12)

        return thrustUsePercent;

    if (index == 13)

        return accelerationLimit;

    if (index == 14)

        return turnTestEnabled ? 1 : 0;

    if (index == 16)

        return emma3SearchRadius;

    if (index == 17)

        return emma3ParkingHeight;

    if (index == 18)

        return emma3PlaneClearance;

    if (index == 19)

        return emma3TravelClearance;

    if (index == 20)

        return emma3Visualization ? 1 : 0;

    if (index == 21)

        return emma3AllowMovement ? 1 : 0;

    if (index == 25)

        return emma3IceReserveMillionLiters;

    if (index == 101)

        return minerStandardDepth;

    if (index == 102)

        return minerLaneWidth;

    if (index == 103)

        return minerLaneHeight;

    if (index == 104)

        return minerForwardSpeed;

    if (index == 105)

        return minerReturnSpeed;

    if (index == 106)

        return minerAutoServiceEnabled ? 1 : 0;

    if (index == 107)

        return minerAutoServiceCargoPercent;

    if (index == 108)

        return minerAutoServiceHydrogenPercent;

    if (index == 109)

        return minerRouteStartExtra;

    if (index == 112)

        return minerStopAtOnePercentFuel ? 1 : 0;

    return 0;

}




double GetCarrierThrustLimitEditKn(bool backward = false)
{
    if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit && caEditingIndex == (backward ? 201 : 11))
        return caEditValue;
    return backward ? caThrustEditBackwardKn : caThrustEditLimitKn;
}




int GetCarrierThrustStepCount()

{

    return 7;

}




int GetCarrierThrustStepEditIndex()

{

    if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit && caEditingIndex == 15)

        return Math.Max(0, Math.Min(GetCarrierThrustStepCount() - 1, (int)Math.Round(caEditValue)));

    return caThrustStepIndex;

}




double GetCarrierThrustStepKn()

{

    int index = Math.Max(0, Math.Min(GetCarrierThrustStepCount() - 1, caThrustStepIndex));

    if (index == 0)

        return 1;

    if (index == 1)

        return 10;

    if (index == 2)

        return 100;

    if (index == 3)

        return 1000;

    if (index == 4)

        return 10000;

    if (index == 5)

        return 100000;

    return 1000000;

}




string GetCarrierThrustStepLabel(int index)

{

    if (index == 0)

        return "1 kN";

    if (index == 1)

        return "10 kN";

    if (index == 2)

        return "100 kN";

    if (index == 3)

        return "1 MN";

    if (index == 4)

        return "10 MN";

    if (index == 5)

        return "100 MN";

    return "1 GN";

}




double GetCarrierThrustUseEditPercent()

{

    if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit && caEditingIndex == 12)

        return caEditValue;

    return caThrustEditUsePercent;

}




double GetCarrierValue(int index)

{

    if (caEditingValue && caEditingIndex == index)

        return caEditValue;

    return GetCarrierStoredValue(index);

}




string GetEmma3MissionStateLabel(Emma3MissionState state)

{

    switch (state)

    {

        case Emma3MissionState.None:

            return "Idle";

        case Emma3MissionState.WaitingPlan:

            return "Waiting for plan";

        case Emma3MissionState.PreviewReady:

            return "Preview ready";

        case Emma3MissionState.FlyingCarrierRoute:

            return "Carrier en route";

        case Emma3MissionState.WaitingStationary:

            return "Settling carrier";

        case Emma3MissionState.WaitingMiner:

            return "Miner active";

        case Emma3MissionState.WaitingHangarStore:

            return "Storing miner";

        case Emma3MissionState.WaitingHangarDeploy:
            return "Deploying miner";
        case Emma3MissionState.WaitingStartupHangarInventory:
            return "Checking hangar";
        case Emma3MissionState.WaitingMinerPlan:
            return "Planning miner route";
        case Emma3MissionState.WaitingMinerStart:
            return "Starting miner";
        case Emma3MissionState.WaitingCompletionAck:
            return "Recording completion";
        case Emma3MissionState.WaitingPostCompletionHangarStore:
            return "Storing miner";
    }


    return state.ToString();

}




string GetEmma3PluginStateLabel(string state)

{

    if (string.IsNullOrWhiteSpace(state))

        return "Idle";

    if (state.Equals("idle", StringComparison.OrdinalIgnoreCase))

        return "Idle";

    if (state.Equals("scanning", StringComparison.OrdinalIgnoreCase))

        return "Scanning";

    if (state.Equals("waiting_ore", StringComparison.OrdinalIgnoreCase))
        return "Looking for asteroids";

    if (state.Equals("planning", StringComparison.OrdinalIgnoreCase))

        return "Planning route";

    if (state.Equals("producing", StringComparison.OrdinalIgnoreCase))

        return "Producing";

    if (state.Equals("ready_dryrun", StringComparison.OrdinalIgnoreCase))

        return "Preview ready";

    if (state.Equals("ready", StringComparison.OrdinalIgnoreCase))

        return "Plan ready";

    if (state.Equals("error", StringComparison.OrdinalIgnoreCase))

        return "Error";

    if (state.Equals("aborted", StringComparison.OrdinalIgnoreCase))

        return "Aborted";

    if (state.Equals("completed", StringComparison.OrdinalIgnoreCase))

        return "Complete";

    if (state.Equals("missing", StringComparison.OrdinalIgnoreCase))

        return "Missing setup";

    if (state.Equals("requested", StringComparison.OrdinalIgnoreCase))

        return "Requested";

    return state;

}




string MinerActionIntent(MinerSlot miner)
{
    if (miner.FleetLost || miner.FleetManualAction.Length > 0) return "";
    if (miner.HangarStored) return "deploy:" + miner.FleetIdentity;
    return miner.RecallRequested ? "" : "recall:" + miner.FleetIdentity;
}

string MinerActionLabel(MinerSlot miner)
{
    if (miner.FleetLost) return "Unavailable";
    if (miner.FleetManualAction == "Held") return "Hangar operation held";
    if (miner.FleetManualAction.Length > 0) return GetLoadingSymbol();
    if (miner.HangarStored) return "Deploy Miner";
    return miner.RecallRequested ? "Recall sent" : "Recall " + miner.Name;
}

string MinerActionHelp(MinerSlot miner)
{
    if (miner.FleetLost) return "This miner was reported lost.";
    if (miner.FleetManualAction == "Held") return "Check the Carrier log.";
    if (miner.FleetManualAction == "Deploying") return "Deploying, servicing and moving to Dock Pose 2.";
    if (miner.FleetManualAction == "Storing") return "Docking, servicing and storing.";
    if (miner.HangarStored) return "Deploy, service and park at Dock Pose 2.";
    return miner.RecallRequested ? "Waiting for miner confirmation." : "Recall " + miner.Name + ".";
}

string GetLoadingSymbol()

{

    return ((runtime / 20) % 2 == 0) ? ".. ." : ". ..";

}




int GetMinerBehaviorSettingIndexForCarrierRow(int rowIndex)

{

    if (rowIndex < 2)

        return -1;

    if (caMinerBehaviorPage == 0 && rowIndex >= 2 && rowIndex <= 6)

        return 99 + rowIndex;

    if (caMinerBehaviorPage == 1)

    {

        if (rowIndex == 2)

            return 106;

        if (rowIndex == 3)

            return 107;

        if (rowIndex == 4)

            return 108;

        if (rowIndex == 5)

            return 109;

        if (rowIndex == 6)

            return 110;

        if (rowIndex == 7)

            return 112;

    }



    if (caMinerBehaviorPage == 2 && rowIndex == 2)

        return 111;

    return -1;

}



string GetMinerDetailStatus() {
 MinerSlot miner=ActiveMiner();if(miner.FleetLost)return "Lost";if(miner.HangarStored)return "Stored";
 if(miner.StatusAgeSeconds>=minerContactTimeoutSeconds)return "No contact";return string.IsNullOrWhiteSpace(miner.StatusText)?"-":miner.StatusText;
}
string GetMinerHangarContentsLabel() {return ActiveMiner().FleetHangarLabel;}
string GetMinerHangarMinerStateLabel()
{
    string contents = GetMinerHangarContentsLabel();
    if (contents == "Filled") return "Stored";
    if (contents == "Empty") return "Deployed";
    return "Unknown";
}



// Checks the blocks EMM-A needs to operate at all. Returns the display name of each one missing.

List<string> GetMissingRequirements()

{

    var missing = new List<string>();

    if (GridTerminalSystem.GetBlockWithName(carrierLcdName) as IMyTextPanel == null)

        missing.Add(carrierLcdName);

    if (GridTerminalSystem.GetBlockWithName(stateIniTimerTag) as IMyTimerBlock == null)

        missing.Add(stateIniTimerTag);

    if (GridTerminalSystem.GetBlockWithName(stateRouteTimerTag) as IMyTimerBlock == null)

        missing.Add(stateRouteTimerTag);

    if (GridTerminalSystem.GetBlockWithName(stateReportsTimerTag) as IMyTimerBlock == null)

        missing.Add(stateReportsTimerTag);

    if (FindEmma3BridgeTimer() == null)

        missing.Add(emma3BridgeTimerName);

    if (GridTerminalSystem.GetBlockWithName(oreNameTimerTag) as IMyTimerBlock == null)

        missing.Add(oreNameTimerTag);

    if (GridTerminalSystem.GetBlockWithName(emma3CompletedAsteroidsTimerName) as IMyTimerBlock == null)

        missing.Add(emma3CompletedAsteroidsTimerName);

    if (Me.CustomName.IndexOf(carrierPbTag, StringComparison.OrdinalIgnoreCase) < 0)

        missing.Add(carrierPbTag);

    IMyRemoteControl rcCheck = GridTerminalSystem.GetBlockWithName(carrierRemoteName) as IMyRemoteControl;

    if (rcCheck == null)

        missing.Add(carrierRemoteName);

    return missing;

}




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


void LoadCarrierItems()

{

    itemsTimer = GridTerminalSystem.GetBlockWithName(Ca("Items")) as IMyTimerBlock;
    string raw = itemsTimer == null ? "" : (itemsTimer.CustomData ?? "");
    long identity = itemsTimer == null ? 0 : itemsTimer.EntityId;
    if (uiItemsSource == raw && uiItemsTimer == identity) return;
    uiItemsSource = raw; uiItemsTimer = identity;

    itemNames.Clear();

    itemBlueprints.Clear();

    itemsMenuError = "";

    if (raw.Length > 65536) { itemsMenuError = "Items timer exceeds 65536 characters."; PublishCarrierItems(); return; }
    var lines = new List<string>();

    foreach (string value in raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))

    {

        string line = value.Trim();

        if (line.Length > 0 && !line.StartsWith("#") && !line.StartsWith("//"))

            lines.Add(line);

    }

    if (lines.Count % 2 != 0 || lines.Count > 256)

        itemsMenuError = "Items timer needs name/blueprint pairs (max 128).";

    for (int i = 0; i + 1 < lines.Count && i < 256; i += 2)

    {

        string id = lines[i + 1];

        if (!id.StartsWith("MyObjectBuilder_BlueprintDefinition/", StringComparison.Ordinal)

            || id.Length <= "MyObjectBuilder_BlueprintDefinition/".Length || id.IndexOf(',') >= 0 || itemBlueprints.Contains(id))

        {

            itemsMenuError = "Invalid or duplicate blueprint ID in Items timer.";

            continue;

        }

        itemNames.Add(lines[i]);

        itemBlueprints.Add(id);

    }

    PublishCarrierItems();

}




bool MinerDetailReadingsAvailable()

{

    MinerSlot miner = ActiveMiner();

    return miner.StatusAgeSeconds < minerContactTimeoutSeconds && !miner.HangarStored
        && miner.HangarManagerPending != HangarManagerPendingCommand.Deploy

        && emma3MissionState != Emma3MissionState.WaitingHangarDeploy

        && manualHangarCycleState != ManualHangarCycleState.WaitingDeployReady;

}




void MoveCarrierCursor(int delta)

{

    int count = Math.Max(1, GetCarrierMenuItemCount());

    caMenuIndex += delta;
    if (caLcdMenu == CaLcdMenu.BehaviorSettings && (caBehaviorPage == 1 || caBehaviorPage == 2) && caMenuIndex == 3)
        caMenuIndex += delta;

    if (caMenuIndex < 0)

        caMenuIndex = count - 1;

    if (caMenuIndex >= count)

        caMenuIndex = 0;

}



void MoveCarrierOre(int delta)
{
    RefreshCarrierOreCache();
    IMyTimerBlock timer = FindOreTimer();
    int oreIndex = caMenuIndex - 3;
    int target = oreIndex + delta;
    if (!caRefineryOreMoving || timer == null || oreIndex < 0 || oreIndex >= _carrierOreRows.Count
        || target < 0 || target >= _carrierOreRows.Count)
        return;
    int firstLine = _carrierOreRows[oreIndex].LineIndex;
    int secondLine = _carrierOreRows[target].LineIndex;
    string swap = _carrierOreLines[firstLine];
    _carrierOreLines[firstLine] = _carrierOreLines[secondLine];
    _carrierOreLines[secondLine] = swap;
    _carrierOreMoveStaged = string.Join("\n", _carrierOreLines).TrimEnd();
    _carrierOreRaw = null;
    RefreshCarrierOreCache();
    _carrierOreDisplayedRaw = _carrierOreRaw;
    caMenuIndex = target + 3;
}



bool caFullResetSelected;
void OpenCarrierMenu(CaLcdMenu menu)
{
    CancelCarrierOreReorder();
    caLcdMenu = menu;
    caMenuIndex = 0;

    if (menu == CaLcdMenu.BehaviorSettings)

        caBehaviorPage = 0;

    if (menu == CaLcdMenu.MinerBehaviorSettings)

        caMinerBehaviorPage = 0;

    CancelCarrierEdit();

}




void OpenCarrierThrustLimitMenu()
{
    caLcdMenu = CaLcdMenu.ThrustLimit;
    caMenuIndex = 2;
    caThrustEditLimitKn = thrustLimitKn;
    caThrustEditBackwardKn = thrustBackwardKn;
    caThrustEditUsePercent = thrustUsePercent;
    CancelCarrierEdit();
}




char ParseCarrierOreMode(string value)

{

    string mode = (value ?? "").Trim();
    if (mode.Equals("P", StringComparison.OrdinalIgnoreCase) || mode.Equals("priority", StringComparison.OrdinalIgnoreCase)) return 'P';

    if (mode.Equals("Y", StringComparison.OrdinalIgnoreCase) || mode.Equals("on", StringComparison.OrdinalIgnoreCase) || mode.Equals("true", StringComparison.OrdinalIgnoreCase) || mode == "1" || mode.Equals("target", StringComparison.OrdinalIgnoreCase))

        return 'Y';

    if (mode.Equals("X", StringComparison.OrdinalIgnoreCase) || mode.Equals("exclude", StringComparison.OrdinalIgnoreCase) || mode.Equals("excluded", StringComparison.OrdinalIgnoreCase) || mode.Equals("never", StringComparison.OrdinalIgnoreCase))

        return 'X';

    return 'U';

}




bool PluginStateIsActivelyWorking()

{

    return emma3PluginState.Equals("scanning", StringComparison.OrdinalIgnoreCase) || emma3PluginState.Equals("planning", StringComparison.OrdinalIgnoreCase);

}




void RefreshCachedCarrierDimensions()

{

    var blocks = new List<IMyTerminalBlock>();

    GridTerminalSystem.GetBlocksOfType(blocks, b => b.CubeGrid.EntityId == Me.CubeGrid.EntityId);

    if (blocks.Count == 0)

    {

        cachedCarrierShipHeight = 0;

        cachedCarrierShipWidth = 0;

        cachedCarrierShipLength = 0;

        return;

    }



    Vector3I min = blocks[0].Min;

    Vector3I max = blocks[0].Max;

    foreach (var b in blocks)

    {

        min.X = Math.Min(min.X, b.Min.X);

        min.Y = Math.Min(min.Y, b.Min.Y);

        min.Z = Math.Min(min.Z, b.Min.Z);

        max.X = Math.Max(max.X, b.Max.X);

        max.Y = Math.Max(max.Y, b.Max.Y);

        max.Z = Math.Max(max.Z, b.Max.Z);

    }



    double size = Me.CubeGrid.GridSize;

    cachedCarrierShipWidth = (Math.Abs(max.X - min.X) + 1) * size;

    cachedCarrierShipHeight = (Math.Abs(max.Y - min.Y) + 1) * size;

    cachedCarrierShipLength = (Math.Abs(max.Z - min.Z) + 1) * size;

}




void RefreshCarrierOreCache()

{

    IMyTimerBlock timer = FindOreTimer();

    string raw = timer == null ? null : (GetUiOreRaw(timer) ?? "");

    if (string.Equals(raw, _carrierOreRaw, StringComparison.Ordinal))

        return;



    _carrierOreRaw = raw;

    _carrierOreRows.Clear();

    if (raw == null)

    {

        _carrierOreLines = new string[0];

        return;

    }



    // Keep source lines so toggles retain comments and blank lines.

    _carrierOreLines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    for (int i = 0; i < _carrierOreLines.Length; i++)

    {

        string line = _carrierOreLines[i].Trim();

        if (line.Length == 0 || line.StartsWith("//"))

            continue;

        string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        _carrierOreRows.Add(new CarrierOreRow

        {

            Name = parts[0],

            Mode = ParseCarrierOreMode(parts.Length < 2 ? "Y" : parts[1]),

            LineIndex = i

        });

    }

}




void RefreshCarrierResourceTelemetry()

{

    if (carrierResourcesTimer == null)

    {

        cachedCarrierHydrogenPercent = -1;

        cachedCarrierCargoPercent = -1;

        return;

    }



    cachedCarrierHydrogenPercent = -1;

    cachedCarrierCargoPercent = -1;

    foreach (string raw in (carrierResourcesTimer.CustomData ?? "").Split('\n'))

    {

        string line = raw.Trim();

        int separator = line.IndexOf(':');

        if (separator < 0)

            continue;

        string label = line.Substring(0, separator).Trim();

        if (label != "Cargo" && label != "H2O")

            continue;

        double value;

        if (!TryParseNumber(line.Substring(separator + 1).Trim().TrimEnd('%'), out value) || value < 0)

            continue;

        if (label == "Cargo")

            cachedCarrierCargoPercent = MathHelper.Clamp(value, 0, 100);

        else

            cachedCarrierHydrogenPercent = MathHelper.Clamp(value, 0, 100);

    }

}






void SaveCarrierEdit()
{
    if (caEditingIndex == 1)
        maxSpeed = MathHelper.Clamp(caEditValue, 1, 50000);
    else if (caEditingIndex == 2)

        orientationToleranceDeg = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 3)

        arrivalTolerance = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 7)

        lcdRefreshIntervalTicks = Math.Max(lcdRefreshMinTicks, (int)Math.Round(caEditValue));

    else if (caEditingIndex == 9)

        shortRangeDistanceMeters = Math.Max(100, caEditValue);

    else if (caEditingIndex == 10)

        cruiseOffsetMeters = Math.Max(100, caEditValue);

    else if (caEditingIndex == 11)

        thrustLimitKn = Math.Max(1, caEditValue);

    else if (caEditingIndex == 12)

        thrustUsePercent = MathHelper.Clamp(caEditValue, 1, 100);

    else if (caEditingIndex == 13)

        accelerationLimit = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 16)

        emma3SearchRadius = MathHelper.Clamp(caEditValue, 1000, 50000);

    else if (caEditingIndex == 17)

        emma3ParkingHeight = MathHelper.Clamp(caEditValue, 25, 5000);

    else if (caEditingIndex == 18)

        emma3PlaneClearance = MathHelper.Clamp(caEditValue, 25, 100);
    else if (caEditingIndex == 19)

        emma3TravelClearance = MathHelper.Clamp(caEditValue, 10, 1000);

    else if (caEditingIndex == 25)

        emma3IceReserveMillionLiters = Math.Max(1, Math.Min(1000000, caEditValue));

    else if (caEditingIndex == 101)

        minerStandardDepth = Math.Max(0, caEditValue);

    else if (caEditingIndex == 102)

        minerLaneWidth = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 103)

        minerLaneHeight = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 104)

        minerForwardSpeed = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 105)

        minerReturnSpeed = Math.Max(0.1, caEditValue);

    else if (caEditingIndex == 107)

        minerAutoServiceCargoPercent = MathHelper.Clamp(caEditValue, 0, 100);

    else if (caEditingIndex == 108)

        minerAutoServiceHydrogenPercent = MathHelper.Clamp(caEditValue, 0, 100);

    else if (caEditingIndex == 109)

        minerRouteStartExtra = MathHelper.Clamp(caEditValue, 0, 500);

    if ((caEditingIndex >= 16 && caEditingIndex <= 19) || caEditingIndex == 25)

        WriteEmma3Settings();

    if (caEditingIndex >= 101 && caEditingIndex <= 109)

        WriteMinerBehaviorSettings();

    CancelCarrierEdit();

}




void SaveCarrierThrustLimitMenu()
{
    thrustLimitKn = Math.Max(1, caThrustEditLimitKn);
    thrustBackwardKn = Math.Max(1, caThrustEditBackwardKn);
    thrustUsePercent = MathHelper.Clamp(caThrustEditUsePercent, 1, 100);
    CloseCarrierThrustLimitMenu();
}




void SelectCarrierCursor()
{
    if (caLcdMenu == CaLcdMenu.Main)
    {
        if (caMenuIndex == 0)
        {
            OpenCarrierMenu(CaLcdMenu.AutonomousMining);
            caMenuIndex = 1;
        }
        else if (caMenuIndex == 1)
        {
            OpenCarrierMenu(CaLcdMenu.MinerOverview);
        }
        else if (caMenuIndex == 2)
        {
            OpenCarrierMenu(CaLcdMenu.BehaviorSettings);
        }
        else if (caMenuIndex == 3)
            OpenCarrierMenu(CaLcdMenu.Info);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm && caMenuIndex == 0)
    {
        if (caFullResetSelected) Intent("full-reset-cancel");
        OpenCarrierMenu(CaLcdMenu.Info);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ThrustLimit && caMenuIndex == 0)
    {
        CloseCarrierThrustLimitMenu();
        return;
    }
    if (caLcdMenu == CaLcdMenu.StopAutoConfirm)
    {
        if (caMenuIndex == 1 && fullAutoEnabled) SetFullAutoEnabledFromUi(false);
        OpenCarrierMenu(CaLcdMenu.AutonomousMining);
        caMenuIndex = 1;
        return;
    }
    if (caMenuIndex == 0)
    {
        if (caLcdMenu == CaLcdMenu.SelectOres)
        {
            BackToCarrierAutonomousMiningMenu();
            return;
        }
        OpenCarrierMenu(CaLcdMenu.Main);
        return;
    }
    if (caLcdMenu == CaLcdMenu.AutonomousMining)
    {
        if (caMenuIndex == 1)
        {
            if (fullAutoEnabled) OpenCarrierMenu(CaLcdMenu.StopAutoConfirm);
            else SetFullAutoEnabledFromUi(fullAutoEnableStationaryTicks == 0);
        }
        else if (!fullAutoEnabled && caMenuIndex == 2)
        {
            OpenCarrierMenu(CaLcdMenu.SelectOres);
            caMenuIndex = 1;
        }
        else if (ShowFinishAndHold() && caMenuIndex == FinishAndHoldIndex())
        {
            finishAndHold = !finishAndHold;
            MarkProgressStateDirty();
        }
        else if (caMenuIndex == MiningActionIndex())
        {
            if (ShowContinueMenuItem())
                RequestEmma3Continue();
            else
            {
                MinerSlot recall = MiningRecallTarget();
                if (recall != null && !recall.RecallRequested) Intent("recall:" + recall.FleetIdentity);
            }
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerOverview)
    {
        if (caMenuIndex>0 && caMenuIndex<=uiFleet.Count) {
            uiSelectedMiner=caMenuIndex-1;uiMiner=uiFleet[uiSelectedMiner];OpenCarrierMenu(CaLcdMenu.MinerA);
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerA)
    {
        MinerSlot miner = ActiveMiner();
        if (caMenuIndex == 1)
        {
            string action = MinerActionIntent(miner);
            if (action.Length > 0) Intent(action);
        }
        if (caMenuIndex == 2 && !ActiveMiner().FleetLost) Intent("lost:"+ActiveMiner().FleetIdentity);
        return;
    }
    if (caLcdMenu == CaLcdMenu.MinerBehaviorSettings)
    {
        if (caMenuIndex == 1)
        {
            if (caMinerBehaviorPage < 2)
                caMinerBehaviorPage++;
            else
            {
                caLcdMenu = CaLcdMenu.BehaviorSettings;
                caBehaviorPage = 0;
            }
            caMenuIndex = 1;
            CancelCarrierEdit();
            return;
        }
        int minerSetting = GetMinerBehaviorSettingIndexForCarrierRow(caMenuIndex);
        if (minerSetting == 106)
        {
            minerAutoServiceEnabled = !minerAutoServiceEnabled;
            WriteMinerBehaviorSettings();
        }
        else if (minerSetting == 110)
        {
            minerMergeAssistedDocking = !minerMergeAssistedDocking;
            WriteMinerBehaviorSettings();
            SendCarrierStatusNow();
        }
        else if (minerSetting == 111)
        {
            minerHangarEnabled = !minerHangarEnabled;
            WriteMinerBehaviorSettings();
            ScriptLog("Hangar storage " + (minerHangarEnabled ? "enabled." : "disabled."));
        }
        else if (minerSetting == 112)
        {
            minerStopAtOnePercentFuel = !minerStopAtOnePercentFuel;
            WriteMinerBehaviorSettings();
        }
        else if (minerSetting > 0)
            BeginCarrierEdit(minerSetting);
        return;
    }
    if (caLcdMenu == CaLcdMenu.Info)
    {
        if (caMenuIndex == 1 || caMenuIndex == 2)
        {
            caFullResetSelected = caMenuIndex == 2;
            if (caFullResetSelected) Intent("full-reset-prepare");
            OpenCarrierMenu(CaLcdMenu.ResetAsteroidsConfirm);
        }
        return;
    }
    if (caLcdMenu == CaLcdMenu.SelectOres)
    {
        if (caRefineryOreMoving)
        {
            EndCarrierOreMove();
            return;
        }
        if (caMenuIndex == 1)
        {
            CancelCarrierOreReorder();
            emma3ItemsMode = !emma3ItemsMode;
            WriteEmma3Settings();
        }
        else if (emma3ItemsMode)
            ToggleCarrierItem(caMenuIndex - 2);
        else if (caMenuIndex == 2)
            caRefineryReorderArmed = !caRefineryReorderArmed;
        else if (caRefineryReorderArmed)
            BeginCarrierOreMove(caMenuIndex - 3);
        else
            ToggleCarrierOre(caMenuIndex - 3);
        return;
    }
    if (caLcdMenu == CaLcdMenu.BehaviorSettings)
    {
        if (caMenuIndex == 1)
        {
            if (caBehaviorPage < 4)
                caBehaviorPage++;
            else
            {
                caLcdMenu = CaLcdMenu.MinerBehaviorSettings;
                caMinerBehaviorPage = 0;
            }
            caMenuIndex = 1;
            CancelCarrierEdit();
            return;
        }
        int settingIndex = GetCarrierBehaviorSettingIndexForRow(caMenuIndex);
        if (settingIndex == 11)
            OpenCarrierThrustLimitMenu();
        else if (settingIndex == 113)
        {
            minerUseCount = 1;
            WriteMinerBehaviorSettings();
        }
        else if (settingIndex == 14)
            turnTestEnabled = !turnTestEnabled;
        else if (settingIndex == 20)
        {
            emma3Visualization = !emma3Visualization;
            WriteEmma3Settings();
        }
        else if (settingIndex == 21)
        {
            emma3AllowMovement = !emma3AllowMovement;
            WriteEmma3Settings();
        }
        else if (settingIndex == 22)
        {
            emma3ScriptLogging = !emma3ScriptLogging;
            if (!emma3ScriptLogging)
                ClearScriptLogQueue();
            WriteEmma3Settings();
            SendCarrierStatusNow();
            if (emma3ScriptLogging)
                ScriptLog("Carrier and Miner script logging enabled from LCD.");
        }
        else if (settingIndex == 23)
        {
            emma3AllowSeatExitDuringMining = !emma3AllowSeatExitDuringMining;
            WriteEmma3Settings();
            ScriptLog("Seat exit during mining " + (emma3AllowSeatExitDuringMining ? "allowed." : "blocked."));
        }
        else if (settingIndex == 24)
        {
            emma3IceReserveEnabled = !emma3IceReserveEnabled;
            WriteEmma3Settings();
        }
        else if (settingIndex == 26)
        {
            emma3PluginOreTransfer = !emma3PluginOreTransfer;
            WriteEmma3Settings();
        }
        else if (settingIndex == 27)
        {
            emma3PluginPowerTransitions = !emma3PluginPowerTransitions;
            WriteEmma3Settings();
        }
        else if (settingIndex == 28)
        {
            emma3PluginRemoteLink = !emma3PluginRemoteLink;
            WriteEmma3Settings();
        }
        else if (settingIndex == 29)
        {
            emma3PluginLcdOutput = !emma3PluginLcdOutput;
            pluginLcdHeartbeatAgeTicks = int.MaxValue;
            pluginLcdReady = false;
            carrierLcdLastNativeText = "";
            reportLastNativeText = "";
            WriteEmma3Settings();
        }
        else if (settingIndex == 30)
        {
            SetTimerPersistence(!timerPersistenceEnabled);
            WriteEmma3Settings();
            SendCarrierStatusNow();
        }
        else if (settingIndex > 0)
            BeginCarrierEdit(settingIndex);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ThrustLimit)
    {
        if (caMenuIndex == 1)
        {
            SaveCarrierThrustLimitMenu();
            return;
        }
        if (caMenuIndex == 2)
            BeginCarrierThrustLimitEdit(11);
        else if (caMenuIndex == 3)
            BeginCarrierThrustLimitEdit(201);
        else if (caMenuIndex == 4)
            BeginCarrierThrustLimitEdit(15);
        else if (caMenuIndex == 5)
            BeginCarrierThrustLimitEdit(12);
        return;
    }
    if (caLcdMenu == CaLcdMenu.ResetAsteroidsConfirm)
    {
        if (caMenuIndex == 1)
        {
            if (caFullResetSelected) { Intent("full-reset-confirm"); return; }
            RequestEmma3Reset();
            OpenCarrierMenu(CaLcdMenu.Info);
            caMenuIndex = 1;
        }
        return;
    }
}




bool ShouldUpdateCarrierInfoCache()

{

    return caLcdMenu == CaLcdMenu.Info;

}




bool ShowContinueMenuItem()

{

    return emma3PluginState.Equals("aborted", StringComparison.OrdinalIgnoreCase) && emma3ContinueAvailable;

}


bool ShowFinishAndHold()
{
    return fullAutoEnabled && emma3ActiveEntityId != 0;
}




bool AllFleetMinersStored()
{
    bool stored = false;
    foreach (MinerSlot slot in uiFleet)
    {
        if (slot.FleetLost) continue;
        if (!slot.HangarStored) return false;
        stored = true;
    }
    return stored;
}
MinerSlot MiningRecallTarget()
{
    if (emma3MissionState != Emma3MissionState.WaitingMiner) return null;
    foreach (MinerSlot slot in uiFleet)
        if (!slot.FleetLost && !slot.HangarStored && !slot.PathCompleteReceived && slot.FleetIdentity.Length > 0) return slot;
    return null;
}

bool ShowRecallMinerMenuItem()
{
    return MiningRecallTarget() != null;
}




void ShowStartupScreen(List<string> missing)

{

    if (carrierLcd == null)

        carrierLcd = GridTerminalSystem.GetBlockWithName(carrierLcdName) as IMyTextPanel;

    if (carrierLcd == null)

    {

        Echo(shipNames.Carrier + " | Startup\n-  Add or rename an LCD to\n   " + carrierLcdName);

        return;

    }



    ConfigureCarrierLcd();

    StringBuilder sb = _lcdSb;

    sb.Clear();

    sb.Append(' ').Append(shipNames.Carrier).AppendLine(" | Startup");

    sb.AppendLine("—————————————————");

    for (int i = 0; i < missing.Count; i++)

    {

        if (missing[i] == carrierLcdName)

            continue;

        if (missing[i] == carrierPbTag)

        {

            sb.AppendLine("-  Rename EMM-A's prog. block to");

            sb.AppendLine("   " + carrierPbTag);

        }

        else

            sb.AppendLine("-  " + missing[i]);

    }



    while (CountLines(sb) < 11)

        sb.AppendLine();

    sb.AppendLine("—————————————————");

    sb.Append(" ");

    sb.AppendLine("Missing requirements.");

    sb.Append(" ");

    sb.Append(Runtime.LastRunTimeMs.ToString("0.000"));

    sb.Append("ms");

    carrierLcd.WriteText(sb.ToString(), false);

}




void ToggleCarrierItem(int index)

{

    if (index < 0 || index >= assemblerBlueprints.Count || itemsMenuError.Length > 0)

        return;

    string id = assemblerBlueprints[index];

    var enabled = new List<string>(emma3EnabledItems.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));

    if (!enabled.Remove(id))

        enabled.Add(id);

    emma3EnabledItems = string.Join(",", enabled);

    WriteEmma3Settings();

}




void ToggleCarrierOre(int oreIndex)

{

    RefreshCarrierOreCache();

    IMyTimerBlock oreTimer = FindOreTimer();

    if (oreTimer == null || oreIndex < 0 || oreIndex >= _carrierOreRows.Count)

        return;

    // Never apply an old row index to a timer edited since the last drawing.

    if (!string.Equals(_carrierOreDisplayedRaw, _carrierOreRaw, StringComparison.Ordinal))

    {

        ScriptLog("Ore list changed; refreshed menu. Apply again.");

        return;

    }



    CarrierOreRow row = _carrierOreRows[oreIndex];

    char next = row.Mode == 'Y' ? 'P' : row.Mode == 'P' ? 'U' : row.Mode == 'U' ? 'X' : 'Y';

    _carrierOreLines[row.LineIndex] = row.Name + " " + next;

    SetUiOreRaw(oreTimer,string.Join("\n", _carrierOreLines).TrimEnd());

    RefreshCarrierOreCache();

    ScriptLog("Ore state: " + row.Name + " set to " + next + ".");

}


bool TryHandleCarrierLcdCommand(string trimmed)
{
    if (trimmed.Equals("up", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("w", StringComparison.OrdinalIgnoreCase))
    {
        if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryOreMoving)
            MoveCarrierOre(-1);
        else if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit)
            AdjustCarrierThrustLimitEdit(1);
        else if (caEditingValue)
            AdjustCarrierEdit(1);
        else
            MoveCarrierCursor(-1);
        UpdateCarrierLcd();
        return true;
    }
    if (trimmed.Equals("down", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("s", StringComparison.OrdinalIgnoreCase))
    {
        if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryOreMoving)
            MoveCarrierOre(1);
        else if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit)
            AdjustCarrierThrustLimitEdit(-1);
        else if (caEditingValue)
            AdjustCarrierEdit(-1);
        else
            MoveCarrierCursor(1);
        UpdateCarrierLcd();
        return true;
    }
    if (trimmed.Equals("apply", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("e", StringComparison.OrdinalIgnoreCase))
    {
        if (caEditingValue && caLcdMenu == CaLcdMenu.ThrustLimit)
            EndCarrierThrustLimitEdit();
        else if (caEditingValue)
            SaveCarrierEdit();
        else
            SelectCarrierCursor();
        UpdateCarrierLcd();
        return true;
    }
    if (trimmed.Equals("back", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("c", StringComparison.OrdinalIgnoreCase))
    {
        if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryOreMoving)
            CancelCarrierOreMove();
        else if (caLcdMenu == CaLcdMenu.SelectOres && caRefineryReorderArmed)
            caRefineryReorderArmed = false;
        else if (caEditingValue)
            CancelCarrierEdit();
        else if (caLcdMenu == CaLcdMenu.StopAutoConfirm)
        {
            OpenCarrierMenu(CaLcdMenu.AutonomousMining);
            caMenuIndex = 1;
        }
        else if (caLcdMenu == CaLcdMenu.ThrustLimit)
            CloseCarrierThrustLimitMenu();
        else if (caLcdMenu == CaLcdMenu.SelectOres)
            BackToCarrierAutonomousMiningMenu();
        else
        {
            caLcdMenu = CaLcdMenu.Main;
            caMenuIndex = 0;
        }
        UpdateCarrierLcd();
        return true;
    }
    if (trimmed.Equals("cursortoggle", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("cursor toggle", StringComparison.OrdinalIgnoreCase))
    {
        UpdateCarrierLcd();
        ScriptLog("LCD commands: up, down, apply, back.");
        return true;
    }
    return false;
}




public void UpdateCarrierInfoCache()
{
    if (uiHost.runtime < carrierInfoRefreshTicks) return;
    carrierInfoRefreshTicks = uiHost.runtime + carrierInfoRefreshIntervalTicks;
    RefreshCarrierResourceTelemetry();
}




void UpdateCarrierLcd()

{

    if (carrierLcd == null)

        return;

    bool pluginOutput = PluginLcdTakeoverActive();

    if (!pluginOutput)

        ConfigureCarrierLcd();

    int itemCount = Math.Max(1, GetCarrierMenuItemCount());

    if (caMenuIndex >= itemCount)

        caMenuIndex = itemCount - 1;

    StringBuilder sb = _lcdSb;

    sb.Clear();

    AppendCarrierHeader(sb);

    AppendCarrierRows(sb);

    AppendCarrierFooter(sb);

    string text = sb.ToString();

    if (!string.Equals(text, carrierLcdLastText, StringComparison.Ordinal))

    {

        carrierLcdLastText = text;

        UpdatePluginLcdPayload(text, pluginLcdReportText);

    }

    if (!pluginOutput && !string.Equals(text, carrierLcdLastNativeText, StringComparison.Ordinal))

    {

        if (!TryClaimCarrierHeavyWork())

            return;

        if (carrierLcd.WriteText(text, false))

            carrierLcdLastNativeText = text;

    }

    carrierLcdStateFingerprint = GetCarrierLcdStateFingerprint();

}


void UpdateReportLcd()

{

    if (reportLcd == null) return;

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


bool TryClaimCarrierHeavyWork() { return uiHost.TryClaimCarrierHeavyWork(); }

MinerSlot ActiveMiner() { return uiMiner; }

void ScriptLog(string text) { uiHost.ScriptLog(text); }

void ClearScriptLogQueue() { Intent("clearlog"); }

bool PluginLcdTakeoverActive() { return emma3PluginLcdOutput && pluginLcdReady && (long)pluginLcdHeartbeatAgeTicks + Math.Max(0, uiHost.runtime - uiHost.uiSnapshotTick) <= 720; }

IMyTextPanel runtimeLcdClearedPanel;
int runtimeLcdFallbackTicks;
public void UpdateRuntimeLcdFallback()
{
    if (PluginLcdTakeoverActive())
    {
        runtimeLcdClearedPanel = null;
        runtimeLcdFallbackTicks = 0;
        return;
    }
    if (runtimeLcdFallbackTicks > 0)
    {
        runtimeLcdFallbackTicks--;
        return;
    }
    runtimeLcdFallbackTicks = 60;
    try
    {
        IMyTextPanel panel = GridTerminalSystem.GetBlockWithName(Ca("LCD Runtime")) as IMyTextPanel;
        if (panel == null || !panel.IsWorking || object.ReferenceEquals(panel, runtimeLcdClearedPanel)) return;
        string name = (shipNames.Carrier ?? "Ship").Replace('\r', ' ').Replace('\n', ' ');
        if (name.Length > 28) name = name.Substring(0, 25) + "...";
        string text = " " + name + " | Runtime\n—————————————————\n" + new string('\n', 9)
            + "—————————————————\n Total - --";
        if (panel.WriteText(text, false)) runtimeLcdClearedPanel = panel;
    }
    catch (Exception)
    {
        runtimeLcdClearedPanel = null;
    }
}

void UpdatePluginLcdPayload(string main, string report) { pluginLcdMainText=main??"";pluginLcdReportText=report??""; }

void ConfigureCarrierLcd() { 

    if (carrierLcd == null)

        return;

    if (carrierLcdConfigured)

        return;

    carrierLcd.ContentType = ContentType.TEXT_AND_IMAGE;

    carrierLcd.Font = "Debug";

    carrierLcd.FontSize = 1.225f;

    carrierLcd.TextPadding = 0f;

    carrierLcd.Alignment = TextAlignment.LEFT;

    carrierLcdConfigured = true;

 }

void SendCarrierStatusNow() { Intent("status"); }

void SetFullAutoEnabledFromUi(bool enabled) { Intent(enabled ? "am:on" : "am:off"); }





string uiItemsSource = null, uiItemsCatalog = "";
long uiItemsTimer;
public void WriteItemsProjection(MyIni ini)
{
    LoadCarrierItems();
    ini.Set("Display", "itemsTimer", uiItemsTimer);
    ini.Set("Display", "itemsSource", uiItemsSource.Length <= 65536 ? PreparedText.Encode(uiItemsSource) : "");
    ini.Set("Display", "itemsCatalog", uiItemsCatalog);
}
void PublishCarrierItems()
{
    var text = new StringBuilder();
    for (int i = 0; i < itemNames.Count; i++)
        text.Append(itemNames[i]).Append('\n').Append(itemBlueprints[i]).Append('\n');
    // Keep the startup snapshot on one INI line for both bridge readers.
    uiItemsCatalog = itemsMenuError.Length > 0 ? "error:" + itemsMenuError
        : "1:" + text.ToString().Replace("%", "%25").Replace("\n", "%0A");
}





double GetDetectedMaxCarrierThrustN() { return uiHost.GetDetectedMaxCarrierThrustN(); }

Vector3D GetControlledPosition() { return uiHost.GetControlledPosition(); }

IMyTimerBlock FindEmma3BridgeTimer() { return GridTerminalSystem.GetBlockWithName(emma3BridgeTimerName) as IMyTimerBlock; }

IMyTimerBlock FindOreTimer() { return GridTerminalSystem.GetBlockWithName(oreNameTimerTag) as IMyTimerBlock; }

void WriteEmma3Settings() { Intent("settings"); }

void WriteMinerBehaviorSettings() { Intent("settings"); }

void RequestEmma3Continue() { Intent("continue"); }

void RequestEmma3Reset() { Intent("reset"); }

bool IsCruiseTurnMeasurementValid() { return uiHost.IsCruiseTurnMeasurementValid(); }

bool TryParseNumber(string text, out double value) { return uiHost.TryParseNumber(text,out value); }

void SetTimerPersistence(bool enabled) { timerPersistenceEnabled=enabled;Intent("settings"); }

void MarkProgressStateDirty() { Intent("settings"); }

void Intent(string action) { uiActions += action+"\n"; }
public void ReadSnapshot(MyIni ini) {
 uiOreDraft=null;uiOreBefore=null;
maxSpeed=ini.Get("Ui","maxSpeed").ToDouble(maxSpeed);
arrivalTolerance=ini.Get("Ui","arrivalTolerance").ToDouble(arrivalTolerance);
orientationToleranceDeg=ini.Get("Ui","orientationToleranceDeg").ToDouble(orientationToleranceDeg);
emma3SearchRadius=ini.Get("Ui","emma3SearchRadius").ToDouble(emma3SearchRadius);
emma3ParkingHeight=MathHelper.Clamp(ini.Get("Ui","emma3ParkingHeight").ToDouble(emma3ParkingHeight),25,5000);
emma3PlaneClearance=MathHelper.Clamp(ini.Get("Ui","emma3PlaneClearance").ToDouble(emma3PlaneClearance),25,100);
emma3TravelClearance=MathHelper.Clamp(ini.Get("Ui","emma3TravelClearance").ToDouble(emma3TravelClearance),10,1000);
emma3Visualization=ini.Get("Ui","emma3Visualization").ToBoolean(emma3Visualization);
emma3AllowMovement=ini.Get("Ui","emma3AllowMovement").ToBoolean(emma3AllowMovement);
emma3ScriptLogging=ini.Get("Ui","emma3ScriptLogging").ToBoolean(emma3ScriptLogging);
emma3AllowSeatExitDuringMining=ini.Get("Ui","emma3AllowSeatExitDuringMining").ToBoolean(emma3AllowSeatExitDuringMining);
emma3IceReserveEnabled=ini.Get("Ui","emma3IceReserveEnabled").ToBoolean(emma3IceReserveEnabled);
emma3IceReserveMillionLiters=ini.Get("Ui","emma3IceReserveMillionLiters").ToDouble(emma3IceReserveMillionLiters);
emma3PluginOreTransfer=ini.Get("Ui","emma3PluginOreTransfer").ToBoolean(emma3PluginOreTransfer);
emma3PluginPowerTransitions=ini.Get("Ui","emma3PluginPowerTransitions").ToBoolean(emma3PluginPowerTransitions);
emma3PluginRemoteLink=ini.Get("Ui","emma3PluginRemoteLink").ToBoolean(emma3PluginRemoteLink);
emma3PluginLcdOutput=ini.Get("Ui","emma3PluginLcdOutput").ToBoolean(emma3PluginLcdOutput);
emma3ItemsMode=ini.Get("Ui","emma3ItemsMode").ToBoolean(emma3ItemsMode);
emma3EnabledItems=ini.Get("Ui","emma3EnabledItems").ToString(emma3EnabledItems);
// Catalog errors are computed locally from the current Items timer.
emma3ProductionStatus=ini.Get("Ui","emma3ProductionStatus").ToString(emma3ProductionStatus);
minerStandardDepth=ini.Get("Ui","minerStandardDepth").ToDouble(minerStandardDepth);
minerLaneWidth=ini.Get("Ui","minerLaneWidth").ToDouble(minerLaneWidth);
minerLaneHeight=ini.Get("Ui","minerLaneHeight").ToDouble(minerLaneHeight);
minerForwardSpeed=ini.Get("Ui","minerForwardSpeed").ToDouble(minerForwardSpeed);
minerReturnSpeed=ini.Get("Ui","minerReturnSpeed").ToDouble(minerReturnSpeed);
minerAutoServiceEnabled=ini.Get("Ui","minerAutoServiceEnabled").ToBoolean(minerAutoServiceEnabled);
minerAutoServiceCargoPercent=ini.Get("Ui","minerAutoServiceCargoPercent").ToDouble(minerAutoServiceCargoPercent);
minerAutoServiceHydrogenPercent=ini.Get("Ui","minerAutoServiceHydrogenPercent").ToDouble(minerAutoServiceHydrogenPercent);
minerStopAtOnePercentFuel=ini.Get("Ui","minerStopAtOnePercentFuel").ToBoolean(minerStopAtOnePercentFuel);
minerRouteStartExtra=ini.Get("Ui","minerRouteStartExtra").ToDouble(minerRouteStartExtra);
minerMergeAssistedDocking=ini.Get("Ui","minerMergeAssistedDocking").ToBoolean(minerMergeAssistedDocking);
minerHangarEnabled=ini.Get("Ui","minerHangarEnabled").ToBoolean(minerHangarEnabled);
minerUseCount=1;
shortRangeDistanceMeters=ini.Get("Ui","shortRangeDistanceMeters").ToDouble(shortRangeDistanceMeters);
cruiseOffsetMeters=ini.Get("Ui","cruiseOffsetMeters").ToDouble(cruiseOffsetMeters);
thrustLimitKn=ini.Get("Ui","thrustLimitKn").ToDouble(thrustLimitKn);
thrustBackwardKn=ini.Get("Ui","thrustBackwardKn").ToDouble(thrustLimitKn);
thrustUsePercent=ini.Get("Ui","thrustUsePercent").ToDouble(thrustUsePercent);
accelerationLimit=ini.Get("Ui","accelerationLimit").ToDouble(accelerationLimit);
turnTestEnabled=ini.Get("Ui","turnTestEnabled").ToBoolean(turnTestEnabled);
measuredFlipSeconds=ini.Get("Ui","measuredFlipSeconds").ToDouble(measuredFlipSeconds);
measuredFlipMass=ini.Get("Ui","measuredFlipMass").ToDouble(measuredFlipMass);
pluginLcdHeartbeatAgeTicks=ini.Get("Ui","pluginLcdHeartbeatAgeTicks").ToInt32(pluginLcdHeartbeatAgeTicks);
pluginLcdReady=ini.Get("Ui","pluginLcdReady").ToBoolean(pluginLcdReady);
lcdRefreshIntervalTicks=ini.Get("Ui","lcdRefreshIntervalTicks").ToInt32(lcdRefreshIntervalTicks);
bool wasAutoEnabled = fullAutoEnabled;
fullAutoEnabled=ini.Get("Ui","fullAutoEnabled").ToBoolean(fullAutoEnabled);
if (fullAutoEnabled && caLcdMenu == CaLcdMenu.SelectOres)
{
    EndCarrierOreMove();
    BackToCarrierAutonomousMiningMenu();
}
else if (wasAutoEnabled != fullAutoEnabled && caLcdMenu == CaLcdMenu.AutonomousMining)
    caMenuIndex = 1;
emma3MissionState=(Emma3MissionState)ini.Get("Ui","emma3MissionState").ToInt32((int)emma3MissionState);
manualHangarCycleState=(ManualHangarCycleState)ini.Get("Ui","manualHangarCycleState").ToInt32((int)manualHangarCycleState);
emma3ActiveEntityId=ini.Get("Ui","emma3ActiveEntityId").ToInt64(emma3ActiveEntityId);
emma3PluginState=ini.Get("Ui","emma3PluginState").ToString(emma3PluginState);
emma3PluginMessage=ini.Get("Ui","emma3PluginMessage").ToString(emma3PluginMessage);
fleetRecoveryHold=ini.ContainsKey("Ui","hold") ? ini.Get("Ui","hold").ToString("") : null;
currentAsteroidOres=ini.Get("Ui","asteroidOres").ToString("");
completionRecorded=ini.Get("Ui","completionRecorded").ToBoolean();
asteroidsScanned=emma3PluginState == "missing" ? -1 : ini.Get("Ui","asteroidsScanned").ToInt32(-1);
int pulse=ini.Get("Ui","surveyPulse").ToInt32(0);
if (pulse <= 0 || asteroidsScanned < 0) lastSurveyTick=-1;
else if (surveyPulse >= 0 && pulse != surveyPulse) lastSurveyTick=uiHost.runtime;
surveyPulse=pulse;
emma3ContinueAvailable=ini.Get("Ui","emma3ContinueAvailable").ToBoolean(emma3ContinueAvailable);
emma3CompletedCount=ini.Get("Ui","emma3CompletedCount").ToInt32(emma3CompletedCount);
emma3CarrierRouteIndex=ini.Get("Ui","emma3CarrierRouteIndex").ToInt32(emma3CarrierRouteIndex);
waypointRemainingMeters=ini.Get("UiFlight","waypoint").ToInt32(-1)==emma3CarrierRouteIndex
    ? Vector3D.Distance(GetControlledPosition(), uiHost.targetPosition) : -1;
fullAutoEnableStationaryTicks=ini.Get("Ui","fullAutoEnableStationaryTicks").ToInt32(fullAutoEnableStationaryTicks);
long nextReportAsteroid=ini.Get("Ui","reportAsteroid").ToInt64(reportAsteroid);
reportAsteroid=nextReportAsteroid;
reportCompleted=ini.Get("Ui","reportCompleted").ToInt32(reportCompleted);
reportVisible=ini.Get("Ui","reportVisible").ToBoolean(reportVisible);
finishAndHold=ini.Get("Ui","finishAndHold").ToBoolean(finishAndHold);
timerPersistenceEnabled=ini.Get("Ui","timerPersistenceEnabled").ToBoolean(timerPersistenceEnabled);
int fleetCount=Math.Max(0,Math.Min(4,ini.Get("Ui","fleetCount").ToInt32(0)));
while(uiFleet.Count<fleetCount)uiFleet.Add(new MinerSlot());while(uiFleet.Count>fleetCount)uiFleet.RemoveAt(uiFleet.Count-1);
for(int i=0;i<fleetCount;i++) {
 MinerSlot slot=uiFleet[i];string section="UiFleet"+i;
 slot.FleetIdentity=ini.Get(section,"identity").ToString("");slot.Name=ini.Get(section,"name").ToString("Miner "+(char)('A'+i));
 slot.FleetToken=ini.Get(section,"token").ToBoolean(false);slot.FleetMissing=ini.Get(section,"missing").ToBoolean(false);slot.FleetLost=ini.Get(section,"lost").ToBoolean(false);
 slot.PathCompleteReceived=ini.Get(section,"completed").ToBoolean(false);slot.ProgressMeters=ini.Get(section,"meters").ToDouble(0);slot.ProgressTotalMeters=ini.Get(section,"total").ToDouble(0);
 slot.StatusText=ini.Get(section,"status").ToString("");slot.StatusCargoPercent=ini.Get(section,"cargo").ToDouble(-1);slot.StatusWaterPercent=ini.Get(section,"fuel").ToDouble(-1);
 slot.FleetAreaActive=ini.Get(section,"area").ToBoolean(slot.StatusText=="Miner mining");
 slot.FleetManualAction=ini.Get(section,"manual").ToString("");
 slot.StatusAgeSeconds=ini.Get(section,"age").ToDouble(9999);slot.RecallRequested=ini.Get(section,"recall").ToBoolean(false);slot.HangarStored=ini.Get(section,"stored").ToBoolean(false);
 slot.FleetHangarLabel=ini.Get(section,"contents").ToString("Unknown");
}
uiSelectedMiner=Math.Max(0,Math.Min(Math.Max(0,fleetCount-1),uiSelectedMiner));if(fleetCount>0)uiMiner=uiFleet[uiSelectedMiner];
 uiMission=ini.Get("Ui","mission").ToString("");
 asteroidReport=MiningReportData.Decode(ini.Get("Ui","asteroidReport").ToString(""));
 miningTotals=MiningReportData.Decode(ini.Get("Ui","miningTotals").ToString(""));
 emma3CarrierRoutePositions.Clear();
 int count=ini.Get("Ui","routeCount").ToInt32(0);
 for(int i=0;i<Math.Min(count,1024);i++)emma3CarrierRoutePositions.Add(Vector3D.Zero);
 targetPosition=uiHost.targetPosition;
}
public bool ReportPageChanged()
{
    return reportPages.Update(Runtime.LifetimeTicks, fullAutoEnabled, emma3MissionState,
            reportVisible, reportAsteroid, emma3ActiveEntityId);
}

public void Render(bool reportOnly)
{
    runtime = uiHost.runtime;
    if (reportOnly) UpdateReportLcd();
    else
    {
        LoadCarrierItems();
        UpdateCarrierInfoCache();
        UpdateCarrierLcd();
    }
    uiHost.SendUiDisplay(pluginLcdMainText, pluginLcdReportText);
}
string PrepareOreCommand(string command)
{
    string[] request = command.Split(new[] {'\n'}, 4);
    if (request.Length != 4) return "";
    string[] parts = request[2].Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length != 2) return "";
    string oreName = parts[0]; char mode = ParseCarrierOreMode(parts[1]);
    string source = PreparedText.Decode(request[3]);
    if(source == null) return "";
    var lines = new List<string>(source.Split('\n'));
    bool updated = false;
    for (int i = 0; i < lines.Count; i++)
    {
        string line = lines[i] ?? "";
        string trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("//"))
            continue;
        string[] rowParts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (rowParts.Length == 0)
            continue;
        if (rowParts[0].Equals(oreName, StringComparison.OrdinalIgnoreCase))
        {
            lines[i] = oreName + " " + mode;
            updated = true;
            break;
        }
    }

    if (!updated)
        lines.Add(oreName + " " + mode);
    string after = string.Join("\n", lines).Replace("\r", "").TrimEnd();
    MyIni reply = new MyIni();
    reply.Set("UiReply", "oreTimer", request[1]);
    reply.Set("UiReply", "oreBefore64", PreparedText.Encode(source)); reply.Set("UiReply", "oreAfter64", PreparedText.Encode(after));
    reply.Set("UiReply", "notice", "Ore state: " + oreName + " set to " + mode + ".");
    return reply.ToString();
}
public string Input(string command) {
 if(command.StartsWith("ore\n",StringComparison.Ordinal)) return PrepareOreCommand(command);
 MyIni before=new MyIni();WriteEditable(before);
 uiOreDraft=null;uiOreBefore=null;
 uiActions="";
 if(command.StartsWith("menu:",StringComparison.Ordinal)) OpenCarrierMenu((CaLcdMenu)int.Parse(command.Substring(5)));
 else TryHandleCarrierLcdCommand(command);
 MyIni ini=new MyIni();WriteEditable(ini);
 List<MyIniKey> keys=new List<MyIniKey>();ini.GetKeys(keys);
 foreach(MyIniKey key in keys) if(before.Get(key).ToString()==ini.Get(key).ToString()) ini.Delete(key);
 ini.Set("UiReply","actions",uiActions);
 if(uiOreDraft!=null){ini.Set("UiReply","oreBefore64",PreparedText.Encode(uiOreBefore));ini.Set("UiReply","oreAfter64",PreparedText.Encode(uiOreDraft));}
 return ini.ToString();
}
void WriteEditable(MyIni ini) {
ini.Set("UiEdit","maxSpeed",maxSpeed);
ini.Set("UiEdit","arrivalTolerance",arrivalTolerance);
ini.Set("UiEdit","orientationToleranceDeg",orientationToleranceDeg);
ini.Set("UiEdit","emma3SearchRadius",emma3SearchRadius);
ini.Set("UiEdit","emma3ParkingHeight",emma3ParkingHeight);
ini.Set("UiEdit","emma3PlaneClearance",emma3PlaneClearance);
ini.Set("UiEdit","emma3TravelClearance",emma3TravelClearance);
ini.Set("UiEdit","emma3Visualization",emma3Visualization);
ini.Set("UiEdit","emma3AllowMovement",emma3AllowMovement);
ini.Set("UiEdit","emma3ScriptLogging",emma3ScriptLogging);
ini.Set("UiEdit","emma3AllowSeatExitDuringMining",emma3AllowSeatExitDuringMining);
ini.Set("UiEdit","emma3IceReserveEnabled",emma3IceReserveEnabled);
ini.Set("UiEdit","emma3IceReserveMillionLiters",emma3IceReserveMillionLiters);
ini.Set("UiEdit","emma3PluginOreTransfer",emma3PluginOreTransfer);
ini.Set("UiEdit","emma3PluginPowerTransitions",emma3PluginPowerTransitions);
ini.Set("UiEdit","emma3PluginRemoteLink",emma3PluginRemoteLink);
ini.Set("UiEdit","emma3PluginLcdOutput",emma3PluginLcdOutput);
ini.Set("UiEdit","emma3ItemsMode",emma3ItemsMode);
ini.Set("UiEdit","emma3EnabledItems",emma3EnabledItems);
ini.Set("UiEdit","minerStandardDepth",minerStandardDepth);
ini.Set("UiEdit","minerLaneWidth",minerLaneWidth);
ini.Set("UiEdit","minerLaneHeight",minerLaneHeight);
ini.Set("UiEdit","minerForwardSpeed",minerForwardSpeed);
ini.Set("UiEdit","minerReturnSpeed",minerReturnSpeed);
ini.Set("UiEdit","minerAutoServiceEnabled",minerAutoServiceEnabled);
ini.Set("UiEdit","minerAutoServiceCargoPercent",minerAutoServiceCargoPercent);
ini.Set("UiEdit","minerAutoServiceHydrogenPercent",minerAutoServiceHydrogenPercent);
ini.Set("UiEdit","minerStopAtOnePercentFuel",minerStopAtOnePercentFuel);
ini.Set("UiEdit","minerRouteStartExtra",minerRouteStartExtra);
ini.Set("UiEdit","minerMergeAssistedDocking",minerMergeAssistedDocking);
ini.Set("UiEdit","minerHangarEnabled",minerHangarEnabled);
ini.Set("UiEdit","minerUseCount",minerUseCount);
ini.Set("UiEdit","shortRangeDistanceMeters",shortRangeDistanceMeters);
ini.Set("UiEdit","cruiseOffsetMeters",cruiseOffsetMeters);
ini.Set("UiEdit","thrustLimitKn",thrustLimitKn);
ini.Set("UiEdit","thrustBackwardKn",thrustBackwardKn);
ini.Set("UiEdit","thrustUsePercent",thrustUsePercent);
ini.Set("UiEdit","accelerationLimit",accelerationLimit);
ini.Set("UiEdit","turnTestEnabled",turnTestEnabled);
ini.Set("UiEdit","lcdRefreshIntervalTicks",lcdRefreshIntervalTicks);
ini.Set("UiEdit","finishAndHold",finishAndHold);
ini.Set("UiEdit","timerPersistenceEnabled",timerPersistenceEnabled);
}
public void WriteDraft(MyIni ini) {
ini.Set("UiDraft","reportRotation",reportPages.CaptureElapsed(Runtime.LifetimeTicks));
ini.Set("UiDraft","fleetSelection",uiSelectedMiner);
ini.Set("UiDraft","caMenuIndex",caMenuIndex);
ini.Set("UiDraft","caBehaviorPage",caBehaviorPage);
ini.Set("UiDraft","caMinerBehaviorPage",caMinerBehaviorPage);
ini.Set("UiDraft","caEditingValue",caEditingValue);
ini.Set("UiDraft","caRefineryReorderArmed",caRefineryReorderArmed);
ini.Set("UiDraft","caRefineryOreMoving",caRefineryOreMoving);
ini.Set("UiDraft","caRefineryMoveOriginalIndex",caRefineryMoveOriginalIndex);
ini.Set("UiDraft","caEditingIndex",caEditingIndex);
ini.Set("UiDraft","caEditValue",caEditValue);
ini.Set("UiDraft","caThrustEditLimitKn",caThrustEditLimitKn);
ini.Set("UiDraft","caThrustEditBackwardKn",caThrustEditBackwardKn);
ini.Set("UiDraft","caThrustEditUsePercent",caThrustEditUsePercent);
ini.Set("UiDraft","caThrustStepIndex",caThrustStepIndex);
ini.Set("UiDraft","cachedCarrierShipHeight",cachedCarrierShipHeight);
ini.Set("UiDraft","cachedCarrierShipWidth",cachedCarrierShipWidth);
ini.Set("UiDraft","cachedCarrierShipLength",cachedCarrierShipLength);
ini.Set("UiDraft","cachedCarrierHydrogenPercent",cachedCarrierHydrogenPercent);
ini.Set("UiDraft","cachedCarrierCargoPercent",cachedCarrierCargoPercent);
ini.Set("UiDraft","carrierInfoRefreshTicks",carrierInfoRefreshTicks);
ini.Set("UiDraft","carrierInfoRefreshIntervalTicks",carrierInfoRefreshIntervalTicks);
ini.Set("UiDraft","_carrierOreMoveOriginalRaw",_carrierOreMoveOriginalRaw);
if (_carrierOreMoveStaged != null) ini.Set("UiDraft","oreMoveStaged",_carrierOreMoveStaged);
ini.Set("UiDraft","caLcdMenu",(int)caLcdMenu);
}
public void ReadDraft(MyIni ini) {
reportPages.RestoreElapsed(ini.Get("UiDraft","reportRotation").ToInt32(0));
uiSelectedMiner=ini.Get("UiDraft","fleetSelection").ToInt32(uiSelectedMiner);
if(uiFleet.Count>0){uiSelectedMiner=Math.Max(0,Math.Min(uiFleet.Count-1,uiSelectedMiner));uiMiner=uiFleet[uiSelectedMiner];}
caMenuIndex=ini.Get("UiDraft","caMenuIndex").ToInt32(caMenuIndex);
caBehaviorPage=ini.Get("UiDraft","caBehaviorPage").ToInt32(caBehaviorPage);
caMinerBehaviorPage=ini.Get("UiDraft","caMinerBehaviorPage").ToInt32(caMinerBehaviorPage);
caEditingValue=ini.Get("UiDraft","caEditingValue").ToBoolean(caEditingValue);
caRefineryReorderArmed=ini.Get("UiDraft","caRefineryReorderArmed").ToBoolean(caRefineryReorderArmed);
caRefineryOreMoving=ini.Get("UiDraft","caRefineryOreMoving").ToBoolean(caRefineryOreMoving);
caRefineryMoveOriginalIndex=ini.Get("UiDraft","caRefineryMoveOriginalIndex").ToInt32(caRefineryMoveOriginalIndex);
caEditingIndex=ini.Get("UiDraft","caEditingIndex").ToInt32(caEditingIndex);
caEditValue=ini.Get("UiDraft","caEditValue").ToDouble(caEditValue);
caThrustEditLimitKn=ini.Get("UiDraft","caThrustEditLimitKn").ToDouble(caThrustEditLimitKn);
caThrustEditBackwardKn=ini.Get("UiDraft","caThrustEditBackwardKn").ToDouble(caThrustEditLimitKn);
caThrustEditUsePercent=ini.Get("UiDraft","caThrustEditUsePercent").ToDouble(caThrustEditUsePercent);
caThrustStepIndex=ini.Get("UiDraft","caThrustStepIndex").ToInt32(caThrustStepIndex);
cachedCarrierShipHeight=ini.Get("UiDraft","cachedCarrierShipHeight").ToDouble(cachedCarrierShipHeight);
cachedCarrierShipWidth=ini.Get("UiDraft","cachedCarrierShipWidth").ToDouble(cachedCarrierShipWidth);
cachedCarrierShipLength=ini.Get("UiDraft","cachedCarrierShipLength").ToDouble(cachedCarrierShipLength);
cachedCarrierHydrogenPercent=ini.Get("UiDraft","cachedCarrierHydrogenPercent").ToDouble(cachedCarrierHydrogenPercent);
cachedCarrierCargoPercent=ini.Get("UiDraft","cachedCarrierCargoPercent").ToDouble(cachedCarrierCargoPercent);
carrierInfoRefreshTicks=0;
_carrierOreMoveOriginalRaw=ini.Get("UiDraft","_carrierOreMoveOriginalRaw").ToString(_carrierOreMoveOriginalRaw);
if (caRefineryOreMoving && ini.ContainsKey("UiDraft","oreMoveStaged"))
    _carrierOreMoveStaged=ini.Get("UiDraft","oreMoveStaged").ToString("");
else if (caRefineryOreMoving) CancelCarrierOreReorder(); // Older moves already wrote each step.
caLcdMenu=(CaLcdMenu)ini.Get("UiDraft","caLcdMenu").ToInt32((int)caLcdMenu);
}
string uiOreDraft,uiOreBefore;
string GetUiOreRaw(IMyTimerBlock timer)
{
    return _carrierOreMoveStaged ?? uiOreDraft ?? timer.CustomData ?? "";
}
void SetUiOreRaw(IMyTimerBlock timer,string raw) {if(uiOreBefore==null)uiOreBefore=timer.CustomData??"";uiOreDraft=raw;}
}
