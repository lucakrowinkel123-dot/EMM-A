using System;
using System.Collections.Generic;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRageMath;

namespace EMMA3.Client
{
    internal static class LiveServiceTraffic
    {
        private static bool PilotFlag(MyIni c, string key) => c.Get("state",key).ToString("") == "1"
            || c.Get("state",key).ToBoolean(false);

        // Pilot's scoped route carries both the stop index and the unchanged continuation to Dock Pose 2.
        internal static bool ReadTrafficWire(string wire, string mission, Vector3D dock, out List<Vector3D> points, out int hold)
        {
            points = null; hold = -1;
            if (wire.Length == 0 || wire.Length > 7000) return false;
            var fields = wire.Split('|');
            if (fields.Length != 3 || fields[0] != mission || !int.TryParse(fields[1], out hold)) return false;
            var raw = fields[2].Split(';');
            if (raw.Length > 128 || hold <= 0 || hold >= raw.Length - 1) return false;
            var route = new List<Vector3D>();
            foreach (string p in raw)
            {
                if (!ServiceTrafficPath.Vector(p,out var value)) return false;
                route.Add(value);
            }
            if (Vector3D.DistanceSquared(route[route.Count-1],dock) > .01
                || Math.Abs(Vector3D.Distance(route[hold],dock)-100) > .02) return false;
            for (int i = 1; i <= hold; i++)
            {
                Vector3D line = route[i]-route[i-1];
                double length = line.LengthSquared();
                double fraction = length == 0 ? 0 : Math.Max(0,Math.Min(1,Vector3D.Dot(dock-route[i-1],line)/length));
                if (Vector3D.DistanceSquared(dock,route[i-1]+fraction*line) < 99.999*99.999) return false;
            }
            points = route;
            return true;
        }

        private static void AddTrafficPoint(List<Vector3D> path, Vector3D point)
        {
            if (path.Count == 0 || Vector3D.DistanceSquared(path[path.Count-1],point)>1e-10) path.Add(point);
        }

