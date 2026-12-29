using System;
using UnityEngine;

namespace SSAAirfield
{
    public enum AvdgsState
    {
        Standby = 0,
        Wait = 1,
        Capture = 2,
        Guidance = 3,
        Slow = 4,
        Stop = 5,
        Ok = 6,
        StopShortOk = 7,
        TooFar = 8
    }

    public struct AvdgsInput
    {
        public bool Valid;
        public string StandLabel;
        public string AircraftCode;
        public float StopDistanceM;   // >0 before STOP bar, 0 at STOP, <0 past STOP (overshoot)
        public float LateralErrorM;   // >0 aircraft right of centerline (steer LEFT), <0 left of centerline (steer RIGHT)
        public float ClosingSpeedMs;  // >0 approaching STOP bar, <0 backing out
        public float HeadingCos;      // cos(angle between vessel forward and bay inward direction), >0.45 valid nose-in
        public float CaptureRangeM;   // default 85 m
        public float ClosingBarM;     // default 30 m
        public float TimeSec;
        public float DtSec;
    }

    public struct AvdgsTelemetry
    {
        public bool Active;
        public string StandLabel;
        public string AircraftCode;
        public AvdgsState State;
        public float StopDistanceM;
        public float LateralErrorM;
        public float ClosingSpeedMs;
        public bool RedLampsOn;
    }

    /// <summary>
    /// Pure C# / UnityEngine A-VDGS state machine and 64x88 LED dot-matrix renderer.
    /// Zero per-frame heap allocations; shared by KSP runtime plugin and Unity offline preview/test harness.
    /// </summary>
    public sealed class AvdgsRenderer
    {
        public const int GridW = 64;
        public const int GridH = 88;
        public const int Cell = 4;
        public const int TexW = GridW * Cell; // 256
        public const int TexH = GridH * Cell; // 352

        // High-contrast LED colors
        static readonly Color32 ColBg      = new Color32(7, 8, 10, 255);
        static readonly Color32 ColOffLed  = new Color32(18, 20, 22, 255);
        static readonly Color32 ColAmber   = new Color32(255, 198, 22, 255);
        static readonly Color32 ColAmberLo = new Color32(120, 88, 12, 255);
        static readonly Color32 ColYellow  = new Color32(255, 226, 48, 255);
        static readonly Color32 ColRed     = new Color32(255, 36, 28, 255);
        static readonly Color32 ColRedLo   = new Color32(115, 18, 15, 255);
        static readonly Color32 ColGreen   = new Color32(42, 245, 92, 255);
        static readonly Color32 ColGreenLo = new Color32(20, 96, 42, 255);
        static readonly Color32 ColCyan    = new Color32(55, 210, 255, 255);

        readonly Color32[] grid = new Color32[GridW * GridH];
        readonly Color32[] pixels = new Color32[TexW * TexH];
        float standstillSec;
        AvdgsState lastState = AvdgsState.Standby;

        public Color32[] Pixels => pixels;
        public AvdgsState State => lastState;

