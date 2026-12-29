using System;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;
using static SSAAvionics.SSADisplayStyle;
using Device = SSAAvionics.SSAMissionDevice;

namespace SSAAvionics
{
    internal sealed class SSAMissionRenderer
    {
        private static readonly Color Ocean = Rgb(14, 38, 58), Grid = Rgb(35, 75, 99), Air = Rgb(57, 158, 208),
            Fill = Rgb(34, 153, 86), Heat = Rgb(210, 147, 28), Off = Rgb(75, 85, 99);
        private static readonly string[] Modes = { "STABILITY", "PROGRADE", "RETROGRADE", "NORMAL", "ANTI NORMAL",
            "RADIAL IN", "RADIAL OUT", "TARGET", "ANTI TARGET", "MANEUVER" };
        private static readonly string[] OrbKeys = { "PRO", "RET", "NML", "NODE", "SAS", "CLR NODE" };
        private static readonly string[] DockKeys = { "CAM", "CTRL", "PORT", "BAY", "PREC", "LIGHTS" };
        private static readonly string[] SysKeys = { "BAY", "RAD", "SOLAR", "ANT", "F/CELL", "TEST" };

        private static bool Valid(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static void Heading(SSAGlCanvas c, string page, string detail, string state, Color color)
        {
            c.Text(18, 28, page, 32, White);
            c.Text(640, 28, detail, 27, Cyan, 0, 470);
            c.Text(1260, 28, state, 26, color, 1, 355);
            c.Line(16, 56, 1264, 56, Separator);
        }

        private static void Keys(SSAGlCanvas c, string[] labels, int active, int disabled = 0)
        {
            KeyStrip(c);
            for (int i = 0; i < 6; ++i)
            {
                float x = (i + .5f) * Width / 6;
                bool on = (active & (1 << i)) != 0;
                if (on) c.Line(x - 55, 760, x + 55, 760, Green, 4);
                c.Text(x, 780, labels[i], 22, (disabled & (1 << i)) != 0 ? Dim : on ? Green : Key, 0);
            }
        }

        private static void Value(SSAGlCanvas c, float x, float y, double value, int size, Color color, int decimals = 0,
            string suffix = null, bool sign = false, int anchor = 1)
        {
            if (!Valid(value)) c.Text(x, y, "---", size, Grey, anchor);
            else if (Math.Abs(value) >= 1e9) c.Number(x, y, value / 1e9, size, color, anchor, 1, suffix: "G" + suffix, sign: sign);
            else if (Math.Abs(value) >= 1e6) c.Number(x, y, value / 1e6, size, color, anchor, 1, suffix: "M" + suffix, sign: sign);
            else c.Number(x, y, value, size, color, anchor, Math.Abs(value) >= 10000 ? 0 : decimals, suffix: suffix, sign: sign);
        }

        private static void Timer(SSAGlCanvas c, float x, float y, double seconds, Color color, int size = 26)
        {
            if (!Valid(seconds)) c.Text(x, y, "---", size, Grey, 1);
            else if (Math.Abs(seconds) >= 360000) Value(c, x, y, seconds / 3600, size, color, 1, " H");
            else c.Duration(x, y, seconds, size, color, hours: Math.Abs(seconds) >= 3600);
        }

        private static void Bar(SSAGlCanvas c, float left, float right, float y, double fraction, Color color)
        {
            c.Rect(left, y - 8, right, y + 8, Tape);
            if (!Valid(fraction)) { c.Line(left, y + 8, right, y - 8, Dim, 2); return; }
            if (fraction > 0) c.Rect(left, y - 8, Mathf.Lerp(left, right, (float)fraction), y + 8, color);
            for (int i = 1; i < 4; i++)
            {
                float x = left + (right - left) * i / 4;
                c.Line(x, y - 8, x, y + 8, Background, 2);
            }
        }

        private static void Diamond(SSAGlCanvas c, Vector2 p, float r, Color col, float width = 3)
        {
            Vector2 u = P(0, r), v = P(r, 0);
            c.Line(p - u, p + v, col, width); c.Line(p + v, p + u, col, width);
            c.Line(p + u, p - v, col, width); c.Line(p - v, p - u, col, width);
        }

        // ORB ------------------------------------------------------------------------------------------
        internal void Orb(SSAGlCanvas c, in SSAMissionOrbit m)
        {
            Heading(c, "ORB   /   MANEUVER", m.Body, m.Situation, m.Flying ? Green : White);
            c.Line(346, 75, 346, 532, Separator, 2);
            c.Line(881, 75, 881, 729, Separator, 2);
            c.Line(16, 548, 1264, 548, Separator);

            c.Text(18, 89, "CURRENT ORBIT", 24, Cyan);
            c.Text(326, 89, "KM", 21, Grey, 1);
            c.Text(18, 139, "AP", 27, Cyan);
            if (m.Eccentricity >= 1) c.Text(326, 139, "ESCAPE", 30, White, 1);
            else Value(c, 326, 139, m.Ap, 36, White, 1);
            c.Text(18, 178, "TIME TO AP", 20, Grey);
            Timer(c, 326, 178, m.ToAp, White, 24);
            c.Text(18, 227, "PE", 27, Cyan);
            Value(c, 326, 227, m.Pe, 36, m.Pe < m.AtmKm ? Amber : White, 1);
            c.Text(18, 266, "TIME TO PE", 20, Grey);
            Timer(c, 326, 266, m.ToPe, White, 24);
            c.Line(18, 294, 326, 294, Separator, 2);
            c.Text(18, 329, "ALT", 22, Cyan);
            Value(c, 326, 329, m.AltKm, 28, White, 1, " KM");
            c.Text(18, 372, "VEL", 22, Cyan);
            Value(c, 326, 372, m.Speed, 28, White, 1, " M/S");
            c.Text(18, 415, "INC", 22, Cyan);
            Value(c, 326, 415, m.Inclination, 28, White, 2, "°");
            c.Text(18, 458, "ECC", 22, Cyan);
            if (Valid(m.Eccentricity)) c.Text(326, 458, m.Eccentricity.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture), 28, White, 1);
            else c.Text(326, 458, "---", 26, Grey, 1);
            c.Text(18, 501, "PERIOD", 22, Cyan);
            Timer(c, 326, 501, m.Period, White);

            Plot(c, in m);
            c.Text(902, 89, "NODE", 24, Cyan);
            if (m.Node)
            {
                c.Number(982, 89, m.NodeCount, 22, Grey, -1, prefix: "1 / ");
                c.Text(1260, 89, "M/S", 21, Grey, 1);
                c.Text(902, 140, "ΔV LEFT", 23, Magenta);
                Value(c, 1260, 140, m.Dv, 39, Magenta, 1);
                c.Text(902, 186, "NODE IN", 22, Cyan);
                Timer(c, 1260, 186, m.NodeIn, White, 29);
                c.Text(902, 230, "BURN EST", 22, Cyan);
                Timer(c, 1260, 230, m.Burn, White);
                double start = m.NodeIn - m.Burn * .5;
                Color cue = start < 0 ? Amber : start < 10 ? Green : Magenta;
                c.Box(901, 262, 1261, 323, Valid(start) ? cue : Separator, width: 2);
                c.Text(916, 292, start < 0 ? "IGN +" : "IGN IN", 24, Valid(start) ? cue : Grey);
                Timer(c, 1246, 292, Math.Abs(start), cue, 32);
                BurnAxis(c, 365, "PROGRADE", m.Prograde);
                BurnAxis(c, 404, "NORMAL", m.Normal);
                BurnAxis(c, 443, "RADIAL", m.Radial);
            }
            else
            {
                c.Text(1260, 89, "NONE", 23, Grey, 1);
                c.Text(1080, 223, "NO MANEUVER", 26, Grey, 0);
                c.Text(1080, 270, "SAS", 23, Cyan, 0);
                c.Text(1080, 311, Mode(in m), 29, m.Sas ? Green : Grey, 0);
            }
            c.Line(902, 472, 1260, 472, Separator, 2);
            c.Text(902, 508, "ΔV AVAIL", 22, Cyan);
            Value(c, 1260, 508, m.Available, 28, m.Node && m.Available < m.Dv ? Amber : White, 0, " M/S");

            c.Text(18, 579, "TARGET", 22, Cyan);
            c.Text(430, 579, m.Target ?? "NONE", 23, m.Target == null ? Grey : White, 1, 295);
            c.Text(18, 621, "RANGE", 21, Grey);
            bool close = m.Distance < 10000;
            Value(c, 430, 621, close ? m.Distance : m.Distance / 1000, 25, White, 1, close ? " M" : " KM");
            c.Text(18, 663, "REL SPD", 21, Grey);
            Value(c, 430, 663, m.RelativeSpeed, 25, White, 1, " M/S");
            c.Text(18, 705, "CLOSURE", 21, Grey);
            Value(c, 430, 705, m.Closing, 25, White, 1, " M/S", true);
            c.Line(451, 567, 451, 729, Separator, 2);
            c.Text(472, 579, "IMPACT", 22, Cyan);
            c.Text(860, 579, m.Impact ? "PREDICTED" : m.Trajectories ? "NO FIX" : "NO DATA", 22, m.Impact ? Amber : Grey, 1);
            c.Text(472, 621, "LAT", 21, Grey);
            Value(c, 860, 621, m.Impact ? Math.Abs(m.Lat) : double.NaN, 25, White, 2, m.Lat < 0 ? "° S" : "° N");
            c.Text(472, 663, "LON", 21, Grey);
            Value(c, 860, 663, m.Impact ? Math.Abs(m.Lon) : double.NaN, 25, White, 2, m.Lon < 0 ? "° W" : "° E");
            c.Text(472, 705, "TIME TO", 21, Grey);
            Timer(c, 860, 705, m.Impact ? m.ToImpact : double.NaN, Amber);
            c.Text(902, 579, "POST BURN", 22, Cyan);
            c.Text(1260, 579, m.NextBody ?? "---", 22, Magenta, 1, 190);
            c.Text(902, 621, "AP", 21, Grey);
            if (m.NextBody != null && !Valid(m.NewAp)) c.Text(1260, 621, "ESCAPE", 23, Magenta, 1);
            else Value(c, 1260, 621, m.NewAp, 25, Magenta, 1, " KM");
            c.Text(902, 663, "PE", 21, Grey);
            Value(c, 1260, 663, m.NewPe, 25, Magenta, 1, " KM");
            c.Text(902, 705, "SAS", 21, Cyan);
            c.Text(1260, 705, Mode(in m), 25, m.Sas ? Green : Grey, 1);
            int bit = m.SasMode == 9 ? 8 : m.SasMode >= 1 && m.SasMode <= 3 ? 1 << (m.SasMode - 1) : 0;
            Keys(c, OrbKeys, m.Sas ? 16 | bit : 0, m.Node ? 0 : 40);
        }

