string lastCommandFeedback = "";
bool captureCommandFeedback;

void CommandFeedback(string text) { lastCommandFeedback = text ?? ""; }
void EchoCommandFeedback()
{
    if (lastCommandFeedback.Length != 0) Echo(lastCommandFeedback);
}
void RunCommandWithFeedback(string argument)
{
    string command = (argument ?? "").Trim();
    if (command.Length == 0) command = "Help";
    captureCommandFeedback = !command.StartsWith("Plugin", StringComparison.OrdinalIgnoreCase);
    if (captureCommandFeedback) CommandFeedback("");
    try { RemoteCommand(command); }
    finally
    {
        if (captureCommandFeedback)
        {
            if (lastCommandFeedback.Length == 0) CommandFeedback("No result reported for " + command + ". Run Status to check the current operation.");
            EchoCommandFeedback();
        }
        captureCommandFeedback = false;
    }
}
