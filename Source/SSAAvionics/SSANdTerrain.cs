using System;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SSAAvionics
{
    // Main thread only. The two main NDs and six sill panes can request distinct ranges. Matching displays share the height
    // samples, including the per-frame query limit. There are no Unity objects in the shared cache.
    internal sealed class SSANdTerrainCache
    {
        internal const int Size = 96, Radius = 36, Sections = 96;
        private static readonly SSANdTerrainCache[] Slots = new SSANdTerrainCache[8];
        private readonly SSANdPlot _projection = new SSANdPlot();
        private float[] _cells = new float[Size * Size], _scratch = new float[Size * Size];
        private readonly float[] _profile = new float[Sections + 1];
        private readonly double[] _lat = new double[Sections + 1], _lon = new double[Sections + 1];
        private readonly int _source;
        private readonly double _range, _bodyKm, _cellKm;
        private double _originLat, _originLon;
        private int _offsetX, _offsetY, _cursor, _nextSection, _mapFrame = -1, _sectionFrame = -1, _used;
        private bool _located;
        internal readonly bool Ocean;
        internal readonly float[] Section = new float[Sections + 1];
        internal int Revision { get; private set; }
        internal int AnchorVersion { get; private set; }
        internal bool Scanning => _cursor < Size * Size;
        internal bool Missing { get; private set; }
        internal bool Available { get; private set; }

        // NaN = missing, +Infinity = not yet surveyed, otherwise metres MSL (including negative land).
        internal SSANdTerrainCache(int source, SSANdNavInput n, bool ocean)
        {
            _source = source;
            _range = n.RangeKm;
            _bodyKm = n.BodyKm;
            _cellKm = _range / Radius;
            Ocean = ocean;
            for (int i = 0; i <= Sections; i++) Section[i] = _profile[i] = float.NaN;
        }

        internal static SSANdTerrainCache Acquire(int source, SSANdNavInput n, bool ocean, int frame)
        {
            int oldest = 0;
            for (int i = 0; i < Slots.Length; i++)
            {
                SSANdTerrainCache c = Slots[i];
                if (c != null && c._source == source && c._range == n.RangeKm && c._bodyKm == n.BodyKm && c.Ocean == ocean)
                {
                    c._used = frame;
                    return c;
                }
                if (c == null || (Slots[oldest] != null && c._used < Slots[oldest]._used)) oldest = i;
            }
            return Slots[oldest] = new SSANdTerrainCache(source, n, ocean) { _used = frame };
        }

        internal void Invalidate()
        {
            _located = false;
            _mapFrame = _sectionFrame = -1;
            for (int i = 0; i <= Sections; i++) _profile[i] = Section[i] = float.NaN;
        }

        // Both operations stop at a time budget as well as a count limit. PQS cost varies between planets.
        internal void Update(SSANdNavInput n, int frame, Func<double, double, double> height)
        {
            if (n.Vsd && frame != _sectionFrame)
            {
                _sectionFrame = frame;
                UpdateSection(n, height);
            }
            if (!n.Terrain || frame == _mapFrame) return;
            _mapFrame = frame;
            Locate(n);
            if (!Scanning || height == null) return;
            long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 6000;
            int left = 56;
            do
            {
                // First pass samples one cell in each 4x4 block, then progressively refines it.
                const int coarse = Size * Size / 16;
                int k = _cursor++;
                int x, y;
                if (k < coarse)
                {
                    x = k % (Size / 4) * 4 + 2;
                    y = k / (Size / 4) * 4 + 2;
                }
                else
                {
                    int block = (k - coarse) / 15, sub = (k - coarse) % 15;
                    if (sub >= 10) sub++;
                    x = block % (Size / 4) * 4 + sub % 4;
                    y = block / (Size / 4) * 4 + sub / 4;
                }
                int index = y * Size + x;
                if (!float.IsPositiveInfinity(_cells[index]))
                {
                    Available |= !float.IsNaN(_cells[index]);
                    Missing |= float.IsNaN(_cells[index]);
                    continue;
                }
                double e = x + 0.5 + _offsetX - Size / 2, north = y + 0.5 + _offsetY - Size / 2;
                double km = Math.Sqrt(e * e + north * north) * _cellKm;
                float h = float.NaN;
                if (km < Math.PI * _bodyKm)
                {
                    SSANdPlot.Destination(_originLat, _originLon, Math.Atan2(e, north) * 180 / Math.PI,
                        km, _bodyKm, out double lat, out double lon);
                    h = Read(height, lat, lon);
                    Missing |= float.IsNaN(h);
                    Available |= !float.IsNaN(h);
                    left--;
                }
                _cells[index] = h;
                Revision++;
            } while (Scanning && left > 0 && Stopwatch.GetTimestamp() < until);
        }

        private static float Read(Func<double, double, double> height, double lat, double lon)
        {
            if (height == null || double.IsNaN(lat) || double.IsNaN(lon)) return float.NaN;
            float h = (float)height(lat, SSANdNav.Normalize180(lon));
            return float.IsInfinity(h) ? float.NaN : h;
        }

        // Reuse the overlapping rows and columns on a 25% range move. Rebase the azimuthal projection
        // on long journeys or jumps so its distortion stays small, including near poles and the date line.
        private void Locate(SSANdNavInput n)
        {
            Vector2 p = _located ? _projection.Project(n.Lat, n.Lon) : Vector2.zero;
            float dx = p.x - _offsetX, dy = -p.y - _offsetY;
            double fromOrigin = _located ? SSANdPlot.DistanceKm(_originLat, _originLon, n.Lat, n.Lon, _bodyKm) : 0;
            bool rebase = !_located || fromOrigin > _bodyKm * .2 || Math.Abs(dx) >= Size || Math.Abs(dy) >= Size;
            if (!rebase && dx * dx + dy * dy <= Radius * Radius / 16f) return;
            if (rebase)
            {
                _originLat = n.Lat;
                _originLon = n.Lon;
                _offsetX = _offsetY = 0;
                _projection.BeginNav(n.Lat, n.Lon, 0, (float)(1 / _cellKm), Vector2.zero, n.BodyKm);
                _located = true;
                for (int i = 0; i < _cells.Length; i++) _cells[i] = float.PositiveInfinity;
            }
            else
            {
                int sx = (int)Math.Round(dx / 4) * 4, sy = (int)Math.Round(dy / 4) * 4;
                _offsetX += sx;
                _offsetY += sy;
                for (int i = 0; i < _scratch.Length; i++) _scratch[i] = float.PositiveInfinity;
                for (int row = Math.Max(0, -sy); row < Math.Min(Size, Size - sy); row++)
                    Array.Copy(_cells, (row + sy) * Size + Math.Max(0, sx),
                        _scratch, row * Size + Math.Max(0, -sx), Size - Math.Abs(sx));
                float[] temp = _cells;
                _cells = _scratch;
                _scratch = temp;
            }
            _cursor = 0;
            Available = Missing = false;
            AnchorVersion++;
            Revision++;
        }

        internal Vector2 Uv(double lat, double lon)
        {
            Vector2 p = _projection.Project(lat, lon);
            return new Vector2(.5f + (p.x - _offsetX) / Size, .5f + (-p.y - _offsetY) / Size);
        }

        internal float Cell(int x, int y)
        {
            float h = _cells[y * Size + x];
            return float.IsPositiveInfinity(h) ? _cells[(y / 4 * 4 + 2) * Size + x / 4 * 4 + 2] : h;
        }

        // The section has its own finer samples along TRK. Test each cached point against its NEW
        // geographic location, so a turn or teleport cannot put the last track's ridge in front of us.
        private void UpdateSection(SSANdNavInput n, Func<double, double, double> height)
        {
            double step = _range / Sections;
            long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 10000;
            int start = _nextSection, left = 18;
            for (int j = 0; j <= Sections; j++)
            {
                int i = (start + j) % (Sections + 1);
                double d = i * step;
                if (height == null || d >= Math.PI * _bodyKm) { Section[i] = float.NaN; continue; }
                SSANdPlot.Destination(n.Lat, n.Lon, n.Track, d, _bodyKm, out double lat, out double lon);
                double drift = float.IsNaN(_profile[i]) ? double.PositiveInfinity :
                    SSANdPlot.DistanceKm(lat, lon, _lat[i], _lon[i], _bodyKm);
                if (drift > step * .5 && left > 0 && (left == 18 || Stopwatch.GetTimestamp() < until))
                {
                    _profile[i] = Read(height, lat, lon);
                    _lat[i] = lat;
                    _lon[i] = lon;
                    _nextSection = (i + 1) % (Sections + 1);
                    drift = 0;
                    left--;
                }
                Section[i] = drift <= step * 1.5 ? _profile[i] : float.NaN;
            }
        }
    }

    internal enum SSANdBand : byte { Unknown, Clear, GreenLow, GreenMedium, AmberMedium, AmberHigh, Red }

    // A single textured disc, drawn before the map paths. The 4x4 mask is repeated inside each
    // sample tile. Changes of heading and position move the texture coordinates, not the pixels.
    internal sealed class SSANdTerrain : IDisposable
    {
        private const int N = SSANdTerrainCache.Size, Pixels = N * 4, Slices = 48;
        private static readonly Color32[] Colors = {
            new Color32(248, 60, 244, 255), new Color32(0, 0, 0, 0), new Color32(24, 194, 73, 255),
            new Color32(36, 224, 76, 255), new Color32(255, 181, 0, 255), new Color32(255, 188, 0, 255),
            new Color32(248, 40, 35, 255)
        };
        private static readonly int[] Masks = { 0x0001, 0, 0x0401, 0x0505, 0x0505, 0xa5a5, 0xa5a5 };
        private readonly Vector2[] _uv = new Vector2[Slices + 1], _xy = new Vector2[Slices + 1];
        private readonly Color32[] _pixels = new Color32[Pixels * Pixels];
        private readonly SSANdBand[] _bands = new SSANdBand[N * N];
        private Material _material;
        private Texture2D _texture;
        private SSANdTerrainCache _cache;
        private int _revision, _anchor;
        private bool _gear, _ready;
        private double _alt, _nextUpload;
        internal bool Failed { get; private set; }
        internal bool Partial => _cache != null && _cache.Missing;
        internal bool Scanning => _cache != null && _cache.Scanning && !Failed;

        internal static SSANdBand Band(float height, double altitude, bool ocean, bool gearDown)
        {
            if (float.IsNaN(height) || float.IsInfinity(height) || double.IsNaN(altitude) || double.IsInfinity(altitude))
                return SSANdBand.Unknown;
            double delta = height - altitude;
            if (ocean && height <= 0 || delta < -609.6) return SSANdBand.Clear;
            if (delta < -304.8) return SSANdBand.GreenLow;
            if (delta < (gearDown ? -76.2 : -152.4)) return SSANdBand.GreenMedium;
            if (delta < 304.8) return SSANdBand.AmberMedium;
            return delta < 609.6 ? SSANdBand.AmberHigh : SSANdBand.Red;
        }

        private bool Create()
        {
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (shader == null || !shader.isSupported) return false;
            _texture = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            _material = new Material(shader) { mainTexture = _texture, hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        internal void Prepare(SSANdTerrainCache cache, double altitude, bool gearDown, double now)
        {
            Failed = true;
            if (_material == null && !Create()) return;
            Failed = cache == null || !cache.Available && !cache.Scanning || double.IsNaN(altitude) || double.IsInfinity(altitude);
            bool force = !_ready || _cache != cache || _anchor != (cache?.AnchorVersion ?? 0) || gearDown != _gear;
            if (!force && (now < _nextUpload || _revision == (cache?.Revision ?? 0) && altitude == _alt)) return;
            _nextUpload = now + .15;
            _cache = cache;
            _alt = altitude;
            _gear = gearDown;
            _anchor = cache?.AnchorVersion ?? 0;
            _revision = cache?.Revision ?? 0;
            bool dirty = false;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    SSANdBand band = cache == null ? SSANdBand.Unknown : Band(cache.Cell(x, y), altitude, cache.Ocean, gearDown);
                    int index = y * N + x;
                    if (_ready && _bands[index] == band) continue;
                    _bands[index] = band;
                    dirty = true;
                    int mask = Masks[(int)band], offset = (y * Pixels + x) * 4;
                    Color32 color = Colors[(int)band];
                    for (int j = 0; j < 4; j++, offset += Pixels)
                        for (int i = 0; i < 4; i++, mask >>= 1)
                            _pixels[offset + i] = (mask & 1) == 0 ? default(Color32) : color;
                }
            if (dirty)
            {
                _texture.SetPixels32(_pixels);
                _texture.Apply(false, false);
            }
            _ready = true;
        }

        private static void Vertex(Vector2 xy, Vector2 uv)
        {
            GL.TexCoord2(uv.x, uv.y);
            GL.Vertex3(xy.x, xy.y, 0);
        }

        internal void Draw(SSAGlCanvas c, SSANdModel m, SSANdNavInput n)
        {
            if (!_ready || _material == null) return;
            Vector2 a = m.MapAnchor;
            Vector2 centre = _cache != null ? _cache.Uv(n.Lat, n.Lon) : new Vector2(.5f, .5f);
            // Extra rings for curvature at regional ranges. Each vertex goes through the same
            // great-circle projection as route fixes, even across a pole or 180 degrees longitude.
            int rings = m.RangeKm > n.BodyKm * .4 ? 4 : 1;
            c.Clip(0, 0, SSANdLayout.W, m.MapBottom);
            if (!_material.SetPass(0)) { Failed = true; c.ResetClip(); return; }
            GL.Begin(GL.TRIANGLES);
            GL.Color(Color.white);
            for (int ring = 1; ring <= rings; ring++)
            {
                float fraction = (float)ring / rings;
                Vector2 last = a, lastUv = centre, innerLast = a, innerLastUv = centre;
                for (int k = 0; k <= Slices; k++)
                {
                    float degrees = k * (360f / Slices);
                    Vector2 p = SSAGlCanvas.Polar(a, m.MapRadius * fraction, degrees - 90);
                    double km = m.RangeKm * fraction;
                    Vector2 uv;
                    if (_cache == null) uv = centre + (p - a) * (.375f / m.MapRadius);
                    else
                    {
                        SSANdPlot.Destination(n.Lat, n.Lon, m.Up + degrees, km, n.BodyKm, out double lat, out double lon);
                        uv = _cache.Uv(lat, lon);
                    }
                    Vector2 inner = ring == 1 ? a : _xy[k], innerUv = ring == 1 ? centre : _uv[k];
                    if (k > 0)
                    {
                        Vertex(innerLast, innerLastUv); Vertex(last, lastUv); Vertex(p, uv);
                        if (ring > 1) { Vertex(innerLast, innerLastUv); Vertex(p, uv); Vertex(inner, innerUv); }
                    }
                    innerLast = inner;
                    innerLastUv = innerUv;
                    _xy[k] = last = p;
                    _uv[k] = lastUv = uv;
                }
            }
            GL.End();
            c.ResetClip();
        }

        public void Dispose()
        {
            SSAGlCanvas.Destroy(_material);
            SSAGlCanvas.Destroy(_texture);
        }
    }
}
