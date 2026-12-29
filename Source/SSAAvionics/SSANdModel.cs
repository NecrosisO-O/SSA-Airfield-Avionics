using System;
using UnityEngine;

namespace SSAAvionics
{
    // ND (navigation display) data model. UnityEngine only (no KSP types) so the offline Unity preview can fill and render
    // it. All geometry is projected into page pixels (1280 x 800, y down) by SSANdPlot before the renderer sees it; the
    // renderer only strokes paths, draws symbols / text and the fixed furniture (compass, data blocks, softkeys).
    internal enum SSANdView { Nav, Orbit, Track }
    internal enum SSANdMode { App, Vor, Map, Pln }
    internal enum SSANdStroke : byte { Solid, Dash, ShortDash, LongDash }
    internal enum SSANdMarkKind : byte { Star, Airport, Station, Impact, Target, Node, Dot, AtmTick, Ship, Aircraft, ArrowLeft, ArrowRight }
    internal enum SSANdFormat : byte { Text, Km, KmInt, Time, SignedTime, Degrees, Speed, Integer, Decimal1, Metres }

    [Flags]
    internal enum SSANdOverlay { None = 0, Sta = 1, Wpt = 2, Arpt = 4, Data = 8, Pos = 16 }

    internal struct SSANdPath
    {
        internal int Start, Count;
        internal Color Color;
        internal float Width;
        internal SSANdStroke Stroke;
    }

    internal struct SSANdMark
    {
        internal Vector2 P;
        internal SSANdMarkKind Kind;
        internal Color Color;
        internal float Size, Angle;      // Angle: screen degrees, 0 = up, clockwise (aircraft / ship / arrows)
    }

    internal struct SSANdText
    {
        internal Vector2 P;              // P.y = vertical centre of the capitals (SSAGlCanvas convention)
        internal string Text, Suffix;    // Format == Text: Text only; otherwise Text + formatted Value + Suffix
        internal double Value;
        internal SSANdFormat Format;
        internal Color Color;
        internal int Size;
        internal sbyte Anchor;           // -1 left, 0 centre, 1 right
        internal sbyte Arrow;            // -1: left arrow drawn in front of the text, +1: right arrow after it
    }

    internal struct SSANdRow
    {
        internal string Label, Text;
        internal double Value;
        internal SSANdFormat Format;
        internal Color Color;
    }

    internal struct SSANdDisc
    {
        internal Vector2 C;
        internal float R, From, To;      // From/To: canvas degrees (0 = right, clockwise); a full disc is 0..360
        internal Color Fill;
    }

    internal struct SSANdRect
    {
        internal float X0, Y0, X1, Y1;
        internal Color Color;
    }

    internal static class SSANdLayout
    {
        internal const int W = 1280, H = 800;
        // Layout "B" (737 MAX wide ND): expanded modes = aircraft at (640, 640), arc radius 500, +-62 deg, map clip y < 756.
        internal static readonly Vector2 ExpandedA = new Vector2(640, 640), CentredA = new Vector2(640, 430);
        internal const float ExpandedR = 500, CentredR = 300, Span = 62, MapBottom = 756;
        // With VSD the compass retains the selected range and the lower 256 px are reserved for the section.
        internal const float SplitBottom = 496;
        // Space views.
        internal const float PlaneX0 = 16, PlaneX1 = 1264, PlaneY0 = 64, PlaneY1 = 752;
        internal const float ProfileTop = 468, ProfileBottom = 742, ProfileX0 = 120, ProfileX1 = 1250;
        internal const float TrackX0 = 20, TrackX1 = 1260, TrackY0 = 76, TrackY1 = 696;
        internal static readonly Color BodyFill = SSADisplayStyle.Rgb(22, 44, 78), BodyEdge = SSADisplayStyle.Rgb(70, 110, 160),
            AtmRing = SSADisplayStyle.Rgb(40, 130, 170), AtmText = SSADisplayStyle.Rgb(90, 170, 210), MoonFill = SSADisplayStyle.Rgb(70, 72, 78),
            OrbitWhite = SSADisplayStyle.Rgb(235, 238, 242), NodeBlue = SSADisplayStyle.Rgb(80, 150, 255),
            SoiRing = SSADisplayStyle.Rgb(90, 160, 180), MoonOrbit = SSADisplayStyle.Rgb(110, 114, 122),
            Terrain = SSADisplayStyle.Rgb(120, 96, 60), ProfileAtm = SSADisplayStyle.Rgb(40, 150, 190),
            VsdLand = SSADisplayStyle.Rgb(101, 77, 46), VsdRidge = SSADisplayStyle.Rgb(202, 162, 101), VsdSea = SSADisplayStyle.Rgb(26, 66, 99),
            StripFill = SSADisplayStyle.Rgb(8, 12, 20), TrackFill = SSADisplayStyle.Rgb(10, 16, 26),
            Land = SSADisplayStyle.Rgb(30, 42, 38), Grid = SSADisplayStyle.Rgb(34, 40, 52), Equator = SSADisplayStyle.Rgb(60, 70, 86);
    }

