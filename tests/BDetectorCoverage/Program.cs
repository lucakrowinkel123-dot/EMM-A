using System;
using System.Collections.Generic;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using EMMA3.Client;
using VRageMath;
using ScannerSession = AsteroidScanner.Data.Scripts.AsteroidScanner.Session;

class Program
{
    private static int assertions;
    static void Check(bool pass, string name)
    {
        assertions++;
        if (!pass) throw new Exception(name);
    }

    static void Main()
    {
        var box = new BoundingBoxD(new Vector3D(5000,0,0), new Vector3D(11000,1000,1000));
        var origin = new Vector3D(0.05, 50, 50);
        Check(DetectorScanPolicy.Overlaps(origin,5000,box), "5 cm overlap admits an entire asteroid");
        Check(!DetectorScanPolicy.Overlaps(new Vector3D(-0.05,50,50),5000,box), "5 cm gap");
        Check(DetectorScanPolicy.Overlaps(new Vector3D(0,50,50),5000,box), "tangent");
        Check(!DetectorScanPolicy.Overlaps(new Vector3D(1000,-4000,50),5000,box), "closest corner outside sphere");
        foreach (var bad in new[] { 0.0, -1.0, double.NaN, double.PositiveInfinity })
            Check(!DetectorScanPolicy.Overlaps(box.Center,bad,box), "invalid range");
        Check(!DetectorScanPolicy.Overlaps(new Vector3D(double.NaN),5000,box), "invalid center");
        Check(!DetectorScanPolicy.Overlaps(origin,5000,new BoundingBoxD(box.Max,box.Min)), "invalid box");
        var scan = new BoundingSphereD(Vector3D.Zero, 5000);
        var core = new BoundingBoxD(new Vector3D(-10), new Vector3D(10));
        var sliver = new BoundingBoxD(new Vector3D(4999.95,0,0), new Vector3D(5100,1,1));
        var expanded = new BoundingSphereD(Vector3D.Zero, 5010);
        var shifted = new BoundingSphereD(new Vector3D(-0.1,0,0), 5000);
        Check(DetectorScanPolicy.SameCoverage(scan, shifted, core), "fully covered box survives changing origin");
        Check(!DetectorScanPolicy.SameCoverage(scan, shifted, sliver), "movement invalidates a clipped cached map");
        Check(!DetectorScanPolicy.SameCoverage(scan, expanded, sliver), "range expansion revisits a clipped negative scan");
        Check(DetectorScanPolicy.CoversPrevious(scan, expanded, sliver), "existing observations are safe after radius grows");
        Check(!DetectorScanPolicy.CoversPrevious(expanded, scan, sliver), "late scan result is rejected after radius shrinks");
        Check(!DetectorScanPolicy.CoversPrevious(scan, shifted, sliver), "old surface overlap cannot authorize an old ore result");
        Check(!DetectorScanPolicy.CoversPrevious(default(BoundingSphereD), scan, core), "legacy map without scope is rejected");

        var hardware = new CarrierOreScanner();
        BoundingSphereD sphere;
        var commander = new TestBlock(1);
        var own = new TestDetector(1);
        var other = new TestDetector(2);
        var blocks = new List<IMyTerminalBlock>{new TestBlock(1), other, own};
        hardware.Bind(commander, blocks);
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "no game session");

        var session = MySession.Static = new MySession();
        Check(!hardware.HasWorkingDetector(7,1), "vanilla detector cannot grant without SDX2 mod");
        var mod = new ScannerSession();
        session.Component = mod;
        mod.ModContext.ModItem.PublishedFileId = 123;
        Check(!hardware.HasWorkingDetector(7,1), "different mod using same component name");
        mod.ModContext.ModItem.PublishedFileId = 3580646786;
        mod.ModContext.ModServiceName = "mod.io";
        Check(!hardware.HasWorkingDetector(7,1), "wrong workshop service");
        mod.ModContext.ModServiceName = "Steam";

        Check(hardware.HasWorkingDetector(7,0), "ordinary out-of-seat services recognize own working hardware");
        Check(!hardware.HasWorkingDetector(7,2), "wrong occupied carrier");
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "scanner mode off");
        mod.ActiveDetector = other;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "scanner active on docked grid");
        mod.ActiveDetector = own;
        Check(hardware.TryGetSphere(7,1,origin,out sphere) && sphere.Center == origin && sphere.Radius == 5000, "working active scanner tracks the seated player");
        Check(!hardware.TryGetSphere(7,0,origin,out sphere) && !hardware.TryGetSphere(7,2,origin,out sphere), "leaving the seat or occupying another carrier revokes scanning");
        Check(!hardware.TryGetSphere(8,1,origin,out sphere) && !hardware.TryGetSphere(0,1,origin,out sphere), "access denied");
        Check(!hardware.TryGetSphere(7,1,new Vector3D(double.PositiveInfinity),out sphere), "bad player position");
        mod.DetailedScanRange = 2080;
        Check(hardware.TryGetSphere(7,1,origin,out sphere) && sphere.Radius == 2080, "changed live detailed range");
        foreach (var bad in new[] { 0f, -2f, float.PositiveInfinity, float.NaN })
        {
            mod.DetailedScanRange = bad;
            Check(!hardware.TryGetSphere(7,1,origin,out sphere), "invalid live range fails closed");
        }
        mod.DetailedScanRange = 5000;
        own.IsWorking = false;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere) && !hardware.HasWorkingDetector(7,0), "power loss");
        own.IsWorking = true;
        own.Enabled = false;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "detector off");
        own.Enabled = true;
        own.MarkedForClose = true;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "closing detector");
        own.MarkedForClose = false;
        own.CubeGrid.EntityId = 3;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "detached or moved block");
        own.CubeGrid.EntityId = 1;
        mod.ActiveDetector = null;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "scanner toggle off while cached");
        mod.ActiveDetector = own;
        session.Component = null;
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "session unload invalidates previous binding");
        session.Component = new ScannerSession { ActiveDetector=own, DetailedScanRange=1500 };
        Check(hardware.TryGetSphere(7,1,origin,out sphere) && sphere.Radius == 1500, "new mod session supplies its own range");
        hardware.Clear();
        Check(!hardware.TryGetSphere(7,1,origin,out sphere), "unbound carrier");
        Console.WriteLine("PASS " + assertions + " SDX2 scanner hardware, mode, session, range and whole-box checks");
    }
}
