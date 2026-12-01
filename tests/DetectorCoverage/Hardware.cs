using System;
using Sandbox.ModAPI;
using VRage.Game.Components;

namespace Sandbox.ModAPI
{
    public class Grid { public long EntityId; }
    public interface IMyTerminalBlock
    {
        Grid CubeGrid { get; }
        bool Closed { get; }
        bool MarkedForClose { get; }
        bool IsWorking { get; }
        bool HasPlayerAccess(long player);
    }
    public interface IMyOreDetector : IMyTerminalBlock { bool Enabled { get; } }
    internal class TestBlock : IMyTerminalBlock
    {
        public Grid CubeGrid { get; } = new Grid();
        public bool Closed { get; set; }
        public bool MarkedForClose { get; set; }
        public bool IsWorking { get; set; } = true;
        public TestBlock(long grid) { CubeGrid.EntityId = grid; }
        public bool HasPlayerAccess(long player) => player == 7;
    }
    internal sealed class TestDetector : TestBlock, IMyOreDetector
    {
        public bool Enabled { get; set; } = true;
        public TestDetector(long grid) : base(grid) {}
    }
}

namespace VRage.Game.Components
{
    public class ModContext
    {
        public string ModServiceName = "Steam";
        public ModItem ModItem = new ModItem();
    }
    public class ModItem { public ulong PublishedFileId = 3580646786; }
    public abstract class MySessionComponentBase { public ModContext ModContext = new ModContext(); }
}

namespace Sandbox.Game.World
{
    public sealed class MySession
    {
        public static MySession Static;
        public MySessionComponentBase Component;
        public MySessionComponentBase GetComponentByTypeName(string name)
            => Component != null && Component.GetType().FullName == name ? Component : null;
        public MySessionComponentBase GetComponent(Type type)
            => Component != null && Component.GetType() == type ? Component : null;
    }
}

namespace AsteroidScanner.Data.Scripts.AsteroidScanner
{
    public sealed class Session : MySessionComponentBase
    {
        public float DetailedScanRange = 5000;
        public IMyOreDetector ActiveDetector { get; set; }
    }
}