        private static string Mode(in SSAMissionOrbit m) => !m.Sas ? "OFF" :
            (uint)m.SasMode < Modes.Length ? Modes[m.SasMode] : "ON";

        private static void BurnAxis(SSAGlCanvas c, int y, string name, double dv)
        {
            c.Text(902, y, name, 22, Grey);
            Value(c, 1260, y, dv, 26, White, 1, sign: true);
        }

        private static void Trace(SSAGlCanvas c, Vector2 center, float scale, SSAMissionConic orbit, bool planned)
        {
            if (!orbit.Valid) return;
            bool pen = false;
            Vector2 previous = center;
            for (int i = 0; i <= 192; ++i)
            {
                double a = orbit.Anomaly + i * (Math.PI / 96);
                double km = orbit.Radius(a);
                if (!(km > 0 && km * scale < 480 && (orbit.LimitKm <= 0 || km <= orbit.LimitKm))) { pen = false; continue; }
                Vector2 point = center + orbit.Position(a) * scale;
                if (pen && (!planned || (i & 3) < 2)) c.Line(previous, point, planned ? Magenta : White, planned ? 3.5f : 2.5f);
                previous = point;
                pen = true;
            }
        }

        private static void Plot(SSAGlCanvas c, in SSAMissionOrbit m)
        {
            Vector2 center = P(614, 295);
            double extent = Math.Max(m.RadiusKm + m.AtmKm, m.RadiusKm + m.AltKm);
            if (Valid(m.Ap)) extent = Math.Max(extent, m.RadiusKm + m.Ap);
            if (m.Planned.Valid && Valid(m.NewAp)) extent = Math.Max(extent, Math.Min(extent * 1.8, m.RadiusKm + m.NewAp));
            if (extent <= 0 || !Valid(extent)) return;
            float scale = (float)(191 / extent), radius = (float)m.RadiusKm * scale;
            c.Clip(349, 64, 878, 540);
            if (m.AtmKm > 0) c.Circle(center, radius + (float)m.AtmKm * scale, Air, 2);
            if (radius > 2)
            {
                c.Sector(center, radius, 0, 360, Ocean, 80);
                for (int i = -2; i <= 2; i++)
                {
                    float f = i * .35f, w = radius * Mathf.Sqrt(1 - f * f);
                    c.Line(center + P(-w, f * radius), center + P(w, f * radius), Grid, 1.5f);
                    var last = center - P(0, radius);
                    for (int j = 1; j <= 32; j++)
                    {
                        float a = j * Mathf.PI / 32;
                        var next = center + P(f * radius * Mathf.Sin(a), -radius * Mathf.Cos(a));
                        c.Line(last, next, Grid, 1.5f);
                        last = next;
                    }
                }
            }
            c.Circle(center, Mathf.Max(3, radius), Air, 2);
            if (!m.Orbit.Valid)
                c.Text(center.x, center.y, m.Flying ? "NO SOLUTION" : "ON SURFACE", 24, White, 0);
            else
            {
                Trace(c, center, scale, m.Orbit, false);
                Trace(c, center, scale, m.Planned, true);
                Vector2 ship = center + m.Orbit.Position(m.Orbit.Anomaly) * scale;
                if (m.Eccentricity < 1) Apsis(c, center, m.Orbit.Position(Math.PI) * scale, "AP", Cyan);
                Apsis(c, center, m.Orbit.Position(0) * scale, "PE", m.Pe < m.AtmKm ? Amber : Cyan);
                if (m.NodeKm.HasValue) Diamond(c, center + m.NodeKm.Value * scale, 13, Magenta, 4);
                c.Triangle(ship + P(12, 0), ship + P(-10, -9), ship + P(-10, 9), Green);
                if (radius > 50) c.Text(center.x, center.y, m.Body, 23, White, 0, 1.65f * radius);
            }
            c.ResetClip();
        }