    internal sealed class SSANdModel
    {
        internal const int MaxPoints = 16000, MaxPaths = 480, MaxMarks = 256, MaxTexts = 256, MaxDiscs = 24, MaxRects = 3000;

        internal SSANdView View;
        internal SSANdMode Mode;
        internal bool Centred;
        internal string ViewKey, BodyKey;

        internal readonly Vector2[] Points = new Vector2[MaxPoints];
        internal readonly SSANdPath[] Paths = new SSANdPath[MaxPaths];
        internal readonly SSANdMark[] Marks = new SSANdMark[MaxMarks];
        internal readonly SSANdText[] Texts = new SSANdText[MaxTexts];
        internal readonly SSANdDisc[] Discs = new SSANdDisc[MaxDiscs];
        internal readonly SSANdRect[] Rects = new SSANdRect[MaxRects];
        internal int PointCount, PathCount, MarkCount, TextCount, DiscCount, RectCount;

        // ---- nav map (MAP / PLN / APP / VOR)
        internal float Up, Heading, SelHeading, Gs, Tas, AltArcPx, Xtk, HalfRingPx;
        internal bool HeadingLine;
        internal double RangeKm;
        internal bool Global, NorthUp, CentreModified;
        internal bool Terrain, Vsd, LocalMap;
        internal Vector2 MapAnchor => Vsd ? new Vector2(640, Centred ? 302 : 438) :
            Centred ? SSANdLayout.CentredA : SSANdLayout.ExpandedA;
        internal float MapRadius => Vsd ? (Centred ? 175 : 306) : Centred ? SSANdLayout.CentredR : SSANdLayout.ExpandedR;
        internal float MapBottom => Vsd ? SSANdLayout.SplitBottom : SSANdLayout.MapBottom;
        internal string ActiveName, CentreFix, ModeTag;
        internal double ActiveKm, ActiveEte, CentreAltitude;
        internal int Overlays;
        internal bool Traj;
        internal double TrajAlongKm, TrajCrossKm, TrajTime;
        // APP / VOR
        internal bool NavTuned, NavSignal, LocValid, GsValid;
        internal string NavIdent;
        internal float NavFreq, NavCourse, LocDots, GsDots;
        internal double NavDme;

        // ---- space views (ORB plane / TRACK / arrival)
        internal string Tag, Body;
        internal bool Boxed, Manual;
        internal readonly SSANdRow[] Left = new SSANdRow[6], Right = new SSANdRow[4];
        internal int LeftCount, RightCount;
        internal float ScalePx;
        internal double ScaleKm;
        internal bool Profile;
        internal float ProfileAltMax, ProfileAtm, ProfileTickMin;
        internal double ProfileSpan;
        internal bool TrackGrid;
        internal Rect DiscClip = new Rect(0, 0, SSANdLayout.W, SSANdLayout.H);

        internal void Clear()
        {
            PointCount = PathCount = MarkCount = TextCount = DiscCount = RectCount = 0;
            Up = Heading = 0;
            SelHeading = Gs = Tas = AltArcPx = Xtk = HalfRingPx = float.NaN;
            HeadingLine = false;
            RangeKm = 0;
            Global = NorthUp = Centred = CentreModified = Terrain = Vsd = LocalMap = false;
            ActiveName = CentreFix = ModeTag = null;
            ActiveKm = ActiveEte = CentreAltitude = double.NaN;
            Overlays = 0;
            Traj = false;
            NavTuned = NavSignal = LocValid = GsValid = false;
            NavIdent = null;
            NavFreq = NavCourse = LocDots = GsDots = 0;
            NavDme = double.NaN;
            Tag = Body = null;
            Boxed = Manual = Profile = TrackGrid = false;
            LeftCount = RightCount = 0;
            ScalePx = 0;
            ScaleKm = double.NaN;
            ProfileAtm = float.NaN;
            DiscClip = new Rect(0, 0, SSANdLayout.W, SSANdLayout.H);
        }

