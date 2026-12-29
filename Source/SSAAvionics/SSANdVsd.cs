using System;
using UnityEngine;
using static SSAAvionics.SSADisplayStyle;
using static SSAAvionics.SSAGlCanvas;

namespace SSAAvionics
{
    internal struct SSANdApproach
    {
        internal string Ident;
        internal double Lat, Lon, AltM, Course, Angle, ThrLat, ThrLon, EndLat, EndLon;
        internal bool Live;
        internal SSAGlidePath Profile;
    }

    // Track section, distance in km and all ordinates in metres MSL. The ACT constraints are
    // geometric references. They do not command the AFDS or imply a calculated VNAV solution.
    internal sealed class SSANdVsd
    {
        private const float Left = 112, Right = 1254, Top = 548, Bottom = 718;
        private const int Count = SSANdTerrainCache.Sections;
        private const double Rad = Math.PI / 180;
        private readonly double[] _dist = new double[64];
        private readonly Vector2[] _quad = new Vector2[4];
        private SSANdNavInput _n;
        private SSANdTerrainCache _data;
        private SSANdApproach _runway;
        private double _min, _max, _step, _angle, _slope, _vsTarget, _targetIas, _thr, _end;
        private int _valid;
        internal double SpeedKm { get; private set; }
        internal double RunwayKm { get; private set; }
        internal double GateKm(double feet) => RunwayKm - (_runway.Profile == null ?
            feet * .3048 / _slope : _runway.Profile.Before(_runway.AltM + feet*.3048)*.001);
        internal double FixKm(int index) => _dist[index];

        private float X(double km) => Left + (float)(km / _n.RangeKm) * (Right - Left);
        private float Y(double alt) => Bottom - (float)((alt - _min) / (_max - _min)) * (Bottom - Top);

        // Along-track and cross-track on a sphere. Suppress distant lateral fixes and legs
        // behind the aircraft, including the return leg of a procedure turn.
        private double Along(double lat, double lon, bool corridor)
        {
            double a = SSANdPlot.DistanceKm(_n.Lat, _n.Lon, lat, lon, _n.BodyKm) / _n.BodyKm;
            double b = (SSANdPlot.Bearing(_n.Lat, _n.Lon, lat, lon) - _n.Track) * Rad;
            double km = Math.Atan2(Math.Sin(a) * Math.Cos(b), Math.Cos(a)) * _n.BodyKm;
            double cross = Math.Asin(Math.Sin(a) * Math.Sin(b)) * _n.BodyKm;
            if (corridor && (km <= 0 || km > _n.RangeKm || Math.Abs(cross) > Math.Min(2.5, .25 + km * .05)))
                return double.NaN;
            return km;
        }

        // Constant IAS trend and current IAS-to-groundspeed ratio, limited to the next two minutes.
        internal static double DecelDistance(double gs, double ias, double target, double rate)
        {
            if (!(gs > 3 && target > 0 && ias > target + 1 && rate < -.1)) return double.NaN;
            double t = (target - ias) / rate;
            return t > 0 && t <= 120 ? gs * (1 + target / ias) * .5 * t / 1000 : double.NaN;
        }

        internal void Prepare(SSANdNavInput n, SSANdTerrainCache data, SSANdApproach runway,
            double vsTarget, double ias, double targetIas, double iasRate)
        {
            _n = n;
            _data = data;
            _runway = runway;
            _vsTarget = vsTarget;
            _targetIas = targetIas;
            SpeedKm = DecelDistance(n.Gs, ias, targetIas, iasRate);
            _valid = 0;
            double low = n.AltM, high = low;
            if (data != null)
                for (int i = 0; i <= Count; i++)
                {
                    float h = data.Section[i];
                    if (float.IsNaN(h)) continue;
                    if (data.Ocean && h < 0) h = 0;
                    low = Math.Min(low, h);
                    high = Math.Max(high, h);
                    _valid++;
                }
            for (int i = n.Active; i < n.RouteCount; i++)
            {
                SSANdFix fix = n.Route[i];
                _dist[i] = Along(fix.Lat, fix.Lon, true);
                if (double.IsNaN(_dist[i]) || double.IsNaN(fix.AltConstraint)) continue;
                low = Math.Min(low, fix.AltConstraint);
                high = Math.Max(high, fix.AltConstraint);
            }
            RunwayKm = runway.Ident != null && Math.Abs(SSANdNav.Normalize180(n.Track - runway.Course)) < 18 ?
                Along(runway.Lat, runway.Lon, true) : double.NaN;
            _angle = runway.Angle > 0 && runway.Angle < 90 ? runway.Angle : 3;
            _slope = Math.Tan(_angle * Rad) * 1000;
            if (!double.IsNaN(RunwayKm))
            {
                _thr = Along(runway.ThrLat, runway.ThrLon, false);
                _end = Along(runway.EndLat, runway.EndLon, false);
                low = Math.Min(low, runway.AltM);
                high = Math.Max(high, runway.AltM + Math.Min(304.8, RunwayKm * _slope));
            }
            // Far-off MCP settings are shown as an edge pointer so approach detail remains readable.
            if (Math.Abs(n.McpAlt - n.AltM) <= Math.Max(500, (high - low) * 1.5))
            {
                low = Math.Min(low, n.McpAlt);
                high = Math.Max(high, n.McpAlt);
            }
            double span = Math.Max(400, (high - low) * 1.28);
            double unit = Math.Pow(10, Math.Floor(Math.Log10(span / 4)));
            _step = unit * (span <= 4 * unit ? 1 : span <= 8 * unit ? 2 : span <= 20 * unit ? 5 : 10);
            _min = low - (span - (high - low)) * .42;
            _max = _min + span;
        }

