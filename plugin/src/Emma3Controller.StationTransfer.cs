using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game.ModAPI.Ingame.Utilities;
using IMyShipConnector = Sandbox.ModAPI.Ingame.IMyShipConnector;
using IMyTimerBlock = SpaceEngineers.Game.ModAPI.Ingame.IMyTimerBlock;
using IMyTerminalBlock = Sandbox.ModAPI.IMyTerminalBlock;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private readonly List<IMyTerminalBlock> stationBlocks = new List<IMyTerminalBlock>();
        private int stationResetRetryAt;
        private const string TransferSection = "StationTransfer";

        private void PumpDockedStationTransfer(BridgeDocument bridge)
        {
            int command = bridge.GetInt("stationTransferRequest");
            if (command <= 0) return;
            if (bridge.GetBool("homeRunActive") && bridge.Get("homeRunState") != "Unloading") return;
            bool pending = bridge.Get("stationTransferTicket").Length != 0;
            bool newRequest = command > bridge.GetInt("stationTransferResponse");
            string prior = bridge.Get("stationTransferComplete");
            if (!pending && !newRequest && prior.Length == 0) return;
            string hold = FindDockedStation(bridge, out IMyTimerBlock station, out IMyTimerBlock reports);
            if (hold != null)
            {
                if (pending || newRequest) bridge.Set("stationTransferMessage", hold);
                return;
            }
            var transfer = new MyIni();
            if (!transfer.TryParse(station.CustomData ?? ""))
            {
                bridge.Set("stationTransferMessage", "Station Transfer timer has invalid data.");
                return;
            }
            if (!pending && prior.Length > 0 && transfer.Get(TransferSection, "request").ToString() == prior
                && transfer.Get(TransferSection, "receipt").ToString() == prior
                && transfer.Get(TransferSection, "status").ToString() == "committed")
            {
                transfer.DeleteSection(TransferSection);
                station.CustomData = transfer.ToString();
            }
            if (!pending && !newRequest) return;
            var liveReport = new MyIni();
            if (!liveReport.TryParse(reports.CustomData ?? "")
                || !liveReport.ContainsKey("state", "reportCompleted") || !liveReport.ContainsKey("state", "miningTotals"))
            {
                bridge.Set("stationTransferMessage", "Waiting for the Carrier reports checkpoint.");
                return;
            }
            string totals = liveReport.Get("state", "miningTotals").ToString();
            string asteroid = liveReport.Get("state", "asteroidReport").ToString();
            int count = liveReport.Get("state", "reportCompleted").ToInt32(-1);
            string reportPin = count.ToString(CultureInfo.InvariantCulture) + "|" + totals + "|" + asteroid;
            if (count < 0 || !StationReport(totals, out _) || !StationReport(asteroid, out _))
            {
                bridge.Set("stationTransferMessage", "Carrier reports checkpoint is invalid.");
                return;
            }

            string ticket = bridge.Get("stationTransferTicket");
            string target = bridge.Get("homeStationName"), berth = bridge.Get("homeBerth");
            if (!pending)
            {
                if (transfer.Get(TransferSection, "request").ToString().Length != 0)
                {
                    bridge.Set("stationTransferMessage", "Resolve the previous Station Transfer timer request.");
                    return;
                }
                long previous;
                long.TryParse(bridge.Get("stationDeliverySequence"), NumberStyles.None, CultureInfo.InvariantCulture, out previous);
                if (previous == long.MaxValue)
                {
                    bridge.Set("stationTransferMessage", "Station delivery sequence exhausted.");
                    return;
                }
                long sequence = Math.Max(previous + 1, DateTime.UtcNow.Ticks);
                ticket = carrierName + "|" + sequence.ToString(CultureInfo.InvariantCulture)
                    + "|" + Guid.NewGuid().ToString("N") + "|" + count.ToString(CultureInfo.InvariantCulture);
                bridge.Set("stationDeliverySequence", sequence);
                bridge.Set("stationTransferTicket", ticket);
                bridge.Set("stationTransferReport", reportPin);
                bridge.Set("stationTransferStation", target + "|" + berth);
                bridge.Set("stationTransferResponse", command);
                // The Carrier must be able to replay the same ticket after a reload.
                blocks.BridgeTimer.CustomData = bridge.Serialize();
            }
            if (bridge.Get("stationTransferStation") != target + "|" + berth)
            {
                bridge.Set("stationTransferMessage", "Restore the original station and berth.");
                return;
            }
            string published = transfer.Get(TransferSection, "request").ToString();
            if (published.Length == 0)
            {
                transfer.DeleteSection(TransferSection);
                transfer.Set(TransferSection, "request", ticket);
                transfer.Set(TransferSection, "station", target);
                transfer.Set(TransferSection, "berth", berth);
                station.CustomData = transfer.ToString();
                bridge.Set("stationTransferMessage", "Waiting for station transfer.");
                return;
            }
            if (published != ticket || transfer.Get(TransferSection, "station").ToString() != target
                || transfer.Get(TransferSection, "berth").ToString() != berth)
            {
                bridge.Set("stationTransferMessage", "Station transfer ticket changed.");
                return;
            }
            if (transfer.Get(TransferSection, "receipt").ToString() != ticket
                || transfer.Get(TransferSection, "status").ToString() != "committed")
            {
                bridge.Set("stationTransferMessage", transfer.Get(TransferSection, "message").ToString("Waiting for station receipt."));
                return;
            }
            if (count == 0 && StationReport(totals, out bool emptyTotals) && emptyTotals
                && StationReport(asteroid, out bool emptyAsteroid) && emptyAsteroid)
            {
                bridge.Set("stationTransferComplete", ticket);
                bridge.Remove("stationTransferTicket");
                bridge.Remove("stationTransferReport");
                bridge.Remove("stationTransferReset");
                bridge.Remove("stationTransferStation");
                bridge.Set("stationTransferMessage", "Station credited delivery and Carrier report cleared.");
                // Persist the completed ticket before dropping the outbound request.
                blocks.BridgeTimer.CustomData = bridge.Serialize();
                transfer.DeleteSection(TransferSection);
                station.CustomData = transfer.ToString();
                return;
            }
            if (reportPin != bridge.Get("stationTransferReport"))
            {
                bridge.Set("stationTransferMessage", "Carrier report changed after transfer began. Totals held for inspection.");
                return;
            }
            bridge.Set("stationTransferMessage", "Station credited delivery. Waiting for the Carrier report reset.");
            if (bridge.GetBool("homeRunActive"))
            {
                bridge.Set("stationTransferReset", ticket);
                return;
            }
            if (frame < stationResetRetryAt) return;
            stationResetRetryAt = frame + 300;
            // Read back the report checkpoint before the transfer is marked complete.
            TryRun(blocks.CarrierPb, "report reset");
        }

        private string FindDockedStation(BridgeDocument bridge, out IMyTimerBlock transfer, out IMyTimerBlock reports)
        {
            transfer = reports = null;
            if (!blocks.IsCarrierOccupied) return "Sit in the Carrier control seat.";
            if (bridge.GetBool("autonomousMining") || blocks.CarrierConnector.Status == Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected)
                return "Stop AM and secure the Miners before station transfer.";
            int count = bridge.GetInt("fleetCount", -1);
            if (count < 0 || count > 1) return "Fleet state unavailable.";
            for (int i = 0; i < count; i++)
                if (!bridge.GetBool("fleetStored" + i)) return "Verify all registered Miners are stored.";
            var velocity = blocks.CarrierRemote.GetShipVelocities();
            if (velocity.LinearVelocity.LengthSquared() > 0.01 || velocity.AngularVelocity.LengthSquared() > 0.0001)
                return "Stop Carrier movement for station transfer.";
            string station = bridge.Get("homeStationName"), berth = bridge.Get("homeBerth"), port = bridge.Get("homeStationConnector");
            if (station.Length == 0 || station.Contains("|") || berth.Length != 1 || berth[0] < 'A' || berth[0] > 'E' || port.Length == 0)
                return "Configure the dedicated station connector and berth.";
            blocks.GetCarrierBlocks(stationBlocks);
            var connector = FindSetupBlock<IMyShipConnector>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("Station Connector"));
            if (connector?.Status != Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected || connector.OtherConnector?.CustomName != port
                || connector.OtherConnector.CubeGrid == blocks.ControlledGrid || connector.OtherConnector.CubeGrid.CustomName != station)
                return "Dock to the configured station berth.";
            transfer = FindSetupBlock<IMyTimerBlock>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("Station Transfer"));
            reports = FindSetupBlock<IMyTimerBlock>(stationBlocks, blocks.ControlledGrid, blocks.Names.Ca("INI Reports"));
            long player = MyAPIGateway.Session.Player.IdentityId;
            if (!(transfer is IMyTerminalBlock owned) || !owned.HasPlayerAccess(player) || reports == null)
                return "Install the Carrier Station Transfer and INI Reports timers.";
            return null;
        }

        private static bool StationReport(string raw, out bool empty)
        {
            empty = false;
            string[] fields = raw.Split('~');
            if (fields.Length != 6 && fields.Length != 7) return false;
            bool zero = true;
            for (int i = 0; i < 5; i++)
            {
                double value;
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    || !(value >= 0 && value < double.PositiveInfinity)) return false;
                zero &= value == 0;
            }
            empty = zero && fields[5].Length == 0;
            return true;
        }
    }
}