        public AvdgsTelemetry Evaluate(in AvdgsInput inp)
        {
            var tel = new AvdgsTelemetry
            {
                StandLabel = string.IsNullOrEmpty(inp.StandLabel) ? "OPF" : inp.StandLabel,
                AircraftCode = string.IsNullOrEmpty(inp.AircraftCode) ? "ORBITER" : inp.AircraftCode,
                StopDistanceM = inp.StopDistanceM,
                LateralErrorM = inp.LateralErrorM,
                ClosingSpeedMs = inp.ClosingSpeedMs,
                State = AvdgsState.Standby,
                Active = false,
                RedLampsOn = false
            };

            float captureRange = inp.CaptureRangeM > 10f ? inp.CaptureRangeM : 85f;
            float closingBar = inp.ClosingBarM > 5f ? inp.ClosingBarM : 30f;

            // Exit / out-of-envelope -> Standby
            if (!inp.Valid || inp.HeadingCos < 0.35f || inp.StopDistanceM > captureRange || inp.StopDistanceM < -8.0f || Mathf.Abs(inp.LateralErrorM) > 16.0f)
            {
                standstillSec = 0f;
                lastState = AvdgsState.Standby;
                tel.State = lastState;
                return tel;
            }

            tel.Active = true;
            bool stopped = Mathf.Abs(inp.ClosingSpeedMs) < 0.12f;
            if (stopped) standstillSec += Mathf.Clamp(inp.DtSec, 0f, 0.5f);
            else standstillSec = 0f;

            // Large lateral error (> 6.5 m inside 35 m) -> WAIT (aircraft misaligned / hold!)
            if (Mathf.Abs(inp.LateralErrorM) > 6.5f && inp.StopDistanceM < 35f && inp.StopDistanceM > 1.0f)
            {
                lastState = AvdgsState.Wait;
                tel.State = lastState;
                return tel;
            }

            // Overshoot past stop bar (> 0.45 m past STOP)
            if (inp.StopDistanceM < -0.45f)
            {
                lastState = AvdgsState.TooFar;
                tel.State = lastState;
                tel.RedLampsOn = ((int)(inp.TimeSec * 4f) % 2) == 0;
                return tel;
            }

            // Within STOP window ([-0.45, +0.45] m)
            if (inp.StopDistanceM <= 0.45f)
            {
                if (standstillSec >= 1.5f)
                {
                    lastState = AvdgsState.Ok;
                    tel.State = lastState;
                    tel.RedLampsOn = false;
                }
                else
                {
                    lastState = AvdgsState.Stop;
                    tel.State = lastState;
                    tel.RedLampsOn = true;
                }
                return tel;
            }

            // Stopped short within [0.45, 3.5] m for >= 2.5 s -> STOP OK
            if (inp.StopDistanceM <= 3.5f && standstillSec >= 2.5f)
            {
                lastState = AvdgsState.StopShortOk;
                tel.State = lastState;
                tel.RedLampsOn = false;
                return tel;
            }

            // Approach speed envelope (speed ramp towards the stop)
            float maxSpd = inp.StopDistanceM > 20f ? 7.5f : (inp.StopDistanceM > 8f ? 5.0f : 2.8f);
            if (inp.ClosingSpeedMs > maxSpd)
            {
                lastState = AvdgsState.Slow;
                tel.State = lastState;
                tel.RedLampsOn = ((int)(inp.TimeSec * 3f) % 2) == 0;
                return tel;
            }

            // Far capture (closingBar .. captureRange) vs active close-in guidance (0.45 .. closingBar)
            lastState = inp.StopDistanceM > closingBar ? AvdgsState.Capture : AvdgsState.Guidance;
            tel.State = lastState;
            return tel;
        }

        public AvdgsTelemetry Render(in AvdgsInput inp)
        {
            var tel = Evaluate(in inp);
            RenderTelemetry(in tel, inp.ClosingBarM > 5f ? inp.ClosingBarM : 30f, inp.TimeSec);
            return tel;
        }

