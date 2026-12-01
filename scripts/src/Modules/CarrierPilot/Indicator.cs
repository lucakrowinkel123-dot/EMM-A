bool indicatorMinersMining;
int indicatorMiningSettingsTick = -10000;

bool IsCarrierIndicator(IMyLightingBlock block)
{
    return !block.Closed && block.CubeGrid == Me.CubeGrid
        && string.Equals(block.CustomName, indicatorLightName, StringComparison.OrdinalIgnoreCase);
}

void ReadMiningIndicatorSettings(MyIni ini)
{
    indicatorMinersMining = ini.Get("Flight", "miningMiners").ToBoolean(false);
    indicatorMiningSettingsTick = moduleTick;
}

bool IndicatorMiningActive()
{
    return indicatorMinersMining && ModuleReady() && !moduleRecoveryBlocked && !scriptPaused
        && !autopilotEnabled && moduleTick - indicatorMiningSettingsTick <= 180
        && flightCache.LinearVelocity.LengthSquared() <= mineStationarySpeedMps * mineStationarySpeedMps;
}
