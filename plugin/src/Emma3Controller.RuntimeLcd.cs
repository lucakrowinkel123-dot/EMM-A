using System;
using System.Diagnostics;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRageMath;
using IMyProgrammableBlock = Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
using IMyTextPanel = Sandbox.ModAPI.Ingame.IMyTextPanel;

namespace EMMA3.Client
{
    internal sealed partial class Emma3Controller
    {
        private static readonly int[] CarrierRuntimeRoles = { 0, 1, RuntimeReadout.CarrierFleetRow, RuntimeReadout.CarrierLcdRow };
        private readonly RuntimeReadout runtimeReadout = new RuntimeReadout();
        private long lastRuntimeSecond = -1;
        private IMyTextPanel configuredRuntimePanel;
        private int nextRuntimeErrorFrame;

        private void UpdateRuntimeLcd()
        {
            long second = Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            if (second == lastRuntimeSecond) return;
            lastRuntimeSecond = second;
            double simulationSecond = EmmaTiming.GameSimulationTime.Ticks / 60;
            try
            {
                IMyTextPanel panel = blocks.CarrierLcdRuntime;
                if (!pluginLcdOutput || !blocks.IsCarrierPilot || panel == null || !panel.IsWorking)
                {
                    runtimeReadout.Clear(); configuredRuntimePanel = null;
                    return;
                }
                var ids = new IMyProgrammableBlock[12];
                var stored = new bool[12];
                ids[0] = blocks.CarrierPb;
                ids[1] = blocks.CarrierPilotPb;
                ids[RuntimeReadout.CarrierLcdRow] = blocks.CarrierLcdPb;
                ids[RuntimeReadout.CarrierFleetRow] = blocks.CarrierFleetPb;
                BridgeDocument fleet = BridgeDocument.Parse(blocks.BridgeTimer?.CustomData);
                int count = Math.Min(4, Math.Max(0, fleet.GetInt("fleetCount")));
                runtimeReadout.Observe(fleet.Get("homeRuntime"), simulationSecond);
                if (count == 0)
                {
                    ids[2] = blocks.MinerPb;
                    ids[3] = blocks.MinerPilotPb;
                    stored[2] = stored[3] = ids[2] == null && ids[3] == null && blocks.IsMinerHangared;
                }

                for (int i = 0; i < count; i++)
                {
                    int slot = RuntimeSlot(fleet.Get("fleetLabel" + i), i);
                    int row = RuntimeReadout.MinerCommanderRow(slot);
                    long commander, pilot;
                    long.TryParse(fleet.Get("fleetCommander" + i), out commander);
                    long.TryParse(fleet.Get("fleetPilot" + i), out pilot);
                    var member = ResolveMinerPbEntity(commander);
                    if (member != null && blocks.MatchesMiner(member))
                    {
                        ids[row] = member;
                        var memberPilot = ResolveMinerPbEntity(pilot);
                        if (memberPilot?.CubeGrid == member.CubeGrid) ids[row + 1] = memberPilot;
                    }
                    stored[row] = stored[row + 1] = fleet.GetBool("fleetStored" + i);
                }

                for (int i = 0; i < ids.Length; i++) runtimeReadout.Bind(i, LiveRuntimeId(ids[i]));
                if (TimerBelongsTo(lastCarrierInfoTimer, blocks.CarrierPb, CarrierInfoTimerName))
                    runtimeReadout.Observe(lastCarrierInfoTimer.CustomData, simulationSecond);
                if (TimerBelongsTo(lastMinerInfoTimer, blocks.MinerPb, MinerInfoTimerName))
                    runtimeReadout.Observe(lastMinerInfoTimer.CustomData, simulationSecond);
                for (int i = 0; i < count; i++)
                {
                    runtimeReadout.Observe(fleet.Get("fleetRuntimeCommander" + i), simulationSecond);
                    runtimeReadout.Observe(fleet.Get("fleetRuntimePilot" + i), simulationSecond);
                }

                if (!ReferenceEquals(configuredRuntimePanel, panel) || panel.ContentType != ContentType.SCRIPT)
                {
                    panel.ContentType = ContentType.SCRIPT;
                    panel.Script = "";
                    configuredRuntimePanel = panel;
                }

                DrawRuntimeSprites(panel, ids, stored, simulationSecond);
            }
            catch (Exception error)
            {
                // Display faults must not abort flight or mining.
                configuredRuntimePanel = null;
                if (frame >= nextRuntimeErrorFrame)
                {
                    nextRuntimeErrorFrame = frame + 600;
                    Emma3Log.Warn("Runtime LCD update failed: " + error.GetBaseException().Message);
                }
            }
        }
        private static int RuntimeSlot(string label, int fallback)
        {
            return label.Length == 7 && label.StartsWith("Miner ", StringComparison.Ordinal)
                && label[6] >= 'A' && label[6] <= 'D' ? label[6] - 'A' : fallback;
        }

        private void DrawRuntimeSprites(IMyTextPanel panel, IMyProgrammableBlock[] ids, bool[] stored, double second)

