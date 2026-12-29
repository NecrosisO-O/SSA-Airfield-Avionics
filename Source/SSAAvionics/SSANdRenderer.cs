using System;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    /// <summary>Draws an <see cref="SSANdModel"/>. UnityEngine only.</summary>
    internal sealed class SSANdRenderer
    {
        private static readonly string[] LonLabels = { "150W", "120W", "90W", "60W", "30W", "0", "30E", "60E", "90E", "120E", "150E" };
        private static readonly string[] OverlayNames = { "STA", "WPT", "ARPT", "DATA", "POS" };
        private readonly char[] _buf = new char[64];
        private readonly Vector2[] _poly = new Vector2[16];

        internal void Draw(SSAGlCanvas c, SSANdModel m, SSANdNavInput nav = null,
            SSANdTerrain terrain = null, SSANdVsd vsd = null, SSANdWeather wx = null)
        {
            if (m.Terrain) terrain.Draw(c, m, nav);
            else wx?.Draw(c,m,nav);
            if (m.View == SSANdView.Track) TrackBackground(c, m);
            if (m.View == SSANdView.Orbit && m.Profile) ProfileBackground(c, m);
            for (int i = 0; i < m.RectCount; i++) c.Rect(m.Rects[i].X0, m.Rects[i].Y0, m.Rects[i].X1, m.Rects[i].Y1, m.Rects[i].Color);
            if (m.View == SSANdView.Track) TrackGrid(c);
            if (m.DiscCount > 0)
            {
                c.Clip(m.DiscClip.xMin, m.DiscClip.yMin, m.DiscClip.xMax, m.DiscClip.yMax);
                for (int i = 0; i < m.DiscCount; i++)
                {
                    SSANdDisc d = m.Discs[i];
                    c.Sector(d.C, d.R, d.From, d.To, d.Fill, Mathf.Clamp((int)(Mathf.Abs(d.To - d.From) / 3.75f), 12, 120));
                }
                c.ResetClip();
            }
            for (int i = 0; i < m.PathCount; i++) Path(c, m, m.Paths[i]);
            for (int i = 0; i < m.MarkCount; i++) Mark(c, m.Marks[i]);
            if (m.View == SSANdView.Nav && (m.Mode == SSANdMode.Map || m.Mode == SSANdMode.Pln))
                for (int i = 0; i < m.TextCount; i++)
                {
                    SSANdText t = m.Texts[i];
                    float w = Width(c, t.Text, t.Value, t.Format, t.Suffix, t.Size);
                    float left = t.P.x - w * (t.Anchor + 1) * .5f;
                    c.Rect(left - 2, t.P.y - t.Size * .45f, left + w + 2, t.P.y + t.Size * .45f, Background);
                }
            for (int i = 0; i < m.TextCount; i++) Label(c, m.Texts[i]);
            if (m.View == SSANdView.Nav)
            {
                if (m.Mode == SSANdMode.App || m.Mode == SSANdMode.Vor) Radio(c, m);
                else NavFurniture(c, m);
                TopLeft(c, m);
                TopRight(c, m);
                BottomLeft(c, m, terrain, wx);
                if (m.Vsd) vsd.Draw(c);
            }
            else SpaceFurniture(c, m);
            KeyStrip(c);
            if (m.ViewKey != null) Softkey(c, 0, m.ViewKey);
            if (m.BodyKey != null) Softkey(c, 1, m.BodyKey);
            if (m.LocalMap) Softkey(c, 2, m.Vsd ? "VSD ON" : "VSD OFF");
            wx?.Keys(c);
        }

        // ============================================================================================ geometry
        private static void Path(SSAGlCanvas c, SSANdModel m, SSANdPath p)
        {
            Vector2[] pts = m.Points;
            if (p.Stroke == SSANdStroke.Solid)
            {
                for (int i = 1; i < p.Count; i++) c.Line(pts[p.Start + i - 1], pts[p.Start + i], p.Color, p.Width);
                return;
            }
            float on = p.Stroke == SSANdStroke.Dash ? 14 : p.Stroke == SSANdStroke.LongDash ? 18 : 8;
            float off = p.Stroke == SSANdStroke.Dash ? 10 : p.Stroke == SSANdStroke.LongDash ? 14 : 8;
            float phase = 0;                 // distance into the current on+off cycle
            for (int i = 1; i < p.Count; i++)
            {
                Vector2 a = pts[p.Start + i - 1], b = pts[p.Start + i];
                float len = (b - a).magnitude, t = 0;
                if (len < 1e-3f) continue;
                Vector2 u = (b - a) / len;
                while (t < len)
                {
                    float left = phase < on ? on - phase : on + off - phase;
                    float step = Mathf.Min(left, len - t);
                    if (phase < on) c.Line(a + u * t, a + u * (t + step), p.Color, p.Width);
                    t += step;
                    phase += step;
                    if (phase >= on + off - 1e-4f) phase = 0;
                }
            }
        }

        private static Vector2 Up(Vector2 center, float r, float deg)
        {
            float a = deg * Mathf.Deg2Rad;
            return new Vector2(center.x + r * Mathf.Sin(a), center.y - r * Mathf.Cos(a));
        }

        private void Mark(SSAGlCanvas c, SSANdMark k)
        {
            Vector2 p = k.P;
            float s = k.Size;
            switch (k.Kind)
            {
                case SSANdMarkKind.Star:
                    for (int i = 0; i < 8; i++) _poly[i] = Up(p, i % 2 == 0 ? s : s * 0.32f, i * 45);
                    c.Polyline(_poly, 8, k.Color, 3, true);
                    break;
                case SSANdMarkKind.Airport:
                    c.Circle(p, s, k.Color, 3);
                    break;
                case SSANdMarkKind.Station:
                    for (int i = 0; i < 6; i++) _poly[i] = Up(p, s, 30 + i * 60);
                    c.Polyline(_poly, 6, k.Color, 3, true);
                    c.Sector(p, 3, 0, 360, k.Color, 12);
                    break;
                case SSANdMarkKind.Impact:
                    c.Circle(p, s, k.Color, 3);
                    float x = s * 0.7f;
                    c.Line(p.x - x, p.y - x, p.x + x, p.y + x, k.Color, 3);
                    c.Line(p.x - x, p.y + x, p.x + x, p.y - x, k.Color, 3);
                    break;
                case SSANdMarkKind.Target:
                    for (int i = 0; i < 4; i++) _poly[i] = Up(p, s, i * 90);
                    c.Polyline(_poly, 4, k.Color, 3, true);
                    c.Sector(p, 3.5f, 0, 360, k.Color, 12);
                    break;
                case SSANdMarkKind.Node:
                    c.Circle(p, s, k.Color, 4);
                    c.Sector(p, 3, 0, 360, k.Color, 12);
                    break;
                case SSANdMarkKind.Dot:
                    c.Sector(p, s, 0, 360, k.Color, 20);
                    break;
                case SSANdMarkKind.AtmTick:
                    c.Line(p.x - s, p.y, p.x + s, p.y, k.Color, 4);
                    break;
                case SSANdMarkKind.Ship:
                {
                    Vector2 f = new Vector2(Mathf.Sin(k.Angle * Mathf.Deg2Rad), -Mathf.Cos(k.Angle * Mathf.Deg2Rad)), n = new Vector2(-f.y, f.x);
                    _poly[0] = p + f * 20;
                    _poly[1] = p - f * 14 + n * 12;
                    _poly[2] = p - f * 14 - n * 12;
                    c.Polyline(_poly, 3, k.Color, 3.5f, true);
                    break;
                }
                case SSANdMarkKind.Aircraft:
                    _poly[0] = p;
                    _poly[1] = Up(p, 40 * s, k.Angle + 200);
                    _poly[2] = Up(p, 40 * s, k.Angle + 160);
                    c.Polyline(_poly, 3, k.Color, 3.5f, true);
                    break;
                case SSANdMarkKind.ArrowLeft:
                case SSANdMarkKind.ArrowRight:
                {
                    float dir = k.Kind == SSANdMarkKind.ArrowLeft ? -1 : 1;
                    c.Line(p.x - s * dir, p.y, p.x + s * dir, p.y, k.Color, 3);
                    c.Line(p.x + s * dir, p.y, p.x + (s - 9) * dir, p.y - 7, k.Color, 3);
                    c.Line(p.x + s * dir, p.y, p.x + (s - 9) * dir, p.y + 7, k.Color, 3);
                    break;
                }
            }
        }

        // ============================================================================================ text formatting
        private int Append(int at, string s)
        {
            if (s == null) return at;
            int n = Math.Min(s.Length, _buf.Length - at);
            s.CopyTo(0, _buf, at, n);
            return at + n;
        }

        private int Digits(int at, long v, int min, bool group)
        {
            int start = at, count = 0;
            do
            {
                if (group && count > 0 && count % 3 == 0) _buf[at++] = ' ';
                _buf[at++] = (char)('0' + v % 10);
                v /= 10;
                count++;
            } while ((v > 0 || count < min) && at < _buf.Length - 1);
            Array.Reverse(_buf, start, at - start);
            return at;
        }

        /// <summary>Formats prefix + value + suffix into the shared buffer; returns the length.</summary>
        private int Format(string prefix, double v, SSANdFormat f, string suffix)
        {
            int n = Append(0, prefix);
            if (f == SSANdFormat.Text || double.IsNaN(v) || double.IsInfinity(v)) return Append(n, suffix);
            bool neg = v < 0;
            double a = Math.Min(Math.Abs(v), 9.99e11);
            switch (f)
            {
                case SSANdFormat.Km:
                case SSANdFormat.KmInt:
                    if (neg) _buf[n++] = '-';
                    if (f == SSANdFormat.Km && a < 99.95)
                    {
                        long t = (long)Math.Round(a * 10);
                        n = Digits(n, t / 10, 1, false);
                        _buf[n++] = '.';
                        _buf[n++] = (char)('0' + t % 10);
                    }
                    else n = Digits(n, (long)Math.Round(a), 1, true);
                    n = Append(n, " KM");
                    break;
                case SSANdFormat.Time:
                case SSANdFormat.SignedTime:
                {
                    long s = (long)Math.Round(a);
                    if (neg) _buf[n++] = '-';
                    else if (f == SSANdFormat.SignedTime) _buf[n++] = '+';
                    if (s >= 3600)
                    {
                        n = Digits(n, s / 3600, 1, false);
                        _buf[n++] = ':';
                        n = Digits(n, s / 60 % 60, 2, false);
                    }
                    else n = Digits(n, s / 60, 1, false);
                    _buf[n++] = ':';
                    n = Digits(n, s % 60, 2, false);
                    break;
                }
                case SSANdFormat.Degrees:
                case SSANdFormat.Decimal1:
                {
                    long t = (long)Math.Round(a * 10);
                    if (neg && t > 0) _buf[n++] = '-';
                    n = Digits(n, t / 10, 1, false);
                    _buf[n++] = '.';
                    _buf[n++] = (char)('0' + t % 10);
                    if (f == SSANdFormat.Degrees) _buf[n++] = '°';
                    break;
                }
                case SSANdFormat.Speed:
                    if (neg) _buf[n++] = '-';
                    n = Digits(n, (long)Math.Round(a), 1, false);
                    n = Append(n, " M/S");
                    break;
                case SSANdFormat.Metres:
                    if (neg) _buf[n++] = '-';
                    n = Digits(n, (long)Math.Round(a), 1, true);
                    n = Append(n, " M");
                    break;
                default:
                    if (neg) _buf[n++] = '-';
                    n = Digits(n, (long)Math.Round(a), 1, false);
                    break;
            }
            return Append(n, suffix);
        }

        private float Draw(SSAGlCanvas c, float x, float y, string prefix, double v, SSANdFormat f, string suffix, int size, Color color, int anchor)
        {
            int n = Format(prefix, v, f, suffix);
            c.Chars(x, y, _buf, n, size, color, anchor);
            return c.Measure(_buf, n, size);
        }

        private float Width(SSAGlCanvas c, string prefix, double v, SSANdFormat f, string suffix, int size) =>
            c.Measure(_buf, Format(prefix, v, f, suffix), size);

        private void Label(SSAGlCanvas c, SSANdText t)
        {
            float w;
            if (t.Format == SSANdFormat.Text && t.Suffix == null)
            {
                c.Text(t.P.x, t.P.y, t.Text, t.Size, t.Color, t.Anchor);
                if (t.Arrow == 0) return;
                w = c.Measure(t.Text, t.Size);
            }
            else w = Draw(c, t.P.x, t.P.y, t.Text, t.Value, t.Format, t.Suffix, t.Size, t.Color, t.Anchor);
            if (t.Arrow == 0) return;
            float x0 = t.P.x - w * (t.Anchor + 1) * 0.5f;
            if (t.Arrow < 0) Mark(c, new SSANdMark { P = new Vector2(x0 - 30, t.P.y), Kind = SSANdMarkKind.ArrowLeft, Color = t.Color, Size = 14 });
            else Mark(c, new SSANdMark { P = new Vector2(x0 + w + 30, t.P.y), Kind = SSANdMarkKind.ArrowRight, Color = t.Color, Size = 14 });
        }

        // ============================================================================================ nav furniture
        private void NavFurniture(SSAGlCanvas c, SSANdModel m)
        {
            Vector2 a = m.MapAnchor;
            float r = m.MapRadius;
            if (m.Centred) Rose(c, m, a, r, m.NorthUp ? null : "TRK");
            else Arc(c, m, a, r, "TRK");
            // half-range label on the dashed half-range ring
            double half = m.RangeKm * 0.5;
            Vector2 q = m.Centred ? Up(a, r * 0.5f, -136) : Up(a, r * 0.5f, -SSANdLayout.Span + 4);
            bool compact = m.Centred && m.Vsd;
            SSANdFormat format = half < 10 && Math.Abs(half - Math.Round(half)) > 0.01 ? SSANdFormat.Decimal1 : SSANdFormat.Integer;
            int size = compact ? 21 : 26;
            float x = q.x - 6;
            if (m.Terrain || compact)
            {
                float w = Width(c, null, half, format, null, size);
                if (compact) x = q.x + w / 2;
                c.Rect(x - w - 2, q.y - 12, x + 2, q.y + 12, Background);
            }
            Draw(c, x, q.y, null, half, format, null, size, White, 1);
            if (!float.IsNaN(m.AltArcPx)) c.Arc(a, m.AltArcPx, -99, -81, Green, 3.5f, 12);
            if (!m.NorthUp) Aircraft(c, a);
        }

        private static void Aircraft(SSAGlCanvas c, Vector2 a)
        {
            Vector2 l = Up(a, 40, 200), r = Up(a, 40, 160);
            c.Line(a, l, White, 3.5f);
            c.Line(l, r, White, 3.5f);
            c.Line(r, a, White, 3.5f);
        }

        private void Arc(SSAGlCanvas c, SSANdModel m, Vector2 a, float r, string label)
        {
            float up = m.Up, span = SSANdLayout.Span;
            c.Arc(a, r, -90 - span, -90 + span, White, 3, 96);
            for (int d = Mathf.CeilToInt((up - span) / 5) * 5; d <= up + span; d += 5)
                Tick(c, a, r, d, d - up, true);
            c.Line(a.x, a.y - r, a.x, a.y - r + 34, White);
            TrackBox(c, a.x, 70, up, label);
            Pointers(c, m, a, r, true);
        }

        private void Rose(SSAGlCanvas c, SSANdModel m, Vector2 a, float r, string label)
        {
            float up = m.Up;
            c.Arc(a, r, 0, 360, White, 3, 128);
            for (int d = 0; d < 360; d += 5) Tick(c, a, r, d, d - up, m.Mode == SSANdMode.Pln || m.Mode == SSANdMode.Map);
            c.Line(a.x, a.y - r - 16, a.x, a.y - r + (m.Vsd ? 17 : 34), White);
            float by = a.y - r - 52;
            if (label == null)
            {
                c.Text(a.x, by, "N", 34, White, 0);
                c.Triangle(P(a.x, by - 40), P(a.x - 12, by - 22), P(a.x + 12, by - 22), White);
            }
            else TrackBox(c, a.x, by, up, label);
            Pointers(c, m, a, r, false);
        }

        private void Tick(SSAGlCanvas c, Vector2 a, float r, int deg, float rel, bool mapOverlay)
        {
            int d = ((deg % 360) + 360) % 360;
            bool major = d % 10 == 0;
            bool compact = r < 200;
            c.Line(Up(a, r, rel), Up(a, r - (compact ? major ? 14 : 8 : major ? 22 : 12), rel), White);
            if (d % 30 != 0) return;
            int n = d / 10;
            Vector2 q = Up(a, r - (compact ? 29 : 46), rel);
            if (mapOverlay)
            {
                // Avoid painting the numeral over an aligned runway, the index or the dot pattern.
                float w = (n < 10 ? 10 : 18) * (compact ? .8f : 1);
                float h = compact ? 10 : 12;
                c.Rect(q.x - w, q.y - h, q.x + w, q.y + h, Background);
            }
            c.Number(q.x, q.y, n, compact ? 21 : n % 9 == 0 ? 30 : 26, White, 0);
        }

        private static void TrackBox(SSAGlCanvas c, float x, float y, float value, string label)
        {
            c.Rect(x - 52, y - 26, x + 52, y + 26, Black);
            c.Box(x - 52, y - 26, x + 52, y + 26, White);
            int v = (int)Math.Round(value) % 360;
            if (v < 0) v += 360;
            c.Number(x, y + 1, v, 38, White, 0, digits: 3);
            c.Text(x - 64, y + 1, label, 24, Green, 1);
        }

        private void Pointers(SSAGlCanvas c, SSANdModel m, Vector2 a, float r, bool arc)
        {
            float span = SSANdLayout.Span;
            // heading pointer only in the track-up map (in heading-up / north-up modes it would be redundant / not shown)
            float h = Mathf.DeltaAngle(m.Up, m.Heading);
            if (m.Mode == SSANdMode.Map && !m.NorthUp && (!arc || Mathf.Abs(h) <= span))
                c.Triangle(Up(a, r + 2, h), Up(a, r + 24, h - 2.2f), Up(a, r + 24, h + 2.2f), White);
            HeadingBug(c, a, r, m.Up, m.SelHeading, arc ? span : 180, m.Mode == SSANdMode.Map && m.HeadingLine);
        }

        private void Radio(SSAGlCanvas c, SSANdModel m)
        {
            bool vor = m.Mode == SSANdMode.Vor;
            Vector2 a = m.Centred ? SSANdLayout.CentredA : SSANdLayout.ExpandedA;
            float r = m.Centred ? SSANdLayout.CentredR : SSANdLayout.ExpandedR;
            if (m.Centred) Rose(c, m, a, r, "HDG");
            else Arc(c, m, a, r, "HDG");
            float rel = m.NavCourse - m.Up, inner = m.Centred ? 120 : 150;
            if (!m.Centred) c.Clip(0, 0, SSANdLayout.W, SSANdLayout.MapBottom);
            // course pointer (magenta, HSI style)
            c.Line(Up(a, r - 90, rel), Up(a, inner, rel), Magenta, 5);
            c.Triangle(Up(a, r - 64, rel), Up(a, r - 104, rel - 4.5f * 300 / r), Up(a, r - 104, rel + 4.5f * 300 / r), Magenta);
            c.Line(Up(a, inner, rel + 180), Up(a, r - 30, rel + 180), Magenta, 5);
            for (int k = 1; k <= 2; k++)
            {
                c.Circle(Up(a, 70 * k, rel + 90), 8, White, 3);
                c.Circle(Up(a, 70 * k, rel - 90), 8, White, 3);
            }
            if (m.LocValid)
            {
                Vector2 off = Up(a, 70 * Mathf.Abs(m.LocDots), rel + (m.LocDots > 0 ? 90 : -90)) - a;
                c.Line(Up(a, inner - 15, rel) + off, Up(a, inner - 15, rel + 180) + off, Magenta, 5);
            }
            else if (m.NavTuned) c.Text(a.x + 150, a.y - 60, vor ? "VOR" : "LOC", 24, Amber, 0);
            if (!m.Centred) c.ResetClip();
            if (!vor)
            {
                float gx = m.Centred ? a.x + r + 70 : 1190, gy = m.Centred ? a.y : 430;
                for (int k = -2; k <= 2; k++)
                    if (k != 0) c.Circle(P(gx, gy + k * 60), 8, White, 3);
                c.Line(gx - 16, gy, gx + 16, gy, White);
                if (m.GsValid)
                {
                    float y = gy + m.GsDots * 60;
                    _poly[0] = P(gx, y - 16); _poly[1] = P(gx + 12, y); _poly[2] = P(gx, y + 16); _poly[3] = P(gx - 12, y);
                    c.Polygon(_poly, 4, Magenta);
                }
                else if (m.NavTuned) c.Text(gx, gy - 160, "G/S", 24, Amber, 0);
            }
            if (m.Centred)
            {
                c.Line(a.x - 34, a.y + 4, a.x + 34, a.y + 4, White, 4);
                c.Line(a.x, a.y - 26, a.x, a.y + 34, White, 4);
                c.Line(a.x - 14, a.y + 30, a.x + 14, a.y + 30, White, 4);
            }
            else Aircraft(c, a);
        }

        private void TopLeft(SSAGlCanvas c, SSANdModel m)
        {
            if (!float.IsNaN(m.SelHeading))
                c.Number(20, 84, Mathf.RoundToInt(m.SelHeading) % 360, 28, Magenta, -1, digits: 3, prefix: "HDG ");
            if (float.IsNaN(m.Gs)) return;
            c.Text(20, 41.2f, "GS", 24, White);
            float w = Draw(c, 60, 40.7f, null, m.Gs, SSANdFormat.Integer, null, 34, White, -1);
            if (!float.IsNaN(m.Tas))
            {
                float x = Mathf.Max(150, 60 + w + 16);
                c.Text(x, 41.2f, "TAS", 24, White);
                Draw(c, x + 54, 40.7f, null, m.Tas, SSANdFormat.Integer, null, 34, White, -1);
            }
            if (m.Global) c.Text(20, 121, "GLOBAL", 24, White);
        }

        private void TopRight(SSAGlCanvas c, SSANdModel m)
        {
            const float x = 1260;
            if (m.Mode == SSANdMode.App || m.Mode == SSANdMode.Vor)
            {
                float w = 0;
                if (m.NavTuned)
                {
                    c.Number(x, 39.6f, m.NavFreq, 32, White, 1, 2);
                    w = FreqWidth(c, m.NavFreq);
                }
                if (m.NavIdent != null) c.Text(x - w - 22, 39.6f, m.NavIdent, 32, White, 1);
                c.Number(x, 79.4f, Mathf.Repeat(Mathf.Round(m.NavCourse), 360), 28, White, 1, digits: 3, prefix: "CRS ");
                if (double.IsNaN(m.NavDme)) c.Text(x, 115.4f, "DME ---", 28, White, 1);
                else c.Number(x, 115.4f, m.NavDme, 28, White, 1, 1, prefix: "DME ");
                return;
            }
            if (m.ActiveName != null) c.Text(x, 39.6f, m.ActiveName, 32, Magenta, 1);
            if (!double.IsNaN(m.ActiveKm)) Draw(c, x, 79.4f, null, m.ActiveKm, SSANdFormat.Km, null, 28, White, 1);
            if (!double.IsNaN(m.ActiveEte))
            {
                float w = Draw(c, x, 115.4f, null, m.ActiveEte, SSANdFormat.Time, null, 28, White, 1);
                c.Text(x - w - 10, 116.1f, "ETE", 22, Cyan, 1);
            }
            if (!float.IsNaN(m.Xtk))
            {
                float w = Draw(c, x, 151.4f, null, Math.Abs(m.Xtk), SSANdFormat.Decimal1, m.Xtk < 0 ? " L" : " R", 28, White, 1);
                c.Text(x - w - 10, 152.1f, "XTK", 22, Cyan, 1);
            }
        }

        private float FreqWidth(SSAGlCanvas c, float freq)
        {
            long hundredths = (long)Math.Round(freq * 100.0);
            int n = Digits(0, hundredths / 100, 1, false);
            _buf[n++] = '.';
            n = Digits(n, hundredths % 100, 2, false);
            return c.Measure(_buf, n, 32);
        }

        private void BottomLeft(SSAGlCanvas c, SSANdModel m, SSANdTerrain terrain, SSANdWeather wx)
        {
            float baseline = m.MapBottom - 32;
            if (wx!=null)
            {
                wx.Annunciate(c,baseline-8.5f);
                baseline-=34;
            }
            bool any = m.ModeTag != null || m.Terrain;
            for (int i = 0; i < OverlayNames.Length && !any; i++) any = (m.Overlays & (1 << i)) != 0;
            if (any && m.Mode != SSANdMode.App && m.Mode != SSANdMode.Vor || m.ModeTag != null)
            {
                float x = 20, gap = c.Measure("  ", 24);
                if (m.Terrain)
                {
                    string label = terrain.Failed ? "TERR" : terrain.Partial ? "TERR DATA" : terrain.Scanning ? "TERR SCAN" : "TERR";
                    c.Text(x, baseline - 8.5f, label, 24, terrain.Failed || terrain.Partial ? Amber : terrain.Scanning ? Cyan : Green);
                    x += c.Measure(label, 24) + gap;
                }
                if (m.ModeTag != null)
                {
                    c.Text(x, baseline - 8.5f, m.ModeTag, 24, Green);
                    x += c.Measure(m.ModeTag, 24) + gap;
                }
                if (m.Mode != SSANdMode.App && m.Mode != SSANdMode.Vor)
                    for (int i = 0; i < OverlayNames.Length; i++)
                    {
                        if ((m.Overlays & (1 << i)) == 0) continue;
                        c.Text(x, baseline - 8.5f, OverlayNames[i], 24, Green);
                        x += c.Measure(OverlayNames[i], 24) + gap;
                    }
                baseline -= 34;
            }
            if (m.CentreFix != null)
            {
                if (!double.IsNaN(m.CentreAltitude))
                {
                    Draw(c, 20, baseline - 10, null, m.CentreAltitude, SSANdFormat.Integer, "M", 26, White, -1);
                    baseline -= 32;
                }
                c.Text(20, baseline - 10, m.CentreFix, 28, White);
                c.Text(20, baseline - 34 - 8.5f, m.CentreModified ? "CTR MOD" : "CTR", 24, Cyan);
                baseline -= 34 + 42;
            }
            if (m.Traj)
            {
                double along = m.TrajAlongKm, cross = m.TrajCrossKm;
                c.Text(20, baseline - 112 - 8.5f, "TRAJ", 24, Cyan);
                Draw(c, 20, baseline - 74 - 10, null, Math.Abs(along), Math.Abs(along) < 10 ? SSANdFormat.Decimal1 : SSANdFormat.Integer,
                    along < 0 ? " KM SHORT" : " KM LONG", 28, Math.Abs(along) > 5 ? Amber : White, -1);
                Draw(c, 20, baseline - 38 - 10, null, Math.Abs(cross), Math.Abs(cross) < 10 ? SSANdFormat.Decimal1 : SSANdFormat.Integer,
                    cross < 0 ? " KM L" : " KM R", 28, Math.Abs(cross) > 5 ? Amber : White, -1);
                c.Text(20, baseline - 8.5f, "T-IMP", 24, Cyan);
                Draw(c, 106, baseline - 10, null, m.TrajTime, SSANdFormat.Time, null, 28, White, -1);
            }
        }

        // ============================================================================================ space furniture
        private void SpaceFurniture(SSAGlCanvas c, SSANdModel m)
        {
            if (m.Tag != null)
            {
                float wt = c.Measure(m.Tag, 30), gap = c.Measure("  ", 30), wb = c.Measure(m.Body, 30), w = wt + gap + wb;
                c.Text(640 - w / 2, 36, m.Tag, 30, Cyan);
                c.Text(640 - w / 2 + wt + gap, 36, m.Body, 30, Cyan);
                if (m.Boxed) c.Box(640 - w / 2 - 12, 14, 640 + w / 2 + 12, 58, Cyan);
            }
            for (int i = 0; i < m.LeftCount; i++)
            {
                SSANdRow r = m.Left[i];
                c.Text(20, 38.1f + i * 38, r.Label, 22, Cyan);
                Draw(c, 112, 37.4f + i * 38, r.Text, r.Value, r.Format, null, 28, r.Color, -1);
            }
            for (int i = 0; i < m.RightCount; i++)
            {
                SSANdRow r = m.Right[i];
                float w = Draw(c, 1260, 37.4f + i * 38, r.Text, r.Value, r.Format, null, 28, r.Color, 1);
                c.Text(1260 - w - 12, 38.1f + i * 38, r.Label, 22, Cyan, 1);
            }
            if (!double.IsNaN(m.ScaleKm) && m.ScalePx > 10 && !m.Profile)
            {
                const float x1 = 1256;
                float x0 = x1 - m.ScalePx;
                c.Line(x0, 728, x1, 728, White);
                c.Line(x0, 718, x0, 738, White);
                c.Line(x1, 718, x1, 738, White);
                Draw(c, x1 - m.ScalePx / 2, 700.2f, null, m.ScaleKm, SSANdFormat.KmInt, null, 22, White, 0);
            }
        }

        private void ProfileBackground(SSAGlCanvas c, SSANdModel m)
        {
            float top = SSANdLayout.ProfileTop, bottom = SSANdLayout.ProfileBottom;
            c.Rect(16, top, 1264, bottom + 4, SSANdLayout.StripFill);
            c.Box(16, top, 1264, bottom + 4, Separator, 0, 2);
            c.Text(30, top + 20, "ALT KM", 22, Cyan);
            c.Text(SSANdLayout.ProfileX1, top + 20, "MIN", 22, Cyan, 1);
            float y0 = SSANdPlot.ProfileY(0, m.ProfileAltMax);
            c.Number(SSANdLayout.ProfileX0 - 12, y0, 0, 22, Grey, 1);
            if (!float.IsNaN(m.ProfileAtm))
                c.Number(SSANdLayout.ProfileX0 - 12, SSANdPlot.ProfileY(m.ProfileAtm, m.ProfileAltMax), m.ProfileAtm, 22, Cyan, 1);
            else c.Number(SSANdLayout.ProfileX0 - 12, SSANdPlot.ProfileY(m.ProfileAltMax * 0.8, m.ProfileAltMax),
                m.ProfileAltMax * 0.8, 22, Grey, 1);
            double step = Math.Max(1, m.ProfileTickMin) * 60;
            for (double t = 0; t <= m.ProfileSpan + 1; t += step)
            {
                float x = SSANdPlot.ProfileX(t, m.ProfileSpan);
                c.Line(x, y0, x, y0 + 8, Grey, 2);
                c.Number(x, 728.2f, t / 60, 22, Grey, 0, sign: true);
            }
        }

        private void TrackBackground(SSAGlCanvas c, SSANdModel m)
        {
            c.Rect(SSANdLayout.TrackX0, SSANdLayout.TrackY0, SSANdLayout.TrackX1, SSANdLayout.TrackY1, SSANdLayout.TrackFill);
        }

        private void TrackGrid(SSAGlCanvas c)
        {
            float x0 = SSANdLayout.TrackX0, x1 = SSANdLayout.TrackX1, y0 = SSANdLayout.TrackY0, y1 = SSANdLayout.TrackY1;
            for (int i = 0; i < 11; i++)
            {
                float x = SSANdPlot.Track(0, -150 + i * 30).x;
                c.Line(x, y0, x, y1, SSANdLayout.Grid, 2);
                c.Text(x, 714, LonLabels[i], 22, Grey, 0);
            }
            for (int lat = -60; lat <= 60; lat += 30)
            {
                float y = SSANdPlot.Track(lat, 0).y;
                c.Line(x0, y, x1, y, lat == 0 ? SSANdLayout.Equator : SSANdLayout.Grid, 2);
            }
            c.Text(x1 - 8, SSANdPlot.Track(0, 0).y + 18, "EQ", 22, Grey, 1);
            c.Box(x0, y0, x1, y1, Dim, 0, 2);
        }
    }
}
