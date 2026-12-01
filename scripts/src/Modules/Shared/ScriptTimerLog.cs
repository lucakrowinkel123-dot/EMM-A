const string scriptTimerLogHeader = "EMMA3_TIMER_LOG|1\n";
const int scriptTimerLogLimit = 8192;
readonly long scriptTimerLogEpoch = DateTime.UtcNow.Ticks;
long scriptTimerLogSequence;
readonly List<IMyTimerBlock> scriptLogTimers = new List<IMyTimerBlock>();

void ScriptLog(string text)
{
    if (captureCommandFeedback) CommandFeedback(text);
    if (!emma3ScriptLogging) return;
    if (_scriptLogPending.Count >= scriptLogPendingLimit) _scriptLogPending.RemoveAt(0);
    text = text ?? "";
    _scriptLogPending.Add(text.Length > 2048 ? text.Substring(0, 2048) + "..." : text);
}

void FlushScriptLog()
{
    string suffix = "Script Log";
    string name = moduleRole.StartsWith("Miner", StringComparison.Ordinal) ? Mi(suffix) : Ca(suffix);
    GridTerminalSystem.GetBlocksOfType(scriptLogTimers, timer => timer.CubeGrid == Me.CubeGrid && timer.CustomName == name);
    if (scriptLogTimers.Count != 1) return;
    IMyTimerBlock log = scriptLogTimers[0];
    int count = LowAllocationText.CountScriptLogBatch(_scriptLogPending, scriptLogFlushBatchSize, 4096);
    _scriptLogSb.Clear();
    for (int i = 0; i < count; i++)
    {
        _scriptLogSb.Append(Me.EntityId).Append(':').Append(scriptTimerLogEpoch).Append(':')
            .Append(scriptTimerLogSequence + i + 1).Append('|');
        LowAllocationText.AppendScriptLog(_scriptLogSb, _scriptLogPending[i]);
        _scriptLogSb.Append('\n');
    }
    string output = AppendTimerLog(log.CustomData, _scriptLogSb.ToString());
    if (output == null || count == 0) return;
    log.CustomData = output;
    if (log.CustomData != output) return;
    scriptTimerLogSequence += count;
    _scriptLogPending.RemoveRange(0, count);
}

string AppendTimerLog(string existing, string records)
{
    if (string.IsNullOrEmpty(existing)) existing = scriptTimerLogHeader;
    else if (!existing.StartsWith(scriptTimerLogHeader, StringComparison.Ordinal)) return null;
    if (records.Length > scriptTimerLogLimit - scriptTimerLogHeader.Length) return null;
    int discard = existing.Length + records.Length - scriptTimerLogLimit;
    if (discard > 0)
    {
        int end = existing.IndexOf('\n', discard + scriptTimerLogHeader.Length - 1);
        existing = scriptTimerLogHeader + (end < 0 ? "" : existing.Substring(end + 1));
    }
    return existing + records;
}

void ClearScriptLogQueue() { _scriptLogPending.Clear(); }