        internal void Draw(SSAGlCanvas c)
        {
            SSANdNavInput n = _n;
            c.Rect(16, SSANdLayout.SplitBottom, 1264, 754, SSANdLayout.StripFill);
            c.Line(16, SSANdLayout.SplitBottom, 1264, SSANdLayout.SplitBottom, Separator, 2);
            c.Text(26, 519, "VSD", 23, Cyan);
            c.Number(Left, 519, n.AltM, 23, White, -1, prefix: "ALT ", suffix: " M");
            if (n.Gs > 3) c.Number(304, 519, Math.Atan2(n.VsMs, n.Gs) / Rad, 22, White, -1, 1, prefix: "FPA ", suffix: "°", sign: true);
            c.Number(462, 519, n.McpAlt, 22, Magenta, -1, prefix: "MCP ");
            c.Number(640, 519, _vsTarget, 22, Cyan, -1, 1, prefix: "V/S ", sign: true);
            if (!double.IsNaN(RunwayKm))
            {
                c.Text(795, 519, _runway.Ident, 22, White);
                c.Number(891, 519, _angle, 22, Green, -1, 1, prefix: _runway.Live ? "G/S " : "REF ", suffix: "°");
            }
            else if (n.Gs > 3) c.Text(842, 519, "REF 3°", 22, Green);
            if (_valid < Count + 1)
                c.Text(Right, 519, _valid == 0 ? "TERR INOP" : "TERR DATA", 22, Amber, 1);
            else if (SpeedVisible())
                c.Number(Right, 519, _targetIas, 22, Green, 1, prefix: "IAS ", suffix: " M/S");

            for (double t = Math.Ceiling(_min / _step) * _step; t <= _max; t += _step)
            {
                float y = Y(t);
                c.Line(Left, y, Right, y, SSANdLayout.Grid, 1.5f);
                c.Number(Left - 14, y, t, 20, Grey);
            }
            for (int i = 0; i <= 4; i++)
            {
                double km = n.RangeKm * i * .25;
                float x = X(km);
                if (i != 0) c.Line(x, Top, x, Bottom, SSANdLayout.Grid, 1.5f);
                c.Line(x, Bottom, x, Bottom + 7, Grey, 2);
                c.Number(x, 740, km, 20, Grey, i == 4 ? 1 : 0,
                    km % 1 == 0 ? 0 : km % .5 == 0 ? 1 : 2, suffix: i == 4 ? " KM" : null);
            }
            c.Line(Left, Top, Left, Bottom, Grey, 2);
            c.Line(Left, Bottom, Right, Bottom, Grey, 2);
            c.Clip(Left, Top, Right, Bottom);
            Profile(c);
            if (!float.IsNaN(n.McpAlt))
            {
                float y = Y(n.McpAlt);
                if (y >= Top && y <= Bottom) Dashed(c, P(Left, y), P(Right, y), Magenta, 15);
                else
                {
                    float edge = y < Top ? Top : Bottom, dir = y < Top ? 1 : -1;
                    c.Triangle(P(Right - 15, edge), P(Right - 24, edge + dir * 12), P(Right - 6, edge + dir * 12), Magenta);
                }
            }
            if (!double.IsNaN(RunwayKm)) Approach(c);
            else if (n.Gs > 3) Vector(c, -Math.Tan(3 * Rad) * 1000, Green, true);
            if (n.Gs > 3)
            {
                if (!double.IsNaN(_vsTarget)) Vector(c, 1000 * _vsTarget / n.Gs, Cyan, true);
                Vector(c, 1000 * n.VsMs / n.Gs, White, false);
            }
            if (!double.IsNaN(RunwayKm))
            {
                Gate(c, 1000);
                Gate(c, 500);
            }
            Constraints(c);
            if (SpeedVisible())
            {
                Vector2 q = P(X(SpeedKm), Y(n.AltM + n.VsMs * SpeedKm * 1000 / n.Gs));
                c.Sector(q, 8, 0, 360, Black, 16);
                c.Sector(q, 6, 0, 360, Green, 16);
            }
            c.ResetClip();
            float ship = Y(n.AltM);
            c.Triangle(P(Left + 16, ship), P(Left - 11, ship - 8), P(Left - 11, ship + 8), White);
        }

        private bool SpeedVisible()
        {
            if (!(SpeedKm > 0 && SpeedKm <= _n.RangeKm)) return false;
            double alt = _n.AltM + _n.VsMs * SpeedKm * 1000 / _n.Gs;
            return alt > _min && alt < _max;
        }

