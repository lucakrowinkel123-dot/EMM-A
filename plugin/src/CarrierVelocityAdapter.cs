using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed class CarrierVelocityAdapter
    {
        const long Channel = 9806650;
        IMySession session;
        IMyUtilities bus;
        Func<IMyCubeGrid, Vector3D> getVelocity;
        long epoch, sequence, identity;
        int untilRequest;
        readonly Dictionary<long,long> nextCapacityNotice = new Dictionary<long,long>();
        bool required, workshop;

        public void Update(IMySession current, IMyUtilities utilities, long player)
        {
            if (session != current || bus != utilities || identity != player)
            {
                Detach();
                if (current == null || utilities == null || player == 0) return;
                session = current;
                bus = utilities;
                identity = player;
                epoch = DateTime.UtcNow.Ticks;
                foreach (var item in current.Mods)
                    if (item.PublishedFileId == 2832248541UL) workshop = required = true;
                bus.RegisterMessageHandler(Channel, Receive);
            }
            if (bus != null && getVelocity == null && untilRequest-- <= 0)
            {
                untilRequest = 300;
                bus.SendModMessage(Channel, "init");
            }
        }

        void Receive(object message)
        {
            var endpoints = message as IDictionary<string, Delegate>;
            Delegate endpoint;
            if (endpoints == null || !endpoints.TryGetValue("GetVelocity", out endpoint)) return;
            required = true;
            getVelocity = endpoint as Func<IMyCubeGrid, Vector3D>;
            CarrierGyroCompatibility.Bind(getVelocity,workshop,session);
        }

        public void Detach()
        {
            if (bus != null) bus.UnregisterMessageHandler(Channel, Receive);
            CarrierGyroCompatibility.Detach();
            workshop = false;
            nextCapacityNotice.Clear();
            session = null; bus = null; identity = 0;
            getVelocity = null; required = false; untilRequest = 0; sequence = 0;
        }

        public void Publish(BlockContext blocks, long expectedGrid)
        {
            var grid = blocks.ControlledGrid;
            var remote = blocks.CarrierRemote;
            var pilot = blocks.CarrierPilotPb;
            if (bus == null || grid == null || grid.EntityId != expectedGrid || remote == null || pilot == null
                || remote.Closed || pilot.Closed || remote.CubeGrid != grid || pilot.CubeGrid != grid
                || !remote.HasPlayerAccess(identity) || !pilot.HasPlayerAccess(identity)) return;
            string original = remote.CustomData ?? "";
            string pilotData = pilot.CustomData ?? "";
            bool previouslyRequired = pilotData.StartsWith(CarrierVelocityRecord.Required, StringComparison.Ordinal);
            bool fullPilot = !previouslyRequired && pilotData.Length > 64000 - CarrierVelocityRecord.Required.Length;
            if (!required && !fullPilot && !previouslyRequired && !original.StartsWith(CarrierVelocityRecord.Prefix, StringComparison.Ordinal)) return;
            // Once a Carrier changes hands its previous client's binding can still exist.
            // Keep the current publisher unless this client actually occupies the Carrier.
            long now = DateTime.UtcNow.Ticks;
            if (!blocks.IsCarrierOccupied && CarrierVelocityRecord.OtherPublisherIsLive(original, identity, now)) return;
            string marked = CarrierVelocityRecord.SetRequired(pilotData, required);
            if (required && marked != null && marked != pilotData) pilot.CustomData = marked;
            string value = required ? "U" : "N";
            if (getVelocity != null && grid.Physics != null)
            {
                try
                {
                    var v = getVelocity(grid);
                    if (v.IsValid()) value = string.Format(CultureInfo.InvariantCulture, "V|{0:R}|{1:R}|{2:R}", v.X, v.Y, v.Z);
                }
                catch { getVelocity = null; untilRequest = 0; }
            }
            string fields = string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                expectedGrid, remote.EntityId, pilot.EntityId, identity, epoch, ++sequence, now, value);
            string updated = CarrierVelocityRecord.Replace(original, fields);
            if (updated != null) remote.CustomData = updated;
            if (fullPilot && updated == null)
            {
                long next;
                if (!nextCapacityNotice.TryGetValue(pilot.EntityId, out next) || now >= next)
                {
                    // ModAPI.Run forwards to the server. Ingame.TryRun is local-only on a client.
                    var program = pilot as Sandbox.ModAPI.IMyProgrammableBlock;
                    if (program != null) program.Run(required ? "velocity capacity hold" : "velocity capacity native");
                    nextCapacityNotice[pilot.EntityId] = now + TimeSpan.TicksPerSecond;
                }
            }
            if (!required && marked != null && marked != pilotData) pilot.CustomData = marked;
        }
    }

    internal sealed partial class Emma3Controller
    {
        internal void PublishTravelVelocity(CarrierVelocityAdapter source)
        {
            source.Publish(blocks, carrierGridId);
        }
    }
}
