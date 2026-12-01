using System;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private string reconnectRecovery;
        private int reconnectStarted;
        private bool reconnectReported, reconnectContinueSent;
        private int reconnectRetryFrame;

        internal void BeginReconnectRecovery(string recovery)
        {
            reconnectRecovery = recovery;
            reconnectStarted = frame;
            reconnectReported = reconnectContinueSent = false;
            reconnectRetryFrame = 0;
        }

        private bool VerifyReconnectFleet(BridgeDocument bridge)
        {
            if (reconnectRecovery == null)
            {
                if (bridge.Get("rejoinRequest").Length != 0) FinishReconnectFleet(bridge, "interrupted");
                return true;
            }
            if (!blocks.IsCarrierPilot || !bridge.GetBool("autonomousMining") || bridge.Get("rejoinCancel") == reconnectRecovery)
            {
                FinishReconnectFleet(bridge, "cancelled");
                return true;
            }
            bridge.Set("rejoinRequest", reconnectRecovery);
            string proof = bridge.Get("rejoinProof");
            if (proof == reconnectRecovery + "0")
            {
                FinishReconnectFleet(bridge, reconnectContinueSent ? "resumed" : "verified");
                return true;
            }
            if (settings.AllowMovement && proof == reconnectRecovery + "1" && frame >= reconnectRetryFrame)
            {
                reconnectRetryFrame = frame + 300;
                if (blocks.CarrierFleetPb != null)
                {
                    bridge.Set("rejoinContinue", reconnectRecovery);
                    bridge.Set("rejoinSeat", blocks.OccupiedController.CustomName);
                    bridge.Set("rejoinCheckedUtc", DateTime.UtcNow.Ticks);
                    reconnectContinueSent = true;
                }
                else if (blocks.CarrierPb != null && blocks.CarrierPb.TryRun("rejoin"))
                {
                    reconnectContinueSent = true;
                    bridge.MergeFrom(BridgeDocument.Parse(blocks.BridgeTimer.CustomData));
                }
            }

            bool waiting = frame - reconnectStarted < 3600;
            bridge.Set("rejoinState", waiting ? "verifying" : "held");
            if (!waiting && !reconnectReported)
            {
                Emma3Log.Warn(carrierName + " reconnect held. Waiting for the Commander to verify the mission, hangars and traffic.");
                reconnectReported = true;
            }
            return false;
        }

        private void FinishReconnectFleet(BridgeDocument bridge, string state)
        {
            bridge.Remove("rejoinRequest");
            bridge.Remove("rejoinProof");
            bridge.Remove("rejoinContinue");
            bridge.Remove("rejoinSeat");
            bridge.Remove("rejoinCheckedUtc");
            bridge.Set("rejoinState", state);
            reconnectRecovery = null;
            Emma3Log.Info(carrierName + " reconnect recovery " + state + ".");
        }
    }
}
