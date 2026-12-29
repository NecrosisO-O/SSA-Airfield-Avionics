using System;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    internal sealed class SSAPfdRenderer
    {
        private const float X = 420, Y = 326, Left = 200, Right = 640, Top = 104, Bottom = 530, Ppd = 10.5f;
        private const float AuxLeft = 908, AuxRight = 1268;
        private static readonly Vector2 Center = P(X, Y);
        private static readonly Color Sky = Rgb(18, 110, 214), Ground = Rgb(128, 76, 34), Rose = Rgb(32, 36, 44),
            Runway = Rgb(96, 100, 110), Yellow = Rgb(250, 220, 40), Violet = Rgb(200, 110, 255), Blue = Rgb(80, 150, 255);
        private static readonly int[] BankTicks = { -60, -45, -30, -20, -10, 10, 20, 30, 45, 60 };
        private static readonly string[] PhaseLabels = { "GROUND", "TAKEOFF", "CLIMB", "CRUISE", "ASCENT", "ORBIT", "ENTRY", "APPR", "ROLLOUT", "TRANSFER" };
        private static readonly string[] References = { "SRF", "ORB", "TGT" }, RefKeys = { "REF SRF", "REF ORB", "REF TGT" };
        private static readonly string[] SpeedLabels = { "IAS", "SRF", "ORB" };
        private readonly Vector2[] _shape = new Vector2[8];
        private readonly Rect[] _labels = new Rect[16];
        private int _labelCount;

        internal void Draw(SSAGlCanvas c, in SSAPfdModel m)
        {
            Attitude(c, in m);
            Ils(c, in m);
            Speed(c, in m);
            Altitude(c, in m);
            Vertical(c, m.VerticalSpeed);
            Heading(c, in m);
            Fma(c, in m);
            Auxiliary(c, in m);
            KeyStrip(c);
            Softkey(c, 0, RefKeys[(int)m.Reference]);
            Softkey(c, 1, m.AuxManual ? "AUX MAN" : "AUX AUTO");
        }

        private static void Fma(SSAGlCanvas c, in SSAPfdModel m)
        {
            c.Line(347, 6, 347, 54, Grey);
            if (!m.CoupledAttitude) c.Line(493, 6, 493, 54, Grey);
            if (m.FmaSpeed.HasValue)
                c.Number(273.5f, 30, m.FmaSpeed.Value, m.FmaSpeed.Value >= 1000 ? 23 : 27, Green, 0, m.FmaMach ? 2 : 0,
                    prefix: m.FmaMach ? "M" : m.FmcSpeed ? "FMC " : "SPD ");
            else c.Text(273.5f, 30, m.At, 28, m.At == "ARM" ? White : Green, 0);
            void Channel(float x, string active, string armed, bool manual, bool guidance)
            {
                int size = armed == null ? 28 : 21;
                float width = c.Measure(active, size);
                if (width > 124) size = Math.Max(16, (int)(124 * size / width));
                c.Text(x, armed == null ? 30 : 19, active, size,
                    manual ? White : guidance ? Cyan : Green, 0, 131);
                if (armed != null) c.Text(x, 39, armed, 17, White, 0, 128);
            }
            if ((m.FmaBoxes & 1) != 0 && (m.FmaSpeed.HasValue || !string.IsNullOrEmpty(m.At)))
                c.Box(208, 7, 339, 52, Green);
            if (m.CoupledAttitude)
            {
                c.Text(493, 30, m.RollMode, 28, Green, 0, 266);
                if ((m.FmaBoxes & 6) != 0) c.Box(355, 7, 632, 52, Green);
            }
            else
            {
                Channel(420, m.RollMode, m.ArmedRoll, m.RollManual, m.GuidanceOnly);
                Channel(566.5f, m.PitchMode, m.ArmedPitch, m.PitchManual, m.GuidanceOnly);
                if ((m.FmaBoxes & 2) != 0 && !string.IsNullOrEmpty(m.RollMode)) c.Box(355, 7, 485, 52, Green);
                if ((m.FmaBoxes & 4) != 0 && !string.IsNullOrEmpty(m.PitchMode)) c.Box(501, 7, 632, 52, Green);
            }
            bool caution = !string.IsNullOrEmpty(m.AfNotice);
            float ownerX = caution ? 288 : X;
            if ((m.FmaBoxes & 8) != 0)
            {
                float half = c.Measure(m.Ap, 28) * .5f + 9;
                c.Box(ownerX - half, 60, ownerX + half, 99, Green);
            }
            c.Text(ownerX, 80, m.Ap, 28, m.Ap == "MAN" || m.Ap == "FBW" || m.Ap == "CMD ARM" ? White : Green, 0);
            if (caution)
                c.Text(506, 80, m.AfNotice, 21, m.Unexpected && !m.ControlConflict ? Red : Amber, 0, 260);
            c.Box(682, 8, 880, 52, Dim, 5);
            // Flight phase is always selected automatically: the label alone, centred in the box.
            c.Text(781, 30, PhaseLabels[(int)m.Phase], 28, Cyan, 0, 190);
            if (m.TurnTarget > 0)
            {
                Color color = m.SlowForTurn ? Amber : Cyan;
                c.Text(91, 17, m.SlowForTurn ? "SLOW FOR TURN" : "TURN LIMIT", 19, color, 0, 174);
                c.Number(91, 42, m.TurnTarget, 22, color, 0, prefix: m.TurnIsGs ? "GS " : "IAS ");
            }
        }

        private static Vector2 Horizon(float x, float y, float roll) => Rotate(P(x, y), Center, roll);
        private static Vector2 Direction(Vector2 angles, float pitch, float roll) =>
            Horizon(X + angles.x * Ppd, Y + (pitch - angles.y) * Ppd, roll);

        private void Attitude(SSAGlCanvas c, in SSAPfdModel m)
        {
            float horizon = Y + m.Pitch * Ppd;
            c.Clip(Left, Top, Right, Bottom);
            _shape[0] = Horizon(X - 1600, horizon - 2000, m.Roll);
            _shape[1] = Horizon(X + 1600, horizon - 2000, m.Roll);
            _shape[2] = Horizon(X + 1600, horizon, m.Roll);
            _shape[3] = Horizon(X - 1600, horizon, m.Roll);
            c.Polygon(_shape, 4, Sky);
            _shape[0] = Horizon(X - 1600, horizon + 2000, m.Roll);
            _shape[1] = Horizon(X + 1600, horizon + 2000, m.Roll);
            c.Polygon(_shape, 4, Ground);
            c.Line(_shape[2], _shape[3], White);
            for (int degrees = -90; degrees <= 90; degrees += 5)
            {
                float y = horizon - degrees * Ppd;
                if (degrees == 0 || Mathf.Abs(y - Y) > 150) continue;
                bool major = degrees % 10 == 0;
                int half = major ? 62 : 30;
                c.Line(Horizon(X - half, y, m.Roll), Horizon(X + half, y, m.Roll), White);
                if (!major) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 text = Horizon(X + side * 84, y, m.Roll);
                    c.Number(text.x, text.y, Math.Abs(degrees), 24, White, 0);
                }
            }
            if (m.ShowRunway) DrawRunway(c, in m);
            c.ResetClip();
            c.MaskCorners(Left, Top, Right, Bottom, 38, Background);

            const float radius = 196;
            foreach (int bank in BankTicks)
            {
                float length = Math.Abs(bank) == 30 || Math.Abs(bank) == 60 ? 20 : 12;
                c.Line(Polar(Center, radius, bank - 90), Polar(Center, radius + length, bank - 90), White);
            }
            c.Arc(Center, radius, -150, -30, White, segments: 48);
            c.Triangle(P(X, Y - radius - 2), P(X - 11, Y - radius - 19), P(X + 11, Y - radius - 19), White);
            _shape[0] = Horizon(X, Y - radius + 3, m.Roll);
            _shape[1] = Horizon(X - 12, Y - radius + 22, m.Roll);
            _shape[2] = Horizon(X + 12, Y - radius + 22, m.Roll);
            c.Polyline(_shape, 3, White, 3, true);
            _shape[0] = Horizon(X - 13 + m.Slip, Y - radius + 26, m.Roll);
            _shape[1] = Horizon(X + 13 + m.Slip, Y - radius + 26, m.Roll);
            _shape[2] = Horizon(X + 17 + m.Slip, Y - radius + 35, m.Roll);
            _shape[3] = Horizon(X - 17 + m.Slip, Y - radius + 35, m.Roll);
            c.Polyline(_shape, 4, White, 3, true);

            _labelCount = 0;
            for (int i = 0; i < m.MarkerCount; i++) Marker(c, in m, m.Markers[i]);
            if (m.Fpv.HasValue && m.Reference == SSAReference.Surface)
            {
                Vector2 v = Direction(m.Fpv.Value, m.Pitch, m.Roll);
                v.x = Mathf.Clamp(v.x, Left + 51, Right - 33);
                v.y = Mathf.Clamp(v.y, Top + 48, Bottom - 25);
                c.Circle(v, 11, White, 3.5f);
                c.Line(v.x - 32, v.y, v.x - 11, v.y, White, 3.5f);
                c.Line(v.x + 11, v.y, v.x + 32, v.y, White, 3.5f);
                c.Line(v.x, v.y - 11, v.x, v.y - 23, White, 3.5f);
                float y = Mathf.Clamp(v.y - m.AccelerationCaret * Ppd, Top + 10, Bottom - 10);
                c.Line(v.x - 50, y - 8, v.x - 41, y, Green, 3.5f);
                c.Line(v.x - 41, y, v.x - 50, y + 8, Green, 3.5f);
            }
            if (m.ShowFd)
            {
                if (!m.HidePitchBar) c.Line(X - 90, Y + m.FdPitch, X + 90, Y + m.FdPitch, Magenta, 4.5f);
                if (!m.HideRollBar) c.Line(X + m.FdRoll, Y - 90, X + m.FdRoll, Y + 90, Magenta, 4.5f);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                float inner = X + side * 48, outer = X + side * 128, hook = inner - side * 12;
                // The aircraft wing is concave. Fill its two rectangles before drawing the outline.
                c.Rect(Mathf.Min(inner, outer), Y - 6, Mathf.Max(inner, outer), Y + 6, Black);
                c.Rect(Mathf.Min(inner, hook), Y + 6, Mathf.Max(inner, hook), Y + 26, Black);
                _shape[0] = P(outer, Y - 6);
                _shape[1] = P(inner, Y - 6);
                _shape[2] = P(inner, Y + 26);
                _shape[3] = P(hook, Y + 26);
                _shape[4] = P(hook, Y + 6);
                _shape[5] = P(outer, Y + 6);
                c.Polyline(_shape, 6, White, 3, true);
            }
            c.Rect(X - 7, Y - 7, X + 7, Y + 7, Black);
            c.Box(X - 7, Y - 7, X + 7, Y + 7, White);
            c.RoundRect(212, 114, 284, 146, 4, Black);
            c.Box(212, 114, 284, 146, Green, 4);
            c.Text(248, 130, References[(int)m.Reference], 22, Green, 0);
            if (m.IlsId != null)
            {
                c.Text(214, 167, m.IlsId, 22, White);
                c.Number(214, 193, m.Dme, 22, White, -1, 1, prefix: "DME ");
            }
            if (m.Minimums.HasValue)
            {
                c.Text(626, 129, m.BaroMinimums ? "BARO" : "RADIO", 22, Green, 1);
                c.Number(626, 156, m.Minimums.Value, 28, Green);
            }
            if (m.RadioAltitude.HasValue)
            {
                c.Rect(368, 480, 472, 520, Black);
                c.Number(X, 500, m.RadioAltitude.Value, 34, White, 0);
            }
        }

        private void DrawRunway(SSAGlCanvas c, in SSAPfdModel m)
        {
            for (int i = 0; i < 4; i++) _shape[i] = Direction(m.Runway[i], m.Pitch, m.Roll);
            c.Polygon(_shape, 4, Runway);
            c.Polyline(_shape, 4, White, 3, true);
            for (int i = 1; i < m.CenterlineCount; i += 2)
                c.Line(Direction(m.Centerline[i - 1], m.Pitch, m.Roll), Direction(m.Centerline[i], m.Pitch, m.Roll), White);
            for (int i = 0; i < m.CenterTickCount; i++)
            {
                Vector2 p = Direction(m.CenterTicks[i], m.Pitch, m.Roll);
                c.Line(p.x - 10, p.y, p.x + 10, p.y, White);
                c.Number(p.x + 16, p.y, i + 1, 22, White, -1);
            }
        }

        private void Marker(SSAGlCanvas c, in SSAPfdModel m, SSAPfdMarker marker)
        {
            Vector2 p = Direction(marker.Direction, m.Pitch, m.Roll), d = p - Center;
            float tx = d.x > 0 ? (Right - 28 - X) / d.x : d.x < 0 ? (Left + 28 - X) / d.x : float.PositiveInfinity;
            float ty = d.y > 0 ? (Bottom - 28 - Y) / d.y : d.y < 0 ? (Top + 70 - Y) / d.y : float.PositiveInfinity;
            float scale = Mathf.Min(tx, ty);
            bool pinned = scale < 1;
            if (pinned)
            {
                p = Center + d * scale;
                // Clear the bank pointer when a marker is pinned near top centre.
                if (p.y <= Top + 71 && Mathf.Abs(p.x - X) < 30) p.y = Top + 92;
            }
            float r = pinned ? 12 : 15;
            Color color;
            string label;
            switch (marker.Kind)
            {
                case SSAMarkerKind.Normal:
                case SSAMarkerKind.AntiNormal:
                    float s = marker.Kind == SSAMarkerKind.Normal ? 1 : -1;
                    color = Violet;
                    label = s > 0 ? "NML" : "ANML";
                    _shape[0] = p + P(0, -s * r);
                    _shape[1] = p + P(-r, s * r * .65f);
                    _shape[2] = p + P(r, s * r * .65f);
                    c.Polyline(_shape, 3, color, 3.5f, true);
                    c.Sector(p, 3, 0, 360, color, 12);
                    break;
                case SSAMarkerKind.RadialOut:
                case SSAMarkerKind.RadialIn:
                    color = Cyan;
                    label = marker.Kind == SSAMarkerKind.RadialOut ? "RAD" : "RAD IN";
                    c.Circle(p, r, color, 3.5f);
                    for (int a = 45; a < 360; a += 90)
                        c.Line(Polar(p, r * .35f, a), Polar(p, r, a), color, 3.5f);
                    if (marker.Kind == SSAMarkerKind.RadialIn) c.Sector(p, 4, 0, 360, color, 12);
                    break;
                case SSAMarkerKind.Node:
                    color = Blue;
                    label = "NODE";
                    c.Circle(p, r + 4, color, 4);
                    c.Line(p + P(-r - 12, 0), p + P(-5, 0), color, 4);
                    c.Line(p + P(5, 0), p + P(r + 12, 0), color, 4);
                    c.Line(p + P(0, -r - 12), p + P(0, -5), color, 4);
                    break;
                case SSAMarkerKind.Target:
                    color = Magenta;
                    label = "TGT";
                    c.Circle(p, r, color, 3.5f);
                    c.Sector(p, 4, 0, 360, color, 12);
                    for (int a = 0; a < 360; a += 90) c.Line(Polar(p, r, a), Polar(p, r + 8, a), color, 3.5f);
                    break;
                default:
                    color = Yellow;
                    bool pro = marker.Kind == SSAMarkerKind.Prograde;
                    label = pro ? "PRO" : "RETRO";
                    c.Circle(p, r, color, 3.5f);
                    if (pro)
                    {
                        c.Sector(p, 3, 0, 360, color, 12);
                        c.Line(p + P(0, -r), p + P(0, -r - 10), color, 3.5f);
                        c.Line(p + P(-r, 0), p + P(-r - 10, 0), color, 3.5f);
                        c.Line(p + P(r, 0), p + P(r + 10, 0), color, 3.5f);
                    }
                    else
                    {
                        c.Line(p + P(-r, -r), p + P(r, r), color, 3.5f);
                        c.Line(p + P(-r, r), p + P(r, -r), color, 3.5f);
                    }
                    break;
            }

            bool target = marker.Kind == SSAMarkerKind.Target && m.TargetKm.HasValue;
            if (!pinned && !target) return;
            Vector2 unit = d.normalized;
            if (pinned)
            {
                Vector2 edge = p + unit * (r + 4), side = P(-unit.y, unit.x) * 7;
                c.Triangle(p + unit * (r + 14), edge + side, edge - side, color);
            }
            bool lateral = pinned && Mathf.Abs(unit.x) > Mathf.Abs(unit.y);
            float y = lateral ? p.y - r - 22 : p.y;
            float x = lateral ? p.x : p.x + r + 22;
            int anchor = lateral && unit.x > 0 ? 1 : -1;
            if (anchor < 0 && x > Right - 140) { x = p.x - r - 18; anchor = 1; }
            // Pinned labels share the ADI edge: step a label clear of earlier ones, and back it in black so the
            // pitch ladder numbers underneath do not run through it.
            float width = target ? 130 : c.Measure(label, 22);
            Rect box = Rect.MinMaxRect(anchor > 0 ? x - width - 4 : x - 4, y - 14, anchor > 0 ? x + 4 : x + width + 4, y + 14);
            for (int tries = 0; tries < 4 && Overlaps(box); tries++)
            {
                float shift = p.y < Y ? -30 : 30;
                box.y += shift;
                y += shift;
            }
            if (Overlaps(box)) return;
            if (_labelCount < _labels.Length) _labels[_labelCount++] = box;
            c.Rect(box.xMin, box.yMin, box.xMax, box.yMax, Black);
            if (target) c.Number(x, y, m.TargetKm.Value, 22, color, anchor, m.TargetKm.Value < 10 ? 1 : 0, prefix: "TGT ", suffix: " KM");
            else c.Text(x, y, label, 22, color, anchor);
        }

        private bool Overlaps(Rect box)
        {
            for (int i = 0; i < _labelCount; i++) if (_labels[i].Overlaps(box)) return true;
            return false;
        }

        private static void Ils(SSAGlCanvas c, in SSAPfdModel m)
        {
            if (m.Loc.HasValue)
            {
                const float y = Bottom + 22;
                for (int i = -2; i <= 2; i++)
                    if (i != 0) c.Circle(P(X + i * 60, y), 6, White);
                c.Line(X, y - 12, X, y + 12, White);
                Diamond(c, X + Mathf.Clamp(m.Loc.Value, -2, 2) * 60, y);
            }
            if (!m.Glideslope.HasValue) return;
            const float x = Right + 24;
            for (int i = -2; i <= 2; i++)
                if (i != 0) c.Circle(P(x, Y + i * 60), 6, White);
            c.Line(x - 12, Y, x + 12, Y, White);
            Diamond(c, x, Y + Mathf.Clamp(m.Glideslope.Value, -2, 2) * 60);
        }

        private static void Diamond(SSAGlCanvas c, float x, float y)
        {
            c.Triangle(P(x, y - 12), P(x + 11, y), P(x - 11, y), Magenta);
            c.Triangle(P(x, y + 12), P(x + 11, y), P(x - 11, y), Magenta);
        }

        private void Speed(SSAGlCanvas c, in SSAPfdModel m)
        {
            const float left = 44, right = 160;
            float scale = m.SpeedTape == SSASpeedTape.Orbit ? 2 : 5;
            int step = m.SpeedTape == SSASpeedTape.Orbit ? 10 : 5;
            int labels = m.SpeedTape == SSASpeedTape.Orbit ? 50 : 10;
            c.Rect(left, Top, right, Bottom, Tape);
            c.Clip(left, Top, right + 14, Bottom);
            float speed = Mathf.Clamp(m.Speed, 0, 99999);
            int first = Mathf.Max(0, Mathf.FloorToInt((speed - (Bottom - Y) / scale) / step) * step);
            for (int value = first; value <= speed + (Y - Top) / scale + step; value += step)
            {
                float y = Y - (value - speed) * scale;
                c.Line(right - 16, y, right, y, White);
                if (value % labels == 0) c.Number(right - 22, y, value, 26, White);
            }
            if (m.SpeedBug.HasValue) Bug(c, right, Y - (m.SpeedBug.Value - speed) * scale, 1);
            if (Mathf.Abs(m.SpeedTrend) >= .1f)
            {
                float y = Mathf.Clamp(Y - m.SpeedTrend * scale, Top + 5, Bottom - 5);
                float rear = y + (y < Y ? 11 : -11);
                c.Line(right - 8, Y, right - 8, y, Green, 3.5f);
                _shape[0] = P(right - 8, y);
                _shape[1] = P(right - 15, rear);
                _shape[2] = P(right - 1, rear);
                c.Polyline(_shape, 3, Green, 3, true);
            }
            c.ResetClip();
            Rolling(c, 10, right - 12, right + 2, speed, 10, 1, 38, 26, speed >= 10);
            if (m.BoxSpeed) c.Box(8, 63, 65, 97, Cyan, 4);
            c.Text(14, 80, SpeedLabels[(int)m.SpeedTape], 22, Cyan);
            if (m.SpeedTarget.HasValue)
                c.Number(166, 80, m.SpeedTarget.Value, 30, Magenta, decimals: m.SpeedTargetMach ? 2 : 0, prefix: m.SpeedTargetMach ? "M" : null);
            if (m.Vacuum)
            {
                c.Number(14, 556, m.OtherSpeed, 28, Grey, -1, prefix: m.SpeedTape == SSASpeedTape.Orbit ? "SRF " : "ORB ");
                c.Number(14, 590, m.DynamicPressure, 28, Grey, -1, 1, prefix: "Q ");
            }
            else
            {
                if (m.Mach < 1) c.Number(14, 556, m.Mach * 100, 28, White, -1, digits: 2, prefix: "M.");
                else c.Number(14, 556, m.Mach, 28, White, -1, 2, prefix: "M");
                c.Number(14, 590, m.GroundSpeed, 28, White, -1, prefix: "GS ");
            }
        }

        private void Altitude(SSAGlCanvas c, in SSAPfdModel m)
        {
            const float left = 688, right = 800;
            bool km = m.Kilometres;
            float altitude = Mathf.Clamp(m.Altitude / (km ? 1000 : 1), -9999999, 9999999);
            float scale = km ? 50 : .6f, step = km ? .5f : 50;
            c.Rect(left, Top, right, Bottom, Tape);
            c.Clip(left - 14, Top, right, Bottom);
            int first = Mathf.FloorToInt((altitude - (Bottom - Y) / scale) / step);
            for (int i = first; i * step <= altitude + (Y - Top) / scale + step; i++)
            {
                float value = i * step, y = Y - (value - altitude) * scale;
                c.Line(left, y, left + 14, y, White);
                if (i >= 0 && i % 2 == 0) c.Number(left + 22, y, value, 26, White, -1);
            }
            if (m.Ground.HasValue && !km)
            {
                float ground = Y - (m.Ground.Value - altitude) * scale;
                if (ground < Bottom)
                {
                    c.Rect(left, Mathf.Max(Top, ground), left + 12, Bottom, Amber);
                    float firstStripe = ground + Mathf.Max(0, Mathf.Floor((Top - ground) / 12)) * 12;
                    for (float y = firstStripe; y < Bottom; y += 12) c.Line(left, y, left + 12, y + 9, Tape);
                }
            }
            if (km)
            {
                if (m.ApKm.HasValue) AltMark(c, m.ApKm.Value, altitude, scale, Cyan, "AP");
                if (m.PeKm.HasValue) AltMark(c, m.PeKm.Value, altitude, scale, Cyan, "PE");
            }
            else if (m.Minimums.HasValue && m.BaroMinimums) AltMark(c, m.Minimums.Value, altitude, scale, Green, null);
            if (m.AltitudeTarget.HasValue) Bug(c, left, Y - (m.AltitudeTarget.Value / (km ? 1000 : 1) - altitude) * scale, -1);
            c.ResetClip();

            // Above 1000 km two rolling decimals are meaningless and overflow the box: whole km, last digit rolls.
            if (km && Mathf.Abs(altitude) >= 1000) Rolling(c, left + 12, right + 22, left - 2, altitude, 10, 1, 30, 24, true);
            else Rolling(c, left + 12, right + 22, left - 2, km ? altitude * 100 : altitude, 100, km ? 1 : 2, 30, 42, true, km);
            if (m.BoxAltitude) c.Box(677, 63, 773, 97, Cyan, 4);
            c.Text(684, 80, km ? "ALT KM" : "ALT M", 22, Cyan);
            if (m.AltitudeTarget.HasValue)
                c.Number(822, 80, m.AltitudeTarget.Value / (km ? 1000 : 1), 30, Magenta, decimals: km ? 1 : 0);
            if (km && m.TimeToAp.HasValue) c.Duration(684, 556, m.TimeToAp.Value, 28, Cyan, -1, "T-AP ");
            else if (Mathf.Abs(m.Qnh - 1013.25f) < .01f) c.Text(684, 556, "STD", 28, Cyan);
            else c.Number(684, 556, m.Qnh, 28, Cyan, -1, suffix: " HPA");
        }

        private static void AltMark(SSAGlCanvas c, float value, float altitude, float scale, Color color, string label)
        {
            float actual = Y - (value - altitude) * scale;
            float y = Mathf.Clamp(actual, Top + 12, Bottom - 12);
            c.Triangle(P(688, y), P(702, y - 9), P(702, y + 9), color);
            c.Line(698, y, 800, y, color);
            if (label == null) return;
            bool parked = Mathf.Abs(actual - y) > .1f;
            c.Rect(parked ? 726 : 760, y - 14, 800, y + 14, Tape);
            if (parked) c.Number(796, y, value, 22, color, prefix: label == "AP" ? "AP " : "PE ");
            else c.Text(796, y, label, 22, color, 1);
        }

        private void Bug(SSAGlCanvas c, float x, float value, int side)
        {
            float y = Mathf.Clamp(value, Top + 8, Bottom - 8);
            _shape[0] = P(x - 2 * side, y - 14);
            _shape[1] = P(x + 10 * side, y - 14);
            _shape[2] = P(x + 10 * side, y + 14);
            _shape[3] = P(x - 2 * side, y + 14);
            _shape[4] = P(x - 2 * side, y + 5);
            _shape[5] = P(x - 9 * side, y);
            _shape[6] = P(x - 2 * side, y - 5);
            c.Polyline(_shape, 7, Magenta, 3, true);
        }

        private static void Rolling(SSAGlCanvas c, float left, float right, float tip, float value, int period,
            int step, int size, float rollWidth, bool lead, bool decimalPoint = false)
        {
            float edge = tip < left ? left : right;
            c.Triangle(P(edge, Y - 11), P(tip, Y), P(edge, Y + 11), Black);
            c.Line(edge, Y - 11, tip, Y, White);
            c.Line(tip, Y, edge, Y + 11, White);
            c.Rect(left, Y - 27, right, Y + 27, Black);
            c.Box(left, Y - 27, right, Y + 27, White);
            float absolute = Mathf.Abs(value);
            double leading = Math.Floor(absolute / period);
            float leadX = right - rollWidth - 2;
            if (lead)
            {
                // Shrink the leading digits rather than let them spill out of the box (Liberation digits ~0.56 em).
                int count = (leading < 1 ? 1 : (int)Math.Floor(Math.Log10(leading)) + 1) + (value < 0 ? 1 : 0);
                float em = .56f * count + (decimalPoint ? .28f : 0);
                int leadSize = Mathf.Clamp(Mathf.FloorToInt((leadX - left - 6) / em), 22, 38);
                c.Number(leadX, Y, value < 0 ? -leading : leading, leadSize, White, suffix: decimalPoint ? "." : null);
            }
            if (value < 0 && (!lead || leading == 0)) c.Text(leadX - (lead ? 32 : 0), Y, "-", 38, White, 1);
            float fraction = absolute % period;
            int lower = Mathf.FloorToInt(fraction / step) * step;
            float offset = (fraction - lower) / step;
            c.Clip(leadX, Y - 24, right - 3, Y + 24);
            for (int i = -1; i <= 2; i++)
            {
                int digit = (lower + i * step + period) % period;
                c.Number(right - 6, Y + (offset - i) * size * 1.3f, digit, size, White, digits: period == 100 ? 2 : 1);
            }
            c.ResetClip();
        }

        private static float VsiY(float v)
        {
            float magnitude = Mathf.Abs(v);
            return Y - Mathf.Sign(v) * (magnitude <= 10 ? magnitude * 11 : 110 + Mathf.Min(magnitude - 10, 20) * 3.1f);
        }

        private void Vertical(SSAGlCanvas c, float speed)
        {
            _shape[0] = P(830, Top + 40);
            _shape[1] = P(852, Top + 40);
            _shape[2] = P(880, Y - 70);
            _shape[3] = P(880, Y + 70);
            _shape[4] = P(852, Bottom - 40);
            _shape[5] = P(830, Bottom - 40);
            c.Polygon(_shape, 6, Tape);
            for (int i = -1; i <= 1; i += 2)
            {
                c.Line(832, VsiY(i * 5), 842, VsiY(i * 5), White);
                c.Line(832, VsiY(i * 10), 844, VsiY(i * 10), White);
                c.Line(832, VsiY(i * 30), 844, VsiY(i * 30), White);
                c.Number(848, VsiY(i * 10), 10, 22, White, -1);
                c.Number(848, VsiY(i * 30), 30, 22, White, -1);
            }
            c.Line(832, Y, 854, Y, White);
            float endpoint = VsiY(speed);
            c.Line(834, endpoint, 874, Mathf.Lerp(endpoint, Y, 40f / 116), White, 4);
            if (Mathf.Abs(speed) >= 2) c.Number(857, speed > 0 ? Top + 16 : Bottom + 16, speed, 22, White, 0,
                Mathf.Abs(speed) < 10 ? 1 : 0, sign: true);
        }

        private void Heading(SSAGlCanvas c, in SSAPfdModel m)
        {
            const float cy = 902, radius = 270;
            Vector2 center = P(X, cy);
            c.Clip(X - 280, 626, X + 280, 756);
            c.Sector(center, radius, -150, -30, Rose, 64);
            for (int d = 0; d < 360; d += 5)
            {
                float rel = Mathf.DeltaAngle(m.Heading, d);
                if (Mathf.Abs(rel) > 64) continue;
                float angle = rel - 90;
                c.Line(Polar(center, radius, angle), Polar(center, radius - (d % 10 == 0 ? 16 : 9), angle), White);
                if (d % 30 != 0) continue;
                Vector2 p = Polar(center, radius - 38, angle);
                string cardinal = d == 0 ? "N" : d == 90 ? "E" : d == 180 ? "S" : d == 270 ? "W" : null;
                if (cardinal == null) c.Number(p.x, p.y, d / 10, 26, White, 0);
                else c.Text(p.x, p.y, cardinal, 26, White, 0);
            }
            c.Line(center, Polar(center, radius - 4, Mathf.DeltaAngle(m.Heading, m.Track) - 90), White);
            c.ResetClip();
            c.Triangle(P(X, 632), P(X - 9, 620), P(X + 9, 620), White);
            c.Rect(X - 44, 574, X + 44, 616, Black);
            c.Box(X - 44, 574, X + 44, 616, White);
            c.Number(X, 596, Mathf.RoundToInt(m.Heading) % 360, 34, White, 0, digits: 3);
            c.Text(X + 54, 596, "MAG", 22, Green);
            // Draw outside the rose clip so the notch is visible at the lubber line.
            HeadingBug(c, center, radius, m.Heading, m.SelectedHeading, 54);
            c.Number(X - 118, 596, Mathf.RoundToInt(m.SelectedHeading) % 360, 28, Magenta, digits: 3, prefix: "HDG ");
        }

        private static void Auxiliary(SSAGlCanvas c, in SSAPfdModel m)
        {
            const float x0 = AuxLeft, x1 = AuxRight, yb = 604;
            c.Line(894, 8, 894, 752, Separator);
            c.Text(x0, 28, m.Aux == SSAAuxPage.Entry ? "ATTITUDE" :
                m.Aux == SSAAuxPage.Approach ? "APPROACH" : m.Aux == SSAAuxPage.Node ? "NODE 1" : "FLIGHT", 30, White);
            c.Text(x1, 28, m.AuxManual ? "MAN" : "AUTO", 22, Grey, 1);
            c.Line(x0, 58, x1, 58, Separator);
            if (m.Aux == SSAAuxPage.Entry)
            {
                c.Text(x0, 95, "AOA", 23, Cyan);
                c.Number(x1, 95, m.EntryAlpha, 40, White, decimals: 1, suffix: "°");
                c.Text(x0, 147, "TARGET", 22, Cyan);
                c.Number(x1, 147, m.EntryTarget, 30, Magenta, decimals: 1, suffix: "°");
                c.Text(x0, 193, "ERROR", 22, Cyan);
                c.Number(x1, 193, m.EntryTarget - m.EntryAlpha, 28, m.EntryLimited ? Amber : White, decimals: 1, suffix: "°", sign: true);
                c.Line(x0, 224, x1, 224, Separator);
                c.Text(x0, 262, "BANK", 22, Cyan);
                c.Number(x1, 262, Math.Abs(m.EntryBank), 28, White, decimals: 1, suffix: "°",
                    prefix: m.EntryBank < -.05f ? "L " : m.EntryBank > .05f ? "R " : "");
                c.Text(x0, 310, "SLIP", 22, Cyan);
                c.Number(x1, 310, m.EntryBeta, 28, White, decimals: 1, suffix: "°", sign: true);
                c.Text(x0, 358, "DYN PRESS", 22, Cyan);
                c.Number(x1, 358, m.DynamicPressure, 28, White, decimals: 2, suffix: " KPA");
                c.Line(x0, 393, x1, 393, Separator);
                c.Text(x0, 432, "RCS", 22, Cyan);
                c.Text(x1, 432, m.EntryRcs, 28, White, 1);
                c.Text(x0, 480, "MONO", 22, Cyan);
                if (m.MonoFraction >= 0) c.Number(x1, 480, m.MonoFraction * 100, 28, White, decimals: 1, suffix: "%");
                else c.Text(x1, 480, "---", 28, Grey, 1);
                if (m.JetsActive) c.Text(x0, 540, "RCS ACT", 26, Green);
                if (m.Inhibited) c.Text(x1, 540, "RCS INHIB", 26, Amber, 1);
            }
            else if (m.Aux == SSAAuxPage.Approach && m.RunwayId != null)
            {
                c.Text(x0, 88, "RWY", 22, Cyan);
                c.Text(x1 - 83, 88, m.RunwayId, 28, White, 1);
                c.Number(x1, 88, m.Course, 28, White, digits: 3, suffix: "°");
                c.Text(x0, 132, "DIST", 22, Cyan);
                c.Number(x1, 132, m.ThresholdKm, 28, White, decimals: 1, suffix: " KM");
                c.Text(x0, 176, "ILS", 22, Cyan);
                c.Number(x1, 176, m.Frequency, 28, White, decimals: 2);
                c.Text(x0, 220, "ELEV", 22, Cyan);
                c.Number(x1, 220, m.Elevation, 28, White, suffix: " M");
            }
            else if (m.Aux == SSAAuxPage.Node && m.HasNode)
            {
                c.Text(x0, 96, "T-IGN", 22, Cyan);
                c.Duration(x1, 96, m.Ignition, 44, White, sign: true);
                c.Text(x0, 148, "ΔV", 22, Cyan);
                c.Number(x1, 148, m.NodeDeltaV, 32, Magenta, decimals: 1);
                c.Box(x0 + 2, 178, x1 - 2, 196, Grey);
                c.Rect(x0 + 5, 181, Mathf.Lerp(x0 + 5, x1 - 5, m.NodeFraction), 193, Rgb(150, 70, 160));
                c.Text(x0, 230, "BURN", 22, Cyan);
                if (double.IsNaN(m.BurnSeconds)) c.Text(x1, 230, "---", 28, Grey, 1);
                else c.Number(x1, 230, m.BurnSeconds, 28, White, suffix: " S");
                if (m.HasPostBurnOrbit)
                {
                    c.Line(x0, 266, x1, 266, Separator);
                    c.Text(x0, 290, "AFTER BURN", 22, Cyan);
                    OrbitRow(c, 330, "AP", m.ApKm, m.NodeApKm);
                    OrbitRow(c, 374, "PE", m.PeKm, m.NodePeKm);
                    c.Text(x1, 414, "KM", 22, Grey, 1);
                }
            }
            else if (m.Aux == SSAAuxPage.Flight)
            {
                c.Text(x0, 88, "VESSEL", 22, Cyan);
                c.Text(x1, 88, m.VesselName, 28, White, 1, 245);
                c.Text(x0, 132, "MET", 22, Cyan);
                c.Duration(x1, 132, m.Met, 28, White, hours: true);
                if (m.Link != null) c.Text(x0, 176, "COMMS", 22, Cyan);
                c.Text(x1, 176, m.Link, 28, m.Link == "LINKED" ? Green : White, 1);
            }

            c.Line(x0, yb - 12, x1, yb - 12, Separator);
            if (m.Flaps >= 0)
            {
                c.Text(x0, yb + 12, "FLAPS", 22, Cyan);
                if (m.Flaps == 0) c.Text(x0 + 88, yb + 12, "UP", 28, White);
                else c.Number(x0 + 88, yb + 12, m.Flaps, 28, Green, -1);
                Flaps(c, x0 + 8, x0 + 120, yb + 74, m.Flaps);
            }
            if (m.Gear.Present != 0)
            {
                c.Text(x0 + 186, yb + 12, "GEAR", 22, Cyan, 0);
                Gear(c, x0 + 186, yb + 32, 29, 48, 26, 38, 24, m.Gear);
            }
            if (m.Speedbrake != null)
            {
                c.Text(x1, yb + 12, "SPD BRK", 22, Cyan, 1);
                c.Text(x1, yb + 46, m.Speedbrake, 28, m.Speedbrake == "ARMED" ? Green : White, 1);
            }
            if (m.Autobrake != null)
            {
                c.Text(x1, yb + 88, "A/BRK", 22, Cyan, 1);
                c.Text(x1, yb + 122, m.Autobrake, 28, m.Autobrake == "DISARM" ? Amber : White, 1);
            }
        }

        private static void OrbitRow(SSAGlCanvas c, float y, string label, float? current, float predicted)
        {
            c.Text(AuxLeft, y, label, 22, Cyan);
            if (current.HasValue)
            {
                c.Number(AuxLeft + 150, y, current.Value, 28, White, decimals: 1);
                c.Text(AuxLeft + 184, y, "→", 28, Grey, 0);
            }
            if (float.IsNaN(predicted)) c.Text(AuxRight, y, "---", 28, Grey, 1);
            else c.Number(AuxRight, y, predicted, 28, Magenta, decimals: 1);
        }
    }
}

