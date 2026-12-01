using System;
using System.Collections.Generic;
using System.IO;
using Sandbox.ModAPI;
using VRage.FileSystem;
using VRage.Plugins;

namespace EMMA3.Client
{
    public sealed class Plugin : IPlugin
    {
        internal const string ProductName = "EMM-A 0.10.30B";
        private sealed class CarrierSlot
        {
            public long Grid;
            public Emma3Controller Controller;
            public int Failures, RetryAt;
        }

        private const int MaxCarriers = 5;
        private const int MaxConsecutiveUpdateFailures = 5;
        private readonly Dictionary<string, CarrierSlot> carriers =
            new Dictionary<string, CarrierSlot>(StringComparer.OrdinalIgnoreCase);
        private DestinationClaims claims = new DestinationClaims();
        private readonly CarrierReconnect reconnect = new CarrierReconnect();
        private readonly CarrierVelocityAdapter travelVelocity = new CarrierVelocityAdapter();
        private readonly StartupNaming startupNaming = new StartupNaming();
        private int frame, nextLogAttempt, initializationAttempts;
        private string userDataPath, lastBindingProblem;
        private object activeSession;
        internal static string LogInstance
        {
            get
            {
                using (var process = System.Diagnostics.Process.GetCurrentProcess())
                    return "Account " + MyAPIGateway.Session.Player.SteamUserId + " PID " + process.Id;
            }
        }
        internal static string LogWorld
        {
            get
            {
                ulong server = MyAPIGateway.Multiplayer?.ServerId ?? 0;
                var session = MyAPIGateway.Session;
                return server == 0 ? session.Name + " " + session.CurrentPath : server + " " + session.Name;
            }
        }
        public void Init(object gameInstance)
        {
            // Startup messages are buffered until the game supplies its instance directory.
            Emma3Log.BootstrapInfo(ProductName + " loaded; waiting for the Space Engineers session.");
        }

        public void Update()
        {
            EmmaTiming.GameSimulationTime.Poll();
            object currentSession = MyAPIGateway.Session;
            try { reconnect.Poll(currentSession, MyAPIGateway.Multiplayer?.ServerId ?? 0); }
            catch (Exception ex) { reconnect.Cancel(ex.GetBaseException().Message); }
            bool hasPlayer = currentSession != null && MyAPIGateway.Session.Player != null;
            startupNaming.Listen(hasPlayer);
            travelVelocity.Update(MyAPIGateway.Session, MyAPIGateway.Utilities, hasPlayer ? MyAPIGateway.Session.Player.IdentityId : 0);
            if (!hasPlayer) return;
            if (!ReferenceEquals(activeSession, currentSession))
            {
                DetachCarriers();
                if (activeSession != null) Emma3Log.Dispose();
                activeSession = currentSession;
                claims = new DestinationClaims();
                userDataPath = lastBindingProblem = null;
                frame = nextLogAttempt = initializationAttempts = 0;
                Emma3Log.BootstrapInfo(ProductName + " detected a new Space Engineers world/session; request counters and asteroid caches were reset.");
            }

            frame++;
            if (userDataPath == null && (frame < nextLogAttempt || !TryInitializeLog())) return;
            if (frame % 60 == 1 || carriers.Count == 0)
            {
                try { BindOccupiedCarrier(); }
                catch (Exception ex) { LogBindingProblem("Carrier discovery held: " + ex.GetBaseException().Message); }
            }
            foreach (var binding in carriers)
                UpdateCarrier(binding.Key, binding.Value);
        }

        private void BindOccupiedCarrier()
        {
            long grid;
            string name;
            if (!BlockContext.TryOccupiedCarrier(out grid, out name)) return;
            CarrierSlot slot;
            if (carriers.TryGetValue(name, out slot))
            {
                if (slot.Grid == grid) return;
                if (BlockContext.CarrierGridAvailable(slot.Grid))
                {
                    LogBindingProblem(name + ": duplicate Carrier name. Select a unique NameShip.");
                    return;
                }
                slot.Controller?.Detach();
                carriers.Remove(name);
            }
            if (carriers.Count >= MaxCarriers)
            {
                LogBindingProblem(name + ": five Carrier controllers are already bound.");
                return;
            }

            carriers.Add(name, new CarrierSlot { Grid = grid });
            lastBindingProblem = null;
            Emma3Log.Info("Bound Carrier " + name + " grid " + grid + ".");
        }

