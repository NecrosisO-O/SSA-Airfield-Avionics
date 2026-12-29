using System;
using UnityEngine;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    /// <summary>A conic patch in orbit-plane coordinates (km): r(f) = P / (1 + E cos f) around Offset, perifocal axes AxisP / AxisQ
    /// (already projected into the view plane), drawn from true anomaly F0 to F1 (rad).</summary>
    internal struct SSANdConic
    {
        internal double P, E, F0, F1, MaxRadius;
        internal Vector2 AxisP, AxisQ, Offset;
        internal Color Color;
        internal SSANdStroke Stroke;
        internal bool NoFit;              // excluded from the auto-zoom box (e.g. the far side of a long transfer)
    }

    internal struct SSANdSpaceMark
    {
        internal Vector2 P;               // plane km / (t s, alt km) / (lon, lat) depending on the view
        internal SSANdMarkKind Kind;
        internal Color Color;
        internal float Size;
        internal string Label, Suffix;
        internal double Value;
        internal SSANdFormat Format;
        internal Vector2 LabelOffset;
        internal sbyte Anchor;
        internal int LabelSize;
        internal bool NoFit;
    }

    internal struct SSANdSpacePoly
    {
        internal int Start, Count;
        internal Color Color;
        internal float Width;
        internal SSANdStroke Stroke;
    }

    internal struct SSANdSpaceRing
    {
        internal Vector2 C;
        internal float R;
        internal Color Color, Fill;
        internal bool Filled, NoFit;
    }

    /// <summary>
    /// Space views of the ND (KSP independent; filled by SSANdDisplay from the KSP patched conics or by the offline preview):
    /// orbit-plane view (true scale, own ship at 6 o'clock moving right; AUTO fit or manual zoom with own ship on top),
    /// orbit profile strip and equirectangular ground-track / arrival map.
    /// </summary>
    internal sealed class SSANdSpace
    {
        private const int MaxConics = 16, MaxPoints = 6000, MaxPolys = 64, MaxMarks = 64, MaxRings = 24;
        private readonly SSANdConic[] _conics = new SSANdConic[MaxConics];
        private readonly Vector2[] _points = new Vector2[MaxPoints];
        private readonly SSANdSpacePoly[] _polys = new SSANdSpacePoly[MaxPolys];
        private readonly SSANdSpaceMark[] _marks = new SSANdSpaceMark[MaxMarks];
        private readonly SSANdSpaceRing[] _rings = new SSANdSpaceRing[MaxRings];
        private int _conicCount, _pointCount, _polyCount, _markCount, _ringCount, _polyStart;
        private SSANdModel _m;
        private SSANdPlot _plot;
        private double _bodyKm, _atmKm, _rangeKm;
        private bool _manual, _profile, _moon;
        private Vector2 _ship, _shipDir;
        private string _orbitLabel;
        private double _orbitLabelKm;

        // ------------------------------------------------------------------------------------------ orbit plane
        internal void BeginOrbit(SSANdModel m, SSANdPlot plot, string tag, string body, bool boxed, double bodyKm, double atmKm,
            bool profile, bool manual, double rangeKm, Vector2 shipKm, Vector2 shipDir, bool moonColours = false)
        {
            _m = m;
            _plot = plot;
            plot.Begin(m);
            m.View = SSANdView.Orbit;
            m.Tag = tag;
            m.Body = body;
            m.Boxed = boxed;
            m.Manual = manual;
            m.Profile = profile && !manual;
            _bodyKm = bodyKm;
            _atmKm = atmKm;
            _manual = manual;
            _rangeKm = rangeKm;
            _profile = m.Profile;
            _ship = shipKm;
            _shipDir = shipDir.sqrMagnitude > 1e-9f ? shipDir.normalized : Vector2.right;
            _moon = moonColours;
            _conicCount = _pointCount = _polyCount = _markCount = _ringCount = 0;
            _orbitLabel = null;
        }

        internal void Conic(SSANdConic c)
        {
            if (_conicCount < MaxConics) _conics[_conicCount++] = c;
        }

        internal void BeginPoly() => _polyStart = _pointCount;

        internal void PolyPoint(Vector2 p)
        {
            if (_pointCount < MaxPoints) _points[_pointCount++] = p;
        }

        internal void EndPoly(Color color, SSANdStroke stroke = SSANdStroke.Solid, float width = 3)
        {
            if (_pointCount - _polyStart >= 2 && _polyCount < MaxPolys)
                _polys[_polyCount++] = new SSANdSpacePoly { Start = _polyStart, Count = _pointCount - _polyStart, Color = color, Width = width, Stroke = stroke };
            else _pointCount = _polyStart;
        }

        internal void Mark(SSANdSpaceMark k)
        {
            if (_markCount < MaxMarks) _marks[_markCount++] = k;
        }

        internal void Mark(Vector2 p, SSANdMarkKind kind, Color color, float size, string label = null, Vector2 labelOffset = default,
            int anchor = -1, int labelSize = 24, SSANdFormat format = SSANdFormat.Text, double value = 0, string suffix = null, bool noFit = false)
        {
            Mark(new SSANdSpaceMark { P = p, Kind = kind, Color = color, Size = size, Label = label, LabelOffset = labelOffset,
                Anchor = (sbyte)anchor, LabelSize = labelSize, Format = format, Value = value, Suffix = suffix, NoFit = noFit });
        }

        internal void Ring(Vector2 c, float rKm, Color color, bool noFit = false)
        {
            if (_ringCount < MaxRings) _rings[_ringCount++] = new SSANdSpaceRing { C = c, R = rKm, Color = color, NoFit = noFit };
        }

        internal void FilledRing(Vector2 c, float rKm, Color fill, Color edge, bool noFit = false)
        {
            if (_ringCount < MaxRings) _rings[_ringCount++] = new SSANdSpaceRing { C = c, R = rKm, Color = edge, Fill = fill, Filled = true, NoFit = noFit };
        }

        /// <summary>Manual zoom: "nn KM ORBIT" label next to the current orbit.</summary>
        internal void OrbitLabel(double altKm)
        {
            _orbitLabel = "KM ORBIT";
            _orbitLabelKm = altKm;
        }

        internal void FinishOrbit()
        {
            SSANdModel m = _m;
            SSANdPlot plot = _plot;
            float y1 = _profile ? SSANdLayout.ProfileTop - 10 : SSANdLayout.PlaneY1;
            float scale;
            Vector2 centre;
            if (_manual)
            {
                scale = (float)(330 / Math.Max(0.1, _rangeKm));
                centre = new Vector2(640, 560) + _ship * scale;          // flipped: screen = centre - scale * plane
                plot.BeginPlane(centre, scale, true);
            }
            else
            {
                // AUTO: fit body (+ atmosphere), own ship, the patches and the markers that matter
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                float br = (float)(_bodyKm + _atmKm);
                Grow(ref minX, ref minY, ref maxX, ref maxY, new Vector2(-br, -br));
                Grow(ref minX, ref minY, ref maxX, ref maxY, new Vector2(br, br));
                Grow(ref minX, ref minY, ref maxX, ref maxY, _ship);
                for (int i = 0; i < _conicCount; i++)
                {
                    SSANdConic c = _conics[i];
                    if (c.NoFit) continue;
                    for (int k = 0; k <= 64; k++)
                    {
                        double f = c.F0 + (c.F1 - c.F0) * k / 64, den = 1 + c.E * Math.Cos(f);
                        if (den <= 1e-6 || c.P / den > c.MaxRadius) continue;
                        Grow(ref minX, ref minY, ref maxX, ref maxY, c.Offset + SSANdPlot.ConicPoint(c.P, c.E, c.AxisP, c.AxisQ, f));
                    }
                }
                for (int i = 0; i < _ringCount; i++)
                {
                    if (_rings[i].NoFit) continue;
                    Grow(ref minX, ref minY, ref maxX, ref maxY, _rings[i].C - Vector2.one * _rings[i].R);
                    Grow(ref minX, ref minY, ref maxX, ref maxY, _rings[i].C + Vector2.one * _rings[i].R);
                }
                for (int i = 0; i < _markCount; i++)
                    if (!_marks[i].NoFit) Grow(ref minX, ref minY, ref maxX, ref maxY, _marks[i].P);
                float bx0 = _profile ? 300 : 150, bx1 = _profile ? 980 : 1130, by0 = _profile ? 70 : 80, by1 = _profile ? 450 : 722;
                scale = Mathf.Min((bx1 - bx0) / Mathf.Max(1e-3f, maxX - minX), (by1 - by0) / Mathf.Max(1e-3f, maxY - minY));
                centre = new Vector2((bx0 + bx1) * 0.5f - (minX + maxX) * 0.5f * scale, (by0 + by1) * 0.5f - (minY + maxY) * 0.5f * scale);
                plot.BeginPlane(centre, scale, false);
            }
            plot.ClipRect(SSANdLayout.PlaneX0, SSANdLayout.PlaneY0, SSANdLayout.PlaneX1, y1);
            m.DiscClip = new Rect(SSANdLayout.PlaneX0, SSANdLayout.PlaneY0, SSANdLayout.PlaneX1 - SSANdLayout.PlaneX0, y1 - SSANdLayout.PlaneY0);

            // body, atmosphere
            Vector2 o = plot.Plane(0, 0);
            float rb = (float)(_bodyKm * scale), ra = (float)((_bodyKm + _atmKm) * scale);
            plot.BigDisc(o, rb, _moon ? SSANdLayout.MoonFill : SSANdLayout.BodyFill);
            plot.BigRing(o, rb, _moon ? Grey : SSANdLayout.BodyEdge, 2);
            if (_atmKm > 0)
            {
                plot.BigRing(o, ra, SSANdLayout.AtmRing, 2);
                if (_manual)
                {
                    float dx = -300, dy = ra * ra - dx * dx;
                    if (dy > 0)
                    {
                        Vector2 q = new Vector2(o.x + dx, o.y - Mathf.Sqrt(dy));
                        plot.Text(new Vector2(q.x, q.y + 30), "ATM ", 22, SSANdLayout.AtmText, -1, true, SSANdFormat.Integer, _atmKm, " KM");
                    }
                }
                else if (ra > 200)
                {
                    // "ATM" on the ring, at the candidate angle farthest from the markers / dashed paths / own ship
                    float best = -1, bestAngle = 140;
                    for (int k = 0; k < 4; k++)
                    {
                        float cand = k == 0 ? 140 : k == 1 ? 220 : k == 2 ? 40 : 320, score = float.MaxValue;
                        Vector2 q = new Vector2(Mathf.Sin(cand * Mathf.Deg2Rad), Mathf.Cos(cand * Mathf.Deg2Rad)) * (float)(_bodyKm + _atmKm);
                        for (int i = 0; i < _markCount; i++) score = Mathf.Min(score, (_marks[i].P - q).magnitude);
                        for (int i = 0; i < _polyCount; i++)
                            for (int j = 0; j < _polys[i].Count; j += 4) score = Mathf.Min(score, (_points[_polys[i].Start + j] - q).magnitude);
                        score = Mathf.Min(score, (_ship - q).magnitude);
                        for (int i = 0; i < _conicCount; i++)
                        {
                            SSANdConic cc = _conics[i];
                            if (cc.Stroke == SSANdStroke.Solid) continue;
                            for (int j = 0; j <= 32; j++)
                            {
                                double f = cc.F0 + (cc.F1 - cc.F0) * j / 32;
                                score = Mathf.Min(score, (cc.Offset + SSANdPlot.ConicPoint(cc.P, cc.E, cc.AxisP, cc.AxisQ, f) - q).magnitude);
                            }
                        }
                        if (score > best) { best = score; bestAngle = cand; }
                    }
                    Vector2 d2 = new Vector2(Mathf.Sin(bestAngle * Mathf.Deg2Rad), Mathf.Cos(bestAngle * Mathf.Deg2Rad));
                    Vector2 p2 = o + d2 * ra;
                    bool right = d2.x > 0, upper = d2.y < 0;
                    plot.Text(new Vector2(p2.x + (right ? -10 : 10), p2.y + (upper ? -13.8f : 24)), "ATM", 22, SSANdLayout.AtmText, right ? 1 : -1, true);
                }
            }
            for (int i = 0; i < _ringCount; i++)
            {
                SSANdSpaceRing r = _rings[i];
                Vector2 c = plot.Plane(r.C.x, r.C.y);
                float px = r.R * scale;
                if (r.Filled)
                {
                    if (px < 9) px = 9;
                    if (plot.Inside(c, -px)) plot.Disc(c, px, r.Fill);
                    plot.Ring(c, px, r.Color, 2);
                }
                else if (px > 2) plot.BigRing(c, px, r.Color, 2);
            }
            for (int i = 0; i < _conicCount; i++) DrawConic(_conics[i], scale);
            for (int i = 0; i < _polyCount; i++)
            {
                SSANdSpacePoly p = _polys[i];
                plot.BeginPath(p.Color, p.Width, p.Stroke);
                for (int k = 0; k < p.Count; k++) plot.To(plot.Plane(_points[p.Start + k].x, _points[p.Start + k].y));
                plot.EndPath();
            }
            for (int i = 0; i < _markCount; i++)
            {
                SSANdSpaceMark k = _marks[i];
                EmitMark(k, plot.Plane(k.P.x, k.P.y));
            }
            Vector2 s = plot.Plane(_ship.x, _ship.y);
            Vector2 d = _manual ? -_shipDir : _shipDir;
            plot.Mark(s, SSANdMarkKind.Ship, White, 1, Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg);
            if (_manual && _orbitLabel != null)
            {
                float r = (s - o).magnitude, dx = 330, dy = r * r - dx * dx;
                if (dy > 0) plot.Text(new Vector2(o.x + dx, o.y - Mathf.Sqrt(dy) - 60), null, 22, White, 1, true, SSANdFormat.Integer, _orbitLabelKm, " KM ORBIT");
            }
            m.ScaleKm = SSANdPlot.NiceScale(scale, out m.ScalePx);
        }

        private static void Grow(ref float minX, ref float minY, ref float maxX, ref float maxY, Vector2 p)
        {
            if (float.IsNaN(p.x) || float.IsNaN(p.y)) return;
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
        }

        private void DrawConic(SSANdConic c, float scale)
        {
            _plot.BeginPath(c.Color, 3, c.Stroke);
            if (!_manual)
            {
                _plot.Conic(c.P, c.E, c.AxisP, c.AxisQ, c.F0, c.F1, c.Offset.x, c.Offset.y, 240, c.MaxRadius);
                _plot.EndPath();
                return;
            }
            // manual zoom: resample densely only where the conic is near the visible window
            float halfKm = 900 / scale;
            Vector2 view = (new Vector2(640, 400) - _plot.PlaneCentre) / -scale;
            const int coarse = 360;
            int runStart = -1;
            for (int k = 0; k <= coarse; k++)
            {
                double f = c.F0 + (c.F1 - c.F0) * k / coarse, den = 1 + c.E * Math.Cos(f);
                bool near = den > 1e-6 && c.P / den <= c.MaxRadius &&
                    (c.Offset + SSANdPlot.ConicPoint(c.P, c.E, c.AxisP, c.AxisQ, f) - view).magnitude < halfKm + c.P * 0.02;
                if (near && runStart < 0) runStart = Math.Max(0, k - 1);
                if ((!near || k == coarse) && runStart >= 0)
                {
                    int end = near ? k : Math.Min(coarse, k);
                    double fa = c.F0 + (c.F1 - c.F0) * runStart / coarse, fb = c.F0 + (c.F1 - c.F0) * end / coarse;
                    _plot.Break();
                    _plot.Conic(c.P, c.E, c.AxisP, c.AxisQ, fa, fb, c.Offset.x, c.Offset.y, 400, c.MaxRadius);
                    runStart = -1;
                }
            }
            _plot.EndPath();
        }

        private void EmitMark(SSANdSpaceMark k, Vector2 s)
        {
            if (float.IsNaN(s.x) || !_plot.Inside(s)) return;
            _plot.Mark(s, k.Kind, k.Color, k.Size);
            if (k.Label != null || k.Format != SSANdFormat.Text)
                _plot.Text(s + k.LabelOffset, k.Label, k.LabelSize, k.Color, k.Anchor, true, k.Format, k.Value, k.Suffix);
        }

        // ------------------------------------------------------------------------------------------ profile strip
        private double _span;
        private float _altMax;

        internal void BeginProfile(double spanSeconds, float altMaxKm, float atmKm, float tickMinutes)
        {
            _span = spanSeconds;
            _altMax = altMaxKm;
            _m.ProfileSpan = spanSeconds;
            _m.ProfileAltMax = altMaxKm;
            _m.ProfileAtm = atmKm > 0 ? atmKm : float.NaN;
            _m.ProfileTickMin = tickMinutes;
            _plot.ClipRect(16, SSANdLayout.ProfileTop + 2, 1264, SSANdLayout.ProfileBottom + 2);
            if (atmKm > 0)
            {
                float y = SSANdPlot.ProfileY(atmKm, altMaxKm);
                _plot.Segment(new Vector2(SSANdLayout.ProfileX0, y), new Vector2(SSANdLayout.ProfileX1, y), SSANdLayout.ProfileAtm, 3, SSANdStroke.Dash);
                _plot.Text(new Vector2(SSANdPlot.ProfileX(spanSeconds * 0.047, spanSeconds), y + 22 - 7.8f), "ATM", 22, SSANdLayout.AtmText);
            }
        }

        internal Vector2 ProfilePoint(double t, double altKm) =>
            new Vector2(SSANdPlot.ProfileX(t, _span), SSANdPlot.ProfileY(Math.Max(-_altMax * 0.04, Math.Min(_altMax * 1.05, altKm)), _altMax));

        internal void ProfilePath(Color color, SSANdStroke stroke) => _plot.BeginPath(color, 3, stroke);
        internal void ProfileTo(double t, double altKm) => _plot.To(ProfilePoint(t, altKm));
        internal void ProfileEnd() => _plot.EndPath();

        internal void ProfileMark(double t, double altKm, SSANdMarkKind kind, Color color, float size, float angle = 0,
            string label = null, Vector2 offset = default, int anchor = -1, SSANdFormat format = SSANdFormat.Text, double value = 0, string suffix = null)
        {
            Vector2 s = ProfilePoint(t, altKm);
            if (!_plot.Inside(s)) return;
            _plot.Mark(s, kind, color, size, angle);
            if (label != null || format != SSANdFormat.Text) _plot.Text(s + offset, label, 22, color, anchor, false, format, value, suffix);
        }

        // ------------------------------------------------------------------------------------------ ground track
        internal void BeginTrack(SSANdModel m, SSANdPlot plot, string tag, string body, bool boxed)
        {
            _m = m;
            _plot = plot;
            plot.Begin(m);
            m.View = SSANdView.Track;
            m.Tag = tag;
            m.Body = body;
            m.Boxed = boxed;
            plot.ClipRect(SSANdLayout.TrackX0 + 1, SSANdLayout.TrackY0 + 1, SSANdLayout.TrackX1 - 1, SSANdLayout.TrackY1 - 1);
        }

        /// <summary>Land shading from a lat/lon grid (row 0 = north), run-length merged into rectangles.</summary>
        internal void Land(bool[] land, int w, int h)
        {
            if (land == null) return;
            float cw = (SSANdLayout.TrackX1 - SSANdLayout.TrackX0) / w, ch = (SSANdLayout.TrackY1 - SSANdLayout.TrackY0) / h;
            for (int y = 0; y < h; y++)
            {
                int run = -1;
                for (int x = 0; x <= w; x++)
                {
                    bool l = x < w && land[y * w + x];
                    if (l && run < 0) run = x;
                    if (!l && run >= 0)
                    {
                        _plot.Rect(SSANdLayout.TrackX0 + run * cw, SSANdLayout.TrackY0 + y * ch, SSANdLayout.TrackX0 + x * cw, SSANdLayout.TrackY0 + (y + 1) * ch, SSANdLayout.Land);
                        run = -1;
                    }
                }
            }
        }

        internal void TrackPath(Color color, SSANdStroke stroke = SSANdStroke.Solid) => _plot.BeginPath(color, 3, stroke);
        internal void TrackTo(double lat, double lon) => _plot.TrackTo(lat, lon);
        internal void TrackBreak() => _plot.Break();
        internal void TrackEnd() => _plot.EndPath();

        internal void TrackMark(double lat, double lon, SSANdMarkKind kind, Color color, float size, float angle = 0,
            string label = null, Vector2 offset = default, int anchor = 0, int labelSize = 22)
        {
            Vector2 s = SSANdPlot.Track(lat, lon);
            if (!_plot.Inside(s)) return;
            _plot.Mark(s, kind, color, size, angle);
            if (label != null) _plot.Text(s + offset, label, labelSize, color, anchor, false);
        }
    }
}
