using System;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// HUD combiner page (S4) as a MAS RPM_MODULE (`renderMethod = RenderHud`, 832 x 608). Reuses the PFD reader for the
    /// shared flight data, but every direction is taken in the COCKPIT part's own frame (the part this IVA belongs to,
    /// not vessel.ReferenceTransform), so controlling from a docking port does not break conformality.
    /// Axis convention = SSAAfdsController.GetVesselPitch/Roll/Heading: nose = T.up, right = T.right, roof = -T.forward.
    /// </summary>
    public sealed class SSAHudDisplay : SSAPfdDisplay
    {
        private readonly SSAHudRenderer _hud = new SSAHudRenderer();
        private readonly SSAHudOptics _optics = new SSAHudOptics();
        private readonly Vector3[] _rays = new Vector3[4];
        private Vector3d _nose, _wing, _roof;
        private float _caStamp = -10;
        private Orbit _caOrbit;
        private ITargetable _caTarget;
        private double _caUt = double.NaN, _caDist;

        public bool RenderHud(RenderTexture screen, float aspect)
        {
            if (internalProp != null) _optics.Bind(internalProp, Side);
            return RenderPage(screen);
        }

        protected override int PageWidth => SSAHudRenderer.PageWidth;
        protected override int PageHeight => SSAHudRenderer.PageHeight;
        protected override Color ClearColor => new Color(0, 0, 0, 0);

        internal override void Draw(SSAGlCanvas canvas)
        {
            var state = State;
            int side = Side;
            // Stowed or unpowered combiner: nothing (MODEL_SCALE also hides the glass quad).
            if (!state.Ovh.HudPower || state.HudStowed[side]) return;
            Transform frame = CockpitFrame();
            _nose = frame.up;
            _wing = frame.right;
            _roof = -frame.forward;
            SSAHudModel m = ReadHud(state, side, frame);
            _hud.Draw(canvas, in m);
        }

        /// <summary>Reference transform of the cockpit part that owns this IVA (= the vessel's when controlling from it).</summary>
        private Transform CockpitFrame()
        {
            Part p = internalProp != null && internalProp.internalModel != null ? internalProp.internalModel.part : part;
            if (p == null) return vessel.ReferenceTransform;
            Transform t = p.GetReferenceTransform();
            return t != null ? t : p.transform;
        }

        /// <summary>World direction -> cockpit-frame azimuthal-equidistant offset from the boresight (deg; x right, y up).</summary>
        protected override Vector2 Angles(Vector3d direction)
        {
            double x = Vector3d.Dot(direction, _wing), y = Vector3d.Dot(direction, _roof), z = Vector3d.Dot(direction, _nose);
            double lateral = Math.Sqrt(x * x + y * y);
            if (lateral < 1e-9) return z >= 0 ? Vector2.zero : new Vector2(0, -180);
            double angle = Math.Atan2(lateral, z) * Mathf.Rad2Deg;
            return new Vector2((float)(x / lateral * angle), (float)(y / lateral * angle));
        }

        private SSAHudModel ReadHud(SSAVesselState state, int side, Transform frame)
        {
            Vessel v = state.Vessel;
            CelestialBody body = v.mainBody;
            var phase = state.DisplayFlight;
            var afds = state.Afds;
            Vector3d eye = _optics.ViewOrigin(internalProp, side, v, out Vector2[] aperture);
            SSAPfdModel pfd = Read(eye, _nose);
            Vector3d up = (eye - body.position).normalized;

            var m = new SSAHudModel { Side = side, Mode = (SSAHudMode)Mathf.Clamp(state.HudModeSide[side], 0, 3) };
            // AUTO: ORB in orbit / transfer, and in ascent / entry once out of the dense air (PFD Vacuum flag, with
            // hysteresis); ATM everywhere else. DCLT keeps the regime AUTO would pick.
            bool autoOrb = pfd.Phase == SSAFlightPhase.Orbit || pfd.Phase == SSAFlightPhase.Transfer ||
                (pfd.Phase == SSAFlightPhase.Ascent || pfd.Phase == SSAFlightPhase.Entry) && phase.Vacuum;
            m.Orbital = m.Mode == SSAHudMode.Orb || (m.Mode != SSAHudMode.Atm && autoOrb);
            m.Aperture = aperture;
            // Use the physical deck even with a steep G/S setting. Keep the far
            // end through threshold overflight and clip individual edges later.
            var receiver = state.Runway;
            if (!m.Orbital && receiver.SignalValid && receiver.DmeKm < 16 && receiver.AlongTrackKm > 0 && !v.Landed)
            {
                var strip = SSAGlidePath.For(receiver.ActiveRunway.ShortId,3,body.Radius);
                if (strip != null && pfd.ThresholdKm <= 15)
                {
                    for (int i=0; i<4; i++)
                    {
                        strip.Corner(i,out double lat,out double lon,out double alt);
                        var ray = body.GetWorldSurfacePosition(lat,lon,alt)-eye;
                        _rays[i] = new Vector3((float)Vector3d.Dot(ray,_wing),(float)Vector3d.Dot(ray,_roof),
                            (float)Vector3d.Dot(ray,_nose));
                    }
                    if (_rays[2].z + _rays[3].z > 0) m.RunwayRays = _rays;
                }
            }
            float since = Time.realtimeSinceStartup - state.HudModeChanged[side];
            m.ModeBox = since < 5 && (int)(since * 2.5f) % 2 == 0;

            // cockpit attitude, same conventions as the PFD (roll < 0 = right bank)
            Vector3d nose = frame.up, right = frame.right, roof = -frame.forward;
            m.Pitch = (float)(90 - Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(up, nose)))) * Mathf.Rad2Deg);
            Vector3d projUp = (up - Vector3d.Dot(up, nose) * nose).normalized;
            m.Roll = (float)(Math.Atan2(Vector3d.Dot(right, projUp), Vector3d.Dot(roof, projUp)) * Mathf.Rad2Deg);
            Vector3d north = (Vector3d)body.transform.up;
            north = (north - Vector3d.Dot(north, up) * up).normalized;
            Vector3d east = Vector3d.Cross(up, north).normalized;
            Vector3d flat = nose - Vector3d.Dot(nose, up) * up;
            if (flat.sqrMagnitude > 1e-8)
                m.Heading = (float)SSARunwayGuidance.Normalize360(Math.Atan2(Vector3d.Dot(flat, east), Vector3d.Dot(flat, north)) * Mathf.Rad2Deg);
            else m.Heading = pfd.Heading;

            if (v.srf_velocity.sqrMagnitude > 1) m.Fpv = Angles(v.srf_velocity);
            m.Acceleration = phase.Acceleration;
            m.SpeedTrend = phase.SpeedTrend;
            m.ShowGuidance = pfd.ShowFd && !(pfd.HideRollBar && pfd.HidePitchBar);
            m.CuePitch = (float)afds.FdPitchErrDeg;
            m.CueBank = (float)afds.FdBankErrDeg;
            m.AoA = pfd.EntryActive ? pfd.EntryAlpha : (float)state.AoADeg;
            m.GForce = (float)state.GForce;
            m.GearDown = pfd.Gear.Present != 0 && pfd.Gear.Present == pfd.Gear.Down;
            if (m.GearDown || state.Runway.SignalValid)
            {
                m.SelectedGs = (float)state.Runway.SelectedGsDeg;
                m.GsReference = state.Runway.GsValid ? (float)state.Runway.TargetAngle : m.SelectedGs;
            }

            m.TargetRelative = pfd.Reference == SSAReference.Target && v.targetObject != null;
            m.SpeedLabel = m.Orbital ? (m.TargetRelative ? "TGT" : pfd.Reference == SSAReference.Surface ? "SRF" : "ORB")
                : pfd.SpeedTape == SSASpeedTape.Ias ? null : pfd.SpeedTape == SSASpeedTape.Surface ? "SRF" : "ORB";
            if (m.Orbital)
            {   // ORB speed box follows the navball reference (SRF / ORB / TGT), like the markers
                if (m.TargetRelative) pfd.Speed = (float)(v.obt_velocity - v.targetObject.GetObtVelocity()).magnitude;
                else pfd.Speed = (float)(pfd.Reference == SSAReference.Surface ? v.srfSpeed : v.obt_speed);
            }

            Orbit o = v.orbit;
            if (o != null && !v.Landed && !v.Splashed)
            {
                m.Inclination = (float)o.inclination;
                if (o.eccentricity < 1 || o.timeToPe > 0) m.TimeToPe = o.timeToPe >= 0 ? o.timeToPe : (double?)null;
                m.PeInAtmosphere = body.atmosphere && o.PeA < body.atmosphereDepth;
            }
            if (pfd.HasNode && pfd.Ignition >= 0 && v.ctrlState.mainThrottle > 0.01f) m.Burning = true;
            Target(ref m, v);
            m.Pfd = pfd;
            return m;
        }

        /// <summary>Target block: closing speed along the line of sight and closest approach (same SOI, sampled at 1 Hz).</summary>
        private void Target(ref SSAHudModel m, Vessel v)
        {
            ITargetable t = v.targetObject;
            if (t == null || t.GetTransform() == null || t is CelestialBody) return;
            Vector3d rel = (Vector3d)t.GetTransform().position - v.CoMD;
            Vector3d dv = v.obt_velocity - t.GetObtVelocity();
            if (rel.sqrMagnitude > 1) m.ClosingSpeed = (float)Vector3d.Dot(dv, rel.normalized);
            Orbit own = v.orbit, other = t.GetOrbit();
            if (own == null || other == null || own.referenceBody != other.referenceBody || v.Landed || v.Splashed) return;
            double now = Planetarium.GetUniversalTime();
            if (Time.realtimeSinceStartup - _caStamp > 1 || own != _caOrbit || t != _caTarget)
            {
                _caStamp = Time.realtimeSinceStartup;
                _caOrbit = own;
                _caTarget = t;
                double span = own.eccentricity < 1 ? own.period : 3600;
                double t1 = own.patchEndTransition != Orbit.PatchTransitionType.FINAL && own.EndUT > now ? Math.Min(now + span, own.EndUT) : now + span;
                _caUt = double.NaN;
                _caDist = double.MaxValue;
                const int n = 180;
                for (int i = 0; i <= n; i++)
                {
                    double ut = now + (t1 - now) * i / n;
                    double d = (own.getRelativePositionAtUT(ut) - other.getRelativePositionAtUT(ut)).magnitude;
                    if (d < _caDist) { _caDist = d; _caUt = ut; }
                }
                // refine around the coarse minimum (golden-section)
                double step = (t1 - now) / n, a = Math.Max(now, _caUt - step), b = Math.Min(t1, _caUt + step);
                for (int k = 0; k < 30; k++)
                {
                    double c1 = b - (b - a) * 0.618, c2 = a + (b - a) * 0.618;
                    double d1 = (own.getRelativePositionAtUT(c1) - other.getRelativePositionAtUT(c1)).magnitude;
                    double d2 = (own.getRelativePositionAtUT(c2) - other.getRelativePositionAtUT(c2)).magnitude;
                    if (d1 < d2) b = c2; else a = c1;
                }
                double best = (a + b) / 2, bd = (own.getRelativePositionAtUT(best) - other.getRelativePositionAtUT(best)).magnitude;
                if (bd < _caDist) { _caDist = bd; _caUt = best; }
            }
            if (double.IsNaN(_caUt)) return;
            m.ClosestKm = (float)(_caDist / 1000);
            m.ClosestIn = Math.Max(0, _caUt - now);
        }
    }
}
