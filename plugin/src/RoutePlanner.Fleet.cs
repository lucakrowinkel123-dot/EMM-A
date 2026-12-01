using System;
using System.Collections.Generic;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class RoutePlanner
    {
        private static int BuildFleetPaths(MissionPlan plan, PlanningSnapshot snapshot, OrganicVoxelRouter router, PlanningCancellation cancellation, PlanningProgress progress)
        {
            PlannerSettings settings = snapshot.Settings;
            var allocation = FleetPlaneAllocator.Assign(plan.Planes, snapshot.FleetCount, settings.MineWidth, settings.MineHeight,
                5.0, cancellation.ThrowIfCancellationRequested, Math.Max(0, snapshot.MinerRadius), snapshot.ApproachWidth);
            plan.FleetMembers = snapshot.FleetMembers;
            bool ice = plan.Asteroid.IsWholeIce;
            for (int limit = snapshot.FleetCount; snapshot.RemainingPlanes == null && limit >= 2;)
            {
                var proposal = IceSlicePlanner.Propose(plan.Planes, allocation, snapshot.FleetCount,
                    settings.MineWidth, settings.MineHeight, ice, limit);
                if (proposal == null) break;
                plan.SliceProposal = proposal;
                limit = proposal.Work.Length - 1;
                if (!TryAssignIceSlices(plan, snapshot, allocation, out var sliced, out var masks, out var owners))
                {
                    plan.SliceRejection = "Rejected " + proposal.Work.Length + "-way mining partition during clearance or work validation.";
                    Emma3Log.Plan(plan.MissionId, plan.SliceRejection);
                    continue;
                }
                var original = plan.Planes.ToArray();
                plan.Planes.Clear(); plan.Planes.AddRange(sliced);
                plan.FleetBorderMasks = masks;
                plan.FleetBorderMargin = Math.Max(5, snapshot.MinerRadius + 2);
                try { return BuildAssignedFleetPaths(plan, snapshot, router, cancellation, progress, owners); }
                catch (InvalidOperationException problem)
                {
                    plan.SliceRejection = "Rejected " + proposal.Work.Length + "-way split: " + problem.Message;
                    Emma3Log.Plan(plan.MissionId, plan.SliceRejection);
                    plan.Planes.Clear(); plan.Planes.AddRange(original);
                    plan.FleetPaths.Clear(); plan.FleetRoutes.Clear(); plan.MinerRoute.Clear();
                    plan.MinerPathText = null;
                    plan.FleetBorderMasks = null;
                }
            }
            return BuildAssignedFleetPaths(plan, snapshot, router, cancellation, progress, allocation.Owners);
        }

        private static bool TryAssignIceSlices(MissionPlan plan, PlanningSnapshot snapshot, FleetPlaneAllocation ordinary,
            out List<MiningPlane> result, out int[] masks, out int[] owners)
        {
            result = new List<MiningPlane>(); masks = owners = null;
            var slice = plan.SliceProposal;
            var pieces = new List<MiningPlane>();
            var parts = new List<int>();
            var locks = new List<int>();
            var assigned = new List<int>();
            var weights = new double[snapshot.FleetCount];
            var settings = snapshot.Settings;
            if (!IceSlicePlanner.TryPartition(plan.Planes[slice.Plane], slice.Edges, settings.MineWidth, settings.MineHeight, pieces, parts, locks,
                Math.Max(snapshot.MinerRadius * 2, settings.MineWidth * .5 + Math.Max(snapshot.MinerRadius, snapshot.ApproachWidth))))
                return false;
            for (int i = 0; i < plan.Planes.Count; i++)
            {
                if (i == slice.Plane) continue;
                result.Add(plan.Planes[i]); assigned.Add(ordinary.Owners[i]);
                if (ordinary.Owners[i] >= 0)
                    weights[ordinary.Owners[i]] += FleetPlaneAllocator.Weight(plan.Planes[i], settings.MineWidth, settings.MineHeight);
            }
            var partOwners = new int[slice.Work.Length];
            var used = new HashSet<int>();
            var order = new List<int>();
            for (int i = 0; i < partOwners.Length; i++) order.Add(i);
            order.Sort((a,b) => slice.Work[b].CompareTo(slice.Work[a]));
            foreach (int part in order)
            {
                int best = -1;
                for (int ship = 0; ship < weights.Length; ship++)
                    if (!used.Contains(ship) && (best < 0 || weights[ship] < weights[best])) best = ship;
                if (best < 0) return false;
                partOwners[part] = best; used.Add(best); weights[best] += slice.Work[part];
            }
            foreach (double weight in weights) if (weight > slice.OrdinaryFinish * 0.75) return false;
            masks = new int[result.Count + pieces.Count];
            int offset = result.Count;
            for (int i = 0; i < pieces.Count; i++)
            {
                result.Add(pieces[i]); assigned.Add(partOwners[parts[i]]); masks[i + offset] = locks[i];
            }
            for (int i = 0; i < result.Count; i++)
                for (int j = 0; j < i; j++)
                    if (assigned[i] >= 0 && assigned[j] >= 0 && assigned[i] != assigned[j] && (masks[i] & masks[j]) == 0
                        && FleetPlaneAllocator.Overlaps(result[i], result[j], Math.Max(0, snapshot.MinerRadius - settings.MineWidth * 0.5)))
                        return false;
            owners = assigned.ToArray();
            return true;
        }

        private static int BuildAssignedFleetPaths(MissionPlan plan, PlanningSnapshot snapshot, OrganicVoxelRouter router,
            PlanningCancellation cancellation, PlanningProgress progress, int[] owners)
        {
            PlannerSettings settings = snapshot.Settings;
            plan.FleetOwners = owners;
            // A transit leg must clear every active plane, including the pilot's own.
            var reserved = FleetPlaneAllocator.Reservations(plan.Planes, owners, -1, Math.Max(0, snapshot.MinerRadius), snapshot.ApproachWidth);
            foreach (var volume in reserved) volume.BorderMask = plan.Planes[volume.PlaneIndex].IceBorderMask;
            router.SetReservations(reserved);
            int records = 0;
            for (int miner = 0; miner < snapshot.FleetCount; miner++)
            {
                cancellation.ThrowIfCancellationRequested();
                var sortie = new MissionPlan { MissionId = plan.MissionId, AsteroidEntityId = plan.AsteroidEntityId, Asteroid = plan.Asteroid,
                    CarrierForward = plan.CarrierForward, MinerDeparturePosition = plan.MinerDeparturePosition,
                    MinerDockPosition = plan.MinerDockPosition, MinerDockForward = plan.MinerDockForward, MinerDockUp = plan.MinerDockUp };
                for (int i = 0; i < plan.Planes.Count; i++) if (owners[i] == miner) sortie.Planes.Add(plan.Planes[i]);
                if (sortie.Planes.Count == 0) { plan.FleetPaths.Add(""); plan.FleetRoutes.Add(new List<RoutePose>()); continue; }
                sortie.FleetBorderMargin = plan.FleetBorderMargin;
                OrganicVoxelRouter relaxed = null;
                try
                {
                    BuildMinerRoute(sortie, miner, settings, router, ref relaxed, cancellation, progress);
                    Vector3D previous = sortie.MinerDeparturePosition;
                    for (int segment = 0; segment < sortie.MinerRoute.Count; segment++)
                    {
                        RoutePose pose = sortie.MinerRoute[segment];
                        RequireFleetClear(reserved, previous, pose.Position,
                            "miner " + (miner + 1) + " segment " + (segment + 1) + " (" + pose.Kind + ")", pose.RadialLeaseMask, miner, pose.RadialPlane);
                        previous = pose.Position;
                    }
                }
                catch (InvalidOperationException error)
                { error.Data["FleetRoute"] = FleetFailureDetails(plan, sortie, snapshot, miner); throw; }
                string text = PathCodec.Build(sortie.MinerDeparturePosition, sortie.MinerDockForward, sortie.MinerDockUp,
                    sortie.MinerRoute, sortie.Planes, settings.MineHeight, settings.MineWidth,
                    Vector3D.Distance(sortie.MinerDockPosition, sortie.MinerDeparturePosition));
                int count; string validation;
                if (text.Length > 61000 || !PathCodec.Validate(text, out count, out validation))
                    throw new InvalidOperationException("Fleet route invalid or exceeds 61,000 characters.");
                records += count; plan.FleetPaths.Add(text); plan.FleetRoutes.Add(new List<RoutePose>(sortie.MinerRoute)); plan.MinerRoute.AddRange(sortie.MinerRoute);
                if (string.IsNullOrEmpty(plan.MinerPathText)) plan.MinerPathText = text;
            }
            if (records == 0) throw new InvalidOperationException("No mineable lanes remain in the fleet assignment.");
            plan.PathHash = PathCodec.Hash(plan.MinerPathText); plan.ValidationMessage = "Validated " + snapshot.FleetCount + " fleet assignments";
            return records;
        }
    }
}