        internal void AddLeft(string label, double value, SSANdFormat format, Color color, string text = null)
        {
            if (LeftCount < Left.Length) Left[LeftCount++] = new SSANdRow { Label = label, Value = value, Format = format, Color = color, Text = text };
        }

        internal void AddRight(string label, double value, SSANdFormat format, Color color, string text = null)
        {
            if (RightCount < Right.Length) Right[RightCount++] = new SSANdRow { Label = label, Value = value, Format = format, Color = color, Text = text };
        }
    }

    /// <summary>
    /// Fills an <see cref="SSANdModel"/> with projected, clipped geometry. Nav map: azimuthal equidistant projection centred
    /// on a point of a spherical body (great circles through the centre are straight lines, distances are true). Space
    /// views: orbit-plane coordinates (km) scaled to the screen, equirectangular ground-track map, orbit profile strip.
    /// Clipping is done here (CPU, segment vs circle / rectangle), so the renderer needs no stencil.
    /// </summary>
    internal sealed class SSANdPlot
    {
        private SSANdModel _m;
        // clip region: rectangle and optional circle
        private float _cx0, _cy0, _cx1, _cy1, _clipR;
        private Vector2 _clipC;
        private bool _clipCircle;
        // current path
        private bool _inPath, _haveLast, _runOpen;
        private Vector2 _last;
        private int _runStart;
        private Color _pathColor;
        private float _pathWidth;
        private SSANdStroke _pathStroke;

        // nav projection
        private double _ax, _ay, _az, _ex, _ey, _nx, _ny, _nz, _sinUp, _cosUp, _bodyKm;
        internal float Ppk { get; private set; }
        internal Vector2 A { get; private set; }

        // plane projection
        private Vector2 _planeC;
        private float _planeScale;
        private bool _planeFlip;

        internal void Begin(SSANdModel model)
        {
            _m = model;
            ClipRect(0, 0, SSANdLayout.W, SSANdLayout.H);
        }
        internal SSANdModel Model => _m;

        // ------------------------------------------------------------------------------------------ clipping
        internal void ClipRect(float x0, float y0, float x1, float y1)
        {
            _cx0 = x0; _cy0 = y0; _cx1 = x1; _cy1 = y1;
            _clipCircle = false;
        }

        internal void ClipCircle(Vector2 c, float r)
        {
            _clipC = c;
            _clipR = r;
            _clipCircle = true;
        }

        internal bool Inside(Vector2 p, float margin = 0)
        {
            if (p.x < _cx0 + margin || p.x > _cx1 - margin || p.y < _cy0 + margin || p.y > _cy1 - margin) return false;
            return !_clipCircle || (p - _clipC).sqrMagnitude <= (_clipR - margin) * (_clipR - margin);
        }

        // Parametric clip of a -> b; returns false when nothing is visible.
        private bool ClipSegment(Vector2 a, Vector2 b, out float t0, out float t1)
        {
            t0 = 0; t1 = 1;
            Vector2 d = b - a;
            if (!Edge(-d.x, a.x - _cx0, ref t0, ref t1) || !Edge(d.x, _cx1 - a.x, ref t0, ref t1) ||
                !Edge(-d.y, a.y - _cy0, ref t0, ref t1) || !Edge(d.y, _cy1 - a.y, ref t0, ref t1)) return false;
            if (_clipCircle)
            {
                Vector2 f = a - _clipC;
                float qa = Vector2.Dot(d, d), qb = 2 * Vector2.Dot(f, d), qc = Vector2.Dot(f, f) - _clipR * _clipR;
                if (qa < 1e-6f) return qc <= 0;
                float disc = qb * qb - 4 * qa * qc;
                if (disc <= 0) return false;
                float s = Mathf.Sqrt(disc);
                t0 = Mathf.Max(t0, (-qb - s) / (2 * qa));
                t1 = Mathf.Min(t1, (-qb + s) / (2 * qa));
            }
            return t1 > t0;
        }