        private static void Apsis(SSAGlCanvas c, Vector2 center, Vector2 offset, string name, Color col)
        {
            if (offset.magnitude > 208) return;
            Vector2 point = center + offset;
            c.Sector(point, 5, 0, 360, col, 16);
            Vector2 text = point + offset.normalized * 34;
            if (Mathf.Abs(offset.x) < 18) text.x += 25;
            c.Text(text.x, text.y, name, 20, col, 0);
        }

        // DOCK -----------------------------------------------------------------------------------------
        internal void Dock(SSAGlCanvas c, in SSAMissionDock m)
        {
            // The target was cleared to transparent by SSAMissionDisplay. Leave the native MAS camera square open.
            c.Rect(0, 0, 1280, 60, Background); c.Rect(0, 60, 320, 700, Background);
            c.Rect(960, 60, 1280, 700, Background); c.Rect(0, 700, 1280, 800, Background);
            Heading(c, "DOCK   /   RCS", !m.Power ? "CAM POWER OFF" : m.Camera ?? "NO CAMERA",
                !m.Overlay ? "DPAI OFF" : !m.HasPort ? "NO REF PORT" : !m.HasTarget ? "NO TARGET" :
                !m.TargetPort ? "SELECT PORT" : m.Z < 0 ? "TARGET AFT" : "PORT TRACK",
                m.Overlay && m.TargetPort && m.Z > 0 ? Green : Amber);
            c.Box(319, 59, 961, 701, Separator, width: 2);
            if (m.Overlay)
            {
                Sight(c, in m);
                c.Text(20, 98, "POSITION", 24, Cyan);
                c.Text(297, 98, "M", 22, Grey, 1);
                Readout(c, 20, 297, 153, "Z", m.Z, m.HasTarget, White, 34);
                Readout(c, 20, 297, 207, "X", m.X, m.HasTarget, Cyan);
                Readout(c, 20, 297, 257, "Y", m.Y, m.HasTarget, Cyan);
                c.Line(20, 296, 297, 296, Separator);
                c.Text(20, 331, "REL VELOCITY", 23, Cyan);
                c.Text(297, 331, "M/S", 21, Grey, 1);
                Readout(c, 20, 297, 385, "VZ", m.Vz, m.HasTarget, White, 34);
                Readout(c, 20, 297, 439, "VX", m.Vx, m.HasTarget, Green);
                Readout(c, 20, 297, 489, "VY", m.Vy, m.HasTarget, Green);
                c.Line(20, 526, 297, 526, Separator);
                c.Text(20, 561, "TIME TO PLANE", 21, Cyan);
                Timer(c, 297, 608, m.HasTarget && m.Z > 0 && m.Vz < -.001 ? -m.Z / m.Vz : double.NaN, White, 33);
                c.Text(20, 666, m.HasTarget ? m.Vz < -.001 ? "Z DECREASING" : m.Vz > .001 ? "Z INCREASING" : "Z STEADY" : "NO RANGE", 22, Grey);
                c.Text(982, 98, "PORT ERROR", 24, Cyan);
                c.Text(1260, 98, "DEG", 21, Grey, 1);
                Readout(c, 982, 1260, 153, "PIT", m.Pitch, m.TargetPort, Amber);
                Readout(c, 982, 1260, 207, "YAW", m.Yaw, m.TargetPort, Amber);
                Readout(c, 982, 1260, 257, "ROLL", m.Roll, m.TargetPort, Amber);
                c.Line(982, 296, 1260, 296, Separator);
                c.Text(982, 331, "CONTROL", 23, Cyan);
                Toggle(c, 982, 1260, 381, "RCS", m.Rcs);
                Toggle(c, 982, 1260, 426, "PRECISION", m.Precision);
                Toggle(c, 982, 1260, 471, "LIGHTS", m.Lights);
                Toggle(c, 982, 1260, 516, "BAY", m.Bay, "OPEN", "SHUT");
                c.Line(982, 551, 1260, 551, Separator);
                c.Text(982, 588, "CAM", 22, Cyan);
                if (m.CameraCount > 0) c.Text(1260, 588, $"{m.Index + 1} / {m.CameraCount}", 24, White, 1);
                else c.Text(1260, 588, "---", 23, Grey, 1);
                c.Text(982, 631, "VESSEL", 21, Cyan);
                c.Text(982, 671, m.Ship ?? "---", 24, White, -1, 278);
            }
            else if (!m.Power || m.CameraCount == 0)
                c.Text(640, 380, m.Power ? "NO CAMERA" : "CAM POWER OFF", 30, Grey, 0);

            c.Text(20, 727, m.Control ? "CTRL" : "REF", 20, m.Control ? Green : Cyan);
            c.Text(94, 727, m.Reference, 22, m.HasPort ? White : Grey, -1, 490);
            c.Text(652, 727, "TGT", 20, Cyan);
            c.Text(712, 727, m.Target, 22, m.HasTarget ? White : Grey, -1, 548);
            Keys(c, DockKeys, (m.Power && m.CameraCount > 0 ? 1 : 0) | (m.Control ? 2 : 0) | (m.TargetPort ? 4 : 0) |
                (m.Bay ? 8 : 0) | (m.Precision ? 16 : 0) | (m.Lights ? 32 : 0));
        }

