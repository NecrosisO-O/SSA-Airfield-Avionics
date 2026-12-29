using System;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Aural warning logic: alert tones (master warning, fire bell, A/P and
    /// A/T disconnect, caution chime, altitude alert, configuration horn, CDU message), EGPWS basic modes 1-6, forward
    /// looking terrain, stall / low speed, runway awareness (RAAS) and space callouts, plus the GROUND PROXIMITY panel
    /// (BELOW G/S, STEEP APP, GPWS INOP, SYS TEST, GEAR / TERR / RAAS INHIBIT guarded switches).
    /// Everything is metric. Voice output goes through <see cref="SSAAural"/> (priorities 1 = most urgent).
    /// </summary>
    public sealed class SSAGpws
    {
        // Lower numbers have priority at the next complete phrase.
        private const int PStructure = 0, PStall = 1, PPullUp = 2, PTerrain = 3, PTerrainAhead = 4, PMinimums = 5, PCautionTerrain = 6,
            PTooLowTerrain = 7, PCallout = 8, PTooLowGear = 9, PSinkRate = 10, PDontSink = 11, PGlideslope = 12,
            PBank = 13, PSpeed = 14, PRaas = 15, PSpace = 16, PTest = 3;

        private static readonly double[] Callouts = { 1000, 500, 300, 100, 50, 30, 20, 10 };
        private static readonly string[] CalloutClips =
            { "one_thousand", "five_hundred", "three_hundred", "one_hundred", "fifty", "thirty", "twenty", "ten" };
        private static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

        private readonly SSAVesselState _s;
        internal readonly SSAAural Aural;
        private Vessel V => _s.Vessel;

        // ---- persisted panel / settings state ----
        private bool _loaded;
        internal int AuralVol = 4;                 // 1..5 (EFB SETTINGS)
        internal bool ApPeCallouts;                // EFB SETTINGS, default off
        internal bool Steep;
        /// <summary>Guarded INHIBIT switches 0 GEAR, 1 TERR, 2 RAAS: guard open / switch in INHIBIT.</summary>
        internal readonly bool[] GuardOpen = new bool[3], Inhibit = new bool[3];
        internal static readonly string[] SwitchIds = { "Sw_GpwsGear", "Sw_GpwsTerr", "Sw_GpwsRaas" };

        // ---- runtime ----
        private double _testUntil = -1;
        private bool _belowGsAlert, _belowGsCancelled;
        private readonly bool[] _calloutArmed = new bool[8];
        private readonly SSAApproachAlerts _approach = new SSAApproachAlerts();
        private bool _bankAlert;
        private int _structureSerial;
        private bool _takeoff;                      // mode 3 window after lift-off / go-around
        private double _takeoffPeakAlt;
        private bool _wasAirborne;
        private double _landedAt = -10;
        private double _raPrev = -1, _closure, _mode2Since = -1, _iasPrev = -1, _iasTrend;
        private float _fltaNext;
        private int _flta;                          // 0 none, 1 caution, 2 warning
        private enum Ridge { Unknown, Clear, Conflict }
        private Ridge _ridge;
        private float _ridgeNext;
        // tones
        private bool _cmdPrev, _atArmPrev, _apWail;
        private double _apWailSince;
        private int _cautionSeen = -1;
        private double _altTargetPrev = double.NaN;
        private int _altState;                      // 0 far (armed), 1 approaching chimed, 2 captured
        private string _scratchPrev = "";
        // space
        private double _tigPrev = double.NaN, _tigCache = double.NaN;
        private float _tigNext;
        private bool _tig30Done, _cutoffArmed;
        private readonly bool[] _countDone = new bool[6];
        private double _altPrev = double.NaN;
        private bool _apArmed = true, _peArmed = true;
        // RAAS
        private int _raasRunway = -1, _raasApproaching = -1, _raasDir = -1;
        private readonly bool[] _remainingDone = new bool[3];
        private bool _longLandingDone, _stabDone;
        private double _stabAt = -1;
        private int _stabRepeat;

        internal SSAGpws(SSAVesselState s)
        {
            _s = s;
            Aural = new SSAAural(s.Vessel);
            for (int i = 0; i < _calloutArmed.Length; i++) _calloutArmed[i] = true;
        }

        // ================================================================================================ persistence
        private SSAOverheadVesselModule Module()
        {
            if (V == null) return null;
            foreach (var vm in V.vesselModules)
                if (vm is SSAOverheadVesselModule m) return m;
            return null;
        }

        private void Load()
        {
            if (_loaded) return;
            _loaded = true;
            var m = Module();
            if (m == null || string.IsNullOrEmpty(m.auralState)) return;
            foreach (string kv in m.auralState.Split(';'))
            {
                string[] p = kv.Split('=');
                if (p.Length != 2) continue;
                int n; int.TryParse(p[1], out n);
                switch (p[0])
                {
                    case "mix0": case "mix1": case "mix2": Aural.Channels[p[0][3]-'0']=Math.Max(1,Math.Min(n,5)); break;
                    case "vol": AuralVol = Math.Max(1, Math.Min(5, n)); break;
                    case "appe": ApPeCallouts = n != 0; break;
                    case "steep": Steep = n != 0; break;
                    case "inh": for (int i = 0; i < 3; i++) { Inhibit[i] = (n & (1 << i)) != 0; GuardOpen[i] = Inhibit[i]; } break;
                }
            }
        }

        private void Save()
        {
            var m = Module();
            if (m == null) return;
            int inh = (Inhibit[0] ? 1 : 0) | (Inhibit[1] ? 2 : 0) | (Inhibit[2] ? 4 : 0);
            m.auralState = $"vol={AuralVol};mix0={Aural.Channels[0]};mix1={Aural.Channels[1]};mix2={Aural.Channels[2]};appe={(ApPeCallouts ? 1 : 0)};steep={(Steep ? 1 : 0)};inh={inh}";
        }

        // ================================================================================================ panel
        internal bool Powered => _s.Ovh != null && _s.Ovh.PoweredBus;
        internal bool TestActive => Planetarium.GetUniversalTime() < _testUntil;
        internal bool Inop => Powered && SSAAural.LibraryCount == 0;

        /// <summary>Lamp state for the GPWS panel: BelowGs, Steep, Inop.</summary>
        internal bool Lamp(string id)
        {
            Load();
            if (!Powered) return false;
            if (TestActive || _s.LampTestActive) return true;
            switch (id)
            {
                case "BelowGs": return _belowGsAlert && !_belowGsCancelled;
                case "Steep": return Steep;
                case "Inop": return Inop;
            }
            return false;
        }

        internal bool GearInhibit { get { Load(); return Inhibit[0]; } }
        internal bool TerrInhibit { get { Load(); return Inhibit[1]; } }
        internal bool RaasInhibit { get { Load(); return Inhibit[2]; } }

        /// <summary>Panel press (from SSAOverhead.Press). Guarded switch cycle: guard closed+NORM -> guard open+NORM ->
        /// guard open+INHIBIT -> guard closed+NORM.</summary>
        internal bool Press(string id)
        {
            Load();
            int g = Array.IndexOf(SwitchIds, id);
            if (g >= 0)
            {
                if (!GuardOpen[g]) GuardOpen[g] = true;
                else if (!Inhibit[g]) Inhibit[g] = true;
                else { Inhibit[g] = false; GuardOpen[g] = false; }
                Save();
                return true;
            }
            switch (id)
            {
                case "Btn_GpwsBelowGs": if (_belowGsAlert) _belowGsCancelled = true; return true;
                case "Btn_GpwsSteep": Steep = !Steep; Save(); return true;
                case "Btn_GpwsTest":
                    if (V != null && V.LandedOrSplashed && Powered && !TestActive && !_s.AirframeBreakup)
                    {
                        _testUntil = Planetarium.GetUniversalTime() + 6.0;
                        Aural.Say("systest", PTest, "glideslope", "pull_up", "terrain", "terrain", "pull_up",
                            "too_low", "gear", "sink_rate", "bank_angle");
                    }
                    return true;
            }
            return false;
        }

        internal int Mix(int i,int delta)
        {
            Load();
            if(delta!=0){Aural.Channels[i]=Math.Max(1,Math.Min(Aural.Channels[i]+delta,5));Aural.ApplyMix();Save();}
            return Aural.Channels[i];
        }
        internal void SetAuralVol(int delta)
        {
            Load();
            AuralVol = Math.Max(1, Math.Min(5, AuralVol + delta));
            Aural.Volume = AuralVol / 5f;
            Save();
        }
        internal void SetApPe(bool on) { Load(); ApPeCallouts = on; Save(); }

        /// <summary>Second push of an A/P disconnect switch, CMD re-engage or WARNING acknowledge silences the wailer.</summary>
        internal void AckApDisconnect() { if (_apWail) _apWailAck = true; }
        private bool _apWailAck;

        // ================================================================================================ tick
        internal void FixedStep()
        {
            Load();
            Vessel v = V;
            if (v == null) return;
            Aural.Volume = AuralVol / 5f;
            Aural.Enabled = Powered;
            if (Powered && v == FlightGlobals.ActiveVessel)
            {
                Aural.Breakup(_s.AirframeBreakup);
                Tones(v);
                if (!TestActive && !_s.AirframeBreakup)
                {
                    Gpws(v);
                    Space(v);
                    if (!RaasInhibit && !v.Splashed) Raas(v);
                    else
                    {
                        CancelRunway();
                        Aural.Cancel("long_landing");
                        Aural.Cancel("stab");
                    }
                }
                else { ResetApproach(); CancelRunway(); }
            }
            else ResetApproach();
            Aural.FixedTick();
        }

        // ------------------------------------------------------------------------------------------------ tones
        private void Tones(Vessel v)
        {
            var ovh = _s.Ovh;
            double now = Planetarium.GetUniversalTime();
            bool structure = _s.StructureWarning && !ovh.HornCut;
            Aural.Loop("structural_alarm", structure);
            if (structure && _structureSerial != _s.StructureSerial)
            {
                _structureSerial = _s.StructureSerial;
                Aural.Say("structural_failure", PStructure, "structural_failure");
            }
            else if (!structure) Aural.Cancel("structural_failure");
            if (_s.AirframeBreakup) return;
            bool bell = ovh.FireBell;
            Aural.Loop("fire_bell", bell);
            Aural.Loop("master_warning", !structure && !bell && !ovh.HornCut && _s.DisplayCas.UnacknowledgedTone());
            // A/P disconnect wailer: any CMD disengage; at least 2 s, then until acknowledged
            bool cmd = _s.Afds.CmdA;
            if (_cmdPrev && !cmd) { _apWail = true; _apWailAck = false; _apWailSince = now; }
            if (cmd) { if (_apWail) _apWailAck = true; }
            if (_apWail && _apWailAck && now - _apWailSince >= 2.0) _apWail = false;
            _cmdPrev = cmd;
            Aural.Loop("ap_disconnect", _apWail);
            // A/T disconnect
            bool at = _s.Afds.AtArm;
            if (_atArmPrev && !at) Aural.Tone("at_disconnect");
            _atArmPrev = at;
            // new amber CAS
            int cautions = _s.DisplayCas.NewCautions;
            if (_cautionSeen >= 0 && cautions > _cautionSeen) Aural.Tone("caution_chime");
            _cautionSeen = cautions;
            // altitude alert (MCP altitude, atmospheric flight)
            bool airborne = !v.LandedOrSplashed;
            double target = _s.Afds.AltTargetM;
            if (!airborne || _s.Afds.OrbMode || _s.DisplayFlight.Vacuum) _altState = 0;
            else
            {
                double d = Math.Abs(v.altitude - target);
                if (target != _altTargetPrev) _altState = d <= 250 ? (d <= 60 ? 2 : 1) : 0;
                else if (_altState == 0 && d <= 250) { _altState = 1; Aural.Tone("altitude_alert"); }
                else if (_altState == 1 && d <= 60) _altState = 2;
                else if (_altState == 2 && d > 60) { _altState = d > 250 ? 0 : 1; Aural.Tone("altitude_alert"); }
                else if (_altState == 1 && d > 300) _altState = 0;
            }
            _altTargetPrev = target;
            // configuration horn: thrust advanced on the ground with speedbrake out or the parking brake set
            float thr = v.ctrlState != null ? v.ctrlState.mainThrottle : 0f;
            bool config = v.Landed && thr > 0.6f && v.srfSpeed < 60 && (_s.AirbrakesDeployed || v.ActionGroups[KSPActionGroup.Brakes]);
            Aural.Loop("config_horn", config);
            // CDU message
            string sp = _s.Fmc.Scratchpad ?? "";
            if (sp != _scratchPrev && sp == "INVALID ENTRY") Aural.Tone("cdu_chime");
            _scratchPrev = sp;
        }

        // ------------------------------------------------------------------------------------------------ GPWS
        private double _approachSink;
        private bool _trackingDeck;
        private void Gpws(Vessel v)
        {
            _trackingDeck = false;
            _approachSink = -v.verticalSpeed;
            double now = Planetarium.GetUniversalTime();
            double dt = TimeWarp.fixedDeltaTime;
            bool airborne = !v.LandedOrSplashed;
            CelestialBody body = v.mainBody;
            bool atmosphere = body != null && body.atmosphere && v.altitude < body.atmosphereDepth && !_s.DisplayFlight.Vacuum;
            double ra = _s.RadarAltM, vs = v.verticalSpeed, ias = _s.IasMs;
            bool raValid = body != null && body.pqsController != null && v.radarAltitude >= 0;
            var gear = _s.Ovh.DisplayGear;
            bool hasGear = gear.Present != 0, gearDown = hasGear && gear.Down == gear.Present;
            float thr = v.ctrlState != null ? v.ctrlState.mainThrottle : 0f;

            // lift-off / touchdown bookkeeping (mode 3 window, RETARD after touchdown)
            if (airborne && !_wasAirborne) { _takeoff = true; _takeoffPeakAlt = v.altitude; }
            bool rolling = _approach.Rollout;
            if (_approach.UpdateRunway(airborne, v.Landed, raValid ? ra : -1, v.srfSpeed,
                thr < 0.1f || v.ActionGroups[KSPActionGroup.Brakes])) _landedAt = now;
            if (!rolling && _approach.Rollout) Array.Clear(_remainingDone, 0, _remainingDone.Length);
            _wasAirborne = airborne;
            if (_takeoff) { _takeoffPeakAlt = Math.Max(_takeoffPeakAlt, v.altitude); if (ra > 450 || !airborne) _takeoff = false; }

            // smoothed terrain closure rate (mode 2) and airspeed trend
            if (_raPrev >= 0 && dt > 0)
            {
                double c = -(ra - _raPrev) / dt;
                _closure += (c - _closure) * Math.Min(1.0, dt / 1.0);
            }
            _raPrev = ra;
            if (_iasPrev >= 0 && dt > 0) _iasTrend += ((ias - _iasPrev) / dt - _iasTrend) * Math.Min(1.0, dt / 1.5);
            _iasPrev = ias;

            // ---- stall / low speed (atmospheric, any altitude) ----
            if (airborne && _s.StallWarning || _s.Ovh.StallTestActive) Aural.Hold("stall", PStall, 0.2f, "stall", "stall");
            bool subsonic = airborne && !_s.StallWarning && _s.DynPressKpa > 0.5 && _s.Mach < 1.0;
            if (!subsonic) Aural.Cancel("airspeed_low");
            if (_approach.LowSpeed(subsonic && ra > 15, _s.StallFraction, dt))
                Aural.Say("airspeed_low", PSpeed, "airspeed_low");
            if (subsonic && raValid && ra > 30 && ra < 600 && thr < 0.3f && _iasTrend < -0.5 && _s.StallFraction > 0.2 && vs < 0)
                Aural.Hold("speed", PSpeed, 5f, "speed", "speed", "speed");

            if (!airborne || !atmosphere || !raValid) { ResetApproach(); RetardCheck(v, now, thr, ra); return; }

            var rw = _s.Runway;
            SSALandingPath final = default;
            if (rw.GsValid && rw.LocValid && (gearDown || (_s.Afds.OnGlide && rw.AlongTrackKm > 5)))
            {
                var strip = rw.ActiveRunway;
                double track = SSARunwayGuidance.Normalize180(SSAAfdsController.GroundTrack(v) - strip.HeadingDeg);
                final = SSALandingPath.FromIls(rw.AlongTrackKm * 1000, rw.CrossTrackKm * 1000,
                    strip.AirportId == "SSA" ? 60 : 35, track, v.horizontalSrfSpeed, vs,
                    rw.TargetAngle, rw.GsDeviationDots, strip.AltMsl, rw.Profile,
                    rw.Profile==null ? 0 : rw.Profile.Height(rw.AlongTrackKm*1000)-v.altitude+rw.PathError,
                    rw.PathError);
            }
            // Kerbin's radial vertical differs from the surveyed runway normal.
            // Use the deck for near-field advisories only on a tracked final.
            // The independent pull-up envelope still uses the raw descent rate.
            _trackingDeck = gearDown && final.OnSurveyedFinal && rw.DeckSink >= 0;
            if (_trackingDeck)
                _approachSink = rw.DeckSink;
            if (ra >= 15 && ra <= 750 && vs < 0)
            {
                double k = Steep ? 1.6 : 1.0;
                double caution = (7.9 + (ra - 15) * (25.4 - 7.9) / 735.0) * k;
                if (-vs > caution * 1.35) Aural.Hold("m1_pullup", PPullUp, 0.25f, "pull_up");
                else if (_approachSink > caution) Aural.Hold("sink_rate", PSinkRate, 0.4f, "sink_rate");
            }
            // ---- mode 2: excessive terrain closure ----
            CheckRidge(v, rw, ra);
            bool m2 = false;
            if (ra >= 30 && ra <= (gearDown ? 240 : 750))
                m2 = !_takeoff && final.ExcessClosure(ra, v.altitude - ra, _closure, vs, _ridge == Ridge.Clear);
            if (m2)
            {
                if (_mode2Since < 0) _mode2Since = now;
                if (now - _mode2Since < 2.0) Aural.Hold("m2_terrain", PTerrain, 0.2f, "terrain", "terrain");
                else Aural.Hold("m2_pullup", PPullUp, 0.25f, "pull_up");
            }
            else _mode2Since = -1;

            // ---- mode 3: altitude loss after take-off / go-around ----
            if (_takeoff && ra > 10)
            {
                double loss = _takeoffPeakAlt - v.altitude;
                if (loss > Math.Max(9.0, 0.1 * ra)) Aural.Hold("dont_sink", PDontSink, 0.4f, "dont_sink");
            }

            // ---- mode 4: unsafe terrain clearance ----
            if (hasGear && !gearDown && !_takeoff)
            {
                if (ra < 150 && ias < 100 && !GearInhibit) Aural.Hold("too_low_gear", PTooLowGear, 0.6f, "too_low", "gear");
                else if (ra < 300 && ias >= 100 && vs < 0) Aural.Hold("too_low_terrain", PTooLowTerrain, 0.6f, "too_low", "terrain");
            }

            // ---- mode 5: below glideslope ----
            double below = rw.GsValid ? -rw.GsDeviationDots : 0;
            _belowGsAlert = rw.GsValid && gearDown && ra >= 30 && ra <= 300 && below > 1.3;
            if (ra > 300 || !rw.GsValid) _belowGsCancelled = false;
            if (_belowGsAlert && !_belowGsCancelled)
            {
                bool hard = ra < 90 && below > 2.0;
                Aural.Hold("glideslope", PGlideslope, hard ? 0.3f : 1.5f, hard ? 1f : 0.55f, "glideslope");
            }

            // ---- mode 6: altitude callouts, minimums, bank angle ----
            double mins = _s.MinsM[0];
            bool minsBaro = _s.MinsBaro[0], minsSet = minsBaro || mins > 0;
            double minsAlt = minsBaro ? v.altitude : ra;
            if (vs >= 0) { Aural.Cancel("height"); Aural.Cancel("minimums"); }
            for (int i = 0; i < Callouts.Length; i++)
            {
                double h = Callouts[i];
                if (_calloutArmed[i] && vs < -0.5 && ra <= h && _raAbove(h))
                {
                    _calloutArmed[i] = false;
                    bool coincides = minsSet && !minsBaro && Math.Abs(mins - h) < 5;
                    if (!coincides) Aural.Say("callout" + h, PCallout, CalloutClips[i]);
                }
                if (ra > h * 1.1 + 5) _calloutArmed[i] = true;
            }
            // Convert the captain's BARO setting to MSL so a QNH adjustment starts a new sample pair.
            var call = _approach.Minimums(minsBaro ? mins - _s.BaroOffsetM(0) : mins, minsBaro, minsAlt, vs);
            if (call == SSAApproachAlerts.MinimumsCall.Approaching) Aural.Say("app_minimums", PMinimums, "approaching_minimums");
            if (call == SSAApproachAlerts.MinimumsCall.Minimums) Aural.Say("minimums", PMinimums, "minimums");
            _raLast = ra;

            double bank = Math.Abs(BankDeg(v));
            if (bank > 35) _bankAlert = true;
            else if (bank < 30) _bankAlert = false;
            if (_bankAlert) Aural.Hold("bank", PBank, 7f, "bank_angle", "bank_angle");

            RetardCheck(v, now, thr, ra);

            // ---- forward-looking terrain (2 Hz) ----
            if (TerrInhibit) ResetFlta();
            else Flta(v, ra, gearDown, in final);
            if (_flta == 2) Aural.Hold("terrain_ahead", PTerrainAhead, 0.3f, "terrain_ahead", "pull_up");
            else if (_flta == 1) Aural.Hold("caution_terrain", PCautionTerrain, 7f, "caution_terrain", "caution_terrain");
        }

        private double _raLast = -1;
        private bool _raAbove(double h) => _raLast >= 0 && _raLast > h;

        private void ResetApproach()
        {
            _bankAlert = false;
            Aural.Cancel("height");
            Aural.Cancel("minimums");
            Aural.Cancel("airspeed_low");
            Aural.Cancel("long_landing");
            Aural.Cancel("stab");
            _belowGsAlert = _belowGsCancelled = false;
            _approach.ResetMinimums();
            ResetFlta();
            _mode2Since = -1;
            _raLast = -1;
            _raPrev = -1;
            _closure = 0;
            _ridge = Ridge.Unknown;
            _ridgeNext = 0;
        }

        private void ResetFlta()
        {
            if (_flta != 0)
            {
                Aural.Release("terrain_ahead");
                Aural.Release("caution_terrain");
            }
            _flta = 0;
            _fltaNext = 0;
        }

        private void RetardCheck(Vessel v, double now, float thr, double ra)
        {
            bool nearGround = (!v.LandedOrSplashed && ra < 5 && v.verticalSpeed < 0.5) || (v.Landed && now - _landedAt < 4 && v.srfSpeed > 20);
            if (nearGround && thr > 0.05f && _s.Afds.AtMode != AfdsAtMode.ToGa && !_takeoff)
                Aural.Hold("retard", PCallout, 0.6f, "retard");
        }

        private static double BankDeg(Vessel v)
        {
            Transform t = v.ReferenceTransform;
            Vector3d up = (v.CoMD - v.mainBody.position).normalized;
            Vector3d acUp = -t.forward, right = t.right;
            return Math.Atan2(-Vector3d.Dot(right, up), Vector3d.Dot(acUp, up)) * 180.0 / Math.PI;
        }

        // The 09L rise 3.9 km before the GS can exceed the closure threshold
        // even on the beam. Check actual terrain along the velocity vector,
        // including rises smaller than the normal 50 m FLTA relief threshold.
        private void CheckRidge(Vessel v, SSARunwayGuidance rw, double ra)
        {
            if (rw.Profile == null || rw.Profile.Coastal || !rw.GsValid || rw.AlongTrackKm < 2.5 ||
                rw.AlongTrackKm > 7 || rw.ForwardSpeed < 40 || Math.Abs(rw.CrossTrackKm) > 2)
            {
                _ridge = Ridge.Unknown;
                _ridgeNext = 0;
                return;
            }
            double floor = 60 + rw.GroundOffset + 1.8;
            if (ra < floor) { _ridge = Ridge.Conflict; _ridgeNext = 0; return; }
            float now = Time.time;
            if (now < _ridgeNext) return;
            _ridgeNext = now + .25f;
            _ridge = Ridge.Unknown;
            var body = v.mainBody;
            double end = Math.Min(12, (rw.AlongTrackKm*1000-2200)/rw.ForwardSpeed);
            double dt = 50 / v.horizontalSrfSpeed;
            Vector3d origin = v.CoMD, velocity = v.srf_velocity;
            for (double t=dt; t<=end; t+=dt)
            {
                Vector3d point = origin + velocity*t;
                double terrain = body.TerrainAltitude(body.GetLatitude(point),body.GetLongitude(point),true);
                double clearance = body.GetAltitude(point) - Math.Max(0,terrain);
                if (double.IsNaN(clearance) || double.IsInfinity(clearance)) return;
                if (clearance < floor) { _ridge = Ridge.Conflict; return; }
            }
            _ridge = Ridge.Clear;
        }

        /// <summary>Look ahead up to 60 s, ending at the intended touchdown on an established ILS approach.</summary>
        private void Flta(Vessel v, double ra, bool gearDown, in SSALandingPath final)
        {
            if (_ridge == Ridge.Conflict) { _flta = 2; _fltaNext = 0; return; }
            float now = Time.time;
            if (now < _fltaNext) return;
            _fltaNext = now + 0.5f;
            _flta = 0;
            CelestialBody b = v.mainBody;
            if (b.pqsController == null || v.srfSpeed < 40 || ra < 30) return;
            // Keep the existing proximity rule for visual landings without a valid ILS.
            if (gearDown && !_s.Runway.GsValid && NearRunway(v, 5000)) return;
            double groundNow = v.altitude - v.radarAltitude;
            Vector3d p0 = v.CoMD, vel = v.srf_velocity;
            int step = _s.Runway.Profile != null && _s.Runway.DmeKm <= 12 ? 1 : 2;
            for (int t = step; t <= 60; t += step)
            {
                if (final.PastTouchdown(t)) break;
                Vector3d p = p0 + vel * t;
                double lat = b.GetLatitude(p), lon = b.GetLongitude(p), alt = b.GetAltitude(p);
                double terr = Math.Max(0, b.TerrainAltitude(lat, lon, true));
                if (terr < groundNow + 50 || !final.ForwardConflict(t, terr, alt - terr)) continue;
                _flta = t <= 30 ? 2 : 1;
                return;
            }
        }

        // ------------------------------------------------------------------------------------------------ space
        private void Space(Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            // manoeuvre node: BURN IN THIRTY, FIVE..ONE, CUTOFF
            if (Time.time >= _tigNext) { _tigNext = Time.time + 0.25f; _tigCache = _s.Ovh.NextTigUt(now); }
            double tig = _tigCache;
            if (double.IsNaN(tig) || double.IsNaN(_tigPrev) || Math.Abs(tig - _tigPrev) > 60)
            {
                Aural.Cancel("countdown");
                Aural.Cancel("cutoff");
                _cutoffArmed = false;
                _tig30Done = !double.IsNaN(tig) && tig - now < 30;
                for (int i = 0; i < 6; i++) _countDone[i] = !double.IsNaN(tig) && tig - now < i;
            }
            if (!double.IsNaN(tig))
            {
                double to = tig - now;
                if (to <= 0) Aural.Cancel("countdown");
                if (!_tig30Done && to <= 30 && to > 25) { _tig30Done = true; Aural.Say("burn30", PSpace, "burn_in_thirty"); }
                for (int i = 5; i >= 1; i--)
                    if (!_countDone[i] && to <= i && to > i - 1) { _countDone[i] = true; Aural.Say("count" + i, PSpace - 1, Digits[i]); }
                var node = v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0 ? v.patchedConicSolver.maneuverNodes[0] : null;
                if (node != null)
                {
                    double dv = node.GetBurnVector(v.orbit).magnitude;
                    bool thrusting = _s.TotalThrustPct > 1;
                    if (thrusting && dv > 3) _cutoffArmed = true;
                    if (_cutoffArmed && thrusting && dv < 1) { _cutoffArmed = false; Aural.Cancel("countdown"); Aural.Say("cutoff", PSpace - 1, "cutoff"); }
                }
            }
            _tigPrev = tig;
            // entry interface
            CelestialBody b = v.mainBody;
            if (b != null && b.atmosphere && !double.IsNaN(_altPrev) && _altPrev > b.atmosphereDepth && v.altitude <= b.atmosphereDepth && v.verticalSpeed < 0)
                Aural.Say("entry", PSpace, "entry_interface");
            _altPrev = v.altitude;
            // apoapsis / periapsis (optional, EFB SETTINGS)
            if (ApPeCallouts && !v.LandedOrSplashed && _s.DisplayFlight.Vacuum && v.orbit != null && v.orbit.eccentricity < 1)
            {
                double ap = v.orbit.timeToAp, pe = v.orbit.timeToPe;
                if (_apArmed && ap < 10 && ap > 0) { _apArmed = false; Aural.Say("apoapsis", PSpace, "apoapsis"); }
                if (ap > 20) _apArmed = true;
                if (_peArmed && pe < 10 && pe > 0) { _peArmed = false; Aural.Say("periapsis", PSpace, "periapsis"); }
                if (pe > 20) _peArmed = true;
            }
        }

        // ------------------------------------------------------------------------------------------------ RAAS
        /// <summary>Physical runway i (pairs of opposite directions in the guidance database): start/end threshold
        /// (the localizer antennas sit at the far ends) and half width.</summary>
        private struct Strip { internal int A, B; internal double HalfWidth; }
        private static Strip[] _strips;

        private static Strip[] Strips()
        {
            if (_strips != null) return _strips;
            var list = new System.Collections.Generic.List<Strip>();
            var r = SSARunwayGuidance.Runways;
            for (int i = 0; i < r.Length; i++)
                for (int j = i + 1; j < r.Length; j++)
                    if (r[i].BodyName == r[j].BodyName &&
                        Math.Abs(SSARunwayGuidance.Normalize180(r[i].HeadingDeg - r[j].HeadingDeg)) > 170 &&
                        r[i].ShortId.Substring(0, 2) == r[j].ShortId.Substring(0, 2))
                        list.Add(new Strip { A = i, B = j, HalfWidth = r[i].ShortId.StartsWith("SS") ? 60 : 35 });
            return _strips = list.ToArray();
        }

        /// <summary>Along / cross track (m) of the vessel for direction d of strip s (d 0 = runway A, 1 = B); SSA uses the load-bearing
        /// pavement boundaries. Other airports fall back to the localizer pair.</summary>
        private static void Track(Vessel v, Strip s, int d, out double along, out double cross, out double length, out double heading)
        {
            var r = SSARunwayGuidance.Runways;
            RunwaySpec me = r[d == 0 ? s.A : s.B], other = r[d == 0 ? s.B : s.A];
            CelestialBody b = v.mainBody;
            var path = b.bodyName=="Kerbin" ? SSAGlidePath.For(me.ShortId,3,b.Radius) : null;
            if(path!=null)
            {
                path.Project(v.latitude,v.longitude,v.altitude,out _,out double station,out _,out cross);
                along=station-SSAField.First(me.ShortId);
                length=SSAField.Last(me.ShortId)-SSAField.First(me.ShortId);
                heading=me.HeadingDeg;
                return;
            }
            Vector3d start = b.GetWorldSurfacePosition(other.LocLat, other.LocLon, me.AltMsl);
            Vector3d end = b.GetWorldSurfacePosition(me.LocLat, me.LocLon, me.AltMsl);
            Vector3d axis = end - start;
            length = axis.magnitude;
            axis /= Math.Max(1, length);
            Vector3d up = (start - b.position).normalized;
            Vector3d rel = v.CoMD - start;
            along = Vector3d.Dot(rel, axis);
            cross = Vector3d.Dot(rel, Vector3d.Cross(up, axis));
            heading = me.HeadingDeg;
        }

        private bool NearRunway(Vessel v, double metres)
        {
            foreach (var s in Strips())
            {
                if (SSARunwayGuidance.Runways[s.A].BodyName != v.mainBody.bodyName) continue;
                Track(v, s, 0, out double along, out double cross, out double len, out double hdg);
                if (along > -metres && along < len + metres && Math.Abs(cross) < metres) return true;
            }
            return false;
        }

        private static string[] RunwayWords(RunwaySpec r, string prefix)
        {
            var words = new System.Collections.Generic.List<string> { prefix };
            Match m = Regex.Match(r.ShortId, @"(\d)(\d)([LRC]?)$");
            if (!m.Success) return words.ToArray();
            words.Add(Digits[m.Groups[1].Value[0] - '0']);
            words.Add(Digits[m.Groups[2].Value[0] - '0']);
            string side = m.Groups[3].Value;
            if (side == "L") words.Add("left"); else if (side == "R") words.Add("right"); else if (side == "C") words.Add("center");
            return words.ToArray();
        }

        private void CancelRunway()
        {
            Aural.Cancel("runway");
            Aural.Cancel("raas_short");
            Aural.Cancel("remaining");
        }

        private void Raas(Vessel v)
        {
            Strip[] strips = Strips();
            double hdg = v.horizontalSrfSpeed > .25 ? SSARunwayGuidance.Normalize360(Math.Atan2(
                Vector3d.Dot(v.srf_velocity, v.east), Vector3d.Dot(v.srf_velocity, v.north)) * 180 / Math.PI)
                : SSARunwayGuidance.Normalize360(v.ReferenceTransform != null ? HeadingOf(v) : 0);
            int onStrip = -1, onDir = -1;
            double onAlong = 0, onLen = 0;
            int nearStrip = -1, nearDir = -1;
            for (int k = 0; k < strips.Length; k++)
            {
                var s = strips[k];
                if (SSARunwayGuidance.Runways[s.A].BodyName != v.mainBody.bodyName) continue;
                for (int d = 0; d < 2; d++)
                {
                    Track(v, s, d, out double along, out double cross, out double len, out double rh);
                    if (along < -100 || along > len + 100) continue;
                    if (Math.Abs(cross) < s.HalfWidth && along >= 0 && along <= len)
                    {
                        if (onStrip < 0 || Math.Abs(SSARunwayGuidance.Normalize180(hdg - rh)) < 90)
                        { onStrip = k; onDir = d; onAlong = along; onLen = len; }
                    }
                    else if (along >= 0 && along <= len &&
                        (SSAField.Known(SSARunwayGuidance.Runways[s.A].ShortId)
                        ? SSAField.Approaching(cross,-Math.Sign(cross)*v.horizontalSrfSpeed*Math.Sin((hdg-rh)*Math.PI/180),v.horizontalSrfSpeed)
                        : Math.Abs(cross) < s.HalfWidth + 30))
                    {
                        if (nearStrip < 0 || along < len / 2) { nearStrip = k; nearDir = along < len / 2 ? d : 1 - d; }
                    }
                }
            }
            RunwaySpec Spec(int k, int d) => SSARunwayGuidance.Runways[d == 0 ? strips[k].A : strips[k].B];

            if (v.Landed)
            {
                // APPROACHING RUNWAY xx (taxiing towards it)
                if (onStrip < 0 && nearStrip >= 0 && v.srfSpeed < 20 && _raasApproaching != nearStrip)
                {
                    _raasApproaching = nearStrip;
                    Aural.Say("raas_app", PRaas, RunwayWords(Spec(nearStrip, nearDir), "approaching_runway"));
                }
                if (nearStrip < 0 && onStrip < 0 && _raasApproaching>=0)
                {
                    Track(v,strips[_raasApproaching],0,out double a0,out double c0,out double l0,out _);
                    if(Math.Abs(c0)>175 || a0<0 || a0>l0) _raasApproaching=-1;
                }
                // ON RUNWAY xx (+ SHORT RUNWAY)
                if(onStrip>=0) _raasApproaching=-1;
                if (onStrip >= 0 && _raasRunway != onStrip)
                {
                    Track(v, strips[onStrip], onDir, out double a, out double c, out double len, out double rh);
                    bool aligned = Math.Abs(SSARunwayGuidance.Normalize180(HeadingOf(v) - rh)) < 20;
                    if (aligned && v.srfSpeed < 30)
                    {
                        _raasRunway = onStrip;
                        _raasDir = onDir;
                        Aural.Say("raas_on", PRaas, RunwayWords(Spec(onStrip, onDir), "on_runway"));
                        if (len - a < 1500) Aural.Say("raas_short", PRaas, "caution_short_runway");
                    }
                }
                if (onStrip < 0)
                {
                    _raasRunway = -1;
                    if (nearStrip < 0) Aural.Cancel("runway");
                    Aural.Cancel("raas_short");
                }
                // distance remaining during a landing / rejected take-off roll
                if (_approach.Rollout && onStrip >= 0 && v.srfSpeed > 20 && onAlong > onLen / 2)
                {
                    double rem = onLen - onAlong;
                    double[] marks = { 2000, 1000, 500 };
                    string[] words = { "two_thousand", "one_thousand", "five_hundred" };
                    for (int i = 0; i < 3; i++)
                        if (!_remainingDone[i] && rem <= marks[i] && rem > marks[i] - 150)
                        { _remainingDone[i] = true; Aural.Say("rem" + marks[i], PRaas, words[i], "remaining"); }
                }
                else Aural.Cancel("remaining");
                _longLandingDone = false;
                _stabDone = false;
                return;
            }
            CancelRunway();
            _raasRunway = -1;
            _raasApproaching = -1;
            double ra = _s.RadarAltM;
            // LONG LANDING: still airborne low over the runway beyond its first third
            if (_approach.AboveRunwayWindow && !_longLandingDone && onStrip >= 0 && v.radarAltitude >= 0 &&
                ra < 30 && v.verticalSpeed < 0.5 && onAlong > (Spec(onStrip,onDir).ShortId=="SS09L" ? onLen-SSAField.Last("SS09L")*2/3 : onLen / 3))
            {
                Track(v, strips[onStrip], onDir, out double a, out double c, out double len, out double rh);
                if (Math.Abs(SSARunwayGuidance.Normalize180(hdg - rh)) < 20)
                { _longLandingDone = true; Aural.Say("long_landing", PRaas, "long_landing"); }
            }
            if (ra > 300) { _longLandingDone = false; _stabDone = false; _stabRepeat = 0; }
            // stabilised approach check at 150 m on an ILS approach
            var rw = _s.Runway;
            double now = Planetarium.GetUniversalTime();
            if (rw.GsValid && v.verticalSpeed < 0 && (!_stabDone && ra <= 150 && ra > 120 || _stabDone && _stabRepeat == 1 && now - _stabAt > 10 && ra > 30))
            {
                string word = rw.GsDots * 2 > 1 ? "too_high"
                    : _s.Afds.AtArm && _s.Afds.AtMode == AfdsAtMode.Speed && !_s.Afds.SpeedIsMach && _s.IasMs > _s.Afds.SpeedCommand + 10 ? "too_fast"
                    : _approachSink > (8 + (_trackingDeck ? .5 : 0)) * (Steep ? 1.6 : 1) ? "unstable" : null;
                if (!_stabDone) { _stabDone = true; _stabAt = now; _stabRepeat = word != null ? 1 : 0; }
                else _stabRepeat = 2;
                if (word != null) Aural.Say("stab", PRaas, word);
            }
        }

        private static double HeadingOf(Vessel v)
        {
            Vector3d fwd = v.ReferenceTransform.up;
            return SSARunwayGuidance.Normalize360(Math.Atan2(Vector3d.Dot(fwd, v.east), Vector3d.Dot(fwd, v.north)) * 180 / Math.PI);
        }

        internal string DebugLine()
        {
            var sb = new StringBuilder();
            sb.Append("vol=").Append(AuralVol).Append(" steep=").Append(Steep).Append(" inh=")
              .Append(Inhibit[0] ? "G" : "-").Append(Inhibit[1] ? "T" : "-").Append(Inhibit[2] ? "R" : "-")
              .Append(" playing=").Append(Aural.Playing ?? "-").Append(" lib=").Append(SSAAural.LibraryCount);
            return sb.ToString();
        }
    }
}