        public void RenderTelemetry(in AvdgsTelemetry tel, float closingBarM, float timeSec)
        {
            for (int i = 0; i < grid.Length; i++) grid[i] = ColOffLed;

            bool blinkFast = ((int)(timeSec * 4.0f) % 2) == 0;
            bool blinkMed  = ((int)(timeSec * 2.5f) % 2) == 0;
            int sweepPhase = ((int)(timeSec * 8.0f)) % 6;

            // Subtle outer frame border
            DrawFrame(tel.State == AvdgsState.Stop || tel.State == AvdgsState.TooFar ? ColRed
                : tel.State == AvdgsState.Ok || tel.State == AvdgsState.StopShortOk ? ColGreen
                : ColAmberLo);

            switch (tel.State)
            {
                case AvdgsState.Standby:
                    DrawCenteredText(tel.StandLabel, 7, ColAmber, 2);
                    DrawHLine(2, 61, 25, ColAmberLo);
                    DrawCenteredText("A-VDGS", 33, ColAmberLo, 1);
                    DrawCenteredText("READY", 45, ColGreen, 1);
                    // Gentle horizontal laser-scanner sweep bar
                    int sx = 10 + (int)(Mathf.PingPong(timeSec * 22f, 44f));
                    FillRect(sx - 4, 62, 9, 3, ColAmberLo);
                    FillRect(sx - 1, 62, 3, 3, ColAmber);
                    DrawCenteredText("SCAN", 73, ColAmberLo, 1);
                    break;

                case AvdgsState.Wait:
                    DrawCenteredText(tel.AircraftCode, 5, ColAmber, 1);
                    DrawHLine(2, 61, 15, ColAmberLo);
                    if (blinkMed) DrawCenteredText("WAIT", 33, ColRed, 2);
                    DrawCenteredText("ALIGN", 56, ColAmber, 1);
                    DrawCenteredText("CENTER", 68, ColAmber, 1);
                    break;

                case AvdgsState.Capture:
                    DrawCenteredText(tel.AircraftCode, 5, ColAmber, 1);
                    DrawCenteredText(FormatMeters(tel.StopDistanceM), 15, ColYellow, 1);
                    DrawHLine(2, 61, 25, ColAmberLo);
                    DrawAzimuthAndClosingBar(tel.LateralErrorM, 1.0f, true, blinkFast, sweepPhase);
                    break;

                case AvdgsState.Guidance:
                case AvdgsState.Slow:
                {
                    bool slow = tel.State == AvdgsState.Slow;
                    if (slow && blinkFast)
                        DrawCenteredText("SLOW", 5, ColRed, 1);
                    else
                        DrawCenteredText(tel.AircraftCode, 5, ColAmber, 1);

                    Color32 distCol = tel.StopDistanceM < 2.5f ? ColRed : ColYellow;
                    DrawCenteredText(FormatMeters(tel.StopDistanceM), 15, distCol, 1);
                    DrawHLine(2, 61, 25, slow ? ColRed : ColAmberLo);

                    float frac = Mathf.Clamp01(tel.StopDistanceM / Mathf.Max(1f, closingBarM));
                    DrawAzimuthAndClosingBar(tel.LateralErrorM, frac, false, blinkFast, sweepPhase);
                    break;
                }

                case AvdgsState.Stop:
                    FillRect(2, 2, 60, 12, ColRed);
                    DrawCenteredText("STOP", 4, ColBg, 1);
                    DrawCenteredText("STOP", 28, ColRed, 2);
                    // Thick horizontal red stop bar + glowing dual stop beacons
                    FillRect(6, 48, 52, 5, ColRed);
                    FillRect(8, 60, 12, 12, ColRed);
                    FillRect(44, 60, 12, 12, ColRed);
                    DrawCenteredText(FormatSignedMeters(tel.StopDistanceM), 76, ColYellow, 1);
                    break;

                case AvdgsState.Ok:
                case AvdgsState.StopShortOk:
                    DrawCenteredText(tel.AircraftCode, 5, ColGreen, 1);
                    DrawHLine(2, 61, 15, ColGreenLo);
                    DrawCenteredText(tel.State == AvdgsState.Ok ? "OK" : "STOP", 26, ColGreen, 2);
                    if (tel.State == AvdgsState.StopShortOk)
                        DrawCenteredText("OK", 45, ColGreen, 2);
                    else
                        DrawCheckmark(32, 56, ColGreen);
                    DrawCenteredText(FormatSignedMeters(tel.StopDistanceM), 74, ColAmber, 1);
                    break;

                case AvdgsState.TooFar:
                    if (blinkFast)
                    {
                        FillRect(2, 2, 60, 14, ColRed);
                        DrawCenteredText("TOO FAR", 5, ColBg, 1);
                    }
                    else
                    {
                        DrawCenteredText("TOO FAR", 5, ColRed, 1);
                    }
                    DrawHLine(2, 61, 18, ColRed);
                    DrawCenteredText("STOP", 28, ColRed, 2);
                    FillRect(6, 48, 52, 4, ColRed);
                    DrawCenteredText(FormatSignedMeters(tel.StopDistanceM), 58, ColYellow, 1);
                    DrawCenteredText("HOLD", 72, ColRed, 1);
                    break;
            }

            RasterizeToPixels();
        }

