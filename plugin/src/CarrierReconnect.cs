using System;
using System.Collections.Generic;
using System.Reflection;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using SpaceEngineers.Game.GUI;
using SpaceEngineers.Game.World;
using VRage.Game.Entity.UseObject;
using VRage.ModAPI;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed class CarrierReconnect
    {
        private readonly FieldInfo tableField = typeof(MyGuiScreenMedicals).GetField("m_respawnsTable", BindingFlags.NonPublic | BindingFlags.Instance);
        private readonly MethodInfo respawn = typeof(MyGuiScreenMedicals).GetMethod("onRespawnClick",
            BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(MyGuiControlButton) }, null);
        private string carrier, seat;
        private ulong server;
        private bool armed, hadConnection, spawned;
        private MyCockpit requestedCockpit;
        private string recovery;
        private int polls;
        private long spawnGrid;
        private MyGuiScreenMedicals spawnScreen;

        internal void Remember(ulong endpoint, string name, string controlSeat, bool active)
        {
            if (armed || spawned || recovery != null || endpoint == 0) return;
            server = endpoint;
            carrier = active ? name : null;
            seat = active ? controlSeat : null;
            hadConnection = true;
        }

        internal void Poll(object session, ulong endpoint)
        {
            if (session == null || endpoint == 0)
            {
                if (requestedCockpit != null || recovery != null) { Cancel("connection lost during seat recovery"); return; }
                if (hadConnection && carrier != null) { armed = true; polls = 0; }
                hadConnection = false;
                return;
            }
            if (!armed && !spawned && recovery == null) return;
            if (endpoint != server || ++polls > 1800) { Cancel("server changed or reconnect timed out"); return; }
            if (recovery != null)
            {
                if (!ReferenceEquals(MySession.Static?.ControlledEntity?.Entity, requestedCockpit)) Cancel("left the recovered control seat");
                return;
            }
            if (spawned)
            {
                if (MyGuiScreenMedicals.Static == spawnScreen) return;
                TrySeat();
                return;
            }

            var screen = MyGuiScreenMedicals.Static;
            if (screen == null)
            {
                if (MySession.Static?.LocalCharacter is Sandbox.Game.Entities.Character.MyCharacter existing && !existing.IsDead)
                    Cancel(null); // The world resumed directly, without a spawn decision.
                return;
            }
            if (MyScreenManager.GetScreenWithFocus() != screen) return;
            if (tableField == null || respawn == null) { Cancel("spawn menu controls are unavailable"); return; }
            var table = tableField.GetValue(screen) as MyGuiControlTable;
            if (table == null || table.RowsCount == 0) return;
            string expected = carrier + " Bridge";
            var labels = new string[table.RowsCount];
            for (int i = 0; i < table.RowsCount; i++)
            {
                var room = table.GetRow(i)?.UserData as MySpaceRespawnComponent.MyRespawnPointInfo;
                if (room != null && room.MedicalRoomGridId > 0) labels[i] = room.MedicalRoomName;
            }
            int index = BridgeSpawnSelection.Find(carrier, labels);
            if (index == BridgeSpawnSelection.Ambiguous) { Cancel("more than one spawn is named " + expected); return; }
            if (index < 0)
            {
                if (polls >= 300) Cancel("spawn " + expected + " is unavailable");
                return;
            }
            table.SelectedRowIndex = index;
            if (!(table.SelectedRow?.UserData is MySpaceRespawnComponent.MyRespawnPointInfo selected)
                || selected.MedicalRoomGridId <= 0 || selected.MedicalRoomName != expected) return;
            spawnGrid = selected.MedicalRoomGridId;
            armed = false;
            spawned = true;
            spawnScreen = screen;
            polls = 0;
            // Use the ordinary menu action and its own server access and confirmation checks.
            respawn.Invoke(screen, new object[] { null });
        }

        private void TrySeat()
        {
            var character = MySession.Static?.LocalCharacter;
            if (character == null || character.IsDead) return;
            var controlled = MySession.Static.ControlledEntity?.Entity;
            if (requestedCockpit != null)
            {
                if (ReferenceEquals(controlled, requestedCockpit))
                {
                    spawned = false;
                    recovery = Guid.NewGuid().ToString("N");
                    polls = 0;
                    Emma3Log.Info("Reconnect confirmed entry to " + seat + ". Verifying fleet recovery.");
                }
                else if (!ReferenceEquals(controlled, character)) Cancel("a different control seat was selected");
                else if (polls > 600) Cancel("control seat entry was not acknowledged");
                return;
            }
            if (!ReferenceEquals(controlled, character)) { Cancel(null); return; }
            IMyEntity entity;
            if (!MyAPIGateway.Entities.TryGetEntityById(spawnGrid, out entity) || !(entity is MyCubeGrid grid) || grid.Closed) return;
            if (!BlockContext.TryReadCarrierName(grid, out string configuredCarrier)) return;
            if (configuredCarrier != carrier)
            { Cancel("spawn did not resolve to the last active Carrier"); return; }
            var terminal = MyAPIGateway.TerminalActionsHelper?.GetTerminalSystemForGrid(grid);
            if (terminal == null) return;
            var seats = new List<IMyTerminalBlock>();
            terminal.GetBlocksOfType(seats, b => b is MyCockpit && b.CubeGrid == grid && b.CustomName == seat);
            if (seats.Count == 0) return;
            if (seats.Count != 1) { Cancel("expected one control seat named " + seat); return; }
            var cockpit = (MyCockpit)seats[0];
            var player = MyAPIGateway.Session?.Player;
            if (player == null) return;
            if (!cockpit.HasPlayerAccess(player.IdentityId) || !cockpit.IsWorking || cockpit.Pilot != null
                || Vector3D.DistanceSquared(character.PositionComp.GetPosition(), cockpit.PositionComp.GetPosition()) > 25)
            { Cancel("control seat is unavailable near the bridge spawn"); return; }
            requestedCockpit = cockpit;
            polls = 0;
            cockpit.RequestUse(UseActionEnum.Manipulate, character);
            Emma3Log.Info("Reconnect requested entry to " + seat + ".");
        }

        internal string TakeRecovery(long grid, string name)
        {
            if (recovery == null || grid != spawnGrid || carrier != name) return null;
            string result = recovery;
            Cancel(null);
            return result;
        }

        internal void Cancel(string reason)
        {
            armed = spawned = hadConnection = false;
            carrier = seat = null;
            spawnScreen = null;
            spawnGrid = 0;
            requestedCockpit = null;
            recovery = null;
            if (reason != null) Emma3Log.Warn("Reconnect held: " + reason + ".");
        }
    }
}