        internal static bool LiveTrafficPath(MyIni c, string mission, string direction, IList<RoutePose> plan,
            Vector3D position, Vector3D outer, Vector3D inner, Vector3D berth, bool lead, out List<Vector3D> path)
        {
            path = new List<Vector3D> {position};
            if (c.Get("state","activeMissionId").ToString("") != mission || PilotFlag(c,"scriptPaused")) return false;
            int service = c.Get("state","autoServiceState").ToInt32(-1), docking = c.Get("state","dockingState").ToInt32(-1);
            int cursor = c.Get("state","pathIndex").ToInt32(-1);
            bool reverse = PilotFlag(c,"recallReverseMode");
            string canonical = c.Get("Module","route").ToString("");
            if (service < 0 || service > 4 || docking < 0 || docking > 9 || cursor < 0) return false;
            if (direction == "return")
            {
                if (docking == 1 || docking == 2 || docking == 5 || docking == 9) return false;
                if (service > 2 || PilotFlag(c,"recallWaitingForAreaExit") || PilotFlag(c,"areaMiningMode")) return false;
                var scope = c.Get("Module","scopedReturn").ToString("").Split('|');
                if (scope.Length != 1)
                {
                    if (scope.Length != 4 || !ReadTrafficWire(scope[0]+"|"+scope[1]+"|"+scope[3],mission,outer,out var scoped,out _)
                        || !int.TryParse(scope[2],out int next) || next < 1 || next >= scoped.Count) return false;
                    if (!DockTrafficGeometry.TryRemaining(scoped.GetRange(next-1,2),position,4,out _) &&
                        Vector3D.DistanceSquared(position,scoped[next]) > 16) return false;
                    for (int i = next; i < scoped.Count; i++) AddTrafficPoint(path,scoped[i]);
                }
                else if (service == 1 || PilotFlag(c,"recallActive"))
                {
                    if (!PilotFlag(c,"recallActive") || c.Get("Module","recallPreparing").ToBoolean(true)) return false;
                    if (!PilotFlag(c,"recallWaitingForDock"))
                    {
                        if (!ServiceTrafficPath.TryRecall(canonical,outer,cursor,reverse,false,out var targets)
                            || !AddActiveTargets(c,path,targets,"recallIndex")) return false;
                    }
                }
                else if (service == 0 && docking == 0)
                {
                    int planes = 0;
                    foreach (var p in plan) if (p.Kind=="plane") planes++;
                    if (planes == 0 || c.Get("Module","fleetCompleted").ToInt32(-1) < planes || !PilotFlag(c,"pathMode")
                        || !DockTrafficGeometry.TryRemaining(DockTrafficGeometry.FlightLeg(plan,outer,"return"),position,4,out path)) return false;
                }
                if (service != 2 && (docking == 0 || docking == 3 || docking == 6)) AddTrafficPoint(path,outer);
                if (lead)
                {
                    if (docking != 4 && docking != 8 && service != 2) AddTrafficPoint(path,inner);
                    AddTrafficPoint(path,berth);
                    if (service == 1 || service == 2)
                    {
                        if (!ServiceTrafficPath.TryRecall(canonical,outer,cursor,reverse,true,out var replay)) return false;
                        AddTrafficPoint(path,inner);
                        AddTrafficPoint(path,outer);
                        foreach (var p in replay) AddTrafficPoint(path,p);
                        if (!AddResumeLeg(c,canonical,cursor,path)) return false;
                    }
                }
                return path.Count >= 2;
            }
            if (direction != "depart" || !lead || PilotFlag(c,"recallActive")
                || docking == 3 || docking == 4 || docking == 6 || docking == 7) return false;
            bool beyondDock = docking == 0 && PilotFlag(c,"undockClear") && service != 2 && service != 3;
            if (!beyondDock)
            {
                if (docking != 5) AddTrafficPoint(path,inner);
                AddTrafficPoint(path,outer);
            }
            if (service != 0)
            {
                if (service < 2 || !ServiceTrafficPath.TryRecall(canonical,outer,cursor,reverse,true,out var replay)) return false;
                if (!reverse && PilotFlag(c,"autoServiceResumeMineArea"))
                {
                    if (!ServiceTrafficPath.Vector(c.Get("state","autoServiceResumeMineEntryPos").ToString(""),out var entry)
                        || !ServiceTrafficPath.Vector(c.Get("state","autoServiceResumeMineEntryForward").ToString(""),out var facing)
                        || !ServiceTrafficPath.Vector(c.Get("state","autoServiceResumeMineEntryUp").ToString(""),out var up)) return false;
                    if (facing.LengthSquared() > .9 && up.LengthSquared() > .9) replay.Add(entry);
                }
                if (beyondDock)
                {
                    if (!AddActiveTargets(c,path,replay,"autoServiceReturnRouteIndex")) return false;
                }
                else foreach (var p in replay) AddTrafficPoint(path,p);
                if (!AddResumeLeg(c,canonical,cursor,path)) return false;
            }
            else
            {
                int completed = c.Get("Module","fleetCompleted").ToInt32(-1);
                if (completed > 0)
                {
                    // The replay may already have finished while this same Depart owner is still en route to its next plane.
                    if (!beyondDock || !PilotFlag(c,"pathMode") || PilotFlag(c,"pathPaused") || PilotFlag(c,"areaMiningMode")
                        || !ServiceTrafficPath.TryNextPlane(canonical,cursor,out var pending)) return false;
                    if (PilotFlag(c,"hasTarget") && PilotFlag(c,"autopilotEnabled"))
                    {
                        if (!ServiceTrafficPath.Vector(c.Get("state","targetPosition").ToString(""),out var target)) return false;
                        AddTrafficPoint(path,target);
                    }
                    foreach (var p in pending) AddTrafficPoint(path,p);
                    return path.Count >= 2;
                }
                if (completed < 0) return false;
                var first = DockTrafficGeometry.FlightLeg(plan,outer,"depart");
                if (first == null) return false;
                if (beyondDock) return DockTrafficGeometry.TryRemaining(first,position,4,out path);
                foreach (var p in first) AddTrafficPoint(path,p);
            }
            return path.Count >= 2;
        }

        private static bool AddResumeLeg(MyIni c, string canonical, int cursor, List<Vector3D> path)
        {
            if (PilotFlag(c,"autoServiceResumeMineArea"))
            {
                if (!ServiceTrafficPath.Vector(c.Get("state","autoServiceResumeMineEntryPos").ToString(""),out var resume)) return false;
                AddTrafficPoint(path,resume);
                return true;
            }
            // A between-plane service resumes normal playback at pathIndex and travels to the next excavation.
            if (!ServiceTrafficPath.TryNextPlane(canonical,cursor,out var next)) return false;
            foreach (var point in next) AddTrafficPoint(path,point);
            return true;
        }

        private static bool AddActiveTargets(MyIni c, List<Vector3D> path, List<Vector3D> targets, string indexKey)
        {
            int index = c.Get("state",indexKey).ToInt32(-1);
            if (index < 0 || index > targets.Count) return false;
            if (PilotFlag(c,"hasTarget") && PilotFlag(c,"autopilotEnabled"))
            {
                if (!ServiceTrafficPath.Vector(c.Get("state","targetPosition").ToString(""),out var target)
                    || index > 0 && Vector3D.DistanceSquared(target,targets[index-1]) > .01) return false;
                AddTrafficPoint(path,target);
            }
            for (int i = index; i < targets.Count; i++) AddTrafficPoint(path,targets[i]);
            return true;
        }
    }
}
