using System;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;

namespace EMMA3.Client
{
    // The four sections can belong to different requests. Track each independently.
    internal sealed class HangarTimerLog
    {
        private static readonly string[][] Fields =
        {
            new[] { "HangarManager", "Request", "Command", "Hangar", "Slot" },
            new[] { "HangarManagerRecovery", "Recovery", "HangarEntityId", "Phase", "InitialContents" },
            new[] { "HangarManagerResult", "Result", "Command", "Status", "Message" },
            new[] { "HangarManagerPose", "Pose", "Hangar", "Status", "Center", "Forward", "Up", "HalfExtent", "Error" }
        };
        private readonly string[] lastSections = new string[Fields.Length];
        private IMyTerminalBlock timer, carrier;
        private string timerName, lastData;
        private object session;

        public void Bind(IMyTerminalBlock owner, IMyTerminalBlock candidate, string name)
        {
            if (candidate == null || owner == null) { Detach(); return; }
            if (!ReferenceEquals(timer, candidate) || !ReferenceEquals(carrier, owner) || timerName != name
                || !ReferenceEquals(session, MyAPIGateway.Session))
            {
                Detach();
                timer = candidate;
                carrier = owner;
                timerName = name;
                session = MyAPIGateway.Session;
                timer.CustomDataChanged += Observe;
            }
            Observe(candidate); // Also catches the initial snapshot and replication without a change event.
        }

        public void Detach()
        {
            if (timer == null) return;
            timer.CustomDataChanged -= Observe;
            timer = carrier = null;
            session = null;
            lastData = null;
            Array.Clear(lastSections, 0, lastSections.Length);
        }

        private void Observe(IMyTerminalBlock changed)
        {
            try
            {
                var player = MyAPIGateway.Session?.Player;
                if (!ReferenceEquals(changed, timer) || !ReferenceEquals(session, MyAPIGateway.Session) || player == null
                    || carrier.Closed || carrier.MarkedForClose || changed.Closed || changed.MarkedForClose
                    || changed.CubeGrid != carrier.CubeGrid || changed.CustomName != timerName
                    || !carrier.HasPlayerAccess(player.IdentityId) || !changed.HasPlayerAccess(player.IdentityId)) return;
                string data = changed.CustomData ?? "";
                if (data == lastData) return;
                lastData = data;
                var ini = new MyIni();
                string prefix = "HangarManager [" + timerName + " " + changed.EntityId + "] ";
                MyIniParseResult error;
                if (!ini.TryParse(data, out error))
                {
                    Emma3Log.Script("Carrier", prefix + "Invalid timer data: " + error, changed.CubeGrid?.EntityId ?? 0, changed.EntityId, timerName);
                    return;
                }
                for (int i = 0; i < Fields.Length; i++)
                {
                    string[] keys = Fields[i];
                    string section = keys[0];
                    if (!ini.ContainsSection(section)) { lastSections[i] = null; continue; }
                    string id = ini.Get(section, "RequestId").ToString("?");
                    var entry = new StringBuilder(keys[1]).Append(" #").Append(id);
                    for (int k = 2; k < keys.Length; k++)
                    {
                        string key = keys[k];
                        string value = ini.Get(section, key).ToString("");
                        if (value.Length == 0) continue;
                        if (key == "InitialContents" && value == "-1") value = "unknown (-1)";
                        entry.Append(" ").Append(key).Append("=").Append(value.Replace("\r", "").Replace("\n", " "));
                    }
                    string line = entry.ToString();
                    if (lastSections[i] == line) continue;
                    Emma3Log.Script("Carrier", prefix + line, changed.CubeGrid?.EntityId ?? 0, changed.EntityId, timerName);
                    lastSections[i] = line;
                }
            }
            catch (Exception ex)
            {
                // A timer can disappear during replication. Diagnostics must never interrupt its writer.
                Emma3Log.Error("HangarManager timer log collection failed: " + ex.GetBaseException().Message);
            }
        }
    }
}
