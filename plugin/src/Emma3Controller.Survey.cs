using System.Collections.Generic;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        // Completed mining can evict a map. Keep its scan credit for this session.
        private readonly HashSet<long> scannedAsteroids = new HashSet<long>();

        private readonly Dictionary<long, BoundingSphereD> scanFootprints = new Dictionary<long, BoundingSphereD>();
        private readonly LinkedList<long> scanOrder = new LinkedList<long>();
        private void RecordCompletedScan(AsteroidMap map)
        {
            if (!blocks.CanPublishMap(map)) return;
            scanFootprints[map.EntityId] = map.ScanSphere;
            cache[map.EntityId] = map;
            scanOrder.Remove(map.EntityId);
            scanOrder.AddLast(map.EntityId);
            long samples = 0;
            foreach (var entry in cache.Values)
            {
                samples += entry.Samples.Count;
                foreach (var ore in entry.OreSamples.Values) samples += ore.Count;
            }
            while (scanOrder.Count > 0 && (scanOrder.Count > 16 || samples > 250000))
            {
                if (scanOrder.Count == 1 && planningActive) break; // Keep the current candidate through selection.
                long oldest = scanOrder.First.Value;
                scanOrder.RemoveFirst();
                AsteroidMap evicted;
                if (!cache.TryGetValue(oldest, out evicted)) continue;
                samples -= evicted.Samples.Count;
                foreach (var ore in evicted.OreSamples.Values) samples -= ore.Count;
                cache.Remove(oldest);
            }
            // Active planning and mission objects retain their own map reference.
            scannedAsteroids.Add(map.EntityId);
            AddDetectedOresToTimer(map);
        }
    }
}