        private static void Readout(SSAGlCanvas c, int x, int right, int y, string name, double v, bool show, Color color, int size = 31)
        {
            c.Text(x, y, name, 23, Grey);
            if (show) Value(c, right, y, v, Math.Abs(v) >= 10000 ? 25 : size, color, 2, sign: true);
            else c.Text(right, y, "---", 28, Grey, 1);
        }

        private static void Toggle(SSAGlCanvas c, int x, int right, int y, string name, bool on, string yes = "ON", string no = "OFF")
        {
            c.Text(x, y, name, 22, Grey);
            c.Text(right, y, on ? yes : no, 23, on ? Green : White, 1);
        }

        private static Vector2 Offset(Vector2 xy, float limit)
        {
            float norm = xy.magnitude;
            return norm > limit ? xy * (limit / norm) : xy;
        }

        private static void Sight(SSAGlCanvas c, in SSAMissionDock m)
        {
            var p = P(640, 380);
            // Black outlines keep the cues legible on a sunlit camera image.
            for (int pass = 0; pass < 2; ++pass)
            {
                bool outline = pass == 0;
                float w = outline ? 5 : 2;
                Color col = outline ? Black : Green;
                c.Circle(p, 209, col, w);
                c.Circle(p, 55, col, w);
                for (int k = 0; k < 4; ++k)
                {
                    var u = Polar(Vector2.zero, 1, 90 * k);
                    var v = P(-u.y, u.x);
                    c.Line(p + u * 16, p + u * 277, col, w);
                    for (int j = 1; j <= 5; ++j)
                    {
                        Vector2 mark = p + u * (40 * j);
                        c.Line(mark - v * 7, mark + v * 7, col, w);
                    }
                }
                for (int k = 0; k < 36; ++k)
                    c.Line(Polar(p, 243, k * 10), Polar(p, k % 3 == 0 ? 264 : 252, k * 10), col, w);
                if (m.TargetPort && Valid(m.Yaw) && Valid(m.Pitch) && Valid(m.Roll))
                {
                    Vector2 axis = p + Offset(P((float)m.Yaw, (float)-m.Pitch) * 8, 232);
                    Color a = outline ? Black : Amber;
                    c.Circle(axis, 31, a, w + 2);
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = (float)m.Roll - 90 + i * 120;
                        c.Line(Polar(axis, 31, ang), Polar(axis, i == 0 ? 51 : 41, ang), a, w + 2);
                    }
                    float roll = (float)m.Roll - 90;
                    c.Triangle(Polar(p, 244, roll), Polar(p, 220, roll - 3), Polar(p, 220, roll + 3), a);
                }
                if (m.HasTarget && Valid(m.X) && Valid(m.Y))
                {
                    Vector2 pos = P((float)m.X, (float)-m.Y) * 20;
                    Vector2 spot = p + Offset(pos, 251);
                    Vector2 lead = p + Offset(pos + P((float)m.Vx, (float)-m.Vy) * 100, 251);
                    c.Line(spot, lead, col, w + 1);
                    if ((lead - spot).sqrMagnitude > 225) c.Circle(lead, 6, col, w + 1);
                    Diamond(c, spot, 13, outline ? Black : Cyan, w + 2);
                }
            }
            c.Rect(331, 69, 507, 103, Background); c.Text(342, 86, "POS   2 M/DIV", 20, Cyan);
            c.Rect(766, 69, 949, 103, Background); c.Text(938, 86, "AXIS   5°/DIV", 20, Amber, 1);
            if (m.HasTarget)
            {
                c.Rect(331, 656, 495, 690, Background); c.Text(343, 673, "LEAD   5 S", 20, Green);
                bool beyond = m.X * m.X + m.Y * m.Y > 157.5 || m.TargetPort && m.Pitch * m.Pitch + m.Yaw * m.Yaw > 841;
                if (beyond) { c.Rect(783, 656, 949, 690, Background); c.Text(938, 673, "OFF SCALE", 20, Amber, 1); }
            }
        }

