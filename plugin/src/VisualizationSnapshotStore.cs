using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Sandbox.ModAPI;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed class VisualizationSnapshotStore
    {
        private const string Header = "EMMA3-B-SCOPED-VISUALIZATION-1";
        private readonly string legacyPath;
        private string path;

        public void BindCarrier(long commanderId)
        {
            path = CarrierPath(commanderId);
        }

        private string CarrierPath(long commanderId)
        {
            string directory = Path.Combine(Path.GetDirectoryName(legacyPath), "carrier-" + commanderId.ToString(CultureInfo.InvariantCulture));
            return Path.Combine(directory, Path.GetFileName(legacyPath));
        }
        public VisualizationSnapshotStore(string userDataPath) : this(userDataPath, BuildIdentity())
        {
        }

        internal VisualizationSnapshotStore(string userDataPath, string identity)
        {
            string directory = Path.Combine(userDataPath, "Storage", "EMMA3");
            Directory.CreateDirectory(directory);
            path = legacyPath = Path.Combine(directory, "current-visualization-" + Sanitize(identity) + ".txt");
        }

        public void Save(MissionPlan plan)
        {
            if (plan == null || string.IsNullOrWhiteSpace(plan.MissionId) || string.IsNullOrWhiteSpace(plan.PathHash))
                return;
            var sb = new StringBuilder(Math.Max(4096, (plan.MinerPathText ?? "").Length * 2));
            sb.AppendLine(Header);
            sb.AppendLine("mission=" + Encode(plan.MissionId));
            sb.AppendLine("hash=" + plan.PathHash);
            sb.AppendLine("asteroid=" + plan.AsteroidEntityId.ToString(CultureInfo.InvariantCulture));
            if (plan.CarrierApproachStart.HasValue)
                sb.AppendLine("carrierStart=" + FormatVector(plan.CarrierApproachStart.Value));
            for (int i = 0; i < plan.CarrierRoute.Count; i++)
            {
                RoutePose pose = plan.CarrierRoute[i];
                sb.AppendLine("carrier=" + FormatVector(pose.Position) + "|" + FormatVector(pose.Forward) + "|" + FormatVector(pose.Up));
            }

            sb.AppendLine("path=" + Encode(plan.MinerPathText ?? ""));
            foreach(string fleetPath in plan.FleetPaths)sb.AppendLine("fleetPath="+PathCodec.Hash(fleetPath)+"|"+Encode(fleetPath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        public bool TryLoad(string missionId, string pathHash, double travelClearance, out MissionPlan plan, out string reason, long savedCommander = 0)
        {
            plan = null;
            reason = "no matching visualization snapshot";
            if (string.IsNullOrWhiteSpace(missionId) || string.IsNullOrWhiteSpace(pathHash))
                return false;
            if (TryLoadInDirectory(path, missionId, pathHash, travelClearance, out plan, out reason)) return true;
            if (savedCommander > 0)
            {
                string previous = CarrierPath(savedCommander);
                if (previous != path && TryLoadInDirectory(previous, missionId, pathHash, travelClearance, out plan, out reason))
                    return true;
            }
            // Legacy world files have no owner. Import only an exact mission/hash match and leave them untouched.
            return path != legacyPath && TryLoadInDirectory(legacyPath, missionId, pathHash, travelClearance, out plan, out reason);
        }

        private static bool TryLoadInDirectory(string path, string missionId, string pathHash, double travelClearance, out MissionPlan plan, out string reason)
        {
            plan = null;
            reason = "no matching visualization snapshot";
            if (!Directory.Exists(Path.GetDirectoryName(path))) return false;
            if (File.Exists(path) && TryRead(path, missionId, pathHash, travelClearance, out plan, out reason))
                return true;

            // A multiplayer world can reconnect the same ship through another server ID.
            string world = SnapshotWorld(path);
            if (world == null) return false;
            try
            {
                foreach (string candidate in Directory.EnumerateFiles(Path.GetDirectoryName(path), "current-visualization-*.txt"))
                {
                    if (string.Equals(path, candidate, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(world, SnapshotWorld(candidate), StringComparison.OrdinalIgnoreCase))
                        continue;
                    string candidateReason;
                    if (TryRead(candidate, missionId, pathHash, travelClearance, out plan, out candidateReason))
                    {
                        reason = candidateReason;
                        return true;
                    }
                }
            }
            catch (IOException ex) { reason = ex.Message; }
            catch (UnauthorizedAccessException ex) { reason = ex.Message; }
            return false;
        }

        private static string SnapshotWorld(string file)
        {
            const string prefix = "current-visualization-";
            string name = Path.GetFileNameWithoutExtension(file);
            int separator = name.IndexOf('-', prefix.Length);
            ulong server;
            return separator > prefix.Length && ulong.TryParse(name.Substring(prefix.Length, separator - prefix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out server) ? name.Substring(separator + 1) : null;
        }

        private static bool TryRead(string file, string missionId, string pathHash, double travelClearance, out MissionPlan plan, out string reason)
        {
            plan = null;
            reason = "";
            try
            {
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                if (lines.Length < 5 || lines[0].Trim() != Header)
                {
                    reason = "visualization snapshot format is invalid";
                    return false;
                }

                string savedMission = "", savedHash = "", encodedPath = "";
                long asteroid = 0;
                Vector3D? carrierStart = null;
                var carrierRoute = new List<RoutePose>();
                var fleetPaths=new List<string>();
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int equals = line.IndexOf('=');
                    if (equals <= 0)
                        continue;
                    string key = line.Substring(0, equals);
                    string value = line.Substring(equals + 1);
                    if (key == "mission")
                        savedMission = Decode(value);
                    else if (key == "hash")
                        savedHash = value;
                    else if (key == "asteroid")
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out asteroid);
                    else if (key == "path")
                        encodedPath = value;
                    else if(key=="fleetPath")
                    {
                        int split=value.IndexOf('|');
                        if(split<0||fleetPaths.Count>=4)throw new FormatException("Invalid fleet visualization manifest");
                        string text=Decode(value.Substring(split+1));
                        if(!string.Equals(PathCodec.Hash(text),value.Substring(0,split),StringComparison.OrdinalIgnoreCase))throw new FormatException("Fleet visualization checksum differs");
                        fleetPaths.Add(text);
                    }
                    else if (key == "carrierStart")
                    {
                        Vector3D start;
                        if (TryVector(value, out start) && start.IsValid())
                            carrierStart = start;
                    }
                    else if (key == "carrier")
                    {
                        string[] parts = value.Split('|');
                        Vector3D position, forward, up;
                        if (parts.Length == 3 && TryVector(parts[0], out position) && TryVector(parts[1], out forward) && TryVector(parts[2], out up))
                            carrierRoute.Add(new RoutePose { Position = position, Forward = forward, Up = up, Kind = "carrier" });
                    }
                }

                if (!string.Equals(savedMission, missionId, StringComparison.Ordinal) || !string.Equals(savedHash, pathHash, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "visualization snapshot belongs to another mission";
                    return false;
                }

                string minerPath = Decode(encodedPath);
                if (!string.Equals(PathCodec.Hash(minerPath), pathHash, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "visualization snapshot path hash does not match the bridge";
                    return false;
                }

                List<RoutePose> minerRoute;
                List<MiningPlane> planes;
                if (!PathCodec.TryReadVisualization(minerPath, travelClearance, out minerRoute, out planes, out reason))
                    return false;
                plan = new MissionPlan
                {
                    MissionId = savedMission,
                    PathHash = savedHash,
                    AsteroidEntityId = asteroid,
                    CarrierApproachStart = carrierStart,
                    MinerPathText = minerPath
                };
                plan.CarrierRoute.AddRange(carrierRoute);
                plan.MinerRoute.AddRange(minerRoute);
                plan.Planes.AddRange(planes);
                if(fleetPaths.Count>0)
                {
                    plan.MinerRoute.Clear();plan.Planes.Clear();plan.FleetPaths.AddRange(fleetPaths);
                    var owners = new List<int>();
                    for (int miner = 0; miner < fleetPaths.Count; miner++)
                    {
                        string text = fleetPaths[miner];
                        if(text.Length==0){plan.FleetRoutes.Add(new List<RoutePose>());continue;}
                        List<RoutePose> route;List<MiningPlane> assigned;
                        if(!PathCodec.TryReadVisualization(text,travelClearance,out route,out assigned,out reason)){plan=null;return false;}
                        plan.FleetRoutes.Add(route);plan.MinerRoute.AddRange(route);plan.Planes.AddRange(assigned);
                        for (int i = 0; i < assigned.Count; i++) owners.Add(miner);
                    }
                    plan.FleetOwners = owners.ToArray();
                }
                if (carrierRoute.Count > 0)
                    plan.CarrierPosition = carrierRoute[carrierRoute.Count - 1].Position;
                reason = "restored mission " + savedMission;
                return true;
            }
            catch (Exception ex)
            {
                plan = null;
                reason = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        public void Clear()
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                Emma3Log.Warn("Could not remove the current visualization snapshot: " + ex.Message);
            }
        }

        private static string BuildIdentity()
        {
            string session = MyAPIGateway.Session?.Name ?? "unknown-session";
            ulong server = MyAPIGateway.Multiplayer == null ? 0UL : MyAPIGateway.Multiplayer.ServerId;
            return server.ToString(CultureInfo.InvariantCulture) + "-" + session;
        }

        private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
        private static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value ?? ""));
        private static string FormatVector(Vector3D value) => value.X.ToString("R", CultureInfo.InvariantCulture) + "," + value.Y.ToString("R", CultureInfo.InvariantCulture) + "," + value.Z.ToString("R", CultureInfo.InvariantCulture);
        private static bool TryVector(string text, out Vector3D value)
        {
            value = Vector3D.Zero;
            string[] parts = (text ?? "").Split(',');
            double x, y, z;
            if (parts.Length != 3 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                return false;
            value = new Vector3D(x, y, z);
            return true;
        }

        private static string Sanitize(string value)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                value = value.Replace(c, '_');
            return value.Length > 100 ? value.Substring(0, 100) : value;
        }
    }
}
