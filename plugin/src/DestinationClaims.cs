using System;
using System.Collections.Generic;

namespace EMMA3.Client
{
    // One instance per world in the local plugin. All calls are on the game thread.
    internal sealed class DestinationClaims
    {
        private readonly Dictionary<string, string> owners =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal bool Available(string carrier, string fingerprint)
        {
            string owner;
            return !owners.TryGetValue(fingerprint, out owner) || string.Equals(owner, carrier, StringComparison.OrdinalIgnoreCase);
        }

        internal bool Publish(string carrier, string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint) || !Available(carrier, fingerprint)) return false;
            owners[fingerprint] = carrier;
            return true;
        }

        internal bool Release(string carrier, string fingerprint)
        {
            if (!owners.ContainsKey(fingerprint) || !Available(carrier, fingerprint)) return false;
            return owners.Remove(fingerprint);
        }
    }
}