        // SYS ------------------------------------------------------------------------------------------
        private static Color StateColor(Device state) => state == Device.On ? Green : state == Device.Fault ? Amber :
            state == Device.Off ? White : Dim;

        private static string StateName(Device state, string on = "ON", string off = "OFF") =>
            state == Device.On ? on : state == Device.Off ? off : state == Device.Fault ? "FAULT" :
            state == Device.Unknown ? "---" : "N/A";

        private static void DeviceRow(SSAGlCanvas c, int x, int right, int y, string label, Device state,
            string on = "ON", string off = "OFF")
        {
            c.Text(x, y, label, 22, Grey);
            c.Text(right, y, StateName(state, on, off), 23, StateColor(state), 1);
        }

        private static void Source(SSAGlCanvas c, int x, string label, Device d, string on = "ON", string off = "OFF")
        {
            Color col = StateColor(d);
            c.Box(x - 65, 121, x + 65, 195, d == Device.Off ? Dim : col, 5, 2);
            c.Text(x, 142, label, 20, Cyan, 0);
            c.Text(x, 173, StateName(d, on, off), 22, col, 0);
            Color feed = d == Device.On || d == Device.Fault ? col : Off;
            c.Line(x, 195, x, 208, feed);
            c.Line(x, 208, d == Device.On ? x : x + 11, 223, feed);
            c.Line(x, 223, x, 238, feed);
        }

        private static void Engine(SSAGlCanvas c, int x, int y, SSAEngineIndication[] group, int slot)
        {
            if (group == null || slot >= group.Length || group[slot].Count < 1)
            { c.Text(x, y, "---", 22, Dim, 0); return; }
            var e = group[slot];
            Color col = e.Fail ? Amber : e.Active ? Green : Grey;
            c.Box(x - 51, y - 17, x + 51, y + 17, col, width: 2);
            if (e.Fail || !e.Active) c.Text(x, y, e.Fail ? "FAIL" : "OFF", 21, col, 0);
            else c.Number(x, y, e.Thrust, 22, col, 0, suffix: "%");
        }

