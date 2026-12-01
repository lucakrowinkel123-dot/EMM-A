using System;
using System.Linq;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRageMath;
using EMMA3.Client;

class Program
{
    static int count;
    static void Check(bool condition, string message)
    {
        count++;
        if (!condition) throw new Exception(message);
    }

    static AsteroidMap Scan(MyVoxelBase voxel, BoundingSphereD sphere, bool fineOre, Func<int,Vector3I,byte> inRangeMaterial = null)
    {
        MyDefinitionManager.Static.Lookups = 0;
        voxel.Storage.MaterialAt = (lod,cell) => {
            double stride = 1 << lod;
            var center = Vector3D.Transform((Vector3D)cell * stride + new Vector3D(stride/2) - voxel.SizeInMetresHalf, voxel.PositionComp.WorldMatrixRef);
            if (Vector3D.Distance(center, sphere.Center) > sphere.Radius)
                throw new Exception("An out-of-range material byte was requested at " + center);
            return inRangeMaterial == null ? (lod == 2 ? (byte)1 : fineOre ? (byte)2 : (byte)0) : inRangeMaterial(lod,cell);
        };
        var scanner = new VoxelScanner();
        scanner.Begin(voxel,sphere);
        Check(scanner.Active && !scanner.Step(), "job queued");
        MyAPIGateway.Parallel.Job();
        Check(scanner.Step() && scanner.Current.Complete, "both production sampling loops completed");
        return scanner.Current;
    }

