using System;
using System.Globalization;
using UnityEngine;
using static SSAAvionics.SSADisplayStyle;
using static SSAAvionics.SSAGlCanvas;

namespace SSAAvionics
{
    // DU6 uses the same resources, engine groups and colours as the centre EICAS.
    internal sealed class SSASystemView
    {
        internal int Page, Offset, Group, RollMode, RcsMode;
        internal double Left, Right, Forward, Aft, Center, CgX, CgZ, Mass, Reserve = 20;
        internal double Amount, Capacity, NodeDv, Seconds, Speed, Pressure, Pitch, Roll, Yaw, Alpha, Beta, Bank, CmdA, CmdB, Rate;
        internal bool RcsOnly, Active, Rcs, Jets, Limited, Balance, Cells, APU, Solar;
        internal string Target, Owner;
        internal SSAEicasModel Engine;
        internal static readonly string[] Pages = { "FUEL QTY", "FEED", "PLAN", "BALANCE", "THERMAL", "ELECTRICAL", "FLT CONTROLS", "ENTRY" };
        static readonly string[] Keys = { "QTY", "FEED", "PLAN", "BAL" };
        static readonly string[] More = { "MORE > TEMP", "MORE > ELEC", "MORE > F/CTL", "MORE > ENTRY" };
        static readonly Color Rail = Rgb(53, 65, 77), Fill = Rgb(30, 128, 82), Pale = Rgb(190, 207, 222),
            Airframe = Rgb(27, 42, 55), Outline = Rgb(115, 149, 174), Burn = Rgb(145, 64, 155);

        internal void Select(int k)
        {
            if (k >= 1 && k <= 4) Page = k - 1;
            else if (k == 5) Page = Page < 4 || Page == 7 ? 4 : Page + 1;
            else if (k == 6)
            {
                if (Page == 4) Group = (Group + 1) % 6;
                else if (Page == 2) Reserve = (Reserve + 5) % 55;
                else if (Page <= 1 && Engine.FuelCount > 6) Offset = Offset + 6 >= Engine.FuelCount ? 0 : Offset + 6;
                else Page = 0;
            }
        }

