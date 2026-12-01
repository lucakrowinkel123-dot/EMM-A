using System;

namespace EMMA3.Client
{
    internal static class SetupRegistration
    {
        internal static bool TryNext(long[] planned, long[] registered, bool[] stored, out int next)
        {
            next = -1;
            if (planned == null || registered == null || stored == null || planned.Length != 1
                || registered.Length != stored.Length || registered.Length > planned.Length) return false;
            for (int i = 0; i < planned.Length; i++)
            {
                if (planned[i] <= 0 || Array.IndexOf(planned, planned[i]) != i) return false;
                if (i >= registered.Length) continue;
                if (registered[i] != planned[i] || !stored[i] && i + 1 < registered.Length) return false;
            }
            next = registered.Length;
            if (next != 0 && !stored[next - 1]) next--;
            return true;
        }
    }
}