        private static bool Edge(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) < 1e-9f) return q >= 0;
            float r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        // ------------------------------------------------------------------------------------------ paths
        internal void BeginPath(Color color, float width = 3, SSANdStroke stroke = SSANdStroke.Solid)
        {
            _inPath = true;
            _haveLast = _runOpen = false;
            _pathColor = color;
            _pathWidth = width;
            _pathStroke = stroke;
        }

        internal void To(Vector2 p)
        {
            if (!_inPath) return;
            if (float.IsNaN(p.x) || float.IsNaN(p.y)) { CloseRun(); _haveLast = false; return; }
            if (!_haveLast) { _last = p; _haveLast = true; return; }
            Vector2 a = _last;
            _last = p;
            if (!ClipSegment(a, p, out float t0, out float t1)) { CloseRun(); return; }
            if (t0 > 1e-5f || !_runOpen)
            {
                CloseRun();
                if (!AddPoint(a + (p - a) * t0)) return;
                _runOpen = true;
            }
            AddPoint(a + (p - a) * t1);
            if (t1 < 1 - 1e-5f) CloseRun();
        }

        /// <summary>Lift the pen (next To starts a new run).</summary>
        internal void Break()
        {
            CloseRun();
            _haveLast = false;
        }

        internal void EndPath()
        {
            CloseRun();
            _inPath = false;
        }

        private bool AddPoint(Vector2 p)
        {
            if (_m.PointCount >= SSANdModel.MaxPoints) return false;
            if (!_runOpen) _runStart = _m.PointCount;
            _m.Points[_m.PointCount++] = p;
            return true;
        }

        private void CloseRun()
        {
            if (!_runOpen) return;
            _runOpen = false;
            int count = _m.PointCount - _runStart;
            if (count < 2 || _m.PathCount >= SSANdModel.MaxPaths) { _m.PointCount = _runStart; return; }
            _m.Paths[_m.PathCount++] = new SSANdPath { Start = _runStart, Count = count, Color = _pathColor, Width = _pathWidth, Stroke = _pathStroke };
        }

        internal void Segment(Vector2 a, Vector2 b, Color color, float width = 3, SSANdStroke stroke = SSANdStroke.Solid)
        {
            BeginPath(color, width, stroke);
            To(a);
            To(b);
            EndPath();
        }