        void DrawAzimuthAndClosingBar(float latErrM, float distFrac, bool captureLeadIn, bool blinkFast, int sweepPhase)
        {
            // Top red STOP target bar (y = 29..31) + center target brackets
            FillRect(22, 29, 20, 3, ColRed);
            FillRect(20, 29, 2, 6, ColRedLo);
            FillRect(42, 29, 2, 6, ColRedLo);

            // Subtle dim vertical centerline reference dashes (x = 31..32, y = 33..82)
            for (int y = 34; y <= 82; y += 4)
            {
                SetLed(31, y, ColAmberLo);
                SetLed(32, y, ColAmberLo);
            }

            // Compute lateral bar offset (1 LED per 0.25 m, clamped to +/-10 LEDs)
            // Positive latErrM = aircraft right of centerline -> yellow position bar shifts RIGHT, red <<< arrows flash on LEFT!
            bool centered = Mathf.Abs(latErrM) <= 0.30f;
            int offset = centered ? 0 : Mathf.Clamp(Mathf.RoundToInt(latErrM / 0.28f), -10, 10);
            if (!centered && offset == 0) offset = latErrM > 0 ? 1 : -1;
            int barX = 31 + offset;

            // Closing rate vertical bar: shrinks from bottom (y=81) UPWARD toward STOP bar (y=33) as distFrac -> 0!
            int topY = 33;
            int maxRows = 48; // y = 33..80
            int litRows = Mathf.Clamp(Mathf.RoundToInt(distFrac * maxRows), 2, maxRows);
            Color32 barCol = centered ? ColGreen : ColYellow;

            for (int r = 0; r < litRows; r++)
            {
                int y = topY + r;
                // Segmented 3-on / 1-dim look for authentic closing-rate bar legibility
                Color32 c = (r % 4 == 3) ? (centered ? ColGreenLo : ColAmberLo) : barCol;
                SetLed(barX - 1, y, c);
                SetLed(barX, y, c);
                SetLed(barX + 1, y, c);
                SetLed(barX + 2, y, c);
            }

            // Aircraft nose diamond / T-pointer at the leading (top) edge of the bar
            FillRect(barX - 2, topY, 6, 2, centered ? ColGreen : ColAmber);

            // During capture lead-in (>30 m), animate upward guiding chevrons on flanks
            if (captureLeadIn && centered)
            {
                int cy = 74 - sweepPhase * 6;
                DrawUpChevron(11, cy, ColGreen);
                DrawUpChevron(52, cy, ColGreen);
            }

            // Flashing RED steering correction arrows (point in direction pilot must steer!)
            if (!centered && blinkFast)
            {
                if (latErrM > 0f)
                {
                    // Aircraft is RIGHT -> steer LEFT (red <<< on LEFT flank!)
                    DrawLeftArrow(6, 46, ColRed);
                    DrawLeftArrow(13, 46, ColRed);
                    DrawLeftArrow(6, 64, ColRed);
                    DrawLeftArrow(13, 64, ColRed);
                }
                else
                {
                    // Aircraft is LEFT -> steer RIGHT (red >>> on RIGHT flank!)
                    DrawRightArrow(50, 46, ColRed);
                    DrawRightArrow(57, 46, ColRed);
                    DrawRightArrow(50, 64, ColRed);
                    DrawRightArrow(57, 64, ColRed);
                }
            }
            else if (centered)
            {
                // Centered confirmation: crisp green inward ticks flanking top stop zone
                FillRect(12, 30, 5, 2, ColGreen);
                FillRect(47, 30, 5, 2, ColGreen);
            }
        }

        void DrawLeftArrow(int tipX, int cy, Color32 col)
        {
            for (int k = 0; k < 5; k++)
            {
                SetLed(tipX + k, cy - k, col);
                SetLed(tipX + k + 1, cy - k, col);
                SetLed(tipX + k, cy + k, col);
                SetLed(tipX + k + 1, cy + k, col);
            }
        }

        void DrawRightArrow(int tipX, int cy, Color32 col)
        {
            for (int k = 0; k < 5; k++)
            {
                SetLed(tipX - k, cy - k, col);
                SetLed(tipX - k - 1, cy - k, col);
                SetLed(tipX - k, cy + k, col);
                SetLed(tipX - k - 1, cy + k, col);
            }
        }

        void DrawUpChevron(int cx, int tipY, Color32 col)
        {
            for (int k = 0; k < 4; k++)
            {
                SetLed(cx - k, tipY + k, col);
                SetLed(cx + k, tipY + k, col);
                SetLed(cx - k, tipY + k + 1, col);
                SetLed(cx + k, tipY + k + 1, col);
            }
        }

        void DrawCheckmark(int cx, int cy, Color32 col)
        {
            for (int k = 0; k < 6; k++)
            {
                FillRect(cx - 8 + k, cy + k - 2, 2, 2, col);
            }
            for (int k = 0; k < 12; k++)
            {
                FillRect(cx - 3 + k, cy + 3 - k, 2, 2, col);
            }
        }

