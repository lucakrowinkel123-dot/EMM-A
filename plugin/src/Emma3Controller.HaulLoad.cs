using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private readonly List<IMyCubeGrid> haulPhysicallyAttached = new List<IMyCubeGrid>();
        private readonly List<IMyCubeGrid> haulMechanicallyAttached = new List<IMyCubeGrid>();
        private double iceDensity;

        private void PublishCarrierHaulLoad(BridgeDocument bridge)
        {
            if (!bridge.GetBool("homeHaulEnabled")) return;
            bridge.Set("homeLoadSecured", false);
            const string unknown = "Carrier-only load unavailable";
            if (blocks.CarrierRemote == null || blocks.ControlledGrid == null || blocks.CarrierConnector == null)
            {
                bridge.Set("homeLoadState", unknown);
                return;
            }
            if (blocks.CarrierConnector.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected)
            {
                bridge.Set("homeLoadState", "Waiting for Miner service and separation");
                return;
            }
            haulPhysicallyAttached.Clear();
            haulMechanicallyAttached.Clear();
            MyAPIGateway.GridGroups.GetGroup(blocks.ControlledGrid, GridLinkTypeEnum.Physical, haulPhysicallyAttached);
            MyAPIGateway.GridGroups.GetGroup(blocks.ControlledGrid, GridLinkTypeEnum.Mechanical, haulMechanicallyAttached);
            foreach (var grid in haulPhysicallyAttached)
                if (grid != blocks.ControlledGrid && !haulMechanicallyAttached.Contains(grid))
                {
                    bridge.Set("homeLoadState", unknown);
                    return;
                }
            if (iceDensity == 0)
            {
                var ice = MyDefinitionManager.Static.GetPhysicalItemDefinition(MyDefinitionId.Parse("MyObjectBuilder_Ore/Ice"));
                if (ice != null && ice.Mass > 0 && ice.Volume > 0) iceDensity = ice.Mass / (double)ice.Volume;
            }
            double capacity = resources.HaulCargoCapacity;
            double mass = blocks.CarrierRemote.CalculateShipMass().TotalMass;
            // A changed capacity invalidates the sampled non-cargo baseline.
            double baseline = bridge.GetDouble("homeCargoCapacity", -1) == capacity ? bridge.GetDouble("homeNonCargoMass", 0) : 0;
            if (!CarrierLoadLimit.TryAssess(capacity, resources.HaulCargoVolume, resources.HaulCargoMass,
                mass, iceDensity, baseline, out double limit, out string reason))
            {
                bridge.Set("homeLoadState", unknown);
                return;
            }
            if (baseline == 0)
                bridge.Set("homeNonCargoMass", (mass - resources.HaulCargoMass).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            bridge.Set("homeCargoCapacity", capacity.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            bridge.Set("homeLoadState", reason.Length == 0 ? "available" : "full");
            long sampled;
            long now = DateTime.UtcNow.Ticks;
            if (!long.TryParse(bridge.Get("homeLoadMeasuredUtc"), out sampled) || sampled > now || now - sampled > TimeSpan.TicksPerSecond)
                bridge.Set("homeLoadMeasuredUtc", now);
            bridge.Set("homeLoadReason", reason);
            bridge.Set("homeMassLimit", Math.Round(limit, 3));
            bridge.Set("homeCargoPercent", Math.Round(100 * resources.HaulCargoVolume / capacity, 2));
            bridge.Set("homeMass", Math.Round(mass, 3));
            int members = bridge.GetInt("fleetCount", -1);
            if (members < 1 || members > 4) return;
            for (int i = 0; i < members; i++) if (!bridge.GetBool("fleetStored" + i)) return;
            bridge.Set("homeLoadSecured", true);
        }
    }
}
