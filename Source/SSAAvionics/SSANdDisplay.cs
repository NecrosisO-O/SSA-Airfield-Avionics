using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    /// <summary>
    /// ND (navigation display), MAS RPM_MODULE "RenderNd". Fills an <see cref="SSANdModel"/> from KSP and draws it with
    /// <see cref="SSANdRenderer"/> (layout "B": 737 MAX-style wide ND). Side (captain / F/O EFIS) comes from the prop x.
    ///
    /// Views (F1 VIEW: AUTO / NAV / ORB / TRACK, per side): AUTO shows the nav map (EFIS MODE APP / VOR / MAP / PLN) in the
    /// atmosphere and, when the flight phase is ASCENT above the dense air, ORBIT or TRANSFER, the space views: MAP position =
    /// orbit-plane view, PLN position = ground-track view (or the arrival view of the next body when far from the current
    /// one). APP / VOR keep their nav meaning. Each automatic switch to a space view boxes its tag for 10 s.
    ///
    /// Frames: everything on the ground uses body-fixed latitude / longitude. Trajectories are taken from the KSP patched
    /// conics in the inertial orbit frame (Orbit.getRelativePositionAtUT) and evaluated at the current instant only; body-
    /// fixed positions at a future time t are obtained by advancing the longitude by the body rotation (360 deg x dt / P).
    /// Raw world positions are never cached across frames (KSP's world frame co-rotates below ~100 km on Kerbin).
    /// </summary>
    public sealed class SSANdDisplay : SSADisplayModule
    {
        private static readonly string[] ViewKeys = { "VIEW AUTO", "VIEW NAV MAN", "VIEW ORB MAN", "VIEW TRK MAN" };
        internal SillPane Local;
        internal bool Repeater;
        private readonly SSANdModel _m = new SSANdModel();
        private readonly SSANdRenderer _renderer = new SSANdRenderer();
        private readonly SSANdPlot _plot = new SSANdPlot();
        private readonly SSANdNav _nav = new SSANdNav();
        private readonly SSANdNavInput _in = new SSANdNavInput();
        private readonly SSANdSpace _space = new SSANdSpace();
        private SSANdTerrain _terr;
        private SSANdVsd _vsd;
        private CelestialBody _terrainBody;
        private Func<double, double, double> _height;
        private double _retryTerrain;

        private new void OnDestroy()
        {
            _terr?.Dispose();
            base.OnDestroy();
        }

        private float _lastTrack, _turnRate;
        private double _lastTrackTime;
        private int _lastNavHeading = -1;
        private double _headingLineUntil;

        public bool RenderNd(RenderTexture screen, float aspect) => RenderPage(screen);

        private double _timeSum, _timeMax, _timeWindow;
        private int _timeCount;

        /// <summary>ND CPU cost averaged / worst over 2 s windows -> SSAVesselState.NdRenderMs* (overhead test readout).</summary>
        protected override void Timed(double ms)
        {
            _timeSum += ms;
            _timeCount++;
            _timeMax = Math.Max(_timeMax, ms);
            double now = Time.realtimeSinceStartup;
            if (now - _timeWindow < 2 || State == null) return;
            State.NdRenderMsAvg = _timeSum / Math.Max(1, _timeCount);
            State.NdRenderMsMax = _timeMax;
            _timeSum = _timeMax = 0;
            _timeCount = 0;
            _timeWindow = now;
        }

        internal override void Draw(SSAGlCanvas canvas)
        {
            SSAVesselState s = State;
            int side = Side;
            _m.Clear();
            if(Local==null&&s.Efb.OnMap(side))
            {
                if(!Repeater)s.Fmc.SetPlanVisible(side,false);
                if(!Repeater)s.NdLastView[side]=(int)SSANdView.Nav;
                SSAAmmRenderer.Draw(canvas,s.Efb.SampleAirport(),s.Efb.NdMaps[side],false);
                HeadingReference=null;
                return;
            }
            SSANdView view = Local==null?ResolveView(s, side):Local.Page==SillPage.Track?SSANdView.Track:SSANdView.Nav;
            bool plan = view == SSANdView.Nav && s.EfisMode[side] == (int)SSANdMode.Pln;
            if(!Repeater)s.Fmc.SetPlanVisible(side, plan);
            double now = Time.realtimeSinceStartup;
            if(!Repeater){
                int last = s.NdLastView[side];
                if (last >= 0 && (int)view != last && s.NdView[side] == 0 && view != SSANdView.Nav) s.NdBoxUntil[side] = now + 10;
                s.NdLastView[side] = (int)view;
                // Range knob = map range in NAV, zoom in the space views (top detent = AUTO). Entering a space view selects
                // AUTO and remembers the nav range; going back to NAV restores it unless the pilot turned the knob meanwhile.
                bool spaceView = view != SSANdView.Nav;
                if (spaceView && s.NdSavedNavRange[side] < 0)
                {
                    s.NdSavedNavRange[side] = s.NdRangeIdx[side];
                    s.NdRangeIdx[side] = SSAVesselState.NdGlobalIndex;
                }
                else if (!spaceView && s.NdSavedNavRange[side] >= 0)
                {
                    if (s.NdRangeIdx[side] == SSAVesselState.NdGlobalIndex) s.NdRangeIdx[side] = s.NdSavedNavRange[side];
                    s.NdSavedNavRange[side] = -1;
                }
            }
            bool boxed = Local==null && now < s.NdBoxUntil[side];
            if (view == SSANdView.Nav) FillNav(s, side);
            else if (view == SSANdView.Orbit) FillOrbit(s, side, boxed);
            else FillTrack(s, side, boxed);
            _m.ViewKey = ViewKeys[Mathf.Clamp(s.NdView[side], 0, 3)];
            _m.BodyKey = view==SSANdView.Nav && s.Efb.MapAvailable ? "AMM" : BodyKey(s.NdBody[side]);
            var radar=Local==null?s.NdWx[side]:Local.Wx?s.Efb.SillRadar(Local.Range):null;
            var wx = _m.LocalMap && !_m.Terrain && radar!=null&&radar.Enabled ? radar : null;
            if(Local!=null){_m.ViewKey="LOCAL";_m.BodyKey=Local.Page==SillPage.Track?"TRACK":"RANGE";}
            if (wx != null) s.WxSource.Update(wx,_in,s.Vessel.mainBody,side);
            _renderer.Draw(canvas, _m, _in, _terr, _vsd, wx);
            HeadingReference = view == SSANdView.Nav ? (float?)_m.Up : null;
        }

        private static SSANdView ResolveView(SSAVesselState s, int side)
        {
            switch (s.NdView[side])
            {
                case 1: return SSANdView.Nav;
                case 2: return SSANdView.Orbit;
                case 3: return SSANdView.Track;
            }
            SSAFlightPhase phase = s.DisplayFlight.Phase;
            bool space = phase == SSAFlightPhase.Orbit || phase == SSAFlightPhase.Transfer || phase == SSAFlightPhase.Ascent && s.DisplayFlight.Vacuum;
            int mode = s.EfisMode[side];
            if (space && mode == (int)SSANdMode.Map) return SSANdView.Orbit;
            if (space && mode == (int)SSANdMode.Pln) return SSANdView.Track;
            return SSANdView.Nav;
        }

        // ============================================================================================ names (cached, no per-frame allocation)
        private static readonly Dictionary<CelestialBody, string[]> BodyNames = new Dictionary<CelestialBody, string[]>();
        private static readonly Dictionary<int, string> BodyKeys = new Dictionary<int, string>();

        /// <summary>[0] NAME, [1] "NAME SOI", [2] "PE NAME", [3] "INC NAME"</summary>
        private static string[] Names(CelestialBody b)
        {
            if (b == null) return Unknown;
            if (!BodyNames.TryGetValue(b, out string[] n))
            {
                string name = (b.bodyName ?? "BODY").ToUpperInvariant();
                n = new[] { name, name + " SOI", "PE " + name, "INC " + name };
                BodyNames[b] = n;
            }
            return n;
        }

        private static readonly string[] Unknown = { "---", "SOI", "PE", "INC" };

        private static string BodyKey(int index)
        {
            if (index < 0) return "BODY AUTO";
            if (!BodyKeys.TryGetValue(index, out string key))
            {
                var bodies = FlightGlobals.Bodies;
                key = bodies != null && index < bodies.Count ? "BODY " + Names(bodies[index])[0] : "BODY AUTO";
                BodyKeys[index] = key;
            }
            return key;
        }

        /// <summary>F2 BODY cycle: AUTO -> current body -> its moons -> its parent -> AUTO.</summary>
        internal static int NextBody(Vessel v, int current)
        {
            if (v == null || v.mainBody == null) return -1;
            CelestialBody cb = v.mainBody;
            var list = CycleList(cb);
            int at = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].flightGlobalsIndex == current) at = i;
            if (current < 0) return list[0].flightGlobalsIndex;
            if (at < 0 || at + 1 >= list.Count) return -1;
            return list[at + 1].flightGlobalsIndex;
        }

        private static readonly List<CelestialBody> Cycle = new List<CelestialBody>();

        private static List<CelestialBody> CycleList(CelestialBody cb)
        {
            Cycle.Clear();
            Cycle.Add(cb);
            if (cb.orbitingBodies != null) Cycle.AddRange(cb.orbitingBodies);
            if (cb.referenceBody != null && cb.referenceBody != cb) Cycle.Add(cb.referenceBody);
            return Cycle;
        }

        // ============================================================================================ NAV map
        private void FillNav(SSAVesselState s, int side)
        {
            Vessel v = s.Vessel;
            CelestialBody body = v.mainBody;
            SSANdNavInput n = _in;
            n.Clear();
            n.Lat = v.latitude;
            n.Lon = v.longitude;
            n.BodyKm = body.Radius / 1000;
            float heading = (float)SSAAfdsController.GetVesselHeading(v);
            n.Heading = heading;
            n.Track = Track(v, heading);
            n.Gs = (float)v.horizontalSrfSpeed;
            bool air = body.atmosphere && v.altitude < body.atmosphereDepth;
            n.Tas = air ? (float)v.srfSpeed : float.NaN;
            double t = Time.timeSinceLevelLoad;
            if (t - _lastTrackTime > 0 && t - _lastTrackTime < 1 && n.Gs > 3)
                _turnRate = Mathf.Lerp(_turnRate, Mathf.DeltaAngle(_lastTrack, n.Track) / (float)(t - _lastTrackTime), 0.2f);
            else if (n.Gs <= 3) _turnRate = 0;
            _lastTrack = n.Track;
            _lastTrackTime = t;
            n.TurnRate = Mathf.Clamp(_turnRate, -6, 6);
            n.AltM = v.altitude;
            n.VsMs = v.verticalSpeed;
            SSAAfdsController afds = s.Afds;
            n.McpAlt = afds.OrbMode ? float.NaN : (float)afds.AltTargetM;
            n.SelHdg = SelectedHeading;
            n.McpCourse = (float)afds.CourseDeg;
            n.Mode = (SSANdMode)Mathf.Clamp(Local?.Mode??s.EfisMode[side], 0, 3);
            n.Ctr = Local?.Ctr??s.EfisCtr[side];
            int range = Mathf.Clamp(Local?.Range??s.NdRangeIdx[side], 0, SSAVesselState.NdGlobalIndex);
            n.Global = range == SSAVesselState.NdGlobalIndex;
            n.RangeKm = s.NdRangeKmFor(range);
            n.Overlays = Local==null?s.NdOverlays[side]:0;
            n.Terrain = Local?.Terr??s.NdTerr[side];
            n.Vsd = Local?.Vsd??s.NdVsd[side];

            SSANdRoute.Fill(s.Fmc, n, body.name, Local==null?s.NdPlnCentre[side]:0);
            Pois(s, n, body);

            if (s.TrajImpactValid)
            {
                n.ImpactValid = true;
                n.ImpactLat = s.TrajImpactLat;
                n.ImpactLon = s.TrajImpactLon;
                n.ImpactTime = s.TrajImpactTime;
            }
            ITargetable target = v.targetObject;
            Transform tt = target?.GetTransform();
            Vessel tv = target?.GetVessel();
            if (tt != null && tv != null && tv.mainBody == body)
            {
                n.TargetValid = true;
                n.TargetLat = body.GetLatitude(tt.position);
                n.TargetLon = body.GetLongitude(tt.position);
                n.TargetName = TargetName(tv);
            }

            SSARunwayGuidance g = s.Runway;
            n.NavTuned = s.Ovh.IlsPower && g.ActiveTuned;
            n.NavSignal = n.NavTuned && g.SignalValid;
            n.LocValid = n.NavSignal && g.LocValid;
            n.GsValid = n.NavSignal && g.GsValid;
            n.NavIdent = g.ActiveRunway.Ident;
            n.NavFreq = (float)g.ActiveFreqMHz;
            n.NavRunwayCourse = (float)g.ActiveRunway.HeadingDeg;
            n.LocDots = (float)g.LocDots;
            n.GsDots = (float)g.GsDots;
            n.NavDme = g.DmeKm;
            n.StationLat = g.ActiveRunway.LocLat;
            n.StationLon = g.ActiveRunway.LocLon;

            _nav.Build(_m, n, _plot);
            if (_m.Terrain || _m.Vsd) FillTerrain(s, n, body);
            if (_lastNavHeading >= 0 && _lastNavHeading != SelectedHeading) _headingLineUntil = t + 10;
            _lastNavHeading = SelectedHeading;
            _m.HeadingLine = t < _headingLineUntil;
        }

        private double TerrainHeight(double lat, double lon)
        {
            if (Time.realtimeSinceStartup < _retryTerrain) return double.NaN;
            try { return _terrainBody.TerrainAltitude(lat, lon, true); }
            catch (Exception ex)
            {
                // A temporarily unavailable PQS must not disable the entire DU.
                _retryTerrain = Time.realtimeSinceStartup + 2;
                Debug.LogWarning("[SSAAvionics] ND terrain unavailable: " + ex.Message);
                return double.NaN;
            }
        }

        private void FillTerrain(SSAVesselState s, SSANdNavInput n, CelestialBody body)
        {
            if (_terrainBody != body)
            {
                _terrainBody = body;
                _retryTerrain = 0;
            }
            SSANdTerrainCache cache = null;
            double now = Time.realtimeSinceStartup;
            if (body.pqsController != null && now >= _retryTerrain)
            {
                if (_height == null) _height = TerrainHeight;
                int frame = Time.frameCount;
                cache = SSANdTerrainCache.Acquire(body.pqsController.GetInstanceID(), n, body.ocean, frame);
                cache.Update(n, frame, _height);
                if (now < _retryTerrain)
                {
                    cache.Invalidate();
                    cache = null;
                }
            }
            if (_m.Terrain)
            {
                if (_terr == null) _terr = new SSANdTerrain();
                SSAGearState gear = s.Ovh.DisplayGear;
                _terr.Prepare(cache, n.AltM, gear.Present != 0 && gear.Present == gear.Down, now);
            }
            if (!_m.Vsd) return;
            if (_vsd == null) _vsd = new SSANdVsd();
            SSAAfdsController afds = s.Afds;
            bool ias = !afds.OrbMode && !afds.MachMode && s.DisplayFlight.Tape == SSASpeedTape.Ias &&
                !s.Vessel.LandedOrSplashed && TimeWarp.CurrentRate == 1;
            _vsd.Prepare(n, cache, Approach(s, n, body),
                !afds.OrbMode && afds.PitchMode == AfdsPitchMode.Vs ? afds.VsTargetMs : double.NaN,
                s.IasMs, ias ? afds.IasTargetMs : double.NaN, s.DisplayFlight.SpeedTrend * .1);
        }

        private static SSANdApproach Approach(SSAVesselState s, SSANdNavInput n, CelestialBody body)
        {
            RunwaySpec dest = s.Fmc.RouteDestination?.Runway;
            RunwaySpec r = dest ?? (n.NavSignal ? s.Runway.ActiveRunway : null);
            if (r == null || !string.Equals(r.BodyName, body.name, StringComparison.OrdinalIgnoreCase))
                return default(SSANdApproach);
            int index = Array.IndexOf(SSARunwayGuidance.Runways, r);
            if (index < 0) return default(SSANdApproach);
            SSANdRunway ends = SSANdRoute.RunwayGeometry(index);
            bool live = n.GsValid && s.Runway.ActiveRunway == r;
            return new SSANdApproach
            {
                Ident = r.ShortId, Lat = r.GsLat, Lon = r.GsLon, AltM = r.AltMsl, Course = r.HeadingDeg,
                ThrLat = ends.ThrLat, ThrLon = ends.ThrLon, EndLat = ends.EndLat, EndLon = ends.EndLon,
                Profile = SSAGlidePath.For(r.ShortId, live ? s.Runway.SelectedGsDeg : r.DefaultGsDeg, body.Radius),
                Angle = live ? s.Runway.SelectedGsDeg : r.DefaultGsDeg, Live = live
            };
        }

        /// <summary>Ground track: bearing of the horizontal surface velocity; heading when nearly stationary.</summary>
        private static float Track(Vessel v, float heading)
        {
            if (v.horizontalSrfSpeed < 3) return heading;
            CelestialBody body = v.mainBody;
            Vector3d pos = v.CoMD, up = (pos - body.position).normalized, vel = v.srf_velocity;
            Vector3d horiz = vel - up * Vector3d.Dot(vel, up);
            Vector3d ahead = pos + horiz.normalized * 50.0;
            return (float)SSANdPlot.Bearing(v.latitude, v.longitude, body.GetLatitude(ahead), body.GetLongitude(ahead));
        }

        private Vessel _targetVessel;
        private string _targetName;

        private string TargetName(Vessel tv)
        {
            if (tv != _targetVessel)
            {
                _targetVessel = tv;
                string raw = tv.vesselName ?? "TGT";
                _targetName = (raw.Length > 14 ? raw.Substring(0, 14) : raw).ToUpperInvariant();
            }
            return _targetName;
        }

        // ------------------------------------------------------------------------------------------ overlay database
        private sealed class PoiSet
        {
            internal readonly List<SSANdPoi> Pois = new List<SSANdPoi>();
            internal readonly List<SSANdRunway> Runways = new List<SSANdRunway>();
        }

        private static readonly Dictionary<string, PoiSet> PoiSets = new Dictionary<string, PoiSet>();

        private static PoiSet PoisFor(CelestialBody body)
        {
            if (!PoiSets.TryGetValue(body.name, out PoiSet set))
            {
                set = new PoiSet();
                BuildPois(body, set.Pois, set.Runways);
                PoiSets[body.name] = set;
            }
            return set;
        }

        private static void Pois(SSAVesselState s, SSANdNavInput n, CelestialBody body)
        {
            PoiSet set = PoisFor(body);
            List<SSANdRunway> PoiRunwayCache = set.Runways;
            List<SSANdPoi> PoiCache = set.Pois;
            for (int i = 0; i < PoiRunwayCache.Count && i < n.PoiRunways.Length; i++) n.PoiRunways[n.PoiRunwayCount++] = PoiRunwayCache[i];
            for (int i = 0; i < PoiCache.Count && n.PoiCount < n.Pois.Length; i++) n.Pois[n.PoiCount++] = PoiCache[i];
            IReadOnlyList<SSAFmcFix> wps = s.Fmc.KspWaypoints;
            for (int i = 0; i < wps.Count && n.PoiCount < n.Pois.Length; i++)
                n.Pois[n.PoiCount++] = new SSANdPoi { Kind = SSANdPoiKind.Waypoint, Name = wps[i].Name, Lat = wps[i].Latitude, Lon = wps[i].Longitude, Runway = -1 };
        }

        /// <summary>Stations (ILS localizers of the runway database), airports (database runways grouped per airfield + Kerbal
        /// Konstructs launch sites of runway type, read by reflection; inert when KK is not installed).</summary>
        private static void BuildPois(CelestialBody body, List<SSANdPoi> PoiCache, List<SSANdRunway> PoiRunwayCache)
        {
            RunwaySpec[] r = SSARunwayGuidance.Runways;
            for (int i = 0; i < r.Length; i++)
            {
                if (!string.Equals(r[i].BodyName, body.name, StringComparison.OrdinalIgnoreCase)) continue;
                PoiCache.Add(new SSANdPoi { Kind = SSANdPoiKind.Station, Name = r[i].Ident, Lat = r[i].LocLat, Lon = r[i].LocLon, Course = r[i].HeadingDeg, Runway = -1 });
                if ((i & 1) != 0 || i + 1 >= r.Length) continue;
                SSANdRunway g = SSANdRoute.RunwayGeometry(i);
                string name = r[i].DisplayName ?? r[i].ShortId;
                int sp = name.IndexOf(' ');
                PoiRunwayCache.Add(g);
                PoiCache.Add(new SSANdPoi { Kind = SSANdPoiKind.Airport, Name = sp > 0 ? name.Substring(0, sp) : name,
                    Lat = (g.ThrLat + g.EndLat) / 2, Lon = (g.ThrLon + g.EndLon) / 2, Runway = PoiRunwayCache.Count - 1 });
            }
            EnsureKk();
            double bodyKm = body.Radius / 1000;
            for (int i = 0; i < KkSites.Count; i++)
            {
                KkSite k = KkSites[i];
                if (k.Body != body.name) continue;
                bool duplicate = false;
                for (int j = 0; j < PoiCache.Count && !duplicate; j++)
                    duplicate = PoiCache[j].Kind == SSANdPoiKind.Airport && SSANdPlot.DistanceKm(PoiCache[j].Lat, PoiCache[j].Lon, k.Lat, k.Lon, bodyKm) < 3;
                if (duplicate) continue;
                int rw = -1;
                if (!double.IsNaN(k.Heading) && k.LengthKm > 0.2)
                {
                    SSANdPlot.Destination(k.Lat, k.Lon, k.Heading + 180, k.LengthKm / 2, bodyKm, out double tl, out double tn);
                    SSANdPlot.Destination(k.Lat, k.Lon, k.Heading, k.LengthKm / 2, bodyKm, out double el, out double en);
                    PoiRunwayCache.Add(new SSANdRunway { Name = k.Name, ThrLat = tl, ThrLon = tn, EndLat = el, EndLon = en,
                        HalfWidthKm = Math.Max(0.02, k.WidthKm / 2) });
                    rw = PoiRunwayCache.Count - 1;
                }
                PoiCache.Add(new SSANdPoi { Kind = SSANdPoiKind.Airport, Name = k.Name, Lat = k.Lat, Lon = k.Lon, Runway = rw });
            }
        }

        private struct KkSite
        {
            internal string Name, Body;
            internal double Lat, Lon, Heading, LengthKm, WidthKm;
        }

        private static readonly List<KkSite> KkSites = new List<KkSite>();
        private static bool _kkRead;

        private static void EnsureKk()
        {
            if (_kkRead) return;
            _kkRead = true;
            try
            {
                Type manager = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name != "KerbalKonstructs") continue;
                    foreach (Type t in asm.GetTypes())
                        if (t.Name == "LaunchSiteManager") { manager = t; break; }
                }
                if (manager == null) return;
                const BindingFlags st = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                object sites = manager.GetProperty("AllLaunchSites", st)?.GetValue(null, null) ?? manager.GetField("allLaunchSites", st)?.GetValue(null);
                if (!(sites is IEnumerable list)) return;
                foreach (object site in list)
                {
                    if (site == null) continue;
                    string cat = Member(site, "sitecategory", "Category")?.ToString();
                    if (!string.Equals(cat, "Runway", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Member(site, "LaunchSiteName", "name") as string;
                    object b = Member(site, "body", "CelestialBody");
                    string bodyName = b is CelestialBody cb ? cb.name : Member(site, "bodyName") as string;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(bodyName)) continue;
                    double lat = Number(site, "refLat", "RefLatitude"), lon = Number(site, "refLon", "RefLongitude");
                    if (double.IsNaN(lat) || double.IsNaN(lon)) continue;
                    object inst = Member(site, "staticInstance");
                    double heading = inst != null ? Number(inst, "heading", "RotationAngle") : double.NaN;
                    double length = Number(site, "LaunchSiteLength"), width = Number(site, "LaunchSiteWidth");
                    string label = name.ToUpperInvariant();
                    KkSites.Add(new KkSite { Name = label.Length > 12 ? label.Substring(0, 12) : label, Body = bodyName, Lat = lat, Lon = lon,
                        Heading = heading, LengthKm = double.IsNaN(length) ? 0 : length / 1000, WidthKm = double.IsNaN(width) ? 0.06 : width / 1000 });
                }
                Debug.Log("[SSAAvionics] ND: " + KkSites.Count + " Kerbal Konstructs runway sites");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] ND: Kerbal Konstructs sites unavailable: " + ex.Message);
            }
        }

        private static object Member(object o, params string[] names)
        {
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = o.GetType();
            foreach (string n in names)
            {
                FieldInfo fi = t.GetField(n, f);
                if (fi != null) return fi.GetValue(o);
                PropertyInfo pi = t.GetProperty(n, f);
                if (pi != null && pi.GetIndexParameters().Length == 0) return pi.GetValue(o, null);
            }
            return null;
        }

        private static double Number(object o, params string[] names)
        {
            object v = Member(o, names);
            try { return v == null ? double.NaN : Convert.ToDouble(v); } catch { return double.NaN; }
        }

        // ============================================================================================ ORBIT plane view
        private Vector3d _down, _along;            // view basis (inertial orbit frame): towards own ship, flight direction
        private CelestialBody _centre;

        private static Vector3d BodyPos(CelestialBody b, double ut)
        {
            Vector3d p = Vector3d.zero;
            for (int guard = 0; b != null && b.orbit != null && guard < 8; guard++)
            {
                p += b.orbit.getRelativePositionAtUT(ut);
                b = b.orbit.referenceBody;
            }
            return p;
        }

        private static Vector3d BodyVel(CelestialBody b, double ut)
        {
            Vector3d p = Vector3d.zero;
            for (int guard = 0; b != null && b.orbit != null && guard < 8; guard++)
            {
                p += b.orbit.getOrbitalVelocityAtUT(ut);
                b = b.orbit.referenceBody;
            }
            return p;
        }

        private Vector2 Plane(Vector3d x) => new Vector2((float)(Vector3d.Dot(x, _along) / 1000), (float)(Vector3d.Dot(x, _down) / 1000));
        private Vector2 Axis(Vector3d x) => new Vector2((float)Vector3d.Dot(x, _along), (float)Vector3d.Dot(x, _down));

        /// <summary>Offset (plane km) of body <paramref name="b"/> relative to the view centre at <paramref name="ut"/>.</summary>
        private Vector2 Offset(CelestialBody b, double ut) => b == _centre ? Vector2.zero : Plane(BodyPos(b, ut) - BodyPos(_centre, ut));

        private static bool IsChildOf(CelestialBody b, CelestialBody parent) => b != null && parent != null && b != parent && b.referenceBody == parent;

        private static bool LeavesSoi(Orbit o) =>
            o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER || o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE;

        private static bool Next(Orbit o) => o.nextPatch != null && o.nextPatch.activePatch;

        /// <summary>AUTO centre body from the actual patch chain: encounter -> current body, escape -> parent.</summary>
        private static CelestialBody AutoCentre(Vessel v)
        {
            Orbit o = v.orbit;
            CelestialBody cb = v.mainBody;
            for (int k = 0; o != null && k < 6; k++)
            {
                if (o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER) return cb;
                if (o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE) return cb.referenceBody != null && cb.referenceBody != cb ? cb.referenceBody : cb;
                if (o.patchEndTransition != Orbit.PatchTransitionType.INITIAL) break;
                o = Next(o) ? o.nextPatch : null;
            }
            return cb;
        }

        private static CelestialBody ManualCentre(int index)
        {
            var bodies = FlightGlobals.Bodies;
            return index >= 0 && bodies != null && index < bodies.Count ? bodies[index] : null;
        }

        /// <summary>Perifocal axes of an orbit projected into the view plane (P towards periapsis, Q 90 deg ahead).</summary>
        private bool Conic(Orbit o, double ut0, Color color, SSANdStroke stroke, out SSANdConic c)
        {
            c = default(SSANdConic);
            Vector3d r0 = o.getRelativePositionAtUT(ut0), v0 = o.getOrbitalVelocityAtUT(ut0);
            Vector3d h = Vector3d.Cross(r0, v0);
            if (h.sqrMagnitude < 1e-6 || r0.sqrMagnitude < 1) return false;
            double f0 = o.TrueAnomalyAtUT(ut0);
            Vector3d rh = r0.normalized, q = Vector3d.Cross(h, r0).normalized;
            Vector3d p = rh * Math.Cos(f0) - q * Math.Sin(f0), qq = rh * Math.Sin(f0) + q * Math.Cos(f0);
            c = new SSANdConic { P = o.semiLatusRectum / 1000, E = o.eccentricity, AxisP = Axis(p), AxisQ = Axis(qq), Color = color, Stroke = stroke,
                MaxRadius = o.referenceBody.sphereOfInfluence / 1000 * 1.001 };
            return true;
        }

        /// <summary>Adds one patch (from <paramref name="utFrom"/>): full revolution when it is closed and does not end,
        /// cut at the atmosphere (or surface) entry and at the SOI exit. Returns the entry anomaly (NaN when none).</summary>
        private double Patch(Orbit o, double utFrom, Color color, SSANdStroke stroke, bool noFit, out SSANdConic c)
        {
            CelestialBody b = o.referenceBody;
            double ut0 = Math.Max(o.StartUT, utFrom);
            if (!Conic(o, ut0, color, stroke, out c)) return double.NaN;
            c.Offset = Offset(b, IsChildOf(b, _centre) ? ut0 : Planetarium.GetUniversalTime());
            c.NoFit = noFit;
            double e = o.eccentricity, f0 = o.TrueAnomalyAtUT(ut0), end;
            if (e < 1) end = f0 + 2 * Math.PI;
            else end = Math.Acos(-1 / e) - 1e-3;
            if (LeavesSoi(o))
            {
                double fe = o.TrueAnomalyAtUT(o.EndUT);
                while (fe < f0) fe += 2 * Math.PI;
                end = Math.Min(end, fe);
            }
            double entry = double.NaN, cut = b.Radius + (b.atmosphere ? b.atmosphereDepth : 0);
            if (o.PeR < cut && e > 1e-6)
            {
                double fin = -Math.Acos(Math.Max(-1, Math.Min(1, (o.semiLatusRectum / cut - 1) / e)));
                double fa = f0 < fin ? fin : fin + 2 * Math.PI;
                if (fa < end && (e < 1 || fa < Math.PI)) { end = fa; entry = fa; }
            }
            c.F0 = f0;
            c.F1 = end;
            _space.Conic(c);
            return entry;
        }

        private readonly SSANdConic[] _patchConic = new SSANdConic[8];

        private void FillOrbit(SSAVesselState s, int side, bool boxed)
        {
            Vessel v = s.Vessel;
            CelestialBody cb = v.mainBody;
            Orbit o0 = v.orbit;
            double now = Planetarium.GetUniversalTime();
            CelestialBody centre = ManualCentre(s.NdBody[side]) ?? AutoCentre(v);
            _centre = centre;
            int range = Mathf.Clamp(Local?.Range??s.NdRangeIdx[side], 0, SSAVesselState.NdGlobalIndex);
            bool manual = range < SSAVesselState.NdGlobalIndex;
            Vector3d rs = o0.getRelativePositionAtUT(now), vs = o0.getOrbitalVelocityAtUT(now);
            if (centre != cb)
            {
                rs += BodyPos(cb, now) - BodyPos(centre, now);
                vs += BodyVel(cb, now) - BodyVel(centre, now);
            }
            Vector3d h = Vector3d.Cross(rs, vs);
            _down = rs.normalized;
            _along = h.sqrMagnitude > 1e-6 ? Vector3d.Cross(h, rs).normalized : Vector3d.Cross(_down, Vector3d.forward).normalized;
            Vector2 ship = Plane(rs);

            bool hasNode = SSAFlightDisplayState.HasNode(v);
            ManeuverNode node = hasNode ? v.patchedConicSolver.maneuverNodes[0] : null;
            if (node != null && (node.nextPatch == null || node.patch == null)) node = null;
            double atmKm = centre.atmosphere ? centre.atmosphereDepth / 1000 : 0;
            bool lowOrbit = o0.eccentricity < 1 && o0.ApA < Math.Max(3 * (cb.atmosphere ? cb.atmosphereDepth : 0), 0.5 * cb.Radius);
            bool profile = centre == cb && !manual && lowOrbit && !LeavesSoi(o0) &&
                (node != null || cb.atmosphere && o0.PeA < cb.atmosphereDepth);
            string[] names = Names(centre);
            _space.BeginOrbit(_m, _plot, "ORB", names[0], boxed, centre.Radius / 1000, atmKm, profile, manual,
                manual ? s.NdRangeKmFor(range) : 0, ship, new Vector2(1, 0), !centre.atmosphere && !centre.ocean && (Planetarium.fetch == null || centre != Planetarium.fetch.Sun));

            // children of the centre body: orbits (grey, not part of the auto fit) and current positions
            if (centre.orbitingBodies != null)
                for (int i = 0; i < centre.orbitingBodies.Count; i++)
                {
                    CelestialBody m = centre.orbitingBodies[i];
                    if (m.orbit == null) continue;
                    if (Conic(m.orbit, now, SSANdLayout.MoonOrbit, SSANdStroke.Solid, out SSANdConic mc))
                    {
                        mc.F0 = m.orbit.TrueAnomalyAtUT(now);
                        mc.F1 = mc.F0 + 2 * Math.PI;
                        mc.NoFit = true;
                        mc.MaxRadius = double.PositiveInfinity;
                        mc.Stroke = SSANdStroke.Solid;
                        _space.Conic(mc);
                    }
                    Vector2 mp = Offset(m, now);
                    _space.FilledRing(mp, (float)(m.Radius / 1000), SSANdLayout.MoonFill, Grey, true);
                    _space.Mark(mp, SSANdMarkKind.Dot, Grey, 0, Names(m)[0], new Vector2(-16, 0), 1, 22, noFit: true);
                }

            // actual patch chain: current patch white, patches after an SOI change cyan
            Orbit p = o0;
            double entryAnomaly = double.NaN;
            int entryPatch = -1, count = 0;
            for (int k = 0; p != null && k < 5; k++)
            {
                double ent = Patch(p, k == 0 ? now : p.StartUT, k == 0 ? SSANdLayout.OrbitWhite : Cyan, SSANdStroke.Solid, false, out _patchConic[count]);
                if (!double.IsNaN(ent) && double.IsNaN(entryAnomaly)) { entryAnomaly = ent; entryPatch = count; }
                Encounter(p, k);
                count++;
                if (!LeavesSoi(p) || !Next(p)) break;
                p = p.nextPatch;
            }
            // apsides of the current patch
            SSANdConic c0 = _patchConic[0];
            if (o0.referenceBody == centre && c0.P > 0)
            {
                if (o0.eccentricity < 1 && !LeavesSoi(o0))
                    _space.Mark(SSANdPlot.ConicPoint(c0.P, c0.E, c0.AxisP, c0.AxisQ, Math.PI), SSANdMarkKind.Dot, Cyan, 7, "AP ",
                        new Vector2(-14, -18.5f), 1, 24, SSANdFormat.Integer, o0.ApA / 1000);
                if (o0.timeToPe > 0 || o0.eccentricity < 1)
                    _space.Mark(SSANdPlot.ConicPoint(c0.P, c0.E, c0.AxisP, c0.AxisQ, 0), SSANdMarkKind.Dot, Cyan, 7, "PE ",
                        new Vector2(14, 17.5f), -1, 24, SSANdFormat.Integer, o0.PeA / 1000);
            }
            // manoeuvre node + post-burn chain (magenta dashed)
            Vector2 nodeKm = new Vector2(float.NaN, float.NaN);
            if (node != null)
            {
                nodeKm = Plane(node.patch.getRelativePositionAtUT(node.UT)) + Offset(node.patch.referenceBody, node.UT);
                Orbit q = node.nextPatch;
                for (int k = 0; q != null && k < 4; k++)
                {
                    SSANdConic pc;
                    double ent = Patch(q, node.UT, Magenta, SSANdStroke.Dash, false, out pc);
                    if (!double.IsNaN(ent) && double.IsNaN(entryAnomaly) || !double.IsNaN(ent) && k == 0)
                    {
                        entryAnomaly = ent;
                        _patchConic[7] = pc;
                        entryPatch = 7;
                    }
                    Encounter(q, 1);
                    if (!LeavesSoi(q) || !Next(q)) break;
                    q = q.nextPatch;
                }
                _space.Mark(nodeKm, SSANdMarkKind.Node, SSANdLayout.NodeBlue, profile ? 10 : 11, "NODE",
                    profile ? new Vector2(16, -15.8f) : new Vector2(18, -18.5f), -1, profile ? 22 : 24);
            }
            // atmosphere entry: Trajectories impact (if any) or an "ATM" tick
            Vector2 entryKm = new Vector2(float.NaN, float.NaN);
            if (entryPatch >= 0 && !double.IsNaN(entryAnomaly))
            {
                SSANdConic ec = _patchConic[entryPatch];
                entryKm = ec.Offset + SSANdPlot.ConicPoint(ec.P, ec.E, ec.AxisP, ec.AxisQ, entryAnomaly);
                bool impact = s.TrajImpactValid && centre == cb && cb.atmosphere;
                if (impact)
                {
                    double dl = cb.rotates && cb.rotationPeriod > 0 ? 360 * s.TrajImpactTime / cb.rotationPeriod : 0;
                    Vector2 ik = Plane(cb.GetRelSurfacePosition(s.TrajImpactLat, s.TrajImpactLon + dl, 0).xzy);
                    double ae = Math.Atan2(entryKm.x, entryKm.y), ai = Math.Atan2(ik.x, ik.y);
                    while (ai < ae) ai += 2 * Math.PI;
                    if (ai - ae > Math.PI) ai -= 2 * Math.PI;
                    float re = entryKm.magnitude, ri = ik.magnitude;
                    _space.BeginPoly();
                    for (int j = 0; j <= 24; j++)
                    {
                        double a = ae + (ai - ae) * j / 24;
                        float r = Mathf.Lerp(re, ri, j / 24f);
                        _space.PolyPoint(new Vector2((float)Math.Sin(a) * r, (float)Math.Cos(a) * r));
                    }
                    _space.EndPoly(Magenta, SSANdStroke.ShortDash);
                    _space.Mark(ik, SSANdMarkKind.Impact, Amber, profile ? 11 : 13, "IMPACT", profile ? new Vector2(-14, -17.8f) : new Vector2(4, 46.1f), profile ? 1 : -1, 22);
                }
                else if (centre.atmosphere) _space.Mark(entryKm, SSANdMarkKind.AtmTick, Amber, 12, "ATM", new Vector2(18, 4), -1, 22);
            }
            ClosestApproach(v, node, now);
            if (manual) _space.OrbitLabel(v.altitude / 1000);
            _space.FinishOrbit();

            OrbitRows(s, o0, node, now, manual, range, ship, nodeKm, entryKm, profile);
            if (profile) Profile(s, o0, node, now);
        }

        private double _caStamp = -10, _caUt = double.NaN, _caDist;
        private Orbit _caOrbit;
        private CelestialBody _caTarget;

        /// <summary>Target body orbiting the view centre (e.g. a planet in the Sun view): its position at the closest approach
        /// of our trajectory around the centre (actual chain first, else the post-burn chain), sampled at 1 Hz.</summary>
        private void ClosestApproach(Vessel v, ManeuverNode node, double now)
        {
            CelestialBody t = v.targetObject as CelestialBody;
            if (t == null || t == v.mainBody || !IsChildOf(t, _centre) || t.orbit == null) return;
            Orbit o = null;
            for (Orbit p = v.orbit; p != null && o == null; p = LeavesSoi(p) && Next(p) ? p.nextPatch : null)
                if (p.referenceBody == _centre) o = p;
            if (o == null && node != null)
                for (Orbit p = node.nextPatch; p != null && o == null; p = LeavesSoi(p) && Next(p) ? p.nextPatch : null)
                    if (p.referenceBody == _centre) o = p;
            if (o == null) return;
            if (Time.realtimeSinceStartup - _caStamp > 1 || o != _caOrbit || t != _caTarget)
            {
                _caStamp = Time.realtimeSinceStartup;
                _caOrbit = o;
                _caTarget = t;
                double t0 = Math.Max(o.StartUT, now);
                double t1 = LeavesSoi(o) ? o.EndUT : t0 + (o.eccentricity < 1 ? o.period : 50 * 86400);
                _caUt = double.NaN;
                _caDist = double.MaxValue;
                for (int i = 0; i <= 240; i++)
                {
                    double ut = t0 + (t1 - t0) * i / 240;
                    double d = (o.getRelativePositionAtUT(ut) - t.orbit.getRelativePositionAtUT(ut)).magnitude;
                    if (d < _caDist) { _caDist = d; _caUt = ut; }
                }
            }
            if (double.IsNaN(_caUt)) return;
            Vector2 tp = Offset(t, _caUt), own = Plane(o.getRelativePositionAtUT(_caUt)) + Offset(o.referenceBody, _caUt);
            _space.FilledRing(tp, (float)(t.Radius / 1000), SSANdLayout.MoonFill, Magenta);
            _space.Mark(tp, SSANdMarkKind.Dot, Magenta, 0, Names(t)[0], new Vector2(14, -18.5f), -1, 22);
            _space.BeginPoly();
            _space.PolyPoint(own);
            _space.PolyPoint(tp);
            _space.EndPoly(Magenta, SSANdStroke.ShortDash);
            _space.Mark(own, SSANdMarkKind.Dot, White, 5, "CA ", new Vector2(14, 26), -1, 22, SSANdFormat.KmInt, Math.Max(0, _caDist - t.Radius) / 1000);
        }

        /// <summary>Encounter in the chain: the moon at the encounter (frozen, KSP map style) with its SOI.</summary>
        private void Encounter(Orbit p, int k)
        {
            if (p.patchEndTransition != Orbit.PatchTransitionType.ENCOUNTER || !Next(p)) return;
            CelestialBody m = p.nextPatch.referenceBody;
            if (!IsChildOf(m, _centre)) return;
            Vector2 at = Offset(m, p.nextPatch.StartUT);
            float soi = (float)(m.sphereOfInfluence / 1000);
            _space.Ring(at, soi, SSANdLayout.SoiRing);
            _space.FilledRing(at, (float)(m.Radius / 1000), SSANdLayout.MoonFill, Grey, true);
            _space.Mark(at + new Vector2(soi * 0.8f, -soi * 0.6f), SSANdMarkKind.Dot, Cyan, 0, Names(m)[1], new Vector2(10, 0), -1, 22, noFit: true);
        }

        private void OrbitRows(SSAVesselState s, Orbit o0, ManeuverNode node, double now, bool manual, int range, Vector2 ship,
            Vector2 nodeKm, Vector2 entryKm, bool profile)
        {
            SSANdModel m = _m;
            CelestialBody cb = o0.referenceBody;
            if (manual)
            {
                m.AddLeft("RNG", s.NdRangeKmFor(range), SSANdFormat.KmInt, White, "MAN ");
                Vector2 ev = !float.IsNaN(nodeKm.x) ? nodeKm : entryKm;
                if (!float.IsNaN(ev.x))
                {
                    double ang = Math.Atan2(ship.x * ev.y - ship.y * ev.x, ship.x * ev.x + ship.y * ev.y);
                    double dist = Math.Abs(ang) * (ship.magnitude + ev.magnitude) / 2;
                    _plot.Text(new Vector2(1260, 36), !float.IsNaN(nodeKm.x) ? "NODE  " : "ATM  ", 24, !float.IsNaN(nodeKm.x) ? Magenta : Amber,
                        1, false, SSANdFormat.KmInt, dist, " AHEAD", -1);
                }
                return;
            }
            bool closed = o0.eccentricity < 1 && !LeavesSoi(o0);
            double cut = cb.Radius + (cb.atmosphere ? cb.atmosphereDepth : 0);
            bool returning = !closed && o0.patchEndTransition != Orbit.PatchTransitionType.ENCOUNTER || o0.PeR < cut;
            if (o0.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER && o0.eccentricity < 1)
            {
                m.AddLeft("AP", o0.ApA / 1000, SSANdFormat.Km, White);
                m.AddLeft("PE", o0.PeA / 1000, SSANdFormat.KmInt, White);
                m.AddLeft("INC", o0.inclination, SSANdFormat.Degrees, White);
            }
            else if (returning)
            {
                m.AddLeft("PE", o0.PeA / 1000, SSANdFormat.KmInt, White);
                if (o0.timeToPe > 0) m.AddLeft("T-PE", o0.timeToPe, SSANdFormat.Time, White);
                m.AddLeft("INC", o0.inclination, SSANdFormat.Degrees, White);
                m.AddLeft("ALT", s.Vessel.altitude / 1000, SSANdFormat.KmInt, White);
            }
            else
            {
                m.AddLeft("AP", o0.ApA / 1000, SSANdFormat.Km, White);
                if (!profile) m.AddLeft("T-AP", o0.timeToAp, SSANdFormat.Time, White);
                m.AddLeft("PE", o0.PeA / 1000, SSANdFormat.Km, White);
                if (!profile) m.AddLeft("INC", o0.inclination, SSANdFormat.Degrees, White);
                m.AddLeft("PER", o0.period, SSANdFormat.Time, White);
            }
            if (node != null)
            {
                m.AddRight("NODE", now - node.UT, SSANdFormat.SignedTime, Magenta);
                m.AddRight("ΔV", node.GetBurnVector(node.patch).magnitude, SSANdFormat.Speed, Magenta);
                m.AddRight("PE", node.nextPatch.PeA / 1000, SSANdFormat.KmInt, Magenta);
                return;
            }
            if (LeavesSoi(o0) && Next(o0))
            {
                Orbit n = o0.nextPatch;
                string[] bn = Names(n.referenceBody);
                if (o0.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER)
                {
                    m.AddRight(bn[1], o0.EndUT - now, SSANdFormat.Time, Cyan);
                    m.AddRight(bn[2], n.PeA / 1000, SSANdFormat.KmInt, Cyan);
                    m.AddRight(bn[3], n.inclination, SSANdFormat.Degrees, Cyan);
                }
                else
                {
                    m.AddRight("SOI EXIT", o0.EndUT - now, SSANdFormat.Time, Cyan);
                    m.AddRight(bn[2], n.PeA / 1000, SSANdFormat.KmInt, Cyan);
                }
                return;
            }
            double toAtm = TimeToRadius(o0, cut);
            if (cb.atmosphere && !double.IsNaN(toAtm)) m.AddRight("ATM", toAtm, SSANdFormat.Time, Amber);
        }

        /// <summary>UT of the next periapsis passage at or after <paramref name="after"/> (valid for future patches too, whose
        /// timeToPe is not maintained): epoch - ObT at epoch, plus whole periods for ellipses.</summary>
        private static double UtPe(Orbit o, double after)
        {
            double pe = o.epoch - o.ObTAtEpoch;
            if (o.eccentricity < 1 && o.period > 0)
                pe += Math.Ceiling((after - pe) / o.period) * o.period;
            return pe;
        }

        /// <summary>Seconds until the orbit next descends through radius <paramref name="r"/> (NaN when it does not).</summary>
        private static double TimeToRadius(Orbit o, double r)
        {
            if (o.PeR >= r || o.eccentricity < 1e-6) return double.NaN;
            double e = o.eccentricity, fin = -Math.Acos(Math.Max(-1, Math.Min(1, (o.semiLatusRectum / r - 1) / e)));
            double mean;
            if (e < 1)
            {
                double ea = 2 * Math.Atan(Math.Sqrt((1 - e) / (1 + e)) * Math.Tan(fin / 2));
                mean = ea - e * Math.Sin(ea);
            }
            else
            {
                double x = Math.Sqrt((e - 1) / (e + 1)) * Math.Tan(fin / 2);
                double fh = 0.5 * Math.Log((1 + x) / (1 - x));
                mean = e * Math.Sinh(fh) - fh;
            }
            double toPe = o.timeToPe, t = toPe + mean / Math.Max(1e-12, o.meanMotion);   // mean < 0: before periapsis
            if (e < 1 && t < 0) t += o.period;
            return t >= 0 ? t : double.NaN;
        }

        // ------------------------------------------------------------------------------------------ profile strip
        private const int ProfileSamples = 160, TerrainSamples = 120;
        private readonly double[] _curAlt = new double[ProfileSamples + 1], _postAlt = new double[ProfileSamples + 1];
        private readonly double[] _terrain = new double[TerrainSamples + 1], _terrainNext = new double[TerrainSamples + 1];
        private double _profileStamp = -1, _profileSpan, _terrainSpan, _terrainNextSpan, _terrainStamp, _postStart, _postEnd, _nodeAlt;
        private int _terrainCursor = -1;
        private bool _terrainValid;

        private void Profile(SSAVesselState s, Orbit o0, ManeuverNode node, double now)
        {
            Vessel v = s.Vessel;
            CelestialBody cb = v.mainBody;
            double atm = cb.atmosphere ? cb.atmosphereDepth / 1000 : 0;
            float altMax = (float)(Math.Ceiling(Math.Max(atm * 1.43, o0.ApA / 1000 * 1.15) / 10) * 10);
            double span = o0.period * 1.06;
            if (node != null) span = Math.Max(span, Math.Min(3 * o0.period, node.UT - now + o0.period * 0.5));
            if (s.TrajImpactValid) span = Math.Max(span, Math.Min(3 * o0.period, s.TrajImpactTime * 1.05));
            double tickMin = 1;
            double[] steps = TickSteps;
            for (int i = 0; i < steps.Length; i++) { tickMin = steps[i]; if (span / 60 / steps[i] <= 7) break; }
            // altitude curves: recomputed at 2 Hz (Kepler solves), re-projected every frame
            double rt = Time.realtimeSinceStartup;
            if (rt - _profileStamp > 0.5 || Math.Abs(span - _profileSpan) > _profileSpan * 0.05)
            {
                _profileStamp = rt;
                _profileSpan = span;
                for (int i = 0; i <= ProfileSamples; i++) _curAlt[i] = (o0.getRelativePositionAtUT(now + span * i / ProfileSamples).magnitude - cb.Radius) / 1000;
                _postStart = _postEnd = double.NaN;
                if (node != null && node.nextPatch.referenceBody == cb)
                {
                    Orbit q = node.nextPatch;
                    _postStart = node.UT - now;
                    _nodeAlt = (node.patch.getRelativePositionAtUT(node.UT).magnitude - cb.Radius) / 1000;
                    for (int i = 0; i <= ProfileSamples; i++)
                    {
                        double t = _postStart + (span - _postStart) * i / ProfileSamples;
                        _postAlt[i] = t > q.EndUT - now && LeavesSoi(q) ? double.NaN : (q.getRelativePositionAtUT(now + t).magnitude - cb.Radius) / 1000;
                    }
                    _postEnd = span;
                }
            }
            _space.BeginProfile(span, altMax, (float)atm, (float)tickMin);
            Terrain(o0, node, cb, now, span);
            if (_terrainValid)
            {
                _space.ProfilePath(SSANdLayout.Terrain, SSANdStroke.Solid);
                for (int i = 0; i <= TerrainSamples; i++)
                {
                    double t = _terrainSpan * i / TerrainSamples - (now - _terrainStamp);
                    if (t >= 0 && t <= span) _space.ProfileTo(t, _terrain[i]);
                }
                _space.ProfileEnd();
            }
            double cutAlt = atm > 0 ? atm : 0;
            _space.ProfilePath(SSANdLayout.OrbitWhite, SSANdStroke.Solid);
            for (int i = 0; i <= ProfileSamples; i++)
            {
                _space.ProfileTo(span * i / ProfileSamples, _curAlt[i]);
                if (_curAlt[i] < 0) break;
            }
            _space.ProfileEnd();
            if (!double.IsNaN(_postStart))
            {
                double entryT = double.NaN;
                _space.ProfilePath(Magenta, SSANdStroke.Dash);
                for (int i = 0; i <= ProfileSamples; i++)
                {
                    double t = _postStart + (_postEnd - _postStart) * i / ProfileSamples, a = _postAlt[i];
                    if (double.IsNaN(a)) break;
                    _space.ProfileTo(t, Math.Max(a, cutAlt));
                    if (a < cutAlt) { entryT = t; break; }
                }
                _space.ProfileEnd();
                // atmospheric part: only with Trajectories (entry point -> predicted impact), never invented
                if (!double.IsNaN(entryT) && s.TrajImpactValid && s.TrajImpactTime > entryT && cb.atmosphere)
                {
                    _space.ProfilePath(Magenta, SSANdStroke.ShortDash);
                    _space.ProfileTo(entryT, cutAlt);
                    _space.ProfileTo(s.TrajImpactTime, 0);
                    _space.ProfileEnd();
                }
                _space.ProfileMark(_postStart, _nodeAlt, SSANdMarkKind.Node, SSANdLayout.NodeBlue, 10, 0, "NODE", new Vector2(0, -25.8f), 0);
            }
            if (s.TrajImpactValid && cb.atmosphere)
                _space.ProfileMark(s.TrajImpactTime, 0, SSANdMarkKind.Impact, Amber, 11, 0, "IMPACT +", new Vector2(16, -21.8f), -1,
                    SSANdFormat.Integer, Math.Round(s.TrajImpactTime / 60));
            _space.ProfileMark(0, v.altitude / 1000, SSANdMarkKind.Ship, White, 1, 90);
        }

        /// <summary>Terrain under the predicted ground track, sampled a few points per frame (PQS queries are costly).</summary>
        private void Terrain(Orbit o0, ManeuverNode node, CelestialBody cb, double now, double span)
        {
            if (cb.pqsController == null) { _terrainValid = false; return; }
            if (_terrainCursor < 0)
            {
                if (Time.realtimeSinceStartup - _terrainRealStamp < 5 && _terrainValid && Math.Abs(span - _terrainSpan) < span * 0.1) return;
                _terrainCursor = 0;
                _terrainNextSpan = span;
                _terrainNextStamp = now;
            }
            for (int k = 0; k < 4 && _terrainCursor <= TerrainSamples; k++, _terrainCursor++)
            {
                double t = _terrainNextSpan * _terrainCursor / TerrainSamples, ut = _terrainNextStamp + t;
                Orbit o = node != null && ut > node.UT && node.nextPatch.referenceBody == cb ? node.nextPatch : o0;
                LatLonAt(o, cb, ut, Planetarium.GetUniversalTime(), out double lat, out double lon);
                _terrainNext[_terrainCursor] = Math.Max(0, cb.TerrainAltitude(lat, lon, true)) / 1000;
            }
            if (_terrainCursor > TerrainSamples)
            {
                Array.Copy(_terrainNext, _terrain, _terrain.Length);
                _terrainSpan = _terrainNextSpan;
                _terrainStamp = _terrainNextStamp;
                _terrainValid = true;
                _terrainCursor = -1;
                _terrainRealStamp = Time.realtimeSinceStartup;
            }
        }

        private double _terrainNextStamp;
        private float _terrainRealStamp;

        /// <summary>Body-fixed latitude / longitude of an orbit position at <paramref name="ut"/> (rotation since now removed).</summary>
        private static void LatLonAt(Orbit o, CelestialBody cb, double ut, double now, out double lat, out double lon)
        {
            Vector3d world = cb.position + o.getRelativePositionAtUT(ut).xzy;
            lat = cb.GetLatitude(world);
            lon = cb.GetLongitude(world) - (cb.rotates && cb.rotationPeriod > 0 ? 360 * (ut - now) / cb.rotationPeriod : 0);
        }

        // ============================================================================================ TRACK / arrival
        private const int TrackSamples = 180, TrackLists = 5;
        private static readonly Color[] TrackColors = { SSANdLayout.OrbitWhite, Grey, Dim };
        private static readonly double[] TickSteps = { 1, 2, 5, 10, 15, 30, 60, 120, 240 };
        private readonly double[] _trkLat = new double[TrackLists * (TrackSamples + 1)], _trkLon = new double[TrackLists * (TrackSamples + 1)];
        private readonly double[] _trkLatNext = new double[TrackLists * (TrackSamples + 1)], _trkLonNext = new double[TrackLists * (TrackSamples + 1)];
        private readonly int[] _trkCount = new int[TrackLists], _trkCountNext = new int[TrackLists];
        private int _trkCursor = -1;
        private float _trkStamp = -10;
        private double _trkUt;
        private CelestialBody _trkBody;
        private bool _trkArrival;
        // list roles: 0..2 = current revolution + next two (or the arrival patch), 3 = post-burn track, 4 unused
        private double _trkNodeLat = double.NaN, _trkNodeLon, _trkPeLat = double.NaN, _trkPeLon, _trkAtmLat = double.NaN, _trkAtmLon;
        private double _nNodeLat, _nNodeLon, _nAtmLat, _nAtmLon;

        private readonly Vector2[] _trkLabels = new Vector2[32];

        private void FillTrack(SSAVesselState s, int side, bool boxed)
        {
            Vessel v = s.Vessel;
            CelestialBody cb = v.mainBody;
            double now = Planetarium.GetUniversalTime();
            // arrival view: far from the current body with an SOI change ahead -> the next body's ground map
            Orbit arrival = null;
            if (v.altitude > 2 * cb.Radius && LeavesSoi(v.orbit) && Next(v.orbit)) arrival = v.orbit.nextPatch;
            CelestialBody body = arrival != null ? arrival.referenceBody : cb;
            _space.BeginTrack(_m, _plot, arrival != null ? "ARR" : "TRACK", Names(body)[0], boxed);
            bool[] land = Land(body);
            if (land != null) _space.Land(land, LandW, LandH);
            UpdateTrackCache(s, v, body, arrival, now);

            Color[] colors = TrackColors;
            for (int l = 2; l >= 0; l--)
            {
                if (_trkCount[l] < 2) continue;
                _space.TrackPath(arrival != null ? Cyan : colors[l]);
                int b = l * (TrackSamples + 1);
                for (int i = 0; i < _trkCount[l]; i++) _space.TrackTo(_trkLat[b + i], _trkLon[b + i]);
                _space.TrackEnd();
            }
            if (_trkCount[3] >= 2)
            {
                _space.TrackPath(Magenta, SSANdStroke.ShortDash);
                int b = 3 * (TrackSamples + 1);
                for (int i = 0; i < _trkCount[3]; i++) _space.TrackTo(_trkLat[b + i], _trkLon[b + i]);
                _space.TrackEnd();
            }
            if (!double.IsNaN(_trkNodeLat))
                _space.TrackMark(_trkNodeLat, _trkNodeLon, SSANdMarkKind.Node, SSANdLayout.NodeBlue, 11, 0, "NODE", new Vector2(0, -25.8f), 0);
            if (!double.IsNaN(_trkPeLat))
                _space.TrackMark(_trkPeLat, _trkPeLon, SSANdMarkKind.Dot, Cyan, 7, 0, "PE", new Vector2(0, -21.8f), 0);
            if (!double.IsNaN(_trkAtmLat))
                _space.TrackMark(_trkAtmLat, _trkAtmLon, SSANdMarkKind.AtmTick, Amber, 12, 0, "ATM", new Vector2(0, 26.2f), 0);
            if (arrival == null && s.TrajImpactValid)
                _space.TrackMark(s.TrajImpactLat, s.TrajImpactLon, SSANdMarkKind.Impact, Amber, 13, 0, "IMPACT", new Vector2(-6, -27.8f), 1);
            List<SSANdPoi> pois = PoisFor(body).Pois;
            int labelled = 0;
            for (int i = 0; i < pois.Count; i++)
                if (pois[i].Kind == SSANdPoiKind.Airport)
                {
                    // Neighbouring fields (e.g. two KSC entries a few km apart) collapse to one label on a world map.
                    Vector2 q = SSANdPlot.Track(pois[i].Lat, pois[i].Lon);
                    bool clash = false;
                    for (int j = 0; j < labelled && !clash; j++) clash = (_trkLabels[j] - q).sqrMagnitude < 60 * 60;
                    if (!clash && labelled < _trkLabels.Length) _trkLabels[labelled++] = q;
                    _space.TrackMark(pois[i].Lat, pois[i].Lon, SSANdMarkKind.Airport, Cyan, 11, 0, clash ? null : pois[i].Name, new Vector2(0, 31.5f), 0, 24);
                }
            if (arrival == null)
            {
                // own ship, pointing along the ground track
                double lat2, lon2;
                LatLonAt(v.orbit, cb, now + 20, now, out lat2, out lon2);
                Vector2 a = SSANdPlot.Track(v.latitude, v.longitude), b2 = SSANdPlot.Track(lat2, lon2);
                Vector2 d = b2 - a;
                if (Mathf.Abs(d.x) > 600) d.x -= Mathf.Sign(d.x) * (SSANdLayout.TrackX1 - SSANdLayout.TrackX0);
                _space.TrackMark(v.latitude, v.longitude, SSANdMarkKind.Ship, White, 1, Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg);
            }
        }

        private void UpdateTrackCache(SSAVesselState s, Vessel v, CelestialBody body, Orbit arrival, double now)
        {
            bool restart = _trkBody != body || _trkArrival != (arrival != null);
            if (_trkCursor < 0 && (restart || Time.realtimeSinceStartup - _trkStamp > 1.0))
            {
                _trkCursor = 0;
                _trkUt = now;
                for (int l = 0; l < TrackLists; l++) _trkCountNext[l] = 0;
                _nNodeLat = _nAtmLat = double.NaN;
                if (restart) { for (int l = 0; l < TrackLists; l++) _trkCount[l] = 0; _trkNodeLat = _trkPeLat = _trkAtmLat = double.NaN; }
                _trkBody = body;
                _trkArrival = arrival != null;
            }
            if (_trkCursor < 0) return;
            // budget: ~90 orbit samples per frame; a full refresh takes a few frames
            int budget = 90;
            ManeuverNode node = SSAFlightDisplayState.HasNode(v) ? v.patchedConicSolver.maneuverNodes[0] : null;
            Orbit o0 = arrival ?? v.orbit;
            CelestialBody cb = o0.referenceBody;
            double cut = cb.Radius + (cb.atmosphere ? cb.atmosphereDepth : 0);
            while (budget > 0 && _trkCursor >= 0)
            {
                int list = _trkCursor / (TrackSamples + 1), i = _trkCursor % (TrackSamples + 1);
                if (list >= 4) { Finish(); break; }
                double t0, t1;
                Orbit o = o0;
                if (list < 3)
                {
                    if (arrival != null)
                    {
                        if (list > 0) { _trkCursor = 3 * (TrackSamples + 1); continue; }
                        // from the SOI entry to a little past periapsis (or the SOI exit / atmosphere entry)
                        t0 = Math.Max(arrival.StartUT, _trkUt);
                        double pe = UtPe(arrival, t0);
                        t1 = LeavesSoi(arrival) ? arrival.EndUT : pe + Math.Max(600, 0.1 * (pe - t0));
                        if (pe > t0) t1 = Math.Min(t1, pe + Math.Max(600, 0.1 * (pe - t0)));
                    }
                    else
                    {
                        double per = o0.eccentricity < 1 ? o0.period : 3600;
                        if (o0.eccentricity >= 1 && list > 0) { _trkCursor = 3 * (TrackSamples + 1); continue; }
                        t0 = _trkUt + list * per;
                        t1 = t0 + per;
                        if (LeavesSoi(o0)) t1 = Math.Min(t1, o0.EndUT);
                        if (t0 >= t1) { _trkCursor = (list + 1) * (TrackSamples + 1); continue; }
                    }
                }
                else
                {
                    if (node == null || node.nextPatch == null || node.nextPatch.referenceBody != cb || arrival != null) { Finish(); break; }
                    o = node.nextPatch;
                    t0 = node.UT;
                    t1 = t0 + (o.eccentricity < 1 ? o.period : 3600);
                    if (LeavesSoi(o)) t1 = Math.Min(t1, o.EndUT);
                }
                double ut = t0 + (t1 - t0) * i / TrackSamples;
                int idx = list * (TrackSamples + 1) + _trkCountNext[list];
                double r = o.getRelativePositionAtUT(ut).magnitude;
                bool below = r < cut;
                if (below && cb.atmosphere && double.IsNaN(_nAtmLat) && (list == 3 || node == null || arrival != null) && _trkCountNext[list] > 0)
                {
                    // last sample above the atmosphere ~ entry point
                    _nAtmLat = _trkLatNext[idx - 1];
                    _nAtmLon = _trkLonNext[idx - 1];
                }
                if (!below || _trkCountNext[list] == 0)
                {
                    LatLonAt(o, cb, ut, now, out double lat, out double lon);
                    _trkLatNext[idx] = lat;
                    _trkLonNext[idx] = lon;
                    _trkCountNext[list]++;
                    if (list == 3 && i == 0) { _nNodeLat = lat; _nNodeLon = lon; }
                }
                budget--;
                if (below || i == TrackSamples) _trkCursor = (list + 1) * (TrackSamples + 1);
                else _trkCursor++;
            }

            void Finish()
            {
                Array.Copy(_trkLatNext, _trkLat, _trkLat.Length);
                Array.Copy(_trkLonNext, _trkLon, _trkLon.Length);
                Array.Copy(_trkCountNext, _trkCount, TrackLists);
                _trkNodeLat = _nNodeLat; _trkNodeLon = _nNodeLon;
                _trkAtmLat = _nAtmLat; _trkAtmLon = _nAtmLon;
                double pe = arrival != null ? UtPe(arrival, Math.Max(arrival.StartUT, _trkUt)) : double.NaN;
                if (arrival != null && pe > _trkUt && arrival.PeR > arrival.referenceBody.Radius)
                {
                    LatLonAt(arrival, arrival.referenceBody, pe, Planetarium.GetUniversalTime(), out _trkPeLat, out _trkPeLon);
                }
                else _trkPeLat = double.NaN;
                _trkCursor = -1;
                _trkStamp = Time.realtimeSinceStartup;
            }
        }

        // ------------------------------------------------------------------------------------------ land / sea grid
        private const int LandW = 72, LandH = 36;
        private static readonly Dictionary<CelestialBody, bool[]> LandGrids = new Dictionary<CelestialBody, bool[]>();
        private static readonly Dictionary<CelestialBody, int> LandProgress = new Dictionary<CelestialBody, int>();
        private static int _landFrame;

        /// <summary>Land / sea grid (5 deg cells) from PQS terrain samples, built over many frames (shared by all NDs).</summary>
        private static bool[] Land(CelestialBody body)
        {
            if (body.pqsController == null || !body.ocean) return null;
            if (!LandGrids.TryGetValue(body, out bool[] grid))
            {
                grid = new bool[LandW * LandH];
                LandGrids[body] = grid;
                LandProgress[body] = 0;
            }
            int done = LandProgress[body];
            if (done >= grid.Length) return grid;
            if (_landFrame == Time.frameCount) return null;
            _landFrame = Time.frameCount;
            for (int k = 0; k < 12 && done < grid.Length; k++, done++)
            {
                int x = done % LandW, y = done / LandW;
                double lat = 90 - (y + 0.5) * 180.0 / LandH, lon = -180 + (x + 0.5) * 360.0 / LandW;
                grid[done] = body.TerrainAltitude(lat, lon, true) > 0;
            }
            LandProgress[body] = done;
            return done >= grid.Length ? grid : null;
        }
    }
}
