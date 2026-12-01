using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRageMath;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private long lastCompletedEntity;

        private void ProcessBridge()
        {
            BridgeDocument bridge = BridgeDocument.Parse(blocks.BridgeTimer.CustomData);
            minerPbReference.Publish(bridge);
            EnsureDefaults(bridge);
            ReadSettings(bridge);
            if (!VerifyReconnectFleet(bridge))
            {
                if (bridge.Dirty) blocks.BridgeTimer.CustomData = bridge.Serialize();
                return;
            }
            if (PumpFleetRename(bridge)) return;
            PumpStoredFleetUpgrade(bridge);
            PublishFullResetProof(bridge);
            PublishSetupPreflight(bridge);
            PumpInitialSetup(bridge);
            PumpSetupRegistration(bridge);
            PumpDockedStationTransfer(bridge);
            PublishFieldRoute(bridge);
            PublishHomeLegClearance(bridge);
            string gyroLeg = bridge.Get("homeLegRequest");
            long pilotIdentity = MyAPIGateway.Session?.Player?.IdentityId ?? 0;
            CarrierGyroCompatibility.Admit(blocks.ControlledGrid, pilotIdentity!=0 && blocks.ControlledGrid?.EntityId==carrierGridId
                && blocks.CarrierPilotPb?.CubeGrid==blocks.ControlledGrid && blocks.CarrierRemote?.CubeGrid==blocks.ControlledGrid
                && blocks.CarrierPilotPb.HasPlayerAccess(pilotIdentity) && blocks.CarrierRemote.HasPlayerAccess(pilotIdentity)
                && bridge.GetBool("homeRunActive") && bridge.Get("homeRunState") != "Holding"
                && bridge.Get("homeRouteMode") == "hops-v1" && gyroLeg.Length>0 && bridge.Get("homeLegClear")==gyroLeg);
            PublishStationMinerClearance(bridge);
            PublishTrafficGeometry(bridge);
            string retainedClaim = bridge.Get("destinationClaim");
            if (retainedClaim.Length > 0) destinationClaims.Publish(carrierName, retainedClaim);
            CaptureRegisteredMinerDimensions(bridge);
            InitializeBridgeCounters(bridge);
            InitializeFuelConnectionWarning(bridge);
            ApplyPluginFeatureSettings(bridge);
            ApplyPluginLcdSettings(bridge);
            resources.Publish(blocks, bridge.GetBool("iceReserveEnabled") || bridge.Get("selectionMode").Equals("Items", StringComparison.OrdinalIgnoreCase));
            PublishCarrierHaulLoad(bridge);
            UpdateProduction(bridge);
            UpdateRefinerySorters(bridge);
            TryRestoreVisualization(bridge);
            int reset = bridge.GetInt("resetSequence");
            if (reset > handledReset)
            {
                ReleaseDestination(bridge);
                acceptedPlanRequest = null;
                restartPlanningAfterCockpitLoss = false;
                CancelDeparturePreparation();
                CancelPlanningJob("clean reset");
                discardScanResult = discardScanResult || scanner.Active;
                scanner.Cancel();
                if (!scanner.Active)
                    scanner.ClearCurrent();
                planningActive = false;
                cockpitSuspended = false;
                backgroundScanActive = false;
                activePlan = null;
                restoredVisualizationPlan = null;
                lastVisualizationRestoreKey = "";
                visualizationSnapshots.Clear();
                bool fullFleetReset = bridge.GetInt("fleetFullReset") == reset;
                bool preserveHistory = bridge.GetInt("fleetCleanReset") == reset && !fullFleetReset;
                if (!preserveHistory)
                {
                    completed.Clear();
                    blocks.CompletedAsteroidsTimer.CustomData = completed.Serialize();
                }
                cache.Clear();
                scanOrder.Clear();
                scannedAsteroids.Clear();
                scanFootprints.Clear();
                candidates.Clear();
                backgroundCandidates.Clear();
                candidateIndex = 0;
                backgroundIndex = 0;
                nextBackgroundRefresh = frame + 60;
                matchingCandidates = 0;
                planningFailures = 0;
                lastPlanningFailure = "";
                handledRequest = Math.Max(handledRequest, bridge.GetInt("request"));
                handledCompletion = Math.Max(handledCompletion, bridge.GetInt("completionSequence"));
                if (blocks.MinerPathTimer != null)
                    blocks.MinerPathTimer.CustomData = "";
                fleetPublicationPaths.Clear();
                fleetPublicationMission = "";
                if (blocks.FleetPathTimer != null) blocks.FleetPathTimer.CustomData = "";
                if (blocks.CarrierPb != null)
                    foreach (string path in new[] { FleetPublicationFile, FleetPublicationFile + ".previous" })
                        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                if (fullFleetReset) ClearFullResetClientState(bridge);
                else if (!preserveHistory)
                {
                    TryRun(blocks.CarrierPb, "PluginAbort");
                    TryRun(blocks.MinerPb, "stop");
                }
                if (bridge.Get("resetSkipAsteroid").Length == 0 && bridge.GetInt("fleetCleanReset") == reset)
                    bridge.Set("resetSkipAsteroid", bridge.Get("asteroidEntityId"));
                bridge.Set("resetThroughRequest", handledRequest);
                ClearPublishedMission(bridge);
                handledReset = reset;
                bridge.Set("resetAck", reset);
                bridge.Set("completionAck", handledCompletion);
                bridge.Set("state", "idle");
                bridge.Set("message", preserveHistory ? "Soft reset complete; totals kept" : "Reset complete; paths, scans, caches, IDs cleared");
                Emma3Log.Info((preserveHistory ? "Soft reset retained completed IDs. " : "Reset cleared completed IDs. ")
                    + "Active mission, scan results, and generated routes cleared.");
            }

            PumpFleetPublication(bridge);
            CheckFleetPublicationFuel(bridge);

            int completion = bridge.GetInt("completionSequence");
            long id;
            if (completion > handledCompletion && long.TryParse(bridge.Get("completedEntityId"), out id) && id != 0)
            {
                completed.Add(id, bridge.Get("missionMinedOres"));
                blocks.CompletedAsteroidsTimer.CustomData = completed.Serialize();
                cache.Remove(id);
                handledCompletion = completion;
                if (bridge.Get("destinationEntityId") == id.ToString(CultureInfo.InvariantCulture)) ReleaseDestination(bridge);
                lastCompletedEntity = id;
                Emma3Log.Info("Marked asteroid entity " + id + " complete in EMM-A Ca Asteroid IDs.");

                activePlan = null;
                restoredVisualizationPlan = null;
                lastVisualizationRestoreKey = "";
                visualizationSnapshots.Clear();
            }
            // A PB can republish its older timer snapshot before receiving our receipt.
            // Re-acknowledge the same committed visit without touching the next plan.
            if (completion > 0 && completion == handledCompletion && bridge.GetInt("completionAck") < completion
                && long.TryParse(bridge.Get("completedEntityId"), out long completedId)
                && completedId == lastCompletedEntity && completed.HasRecordedVisit(completedId))
            {
                bridge.Set("completionAck", completion);
            }

            int request = bridge.GetInt("request");
            string command = bridge.Get("command");
            if ((request > handledRequest || (request == handledRequest && bridge.Get("state") == "requested")) && command.Equals("plan", StringComparison.OrdinalIgnoreCase))
            {
                handledRequest = request;
                HandlePlanningRequest(bridge);
            }
            else if (request > handledRequest && command.Equals("abort", StringComparison.OrdinalIgnoreCase))
            {
                handledRequest = request;
                ReleaseDestination(bridge);
                Abort("Carrier requested abort");
                bridge.Set("state", "aborted");
                bridge.Set("message", "planner aborted");
            }
            else if (request > handledRequest && command.Equals("continue", StringComparison.OrdinalIgnoreCase))
            {
                handledRequest = request;
                ContinueAfterCockpitLoss(bridge);
            }

            RetryPlanningState(bridge);

            if (bridge.Get("state") == "completed")
            {
                activePlan = null;
                restoredVisualizationPlan = null;
                visualizationSnapshots.Clear();
            }

            if (activePlan != null && bridge.Get("state") == "ready_dryrun" && settings.AllowMovement)
            {
                var reservation = planningCarrierOnly ? ReserveDestination(bridge, activePlan.Asteroid) : DestinationReservation.Granted;
                if (reservation == DestinationReservation.Conflict)
                {
                    activePlan = null;
                    nextOreSearchFrame = frame + 300;
                    bridge.Set("state", "waiting_ore");
                    bridge.Set("message", "Destination already claimed");
                }
                else
                {
                    bridge.Set("state", "ready");
                    bridge.Set("message", "validated plan released for movement");
                }
                RememberPlanningResponse(bridge);
            }
            else if (activePlan != null && bridge.Get("state") == "ready" && !settings.AllowMovement)
            {
                bridge.Set("state", "ready_dryrun");
                bridge.Set("message", "plan ready; Allow movement is Off");
            }

            bridge.Set("completedCount", completed.Count);
            bridge.Set("asteroidsScanned", scannedAsteroids.Count);
            // Idle discovery also runs between background sweeps. A parked or
            // disconnected client must not leave a perpetual searching label.
            bool surveying = blocks.IsCarrierPilot && !cockpitSuspended && !planningActive && activePlan == null
                && blocks.TryGetScanSphere(out _);
            bridge.Set("surveyPulse", surveying ? 1 + frame / 300 : 0);
            bridge.Set("continueAvailable", cockpitSuspended && blocks.IsCarrierPilot ? 1 : 0);
            bridge.Set("pluginLcdReady", pluginLcdOutput && blocks.IsCarrierPilot && blocks.CarrierLcdMain != null ? 1 : 0);
            bridge.Set("pluginLcdHeartbeat", pluginLcdHeartbeat);
            completedCarrierRouteMission = bridge.Get("carrierRouteCompletedMission");
            if (bridge.Dirty)
                blocks.BridgeTimer.CustomData = bridge.Serialize();
        }

        private void ReleaseDestination(BridgeDocument bridge)
        {
            string claim = bridge.Get("destinationClaim");
            if (claim.Length == 0) return;
            destinationClaims.Release(carrierName, claim);
            bridge.Remove("destinationClaim");
            bridge.Remove("destinationEntityId");
        }

        private void PublishUnavailableBridgeStatus()
        {
            string problem = string.IsNullOrWhiteSpace(blocks.Problem) ? "planner prerequisites are unavailable" : blocks.Problem;
            if (!string.Equals(problem, lastBlockProblem, StringComparison.Ordinal))
            {
                Emma3Log.Warn("Planner unavailable: " + problem + ".");
                lastBlockProblem = problem;
            }

            var bridgeTimer = blocks.BridgeTimer ?? lastBridge;
            if (bridgeTimer == null)
                return;
            BridgeDocument bridge = BridgeDocument.Parse(bridgeTimer.CustomData);
            EnsureDefaults(bridge);
            Emma3Log.SetEnabled(bridge.GetBool("scriptLogging"));
            InitializeBridgeCounters(bridge, false);
            if (!bridgeCountersInitialized) return;
            int request = bridge.GetInt("request");
            string command = bridge.Get("command");
            if (IsCockpitUnavailable(problem) && bridge.GetBool("allowSeatExitDuringMining", true)
                && (command.Equals("plan", StringComparison.OrdinalIgnoreCase) || command.Equals("continue", StringComparison.OrdinalIgnoreCase)))
                return; // The seated controller will consume this same request.
            bool actionable = command.Equals("plan", StringComparison.OrdinalIgnoreCase) || command.Equals("continue", StringComparison.OrdinalIgnoreCase) || command.Equals("abort", StringComparison.OrdinalIgnoreCase);
            if (request <= handledRequest || !actionable)
                return;
            handledRequest = request;
            bridge.Set("state", "error");
            bridge.Set("message", CompactUnavailableMessage(problem));
            new PlanRequestIdentity(bridge).Stamp(bridge);
            bridgeTimer.CustomData = bridge.Serialize();
            Emma3Log.Error("Rejected " + command + " request " + request + ": " + problem + ".");
        }

        private static bool IsCockpitUnavailable(string problem)
        {
            return problem == "sit in a Carrier cockpit" || problem == "planning requires the Carrier cockpit";
        }

        private static string CompactUnavailableMessage(string problem)
        {
            if (IsCockpitUnavailable(problem))
                return "Unavailable: use the Carrier cockpit.";
            if (problem == "no terminal system for occupied grid")
                return "Unavailable: no terminal system for this grid.";
            if (problem == "missing Plugin Bridge timer")
                return "Unavailable: missing Plugin Bridge timer.";
            if (problem == "missing Ores timer")
                return "Unavailable: missing Ores timer.";
            if (problem == "missing Asteroid IDs timer")
                return "Unavailable: missing Asteroid IDs timer.";
            if (problem == "missing Carrier programmable block")
                return "Unavailable: missing Carrier PB.";
            return "Unavailable: " + problem + ".";
        }

        private static void ClearPublishedMission(BridgeDocument bridge)
        {
            bridge.Set("command", "");
            bridge.Remove("lossMission"); bridge.RemovePrefix("lossRows");
            bridge.Remove("missionId");
            bridge.Remove("asteroidEntityId");
            bridge.Remove("targetPosition");
            bridge.Remove("targetForward");
            bridge.Remove("targetUp");
            bridge.Remove("carrierRouteCount");
            bridge.RemovePrefix("carrierRoute");
            bridge.Remove("pathHash");
            bridge.Remove("pathRecords");
            bridge.Remove("planeCount");
            bridge.Remove("completedEntityId");
            bridge.Remove("asteroidOres");
            bridge.Remove("missionMinedOres");
            bridge.Remove("missionPurpose");
            bridge.Remove("planType");
            bridge.Remove("requestedAsteroidEntityId");
            bridge.Remove("projectMinerDockPose");
            foreach (string prefix in new[] { "fleetAssignment", "fleetWorkMeters", "fleetPublish", "planResult", "asteroidBox" })
                bridge.RemovePrefix(prefix);
            foreach (string key in new[] { "fleetPathAck", "fleetOwners", "planIntent", "fReq", "fResult", "fWarning", "fuelConnectionWarning", "fuelConnectionStatus" })
                bridge.Remove(key);
        }

        private void InitializeBridgeCounters(BridgeDocument bridge, bool resumeInterruptedPlanning = true)
        {
            if (bridgeCountersInitialized)
                return;
            int request = bridge.GetInt("request");
            string state = bridge.Get("state");
            string command = bridge.Get("command");
            bool interruptedPlan = request > 0
                && (state.Equals("scanning", StringComparison.OrdinalIgnoreCase) || state.Equals("planning", StringComparison.OrdinalIgnoreCase))
                && (command.Equals("plan", StringComparison.OrdinalIgnoreCase) || command.Equals("continue", StringComparison.OrdinalIgnoreCase));
            if (interruptedPlan && !resumeInterruptedPlanning) return;
            if (interruptedPlan)
            {
                // Scan workers and planning jobs do not survive a session reload.
                command = "plan";
                state = "requested";
                bridge.Set("command", command);
                bridge.Set("state", state);
                bridge.Set("message", "Resuming interrupted planning after reload");
            }
            bool pending = state.Equals("requested", StringComparison.OrdinalIgnoreCase) && (command.Equals("plan", StringComparison.OrdinalIgnoreCase) || command.Equals("continue", StringComparison.OrdinalIgnoreCase) || command.Equals("abort", StringComparison.OrdinalIgnoreCase));
            handledRequest = pending && request > 0 ? request - 1 : request;
            int resetSequence = bridge.GetInt("resetSequence");
            string resetAckText = bridge.Get("resetAck");
            if (resetAckText.Length == 0)
            {
                handledReset = command == "reset" && state == "requested" ? Math.Max(0, resetSequence - 1) : resetSequence;
                bridge.Set("resetAck", handledReset);
            }
            else
            {
                handledReset = bridge.GetInt("resetAck");
            }

            handledCompletion = bridge.GetInt("completionAck");
            if (handledCompletion > 0 && handledCompletion == bridge.GetInt("completionSequence"))
                long.TryParse(bridge.Get("completedEntityId"), out lastCompletedEntity);
            bridgeCountersInitialized = true;
            Emma3Log.Diagnostic("Initialized bridge command counters: request=" + handledRequest + " reset=" + handledReset + " completionAck=" + handledCompletion + ".");
        }
    }
}
