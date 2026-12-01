using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private void ContinueBackgroundScan()
        {
            if (frame < nextBackgroundRefresh && backgroundIndex >= backgroundCandidates.Count)
                return;
            if (backgroundIndex >= backgroundCandidates.Count)
            {
                backgroundCandidates.Clear();
                Vector3D current = blocks.CarrierRemote.GetPosition();
                BoundingSphereD sphere = new BoundingSphereD(current, settings.SearchRadius);
                var entities = new List<MyEntity>();
                MyGamePruningStructure.GetAllEntitiesInSphere(ref sphere, entities);
                var seen = new HashSet<long>();
                if (entities != null)
                    foreach (MyEntity entity in entities)
                    {
                        var voxel = entity as MyVoxelBase;
                        if (voxel == null || voxel is MyPlanet || voxel.Closed || voxel.MarkedForClose || !seen.Add(voxel.EntityId))
                            continue;
                        backgroundCandidates.Add(voxel);
                    }

                backgroundCandidates.Sort((a, b) => DistanceToBox(current, a.PositionComp.WorldAABB).CompareTo(DistanceToBox(current, b.PositionComp.WorldAABB)));
                backgroundIndex = 0;
                nextBackgroundRefresh = frame + 3600;
            }

            if (!blocks.TryGetScanSphere(out var coverage)) return;
            while (backgroundIndex < backgroundCandidates.Count)
            {
                MyVoxelBase voxel = backgroundCandidates[backgroundIndex++];
                if (voxel == null || voxel.Closed || voxel.MarkedForClose)
                    continue;
                if (!DetectorScanPolicy.Overlaps(coverage.Center, coverage.Radius, voxel.PositionComp.WorldAABB))
                    continue;
                if (completed == null)
                    completed = new CompletedAsteroids(userDataPath, carrierName == "EMM-A Ca");
                long entityId = voxel.EntityId;
                if (completed.Contains(entityId))
                    continue;
                if (scanFootprints.TryGetValue(entityId, out var previous) &&
                    DetectorScanPolicy.SameCoverage(previous, coverage, voxel.PositionComp.WorldAABB)) continue;
                backgroundScanActive = true;
                scanner.Begin(voxel, coverage);
                Emma3Log.Diagnostic("Background pre-scan started for asteroid " + entityId + ".");
                return;
            }
        }

        private void TryContinueBackgroundScan()
        {
            try
            {
                ContinueBackgroundScan();
            }
            catch (Exception ex)
            {
                // Idle pre-scanning is optional and must never disable mission
                // handling. Defer another attempt and leave the plugin alive.
                backgroundScanActive = false;
                backgroundCandidates.Clear();
                backgroundIndex = 0;
                nextBackgroundRefresh = frame + 600;
                Emma3Log.Error("Idle background pre-scan setup failed; mission requests remain available: " + ex);
            }
        }
    }
}
