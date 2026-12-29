using System;
using UnityEngine;

namespace SSAAvionics
{
    public class SSAPfdDisplay : SSADisplayModule
    {
        private readonly SSAPfdRenderer _renderer = new SSAPfdRenderer();
        private readonly SSAPfdMarker[] _markers = new SSAPfdMarker[8];
        private readonly Vector2[] _runway = new Vector2[4], _centerline = new Vector2[40], _ticks = new Vector2[2];
        private Vector3d _up, _forward, _right, _origin;
        private ManeuverNode _previousNode;
        private float _initialDeltaV;

        public bool RenderPfd(RenderTexture screen, float aspect) => RenderPage(screen);

        internal override void Draw(SSAGlCanvas canvas)
        {
            SSAPfdModel model = Read();
            _renderer.Draw(canvas, in model);
            HeadingReference = model.Heading;
        }

        /// <summary>Shared flight data (also read by the HUD, which overrides <see cref="Angles"/> with its own frame).</summary>
        private protected SSAPfdModel Read(Vector3d? viewpoint = null, Vector3d? viewAxis = null)
        {
            var state = State;
            Vessel v = state.Vessel;
            var body = v.mainBody;
            var phase = state.DisplayFlight;
            var afds = state.Afds;
            int side = Side;
            double now = Time.realtimeSinceStartup;
            _origin = viewpoint ?? v.CoMD;
            _up = (_origin - body.position).normalized;
            Vector3d nose = viewAxis ?? v.ReferenceTransform.up;
            _forward = (nose - Vector3d.Dot(nose, _up) * _up).normalized;
            if (_forward.sqrMagnitude < .001) _forward = Vector3d.Cross(v.ReferenceTransform.right, _up).normalized;
            _right = Vector3d.Cross(_up, _forward).normalized;

            var reference = SSAFlightDisplayState.Reference(v);
            var aux = phase.Aux(state, side, out bool manual);
            double altitudeOffset = state.BaroOffsetM(side);
            bool orbitValid = v.orbit != null && !v.Landed && !v.Splashed;
            var m = new SSAPfdModel
            {
                At = afds.AtMode == AfdsAtMode.Speed || afds.AtMode == AfdsAtMode.Off ? null : afds.GetFmaAtLabel(),
                FmaSpeed = afds.AtMode == AfdsAtMode.Speed ? (float?)afds.SpeedCommand : null,
                FmaMach = afds.SpeedIsMach,
                FmcSpeed = afds.FmcSpeed,
                SlowForTurn = afds.Vnav.SlowForTurn,
                TurnIsGs = afds.Vnav.TurnIas <= 0,
                TurnTarget = afds.Vnav.TurnLimitActive && !phase.Vacuum && !afds.OrbMode && !afds.OnGlide ?
                    (float)(afds.Vnav.TurnIas > 0 ? afds.Vnav.TurnIas : afds.Vnav.TurnGs) : 0,
                HidePitchBar = !afds.PitchSelected, HideRollBar = !afds.RollSelected,
                FmaBoxes = phase.FmaBoxes(now), Phase = phase.Phase, Reference = reference,
                Pitch = (float)SSAAfdsController.GetVesselPitch(v), Roll = (float)SSAAfdsController.GetVesselRoll(v),
                Slip = Mathf.Clamp((float)state.SideslipDeg * 2, -24, 24),
                FdPitch = Mathf.Clamp((float)-afds.FdPitchErrDeg * 7, -95, 95),
                FdRoll = Mathf.Clamp((float)afds.FdBankErrDeg * 4, -105, 105),
                Fpv = reference == SSAReference.Surface ? Angles(v.srf_velocity.sqrMagnitude > 1 ? v.srf_velocity : nose) : (Vector2?)null,
                AccelerationCaret = Mathf.Clamp(phase.Acceleration, -4, 4),
                Speed = phase.Speed(state), SpeedTape = phase.Tape, BoxSpeed = phase.BoxSpeed(now),
                SpeedTrend = phase.SpeedTrend, Vacuum = phase.Vacuum,
                Mach = (float)state.Mach, GroundSpeed = (float)v.horizontalSrfSpeed,
                DynamicPressure = (float)state.DynPressKpa, OtherSpeed = (float)(phase.Tape == SSASpeedTape.Orbit ? v.srfSpeed : v.obt_speed),
                Altitude = (float)(v.altitude + altitudeOffset), Qnh = (float)state.PfdBaroHpa[side],
                Kilometres = phase.Kilometres, BoxAltitude = phase.BoxAltitude(now),
                AltitudeTarget = !afds.OrbMode && !phase.Vacuum ? (float?)afds.AltTargetM : null,
                VerticalSpeed = (float)v.verticalSpeed,
                Heading = (float)SSAAfdsController.GetVesselHeading(v), SelectedHeading = this.SelectedHeading,
                Aux = aux, AuxManual = manual, VesselName = v.vesselName, Met = v.missionTime,
                Link = v.Connection == null ? null : v.Connection.IsConnected ? "LINKED" : "NO LINK",
                Flaps = state.Ovh.DisplayFlaps, Gear = state.Ovh.DisplayGear, Speedbrake = state.Ovh.DisplaySpeedbrake,
                Autobrake = state.Autobrake.Available ? state.Autobrake.Disarmed ? "DISARM" : BrakeLabels[state.Autobrake.Position] : null,
                Markers = _markers, Runway = _runway, Centerline = _centerline, CenterTicks = _ticks
            };
            phase.ReadFma(state, ref m);
            if (m.EntryActive || m.CoupledAttitude)
            {
                m.AltitudeTarget = null;
                m.TurnTarget = 0;
            }
            m.Track = v.horizontalSrfSpeed > 3 ? Mathf.Repeat(m.Heading + Angles(v.srf_velocity).x, 360) : m.Heading;
            if (phase.Tape == SSASpeedTape.Ias && !m.EntryActive && (!m.CoupledAttitude || afds.AutoThrust))
            {
                m.SpeedTarget = (float)afds.SpeedCommand;
                m.SpeedTargetMach = afds.SpeedIsMach;
                if (!afds.SpeedIsMach) m.SpeedBug = m.SpeedTarget;
                else if (state.Mach > .01) m.SpeedBug = (float)(afds.MachTarget * state.IasMs / state.Mach);
            }
            if (orbitValid)
            {
                if (v.orbit.ApA > 0 && v.orbit.eccentricity < 1) m.ApKm = (float)(v.orbit.ApA / 1000);
                m.PeKm = (float)(v.orbit.PeA / 1000);
                if (m.ApKm.HasValue && v.orbit.timeToAp >= 0) m.TimeToAp = v.orbit.timeToAp;
            }
            if (body.pqsController != null && v.radarAltitude >= 0 && v.radarAltitude < 760) m.RadioAltitude = (float)v.radarAltitude;
            if (!phase.Kilometres && body.pqsController != null) m.Ground = (float)(v.altitude - state.RadarAltM + altitudeOffset);
            if (!phase.Kilometres && body.atmosphere)
            {
                m.Minimums = (float)state.MinsM[side];
                m.BaroMinimums = state.MinsBaro[side];
            }
            RunwayData(ref m, state, altitudeOffset);
            Navball(ref m, v);
            return m;
        }