        private static void HeatBar(SSAGlCanvas c, float y, string name, double pct)
        {
            Color color = pct >= 100 ? Red : pct >= 85 ? Amber : White;
            c.Text(664, y, name, 22, Grey);
            Bar(c, 759, 945, y, pct / 100, color == White ? Fill : color);
            c.Line(917, y - 13, 917, y + 13, Amber, 2);
            Value(c, 1044, y, pct, 25, color, suffix: "%");
        }

        internal void Sys(SSAGlCanvas c, in SSAMissionSystems m, SSAMissionLife life)
        {
            var e = m.Eicas;
            Heading(c, "SYS   /   SYNOPTIC", m.Vessel, m.Test ? "LAMP TEST" : m.Bus ? "BUS POWERED" : "BUS OFF",
                m.Test || !m.Bus ? Amber : Green);
            c.Line(640, 73, 640, 725, Separator);
            c.Line(16, 353, 1264, 353, Separator);
            c.Line(16, 559, 1264, 559, Separator);

            c.Text(20, 89, "ELECTRICAL", 24, Cyan);
            Value(c, 616, 89, m.Capacity > 0 ? e.ElectricRate : double.NaN, 27,
                e.ElectricRateCaution ? Amber : e.ElectricRate < -.05 ? White : Green, 2, " EC/S", true);
            Source(c, 91, "ARRAY", m.Solar, "EXT", "STOW");
            Source(c, 244, "F/CELL", m.Cells);
            Source(c, 397, "APU", m.Apu);
            Source(c, 550, "BATT", m.Battery, "CONN", "ISOL");
            c.Line(28, 238, 612, 238, m.Bus ? Green : Amber, 5);
            c.Text(22, 275, "CHARGE", 22, Grey);
            Bar(c, 147, 489, 275, e.Electric / 100, e.Electric < 12 ? Red : e.Electric < 20 ? Heat : Fill);
            Value(c, 616, 275, e.Electric, 28, e.Electric < 12 ? Red : e.Electric < 20 ? Amber : White, 1, "%");
            c.Text(22, 319, "EC", 21, Grey);
            Value(c, 302, 319, m.Capacity > 0 ? m.Ec : double.NaN, 25, White, 1);
            c.Text(321, 319, "/", 23, Grey, 0);
            Value(c, 616, 319, m.Capacity > 0 ? m.Capacity : double.NaN, 25, White, 1);

            c.Text(662, 89, "PROPULSION", 24, Cyan);
            c.Text(1014, 89, "TWR", 21, Grey);
            Value(c, 1258, 89, e.Twr, 27, White, 2);
            c.Text(664, 133, "GROUP", 20, Grey);
            c.Text(664, 178, "ENG", 22, Grey);
            c.Text(664, 226, "RKT", 22, Grey);
            for (int k = 0; k < 3; k++)
            {
                int x = 840 + k * 170;
                c.Number(x, 133, k + 1, 21, White, 0);
                Engine(c, x, 178, e.Engines, k);
                Engine(c, x, 226, e.Rockets, k);
            }
            c.Text(664, 275, "FUEL", 22, Grey);
            Value(c, 944, 275, e.FuelCount > 0 ? e.FuelTotal : double.NaN, 26, White, 2, " T");
            c.Text(976, 275, "ΔV", 22, Grey);
            Value(c, 1258, 275, m.Dv, 26, White, 0, " M/S");
            c.Text(664, 319, "THRUST", 21, Grey);
            Value(c, 944, 319, m.Thrust, 25, White, 1, "%");
            DeviceRow(c, 976, 1258, 319, "GIMBAL", m.Gimbal, "FREE", "LOCK");

            c.Text(20, 388, "COMM", 24, Cyan);
            c.Text(616, 388, !m.Comm ? "COMMNET OFFLINE" : !m.Connected ? "NO LINK" : m.Home ? "HOME LINK" : "CONNECTED",
                24, !m.Comm ? Grey : m.Connected ? Green : Amber, 1);
            c.Text(20, 435, "SIGNAL", 22, Grey);
            Bar(c, 148, 489, 435, m.Signal / 100, m.Connected ? Fill : Heat);
            Value(c, 616, 435, m.Signal, 27, White, 0, "%");
            DeviceRow(c, 20, 304, 482, "ANT", m.Antenna, "EXT", "STOW");
            DeviceRow(c, 340, 616, 482, "TX", m.Tx, "BUSY", "IDLE");
            Toggle(c, 20, 304, 526, "SAS", m.Sas);
            Toggle(c, 340, 616, 526, "AA", m.Bridge, "ONLINE", "FALLBACK");

            c.Text(664, 388, "THERMAL", 24, Cyan);
            c.Text(1258, 388, "PEAK / LIMIT", 20, Grey, 1);
            HeatBar(c, 435, "SKIN", e.Skin);
            HeatBar(c, 482, "CORE", e.InternalHeat);
            DeviceRow(c, 1070, 1258, 435, "RAD", m.Radiator, "EXT", "STOW");
            DeviceRow(c, 1070, 1258, 482, "COOL", m.Cooling);
            c.Text(664, 526, "HOT", 22, Grey);
            c.Text(1258, 526, e.Hottest ?? "---", 23, White, 1, 492);

            c.Text(20, 591, "AIRFRAME", 24, Cyan);
            DeviceRow(c, 20, 319, 633, "CARGO", m.Bay, "OPEN", "SHUT");
            Toggle(c, 20, 319, 675, "AIRBRAKE", m.Brakes, "OUT", "IN");
            Toggle(c, 20, 319, 717, "RCS", m.Rcs);
            c.Text(488, 591, "GEAR", 22, Cyan, 0);
            if (e.Gear.Present != 0) Gear(c, 488, 620, 41, 53, 34, 42, 22, e.Gear);
            else c.Text(488, 672, "N/A", 24, Grey, 0);

            c.Text(664, 591, "ALERTS", 24, Cyan);
            int count = 0;
            for (int i = 0; i < e.CasCount; i++)
            {
                SSACasMessage msg = e.Cas[i];
                if (msg.Level < SSACasLevel.Caution) continue;
                if (count < 3) c.Text(664, 633 + 42 * count, msg.Text, 21, msg.Level == SSACasLevel.Warning ? Red : Amber, -1, 345);
                count++;
            }
            if (count == 0) c.Text(664, 633, "NONE", 22, Grey);
            if (count > 3) c.Number(1005, 591, count - 3, 20, Amber, prefix: "+ ", suffix: " MORE");
            c.Line(1020, 577, 1020, 729, Separator, 2);
            c.Text(1038, 591, "LIFE", 23, Cyan);
            c.Text(1258, 591, "QTY", 19, Grey, 1);
            for (int i = 0; i < 3; ++i)
            {
                float y = 633 + i * 42;
                double f = life.Stores[i].Fraction;
                c.Text(1038, y, SSAMissionLife.Labels[i], 20, Grey);
                Value(c, 1258, y, f * 100, 23, f < .15 ? Amber : White, suffix: "%");
            }
            Keys(c, SysKeys, (m.Bay == Device.On ? 1 : 0) | (m.Cooling == Device.On || m.Radiator == Device.On ? 2 : 0) |
                (m.Solar == Device.On ? 4 : 0) | (m.Antenna == Device.On ? 8 : 0) | (m.Cells == Device.On ? 16 : 0) | (m.Test ? 32 : 0));
        }

