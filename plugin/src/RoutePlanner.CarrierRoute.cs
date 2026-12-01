using System;
using System.Collections.Generic;
using System.Diagnostics;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class RoutePlanner
    {
        internal MissionPlan BuildCarrierTransit(PlanningSnapshot snapshot, PlanningCancellation cancellation, PlanningProgress progress)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.Asteroid == null || !snapshot.Asteroid.Complete)
                throw new InvalidOperationException("cannot plan Carrier transit from an incomplete asteroid map");
            if (progress == null)
                progress = new PlanningProgress();
            cancellation.ThrowIfCancellationRequested();
            var plan = new MissionPlan
            {
                MissionId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"),
                AsteroidEntityId = snapshot.Asteroid.EntityId,
                Asteroid = snapshot.Asteroid,
                MinerPathText = "",
                PathHash = "",
                ValidationMessage = "Carrier transit only"
            };
            progress.Set("Planning Carrier route");
            BuildCarrierPoseAndRoute(plan, snapshot, snapshot.Settings, cancellation);
            progress.Set("Carrier route ready; publishing");
            return plan;
        }

        internal static void BuildCarrierPoseAndRoute(MissionPlan plan, PlanningSnapshot snapshot, PlannerSettings s, PlanningCancellation cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            double clearance = CarrierTravelEnvelope(snapshot, s);
            BoundingBoxD target = plan.Asteroid.EntityBox;
            target.Inflate(clearance);
            BoundingBoxD occupied = plan.Asteroid.OccupiedBox;
            plan.CarrierPosition = new Vector3D(occupied.Center.X,
                Math.Max(plan.Asteroid.HighestOccupiedY + s.ParkingHeight, target.Max.Y + 10), occupied.Center.Z);
            GeometrySafety.BuildAsteroidFacingAxes(plan.CarrierPosition, occupied.Center,
                snapshot.CarrierRemoteWorld.Forward, snapshot.CarrierRemoteWorld.Up,
                out plan.CarrierForward, out plan.CarrierUp);
            Vector3D current = snapshot.CarrierRemoteWorld.Translation;
            plan.CarrierApproachStart = current;
            if (target.Contains(current) != ContainmentType.Disjoint)
                throw new InvalidOperationException("Carrier starts inside target clearance");

            var obstacles = new List<BoundingBoxD> { target };
            foreach (BoundingBoxD voxelBox in snapshot.OtherVoxelBoxes)
            {
                BoundingBoxD inflated = voxelBox;
                inflated.Inflate(clearance);
                obstacles.Add(inflated);
            }
            foreach (AsteroidMap departure in snapshot.DepartureMaps)
            {
                BoundingBoxD guard = departure.EntityBox;
                guard.Inflate(clearance);
                if (guard.Contains(current) == ContainmentType.Disjoint)
                    obstacles.Add(guard);
            }
            List<Vector3D> approach = BuildDepartureRoute(current, plan.CarrierPosition, obstacles, snapshot, s, cancellation);
            if (approach == null || !CarrierRouteClear(current, approach, obstacles))
                throw new InvalidOperationException("No Carrier approach outside asteroid clearance");

            for (int i = 0; i + 1 < approach.Count; i++)
                AddCarrierTransit(plan.CarrierRoute, approach[i]);
            plan.CarrierRoute.Add(new RoutePose
            {
                Position = plan.CarrierPosition, Forward = plan.CarrierForward, Up = plan.CarrierUp, Kind = "carrier-park"
            });
            Emma3Log.Plan(plan.MissionId, "Carrier approach verified outside inflated boxes; clearance="
                + clearance.ToString("0.#") + "m legs=" + plan.CarrierRoute.Count);
        }

        private static double CarrierTravelEnvelope(PlanningSnapshot snapshot, PlannerSettings settings)
        {
            return Math.Max(50, snapshot.CarrierTurnRadius) + Math.Max(0, settings.TravelClearance);
        }

        // Every leg is checked against fresh departure voxels, including detours
        // that could otherwise re-enter a departure box after leaving it.
        private static bool DepartureSegmentClear(Vector3D a, Vector3D b, PlanningSnapshot snapshot, PlannerSettings settings, PlanningCancellation cancellation)
        {
            if (snapshot.DepartureRouters.Count != snapshot.DepartureMaps.Count)
            {
                snapshot.DepartureRouters.Clear();
                foreach (AsteroidMap map in snapshot.DepartureMaps)
                    snapshot.DepartureRouters.Add(new OrganicVoxelRouter(map.Samples, map.OccupiedBox, CarrierTravelEnvelope(snapshot, settings), settings.PollMeters, cancellation: cancellation));
            }
            foreach (OrganicVoxelRouter router in snapshot.DepartureRouters)
                if (!router.SegmentClear(a, b)) return false;
            return true;
        }

        private static bool DepartureRouteClear(Vector3D start, IList<Vector3D> route, PlanningSnapshot snapshot, PlannerSettings settings, PlanningCancellation cancellation)
        {
            foreach (Vector3D next in route)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!DepartureSegmentClear(start, next, snapshot, settings, cancellation)) return false;
                start = next;
            }
            return true;
        }

        internal static List<Vector3D> BuildDepartureRoute(Vector3D start, Vector3D end, List<BoundingBoxD> obstacles, PlanningSnapshot snapshot, PlannerSettings settings, PlanningCancellation cancellation)
        {
            List<Vector3D> best = null;
            double bestLength = double.MaxValue;
            try
            {
                var direct = RouteAroundBoxes(start, end, obstacles, 10, true, true);
                if (CarrierRouteClear(start, direct, obstacles) && DepartureRouteClear(start, direct, snapshot, settings, cancellation))
                    return direct;
            }
            catch (InvalidOperationException) { }
            // An exit gate clears the inflated departure box on all three axes.
            // All other mapped departures remain voxel obstacles; overlapping
            // asteroids therefore fail closed when no complete safe exit exists.
            foreach (AsteroidMap map in snapshot.DepartureMaps)
            {
                BoundingBoxD inflated = map.EntityBox;
                inflated.Inflate(CarrierTravelEnvelope(snapshot, settings) + 10);
                var outsideObstacles = new List<BoundingBoxD>(obstacles);
                foreach (AsteroidMap departure in snapshot.DepartureMaps)
                {
                    BoundingBoxD guard = departure.EntityBox;
                    guard.Inflate(CarrierTravelEnvelope(snapshot, settings));
                    outsideObstacles.Add(guard);
                }
                for (int i = 0; i < 8; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Vector3D corner = map.EntityBox.GetCorner(i), gate = inflated.GetCorner(i);
                    var prefix = new List<Vector3D> { corner, gate };
                    if (!CarrierRouteClear(start, prefix, obstacles) || !DepartureRouteClear(start, prefix, snapshot, settings, cancellation)) continue;
                    try
                    {
                        var tail = RouteAroundBoxes(gate, end, outsideObstacles, 10, true, true);
                        if (!CarrierRouteClear(gate, tail, outsideObstacles) || !DepartureRouteClear(gate, tail, snapshot, settings, cancellation)) continue;
                        prefix.AddRange(tail);
                        double length = OrganicVoxelRouter.PathLength(start, prefix);
                        if (length < bestLength) { best = prefix; bestLength = length; }
                    }
                    catch (InvalidOperationException) { }
                }
            }
            return best;
        }

        private static void AddCarrierTransit(List<RoutePose> route, Vector3D point)
        {
            if (route.Count > 0 && Vector3D.DistanceSquared(route[route.Count - 1].Position, point) < 0.000001)
                return;
            route.Add(new RoutePose { Position = point, Forward = Vector3D.Zero, Up = Vector3D.Zero, Kind = "carrier" });
        }

        private static bool CarrierSegmentClear(Vector3D start, Vector3D end, IList<BoundingBoxD> obstacles)
        {
            for (int i = 0; i < obstacles.Count; i++)
                if (GeometrySafety.SegmentIntersectsBox(start, end, obstacles[i]))
                    return false;
            return true;
        }

        private static bool CarrierRouteClear(Vector3D start, IList<Vector3D> route, IList<BoundingBoxD> obstacles)
        {
            Vector3D current = start;
            for (int i = 0; i < route.Count; i++)
            {
                if (!CarrierSegmentClear(current, route[i], obstacles))
                    return false;
                current = route[i];
            }
            return true;
        }

        private static void BuildPlannedMinerDockPose(MissionPlan plan, PlanningSnapshot snapshot, PlannerSettings s)
        {
            MatrixD carrierPlanned = MatrixD.CreateWorld(plan.CarrierPosition, plan.CarrierForward, plan.CarrierUp);
            GeometrySafety.TransformDockedPose(
                snapshot.CarrierRemoteWorld,
                snapshot.MinerRemoteWorld,
                carrierPlanned,
                out plan.MinerDockPosition,
                out plan.MinerDockForward,
                out plan.MinerDockUp);
            // Match the Miner's two-stage dock controller: first move 5 m out
            // on the Carrier connector's Forward axis, then 200 m up on its local
            // +Y/Up axis. Route-start extra extends only the outer Up leg.
            Vector3D connectorForward = !snapshot.HasCarrierConnector ? -plan.CarrierForward : GeometrySafety.TransformDockedDirection(snapshot.CarrierRemoteWorld, snapshot.CarrierConnectorForward, carrierPlanned);
            Vector3D connectorUp = !snapshot.HasCarrierConnector ? plan.CarrierUp : GeometrySafety.TransformDockedDirection(snapshot.CarrierRemoteWorld, snapshot.CarrierConnectorUp, carrierPlanned);
            Vector3D innerPose = plan.MinerDockPosition + SafeNormalize(connectorForward, -plan.CarrierForward) * 5.0;
            plan.MinerDeparturePosition = innerPose + SafeNormalize(connectorUp, plan.CarrierUp) * (s.DockOuterPoseDistance + s.MinerRouteStartExtra);
        }
    }
}
