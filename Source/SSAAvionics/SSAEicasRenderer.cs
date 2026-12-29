using System;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    internal sealed class SSAEicasRenderer
    {
        internal const int CasRows = 8;
        private const float Left = 10, EngineRight = 800, CasLeft = 836, Right = 1268;
        private static readonly Color SectorNormal = Rgb(70, 76, 90), SectorAmber = Rgb(110, 80, 20), SectorRed = Rgb(120, 30, 30);
        private static readonly Color Bar = Rgb(36, 40, 48), BarGreen = Rgb(40, 170, 80), BarAmber = Rgb(200, 150, 0);
        // Fixed columns for engine groups 1 / 2 / 3 (left / centre / right), lined up with the three cutoff levers.
        private static readonly float[] GroupX = { 235, 445, 655 };
        private static readonly string[] GroupDigit = { "1", "2", "3" };
        private const float LabelX = 16, ThrustY = 214, ThrustR = 90, TempY = 384, TempR = 60, FlowY = 466, IspY = 500,
            RocketTop = 526, RocketY1 = 552, RocketY2 = 588, FuelTop = 624;

        internal void Draw(SSAGlCanvas c, in SSAEicasModel m)
        {
            Engines(c, in m);
            Fuel(c, in m);
            Systems(c, in m);
            KeyStrip(c);
            if (m.CanToggleEngines) Softkey(c, 0, "ENG");
            if (m.CanToggleMode) Softkey(c, 1, "MODE");
            Softkey(c, 5, "CAS RCL");
        }

        private static bool Present(SSAEngineIndication[] group, int i) => group != null && i < group.Length && group[i].Count > 0;

        private void Engines(SSAGlCanvas c, in SSAEicasModel m)
        {
            c.Text(16, 26, m.ThrustMode, 28, Green);
            c.Number(120, 26, m.Limit, 28, Green, -1, prefix: "LIM ", suffix: "%");
            c.Number(470, 26, m.Twr, 28, White, -1, 2, prefix: "TWR ");
            if (m.Vacuum) c.Text(EngineRight, 26, "VAC", 28, White, 1);
            else c.Number(EngineRight, 26, m.Sat, 28, White, prefix: "SAT ", suffix: "°C");

            SSAEngineIndication[] dials = m.DialRockets ? m.Rockets : m.Engines;
            bool any = false, flow = false, isp = false;
            for (int i = 0; i < 3; i++)
            {
                if (!Present(dials, i)) continue;
                any = true;
                float x = GroupX[i];
                SSAEngineIndication e = dials[i];
                // group number (big) + engine count, then the mode tag (current cycle of a multimode engine)
                Color number = e.Fail ? Amber : e.Active ? White : Grey;
                if (e.Count > 1)
                {
                    c.Text(x - 4, 62, GroupDigit[i], 34, number, 1);
                    c.Number(x + 2, 66, e.Count, 22, Grey, -1, prefix: "×");
                }
                else c.Text(x, 62, GroupDigit[i], 34, number, 0);
                string tag = m.DialRockets ? (e.Selected && !e.Active ? "SEL" : "RKT") : e.Mode ?? e.Type;
                bool air = tag == "AIR";
                Color tagColor = !e.Active ? Grey : air ? Green : White;
                float tagWidth = 15 * tag.Length + 16;
                c.Box(x - tagWidth / 2, 86, x + tagWidth / 2, 112, tagColor, 4);
                c.Text(x, 99, tag, 22, tagColor, 0);
                Dial(c, P(x, ThrustY), ThrustR, e.Thrust, e.Active, false, e.Command, e.Limit);
                Dial(c, P(x, TempY), TempR, e.Temp, e.Active, true, 0, 0);
                if (e.HasFlow) c.Number(x, FlowY, e.Flow, 28, e.Active ? White : Grey, 0, 2);
                if (e.HasIsp) c.Number(x, IspY, e.Isp, 28, e.Active ? White : Grey, 0);
                flow |= e.HasFlow;
                isp |= e.HasIsp;
            }
            if (any)
            {
                c.Text(LabelX, ThrustY + 34, "THRUST", 22, Cyan);
                c.Text(LabelX, ThrustY + 60, "%", 22, Cyan);
                c.Text(LabelX, TempY + 20, "TEMP %", 22, Cyan);
                if (flow) c.Text(LabelX, FlowY, "FF KG/S", 22, Cyan);
                if (isp) c.Text(LabelX, IspY, "ISP S", 22, Cyan);
            }
            if (!m.DialRockets) Rockets(c, in m);
        }

        /// <summary>Compact rocket strip under the lever engines: state + thrust, fuel flow per L / C / R group.</summary>
        private static void Rockets(SSAGlCanvas c, in SSAEicasModel m)
        {
            bool any = false, burning = false;
            for (int i = 0; i < 3; i++)
            {
                any |= Present(m.Rockets, i);
                burning |= Present(m.Rockets, i) && m.Rockets[i].Active && m.Rockets[i].HasFlow;
            }
            if (!any) return;
            c.Line(Left, RocketTop, EngineRight, RocketTop, Separator);
            c.Text(LabelX, RocketY1, "RKT", 22, Cyan);
            c.Text(LabelX + 56, RocketY1, m.RocketArm ? "ARM" : "SAFE", 22, m.RocketArm ? White : Grey);
            if (burning) c.Text(LabelX, RocketY2, "FF KG/S", 22, Cyan);
            for (int i = 0; i < 3; i++)
            {
                if (!Present(m.Rockets, i)) continue;
                SSAEngineIndication r = m.Rockets[i];
                float x = GroupX[i];
                string state = r.Fail ? "FAIL" : r.Active ? "IGN" : "OFF";
                Color color = r.Fail ? Amber : r.Active ? Green : Grey;
                c.Text(x - 58, RocketY1, GroupDigit[i], 22, Grey, 0);
                c.Text(x - 40, RocketY1, state, 28, color);
                if (r.Active) c.Number(x + 92, RocketY1, r.Thrust, 28, White, suffix: "%");
                if (r.Selected) c.Text(x - 58, RocketY2, "SEL", 22, White);
                if (r.Count > 1) c.Number(r.Selected ? x - 8 : x - 40, RocketY2, r.Count, 22, Grey, -1, prefix: "×");
                if (r.HasFlow && r.Active) c.Number(x + 92, RocketY2, r.Flow, 28, White, 1, 2);
            }
        }

        private static float Angle(float value) => 180 + 2.1f * Mathf.Clamp(value, 0, 110);

        private static void Dial(SSAGlCanvas c, Vector2 p, float radius, float value, bool active, bool thermal, float command, float limit)
        {
            Color color = thermal && value >= 100 ? Red : thermal && value >= 85 ? Amber : active ? White : Grey;
            Color scale = active ? White : Dim;
            float a = Angle(value);
            if (value > 0) c.Sector(p, radius - 2, 180, a, color == Red ? SectorRed : color == Amber ? SectorAmber : SectorNormal);
            c.Arc(p, radius, 180, 390, scale, segments: 48);
            for (int i = 0; i <= 100; i += 10)
            {
                float mark = Angle(i);
                c.Line(Polar(p, radius, mark), Polar(p, radius - (i % 50 == 0 ? 14 : 8), mark), scale);
            }
            if (thermal)
            {
                Tick(c, p, radius - 2, radius + 12, 85, Amber, 4);
                Tick(c, p, radius - 2, radius + 14, 100, Red, 5);
            }
            else if (active)
            {
                if (Mathf.Abs(value - command) > .05f)
                    c.Arc(p, radius + 8, Mathf.Min(a, Angle(command)), Mathf.Max(a, Angle(command)), White, segments: 28);
                Tick(c, p, radius + 2, radius + 18, limit, Green, 4);
            }
            c.Line(p, Polar(p, radius - 4, a), color, 4);
            int size = thermal ? 28 : radius > 85 ? 34 : 28;
            int digits = (value >= 99.95f ? 3 : value >= 9.95f ? 2 : 1) + (thermal ? 0 : 1);
            float w = .62f * size * digits + (thermal ? 0 : .3f * size) + 14;
            float x = p.x + 6, y = p.y - radius * .55f - size * .75f;
            c.Rect(x, y, x + w, y + size * 1.3f, Black);
            c.Box(x, y, x + w, y + size * 1.3f, color);
            c.Number(x + w - 6, y + size * .65f, value, size, color, decimals: thermal ? 0 : 1);
        }

        private static void Tick(SSAGlCanvas c, Vector2 p, float from, float to, float value, Color color, float width) =>
            c.Line(Polar(p, from, Angle(value)), Polar(p, to, Angle(value)), color, width);

        private static void Fuel(SSAGlCanvas c, in SSAEicasModel m)
        {
            c.Line(Left, FuelTop, EngineRight, FuelTop, Separator);
            if (m.FuelCount <= 0) return;
            int visible = Math.Min(6, m.FuelCount - m.FuelOffset);
            c.Text(16, 648, "FUEL T", 22, Cyan);
            for (int i = 0; i < visible; i++)
            {
                float x = 140 + i % 3 * 220, y = i < 3 ? 648 : 686;
                SSAFuelIndication fuel = m.Fuel[m.FuelOffset + i];
                c.Text(x, y, fuel.Name, 22, Cyan, maxWidth: 91);
                c.Number(x + 170, y, fuel.Tonnes, 28, White, decimals: fuel.Name == "MONO" || fuel.Tonnes < .1 ? 2 : 1);
            }
            if (m.FuelCount > 6)
            {
                c.Number(16, 686, m.FuelOffset / 6 + 1, 22, Grey, -1, suffix: "/");
                c.Number(40, 686, (m.FuelCount + 5) / 6, 22, Grey, -1);
            }
            float total = visible > 3 ? 728 : 700;
            c.Text(16, total, "TOTAL", 22, Cyan);
            c.Number(276, total, m.FuelTotal, 34, White, decimals: 1);
            c.Text(360, total, "ENDUR", 22, Cyan);
            if (double.IsNaN(m.Endurance)) c.Text(EngineRight, total, "---", 34, White, 1);
            else c.Duration(EngineRight, total, m.Endurance, m.Endurance >= 36000 ? 28 : 34, White, hours: true);
        }

        private static void Systems(SSAGlCanvas c, in SSAEicasModel m)
        {
            c.Line(818, 8, 818, 752, Separator);
            int offset = Mathf.Clamp(m.CasOffset, 0, Mathf.Max(0, m.CasCount - 1));
            bool overflow = offset > 0 || m.CasCount > CasRows;
            int visible = Math.Min(m.CasCount - offset, overflow ? CasRows - 1 : CasRows);
            for (int i = 0; i < visible; i++)
            {
                SSACasMessage entry = m.Cas[offset + i];
                bool advisory = entry.Level == SSACasLevel.Advisory;
                Color color = entry.Level == SSACasLevel.Warning ? Red : entry.Level == SSACasLevel.Memo ? White : Amber;
                c.Text(CasLeft + (advisory ? 28 : 0), 26 + i * 40, entry.Text, 30, color,
                    maxWidth: Right - CasLeft - (advisory ? 28 : 0));
            }
            if (overflow)
            {
                float y = 26 + (CasRows - 1) * 40;
                if (offset > 0) c.Number(CasLeft, y, offset, 22, Grey, -1, prefix: "↑ ");
                int remaining = m.CasCount - offset - visible;
                if (remaining > 0) c.Number(Right, y, remaining, 22, Grey, prefix: "↓ ", suffix: " MORE");
            }

            c.Line(CasLeft, 336, Right, 336, Separator);
            if (m.HasAirSystem) Air(c, in m);
            c.Line(CasLeft, 448, Right, 448, Separator);
            c.Text(CasLeft, 470, "HEAT", 22, Cyan);
            c.Text(CasLeft + 100, 470, "SKIN", 22, Cyan);
            c.Number(CasLeft + 240, 470, m.Skin, 28, HeatColor(m.Skin), suffix: "%");
            c.Text(CasLeft + 270, 470, "INT", 22, Cyan);
            c.Number(Right, 470, m.InternalHeat, 28, HeatColor(m.InternalHeat), suffix: "%");
            if (m.Hottest != null)
            {
                c.Text(CasLeft + 100, 504, "HOT", 22, Cyan);
                c.Text(Right, 504, m.Hottest, 22, White, 1, 265);
            }
            if (!double.IsNaN(m.Electric))
            {
                c.Text(CasLeft, 538, "ELEC", 22, Cyan);
                c.Number(CasLeft + 240, 538, m.Electric, 28, m.Electric < 12 ? Red : m.Electric < 20 ? Amber : White, suffix: "%");
                c.Number(Right, 538, m.ElectricRate, 28, m.ElectricRateCaution ? Amber : Grey, decimals: 1, suffix: " /S", sign: true);
            }
            c.Line(CasLeft, 564, Right, 564, Separator);
            if (m.Gear.Present != 0)
            {
                c.Text(CasLeft + 90, 590, "GEAR", 22, Cyan, 0);
                Gear(c, CasLeft + 90, 610, 31, 50, 28, 40, 26, m.Gear);
            }
            if (m.Flaps >= 0)
            {
                c.Text(CasLeft + 230, 590, "FLAPS", 22, Cyan);
                if (m.Flaps == 0) c.Text(Right - 10, 590, "UP", 28, White, 1);
                else c.Number(Right - 10, 590, m.Flaps, 28, Green);
                Flaps(c, CasLeft + 230, Right - 10, 654, m.Flaps);
            }
        }

        private static Color HeatColor(float value) => value >= 100 ? Red : value >= 85 ? Amber : White;

        private static void Air(SSAGlCanvas c, in SSAEicasModel m)
        {
            c.Text(CasLeft, 360, "INTAKE AIR", 22, Cyan);
            Color airColor = m.Air <= 0 ? Grey : m.Air < 100 ? Amber : White;
            c.Number(Right - 110, 360, m.Air, 30, airColor, suffix: "%");
            if (Mathf.Abs(m.AirTrend) >= .05f)
                c.Number(Right, 360, Mathf.Abs(m.AirTrend), 22, m.AirTrend < 0 ? Amber : Green,
                    decimals: 1, prefix: m.AirTrend < 0 ? "↓" : "↑", suffix: "/S");
            const float x0 = CasLeft + 2, x1 = Right - 2, y = 382, middle = (x0 + x1) / 2;
            c.Rect(x0, y, x1, y + 18, Bar);
            c.Box(x0, y, x1, y + 18, Grey);
            float filled = Mathf.Lerp(x0 + 3, x1 - 3, m.Air / 200);
            if (m.Air > 0) c.Rect(x0 + 3, y + 3, filled, y + 15, m.Air < 100 ? BarAmber : BarGreen);
            c.Line(middle, y - 5, middle, y + 23, White);
            c.Text(middle, y + 44, "100%", 22, Grey, 0);
            if (!m.AirAvailable) c.Text(CasLeft, y + 44, "NO AIR", 22, Grey);
            else if (m.AirModeAvailable) c.Text(Right, y + 44, "AIR MODE AVAIL", 22, Green, 1);
            else if (m.Air > 100 && m.Air < 130 && m.AirTrend < -.05f)
                c.Duration(Right, y + 44, Math.Ceiling((m.Air - 100) / -m.AirTrend), 22, Amber, 1, "100% IN ");
        }
    }
}
