using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private string fleetPublicationMission = "";
        private readonly List<string> fleetPublicationPaths = new List<string>();
        private string FleetPublicationFile
        { get { return Path.Combine(carrierStorage, "fleet-routes-scoped.txt"); } }
        private string LegacyFleetPublicationFile
        {
            get { return Path.Combine(userDataPath, "Storage", "EMMA3", "fleet-routes-scoped-" + blocks.CarrierPb.EntityId.ToString(CultureInfo.InvariantCulture) + ".txt"); }
        }
        private static uint FleetRouteHash(string text)
        {
            uint hash = 2166136261;
            unchecked { foreach (char ch in text) { hash ^= ch; hash *= 16777619; } }
            return hash;
        }
        private void SaveFleetPublication(MissionPlan plan)
        {
            if (plan.FleetPaths.Count != plan.FleetMembers.Length) throw new InvalidOperationException("Fleet route count does not match registration.");
            var lines = new List<string> { "EMMA3-FLEET-ROUTES-1", Convert.ToBase64String(Encoding.UTF8.GetBytes(plan.MissionId)) };
            foreach (string path in plan.FleetPaths)
                lines.Add(PathCodec.Hash(path) + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes(path)));
            string target = FleetPublicationFile, temporary = target + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllLines(temporary, lines, Encoding.UTF8);
            if (File.Exists(target)) File.Replace(temporary, target, target + ".previous"); else File.Move(temporary, target);
            fleetPublicationMission = plan.MissionId; fleetPublicationPaths.Clear(); fleetPublicationPaths.AddRange(plan.FleetPaths);
        }
        private bool LoadCommittedFleetPublication(BridgeDocument bridge, int count)
        {
            if (count != 1 || !LoadFleetPublication(bridge.Get("fleetAssignmentMission"), count)) return false;
            for (int i = 0; i < count; i++)
                if (bridge.Get("fleetPathHash" + i) != PathCodec.Hash(fleetPublicationPaths[i])) return false;
            return true;
        }

        private void RestoreLostWork(BridgeDocument bridge, PlanningSnapshot snapshot)
        {
            string mission = bridge.Get("lossMission");
            int count = bridge.GetInt("fleetAssignmentCount");
            long source;
            if (!long.TryParse(bridge.Get("asteroidEntityId"), out source) || source != snapshot.Asteroid.EntityId
                || mission != bridge.Get("fleetAssignmentMission") || count != 1 || !LoadFleetPublication(mission, count))
                throw new InvalidDataException("Original lost-Miner fleet assignment is unavailable.");
            var remaining = new List<MiningPlane>();
            for (int i = 0; i < count; i++)
            {
                string path = fleetPublicationPaths[i], rows = bridge.Get("lossRows" + i);
                if (PathCodec.Hash(path) != bridge.Get("fleetPathHash" + i))
                    throw new InvalidDataException("Lost-Miner route fingerprint differs from its assignment.");
                if (path == "" && rows == "") continue;
                List<RoutePose> route; List<MiningPlane> planes; string reason;
                if (!PathCodec.TryReadVisualization(path, snapshot.Settings.TravelClearance, out route, out planes, out reason))
                    throw new InvalidDataException("Cannot recover original mining planes: " + reason);
                int originalPlane = 0;
                for (int p = 0; p < route.Count; p++) if (route[p].Kind == "plane")
                {
                    if (p + 1 >= route.Count || route[p + 1].Kind != "reverse-waypoint")
                        throw new InvalidDataException("Original plane has no verified exterior withdrawal point.");
                    planes[originalPlane++].Staging = route[p + 1].Position;
                }
                var progress = rows.Split(';');
                if (progress.Length != planes.Count || planes.Count == 0)
                    throw new InvalidDataException("Lost-Miner progress does not match original plane count.");
                int j = 0;
                foreach (string line in path.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!PathCodec.IsLaneMetadata(line)) continue;
                    string[] dims = line.Substring(3).Split(':')[0].Split(',');
                    double h, w; int laneCount;
                    if (dims.Length != 3 || !double.TryParse(dims[0], NumberStyles.Float, CultureInfo.InvariantCulture, out h)
                        || !double.TryParse(dims[1], NumberStyles.Float, CultureInfo.InvariantCulture, out w)
                        || !int.TryParse(dims[2], out laneCount) || j >= planes.Count || h <= 0 || w <= 0
                        || Math.Abs(snapshot.Settings.MineHeight - h) > .005 || Math.Abs(snapshot.Settings.MineWidth - w) > .005
                        || Math.Ceiling(planes[j].Height / h) * Math.Ceiling(planes[j].Width / w) != laneCount)
                        throw new InvalidDataException("Mining dimensions have changed since the original assignment.");
                    if (progress[j] != "done")
                    {
                        var pair = progress[j].Split(','); int lane; double drilled;
                        if (pair.Length != 2 || !int.TryParse(pair[0], out lane)
                            || !double.TryParse(pair[1], NumberStyles.Float, CultureInfo.InvariantCulture, out drilled))
                            throw new InvalidDataException("Invalid lost-Miner drilling checkpoint.");
                        planes[j].Ores.UnionWith(bridge.Get("missionMinedOres").Split(new[]{','}, StringSplitOptions.RemoveEmptyEntries));
                        PathCodec.AddRemainingPlane(planes[j], lane, drilled, w, h, remaining);
                    }
                    j++;
                }
                if (j != planes.Count) throw new InvalidDataException("Missing original lane layout.");
            }
            if (remaining.Count == 0) throw new InvalidDataException("No uncredited mining lanes found in the loss checkpoint.");
            snapshot.RemainingPlanes = remaining;
        }

        private bool LoadFleetPublication(string mission, int count)
        {
            if (fleetPublicationMission == mission && fleetPublicationPaths.Count == count) return true;
            try
            {
                string path = File.Exists(FleetPublicationFile) ? FleetPublicationFile : LegacyFleetPublicationFile;
                if (!File.Exists(path) || new FileInfo(path).Length > 400000) return false;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                // The route file is committed before the bridge and journal. A restart
                // between those writes can still need the immediately preceding mission.
                if (lines.Length >= 2 && Encoding.UTF8.GetString(Convert.FromBase64String(lines[1])) != mission && path == FleetPublicationFile)
                {
                    path += ".previous";
                    if (!File.Exists(path) || new FileInfo(path).Length > 400000) return false;
                    lines = File.ReadAllLines(path, Encoding.UTF8);
                }
                if (lines.Length != count + 2 || lines[0] != "EMMA3-FLEET-ROUTES-1" || Encoding.UTF8.GetString(Convert.FromBase64String(lines[1])) != mission) return false;
                var paths = new List<string>();
                for (int i = 2; i < lines.Length; i++)
                {
                    string[] fields = lines[i].Split('|'); if (fields.Length != 2) return false;
                    string route = Encoding.UTF8.GetString(Convert.FromBase64String(fields[1]));
                    int records; string error;
                    if (route.Length > 61000 || PathCodec.Hash(route) != fields[0] || route.Length > 0 && !PathCodec.Validate(route, out records, out error)) return false;
                    paths.Add(route);
                }
                fleetPublicationMission = mission; fleetPublicationPaths.Clear(); fleetPublicationPaths.AddRange(paths);
                if (path != FleetPublicationFile && path != FleetPublicationFile + ".previous")
                {
                    Directory.CreateDirectory(carrierStorage);
                    string temporary = FleetPublicationFile + ".new";
                    File.WriteAllLines(temporary, lines, Encoding.UTF8);
                    if (File.Exists(FleetPublicationFile)) File.Replace(temporary, FleetPublicationFile, null);
                    else File.Move(temporary, FleetPublicationFile);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is UnauthorizedAccessException) { return false; }
        }
        private void PumpFleetPublication(BridgeDocument bridge)
        {
            string mission = bridge.Get("fleetAssignmentMission"); int count = bridge.GetInt("fleetAssignmentCount");
            if (mission.Length == 0 || count != 1 || blocks.CarrierPb == null || blocks.FleetPathTimer == null) return;
            if (!LoadFleetPublication(mission, count)) return;
            int[] order;
            string savedOrder = bridge.Get("fleetPublishOrder");
            if (savedOrder.Length == 0)
            {
                // Existing in-flight missions keep their original registration order.
                order = new int[count]; for (int i = 0; i < count; i++) order[i] = i;
            }
            else if (!FleetRoutePriority.TryParseOrder(savedOrder, count, out order)) return;
            int next = FleetRoutePriority.Next(order, bridge.GetInt("fleetPathAck", -1), fleetPublicationPaths);
            if (next == -2) return; // Never skip an unrecognized acknowledgement.
            if (next == -1) { bridge.Set("fleetPublishSlot", count); return; }
            string text = fleetPublicationPaths[next];
            if (bridge.GetInt("fleetPublishSlot", -1) != next || blocks.FleetPathTimer.CustomData != text)
            {
                blocks.FleetPathTimer.CustomData = text;
                if (blocks.FleetPathTimer.CustomData != text) throw new InvalidOperationException("Carrier fleet path read-back failed.");
                bridge.Set("fleetPublishSlot", next); bridge.Set("fleetPublishLength", text.Length);
                bridge.Set("fleetPublishHash", FleetRouteHash(text));
            }
        }
    }
}
