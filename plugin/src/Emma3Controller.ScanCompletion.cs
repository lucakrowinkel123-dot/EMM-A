using System;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private long resetSkippedAsteroid;
        private bool MatchesRequestedAsteroid(long entityId)
        {
            return requestedAsteroidEntityId == 0 ? entityId != resetSkippedAsteroid : entityId == requestedAsteroidEntityId;
        }

        private void PromoteMatchingBackgroundScan()
        {
            if (requestedAsteroidEntityId != 0 && scanner.Active && backgroundScanActive && scanner.Current != null && MatchesRequestedAsteroid(scanner.Current.EntityId))
            {
                backgroundScanActive = false;
                Emma3Log.Info("Promoted the active idle background scan to the requested planning scan.");
            }
        }

        private void HandleScanFailure(AsteroidMap map, Exception ex)
        {
            Exception root = ex.GetBaseException();
            string asteroid = map == null ? "unknown asteroid" : "asteroid " + map.EntityId;
            string reason = asteroid + " scan failed: " + root.GetType().Name + ": " + root.Message;
            if (map != null)
            {
                if (planningActive) failedRoutesThisPass.Add(map.EntityId);
                cache.Remove(map.EntityId);
            }

            discardScanResult = false;
            scanner.ClearCurrent();
            backgroundScanActive = false;
            planningFailures++;
            lastPlanningFailure = reason;
            Emma3Log.Error(reason);
            if (planningActive)
            {
                UpdateStatus("scanning", "Skip " + asteroid + ": " + root.GetType().Name + ": " + root.Message);
                ContinuePlanning();
            }
            else
            {
                nextBackgroundRefresh = frame + 600;
            }
        }

        private void OnScanComplete(AsteroidMap map)
        {
            if (map == null || !map.Complete || !blocks.CanPublishMap(map))
            {
                if (planningActive && !backgroundScanActive) candidateIndex = 0;
                backgroundScanActive = false;
                return;
            }
            RecordCompletedScan(map);
            if (departurePreparation != null && !departurePreparation.Complete)
            {
                backgroundScanActive = false;
                return;
            }
            Emma3Log.Diagnostic("Candidate asteroid " + map.EntityId + " ores: " + DescribeMapOres(map) + ".");
            if (backgroundScanActive || !MatchesRequestedAsteroid(map.EntityId))
            {
                backgroundScanActive = false;
                if (planningActive)
                    ContinuePlanning();
                return;
            }

            if (!planningActive)
                return;
            OreSelection ores = completed.Remaining(map.EntityId, planningSelection);
            if (map.EntityId == lostWorkTarget || QualifiesCurrentPass(map, ores))
                BuildAndPublish(map);
            else
                ContinuePlanning();
        }
    }
}
