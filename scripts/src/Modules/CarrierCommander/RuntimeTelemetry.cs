string runtimePublishedOwn = "", runtimePublishedPeer = "", runtimePublishedLcd = "";
void PublishPluginLcdPayload()
{
    if (!carrierLcdModuleReady && carrierLcdFields.Length > 0)
    { carrierLcdFields = ""; pluginLcdMarker = "EMMA3_LCD|1|" + (++pluginLcdSequence) + "||"; }
    string own = GetRuntimeReport(), lcd = emma3PluginLcdOutput ? pluginLcdMarker : "";
    if (runtimePublishedOwn != own || runtimePublishedPeer != pilotRuntimeReport || runtimePublishedLcd != lcd)
    {
        runtimePublishedOwn = own; runtimePublishedPeer = pilotRuntimeReport; runtimePublishedLcd = lcd;
        publishedPluginLcdMarker = own + "\n" + pilotRuntimeReport + (lcd.Length > 0 ? "\n" + lcd : "");
    }
    if (carrierPluginInfoTimer != null)
    {
        if (carrierPluginInfoTimer.CustomData != publishedPluginLcdMarker)
            carrierPluginInfoTimer.CustomData = publishedPluginLcdMarker;
    }
    else if (lcd.Length > 0) Echo(lcd);
}
