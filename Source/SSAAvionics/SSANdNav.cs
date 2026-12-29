using System;
using UnityEngine;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    internal struct SSANdFix
    {
        internal string Name;
        internal double Lat, Lon, AltConstraint, Ete;    // AltConstraint (m) / Ete (s): NaN when unknown
        internal bool Runway;                            // runway fixes are drawn as runway outlines, not stars
        internal bool ShapeOnly;
    }

    internal struct SSANdRunway
    {
        internal string Name;
        internal double ThrLat, ThrLon, EndLat, EndLon, HalfWidthKm;
    }

    internal enum SSANdPoiKind : byte { Station, Waypoint, Airport }

    internal struct SSANdPoi
    {
        internal SSANdPoiKind Kind;
        internal string Name;
        internal double Lat, Lon, Course;                // Course: inbound localizer course (stations)
        internal int Runway;                             // airports: index into SSANdNavInput.PoiRunways, -1 = none
    }

    /// <summary>Everything the nav map needs, in body-fixed latitude / longitude (filled from KSP or by the preview).</summary>
    internal sealed class SSANdNavInput
    {
        internal double Lat, Lon, BodyKm, AltM, VsMs;
        internal float Track, Heading, Gs, Tas, TurnRate, McpAlt, SelHdg, McpCourse;
        internal SSANdMode Mode;
        internal bool Ctr, Global, Terrain, Vsd;
        internal double RangeKm;
        internal int Overlays;

        internal readonly SSANdFix[] Route = new SSANdFix[64], Mod = new SSANdFix[64];
        internal readonly SSANdFix[] Join = new SSANdFix[280];
        internal int JoinCount;
        internal bool HasDescent;
        internal double DescentLat, DescentLon;
        internal int RouteCount, ModCount, Active, From = -1, PlnCentre = -1, ModCentre = -1;
        internal string ActiveName;
        internal double ActiveKm = double.NaN, ActiveEte = double.NaN, XtkKm = double.NaN;

        internal readonly SSANdRunway[] Runways = new SSANdRunway[8];       // FMC origin / destination outlines (white)
        internal int RunwayCount;
        internal readonly SSANdPoi[] Pois = new SSANdPoi[192];
        internal int PoiCount;
        internal readonly SSANdRunway[] PoiRunways = new SSANdRunway[64];   // airport runway outlines (ARPT, <= 20 km)
        internal int PoiRunwayCount;

        internal bool ImpactValid, TargetValid, TrajRefValid;
        internal double ImpactLat, ImpactLon, ImpactTime, TargetLat, TargetLon, TrajRefLat, TrajRefLon, TrajRefCourse;
        internal string TargetName;

        // NAV radio (APP / VOR)
        internal bool NavTuned, NavSignal, LocValid, GsValid;
        internal string NavIdent;
        internal float NavFreq, NavRunwayCourse, LocDots, GsDots;
        internal double NavDme = double.NaN, StationLat, StationLon;

        internal void Clear()
        {
            JoinCount = RouteCount = ModCount = RunwayCount = PoiCount = PoiRunwayCount = 0;
            HasDescent = false;
            Active = 0;
            From = PlnCentre = ModCentre = -1;
            ActiveName = NavIdent = TargetName = null;
            ActiveKm = ActiveEte = XtkKm = NavDme = double.NaN;
            ImpactValid = TargetValid = TrajRefValid = NavTuned = NavSignal = LocValid = GsValid = false;
            Tas = McpAlt = SelHdg = float.NaN;
            TurnRate = 0;
            Terrain = Vsd = false;
        }
    }

    /// <summary>Composes the nav map (MAP / CTR / PLN) and the APP / VOR rose from an <see cref="SSANdNavInput"/>.</summary>
    internal sealed class SSANdNav
    {
        private readonly Rect[] _placed = new Rect[96];
        private int _placedCount;
        private int _routeStart;
        private Vector2 _ship;

        internal void Build(SSANdModel m, SSANdNavInput n, SSANdPlot plot)
        {
            plot.Begin(m);
            m.View = SSANdView.Nav;
            m.Mode = n.Mode;
            m.Overlays = n.Overlays;
            m.Gs = n.Gs;
            m.Tas = n.Tas;
            m.Heading = n.Heading;
            m.Global = n.Global;
            m.RangeKm = n.Global ? Math.PI * n.BodyKm : n.RangeKm;
            m.ActiveName = n.ActiveName;
            m.ActiveKm = n.ActiveKm;
            m.ActiveEte = n.ActiveEte;
            _placedCount = 0;
            if (n.Mode == SSANdMode.App || n.Mode == SSANdMode.Vor) Radio(m, n);
            else Map(m, n, plot);
        }

        // ------------------------------------------------------------------------------------------ MAP / PLN
        private void Map(SSANdModel m, SSANdNavInput n, SSANdPlot plot)
        {
            bool pln = n.Mode == SSANdMode.Pln, centred = pln || n.Ctr;
            m.Centred = centred;
            m.LocalMap = !pln && !n.Global && n.RangeKm > 0 && n.RangeKm < Math.PI * n.BodyKm;
            m.Terrain = m.LocalMap && n.Terrain;
            m.Vsd = m.LocalMap && n.Vsd;
            Vector2 a = m.MapAnchor;
            float radius = m.MapRadius, ppk = (float)(radius / m.RangeKm);
            m.NorthUp = pln;
            m.Up = pln ? 0 : n.Track;
            m.SelHeading = n.SelHdg;
            m.HalfRingPx = radius * 0.5f;
            if (!double.IsNaN(n.XtkKm) && Math.Abs(n.XtkKm) > 0.1 && !pln) m.Xtk = (float)n.XtkKm;

            double cLat = n.Lat, cLon = n.Lon;
            if (pln)
            {
                bool mod = n.ModCentre >= 0 && n.ModCentre < n.ModCount;
                int c = mod ? n.ModCentre : n.PlnCentre >= 0 ? n.PlnCentre : n.Active;
                if (c >= 0 && (mod || c < n.RouteCount))
                {
                    SSANdFix centre = mod ? n.Mod[c] : n.Route[c];
                    cLat = centre.Lat;
                    cLon = centre.Lon;
                    m.CentreFix = centre.Name;
                    m.CentreModified = mod;
                    if ((n.Overlays & (int)SSANdOverlay.Data) != 0) m.CentreAltitude = centre.AltConstraint;
                }
            }
            // Track-up maps draw the aircraft symbol at A (tip at A, 40 px tall): labels must not cover it.
            _aircraftKeepOut = pln ? Rect.zero : Rect.MinMaxRect(a.x - 22, a.y - 6, a.x + 22, a.y + 46);
            plot.BeginNav(cLat, cLon, m.Up, ppk, a, n.BodyKm);
            _ship = plot.Project(n.Lat, n.Lon);
            plot.ClipRect(0, 0, SSANdLayout.W, m.MapBottom);
            plot.ClipCircle(a, radius);
            if (pln && plot.Inside(_ship, 10))
                _aircraftKeepOut = new Rect(_ship.x - 25, _ship.y - 25, 50, 50);
            // Reserve the rose numerals before placing the approach names and times.
            if (centred)
            {
                float tick = radius - (radius < 200 ? 29 : 46);
                for (int deg = 0; deg < 360; deg += 30)
                {
                    float rel = (deg - m.Up) * Mathf.Deg2Rad;
                    _placed[_placedCount++] = new Rect(a.x + tick * Mathf.Sin(rel) - 19,
                        a.y - tick * Mathf.Cos(rel) - 14, 38, 28);
                }
            }
            plot.Ring(a, radius * 0.5f, White, 3, SSANdStroke.LongDash);

            // FMC origin / destination runways (white) + dashed extended centreline
            for (int i = 0; i < n.RunwayCount; i++)
                Runway(plot, n, n.Runways[i], White, m.RangeKm <= 160 ? 14 : 0, false);

            int overlays = n.Overlays;
            if ((overlays & (int)SSANdOverlay.Arpt) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                {
                    SSANdPoi p = n.Pois[i];
                    if (p.Kind != SSANdPoiKind.Airport) continue;
                    Vector2 s = plot.Project(p.Lat, p.Lon);
                    if (!plot.Inside(s)) continue;
                    if (m.RangeKm <= 20 && p.Runway >= 0 && p.Runway < n.PoiRunwayCount) Runway(plot, n, n.PoiRunways[p.Runway], Cyan, 0, false);
                    else plot.Mark(s, SSANdMarkKind.Airport, Cyan, 11);
                }
            if ((overlays & (int)SSANdOverlay.Sta) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                {
                    SSANdPoi p = n.Pois[i];
                    if (p.Kind != SSANdPoiKind.Station) continue;
                    Vector2 s = plot.Project(p.Lat, p.Lon);
                    if (m.RangeKm <= 40)
                    {
                        // localizer course line: from the antenna out along the approach side
                        SSANdPlot.Destination(p.Lat, p.Lon, p.Course + 180, 30, n.BodyKm, out double lat2, out double lon2);
                        plot.BeginPath(Cyan, 3, SSANdStroke.Dash);
                        plot.GreatCircle(p.Lat, p.Lon, lat2, lon2);
                        plot.EndPath();
                    }
                    plot.Mark(s, SSANdMarkKind.Station, Cyan, 11);
                }
            if ((overlays & (int)SSANdOverlay.Wpt) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                    if (n.Pois[i].Kind == SSANdPoiKind.Waypoint) plot.Mark(plot.Project(n.Pois[i].Lat, n.Pois[i].Lon), SSANdMarkKind.Star, Cyan, 12);

            // POS first: its labels win the declutter against route / overlay labels
            // POS: Trajectories impact (amber) and the target vessel (magenta)
            if ((overlays & (int)SSANdOverlay.Pos) != 0)
            {
                if (n.ImpactValid)
                {
                    Vector2 s = plot.Project(n.ImpactLat, n.ImpactLon);
                    if (plot.Inside(s))
                    {
                        plot.Mark(s, SSANdMarkKind.Impact, Amber, 13);
                        Label(plot, new Vector2(s.x - 20, s.y - 26.5f), "IMPACT", 24, Amber, 1);
                    }
                }
                if (n.TargetValid)
                {
                    Vector2 s = plot.Project(n.TargetLat, n.TargetLon);
                    if (plot.Inside(s))
                    {
                        plot.Mark(s, SSANdMarkKind.Target, Magenta, 12);
                        Label(plot, new Vector2(s.x + 18, s.y + 26), n.TargetName ?? "TGT", 24, Magenta);
                    }
                }
            }

            // FMC MOD route (white dashed), then the active route (magenta)
            _routeStart = m.PathCount;
            if (n.ModCount > 1)
            {
                plot.BeginPath(White, 3, SSANdStroke.Dash);
                for (int i = 1; i < n.ModCount; i++) plot.GreatCircle(n.Mod[i - 1].Lat, n.Mod[i - 1].Lon, n.Mod[i].Lat, n.Mod[i].Lon, i > 1);
                plot.EndPath();
                for (int i = 0; i < n.ModCount; i++)
                {
                    SSANdFix f = n.Mod[i];
                    if (f.ShapeOnly || f.Name == null || InRoute(n, f)) continue;
                    var s = plot.Project(f.Lat, f.Lon);
                    if (f.Name == "PPOS" && (s - _ship).sqrMagnitude < 900) continue;
                    plot.Mark(s, f.Runway ? SSANdMarkKind.Airport : SSANdMarkKind.Star, White, 12);
                }
            }
            if (n.RouteCount > 0 && n.Active < n.RouteCount)
            {
                plot.BeginPath(Magenta, 3.5f);
                bool first = true;
                double pLat = n.Lat, pLon = n.Lon;
                if (n.JoinCount>0)
                {
                    for (int j=0; j<n.JoinCount-1; ++j)
                    {
                        SSANdFix q=n.Join[j];
                        plot.GreatCircle(pLat,pLon,q.Lat,q.Lon,!first);
                        first=false;
                        pLat=q.Lat; pLon=q.Lon;
                    }
                }
                else if (n.From >= 0 && n.From < n.Active) { pLat = n.Route[n.From].Lat; pLon = n.Route[n.From].Lon; }
                for (int i = Math.Max(0, n.Active); i < n.RouteCount; i++)
                {
                    plot.GreatCircle(pLat, pLon, n.Route[i].Lat, n.Route[i].Lon, !first);
                    first = false;
                    pLat = n.Route[i].Lat;
                    pLon = n.Route[i].Lon;
                }
                plot.EndPath();
                int start = n.From >= 0 && n.From < n.Active ? n.From : n.Active;
                for (int i = start; i < n.RouteCount; i++)
                {
                    SSANdFix f = n.Route[i];
                    if (f.ShapeOnly) continue;
                    Vector2 s = plot.Project(f.Lat, f.Lon);
                    if (f.Name == "PPOS" && (s - _ship).sqrMagnitude < 900) continue;
                    Color color = i == n.Active ? Magenta : White;
                    if (f.Runway)
                    {
                        Label(plot, new Vector2(s.x + (m.Vsd && m.Centred ? 19 : 6), s.y + 47), f.Name, 24, color);
                        continue;
                    }
                    plot.Mark(s, SSANdMarkKind.Star, color, 12);
                    FixLabel(plot, s, f, color, overlays);
                }
            }
            // Keep active fixes and their DATA readouts authoritative at shared positions.
            for (int i = 0; i < n.ModCount; i++)
            {
                SSANdFix f = n.Mod[i];
                if (f.ShapeOnly || f.Name == null || InRoute(n, f)) continue;
                Vector2 s = plot.Project(f.Lat, f.Lon);
                if (f.Name == "PPOS" && (s - _ship).sqrMagnitude < 900) continue;
                FixLabel(plot, s, f, White, overlays);
            }
            // FMC runway idents (after POS / route labels: those win the declutter)
            if (n.HasDescent)
            {
                var td=plot.Project(n.DescentLat,n.DescentLon);
                if (plot.Inside(td) && (td-_ship).sqrMagnitude>625)
                {
                    plot.Mark(td,SSANdMarkKind.Star,Cyan,10);
                    Label(plot,new Vector2(td.x+12,td.y-22),"T/D",20,Cyan);
                }
            }
            for (int i = 0; i < n.RunwayCount; i++)
            {
                Vector2 t = plot.Project(n.Runways[i].ThrLat, n.Runways[i].ThrLon);
                if (plot.Inside(t)) Label(plot, new Vector2(t.x + (m.Vsd && m.Centred ? 19 : 6), t.y + 47), n.Runways[i].Name, 24, White);
            }
            if ((overlays & (int)SSANdOverlay.Wpt) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                    if (n.Pois[i].Kind == SSANdPoiKind.Waypoint)
                    {
                        Vector2 s = plot.Project(n.Pois[i].Lat, n.Pois[i].Lon);
                        if (plot.Inside(s)) Label(plot, new Vector2(s.x + 16, s.y - 24.5f), n.Pois[i].Name, 24, Cyan);
                    }
            if ((overlays & (int)SSANdOverlay.Sta) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                    if (n.Pois[i].Kind == SSANdPoiKind.Station)
                    {
                        Vector2 s = plot.Project(n.Pois[i].Lat, n.Pois[i].Lon);
                        if (plot.Inside(s)) Label(plot, new Vector2(s.x + 16, s.y - 24.5f), n.Pois[i].Name, 24, Cyan);
                    }
            if ((overlays & (int)SSANdOverlay.Arpt) != 0)
                for (int i = 0; i < n.PoiCount; i++)
                    if (n.Pois[i].Kind == SSANdPoiKind.Airport)
                    {
                        Vector2 s = plot.Project(n.Pois[i].Lat, n.Pois[i].Lon);
                        if (plot.Inside(s)) Label(plot, new Vector2(s.x + 16, s.y + 26), n.Pois[i].Name, 24, Cyan);
                    }

            if (!pln)
            {
                // trend vector: 30 / 60 / 90 s from ground speed and turn rate (track up, aircraft at A)
                if (n.Gs > 1)
                {
                    double ex = 0, ny = 0, b = 0;
                    float step = n.Gs / 1000f * ppk;
                    plot.BeginPath(White, 3);
                    for (int t = 0; t <= 90; t++)
                    {
                        bool on = t >= 2 && t <= 27 || t >= 33 && t <= 58 || t >= 64 && t <= 89;
                        if (on) plot.To(new Vector2((float)(a.x + ex), (float)(a.y - ny)));
                        else plot.Break();
                        double r = b * Math.PI / 180;
                        ex += step * Math.Sin(r);
                        ny += step * Math.Cos(r);
                        b += n.TurnRate;
                    }
                    plot.EndPath();
                }
                // green altitude range arc: where the MCP altitude is reached at the current V/S and GS
                if (!float.IsNaN(n.McpAlt) && Math.Abs(n.VsMs) > 0.5 && n.Gs > 1)
                {
                    double t = (n.McpAlt - n.AltM) / n.VsMs;
                    float px = (float)(n.Gs * t / 1000 * ppk);
                    if (t > 0 && px > 12 && px < radius) m.AltArcPx = px;
                }
            }
            else
            {
                Vector2 s = plot.Project(n.Lat, n.Lon);
                if (plot.Inside(s, 10)) plot.Mark(s, SSANdMarkKind.Aircraft, White, 0.8f, n.Heading);
            }

            // TRAJ block: impact relative to the FMC destination runway (or the active waypoint)
            if (n.ImpactValid && n.TrajRefValid)
            {
                double d = SSANdPlot.DistanceKm(n.TrajRefLat, n.TrajRefLon, n.ImpactLat, n.ImpactLon, n.BodyKm);
                double rel = (SSANdPlot.Bearing(n.TrajRefLat, n.TrajRefLon, n.ImpactLat, n.ImpactLon) - n.TrajRefCourse) * Math.PI / 180;
                m.Traj = true;
                m.TrajAlongKm = d * Math.Cos(rel);
                m.TrajCrossKm = d * Math.Sin(rel);
                m.TrajTime = n.ImpactTime;
            }
        }

        private static bool InRoute(SSANdNavInput n, SSANdFix f)
        {
            for (int i = 0; i < n.RouteCount; i++)
                if (n.Route[i].Lat == f.Lat && n.Route[i].Lon == f.Lon && n.Route[i].Name == f.Name) return true;
            return false;
        }

        private Rect _aircraftKeepOut;

        // Reserve the full stack (ident, height and ETA) as a unit. Adjacent fixes can use
        // opposite sides of the leg without putting a name across a previously placed time.
        private void FixLabel(SSANdPlot plot, Vector2 s, SSANdFix fix, Color color, int overlays)
        {
            if (!plot.Inside(s)) return;
            bool data = (overlays & (int)SSANdOverlay.Data) != 0;
            bool alt = data && !double.IsNaN(fix.AltConstraint), ete = data && !double.IsNaN(fix.Ete);
            int extra = (alt ? 26 : 0) + (ete ? 26 : 0);
            if (plot.Model.Vsd && plot.Model.Centred && extra == 0)
            {
                float y = s.y + (s.y < plot.A.y ? 14 : -14);
                if (Label(plot, new Vector2(s.x + 14, y), fix.Name, 18, color) ||
                    Label(plot, new Vector2(s.x - 14, y), fix.Name, 18, color, 1)) return;
            }
            for (int i = 0; i < 4; i++)
            {
                int anchor = i < 2 ? -1 : 1;
                var p = new Vector2(s.x - 16 * anchor, s.y + (i % 2 == 0 ? -34 - extra : 34));
                if (!Label(plot, p, fix.Name, 24, color, anchor, extra, true)) continue;
                if (alt)
                {
                    p.y += 26;
                    plot.Text(p, null, 22, color, anchor, true, SSANdFormat.Integer, fix.AltConstraint, "M");
                }
                if (ete)
                {
                    p.y += 26;
                    plot.Text(p, null, 22, color, anchor, true, SSANdFormat.Time, fix.Ete);
                }
                return;
            }
            // Keep the ident when there is no room for the optional DATA lines.
            if (extra > 0) FixLabel(plot, s, fix, color, overlays & ~(int)SSANdOverlay.Data);
        }

        private bool CrossesRoute(SSANdModel m, Rect box)
        {
            // The paths have already been clipped and projected. Check the two box
            // axes and the segment normal, including the star at either endpoint.
            var centre = box.center;
            float w = box.width * .5f + 5, h = box.height * .5f + 5;
            for (int i = _routeStart; i < m.PathCount; i++)
            {
                var path = m.Paths[i];
                for (int j = path.Start + 1; j < path.Start + path.Count; j++)
                {
                    var a = m.Points[j-1] - centre;
                    var b = m.Points[j] - centre;
                    if ((a.x < -w && b.x < -w) || (a.x > w && b.x > w) ||
                        (a.y < -h && b.y < -h) || (a.y > h && b.y > h)) continue;
                    var d = b - a;
                    if (Mathf.Abs(a.x * d.y - a.y * d.x) <= w * Mathf.Abs(d.y) + h * Mathf.Abs(d.x)) return true;
                }
            }
            return false;
        }

        private bool Label(SSANdPlot plot, Vector2 p, string text, int size, Color color, int anchor = -1, int extra = 0,
            bool avoidLegs = false)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool compact = plot.Model.Vsd && plot.Model.Centred;
            if (compact) size = Math.Min(size, 18);
            float width = SSANdPlot.EstimateWidth(text, SSANdFormat.Text, null, size);
            if (extra > 0) width = Mathf.Max(width, 114);
            float x = p.x - width * (anchor + 1) * .5f;
            var rect = new Rect(x - 3, p.y - size * .5f - 3, width + 6, size + extra + 6);
            if (_aircraftKeepOut.width > 0 && _aircraftKeepOut.Overlaps(rect))
            {
                if (extra > 0) return false;
                p.x = _aircraftKeepOut.xMax + 8;
                anchor = -1;
                rect.x = p.x - 3;
            }
            for (int i = 0; i < _placedCount; i++)
                if (_placed[i].Overlaps(rect)) return false;
            if (avoidLegs && CrossesRoute(plot.Model, rect)) return false;
            int margin = compact ? 45 : 16;
            if ((avoidLegs || extra > 0 || compact) && (!plot.Inside(rect.min, margin) || !plot.Inside(rect.max, margin) ||
                !plot.Inside(new Vector2(rect.xMax, rect.yMin), margin) || !plot.Inside(new Vector2(rect.xMin, rect.yMax), margin))) return false;
            if (!plot.Text(p, text, size, color, anchor, true)) return false;
            if (_placedCount < _placed.Length) _placed[_placedCount++] = rect;
            return true;
        }

        private void Runway(SSANdPlot plot, SSANdNavInput n, SSANdRunway r, Color color, double extKm, bool label)
        {
            Vector2 t = plot.Project(r.ThrLat, r.ThrLon), e = plot.Project(r.EndLat, r.EndLon);
            Vector2 d = e - t;
            if (d.sqrMagnitude < 1e-4f) d = Vector2.up;
            Vector2 nrm = new Vector2(-d.y, d.x).normalized * Mathf.Max((float)(r.HalfWidthKm * plot.Ppk), 3f);
            plot.BeginPath(color, 3);
            plot.To(t + nrm);
            plot.To(e + nrm);
            plot.To(e - nrm);
            plot.To(t - nrm);
            plot.To(t + nrm);
            plot.EndPath();
            if (extKm > 0)
            {
                double course = SSANdPlot.Bearing(r.ThrLat, r.ThrLon, r.EndLat, r.EndLon);
                SSANdPlot.Destination(r.ThrLat, r.ThrLon, course + 180, extKm, n.BodyKm, out double lat2, out double lon2);
                plot.BeginPath(color, 3, SSANdStroke.Dash);
                plot.GreatCircle(r.ThrLat, r.ThrLon, lat2, lon2);
                plot.EndPath();
            }
            if (label && plot.Inside(t)) Label(plot, new Vector2(t.x + 6, t.y + 47), r.Name, 24, color);
        }

        // ------------------------------------------------------------------------------------------ APP / VOR
        private static void Radio(SSANdModel m, SSANdNavInput n)
        {
            bool vor = n.Mode == SSANdMode.Vor;
            m.Centred = n.Ctr;
            m.Up = n.Heading;
            m.SelHeading = n.SelHdg;
            m.ModeTag = vor ? "VOR" : "APP";
            m.NavTuned = n.NavTuned;
            m.NavSignal = n.NavSignal;
            m.NavIdent = n.NavSignal ? n.NavIdent : null;
            m.NavFreq = n.NavFreq;
            m.NavDme = n.NavSignal ? n.NavDme : double.NaN;
            if (!vor)
            {
                // ILS: course = localizer course, deviations from SSARunwayGuidance (LocDots/GsDots are +-1 = 2 dots)
                m.NavCourse = n.NavRunwayCourse;
                m.LocValid = n.LocValid;
                m.GsValid = n.GsValid;
                m.LocDots = Mathf.Clamp(n.LocDots * 2, -2.4f, 2.4f);
                m.GsDots = Mathf.Clamp(n.GsDots * 2, -2.4f, 2.4f);
                return;
            }
            // VOR: our station database holds ILS localizers only, so VOR mode uses the tuned localizer antenna as the
            // station and shows the deviation from the MCP COURSE radial (5 deg per dot).
            m.NavCourse = n.McpCourse;
            m.GsValid = false;
            m.LocValid = n.NavSignal;
            if (!n.NavSignal) return;
            double b = SSANdPlot.Bearing(n.StationLat, n.StationLon, n.Lat, n.Lon);
            double d = Normalize180(b - (n.McpCourse + 180));
            double dots = Math.Abs(d) <= 90 ? d / 5 : -Normalize180(b - n.McpCourse) / 5;
            m.LocDots = Mathf.Clamp((float)dots, -2.4f, 2.4f);
        }

        internal static double Normalize180(double deg)
        {
            double r = (deg + 180) % 360;
            if (r < 0) r += 360;
            return r - 180;
        }
    }
}
