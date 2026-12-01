using System;
using System.Collections.Generic;
using VRage.Voxels;
using VRageMath;

namespace VRage.Game.Voxels {}
namespace VRage.Game
{
    public sealed class MyVoxelMaterialDefinition
    {
        public string MaterialTypeName;
        public string MinedOre;
        public bool IsRare;
        public bool CanBeHarvested = true;
    }
}

namespace Sandbox.Definitions
{
    using VRage.Game;
    public sealed class MyDefinitionManager
    {
        public static readonly MyDefinitionManager Static = new MyDefinitionManager();
        public int Lookups;
        public MyVoxelMaterialDefinition GetVoxelMaterialDefinition(byte material)
        {
            Lookups++;
            if (material == 3) throw new Exception("Scanner looked up the secret material from beyond the sphere");
            var ore = material == 1 ? "Gold" : material == 2 ? "Nickel" : "Stone";
            return new MyVoxelMaterialDefinition { MaterialTypeName=ore, MinedOre=ore, IsRare=material!=0 };
        }
    }
}

namespace Sandbox.Game.Entities
{
    public sealed class PositionComponent
    {
        public MatrixD WorldMatrixRef = MatrixD.Identity;
        public BoundingBoxD WorldAABB;
    }
    public sealed class TestStorage
    {
        public Func<int,Vector3I,byte> MaterialAt;
        public Func<int,Vector3I,byte> ContentAt;
        public int MaterialQueries;
        public int FineContentQueries;
        public int FurthestMaterialX = -1;
        public void ReadRange(MyStorageData storage, MyStorageDataTypeFlags flags, int lod, Vector3I min, Vector3I max)
        {
            var materialRequested = (flags & MyStorageDataTypeFlags.Material) != 0;
            if (materialRequested)
            {
                MaterialQueries++;
                FurthestMaterialX = Math.Max(FurthestMaterialX, (max.X + 1) << lod);
            }
            if (lod == 1 && (flags & MyStorageDataTypeFlags.Content) != 0) FineContentQueries++;
            for (int z=min.Z;z<=max.Z;z++)
            for (int y=min.Y;y<=max.Y;y++)
            for (int x=min.X;x<=max.X;x++)
            {
                var cell = new Vector3I(x,y,z);
                var local = cell - min;
                int i = storage.ComputeLinear(ref local);
                if ((flags & MyStorageDataTypeFlags.Content) != 0) storage[MyStorageDataTypeEnum.Content][i] = ContentAt == null ? (byte)255 : ContentAt(lod,cell);
                if (materialRequested) storage[MyStorageDataTypeEnum.Material][i] = MaterialAt(lod,cell);
            }
        }
    }
    public sealed class MyVoxelBase
    {
        public long EntityId = 851;
        public Vector3I StorageMin = Vector3I.Zero;
        public Vector3I StorageMax = new Vector3I(256,8,8);
        public Vector3D SizeInMetresHalf;
        public readonly PositionComponent PositionComp = new PositionComponent();
        public readonly TestStorage Storage = new TestStorage();
        public MyVoxelContentConstitution GetVoxelRangeTypeInBoundingBox(BoundingBoxD box) => MyVoxelContentConstitution.Full;
    }
}
namespace Sandbox.ModAPI
{
    public sealed class QueuedWorker
    {
        public Action Job;
        public void StartBackground(Action job) { Job = job; }
    }
    public static class MyAPIGateway { public static readonly QueuedWorker Parallel = new QueuedWorker(); }
}
namespace EMMA3.Client
{
    internal sealed class OrganicVoxelRouter {}
    internal sealed class IceSliceProposal {}
    internal static class Emma3Log
    {
        public static readonly List<string> Entries = new List<string>();
        public static void Diagnostic(string line) { Entries.Add(line); }
        public static void Error(string line) { Entries.Add(line); }
    }
}
