using System;
using System.Collections.Generic;
using System.IO;
using EMMA3.Client;
using VRage.Game;
using VRageMath;

static class Program
{
    static int failures, checks;
    static void Check(bool condition, string description)
    {
        checks++;
        if (!condition) { failures++; Console.Error.WriteLine("FAIL: " + description); }
    }

    static int Main()
    {
        var map = new AsteroidMap();
        map.Add(new MaterialSample { Position = Vector3D.Right });
        map.Add(new MaterialSample { Position = Vector3D.Up, IsStone = true });
        map.Add(new MaterialSample { Position = Vector3D.Forward, Ore = "Gold", IsMineableOre = true });
        new PlanVisualizer().Draw(map, null, new PlannerSettings(), true);
        Check(MySimpleObjectDraw.Lines == 3, "only the identified Gold sample draws a three-line ore marker");

        string root = Path.Combine(Path.GetTempPath(), "emma-b-visual-" + Guid.NewGuid().ToString("N"));
        try
        {
            var local = new VisualizationSnapshotStore(root, "1-World");
            var reconnected = new VisualizationSnapshotStore(root, "2-World");
            var routes = new List<RoutePose> { new RoutePose { Position = Vector3D.Up * 20, Forward = Vector3D.Forward, Up = Vector3D.Up, Kind = "waypoint" } };
            string path = PathCodec.Build(Vector3D.Zero, Vector3D.Forward, Vector3D.Up, routes, new List<MiningPlane>(), 5, 5);
            var plan = new MissionPlan { MissionId = "test", PathHash = PathCodec.Hash(path), MinerPathText = path };
            local.Save(plan);
            Check(local.TryLoad(plan.MissionId, plan.PathHash, 50, out var restored, out _)
                && restored.MinerRoute.Count == 1, "current route restores for the same instance");
            Check(reconnected.TryLoad(plan.MissionId, plan.PathHash, 50, out restored, out _)
                && restored.MinerRoute.Count == 1, "current route restores after reconnect");
            string snapshot = Directory.GetFiles(root, "current-visualization-*.txt", SearchOption.AllDirectories)[0];
            string[] legacy = File.ReadAllLines(snapshot);
            legacy[0] = "EMMA3-VISUALIZATION-1";
            File.WriteAllLines(snapshot, legacy);
            Check(!local.TryLoad(plan.MissionId, plan.PathHash, 50, out restored, out _), "the same bridge cannot restore a whole-box snapshot");
            Check(!reconnected.TryLoad(plan.MissionId, plan.PathHash, 50, out restored, out _), "cross-instance fallback cannot restore a whole-box snapshot");
            Check(File.Exists(snapshot), "rejection keeps the original snapshot on disk");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine(checks + " visualization checks, " + failures + " failures.");
        return failures == 0 ? 0 : 1;
    }
}