        /// <summary>Circle (or arc) in screen space as a clipped path. Angles: canvas degrees (0 = right, clockwise).</summary>
        internal void Ring(Vector2 c, float r, Color color, float width = 3, SSANdStroke stroke = SSANdStroke.Solid, float from = 0, float to = 360)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(to - from) / 360f * Mathf.Clamp(r * 0.5f, 48, 360)), 8, 360);
            BeginPath(color, width, stroke);
            for (int i = 0; i <= n; i++)
            {
                float a = Mathf.Lerp(from, to, (float)i / n) * Mathf.Deg2Rad;
                To(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            EndPath();
        }

        internal void Mark(Vector2 p, SSANdMarkKind kind, Color color, float size = 12, float angle = 0, bool clip = true)
        {
            if (clip && !Inside(p)) return;
            if (_m.MarkCount < SSANdModel.MaxMarks)
                _m.Marks[_m.MarkCount++] = new SSANdMark { P = p, Kind = kind, Color = color, Size = size, Angle = angle };
        }

        /// <summary>Adds a label; with clip, the whole (estimated) text extent must be inside the clip region.</summary>
        internal bool Text(Vector2 p, string text, int size, Color color, int anchor = -1, bool clip = false,
            SSANdFormat format = SSANdFormat.Text, double value = 0, string suffix = null, int arrow = 0)
        {
            if (text == null && format == SSANdFormat.Text) return false;
            if (clip)
            {
                float w = EstimateWidth(text, format, suffix, size);
                float x0 = p.x - w * (anchor + 1) * 0.5f;
                if (!Inside(new Vector2(x0, p.y - size * 0.35f)) || !Inside(new Vector2(x0 + w, p.y - size * 0.35f)) ||
                    !Inside(new Vector2(x0, p.y + size * 0.35f)) || !Inside(new Vector2(x0 + w, p.y + size * 0.35f))) return false;
            }
            if (_m.TextCount >= SSANdModel.MaxTexts) return false;
            _m.Texts[_m.TextCount++] = new SSANdText { P = p, Text = text, Suffix = suffix, Value = value, Format = format, Color = color, Size = size, Anchor = (sbyte)anchor, Arrow = (sbyte)arrow };
            return true;
        }

        internal static float EstimateWidth(string text, SSANdFormat format, string suffix, int size)
        {
            int n = (text?.Length ?? 0) + (suffix?.Length ?? 0) + (format == SSANdFormat.Text ? 0 : 7);
            return n * size * 0.64f;
        }

        internal void Disc(Vector2 c, float r, Color fill, float from = 0, float to = 360)
        {
            if (_m.DiscCount < SSANdModel.MaxDiscs) _m.Discs[_m.DiscCount++] = new SSANdDisc { C = c, R = r, From = from, To = to, Fill = fill };
        }

        /// <summary>Filled disc that may be much larger than the screen: only the visible angular window is tessellated.</summary>
        internal void BigDisc(Vector2 c, float r, Color fill)
        {
            Vector2 screen = new Vector2(SSANdLayout.W * 0.5f, SSANdLayout.H * 0.5f);
            float dist = (screen - c).magnitude;
            if (r < 1500 || dist < 1) { Disc(c, r, fill); return; }
            if (dist - r > 1000) return;                                  // disc entirely off-screen
            float centre = Mathf.Atan2(screen.y - c.y, screen.x - c.x) * Mathf.Rad2Deg;
            float half = Mathf.Min(180, Mathf.Asin(Mathf.Min(1, 1600 / dist)) * Mathf.Rad2Deg + 2);
            Disc(c, r, fill, centre - half, centre + half);
        }

        /// <summary>Ring (outline) that may be much larger than the screen: only the visible window is sampled densely.</summary>
        internal void BigRing(Vector2 c, float r, Color color, float width = 3, SSANdStroke stroke = SSANdStroke.Solid)
        {
            Vector2 screen = new Vector2(SSANdLayout.W * 0.5f, SSANdLayout.H * 0.5f);
            float dist = (screen - c).magnitude;
            if (r < 1500 || dist < 1) { Ring(c, r, color, width, stroke); return; }
            if (Mathf.Abs(dist - r) > 1000) return;
            float centre = Mathf.Atan2(screen.y - c.y, screen.x - c.x) * Mathf.Rad2Deg;
            float half = Mathf.Min(180, Mathf.Asin(Mathf.Min(1, 1600 / dist)) * Mathf.Rad2Deg + 2);
            BeginPath(color, width, stroke);
            const int n = 240;
            for (int i = 0; i <= n; i++)
            {
                float a = (centre - half + 2 * half * i / n) * Mathf.Deg2Rad;
                To(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            EndPath();
        }

        internal void Rect(float x0, float y0, float x1, float y1, Color color)
        {
            if (_m.RectCount < SSANdModel.MaxRects) _m.Rects[_m.RectCount++] = new SSANdRect { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Color = color };
        }

        // ------------------------------------------------------------------------------------------ nav projection
        /// <summary>Azimuthal equidistant projection centred on (lat, lon), <paramref name="up"/> bearing at the top,
        /// centre at screen point <paramref name="a"/>, <paramref name="ppk"/> pixels per km.</summary>
        internal void BeginNav(double lat, double lon, float up, float ppk, Vector2 a, double bodyRadiusKm)
        {
            Unit(lat, lon, out _ax, out _ay, out _az);
            double la = lat * Math.PI / 180, lo = lon * Math.PI / 180;
            _ex = -Math.Sin(lo); _ey = Math.Cos(lo);
            _nx = -Math.Sin(la) * Math.Cos(lo); _ny = -Math.Sin(la) * Math.Sin(lo); _nz = Math.Cos(la);
            _sinUp = Math.Sin(up * Math.PI / 180);
            _cosUp = Math.Cos(up * Math.PI / 180);
            Ppk = ppk;
            A = a;
            _bodyKm = bodyRadiusKm;
        }

        internal static void Unit(double lat, double lon, out double x, out double y, out double z)
        {
            double la = lat * Math.PI / 180, lo = lon * Math.PI / 180, c = Math.Cos(la);
            x = c * Math.Cos(lo);
            y = c * Math.Sin(lo);
            z = Math.Sin(la);
        }

        internal Vector2 Project(double lat, double lon)
        {
            Unit(lat, lon, out double x, out double y, out double z);
            return ProjectUnit(x, y, z, out _);
        }

        internal Vector2 ProjectUnit(double x, double y, double z, out double distKm)
        {
            double c = x * _ax + y * _ay + z * _az;
            double e = x * _ex + y * _ey;
            double n = x * _nx + y * _ny + z * _nz;
            double s = Math.Sqrt(e * e + n * n);
            distKm = Math.Atan2(s, c) * _bodyKm;
            if (s < 1e-12) return A;
            double r = distKm * Ppk / s;
            // bearing beta: sin = e/s, cos = n/s; relative to up: sin(beta - up), cos(beta - up)
            double sx = e * _cosUp - n * _sinUp, cy = n * _cosUp + e * _sinUp;
            return new Vector2((float)(A.x + r * sx), (float)(A.y - r * cy));
        }

        /// <summary>Great-circle leg as a clipped path (subdivided every 2 deg of arc and at most ~24 px).</summary>
        internal void GreatCircle(double lat1, double lon1, double lat2, double lon2, bool continuePath = false)
        {
            Unit(lat1, lon1, out double x1, out double y1, out double z1);
            Unit(lat2, lon2, out double x2, out double y2, out double z2);
            double dot = Math.Max(-1, Math.Min(1, x1 * x2 + y1 * y2 + z1 * z2));
            double cx = y1 * z2 - z1 * y2, cy = z1 * x2 - x1 * z2, cz = x1 * y2 - y1 * x2;
            double omega = Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), dot);
            int n = (int)Math.Ceiling(Math.Max(omega * 180 / Math.PI / 2, omega * _bodyKm * Ppk / 24));
            n = Math.Max(1, Math.Min(160, n));
            double so = Math.Sin(omega);
            for (int i = continuePath ? 1 : 0; i <= n; i++)
            {
                double t = (double)i / n, a, b;
                if (so < 1e-9) { a = 1 - t; b = t; }
                else { a = Math.Sin((1 - t) * omega) / so; b = Math.Sin(t * omega) / so; }
                double x = a * x1 + b * x2, y = a * y1 + b * y2, z = a * z1 + b * z2;
                double len = Math.Sqrt(x * x + y * y + z * z);
                To(ProjectUnit(x / len, y / len, z / len, out _));
            }
        }

        /// <summary>Point at distance/bearing from (lat, lon) on the sphere.</summary>
        internal static void Destination(double lat, double lon, double bearingDeg, double distKm, double bodyKm, out double lat2, out double lon2)
        {
            double d = distKm / bodyKm, b = bearingDeg * Math.PI / 180, p1 = lat * Math.PI / 180, l1 = lon * Math.PI / 180;
            double p2 = Math.Asin(Math.Max(-1, Math.Min(1, Math.Sin(p1) * Math.Cos(d) + Math.Cos(p1) * Math.Sin(d) * Math.Cos(b))));
            double l2 = l1 + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(p1), Math.Cos(d) - Math.Sin(p1) * Math.Sin(p2));
            lat2 = p2 * 180 / Math.PI;
            lon2 = l2 * 180 / Math.PI;
        }

        internal static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
            double y = Math.Sin(dl) * Math.Cos(p2), x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }

        internal static double DistanceKm(double lat1, double lon1, double lat2, double lon2, double bodyKm)
        {
            Unit(lat1, lon1, out double x1, out double y1, out double z1);
            Unit(lat2, lon2, out double x2, out double y2, out double z2);
            double cx = y1 * z2 - z1 * y2, cy = z1 * x2 - x1 * z2, cz = x1 * y2 - y1 * x2;
            return Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), x1 * x2 + y1 * y2 + z1 * z2) * bodyKm;
        }

        // ------------------------------------------------------------------------------------------ orbit plane
        /// <summary>Orbit-plane view: plane coordinates in km (x = along the flight direction, y = towards own ship, i.e.
        /// screen down). <paramref name="flip"/> rotates the view by 180 deg (manual zoom: own ship on top).</summary>
        internal void BeginPlane(Vector2 centre, float pxPerKm, bool flip)
        {
            _planeC = centre;
            _planeScale = pxPerKm;
            _planeFlip = flip;
        }

        internal float PlaneScale => _planeScale;
        internal Vector2 PlaneCentre => _planeC;

        internal Vector2 Plane(double x, double y)
        {
            float s = _planeFlip ? -_planeScale : _planeScale;
            return new Vector2((float)(_planeC.x + x * s), (float)(_planeC.y + y * s));
        }

        /// <summary>Conic around the plane origin (focus). Perifocal axes P (towards periapsis) and Q (90 deg ahead in
        /// the direction of motion) are given in plane km-units; r(f) = p / (1 + e cos f). Draws f0..f1 into the current path.</summary>
        internal void Conic(double pKm, double e, Vector2 axisP, Vector2 axisQ, double f0, double f1, double offX = 0, double offY = 0,
            int samples = 180, double maxRadiusKm = double.PositiveInfinity)
        {
            for (int i = 0; i <= samples; i++)
            {
                double f = f0 + (f1 - f0) * i / samples, den = 1 + e * Math.Cos(f);
                if (den <= 1e-6) { Break(); continue; }
                double r = pKm / den;
                if (r > maxRadiusKm) { Break(); continue; }
                double c = Math.Cos(f) * r, s = Math.Sin(f) * r;
                To(Plane(offX + c * axisP.x + s * axisQ.x, offY + c * axisP.y + s * axisQ.y));
            }
        }

        internal static Vector2 ConicPoint(double pKm, double e, Vector2 axisP, Vector2 axisQ, double f)
        {
            double r = pKm / (1 + e * Math.Cos(f));
            return new Vector2((float)(r * (Math.Cos(f) * axisP.x + Math.Sin(f) * axisQ.x)), (float)(r * (Math.Cos(f) * axisP.y + Math.Sin(f) * axisQ.y)));
        }

        // ------------------------------------------------------------------------------------------ ground track
        internal static Vector2 Track(double lat, double lon)
        {
            double l = lon - 360 * Math.Floor((lon + 180) / 360);
            return new Vector2((float)(SSANdLayout.TrackX0 + (l + 180) * (SSANdLayout.TrackX1 - SSANdLayout.TrackX0) / 360),
                (float)(SSANdLayout.TrackY0 + (90 - lat) * (SSANdLayout.TrackY1 - SSANdLayout.TrackY0) / 180));
        }

        /// <summary>Ground-track polyline point; breaks the path at the date line.</summary>
        internal void TrackTo(double lat, double lon)
        {
            Vector2 p = Track(lat, lon);
            if (_haveLast && Mathf.Abs(p.x - _last.x) > (SSANdLayout.TrackX1 - SSANdLayout.TrackX0) * 0.5f) Break();
            To(p);
        }

        // ------------------------------------------------------------------------------------------ profile strip
        internal static float ProfileX(double seconds, double span) =>
            (float)(SSANdLayout.ProfileX0 + (SSANdLayout.ProfileX1 - SSANdLayout.ProfileX0) * seconds / Math.Max(1, span));

        internal static float ProfileY(double altKm, float altMax) =>
            (float)(SSANdLayout.ProfileBottom - 40 - (SSANdLayout.ProfileBottom - SSANdLayout.ProfileTop - 74) * altKm / Math.Max(1, altMax));

        /// <summary>1-2-5 scale bar value whose length is closest to ~150 px (80..320 px).</summary>
        internal static double NiceScale(float pxPerKm, out float px)
        {
            double best = 1;
            float bestErr = float.MaxValue;
            for (double decade = 0.001; decade < 1e9; decade *= 10)
                for (int k = 0; k < 3; k++)
                {
                    double v = decade * (k == 0 ? 1 : k == 1 ? 2 : 5);
                    float len = (float)(v * pxPerKm);
                    if (len < 80 || len > 320) continue;
                    float err = Mathf.Abs(len - 150);
                    if (err < bestErr) { bestErr = err; best = v; }
                }
            px = (float)(best * pxPerKm);
            return best;
        }
    }
}