        void DrawFrame(Color32 col)
        {
            for (int x = 0; x < GridW; x++) { SetLed(x, 0, col); SetLed(x, GridH - 1, col); }
            for (int y = 0; y < GridH; y++) { SetLed(0, y, col); SetLed(GridW - 1, y, col); }
        }

        void DrawHLine(int x0, int x1, int y, Color32 col)
        {
            for (int x = x0; x <= x1; x++) SetLed(x, y, col);
        }

        void FillRect(int x0, int y0, int w, int h, Color32 col)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    SetLed(x, y, col);
        }

        void SetLed(int x, int y, Color32 col)
        {
            if ((uint)x < GridW && (uint)y < GridH)
                grid[y * GridW + x] = col;
        }

        void RasterizeToPixels()
        {
            for (int gy = 0; gy < GridH; gy++)
            {
                int basePy = (GridH - 1 - gy) * Cell;
                int rowOff = gy * GridW;
                for (int gx = 0; gx < GridW; gx++)
                {
                    Color32 c = grid[rowOff + gx];
                    // Subtle soft halo on corner pixels of glowing LEDs, crisp dark gap on outer bezel
                    Color32 halo = new Color32((byte)(c.r * 5 / 9), (byte)(c.g * 5 / 9), (byte)(c.b * 5 / 9), 255);
                    int basePx = gx * Cell;
                    for (int dy = 0; dy < Cell; dy++)
                    {
                        int pRow = (basePy + dy) * TexW + basePx;
                        for (int dx = 0; dx < Cell; dx++)
                        {
                            if (dx == 0 || dy == 0)
                                pixels[pRow + dx] = ColBg;
                            else if ((dx == 1 && dy == 1) || (dx == 3 && dy == 1) || (dx == 1 && dy == 3) || (dx == 3 && dy == 3))
                                pixels[pRow + dx] = halo;
                            else
                                pixels[pRow + dx] = c;
                        }
                    }
                }
            }
        }

        static string FormatMeters(float d)
        {
            if (d >= 10f) return Mathf.RoundToInt(d).ToString() + "M";
            return d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "M";
        }

        static string FormatSignedMeters(float d)
        {
            if (Mathf.Abs(d) < 0.05f) return "0.0M";
            string sign = d > 0f ? "-" : "+"; // - = short of stop, + = past stop
            return sign + Mathf.Abs(d).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "M";
        }

        void DrawCenteredText(string text, int yTop, Color32 col, int scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            text = text.ToUpperInvariant();
            int charW = 5 * scale;
            int gap = 1 * scale;
            int totalW = text.Length * (charW + gap) - gap;
            int x0 = (GridW - totalW) / 2;
            for (int i = 0; i < text.Length; i++)
            {
                DrawGlyph(text[i], x0 + i * (charW + gap), yTop, col, scale);
            }
        }

        void DrawGlyph(char ch, int x0, int y0, Color32 col, int scale)
        {
            byte[] rows = Glyph(ch);
            for (int r = 0; r < 7; r++)
            {
                byte bits = rows[r];
                for (int c = 0; c < 5; c++)
                {
                    if ((bits & (1 << (4 - c))) != 0)
                        FillRect(x0 + c * scale, y0 + r * scale, scale, scale, col);
                }
            }
        }

        static readonly byte[] BlankGlyph = { 0, 0, 0, 0, 0, 0, 0 };
        static readonly System.Collections.Generic.Dictionary<char, byte[]> FontMap =
            new System.Collections.Generic.Dictionary<char, byte[]>
            {
                ['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E },
                ['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
                ['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F },
                ['3'] = new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E },
                ['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 },
                ['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
                ['6'] = new byte[] { 0x0E, 0x10, 0x1E, 0x11, 0x11, 0x11, 0x0E },
                ['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
                ['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E },
                ['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C },
                ['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
                ['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
                ['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E },
                ['D'] = new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C },
                ['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F },
                ['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
                ['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F },
                ['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
                ['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E },
                ['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C },
                ['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 },
                ['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
                ['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 },
                ['N'] = new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 },
                ['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
                ['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
                ['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D },
                ['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
                ['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E },
                ['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
                ['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
                ['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
                ['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 },
                ['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
                ['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 },
                ['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
                ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
                ['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 },
                ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C },
                ['/'] = new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 },
            };

        static byte[] Glyph(char ch)
        {
            return FontMap.TryGetValue(ch, out var rows) ? rows : BlankGlyph;
        }
    }
}