    static void Main()
    {
        var departureVoxel = new MyVoxelBase();
        departureVoxel.Storage.MaterialAt = (lod, cell) => { throw new Exception("departure accessed material"); };
        var departure = new VoxelScanner();
        departure.BeginGeometry(departureVoxel);
        MyAPIGateway.Parallel.Job();
        Check(departure.Step() && departure.Current.Complete && departure.Current.Samples.Count > 0, "departure keeps full collision geometry");
        Check(departureVoxel.Storage.MaterialQueries == 0 && departure.Current.OreSamples.Count == 0, "navigation never reads material or reports ore");
        var remnant = new MyVoxelBase();
        remnant.Storage.ContentAt = (lod, cell) => lod == 0 && cell == new Vector3I(150,3,3) ? (byte)255 : (byte)0;
        remnant.Storage.MaterialAt = (lod, cell) => { throw new Exception("native remnant scan accessed material"); };
        departure.BeginGeometry(remnant);
        MyAPIGateway.Parallel.Job();
        Check(departure.Step() && departure.Current.DepartureSolidBounds.Count == 1, "thin remnant still found at native resolution");
        Check(departure.Current.DepartureSolidBounds[0].Contains(new Vector3D(150.5,3.5,3.5)) == ContainmentType.Contains
            && remnant.Storage.MaterialQueries == 0, "native departure remnant published as collision geometry only");
        var partialIce = new AsteroidMap { EntityBox = new BoundingBoxD(Vector3D.Zero, new Vector3D(30)), ScanSphere = new BoundingSphereD(Vector3D.Zero,5) };
        partialIce.OreSamples.Add("Ice",new System.Collections.Generic.List<MaterialSample>());
        Check(!partialIce.IsWholeIce, "a partial ice-only survey cannot classify the whole asteroid");
        partialIce.ScanSphere = new BoundingSphereD(Vector3D.Zero,100);
        Check(partialIce.IsWholeIce, "full coverage can qualify a scanned Ice asteroid");
        var voxel = new MyVoxelBase();
        var sphere = new BoundingSphereD(new Vector3D(1,1,1),Math.Sqrt(27)+0.05);
        var map = Scan(voxel,sphere,true);
        Check(voxel.Storage.FineContentQueries > 0 && map.OreSamples.ContainsKey("Nickel"), "halo refinement ran");
        Check(map.OreSamples.Keys.SequenceEqual(new[]{"Nickel"}), "refined ore replaces coarse samples");
        Check(map.OreSamples.Values.SelectMany(x=>x).All(p=>Vector3D.Distance(p.Position,sphere.Center)<=sphere.Radius), "every fine sample lies inside the nominal sphere");
        Check(map.Samples.Any(p=>p.Position == new Vector3D(6,2,2) && p.Ore=="Gold"), "coarse ore 5 cm inside recorded");
        Check(map.Samples.Where(p=>Vector3D.Distance(p.Position,sphere.Center)>sphere.Radius).All(p=>string.IsNullOrEmpty(p.Material) && string.IsNullOrEmpty(p.Ore) && !p.IsMineableOre && !p.IsStone),"unscanned geometry carries no material label");
        Check(map.OccupiedBox.Max.X >= 256,"complete shape retained for clearance");
        Check(voxel.Storage.FurthestMaterialX < 256,"wholly outside bricks did not fetch material");

        var rotated = new MyVoxelBase();
        rotated.PositionComp.WorldMatrixRef = MatrixD.CreateRotationY(Math.PI / 2) * MatrixD.CreateTranslation(200,-35,93);
        rotated.SizeInMetresHalf = new Vector3D(128,4,4);
        var rotatedSphere = new BoundingSphereD(Vector3D.Transform(new Vector3D(1,1,1)-rotated.SizeInMetresHalf,rotated.PositionComp.WorldMatrixRef), Math.Sqrt(27)-0.05);
        var fallback = Scan(rotated,rotatedSphere,false);
        Check(fallback.OreSamples.ContainsKey("Gold"), "empty fine refinement retains authorized coarse fallback");
        Check(fallback.OreSamples["Gold"].Count == 1,"rotated 5 cm outside is excluded from coarse fallback");
        Check(fallback.OreSamples["Gold"].All(p=> Vector3D.Distance(p.Position,rotatedSphere.Center)<=rotatedSphere.Radius), "coarse fallback limited in world coordinates");

        var tangent = Scan(new MyVoxelBase(),new BoundingSphereD(new Vector3D(2,2,2),4), false);
        Check(tangent.OreSamples["Gold"].Any(p=>p.Position==new Vector3D(6,2,2)), "sample exactly at reach included");

        var offset = new MyVoxelBase {
            StorageMin = new Vector3I(128,12,16),
            StorageMax = new Vector3I(384,28,272)
        };
        var wide = new BoundingSphereD(new Vector3D(192,20,80),107);
        Func<int,Vector3I,byte> striped = (lod,cell) => lod == 2 ? (byte)1 :
            ((cell.X + 2*cell.Y + 3*cell.Z) % 3 == 0 ? (byte)2 : (byte)0);
        var mixed = Scan(offset,wide,true,striped);
        int expectedFine = 0;
        for (int z=offset.StorageMin.Z/2;z<offset.StorageMax.Z/2;z++)
        for (int y=offset.StorageMin.Y/2;y<offset.StorageMax.Y/2;y++)
        for (int x=offset.StorageMin.X/2;x<offset.StorageMax.X/2;x++)
        {
            var cell = new Vector3I(x,y,z);
            if (Vector3D.Distance((Vector3D)cell*2 + Vector3D.One,wide.Center)<=wide.Radius && striped(1,cell)==2) expectedFine++;
        }
        var refined = mixed.OreSamples["Nickel"];
        Check(refined.Count == expectedFine && expectedFine > 500, "boundary rows and fully covered tiles return all authorized striped deposits once");
        Check(refined.All(sample=>{
            var cell = Vector3I.Round((sample.Position - Vector3D.One)*0.5);
            return striped(1,cell)==2 && Vector3D.Distance(sample.Position,wide.Center)<=wide.Radius;
        }), "material indices remain correct across tile borders, storage offsets and slices");

        var contained = new MyVoxelBase();
        Scan(contained,new BoundingSphereD(new Vector3D(128,4,4),260),true);
        Check(contained.Storage.MaterialQueries==2, "fully covered asteroid uses one bulk material read at each resolution");

        var shape = new MyVoxelBase();
        var shell = Scan(shape,new BoundingSphereD(new Vector3D(-1,-1,-1),1.75), true);
        Check(shell.OccupiedBox.Max.X >= 256 && shell.Samples.Count > 0,"shape-only scan keeps full hull geometry");
        Check(shell.OreSamples.Count==0 && shape.Storage.MaterialQueries==0 && shape.Storage.FineContentQueries==0 && MyDefinitionManager.Static.Lookups==0,
              "no material reads, resolutions, candidates or refinement on an empty overlap");
        Check(shell.Samples.All(p=>string.IsNullOrEmpty(p.Ore)&& string.IsNullOrEmpty(p.Material)), "shape-only material metadata empty");
        Check(!Emma3Log.Entries.Any(line => line.Contains("detected=") || line.Contains("coarseOre=") || line.Contains("refinedOre=")
            || line.Contains("Gold") || line.Contains("Nickel")), "worker diagnostics never publish ore before live revalidation");
        Console.WriteLine("PASS " + count + " production voxel scanner checks for coarse, fine, fallback, rotation, boundary and shape-only samples.");
    }
}
