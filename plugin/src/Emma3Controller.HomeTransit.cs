using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;
using IMyThrust = Sandbox.ModAPI.Ingame.IMyThrust;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private string lastHomeScanKey;
        private long lastHomeScan;
        private readonly List<MyVoxelBase> homeScanEntities = new List<MyVoxelBase>();
        private readonly HashSet<long> homeVoxelIds = new HashSet<long>();
        private readonly List<BoundingBoxD> homeBoxes = new List<BoundingBoxD>();
        private readonly Dictionary<BoundingBoxD, long> homeBoxIds = new Dictionary<BoundingBoxD, long>();
        private readonly List<BoundingBoxD> homeDepartureBoxes = new List<BoundingBoxD>();

        private static void HoldHomeTransit(BridgeDocument bridge, string reason)
        {
            bridge.Remove("homeLegClear");
            bridge.Set("homeAvoid", "hold");
            bridge.Set("homeAvoidReentry", false);
            bridge.Set("homeLegHold", reason);
        }

        private void PublishHomeTransit(BridgeDocument bridge, string request, string phase, int index, Vector3D target)
        {
            string originWire = bridge.Get("homeWaypoint" + (1 - index));
            if (!TryFieldVector(originWire, out Vector3D origin) || Vector3D.DistanceSquared(origin, target) < 1
                || blocks.CarrierRemote == null || blocks.ControlledGrid == null)
            {
                HoldHomeTransit(bridge, "Carrier remote or direct haul endpoints unavailable.");
                return;
            }
            string owner = bridge.Get("homeFlightOwner");
            if (string.IsNullOrWhiteSpace(owner))
            {
                lastHomeScanKey = null;
                HoldHomeTransit(bridge, "Waiting for the haul Commander's saved identity.");
                return;
            }
            string key = owner + "|" + phase + "|" + request + "|" + originWire;
            string scanKey = blocks.ControlledGrid.EntityId + "|" + key;
            long now = DateTime.UtcNow.Ticks;
            if (lastHomeScanKey == scanKey && HomeAvoidanceGeometry.CanReuseScan(bridge.Get("homeAvoid"), lastHomeScan, now)
                && bridge.Get("homeLegCheckedUtc") == lastHomeScan.ToString(CultureInfo.InvariantCulture)
                && bridge.Get("homeLegClear") == request)
                return;
            lastHomeScanKey = scanKey;
            lastHomeScan = now;
            bridge.Remove("homeLegClear");
            try
            {
                ScanHomeTransit(bridge, owner, key, phase, origin, target);
                bridge.Set("homeLegClear", request);
                bridge.Set("homeLegHold", "");
            }
            catch (InvalidOperationException ex) { HoldHomeTransit(bridge, ex.Message); }
            bridge.Set("homeLegCheckedUtc", now);
        }

        private void ScanHomeTransit(BridgeDocument bridge, string owner, string key, string phase, Vector3D origin, Vector3D target)
        {
            var remote = blocks.CarrierRemote;
            var pose = remote.WorldMatrix;
            var position = remote.GetPosition();
            var velocity = remote.GetShipVelocities().LinearVelocity;
            var direction = Vector3D.Normalize(target - origin);
            double at = Vector3D.Dot(position - origin, direction);
            var line = origin + direction * at;
            double distance = (target - origin).Length() - at;
            double hull = Math.Max(50, CaptureCarrierTurnRadius());
            haulPhysicallyAttached.Clear();
            MyAPIGateway.GridGroups.GetGroup(blocks.ControlledGrid, GridLinkTypeEnum.Physical, haulPhysicallyAttached);
            foreach (var grid in haulPhysicallyAttached)
                hull = Math.Max(hull, Vector3D.Distance(position, grid.WorldVolume.Center) + grid.WorldVolume.Radius);
            double clearance = hull + 500;
            var axes = new[] { pose.Left, pose.Right, pose.Up, pose.Down, pose.Forward, pose.Backward };
            var banks = new double[6];
            double mass = FlightMass.ForMotion(remote.CalculateShipMass());
            double forwardKn = bridge.GetDouble("homeFlightThrustKn", 0), reverseKn = bridge.GetDouble("homeFlightReverseKn", 0);
            double use = bridge.GetDouble("homeFlightUsePercent", 0), accelLimit = bridge.GetDouble("homeFlightAcceleration", 0);
            double cruise = bridge.GetDouble("homeFlightSpeed", 0);
            if (!(mass > 0 && forwardKn >= 1 && reverseKn >= 1 && use >= 1 && use <= 100 && accelLimit > 0 && cruise > 0))
                throw new InvalidOperationException("Waiting for current haul mass and Pilot movement limits.");
            long now = DateTime.UtcNow.Ticks;
            bool pilotControls = bridge.Get("homePilotControlledLeg") == bridge.Get("homeLegRequest")
                && long.TryParse(bridge.Get("homePilotControlledUtc"), out long sampled)
                && sampled <= now && now - sampled <= 2 * TimeSpan.TicksPerSecond
                && !remote.DampenersOverride;
            blocks.GetCarrierBlocks(stationBlocks);
            foreach (var block in stationBlocks)
            {
                if (block is Sandbox.ModAPI.Ingame.IMyRemoteControl navigation && navigation.IsAutoPilotEnabled)
                    pilotControls = false;
                if (block is Sandbox.ModAPI.Ingame.IMyShipController seat && seat.IsUnderControl
                    && (seat.MoveIndicator.LengthSquared() > 0 || seat.RotationIndicator.LengthSquared() > 0 || Math.Abs(seat.RollIndicator) > 0))
                    pilotControls = false;
                if (!(block is IMyThrust thrust) || !thrust.IsWorking)
                    continue;
                for (int j = 0; j < axes.Length; j++)
                    if (Vector3D.Dot(thrust.WorldMatrix.Backward, axes[j]) > .99)
                    {
                        banks[j] += thrust.MaxEffectiveThrust;
                        break;
                    }
            }
            double rawForward = Math.Max(banks[4], banks[5]) / mass;
            double rawSide = Math.Max(banks[0], banks[1]) / mass;
            double rawUp = Math.Max(banks[2], banks[3]) / mass;
            double weakest = double.PositiveInfinity;
            for (int j = 0; j < banks.Length; j++)
            {
                double cap = (j == 5 ? reverseKn : forwardKn) * 1000 * use / 100;
                banks[j] = Math.Min(accelLimit, Math.Min(banks[j], cap) / mass);
                weakest = Math.Min(weakest, banks[j]);
            }
            var gravity = remote.GetNaturalGravity();
            double brake = HaulAvailable(-direction, axes, banks, gravity);
            if (!(brake > 0))
                throw new InvalidOperationException("Carrier lacks effective braking thrust along the haul line.");
            double speed = Math.Max(Math.Max(0, Vector3D.Dot(velocity, direction)), cruise);
            // Reserve scanning latency and turn-in time in addition to the loaded carrier's stopping distance.
            double horizon = Math.Min(HomeAvoidanceGeometry.MaxHorizon, Math.Max(12000, 2 * clearance + 30 * speed + speed * speed / (2 * brake)));
            double speedCap = Math.Sqrt(900 * brake * brake + 2 * brake * Math.Max(0, horizon - 2 * clearance)) - 30 * brake;
            if (!(speedCap > 0) || Vector3D.Dot(velocity, direction) > speedCap + 1)
                throw new InvalidOperationException("Carrier stopping distance exceeds the bounded voxel scan.");
            double maxForceAcceleration = Math.Sqrt(rawForward * rawForward + rawSide * rawSide + rawUp * rawUp);
            if (pilotControls)
                maxForceAcceleration = Math.Min(maxForceAcceleration, Math.Min(accelLimit, Math.Max(forwardKn, reverseKn) * 1000 * use / (100 * mass)));
            double netBank = Math.Max(0, weakest - gravity.Length());
            var motion = new HomeAvoidanceGeometry.Motion
            {
                Drive = HomeAvoidanceGeometry.OutwardDrive(weakest, banks[4], gravity.Length()),
                Brake = .80 * netBank,
                SpeedLimit = Math.Min(cruise, speedCap),
                MaxAcceleration = maxForceAcceleration + gravity.Length()
            };
            motion.SideSpeed = .25 * motion.SpeedLimit;
            bridge.Set("homeAvoidSpeed", motion.SpeedLimit);
            horizon = Math.Max(1, Math.Min(horizon, Math.Max(1, distance)));
            var end = line + direction * horizon;
            homeBoxes.Clear();
            homeBoxIds.Clear();
            homeVoxelIds.Clear();
            homeDepartureBoxes.Clear();
            var offset = position - line;
            var transverseVelocity = velocity - direction * Vector3D.Dot(velocity, direction);
            double driftBrake = transverseVelocity.LengthSquared() > .001
                ? HaulAvailable(-Vector3D.Normalize(transverseVelocity), axes, banks, gravity) : brake;
            if (motion.Valid)
                driftBrake = Math.Min(driftBrake, (.45 / .70) * motion.Drive);
            if (!(driftBrake > 0))
                throw new InvalidOperationException("Carrier lacks thrust to stop its transverse drift.");
            double responsePad = HomeAvoidanceGeometry.ResponsePad(transverseVelocity.Length(), driftBrake, motion);
            var drift = HomeAvoidanceGeometry.TransverseDrift(velocity, direction, driftBrake);
            if (drift.Length() + offset.Length() + responsePad > HomeAvoidanceGeometry.MaxHorizon)
                throw new InvalidOperationException("Transverse braking distance exceeds the loaded voxel scan budget.");
            bool active = bridge.Get("homeAvoidKey") == key;
            if (!active)
                ScanHomeBand(line, end, offset, offset + drift, Vector3D.Zero, clearance + 50);
            var plan = new HomeAvoidanceGeometry.Plan();
            if (active)
            {
                if (!TryFieldVector(bridge.Get("homeAvoidSide"), out plan.Side) || Math.Abs(plan.Side.LengthSquared() - 1) > .001
                    || Math.Abs(Vector3D.Dot(plan.Side, direction)) > .001
                    || !((plan.Offset = bridge.GetDouble("homeAvoidOffset", 0)) > 0)
                    || !((plan.Past = bridge.GetDouble("homeAvoidPast", 0)) > 0 && plan.Past < (target - origin).Length()))
                    throw new InvalidOperationException("Saved asteroid sidestep geometry is invalid.");
                double originalCap = bridge.GetDouble("homeAvoidPlanSpeed", 0);
                if (!(originalCap > 0))
                    throw new InvalidOperationException("Saved sidestep is missing its certified speed limit.");
                motion.SpeedLimit = Math.Min(motion.SpeedLimit, originalCap);
                motion.SideSpeed = .25 * motion.SpeedLimit;
                bridge.Set("homeAvoidSpeed", motion.SpeedLimit);
                plan.Side.Normalize();
                // Include the committed passage even when deceleration shrinks this tick's preview.
                horizon = Math.Min(Math.Max(1, distance), Math.Max(horizon, plan.Past - at + 2 * clearance));
                if (horizon > HomeAvoidanceGeometry.MaxHorizon)
                    throw new InvalidOperationException("Saved sidestep exceeds the scan horizon.");
                end = line + direction * horizon;
                ScanHomeBand(line, end, offset, offset + drift, plan.Side * plan.Offset, clearance + 50 + responsePad);
                var transverse = velocity - direction * Vector3D.Dot(velocity, direction);
                if (at >= plan.Past && offset.LengthSquared() <= 64 && transverse.LengthSquared() <= 0.25)
                {
                    active = false;
                    bridge.Remove("homeAvoidKey");
                }
            }
            if (!active)
            {
                string parkKey = owner + "|" + bridge.Get("homeRunSerial") + "|" + bridge.Get("homeWaypoint0") + "|" + bridge.Get("homeWaypoint1");
                bool recordPark = phase == "out" && Vector3D.DistanceSquared(origin, position) <= 4 && bridge.Get("homeParkProofKey") != parkKey;
                string parkProof = parkKey == bridge.Get("homeParkProofKey") ? bridge.Get("homeParkProof") : "";
                if (phase == "out")
                    for (int i = homeBoxes.Count - 1; i >= 0; i--)
                        if (HomeAvoidanceGeometry.SeparatingDeparture(homeBoxes[i], origin, position, target, velocity, hull))
                        {
                            homeDepartureBoxes.Add(homeBoxes[i]);
                            homeBoxes.RemoveAt(i);
                        }
                if (phase == "out" && homeDepartureBoxes.Count > 0)
                {
                    // The saved parking pose can be inside a soft margin. Until naturally clear of it,
                    // certify only a slow straight departure, preserving room to stop before another box.
                    double closing = Math.Max(2, Vector3D.Dot(velocity, direction));
                    horizon = Math.Min(horizon, 150 + 6 * closing + closing * closing / (2 * brake));
                    bridge.Set("homeAvoidSpeed", Math.Min(2, bridge.GetDouble("homeAvoidSpeed", 0)));
                }
                if (distance <= horizon + 1)
                    for (int i = homeBoxes.Count - 1; i >= 0; i--)
                    {
                        var raw = homeBoxes[i];
                        var expanded = raw;
                        expanded.Inflate(clearance);
                        if (expanded.Contains(target) != ContainmentType.Contains)
                            continue;
                        long id = homeBoxIds[raw];
                        string witness = HomeAvoidanceGeometry.ParkWitness(id, raw);
                        if (phase != "back" || id == 0 || !parkProof.Contains(";" + witness + ";")
                            || !HomeAvoidanceGeometry.ReturnToPark(witness, id, raw, target, origin, position, velocity, drift, hull, brake, out double terminalCap))
                            throw new InvalidOperationException("Destination lies inside an unverified asteroid buffer or lacks clearance to brake at the saved park.");
                        bridge.Set("homeAvoidSpeed", Math.Min(bridge.GetDouble("homeAvoidSpeed", 0), terminalCap));
                        homeDepartureBoxes.Add(raw);
                        homeBoxes.RemoveAt(i);
                    }
                if (phase == "back" && distance < 2000 && parkProof.Length > 1)
                    foreach (string expected in parkProof.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        bool loaded = false;
                        foreach (var rock in homeBoxIds)
                            if (HomeAvoidanceGeometry.ParkWitness(rock.Value, rock.Key) == expected)
                            {
                                loaded = true;
                                break;
                            }
                        if (!loaded)
                            throw new InvalidOperationException("Waiting for the saved field park asteroid bounds to load and match.");
                    }
                var sides = new[] { pose.Left, pose.Right, pose.Up, pose.Down };
                var acceleration = new double[4];
                for (int j = 0; j < 4; j++)
                {
                    var projected = sides[j] - direction * Vector3D.Dot(sides[j], direction);
                    if (projected.LengthSquared() > .01)
                        acceleration[j] = HaulAvailable(Vector3D.Normalize(projected), axes, banks, gravity);
                }
                motion.SpeedLimit = bridge.GetDouble("homeAvoidSpeed", 0);
                motion.SideSpeed = .25 * motion.SpeedLimit;
                for (int attempt = 0; ; attempt++)
                {
                    string state = HomeAvoidanceGeometry.Choose(origin, target, position, velocity, clearance, brake, sides, acceleration, homeBoxes, out plan, horizon, driftBrake, motion);
                    if (state == "clear")
                    {
                        if (recordPark)
                        {
                            var witnesses = new List<string>();
                            foreach (var rock in homeDepartureBoxes)
                            {
                                if (homeBoxIds[rock] == 0)
                                    throw new InvalidOperationException("Ambiguous overlapping field park asteroid identities.");
                                witnesses.Add(HomeAvoidanceGeometry.ParkWitness(homeBoxIds[rock], rock));
                            }
                            bridge.Set("homeParkProofKey", parkKey);
                            bridge.Set("homeParkProof", ";" + string.Join(";", witnesses) + ";");
                        }
                        bridge.Remove("homeAvoidKey");
                        bridge.Set("homeAvoidReentry", false);
                        bridge.Set("homeAvoid", "clear");
                        return;
                    }
                    if (state == "hold")
                        throw new InvalidOperationException("No loaded-voxel sidestep clears the carrier hull in the available braking distance.");
                    if (attempt >= 4)
                        throw new InvalidOperationException("No verified outward, passing and reentry corridor within the scan budget.");
                    // A side candidate can reach beyond the original narrow broadphase. Verify against that
                    // expanded band, then reconsider all four sides if additional boxes obstruct this choice.
                    ScanHomeBand(line, end, offset, offset + drift, plan.Side * plan.Offset, clearance + 50 + responsePad);
                    foreach (var departure in homeDepartureBoxes)
                        homeBoxes.Add(departure);
                    homeDepartureBoxes.Clear();
                    if (HomeAvoidanceGeometry.Corridor(plan, origin, target, position, velocity, clearance, brake, homeBoxes, horizon, driftBrake, motion))
                        break;
                }
                bridge.Set("homeAvoidPlanSpeed", motion.SpeedLimit);
                bridge.Set("homeAvoidKey", key);
                bridge.Set("homeAvoidSide", BridgeDocument.FormatCarrierRouteAxis(plan.Side));
                bridge.Set("homeAvoidOffset", plan.Offset);
                bridge.Set("homeAvoidPast", plan.Past);
            }
            if (!HomeAvoidanceGeometry.Corridor(plan, origin, target, position, velocity, clearance, brake, homeBoxes, horizon, driftBrake, motion))
                throw new InvalidOperationException("A loaded obstacle blocks the committed asteroid sidestep or reentry.");
            if (!motion.Valid)
                throw new InvalidOperationException("Carrier cannot guarantee transverse clearance and capture through the turn.");
            bridge.Set("homeAvoidDrive", motion.Drive);
            bridge.Set("homeAvoidBrake", motion.Brake);
            bridge.Set("homeAvoidSideSpeed", motion.SideSpeed);
            bridge.Set("homeAvoid", "evade");
            bridge.Set("homeAvoidReentry", at >= plan.Past);
        }

        private static double HaulAvailable(Vector3D direction, Vector3D[] axes, double[] banks, Vector3D gravity)
        {
            double limit = double.PositiveInfinity;
            for (int i = 0; i < axes.Length; i++)
            {
                double projection = Vector3D.Dot(direction, axes[i]);
                if (projection > .001)
                    limit = Math.Min(limit, banks[i] / projection);
            }
            // Share the net force budget with the simultaneous turn and transverse controller.
            return Math.Max(0, 0.45 * limit - gravity.Length());
        }

        private void ScanHomeBand(Vector3D start, Vector3D end, Vector3D presentOffset, Vector3D driftOffset, Vector3D plannedOffset, double clearance)
        {
            int steps = Math.Max(1, (int)Math.Ceiling((end - start).Length() / 20000));
            var low = Vector3D.Min(Vector3D.Zero, Vector3D.Min(driftOffset, Vector3D.Min(presentOffset, plannedOffset)));
            var high = Vector3D.Max(Vector3D.Zero, Vector3D.Max(driftOffset, Vector3D.Max(presentOffset, plannedOffset)));
            for (int i = 0; i < steps; i++)
            {
                var a = Vector3D.Lerp(start, end, (double)i / steps);
                var b = Vector3D.Lerp(start, end, (double)(i + 1) / steps);
                var range = new BoundingBoxD(Vector3D.Min(a, b) + low, Vector3D.Max(a, b) + high);
                range.Inflate(clearance);
                homeScanEntities.Clear();
                MyGamePruningStructure.GetAllVoxelMapsInBox(ref range, homeScanEntities);
                foreach (var voxel in homeScanEntities)
                {
                    if (voxel.Closed || voxel.MarkedForClose || !homeVoxelIds.Add(voxel.EntityId))
                        continue;
                    if (homeBoxes.Count >= 128)
                        throw new InvalidOperationException("Loaded voxel scan exceeds 128 boxes. Holding for a bounded clearance check.");
                    var bounds = voxel.PositionComp.WorldAABB;
                    homeBoxIds[bounds] = homeBoxIds.ContainsKey(bounds) ? 0 : voxel.EntityId;
                    homeBoxes.Add(bounds);
                }
            }
        }
    }
}