        private static readonly string[] BrakeLabels = { "RTO", "OFF", "1", "2", "3", "MAX" };

        /// <summary>Direction -> (azimuth, elevation) deg in the local horizon frame of the nose (PFD ADI).</summary>
        protected virtual Vector2 Angles(Vector3d direction)
        {
            double f = Vector3d.Dot(direction, _forward), r = Vector3d.Dot(direction, _right), up = Vector3d.Dot(direction, _up);
            return new Vector2((float)(Math.Atan2(r, f) * Mathf.Rad2Deg),
                (float)(Math.Atan2(up, Math.Sqrt(f * f + r * r)) * Mathf.Rad2Deg));
        }

        private void AddMarker(ref SSAPfdModel m, SSAMarkerKind kind, Vector3d direction)
        {
            if (direction.sqrMagnitude > .01)
                _markers[m.MarkerCount++] = new SSAPfdMarker { Kind = kind, Direction = Angles(direction) };
        }

        private void Navball(ref SSAPfdModel m, Vessel vessel)
        {
            var target = vessel.targetObject;
            Vector3d orbitVelocity = vessel.obt_velocity;
            Vector3d nodeVector = Vector3d.zero;
            if (SSAFlightDisplayState.HasNode(vessel))
            {
                ManeuverNode node = vessel.patchedConicSolver.maneuverNodes[0];
                m.HasNode = true;
                nodeVector = node.GetBurnVector(node.patch ?? vessel.orbit);
                m.NodeDeltaV = (float)nodeVector.magnitude;
                if (node != _previousNode)
                {
                    _initialDeltaV = m.NodeDeltaV;
                    _previousNode = node;
                }
                _initialDeltaV = Mathf.Max(_initialDeltaV, m.NodeDeltaV);
                m.NodeFraction = _initialDeltaV > 0 ? m.NodeDeltaV / _initialDeltaV : 0;
                m.BurnSeconds = State.DisplayEngines.EstimateBurn(m.NodeDeltaV);
                m.Ignition = Planetarium.GetUniversalTime() - node.UT + (double.IsNaN(m.BurnSeconds) ? 0 : m.BurnSeconds / 2);
                if (node.nextPatch != null)
                {
                    m.HasPostBurnOrbit = true;
                    m.NodeApKm = node.nextPatch.eccentricity < 1 ? (float)(node.nextPatch.ApA / 1000) : float.NaN;
                    m.NodePeKm = (float)(node.nextPatch.PeA / 1000);
                }
                if (m.SpeedTape == SSASpeedTape.Orbit && m.NodeDeltaV > 0)
                    m.SpeedTarget = m.SpeedBug = (float)(orbitVelocity + nodeVector).magnitude;
            }
            else _previousNode = null;

            if (m.Reference != SSAReference.Surface)
            {
                Vector3d velocity = m.Reference == SSAReference.Target && target != null ? orbitVelocity - target.GetObtVelocity() : orbitVelocity;
                AddMarker(ref m, SSAMarkerKind.Prograde, velocity);
                AddMarker(ref m, SSAMarkerKind.Retrograde, -velocity);
                if (m.Reference == SSAReference.Orbit)
                {
                    Vector3d normal = Vector3d.Cross(orbitVelocity, _up).normalized;
                    Vector3d radial = Vector3d.Cross(normal, orbitVelocity).normalized;
                    AddMarker(ref m, SSAMarkerKind.Normal, normal);
                    AddMarker(ref m, SSAMarkerKind.AntiNormal, -normal);
                    AddMarker(ref m, SSAMarkerKind.RadialOut, radial);
                    AddMarker(ref m, SSAMarkerKind.RadialIn, -radial);
                }
            }
            AddMarker(ref m, SSAMarkerKind.Node, nodeVector);
            if (target == null || target.GetTransform() == null) return;
            Vector3d direction = (Vector3d)target.GetTransform().position - _origin;
            m.TargetKm = (float)(direction.magnitude / 1000);
            AddMarker(ref m, SSAMarkerKind.Target, direction);
        }

