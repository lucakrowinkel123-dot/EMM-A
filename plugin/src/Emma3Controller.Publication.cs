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
        private void PublishPlan(BridgeDocument bridge, MissionPlan plan, int records)
        {
            bridge.Set("state", settings.AllowMovement ? "ready" : "ready_dryrun");
            bridge.Set("message", settings.AllowMovement ? "plan ready and validated" : "plan ready; Allow movement is Off");
            bridge.Remove("resetSkipAsteroid");
            bridge.Set("missionId", plan.MissionId);
            bridge.Set("planType", planningCarrierOnly ? "carrier" : "full");
            bridge.Remove("carrierRouteCompletedMission");
            completedCarrierRouteMission = "";
            bridge.Set("asteroidEntityId", plan.AsteroidEntityId);
            bridge.Set("asteroidBoxMin", BridgeDocument.FormatCarrierRoutePosition(plan.Asteroid.EntityBox.Min));
            bridge.Set("asteroidBoxMax", BridgeDocument.FormatCarrierRoutePosition(plan.Asteroid.EntityBox.Max));
            bridge.Set("pathHash", plan.PathHash);
            bridge.Set("pathRecords", records);
            bridge.Set("planeCount", plan.Planes.Count);
            bridge.RemovePrefix("iceSlice");
            bridge.Remove("fleetBorderMap");
            if (plan.SliceProposal != null)
            {
                var slice = plan.SliceProposal;
                if (plan.SliceRejection != null) bridge.Set("iceSliceLastRejection", plan.SliceRejection);
                bridge.Set("iceSlicePlane", slice.Plane);
                bridge.Set("iceSliceColumns", string.Join(",", slice.Edges));
                bridge.Set("iceSliceDistances", string.Join(",", Array.ConvertAll(slice.Work, F)));
                bridge.Set("iceSliceOrdinaryFinish", F(slice.OrdinaryFinish));
                bridge.Set("iceSliceExpectedFinish", F(slice.SlicedFinish));
                bridge.Set("iceSliceState", plan.FleetBorderMasks == null ? "ordinary" : "active");
                if (plan.FleetBorderMasks != null)
                {
                    var boundaries = new List<string>();
                    for (int i = 0; i < plan.FleetBorderMasks.Length; i++)
                    {
                        int mask = plan.FleetBorderMasks[i];
                        if (mask == 0) continue;
                        var plane = plan.Planes[i];
                        boundaries.Add(i + "|" + mask + "|" + BridgeDocument.FormatCarrierRoutePosition(plane.Staging)
                            + "|" + BridgeDocument.FormatCarrierRouteAxis(plane.Forward) + "|" + F(plan.FleetBorderMargin) + "|gate");
                    }
                    bridge.Set("fleetBorderMap", string.Join(";", boundaries));
                }
            }
            if (plan.FleetMembers != null)
            {
                bridge.RemovePrefix("fleetPathHash");
                bridge.Set("fleetAssignmentMission", plan.MissionId);
                bridge.Set("fleetOwners", string.Join(",", plan.FleetOwners));
                bridge.Set("fleetAssignmentCount", plan.FleetMembers.Length);
                for (int i = 0; i < plan.FleetMembers.Length; i++)
                {
                    bridge.Set("fleetAssignment" + i, plan.FleetMembers[i]);
                    bridge.Set("fleetPathHash" + i, PathCodec.Hash(plan.FleetPaths[i]));
                    bridge.Set("fleetWorkMeters" + i, FleetRoutePriority.RouteMeters(plan.FleetPaths[i]));
                }
                bridge.Set("fleetPublishOrder", string.Join(",", FleetRoutePriority.Order(plan.FleetPaths)));
                bridge.Set("fleetPathAck", -1); bridge.Set("fleetPublishSlot", -1);
                PumpFleetPublication(bridge);
            }
            var minedOres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MiningPlane plane in plan.Planes)
                minedOres.UnionWith(plane.Ores);
            bridge.Set("asteroidOres", plan.Asteroid.OreSamples.Count == 0 ? "None" :
                string.Join(",", new SortedSet<string>(plan.Asteroid.OreSamples.Keys, StringComparer.OrdinalIgnoreCase)));
            bridge.Set("missionMinedOres", string.Join(",", minedOres));
            bridge.Set("missionPurpose", planningPurpose);
            bridge.Set("carrierRouteCount", plan.CarrierRoute.Count);
            for (int i = 0; i < plan.CarrierRoute.Count; i++)
            {
                RoutePose pose = plan.CarrierRoute[i];
                bridge.Set(
                    "carrierRoute" + i,
                    BridgeDocument.FormatCarrierRoutePosition(pose.Position) + "|" + BridgeDocument.FormatCarrierRouteAxis(pose.Forward) + "|" + BridgeDocument.FormatCarrierRouteAxis(pose.Up));
            }
        }

        private void TryRestoreVisualization(BridgeDocument bridge)
        {
            if (!settings.Visualization || activePlan != null || planningActive || restoredVisualizationPlan != null
                || bridge.Get("state") == "completed" || bridge.GetInt("completionSequence") > handledCompletion
                || bridge.GetInt("resetSequence") > handledReset)
                return;
            string missionId = bridge.Get("missionId");
            string pathHash = bridge.Get("pathHash");
            long snapshotOwner;
            long.TryParse(bridge.Get("visualizationSnapshotOwner"), NumberStyles.None, CultureInfo.InvariantCulture, out snapshotOwner);
            string key = missionId + "|" + pathHash + "|" + snapshotOwner.ToString(CultureInfo.InvariantCulture);
            if (missionId.Length == 0 || pathHash.Length == 0 || key == lastVisualizationRestoreKey)
                return;
            lastVisualizationRestoreKey = key;
            MissionPlan restored;
            string reason;
            if (visualizationSnapshots.TryLoad(missionId, pathHash, settings.TravelClearance, out restored, out reason, snapshotOwner))
            {
                // Older snapshots lack the origin; capture the remaining approach once on restore.
                if (!restored.CarrierApproachStart.HasValue && blocks.CarrierRemote != null)
                    restored.CarrierApproachStart = blocks.CarrierRemote.GetPosition();
                restoredVisualizationPlan = restored;
                Emma3Log.Info("Restored read-only mission visualization after reload: planes=" + restored.Planes.Count
                    + " carrierRoute=" + restored.CarrierRoute.Count
                    + " minerRoute=" + restored.MinerRoute.Count
                    + ".");
            }
            else
                Emma3Log.Warn("Mission visualization could not be restored: " + reason + ".");
        }

        private void SaveVisualizationSnapshot(MissionPlan plan, BridgeDocument bridge)
        {
            try
            {
                visualizationSnapshots.Save(plan);
                string owner = blocks.CarrierPb.EntityId.ToString(CultureInfo.InvariantCulture);
                bridge.Set("visualizationSnapshotOwner", owner);
                restoredVisualizationPlan = null;
                lastVisualizationRestoreKey = plan.MissionId + "|" + plan.PathHash + "|" + owner;
            }
            catch (Exception ex)
            {
                Emma3Log.Warn("Mission plan was published, but its read-only visualization snapshot could not be saved: " + ex.Message);
            }
        }

        private void BuildCandidateList()
        {
            candidates.Clear();
            candidateIndex = 0;
            Vector3D current = blocks.CarrierRemote.GetPosition();
            BoundingSphereD sphere = new BoundingSphereD(current, settings.SearchRadius);
            // Own the query buffer: MyEntities.GetEntitiesInSphere appends to shared scratch storage.
            var entities = new List<MyEntity>();
            MyGamePruningStructure.GetAllEntitiesInSphere(ref sphere, entities);
            var seen = new HashSet<long>();
            if (entities != null)
                foreach (MyEntity entity in entities)
                {
                    var voxel = entity as MyVoxelBase;
                    if (voxel == null || voxel is MyPlanet || voxel.Closed || voxel.MarkedForClose || !seen.Add(voxel.EntityId))
                        continue;
                    candidates.Add(voxel);
                }

            candidates.Sort((a, b) => DistanceToBox(current, a.PositionComp.WorldAABB).CompareTo(DistanceToBox(current, b.PositionComp.WorldAABB)));
        }

        private static bool Qualifies(AsteroidMap map, OreSelection selection)
        {
            foreach (string ore in map.OreSamples.Keys)
                if (selection.Matches(ore))
                    return true;
            return false;
        }
    }
}