        static bool Valid(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        internal static string N(double x, string f = "0.0") => Valid(x) ? x.ToString(f, CultureInfo.InvariantCulture) : "--";
        internal static string Time(double s) => s >= 0 && s < 36000000 ?
            ((int)(s / 3600)).ToString("00") + ":" + ((int)(s / 60) % 60).ToString("00") + ":" + ((int)s % 60).ToString("00") : "--:--:--";
        static string Unit(double x, string suffix, string f = "0.0") => Valid(x) ? N(x, f) + suffix : "--";
        static double Free(SSAFuelIndication f) => Math.Max(0, f.Tonnes - f.Locked);
        static double Percent(double amount, double capacity) => capacity > 0 ? 100 * amount / capacity : double.NaN;
        static float Scale(double pct) => Valid(pct) ? Mathf.Clamp01((float)(pct / 100)) : 0;

        double Endurance(out int first)
        {
            double time = double.PositiveInfinity;
            first = -1;
            for (int i = 0; i < Engine.FuelCount; i++)
            {
                var f = Engine.Fuel[i];
                if (!(f.Rate > 1e-9 && f.Capacity > 0)) continue;
                double t = Math.Max(0, Free(f) - f.Capacity * Reserve * .01) / f.Rate;
                if (t < time) { time = t; first = i; }
            }
            return time;
        }
        internal double UsableTime() => Endurance(out _);

        // Only propellants requested by the current engine group can constrain this burn.
        // A negative projection is a deficit, never a wrapped or negative length bar.
        internal double After(SSAFuelIndication f) =>
            !RcsOnly && NodeDv > 0 && Seconds > 0 && Valid(Seconds) && f.Demand > 0 ?
            Percent(Free(f) - f.Demand * Seconds, f.Capacity) : double.NaN;

        static void Text(SSAGlCanvas c, float x, float y, string s, int size, Color color, float max = 380, int anchor = -1)
        {
            if (string.IsNullOrEmpty(s)) s = "--";
            // Keep units and signs on long numbers. Long user supplied names stay readable.
            if (size * s.Length > max)
            {
                float w = c.Measure(s, size);
                if (w > max) size = Math.Max(20, (int)(size * max / w));
            }
            c.Text(x, y, s, size, color, anchor, max);
        }
        static void Pair(SSAGlCanvas c, float x, float right, float y, string label, string value, Color color, int size = 33)
        {
            float split = x + (right - x) * .44f;
            Text(c, x, y, label, 24, Pale, split - x);
            Text(c, right, y, value, size, color, right - split - 9, 1);
        }
        static void Rule(SSAGlCanvas c, float x, float y, float right) => c.Line(x, y, right, y, Separator, 2);
        static void Mark(SSAGlCanvas c, float x, float y, Color color, int dir = 1)
        {
            c.Triangle(P(x, y), P(x - 11, y - 14 * dir), P(x + 11, y - 14 * dir), color);
        }
        static void Zone(SSAGlCanvas c, float x, float y, float right, string label, string value, Color color, int size = 48)
        {
            Text(c, x, y, label, 25, Pale, right - x);
            Text(c, x, y + 54, value, size, color, right - x);
        }
        internal void Draw(SSAGlCanvas c)
        {
            Text(c, 30, 38, Pages[Page], 40, Cyan, 423);
            Text(c, 640, 38, "MASS   " + Unit(Mass, " t"), 28, White, 335, 0);
            Text(c, 1249, 38, Engine.ThrustMode, 29, Green, 368, 1);
            Rule(c, 22, 76, 1258);
            switch (Page)
            {
                case 0: case 1: Fuel(c); break;
                case 2: Plan(c); break;
                case 3: Distribution(c); break;
                case 4: Thermal(c); break;
                case 5: Electrical(c); break;
                case 6: Controls(c); break;
                case 7: Entry(c); break;
            }
            KeyStrip(c);
            int selected = Math.Min(Page, 4);
            float left = (selected + .5f) * 1280 / 6;
            c.Line(left - 71, 760, left + 71, 760, Cyan, 5);
            for (int i = 0; i < 4; i++)
                Text(c, (i + .5f) * 1280 / 6, 781, Keys[i], 25, i == selected ? Cyan : Key, 192, 0);
            Text(c, 960, 781, More[Page < 4 ? 0 : (Page + 1) % 4], 22, selected == 4 ? Cyan : Key, 194, 0);
            if (Page != 0 || Engine.FuelCount > 6)
                Softkey(c, 5, Page == 4 ? "ENGINE" : Page == 2 ? "RES +" : Page <= 1 && Engine.FuelCount > 6 ? "NEXT" : "QTY");
        }

        // All three fuel pages use the same percentage scale. The reserve references full tank capacity.
        void Tank(SSAGlCanvas c, float x, float y, float w, float h, double now, double locked, double after = double.NaN)
        {
            float end = x + w * Scale(now), free = x + w * Scale(now - locked);
            float mark = x + w * Scale(Reserve), top = y - h, bottom = y + h;
            bool predicted = Valid(after);
            float finish = predicted ? x + w * Scale(after) : free;
            bool low = (predicted ? after : now - locked) < Reserve;
            c.Rect(x, top, x + w, bottom, Rail);
            if (finish > x) c.Rect(x, top, finish, bottom, low ? Amber : Fill);
            if (free > finish) c.Rect(finish, top, free, bottom, Burn);
            if (end > free)
            {
                c.Rect(free, top, end, bottom, Grey);
                for (float a = free; a + 9 < end; a += 12) c.Line(a, bottom, a + 9, top, Tape, 4);
            }
            for (int k = 1; k <= 3; k++)
            {
                float x0 = x + w * k / 4;
                c.Line(x0, bottom - 9, x0, bottom, Pale, 2);
            }
            if (Valid(now)) c.Line(free, top - 2, free, bottom + 2, White, 4);
            if (predicted) Mark(c, finish, bottom + 1, low ? Amber : Magenta, -1);
            c.Line(mark, top - 3, mark, bottom + 2, Cyan, 4);
            if (h < 10)
                c.Triangle(P(mark, top), P(mark - 8, top - 9), P(mark + 8, top - 9), Cyan);
            else Mark(c, mark, top - 2, Cyan);
        }

        void Fuel(SSAGlCanvas c)
        {
            bool qty = Page == 0;
            int n = Engine.FuelCount;
            if (Offset >= n) Offset = 0;
            int shown = Math.Min(6, n - Offset);
            double t = Endurance(out int first);
            double locked = 0, flow = 0;
            for (int i = 0; i < n; i++) { locked += Engine.Fuel[i].Locked; flow += Engine.Fuel[i].Rate; }
            c.Line(864, 101, 864, 729, Separator, 2);
            Text(c, 31, 119, qty ? "TANK LEVEL" : "AVAILABLE", 26, Pale);
            if (qty)
            {
                Text(c, 573, 119, "MASS / CAP   t", 24, Pale, 260, 1);
                Text(c, 828, 119, "UNITS", 24, Pale, 216, 1);
            }
            else
            {
                Text(c, 384, 119, "LOCKED  kg", 24, Pale, 164, 1);
                Text(c, 583, 119, "FLOW  kg/s", 24, Pale, 183, 1);
                Text(c, 829, 119, "TO EMPTY", 24, Pale, 218, 1);
            }
            Rule(c, 30, 148, 831);
            if (shown == 0) Text(c, 428, 392, "NO PROPELLANT DATA", 34, Grey, 742, 0);
            float spacing = 495f / Math.Max(3, shown);
            bool roomy = shown <= 4;
            for (int i = 0; i < shown; i++)
            {
                var f = Engine.Fuel[Offset + i];
                float y = 150 + spacing * (i + (roomy ? .33f : .27f));
                double free = Percent(Free(f), f.Capacity), level = Percent(f.Tonnes, f.Capacity);
                bool low = free < Reserve;
                Text(c, 32, y, f.Name, roomy ? 37 : 30, White, qty ? 143 : 105);
                if (qty)
                {
                    Text(c, 309, y, Unit(level, "%"), roomy ? 40 : 30, low ? Amber : White, 131, 1);
                    Text(c, 573, y, N(f.Tonnes, "0.000") + " / " + N(f.Capacity, "0.000"), 29, White, 248, 1);
                    Text(c, 828, y, N(f.Units, "0.#"), 31, Pale, 231, 1);
                }
                else
                {
                    Text(c, 242, y, Unit(free, "%"), 30, low ? Amber : White, 99, 1);
                    Text(c, 384, y, N(f.Locked * 1000), 28, f.Locked > 0 ? White : Grey, 128, 1);
                    Text(c, 583, y, N(f.Rate * 1000, "0.000"), 31, f.Rate > 0 ? Green : Grey, 174, 1);
                    Text(c, 829, y, f.Rate > 1e-9 ? Time(Free(f) / f.Rate) : "IDLE", 32, f.Rate > 0 ? White : Grey, 220, 1);
                }
                Tank(c, 36, y + spacing * (roomy ? .40f : .47f), 788, roomy ? 15 : 8, level, Percent(f.Locked, f.Capacity));
            }
            Rule(c, 30, 655, 831);
            Mark(c, 46, 708, Cyan);
            Text(c, 69, 702, "RESERVE  " + Reserve + "%", 26, Cyan);
            c.Rect(353, 691, 395, 712, Grey);
            for (int i = 0; i < 3; i++) c.Line(355 + 13 * i, 712, 364 + 13 * i, 691, Tape, 4);
            Text(c, 409, 702, "LOCKED", 24, Pale);
            Text(c, 829, 702, n > 6 ? (Offset / 6 + 1) + " / " + ((n + 5) / 6) : qty ? "ALL TANKS" : "ENGINE FLOW", 24, Grey, 238, 1);

            Zone(c, 898, 122, 1249, qty ? "TOTAL ON BOARD" : "ENGINE FLOW",
                 n == 0 ? "--" : qty ? Unit(Engine.FuelTotal, " t", "0.000") : Unit(flow * 1000, " kg/s", "0.000"), White, 54);
            Pair(c, 898, 1248, 258, "UNLOCKED", n > 0 ? Unit(Math.Max(0, Engine.FuelTotal - locked), " t", "0.000") : "--", White, 30);
            Pair(c, 898, 1248, 312, "LOCKED", n > 0 ? Unit(locked * 1000, " kg") : "--", locked > 0 ? White : Grey, 30);
            Rule(c, 898, 359, 1248);
            Zone(c, 898, 411, 1248, "TO RESERVE", Time(t), t == 0 ? Amber : first >= 0 ? White : Grey, 58);
            Pair(c, 898, 1248, 548, "LIMITING", first < 0 ? "--" : Engine.Fuel[first].Name, t == 0 ? Amber : Cyan);
            Rule(c, 898, 595, 1248);
            bool below = first >= 0 && Free(Engine.Fuel[first]) < Reserve * .01 * Engine.Fuel[first].Capacity;
            string basis = first < 0 ? (n == 0 ? "NO DATA" : "NO ENGINE FLOW") :
                below ? "BELOW RESERVE" : t == 0 ? "AT RESERVE" : "AT CURRENT FLOW";
            Text(c, 898, 646, basis, 27, t == 0 ? Amber : Pale, 350);
            Text(c, 898, 703, qty ? "UNLOCKED FUEL ONLY" : "EXCL RCS PULSES", 23, Grey, 350);
        }

        // Order the three smallest reserve margins without rearranging the tank list on QTY.
        readonly int[] limiting = new int[3];
        double Rank(int index, bool predict)
        {
            var f = Engine.Fuel[index];
            return predict ? After(f) : Percent(Free(f), f.Capacity);
        }
        int RankFuels(bool predict)
        {
            int count = 0;
            for (int i = 0; i < Engine.FuelCount; i++)
            {
                double pct = Rank(i, predict);
                if (!Valid(pct)) continue;
                int k = Math.Min(count++, limiting.Length);
                while (k > 0 && pct < Rank(limiting[k - 1], predict))
                {
                    if (k < limiting.Length) limiting[k] = limiting[k - 1];
                    --k;
                }
                if (k < limiting.Length) limiting[k] = i;
            }
            return count;
        }

        void Plan(SSAGlCanvas c)
        {
            bool node = NodeDv > 0, predict = node && !RcsOnly && Seconds > 0 && Valid(Seconds);
            int count = RankFuels(predict);
            if (count == 0 && predict) { predict = false; count = RankFuels(false); }
            double min = count > 0 ? Rank(limiting[0], predict) : double.NaN;
            bool shortfall = min < Reserve;
            Text(c, 30, 119, predict ? "AFTER BURN" : "AVAILABLE NOW", 28, Cyan, 312);
            Text(c, 809, 119, count > 3 ? "3 LOWEST OF " + count : "UNLOCKED / CAPACITY", 23, Pale, 432, 1);
            Rule(c, 30, 149, 808);
            for (int i = 0; i < Math.Min(3, count); i++)
            {
                var f = Engine.Fuel[limiting[i]];
                float y = 302 + (i - (Math.Min(3, count) - 1) * .5f) * (count == 2 ? 153 : 113);
                double now = Percent(Free(f), f.Capacity), after = Rank(limiting[i], predict);
                Text(c, 32, y, f.Name, 33, White, 200);
                if (predict)
                {
                    Text(c, 393, y, Unit(now, "%"), 30, Pale, 143, 1);
                    c.Line(416, y, 463, y, Pale, 3);
                    c.Line(451, y - 10, 463, y, Pale, 3);
                    c.Line(451, y + 10, 463, y, Pale, 3);
                }
                Text(c, 618, y, after < 0 ? "SHORT" : Unit(after, "%"), 37, after < Reserve ? Amber : White, 139, 1);
                Text(c, 810, y, Unit(after - Reserve, " pts", "+0.0;-0.0;0.0"), 26, after < Reserve ? Amber : Green, 178, 1);
                Tank(c, 36, y + 43, 765, 12, now, 0, predict ? after : double.NaN);
            }
            if (count == 0) Text(c, 417, 319, "NO PROPELLANT DATA", 32, Grey, 697, 0);
            Mark(c, 45, 544, Cyan);
            Text(c, 70, 538, "RESERVE  " + Reserve + "%", 25, Cyan);
            if (predict)
            {
                c.Rect(361, 528, 402, 549, Burn);
                Text(c, 419, 538, "BURN", 24, Pale);
            }
            Text(c, 810, 538, "MARGIN", 24, Pale, 219, 1);
            c.Line(841, 101, 841, 557, Separator, 2);
            Text(c, 878, 119, "NEXT NODE", 27, Cyan);
            Text(c, 1249, 119, node ? "ΔV" : "NONE", 26, node ? Pale : Grey, 175, 1);
            Text(c, 876, 185, node ? Unit(NodeDv, " m/s", "0.00") : "--", 52, node ? White : Grey, 374);
            Pair(c, 877, 1248, 254, "BURN", !node ? "--" : RcsOnly ? "RCS ONLY" : Unit(Seconds, " s"), White, 30);
            Pair(c, 877, 1248, 314, "PROP EST", node && !RcsOnly ? Unit(Amount, " t", "0.000") : "--", White, 30);
            Pair(c, 877, 1248, 374, "TARGET", Target, White, 29);
            Rule(c, 876, 419, 1249);
            string status = !node ? "NO NODE" : RcsOnly ? "RCS ONLY" : !predict ? "NO BURN DATA" :
                min < 0 ? "INSUFFICIENT" : shortfall ? "BELOW RESERVE" : min == Reserve ? "AT RESERVE" : "ABOVE RESERVE";
            Color state = !predict ? Grey : shortfall ? Amber : Green;
            Text(c, 876, 466, status, 29, state, 375);
            string detail = "CURRENT LEVELS";
            if (predict)
            {
                var fuel = Engine.Fuel[limiting[0]];
                double marginKg = (min - (min < 0 ? 0 : Reserve)) * fuel.Capacity * 10;
                detail = fuel.Name + "   " + Unit(marginKg, " kg", "+0.0;-0.0;0.0");
            }
            Text(c, 876, 525, detail, 37, state, 375);
            double t = Endurance(out int first);
            Rule(c, 26, 582, 1254);
            Zone(c, 30, 628, 432, first >= 0 ? "TO RESERVE   /   " + Engine.Fuel[first].Name : "TO RESERVE",
                first < 0 && Engine.FuelCount > 0 ? "NO FLOW" : Time(t), t == 0 ? Amber : first < 0 ? Grey : White, 43);
            Zone(c, 465, 628, 858, "RANGE AT CURRENT GS", !Engine.Vacuum && Speed > 5 ? Unit(t * Speed / 1000, " km") : "--", White, 43);
            Zone(c, 910, 628, 1248, "AIR SUPPLY", Engine.HasAirSystem ? Unit(Engine.Air, "%", "0") : "--", White, 43);
        }

        // Fixed schematic. The lateral and longitudinal groupings are independent sums.
        static readonly Vector2[] Half = { P(0,-218),P(13,-202),P(24,-170),P(30,-87),P(58,-54),
            P(73,-46),P(77,-50),P(91,-47),P(97,-30),P(233,72),P(244,60),P(248,68),P(247,113),
            P(237,110),P(98,118),P(94,137),P(72,137),P(65,117),P(33,120),P(28,144),P(100,189),
            P(100,204),P(18,194),P(10,214),P(0,214) };
        static void Aircraft(SSAGlCanvas c, Vector2 origin)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 prev = origin + Half[0];
                for (int i = 1; i < Half.Length; i++)
                {
                    Vector2 pt = origin + P(side * Half[i].x, Half[i].y);
                    c.Triangle(origin + P(0, 76), prev, pt, Airframe);
                    prev = pt;
                }
                prev = origin + Half[0];
                for (int i = 1; i < Half.Length; i++)
                {
                    Vector2 pt = origin + P(side * Half[i].x, Half[i].y);
                    c.Line(prev, pt, Outline, 3);
                    prev = pt;
                }
                c.Line(origin + P(side * 30, -87), origin + P(side * 30, 128), Outline, 2);
                c.Line(origin + P(side * 93, -36), origin + P(side * 93, 115), Rail, 3);
            }
        }
        void Distribution(SSAGlCanvas c)
        {
            Aircraft(c, P(395, 407));
            Text(c, 395, 118, "FWD", 24, Pale, 160, 0);
            Text(c, 395, 161, Unit(Forward, " t", "0.000"), 34, White, 269, 0);
            Text(c, 395, 664, Unit(Aft, " t", "0.000"), 34, White, 269, 0);
            Text(c, 395, 707, "AFT", 24, Pale, 160, 0);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = 395 + side * 261;
                Text(c, x, 288, side < 0 ? "LEFT" : "RIGHT", 26, Pale, 196, 0);
                Text(c, x, 340, Unit(side < 0 ? Left : Right, " t", "0.000"), 38, White, 226, 0);
                c.Line(x, 379, x, 407, Cyan, 2);
                c.Line(x, 407, x - side * 111, 480, Cyan, 2);
                c.Circle(P(x - side * 111, 480), 6, Cyan, 4);
            }
            c.RoundRect(294, 413, 496, 496, 12, Airframe);
            Text(c, 395, 432, "CENTRE", 24, Pale, 190, 0);
            Text(c, 395, 475, Unit(Center, " t", "0.000"), 33, White, 194, 0);
            c.Line(789, 100, 789, 725, Separator, 2);
            double diff = Right - Left;
            Zone(c, 825, 126, 1249, "LATERAL DIFFERENCE", Math.Abs(diff) < .00005 ? "0.0 kg" :
                (diff < 0 ? "L   " : "R   ") + Unit(Math.Abs(diff) * 1000, " kg"), White, 48);
            double wings = Left + Right;
            if (wings > 0)
            {
                float p = 832 + 410 * (float)(Left / wings);
                c.Rect(832, 242, p, 266, Fill);
                c.Rect(p, 242, 1242, 266, Outline);
                c.Line(1037, 234, 1037, 275, White, 3);
                Mark(c, p, 241, Cyan);
            }
            Text(c, 831, 301, "L   " + Unit(Percent(Left, wings), "%"), 26, Pale);
            Text(c, 1243, 301, Unit(Percent(Right, wings), "%") + "   R", 26, Pale, 175, 1);
            Pair(c, 826, 1247, 373, "L/R BAL", Balance ? "ON" : "OFF", Balance ? Green : White);
            Rule(c, 825, 418, 1249);
            Text(c, 825, 467, "CG FROM ROOT", 26, Cyan);
            Pair(c, 825, 1249, 531, CgX < 0 ? "LEFT" : "RIGHT", Unit(Math.Abs(CgX), " m", "0.000"), White);
            Pair(c, 825, 1249, 600, CgZ < 0 ? "AFT" : "FWD", Unit(Math.Abs(CgZ), " m", "0.000"), White);
            Text(c, 825, 691, "FWD / AFT SPLIT AT CG", 25, Grey, 425);
        }

        static Color Temperature(double pct) => pct >= 100 ? Red : pct > 85 ? Amber : Green;

        static void HeatDial(SSAGlCanvas c, float x, string title, double pct)
        {
            var center = P(x, 294);
            float angle = -205 + 230 * Scale(pct);
            Color color = Temperature(pct);
            // Concentric sectors leave a continuous face, even at a small on-screen size.
            c.Sector(center, 150, -205, 25, Rail, 64);
            if (Valid(pct)) c.Sector(center, 150, -205, angle, pct > 85 ? color : Fill, 64);
            c.Sector(center, 131, -205, 25, Background, 64);
            c.Arc(center, 157, -9.5f, 25, Amber, 5);
            for (int i = 0; i <= 10; i++)
            {
                float a = -205 + i * 23;
                c.Line(Polar(center, i % 5 == 0 ? 120 : 132, a), Polar(center, 150, a), i == 10 ? Red : Pale, i % 5 == 0 ? 4 : 2);
            }
            if (Valid(pct))
            {
                c.Line(Polar(center, 111, angle), Polar(center, 158, angle), White, 6);
                c.Triangle(Polar(center, 110, angle), Polar(center, 131, angle - 5), Polar(center, 131, angle + 5), White);
            }
            Text(c, x, 236, title, 25, Cyan, 176, 0);
            Text(c, x, 297, Unit(pct, "%"), 47, pct > 85 ? color : Valid(pct) ? White : Grey, 198, 0);
            Text(c, x - 115, 389, "0", 22, Grey, 65, 0);
            Text(c, x + 115, 389, "100", 22, Grey, 65, 0);
        }

        void Thermal(SSAGlCanvas c)
        {
            var group = Group < 3 ? Engine.Engines : Engine.Rockets;
            int slot = Group % 3;
            var e = group != null && group.Length > slot ? group[slot] : default;
            bool fitted = e.Count > 0;
            string id = (Group < 3 ? "ENG " : "RKT ") + (slot + 1);
            HeatDial(c, 225, "PEAK SKIN", Engine.Skin);
            HeatDial(c, 640, "PEAK CORE", Engine.InternalHeat);
            HeatDial(c, 1055, id, fitted ? e.Temp : double.NaN);
            Rule(c, 28, 425, 1252);
            Text(c, 31, 477, "HOTTEST PART", 25, Pale);
            Text(c, 32, 539, Engine.Hottest, 37, White, 556);
            Pair(c, 32, 584, 637, "SAT", Engine.Vacuum ? "VACUUM" : Unit(Engine.Sat, "°C"), White);
            c.Line(625, 454, 625, 719, Separator, 2);
            Text(c, 662, 477, id + "    " + (fitted ? e.Name : "NOT FITTED"), 29, Cyan, 585);
            Pair(c, 662, 1248, 539, "MODE", fitted ? e.Mode : "--", White);
            Pair(c, 662, 1248, 592, "THRUST", fitted ? Unit(e.Thrust, "%") : "--", White);
            Pair(c, 662, 1248, 645, "FLOW", fitted ? Unit(e.Flow, " kg/s", "0.000") : "--", White);
            Pair(c, 662, 1248, 698, "ISP", e.Isp > 0 ? Unit(e.Isp, " s", "0") : "--", White);
        }

        void Electrical(SSAGlCanvas c)
        {
            double pct = Engine.Electric, rate = Engine.ElectricRate;
            bool valid = Capacity > 0 && Valid(pct), drain = rate < -.01, charge = rate > .01;
            bool caution = Engine.ElectricRateCaution;
            Color color = caution ? Amber : Green;
            c.Box(74, 166, 285, 655, Outline, 8, 4);
            c.Rect(138, 147, 221, 166, Outline);
            for (int i = 0; i < 10; i++)
            {
                float bottom = 643 - 47 * i;
                c.Rect(86, bottom - 42, 273, bottom, Tape);
                if (valid && pct > 10 * i)
                    c.Rect(86, bottom - 42 * Scale((pct - 10 * i) * 10), 273, bottom, caution ? Amber : Fill);
            }
            if (valid)
            {
                float y = 643 - 465 * Scale(pct);
                c.Line(85, y, 274, y, White, 4);
                c.Triangle(P(290, y), P(310, y - 12), P(310, y + 12), White);
            }
            Text(c, 180, 698, "BATTERY", 28, Pale, 224, 0);
            Zone(c, 350, 170, 755, "CHARGE", valid ? Unit(pct, "%") : "--", valid ? color : Grey, 67);
            Pair(c, 350, 754, 316, "STORED", valid ? Unit(Amount, " EC") : "--", White, 30);
            Pair(c, 350, 754, 376, "CAPACITY", valid ? Unit(Capacity, " EC") : "--", White, 30);
            Rule(c, 350, 426, 755);
            Zone(c, 350, 486, 754, "NET POWER", valid ? Unit(rate, " EC/s", "+0.00;-0.00;0.00") : "--", caution ? Amber : White, 43);
            Zone(c, 350, 622, 754, charge ? "TO FULL" : "TO EMPTY",
                !valid || !Valid(rate) ? "--" : drain ? Time(-Amount / rate) : charge ? Time((Capacity - Amount) / rate) : "STEADY", White, 41);
            c.Line(803, 109, 803, 724, Separator, 2);
            Text(c, 847, 148, "SOURCE STATUS", 26, Cyan, 395);
            void Source(float y, string name, bool on, string status)
            {
                c.Box(850, y - 12, 874, y + 12, on ? Green : Grey);
                if (on) c.Rect(856, y - 6, 868, y + 6, Green);
                Text(c, 903, y, name, 26, Pale, 340);
                Text(c, 903, y + 53, status, 35, on ? Green : Grey, 340);
            }
            Source(232, "FUEL CELLS", Cells, Cells ? "ON" : "OFF");
            Rule(c, 848, 347, 1248);
            Source(400, "APU", APU, APU ? "ON" : "OFF");
            Rule(c, 848, 515, 1248);
            Source(566, "SOLAR", Solar, Solar ? "DEPLOYED" : "--");
        }

        void Authority(SSAGlCanvas c)
        {
            Pair(c, 31, 397, 130, "CONTROL", Owner, Green, 32);
            Pair(c, 456, 820, 130, "ENTRY", Limited ? "LIMIT" : Active ? "HOLD" : "OFF", Limited ? Amber : Active ? Green : Grey);
            string rcs = !Rcs ? "OFF" : Jets ? "FIRING" : Active && RcsMode == 0 ? "INHIBIT" : "ON";
            Pair(c, 891, 1248, 130, "RCS", rcs, Jets ? Green : Rcs ? White : Grey);
            Rule(c, 26, 183, 1254);
        }

        static void Axis(SSAGlCanvas c, float y, string name, double value)
        {
            Text(c, 32, y, name, 28, Pale, 131);
            c.Rect(200, y - 7, 611, y + 7, Rail);
            if (Valid(value))
            {
                float x = 405.5f + 205.5f * Mathf.Clamp((float)value, -1, 1);
                c.Rect(Math.Min(x, 405.5f), y - 7, Math.Max(x, 405.5f), y + 7, Green);
                Mark(c, x, y - 9, White);
            }
            for (int i = 0; i <= 4; i++)
            {
                float x0 = 200 + i * 102.75f;
                c.Line(x0, y - 10, x0, y + 13, i == 2 ? White : Grey, 3);
            }
            Text(c, 773, y, Unit(value * 100, "%", "+0;-0;0"), 36, White, 145, 1);
        }

        void Controls(SSAGlCanvas c)
        {
            Authority(c);
            Text(c, 32, 231, "CONTROL INPUT", 26, Cyan);
            Text(c, 200, 285, "-100", 23, Grey, 95, 0);
            Text(c, 406, 285, "0", 23, Grey, 95, 0);
            Text(c, 611, 285, "+100", 23, Grey, 95, 0);
            Axis(c, 344, "PITCH", Pitch);
            Axis(c, 440, "ROLL", Roll);
            Axis(c, 536, "YAW", Yaw);
            Rule(c, 30, 602, 773);
            Text(c, 32, 666, "FLAPS", 28, Pale, 143);
            Flaps(c, 200, 611, 668, Engine.Flaps);
            Text(c, 773, 666, Engine.Flaps < 0 ? "--" : Engine.Flaps.ToString(), 36, White, 102, 1);
            c.Line(826, 214, 826, 719, Separator, 2);
            Zone(c, 871, 242, 1248, "ANGLE OF ATTACK", Unit(Alpha, "°"), White, 42);
            Zone(c, 871, 362, 1248, "BANK", Unit(Bank, "°"), White, 42);
            Zone(c, 871, 482, 1248, "SLIP", Unit(Beta, "°"), White, 42);
            Zone(c, 871, 602, 1248, "DYNAMIC PRESSURE", Unit(Pressure, " kPa"), White, 42);
        }

        // A white pointer follows the airframe. The opposite magenta pointer belongs to the active law.
        static void AngleTape(SSAGlCanvas c, float y, string title, double actual, double target,
            bool tracking, bool manual, double min, double step, int ticks)
        {
            const float start = 291, span = 612;
            double max = min + ticks * step;
            float Pos(double v) => start + span * Scale(Percent(v - min, max - min));
            Text(c, 33, y - 39, title, 27, Cyan);
            Text(c, 32, y + 17, Unit(actual, "°"), 47, White, 225);
            c.Line(start, y, start + span, y, Rail, 6);
            for (int i = 0; i <= ticks; i++)
            {
                float x = start + span * i / ticks;
                double v = min + i * step;
                c.Line(x, y - (v == 0 ? 16 : 8), x, y + 10, v == 0 ? White : Grey, 3);
                Text(c, x, y + 45, N(v, "0"), 23, Pale, 77, 0);
            }
            if (tracking && Valid(target))
            {
                float x = Pos(target);
                c.Line(x - 13, y + 23, x, y + 5, Magenta, 5);
                c.Line(x, y + 5, x + 13, y + 23, Magenta, 5);
            }
            if (Valid(actual))
            {
                float x = Pos(actual);
                if (actual < min || actual > max)
                {
                    int d = actual < min ? -1 : 1;
                    c.Triangle(P(x + 14 * d, y), P(x - 6 * d, y - 12), P(x - 6 * d, y + 12), White);
                }
                else
                {
                    Mark(c, x, y - 2, White);
                    c.Line(x, y - 37, x, y - 15, White, 5);
                }
            }
            Text(c, 960, y - 41, manual ? "MANUAL" : tracking ? "CMD" : "SET", 23, Pale, 118);
            Text(c, 1248, y - 41, manual ? "--" : Unit(target, "°"), 33, tracking ? Magenta : Grey, 162, 1);
            Text(c, 960, y + 18, "ACT - CMD", 22, Pale, 131);
            double error = actual - target;
            if (tracking && Valid(error)) error = Mathf.DeltaAngle((float)target, (float)actual);
            Text(c, 1248, y + 18, tracking ? Unit(error, "°", "+0.0;-0.0;0.0") : "--", 31, tracking ? White : Grey, 151, 1);
        }

        void Entry(SSAGlCanvas c)
        {
            Authority(c);
            AngleTape(c, 288, "AOA", Alpha, CmdA, Active, false, -10, 10, 5);
            Rule(c, 28, 388, 1252);
            AngleTape(c, 487, "BANK", Bank, RollMode == 1 ? 0 : CmdB, Active && RollMode != 0, RollMode == 0, -60, 20, 6);
            Rule(c, 28, 586, 1252);
            Zone(c, 30, 634, 248, "SLIP", Unit(Beta, "°"), White, 41);
            Zone(c, 273, 634, 570, "DYN PRESS", Unit(Pressure, " kPa"), White, 41);
            Zone(c, 606, 634, 960, "VERT SPEED", Unit(Rate, " m/s", "+0.0;-0.0;0.0"), White, 41);
            Zone(c, 992, 634, 1249, "PEAK SKIN", Unit(Engine.Skin, "%"), Engine.Skin > 85 ? Temperature(Engine.Skin) : White, 41);
        }
    }
}
