using System;
using System.Collections.Generic;

namespace EMMA3.Client
{
    internal static class BridgeSpawnSelection
    {
        internal const int Unavailable = -1;
        internal const int Ambiguous = -2;

        internal static int Find(string carrier, IReadOnlyList<string> labels)
        {
            string expected = carrier + " Bridge";
            int match = Unavailable;
            for (int i = 0; i < labels.Count; i++)
            {
                if (!string.Equals(labels[i], expected, StringComparison.Ordinal)) continue;
                if (match >= 0) return Ambiguous;
                match = i;
            }
            return match;
        }
    }
}