        // LIFE -----------------------------------------------------------------------------------------
        private readonly string[] _lifeKeys = { "PREV CREW", "NEXT CREW", "RATE / H", "TIME H", "PLAN", "RESET" };
        private static readonly string[] LoopNames = { "CO2 SCRUB", "H2O RECLAIM", "O2 OUTPUT" };

        private static void Span(SSAGlCanvas c, int x, int y, double seconds, SSAMissionLife m, Color col, int size)
        {
            if (!Valid(seconds)) c.Text(x, y, "---", size, Grey, 1);
            else if (seconds > 0 && seconds < 360) c.Text(x, y, "<0.1 H", size, col, 1);
            else
            {
                bool hours = m.Hours || seconds < m.DaySeconds;
                Value(c, x, y, seconds / (hours ? 3600 : m.DaySeconds), size, col, 1, hours ? " H" : " D");
            }
        }

        private static void Resource(SSAGlCanvas c, SSAMissionLife m, int index, int y)
        {
            var r = m.Stores[index];
            bool waste = index >= 4;
            double f = r.Fraction;
            c.Text(18, y, SSAMissionLife.Labels[index], 21, r.Capacity > 0 ? White : Grey);
            if (r.Capacity <= 0)
            {
                c.Text(379, y, "NO TANK", 20, Grey, 1);
                Bar(c, 412, 533, y, double.NaN, Dim);
                c.Text(820, y, "---", 22, Grey, 1);
                return;
            }
            double left = m.TimeLeft(index), reserve = waste ? 1 - f : f;
            Color col = reserve <= .01 ? waste ? Amber : Red : reserve < .15 || left < m.DaySeconds ? Amber : White;
            Value(c, 260, y, r.Amount, 21, White, r.Amount < 10 ? 2 : 1);
            c.Text(273, y, "/", 19, Dim, 0);
            Value(c, 389, y, r.Capacity, 21, Grey, r.Capacity < 10 ? 2 : 1);
            Bar(c, 412, 533, y, f, col == White ? waste ? Air : Fill : col);
            c.Number(603, y, 100 * f, 20, col, suffix: "%");
            double rate = m.Rate(index) * (m.Hourly ? 3600 : m.DaySeconds);
            if (Math.Abs(rate) > 0 && Math.Abs(rate) < .005)
                c.Text(710, y, rate > 0 ? "+<.01" : "-<.01", 19, White, 1);
            else Value(c, 710, y, rate, 20, rate > 0 && !waste || rate < 0 && waste ? Green : White, Math.Abs(rate) < 100 ? 2 : 1, sign: true);
            if (double.IsPositiveInfinity(left))
                c.Text(820, y, Math.Abs(m.Rate(index)) <= 1e-12 ? "STABLE" : waste ? "DRAIN" : "FILL", 20, Grey, 1);
            else Span(c, 820, y, left, m, col, 20);
        }