        private void Profile(SSAGlCanvas c)
        {
            const float dx = (Right - Left) / Count;
            for (int i = 0; i < Count; i++)
            {
                float x = Left + dx * i;
                if (_data == null || float.IsNaN(_data.Section[i]) || float.IsNaN(_data.Section[i + 1]))
                {
                    c.Rect(x + 1, Bottom - 5, x + 5, Bottom - 1, Magenta);
                    continue;
                }
                double h = _data.Section[i], h2 = _data.Section[i + 1];
                bool water = _data.Ocean && h <= 0 && h2 <= 0;
                if (_data.Ocean) { h = Math.Max(0, h); h2 = Math.Max(0, h2); }
                _quad[0] = P(x, Bottom);
                _quad[1] = P(x, Y(h));
                _quad[2] = P(x + dx, Y(h2));
                _quad[3] = P(x + dx, Bottom);
                c.Polygon(_quad, 4, water ? SSANdLayout.VsdSea : SSANdLayout.VsdLand);
                c.Line(_quad[1], _quad[2], water ? SSANdLayout.AtmText : SSANdLayout.VsdRidge, 2);
            }
        }

        private void Vector(SSAGlCanvas c, double slope, Color color, bool dashed)
        {
            double km = _n.RangeKm;
            if (slope > 0) km = Math.Min(km, (_max - _n.AltM) / slope);
            if (slope < 0) km = Math.Min(km, (_min - _n.AltM) / slope);
            Vector2 a = P(Left, Y(_n.AltM)), b = P(X(km), Y(_n.AltM + km * slope));
            if (dashed) Dashed(c, a, b, color, 10);
            else c.Line(a, b, color, 2.5f);
        }

        private static void Dashed(SSAGlCanvas c, Vector2 a, Vector2 b, Color color, float dash)
        {
            Vector2 v = b - a;
            float length = v.magnitude;
            if (length < 1) return;
            v /= length;
            for (float s = 0; s < length; s += 2 * dash) c.Line(a + v * s, a + v * Mathf.Min(s + dash, length), color, 2.3f);
        }

        private void Approach(SSAGlCanvas c)
        {
            double h = _runway.AltM, km = Math.Min(RunwayKm, (_max - h) / _slope);
            float x = X(RunwayKm), y = Y(h);
            if (_runway.Profile == null) c.Line(X(RunwayKm - km), Y(h + km * _slope), x, y, Green, 3);
            else
            {
                km = Math.Min(RunwayKm, _runway.Profile.Before(_max)*.001);
                float px=x, py=Y(_runway.Profile.Height(0));
                for (int i=1; i<=32; i++)
                {
                    double d=km*i/32;
                    float nx=X(RunwayKm-d), ny=Y(_runway.Profile.Height(d*1000));
                    c.Line(px,py,nx,ny,Green,3);
                    px=nx; py=ny;
                }
            }
            c.Line(X(_thr), y, X(_end), y, White, 5);
            c.Line(x, y - 6, x, y + 6, White, 3);
        }

        private void Gate(SSAGlCanvas c, int feet)
        {
            double km = GateKm(feet);
            if (km <= 0) return;
            float x = X(km), y = Y(_runway.AltM + feet * .3048);
            c.Line(x, y - 10, x, y + 10, White, 3);
            c.Line(x - 5, y - 10, x + 5, y - 10, White, 2);
            c.Line(x - 5, y + 10, x + 5, y + 10, White, 2);
            if (x < Left + 39 || x > Right - 39 || X(RunwayKm) - X(GateKm(500)) < 72) return;
            float textY = y > Top + 55 ? y - 42 : y + 22;
            c.Rect(x - 38, textY - 10, x + 38, textY + 10, SSANdLayout.StripFill);
            c.Number(x, textY, feet, 18, White, 0, suffix: " FT");
        }

        private void Constraints(SSAGlCanvas c)
        {
            float previous = -200;
            Vector2 last = Vector2.zero;
            bool linked = false;
            for (int i = _n.Active; i < _n.RouteCount; i++)
            {
                SSANdFix f = _n.Route[i];
                if (double.IsNaN(_dist[i])) { linked = false; continue; }
                if (double.IsNaN(f.AltConstraint)) continue;
                Vector2 p = P(X(_dist[i]), Y(f.AltConstraint));
                if (linked && p.x > last.x) c.Line(last, p, Magenta, 2.5f);
                linked = true;
                last = p;
                c.Line(p.x - 8, p.y, p.x + 8, p.y, Magenta);
                c.Line(p.x, p.y - 8, p.x, p.y + 8, Magenta);
                float x = Mathf.Clamp(p.x, Left + 74, Right - 74);
                if (x < previous + 150) continue;
                previous = x;
                float y = p.y < Top + 55 ? p.y + 32 : p.y - 32;
                c.Rect(x - 72, y - 20, x + 72, y + 20, SSANdLayout.StripFill);
                c.Text(x, y - 9, f.Name, 18, Magenta, 0, 140);
                c.Number(x, y + 10, f.AltConstraint, 19, Magenta, 0, suffix: " M");
            }
        }
    }
}
