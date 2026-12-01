
string carrierItemsSource = null;
long carrierItemsTimer;
void LoadCarrierItems()
{
    carrierItemsSource = null;
    RefreshCarrierItems();
}
bool RefreshCarrierItems()
{
    itemsTimer = GridTerminalSystem.GetBlockWithName(Ca("Items")) as IMyTimerBlock;
    var source = itemsTimer == null ? "" : itemsTimer.CustomData ?? "";
    long id = itemsTimer == null ? 0 : itemsTimer.EntityId;
    if (carrierItemsSource == source && carrierItemsTimer == id) return true;
    if (!PublishPreparedItems("error:" + (source.Length > 65536 ? "Items timer exceeds 65536 characters." : "Waiting for Carrier LCD item catalog."))) return false;
    carrierItemsSource = source; carrierItemsTimer = id;
    return true;
}
bool PublishPreparedItems(string catalog)
{
    itemsMenuError = catalog.StartsWith("error:", StringComparison.Ordinal) ? catalog.Substring(6) : "";
    MyIni bridge;
    if (!TryReadEmma3Bridge(out bridge)) return false;
    if (bridge.Get("EMMA3", "itemsCatalog").ToString("") != catalog)
    { bridge.Set("EMMA3", "itemsCatalog", catalog); WriteEmma3Bridge(bridge); }
    return true;
}
void AcceptItemsProjection(MyIni ini)
{
    if (!RefreshCarrierItems()) return;
    var catalog = ini.Get("Display", "itemsCatalog").ToString("");
    if (!ModuleReady() || !carrierLcdModuleReady || carrierItemsSource.Length > 65536
        || ini.Get("Display", "itemsTimer").ToInt64(-1) != carrierItemsTimer
        || ini.Get("Display", "itemsSource").ToString("") != PreparedText.Encode(carrierItemsSource)
        || catalog.Length > 196610 || catalog.IndexOf('\n') >= 0 || catalog.IndexOf('\r') >= 0
        || !(catalog.StartsWith("1:", StringComparison.Ordinal) || catalog.StartsWith("error:", StringComparison.Ordinal))) return;
    PublishPreparedItems(catalog);
}
bool TryHandleOreNameStateCommand(string command)
{
    var parts = command.ToLowerInvariant().Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length != 2 || parts[0] == "fullauto" || parts[0] == "autopilot"
        || !(parts[1] == "on" || parts[1] == "off" || parts[1] == "p" || parts[1] == "priority" || parts[1] == "y" || parts[1] == "u" || parts[1] == "x")) return false;
    IMyTimerBlock timer = FindOreTimer();
    if (!ModuleReady() || !carrierLcdModuleReady || timer == null || uiPendingId.Length > 0 || uiInputs.Count > 0)
    { ScriptLog("Ore input held: LCD unavailable, timer missing or menu busy."); return true; }
    uiPendingId = NextModuleId();
    uiPendingInput = "ore\n" + timer.EntityId + "\n" + command + "\n" + PreparedText.Encode(timer.CustomData ?? "");
    SaveState(); PublishUiInput();
    ScriptLog("Ore input sent to Carrier LCD.");
    return true;
}
void CancelPendingUiInput()
{
    // Stop invalidates unseen direct LCD actions as well as queued shortcuts.
    uiGeneration = NextModuleId();
    uiPendingId = uiPendingInput = "";
    uiInputs.Clear();
}

IMyTimerBlock FindOreTimer()
{
    return GridTerminalSystem.GetBlockWithName(oreNameTimerTag) as IMyTimerBlock;
}
