using System;

namespace EMMA3.Client
{
    internal static class SetupPackageCommand
    {
        internal static bool TryRead(string raw, out string action, out int count)
        {
            string text = (raw ?? "").Trim(), check = "/emma setup-check";
            count = 0;
            if (text.Equals(check, StringComparison.OrdinalIgnoreCase) || text.StartsWith(check + " ", StringComparison.OrdinalIgnoreCase))
            {
                action = "check";
                if (text.Length > check.Length && (!int.TryParse(text.Substring(check.Length).Trim(), out count) || count != 1))
                    count = -1;
                return true;
            }
            foreach (string upgrade in new[] { "update-check", "update-apply", "update-status", "update-resume", "update-station" })
                if (text.Equals("/emma " + upgrade, StringComparison.OrdinalIgnoreCase)) { action = upgrade; return true; }
            if (text.Equals("/emma setup-status", StringComparison.OrdinalIgnoreCase)) { action = "status"; return true; }
            if (text.Equals("/emma setup-apply", StringComparison.OrdinalIgnoreCase)) { action = "apply"; return true; }
            action = "";
            return false;
        }

        internal static int NextCheck(int request, int response)
        {
            int latest = Math.Max(0, Math.Max(request, response));
            return latest == int.MaxValue ? 0 : latest + 1;
        }

        internal static bool ReadyToApply(int check, int receipt, string state, int applied) =>
            check > 0 && check == receipt && "ready".Equals(state, StringComparison.Ordinal) && check > applied;
    }
}