        private static void Loop(SSAGlCanvas c, int k, int active, int total)
        {
            int y = 452 + 55 * k;
            Color col = total == 0 ? Dim : active > 0 ? Green : Grey;
            Vector2 center = P(888, y);
            c.Arc(center, 15, -66, 233, col, 3, 28);
            c.Triangle(center + P(-3, -16), center + P(-15, -18), center + P(-10, -7), col);
            c.Text(922, y, LoopNames[k], 22, total > 0 ? White : Grey);
            if (total > 0) c.Text(1258, y, $"{active} / {total}", 23, col, 1, 126);
            else c.Text(1258, y, "N/A", 21, Grey, 1);
        }

        private static void Limit(SSAGlCanvas c, int x, SSAMissionLife m, bool waste)
        {
            c.Text(x, 644, waste ? "FIRST FULL" : "FIRST EMPTY", 22, Cyan);
            int i = m.Limit(waste);
            if (i >= 0)
            {
                double t = m.TimeLeft(i);
                Color col = t < m.DaySeconds ? Amber : Green;
                c.Text(x, 697, SSAMissionLife.Labels[i], 28, White);
                Span(c, x + 378, 697, t, m, col, 30);
            }
            else c.Text(x, 697, "NO ESTIMATE", 24, Grey);
        }

        internal void Life(SSAGlCanvas c, SSAMissionLife m)
        {
            Heading(c, "LIFE SUPPORT", m.Plan ? "CREW LOAD  /  TAC" : "MEASURED NET", !m.Tac ? "TAC ABSENT" :
                !m.TacKnown ? "TAC  /  NET ONLY" : !m.TacEnabled ? "TAC OFF" : m.HasPlan ? "TAC ACTIVE" : "TAC  /  NET ONLY",
                m.TacEnabled ? Green : Grey);
            c.Line(840, 74, 840, 728, Separator);
            c.Text(18, 93, "SUPPLY", 22, Cyan);
            c.Text(273, 93, "QTY / CAP", 20, Grey, 0);
            c.Text(507, 93, "LEVEL", 20, Grey, 0);
            c.Text(710, 93, m.Hourly ? "U/H" : "U/D", 20, Grey, 1);
            c.Text(820, 93, "EMPTY", 20, Grey, 1);
            for (int i = 0; i < 4; ++i) Resource(c, m, i, 148 + i * 62);
            c.Line(17, 372, 820, 372, Separator, 2);
            c.Text(18, 405, "WASTE", 22, Cyan);
            c.Text(820, 405, "FULL", 20, Grey, 1);
            for (int i = 4; i < 7; ++i) Resource(c, m, i, 457 + (i - 4) * 56);

            c.Text(864, 93, "CREW", 23, Cyan);
            c.Text(1258, 93, $"{m.Crew.Count} / {m.Seats}", 26, White, 1);
            if (m.Crew.Count == 0) c.Text(864, 153, "UNCREWED", 23, Grey);
            for (int i = 0; i < SSAMissionLife.CrewPerPage; i++)
            {
                int k = m.CrewPage * SSAMissionLife.CrewPerPage + i;
                if (k >= m.Crew.Count) break;
                int y = 145 + i * 48;
                c.Number(864, y, k + 1, 20, Grey, -1, digits: 2);
                c.Text(910, y, m.Crew[k], 23, White, -1, 348);
            }
            c.Text(1258, 339, $"PAGE  {m.CrewPage + 1} / {m.Pages}", 20, Grey, 1);
            c.Line(864, 372, 1262, 372, Separator, 2);
            c.Text(864, 405, "RECYCLERS", 22, Cyan);
            c.Text(1258, 405, "ON / FIT", 20, Grey, 1);
            Loop(c, 0, m.ScrubOn, m.Scrub);
            Loop(c, 1, m.ReclaimOn, m.Reclaim);
            Loop(c, 2, m.OxygenOn, m.Oxygen);

            c.Line(16, 604, 1264, 604, Separator);
            Limit(c, 18, m, false);
            c.Line(426, 622, 426, 729, Separator, 2);
            Limit(c, 447, m, true);
            c.Text(864, 644, m.DaySeconds == 21600 ? "DAY   6 H" : "DAY   24 H", 21, Cyan);
            c.Text(864, 684, m.Plan ? "CREW ONLY   /   NO RECOVERY" : "+ FILLING     - DRAINING", 20, White);
            bool missing = m.TacEnabled && m.Crew.Count > 0 && (m.Stores[0].Capacity <= 0 || m.Stores[1].Capacity <= 0 ||
                m.Stores[2].Capacity <= 0 || m.Stores[3].Capacity <= 0);
            c.Text(864, 720, missing ? "SUPPLY TANK MISSING" : m.Plan ? "EC INCLUDES CABIN LOAD" : "NET INCLUDES RECOVERY", 20, missing ? Amber : Grey);
            _lifeKeys[2] = m.Hourly ? "RATE / DAY" : "RATE / H";
            _lifeKeys[3] = m.Hours ? "TIME DAY" : "TIME H";
            _lifeKeys[4] = m.Plan ? "NET" : "PLAN";
            Keys(c, _lifeKeys, 0, (m.Pages == 1 ? 3 : 0) | (!m.HasPlan ? 16 : 0));
        }
    }
}
