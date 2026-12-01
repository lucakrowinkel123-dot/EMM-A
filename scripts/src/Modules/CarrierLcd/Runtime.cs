const string moduleRole = "CarrierLcd", modulePeerRole = "CarrierLcdRelay";
string modulePeerName { get { return Ca("Prog. Block (Pilot)"); } }
bool lcdRestored, lcdSnapshotReady, lcdRecoveryBlocked;
Vector3D lcdPosition, targetPosition;
double lcdForwardThrust, lcdBackwardThrust, lcdMaxThrust;
bool lcdCalibrationValid;

public Program()
{
    InitializeShipNamesForRole(true, true, "LCD");
    RestoreLcdCheckpoint();
    InitializeModule();
    InitializeModuleUi();
    Echo("Carrier LCD 0.10.30B.");
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
}

void RestoreLcdCheckpoint()
{
    MyIni ini = new MyIni();
    if (Storage.Length > 0)
    {
        bool valid = ini.TryParse(Storage) && ReadModuleState(ini);
        string version = ini.Get("Module", "version").ToString("");
        bool renamed = modulePairChanged && (version == moduleProtocol || version == "EMMA-MODULE/0.8.42/1")
            && ini.Get("Module", "identity").ToString("").Length > 0 && ini.Get("Module", "sequence").ToInt64(-1) >= 0
            && new ModuleOperationJournal().Restore(ini.Get("Module", "operation").ToString(""));
        lcdRecoveryBlocked = !valid && !renamed;
        // A renamed pair starts clean and waits for its new Commander's snapshot.
        if (renamed) lcdRestored = true;
        if (valid)
        {
            lcdRestored = true;
            uiLastInputId = ini.Get("Module", "uiLastInputId").ToString("");
            uiLastReply = ini.Get("Module", "uiLastReply").ToString("");
            uiSavedDraft = ini.Get("Module", "uiDraft").ToString("");
            uiDirectPending = ini.Get("Module", "uiDirectPending").ToString("");
            uiVisibleAction = ini.Get("Module", "visibleAction").ToString("");
            uiCommanderEntityId = ini.Get("Module", "uiCommanderEntityId").ToInt64(0);
            uiAuthority = ini.Get("Module", "uiAuthority").ToString("");
            uiRetiredAuthorities = ini.Get("Module", "uiRetiredAuthorities").ToString("");
        }
    }
}

public void Main(string argument, UpdateType updateSource)
{
    pbRuntimeAverage.Observe(Runtime.LifetimeTicks, Runtime.LastRunTimeMs);
    if (!string.IsNullOrWhiteSpace(argument)) { RunLcdInput(argument); return; }
    if ((updateSource & UpdateType.Update1) == 0) { RunLcdInput("Help"); return; }
    UpdateModule();
    if (carrierUi != null) carrierUi.UpdateRuntimeLcdFallback();
    if (lcdRecoveryBlocked) Echo("LCD checkpoint needs attention.");
    else if (!ModuleReady()) { lcdSnapshotReady = false; Echo("Waiting for Carrier Pilot. " + moduleError); EchoCommandFeedback(); }
    else
    {
        carrierHeavyWorkClaimed = false;
        UpdateModuleUi();
        EchoCommandFeedback();
    }
    UpdateScriptLogFlush();
    runtime++;
}

void PublishModuleStatus()
{
    if (lcdRecoveryBlocked) return;
    SendModule(lcdRestored ? "uiReady" : "uiRestoreRequest", lcdRestored ? GetRuntimeReport() : "");
    if (uiDirectPending.Length > 0) SendModule("uiDirect", uiDirectPending);
}

void ReceiveModule(string kind, string payload)
{
    if (lcdRecoveryBlocked) return;
    if (kind == "uiRestore" && !lcdRestored)
    {
        MyIni ini = new MyIni();
        if (!ini.TryParse(payload)) return;
        uiLastInputId = ini.Get("Module", "uiLastInputId").ToString("");
        uiLastReply = ini.Get("Module", "uiLastReply").ToString("");
        uiSavedDraft = ini.Get("Module", "uiDraft").ToString("");
        InitializeModuleUi();
    Echo("Carrier LCD 0.10.30B.");
        lcdRestored = true;
        SaveState();
        SendModule("uiReady", GetRuntimeReport());
        return;
    }
    ReceiveUiMessage(kind, payload);
}

void ReadLcdFlight(MyIni ini)
{
    Vector3D position, target;
    if (!TryParseV3(ini.Get("UiFlight", "position").ToString(""), out position)
        || !TryParseV3(ini.Get("UiFlight", "target").ToString(""), out target)) return;
    lcdPosition = position; targetPosition = target;
    lcdForwardThrust = ini.Get("UiFlight", "forward").ToDouble(0);
    lcdBackwardThrust = ini.Get("UiFlight", "backward").ToDouble(0);
    lcdMaxThrust = ini.Get("UiFlight", "max").ToDouble(0);
    lcdCalibrationValid = ini.Get("UiFlight", "calibrated").ToBoolean(false);
    emma3ScriptLogging = ini.Get("Ui", "emma3ScriptLogging").ToBoolean(true);
    lcdSnapshotReady = true;
}

Vector3D GetControlledPosition() { return lcdPosition; }
double GetDetectedMaxCarrierThrustN() { return lcdMaxThrust; }
bool IsCruiseTurnMeasurementValid() { return lcdCalibrationValid; }


void SaveState()
{
    if (!lcdRestored || lcdRecoveryBlocked) return;
    MyIni ini = new MyIni(), draft = new MyIni();
    WriteModuleState(ini);
    if (carrierUi != null) carrierUi.WriteDraft(draft);
    ini.Set("Module", "uiLastInputId", uiLastInputId);
    ini.Set("Module", "uiLastReply", uiLastReply);
    ini.Set("Module", "uiDraft", draft.ToString());
    ini.Set("Module", "uiDirectPending", uiDirectPending);
    ini.Set("Module", "visibleAction", uiVisibleAction);
    ini.Set("Module", "uiCommanderEntityId", uiCommanderEntityId);
    ini.Set("Module", "uiAuthority", uiAuthority);
    ini.Set("Module", "uiRetiredAuthorities", uiRetiredAuthorities);
    Storage = ini.ToString();
}
