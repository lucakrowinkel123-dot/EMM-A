CarrierUi carrierUi;
long uiCommanderEntityId;
string uiAuthority = "", uiRetiredAuthorities = "";
string uiLastInputId="",uiLastReply="",uiSavedDraft="";
int uiNextRender, uiNextReport, uiSnapshotTick = -10000;
string uiDirectPending = "", uiMenuNotice = "", uiGeneration = "", uiVisibleAction = "", uiVisibleResult = "";

string GetLcdMenuNotice()
{
    return uiDirectPending.Length > 0 ? "Waiting for Carrier reply." : uiMenuNotice;
}

void RunLcdInput(string argument)
{
    string key = (argument ?? "").Trim().ToLowerInvariant();
    string text;
    string reason = lcdRecoveryBlocked ? "LCD checkpoint needs recovery." : !ModuleReady() ? "Waiting for the Carrier Pilot link. " + moduleError : !lcdRestored ? "Waiting for the saved menu from Commander." : !lcdSnapshotReady || runtime - uiSnapshotTick > 180 ? "Waiting for a fresh Carrier status." : "";
    if (key == "status") text = reason.Length > 0 ? reason : uiDirectPending.Length > 0 ? "Waiting for Commander to acknowledge the menu action." : "Carrier LCD ready.";
    else if (key != "up" && key != "w" && key != "down" && key != "s" && key != "apply" && key != "e"
        && key != "back" && key != "c" && key != "cursortoggle" && key != "cursor toggle")
        text = (key == "help" || key.Length == 0 ? "" : "Unknown LCD command. ") + "Use Up, Down, Apply, Back, CursorToggle or Status.";
    else if (reason.Length > 0) text = "Input held. " + reason;
    else if (uiDirectPending.Length > 0) text = "Waiting for the Carrier to answer the previous menu action.";
    else
    {
        uiVisibleAction = uiVisibleResult = uiMenuNotice = "";
        string changes = carrierUi.Input(key);
        var reply = new MyIni();
        reply.TryParse(changes);
        reply.Set("UiReply", "generation", uiGeneration);
        reply.Set("UiReply", "authority", uiAuthority);
        var edits = new List<MyIniKey>();
        reply.GetKeys("UiEdit", edits);
        if (edits.Count > 0 || reply.ContainsKey("UiReply", "oreAfter") || reply.ContainsKey("UiReply", "oreAfter64")
            || reply.Get("UiReply", "actions").ToString("").Length > 0)
        {
            uiDirectPending = NextModuleId() + "\n" + reply.ToString();
            SaveState();
            SendModule("uiDirect", uiDirectPending);
            text = "Menu action sent. Waiting for the Carrier.";
        }
        else { SaveState(); text = "Menu updated."; }
        uiNextRender = 0;
    }
    CommandFeedback(text);
    EchoCommandFeedback();
}
void InitializeModuleUi()
{
    carrierUi=new CarrierUi(this);
    MyIni ini=new MyIni();if(ini.TryParse(uiSavedDraft))carrierUi.ReadDraft(ini);
}
bool ReceiveUiMessage(string kind,string payload)
{
    if (kind == "uiAck")
    {
        int end = payload.IndexOf('\n');
        if (end > 0 && uiDirectPending.StartsWith(payload.Substring(0, end + 1), StringComparison.Ordinal))
        {
            uiVisibleAction = payload.Substring(0, end + 1);
            uiDirectPending = "";
            SaveState();
            string result = payload.Substring(end + 1);
            uiVisibleResult = result;
            uiMenuNotice = result.Replace('\r', ' ').Replace('\n', ' ');
            CommandFeedback(result);
            uiNextRender = 0;
        }
        return true;
    }
    if(kind!="uiSnapshot"&&kind!="uiInput")return false;
    if(carrierUi==null || !lcdRestored)return true;
    MyIni ini=new MyIni();if(!ini.TryParse(payload))return true;
    if (!ReadUiAuthority(ini)) return true;
    ReadLcdFlight(ini);
    string receipt = ini.Get("Ui","lastMenuReceipt").ToString("");
    if (uiVisibleAction.Length > 0 && receipt.StartsWith(uiVisibleAction, StringComparison.Ordinal))
    {
        string result = receipt.Substring(uiVisibleAction.Length);
        if (result != uiVisibleResult)
        {
            uiVisibleResult = result;
            uiMenuNotice = result.Replace('\r',' ').Replace('\n',' ');
            CommandFeedback(result);
            uiNextRender = 0;
        }
    }
    if(kind=="uiSnapshot") {carrierUi.ReadSnapshot(ini);uiSnapshotTick=runtime;uiGeneration=ini.Get("Ui","generation").ToString("-");return true;}
    if (uiDirectPending.Length > 0) return true;
    string id=ini.Get("UiInput","id").ToString("");
    if(id==uiLastInputId){SendModule("uiReply",uiLastReply);return true;}
    if(!ModuleOperationJournal.IsNewer(id,uiLastInputId))return true;
    carrierUi.ReadSnapshot(ini);uiSnapshotTick=runtime;
    uiGeneration=ini.Get("Ui","generation").ToString("-");
    MyIni reply=new MyIni();reply.TryParse(carrierUi.Input(ini.Get("UiInput","command").ToString("")));
    reply.Set("UiReply","id",id);
    reply.Set("UiReply","generation",uiGeneration);
    reply.Set("UiReply","authority",uiAuthority);
    uiLastInputId=id;uiLastReply=reply.ToString();
    SaveState();SendModule("uiReply",uiLastReply);uiNextRender=0;
    return true;
}
void UpdateModuleUi()
{
    if (carrierUi == null || !ModuleReady() || !lcdSnapshotReady) return;
    carrierUi.UpdateCarrierInfoCache();
    // Give the report its own write tick so the main panel cannot consume its native write budget.
    if (carrierUi.ReportPageChanged() || runtime >= uiNextReport)
    {
        uiNextReport = runtime + 300;
        carrierUi.Render(true);
    }
    else if (runtime >= uiNextRender)
    {
        uiNextRender = runtime + Math.Max(60, carrierUi.RefreshIntervalTicks);
        carrierUi.Render(false);
    }
}
void SendUiDisplay(string main,string report)
{
    MyIni ini=new MyIni();ini.Set("Display","fields",EncodeCarrierLcdFields(main, report));
    carrierUi.WriteItemsProjection(ini);
    SendModule("uiDisplay",ini.ToString());
}
string EncodeCarrierLcdFields(string main, string report)
{
    var text = new StringBuilder();
    LcdWireText.AppendPluginLcd(text, main);
    text.Append('|');
    LcdWireText.AppendPluginLcd(text, report);
    return text.ToString();
}