        private void RunwayData(ref SSAPfdModel m, SSAVesselState state, double altitudeOffset)
        {
            var guidance = state.Runway;
            if (!guidance.SignalValid) return;
            Vessel vessel = state.Vessel;
            CelestialBody body = vessel.mainBody;
            var runway = guidance.ActiveRunway;
            m.IlsId = runway.Ident;
            m.RunwayId = runway.ShortId;
            m.Dme = (float)guidance.DmeKm;
            m.Course = (float)runway.HeadingDeg;
            m.Frequency = (float)guidance.ActiveFreqMHz;
            if (guidance.LocValid) m.Loc = (float)guidance.LocDots * 2;
            if (guidance.GsValid) m.Glideslope = (float)guidance.GsDots * 2;

            // Each receiver's localizer sits at the far threshold. The reciprocal's localizer is this end.
            RunwaySpec reciprocal = SSARunwayGuidance.Runways[guidance.ActiveIndex ^ 1];
            Vector3d threshold = body.GetWorldSurfacePosition(reciprocal.LocLat, reciprocal.LocLon, runway.AltMsl);
            Vector3d farEnd = body.GetWorldSurfacePosition(runway.LocLat, runway.LocLon, reciprocal.AltMsl);
            Vector3d runwayUp = (threshold - body.position).normalized;
            Vector3d along = farEnd - threshold;
            along = (along - Vector3d.Dot(along, runwayUp) * runwayUp).normalized;
            Vector3d lateral = Vector3d.Cross(runwayUp, along).normalized * (guidance.ActiveIndex < 2 ? 60 : 34);
            Vector3d relative = threshold - _origin;
            m.ThresholdKm = (float)((relative - Vector3d.Dot(relative, runwayUp) * runwayUp).magnitude / 1000);
            m.Elevation = (float)runway.AltMsl;
            if (m.ThresholdKm > 15 || Vector3d.Dot(relative, _forward) < 100) return;
            m.ShowRunway = true;
            if (!m.Kilometres) m.Ground = (float)(runway.AltMsl + altitudeOffset);
            _runway[0] = Angles(threshold - lateral - _origin);
            _runway[1] = Angles(threshold + lateral - _origin);
            _runway[2] = Angles(farEnd + lateral - _origin);
            _runway[3] = Angles(farEnd - lateral - _origin);
            for (int i = 0; i < _centerline.Length; i++)
            {
                Vector3d point = OnRunwaySurface(body, threshold - along * (60 + i * 90), runway.AltMsl) - _origin;
                if (Vector3d.Dot(point, _forward) < 300) break;
                _centerline[m.CenterlineCount++] = Angles(point);
            }
            for (int i = 1; i <= 2; i++)
            {
                Vector3d point = OnRunwaySurface(body, threshold - along * (i * 1000), runway.AltMsl) - _origin;
                if (Vector3d.Dot(point, _forward) < 300) break;
                _ticks[m.CenterTickCount++] = Angles(point);
            }
        }

        private static Vector3d OnRunwaySurface(CelestialBody body, Vector3d point, double altitude) =>
            body.position + (point - body.position).normalized * (body.Radius + altitude);
    }
}