        private void LogBindingProblem(string problem)
        {
            if (lastBindingProblem == problem) return;
            lastBindingProblem = problem;
            Emma3Log.Warn(problem);
        }

        private void UpdateCarrier(string name, CarrierSlot slot)
        {
            if (slot.Failures >= MaxConsecutiveUpdateFailures || frame < slot.RetryAt) return;
            try
            {
                if (slot.Controller == null)
                    slot.Controller = new Emma3Controller(userDataPath, slot.Grid, name, claims);
                var recovery = reconnect.TakeRecovery(slot.Grid, name);
                if (recovery != null) slot.Controller.BeginReconnectRecovery(recovery);
                slot.Controller.Update();
                if (frame % 6 == 1) slot.Controller.PublishTravelVelocity(travelVelocity);
                if (frame % 60 == 1) slot.Controller.ObserveReconnect(reconnect, MyAPIGateway.Multiplayer?.ServerId ?? 0);
                if (slot.Controller.RebindRequested)
                {
                    slot.Controller.Detach();
                    slot.Controller = null;
                }
                slot.Failures = 0;
            }
            catch (Exception ex)
            {
                slot.Failures++;
                slot.RetryAt = frame + 300;
                Emma3Log.Error(name + " update failed: " + ex);
                try { slot.Controller?.Abort(CompactPluginFailure(ex.GetBaseException())); }
                catch (Exception abortEx) { Emma3Log.Error(name + " abort failed: " + abortEx); }
                try { slot.Controller?.Detach(); }
                catch (Exception detachEx) { Emma3Log.Error(name + " detach failed: " + detachEx); }
                slot.Controller = null;
                if (slot.Failures >= MaxConsecutiveUpdateFailures)
                    Emma3Log.Error(name + " stopped after repeated failures. Other Carrier controllers remain active.");
            }
        }

        private static string CompactPluginFailure(Exception root)
        {
            const string workshopPoseFailure = "Workshop poses require finite x,y,z values; no default flight positions are assumed.";
            if (root is InvalidOperationException && string.Equals(root.Message, workshopPoseFailure, StringComparison.Ordinal))
                return "Error: Workshop pose X/Y/Z must be finite";
            return "Error: " + root.GetType().Name + ": " + root.Message;
        }

        public void Dispose()
        {
            try
            {
                foreach (CarrierSlot slot in carriers.Values)
                    slot.Controller?.Dispose();
            }
            finally
            {
                travelVelocity.Detach();
                startupNaming.Listen(false);
                carriers.Clear();
                activeSession = null;
                Emma3Log.Info(ProductName + " stopped.");
                Emma3Log.Dispose();
            }
        }

        private void DetachCarriers()
        {
            foreach (CarrierSlot slot in carriers.Values)
                slot.Controller?.Detach();
            carriers.Clear();
        }

        private bool TryInitializeLog()
        {
            nextLogAttempt = frame + 300;
            initializationAttempts++;
            try
            {
                string path = GetUserDataPath();
                Emma3Log.Initialize(path, 25 * 1024 * 1024, 3, LogInstance, LogWorld, ProductName);
                userDataPath = path;
                Emma3Log.Diagnostic(ProductName + " session initialized after " + initializationAttempts + " attempt(s). User data: " + path);
                return true;
            }
            catch (Exception ex)
            {
                Emma3Log.BootstrapError("Session initialization attempt " + initializationAttempts + " failed; retrying: " + ex);
                return false;
            }
        }

        private static string GetUserDataPath()
        {
            string result = MyFileSystem.UserDataPath;
            if (string.IsNullOrWhiteSpace(result) || !Path.IsPathRooted(result))
                throw new InvalidOperationException("No Space Engineers user-data path is available yet.");
            Directory.CreateDirectory(result);
            return result;
        }
    }
}
