readonly Queue<string> uiInputs = new Queue<string>();
string uiPendingId = "", uiPendingInput = "", carrierLcdFields = "", uiDirectReceipt = "", uiGeneration = "";

bool TryHandleCarrierLcdCommand(string command)
{
    var text = (command??"").Trim().ToLowerInvariant();
    if(text!="up"&&text!="w"&&text!="down"&&text!="s"&&text!="apply"&&text!="e"
        &&text!="back"&&text!="c"&&text!="cursortoggle"&&text!="cursor toggle")return false;
    QueueUiInput(text);return true;
}
void QueueUiInput(string command)
{
    if(!ModuleReady() || !carrierLcdModuleReady) { ScriptLog("Menu waiting for Carrier LCD.");return; }
    if(uiInputs.Count>=32) {ScriptLog("Menu input queue full.");return;}
    uiInputs.Enqueue(command);PublishUiInput();
    if (captureCommandFeedback) CommandFeedback("Menu input queued for Carrier LCD.");
}
void PublishUiInput()
{
    RefreshCarrierItems();
    if(uiPendingId.Length==0 && uiInputs.Count>0) {
        uiPendingId=NextModuleId();uiPendingInput=uiInputs.Dequeue();SaveState();
    }
    MyIni ini=new MyIni();WriteUiSnapshot(ini);
    ini.Set("Ui", "authority", moduleIdentity);
    if (uiDirectReceipt.Length > 0) ini.Set("Ui","lastMenuReceipt",uiDirectReceipt);
    if(uiPendingId.Length>0) {
        ini.Set("UiInput","id",uiPendingId);ini.Set("UiInput","command",uiPendingInput);
        SendModule("uiInput",ini.ToString());
    } else SendModule("uiSnapshot",ini.ToString());
}
bool ReceiveUiMessage(string kind,string payload)
{
    bool direct = kind == "uiDirect";
    if (!direct && kind != "uiReply" && kind != "uiDisplay") return false;
    int end = direct ? payload.IndexOf('\n') : -1;
    if (direct && end <= 0) return true;
    MyIni ini=new MyIni();if(!ini.TryParse(payload.Substring(end + 1)))return true;
    if(kind=="uiDisplay") {
        AcceptItemsProjection(ini);
        var fields = ini.Get("Display", "fields").ToString("");
        if (fields != "" && fields != carrierLcdFields)
            pluginLcdMarker = "EMMA3_LCD|1|" + (++pluginLcdSequence) + "|" + (carrierLcdFields = fields);
        return true;
    }
    var id = direct ? payload.Substring(0, end) : ini.Get("UiReply","id").ToString("");
    if (direct)
    {
        var prefix = id + "\n";
        if (uiDirectReceipt.StartsWith(prefix, StringComparison.Ordinal)) { SendModule("uiAck", uiDirectReceipt); return true; }
        int slash = id.LastIndexOf('/');
        var previous = uiDirectReceipt.StartsWith(id.Substring(0, slash + 1), StringComparison.Ordinal)
            && uiDirectReceipt.Length > 0 ? uiDirectReceipt.Split('\n')[0] : "";
        if (!ModuleOperationJournal.IsNewer(id, previous))
        { SendModule("uiAck", prefix + "Menu action expired."); return true; }
        uiDirectReceipt = prefix + "Menu action interrupted. Check Carrier status.";
        SaveState();
        captureCommandFeedback = true;
        CommandFeedback("Menu settings applied.");
    }
    else if (uiPendingId.Length == 0 || id != uiPendingId) return true;
    if (ini.Get("UiReply", "generation").ToString("-") != uiGeneration
        || ini.Get("UiReply", "authority").ToString("") != moduleIdentity)
        ScriptLog("Menu action expired; refresh the Carrier LCD.");
    else
    {
    ApplyUiEdits(ini);
    if(ini.ContainsKey("UiReply","oreAfter") || ini.ContainsKey("UiReply","oreAfter64")) {
        IMyTimerBlock timer=FindOreTimer();
        string before = ini.Get("UiReply","oreBefore").ToString(""),after=ini.Get("UiReply","oreAfter").ToString("");
        if(ini.ContainsKey("UiReply","oreAfter64")) {
            before=PreparedText.Decode(ini.Get("UiReply","oreBefore64").ToString(""));
            after=PreparedText.Decode(ini.Get("UiReply","oreAfter64").ToString(""));
        }
        if(before!=null && after!=null && timer!=null && (!ini.ContainsKey("UiReply","oreTimer") || timer.EntityId==ini.Get("UiReply","oreTimer").ToInt64(0))
            && (timer.CustomData==before||timer.CustomData==after)) {
            timer.CustomData=after;
            var notice = ini.Get("UiReply","notice").ToString("");if(notice.Length>0)ScriptLog(notice);
        }
        else ScriptLog("Ore list changed while applying menu input; refreshed.");
    }
    foreach(string action in ini.Get("UiReply","actions").ToString("").Split('\n')) {
        if(action=="am:on")SetFullAutoEnabledFromUi(true);
        else if(action=="am:off")SetFullAutoEnabledFromUi(false);
        else if(action=="recall")StartMinerRecall();
        else if(action=="continue")RequestEmma3Continue();
        else if(action=="full-reset-prepare" || action=="full-reset-confirm" || action=="full-reset-cancel")
        { CancelPendingUiInput(); RequestFleetControl(action); }
        else if(action=="reset"){CancelPendingUiInput();RequestFleetControl("soft-reset");}
        else if(action=="clearlog"){ClearScriptLogQueue(); CommandFeedback("Script log queue cleared.");}
        else if(action=="items")LoadCarrierItems();
        else if(action.StartsWith("lost:",StringComparison.Ordinal))ReportFleetLost(action.Substring(5));
        else if(action.StartsWith("deploy:",StringComparison.Ordinal))RequestMinerHangarAction(action.Substring(7),true);
        else if(action.StartsWith("recall:",StringComparison.Ordinal))RequestMinerHangarAction(action.Substring(7),false);
        else if(action.Length>0) CommandFeedback("Unknown LCD action. Check the LCD and Commander versions.");
    }
    WriteEmma3Settings();WriteMinerBehaviorSettings();SendCarrierStatusNow();
    }
    if (direct)
    {
        if (fleetConsoleRequestNotice.Length > 0 && lastCommandFeedback == fleetConsoleRequestNotice) fleetUiReceiptId = id;
        captureCommandFeedback = false;
        uiDirectReceipt = id + "\n" + lastCommandFeedback;
    }
    else uiPendingId=uiPendingInput="";
    SaveState();
    if (direct) SendModule("uiAck", uiDirectReceipt);
    PublishUiInput();
    return true;
}

// The Carrier LCD renders; authoritative actions above remain here.
void UpdateCarrierLcd() { }
void UpdateReportLcd() { }
void InitializeReportLcd() { }
void ConfigureCarrierLcd() { }
void RefreshCachedCarrierDimensions() { }
void UpdateCarrierInfoCache() { }
int GetCarrierLcdStateFingerprint() { return 0; }
void ShowStartupScreen(List<string> missing) { Echo("Missing: "+string.Join(", ",missing)); }
void OpenCarrierMenu(CaLcdMenu menu) { QueueUiInput("menu:"+(int)menu); }
