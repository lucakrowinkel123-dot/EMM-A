using System;
using System.Collections.Generic;
using System.Reflection;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed class CarrierOreScanner
    {
        // Asteroid Scanner (SDX2) exposes scan receipts through its API. The live mode
        // and nominal detailed range are public members of its registered session component.
        private const ulong WorkshopId = 3580646786;
        private const string ComponentName = "AsteroidScanner.Data.Scripts.AsteroidScanner.Session";
        private const BindingFlags PublicMember = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private IMyTerminalBlock commander;
        private readonly List<IMyOreDetector> detectors = new List<IMyOreDetector>();
        private Type scannerType;
        private PropertyInfo activeDetector;
        private FieldInfo detailedScanRange;

        public void Clear()
        {
            commander = null;
            detectors.Clear();
            scannerType = null;
            activeDetector = null;
            detailedScanRange = null;
        }

        public void Bind(IMyTerminalBlock carrier, List<IMyTerminalBlock> blocks)
        {
            Clear();
            commander = carrier;
            var grid = carrier?.CubeGrid;
            if (grid == null) return;
            foreach (var block in blocks)
                if (block is IMyOreDetector detector && detector.CubeGrid?.EntityId == grid.EntityId)
                    detectors.Add(detector);
        }

        // Service work can continue out of seat. Reading asteroid contents additionally
        // requires the player to occupy this carrier with its actual scanner mode active.
        public bool HasWorkingDetector(long player, long occupiedGrid)
        {
            if (!IsBound(player, occupiedGrid) || !TryReadScanner(CurrentComponent(), out _, out _)) return false;
            foreach (var detector in detectors)
                if (Usable(detector, player)) return true;
            return false;
        }

        public bool TryGetSphere(long player, long occupiedGrid, Vector3D playerPosition, out BoundingSphereD sphere)
        {
            sphere = default(BoundingSphereD);
            if (occupiedGrid == 0 || !IsBound(player, occupiedGrid) || !DetectorScanPolicy.IsFinite(playerPosition)
                || !TryReadScanner(CurrentComponent(), out var active, out double radius))
                return false;
            if (active == null || !detectors.Contains(active) || !Usable(active, player)) return false;
            sphere = new BoundingSphereD(playerPosition, radius);
            return true;
        }

        private bool IsBound(long player, long occupiedGrid)
        {
            long grid = commander?.CubeGrid?.EntityId ?? 0;
            return player != 0 && grid != 0 && !commander.Closed && !commander.MarkedForClose
                && commander.HasPlayerAccess(player) && (occupiedGrid == 0 || occupiedGrid == grid);
        }

        private bool Usable(IMyOreDetector block, long player)
        {
            return !block.Closed && !block.MarkedForClose && block.CubeGrid?.EntityId == commander.CubeGrid.EntityId
                && block.Enabled && block.IsWorking && block.HasPlayerAccess(player);
        }

        private MySessionComponentBase CurrentComponent()
        {
            var session = MySession.Static;
            var component = scannerType == null ? null : session?.GetComponent(scannerType);
            return component ?? session?.GetComponentByTypeName(ComponentName);
        }

        internal bool TryReadScanner(MySessionComponentBase component, out IMyOreDetector active, out double radius)
        {
            active = null;
            radius = 0;
            var context = component?.ModContext;
            if (context == null || context.ModItem.PublishedFileId != WorkshopId ||
                !string.Equals(context.ModServiceName, "Steam", StringComparison.OrdinalIgnoreCase))
                return false;
            var type = component.GetType();
            if (scannerType != type)
            {
                if (type.FullName != ComponentName) return false;
                scannerType = type;
                detailedScanRange = type.GetField("DetailedScanRange", PublicMember);
                activeDetector = type.GetProperty("ActiveDetector", PublicMember);
            }
            if (detailedScanRange?.FieldType != typeof(float) || activeDetector?.PropertyType != typeof(IMyOreDetector)
                || activeDetector.GetGetMethod() == null)
                return false;
            radius = (float)detailedScanRange.GetValue(component);
            if (!DetectorScanPolicy.ValidRange(radius)) return false;
            try { active = activeDetector.GetValue(component) as IMyOreDetector; }
            catch (TargetInvocationException) { return false; }
            return true;
        }
    }
}