bool ReadUiAuthority(MyIni ini)
{
    long sender = ini.Get("Ui", "commanderEntityId").ToInt64(0);
    string authority = ini.Get("Ui", "authority").ToString("");
    // Older modules may finish their existing receipt stream during an upgrade.
    // Once a stamped authority is established, unstamped traffic cannot replace it.
    if (sender == 0 && authority.Length == 0 && uiAuthority.Length == 0) return true;
    if (sender <= 0 || authority.Length == 0 || authority.IndexOf('|') >= 0 || authority.IndexOf('/') >= 0) return false;
    string key = sender.ToString() + "/" + authority;
    if (uiRetiredAuthorities.IndexOf("|" + key + "|", StringComparison.Ordinal) >= 0) return false;
    string input = ini.Get("UiInput", "id").ToString("");
    if (input.Length > 0 && (!input.StartsWith(authority + "/", StringComparison.Ordinal)
        || !ModuleOperationJournal.IsNewer(input, ""))) return false;
    if (uiCommanderEntityId != sender || uiAuthority != authority)
    {
        if (uiAuthority.Length > 0)
            uiRetiredAuthorities += "|" + uiCommanderEntityId.ToString() + "/" + uiAuthority + "|";
        // Preserve a migrated receipt when the authenticated owner stayed the same.
        if (!uiLastInputId.StartsWith(authority + "/", StringComparison.Ordinal))
            uiLastInputId = uiLastReply = "";
        uiDirectPending = uiVisibleAction = uiVisibleResult = uiMenuNotice = "";
        uiCommanderEntityId = sender;
        uiAuthority = authority;
        SaveState();
    }
    return true;
}