        {

            IMyTextPanel reference = blocks.CarrierLcdMain ?? blocks.CarrierLcdReport;

            string font = reference == null ? "Debug" : reference.Font;

            float fontSize = reference == null ? 1.225f : reference.FontSize;

            float padding = reference == null ? 0 : reference.TextPadding;

            Color foreground = reference == null ? panel.FontColor : reference.FontColor;

            Color background = reference == null ? panel.BackgroundColor : reference.BackgroundColor;

            panel.Font = font;

            panel.FontSize = fontSize;

            panel.TextPadding = padding;

            panel.Alignment = TextAlignment.LEFT;

            panel.ScriptForegroundColor = foreground;

            panel.ScriptBackgroundColor = background;



            // Match MyTextPanelComponent.UpdateRenderTexture's native text sprite.

            Vector2 origin = (panel.TextureSize - panel.SurfaceSize) / 2;

            origin += panel.SurfaceSize * (padding / 100f);

            float frameScale = fontSize * Math.Min(panel.TextureSize.X, panel.TextureSize.Y) / 512f;

            float lineHeight = panel.MeasureStringInPixels(new StringBuilder("\n"), font, frameScale).Y / 2;

            float bodyHeight = 9 * lineHeight;

            float rowHeight = bodyHeight / 12;

            float bodyScale = frameScale * 9f / 12f;

            var labels = new string[12];

            var values = new string[12];

            float labelWidth = 0, valueWidth = 0;

            double total = 0;

            for (int i = 0; i < 12; i++)

            {

                int slot = Math.Max(0, i - 4) / 2;

                int role = i < 4 ? CarrierRuntimeRoles[i] : RuntimeReadout.MinerCommanderRow(slot) + i % 2;

                labels[i] = i == 0 ? "Commander" : i == 1 ? "Pilot" : i == 2 ? "Fleet" : i == 3 ? "LCD"

                    : "Miner " + (char)('A' + slot) + (i % 2 == 0 ? " Commander" : " Pilot");

                bool broken = LiveRuntimeId(ids[role]) != 0 && (!ids[role].IsFunctional || !ids[role].Enabled);

                double average;

                values[i] = runtimeReadout.SpriteValue(role, stored[role], broken, second, out average);

                total += average;

                labelWidth = Math.Max(labelWidth, panel.MeasureStringInPixels(new StringBuilder(labels[i]), font, 1).X);

                valueWidth = Math.Max(valueWidth, panel.MeasureStringInPixels(new StringBuilder(values[i]), font, 1).X);

            }

            float indent = panel.MeasureStringInPixels(new StringBuilder("   "), font, 1).X;

            float gap = panel.MeasureStringInPixels(new StringBuilder("   -  "), font, 1).X;

            float availableWidth = panel.SurfaceSize.X * (1 - 2 * padding / 100f);

            bodyScale = Math.Min(bodyScale, availableWidth / Math.Max(1, indent + labelWidth + gap + valueWidth + 8));

            float labelX = origin.X + indent * bodyScale;

            float valueX = labelX + (labelWidth + gap) * bodyScale;

            float dashX = valueX - panel.MeasureStringInPixels(new StringBuilder("-  "), font, bodyScale).X;

            float bodyLineHeight = panel.MeasureStringInPixels(new StringBuilder("\n"), font, bodyScale).Y / 2;

            string activity = "";

            if (reference != null)

            {

                string[] lines = reference.GetText().Replace("\r", "").Split('\n');

                if (lines.Length >= 14 && lines[11] == "—————————————————") activity = lines[13];

            }

            // One native-sized text sprite keeps both dividers and both footer lines

            // on precisely the same text grid as Main and Report.

            string frame = " " + blocks.Names.Carrier + " | Runtime\n—————————————————\n" + new string('\n', 9)

                + "—————————————————\n Total (reported) - "

                + total.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " ms\n" + activity;

            using (var draw = panel.DrawFrame())

            {

                draw.Add(RuntimeText(frame, origin.X, origin.Y, font, foreground, frameScale));

                for (int i = 0; i < 12; i++)

                {

                    float y = origin.Y + 2 * lineHeight + i * rowHeight + (rowHeight - bodyLineHeight) / 2;

                    draw.Add(RuntimeText(labels[i], labelX, y, font, foreground, bodyScale));

                    draw.Add(RuntimeText(values[i], valueX, y, font, foreground, bodyScale));

                    draw.Add(RuntimeText("-", dashX, y, font, foreground, bodyScale));

                }

            }

        }



        private static MySprite RuntimeText(string text, float x, float y, string font, Color color, float scale)

        {

            MySprite sprite = MySprite.CreateText(text, font, color, scale, TextAlignment.LEFT);

            sprite.Position = new Vector2(x, y);

            return sprite;

        }



        private static long LiveRuntimeId(IMyProgrammableBlock pb)
        {
            var block = pb as IMyTerminalBlock;
            return block == null || block.Closed || block.MarkedForClose ? 0 : pb.EntityId;
        }
    }
}
