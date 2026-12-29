using System;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed class SSAFlightDisplayState
    {
        private SSAFlightPhase _candidate;
        private double _candidateSince;
        private bool _initialized, _grounded, _rollout;
        private bool _fmaReady;
        private string _thrust, _roll, _pitch;
        private bool _guidance, _coupled;
        private double _lastAoa = double.NaN, _lastBank = double.NaN;
        private string _aoaText, _bankText;
        internal string Owner { get; private set; }
        internal string RollLabel { get; private set; }
        internal string PitchLabel { get; private set; }
        private SSASpeedTape _previousTape;
        private bool _previousKm;
        private double _speedUntil, _altitudeUntil;
        private readonly double[] _fmaUntil = new double[4];
        private readonly int[] _aux = { -1, -1 };
        private float _lastSpeed, _lastIas;
        private double _lastTime;
        internal SSAFlightPhase Phase { get; private set; }
        internal SSASpeedTape Tape { get; private set; }
        internal bool Kilometres { get; private set; }
        internal bool Vacuum { get; private set; }
        internal float SpeedTrend { get; private set; }
        internal float Acceleration { get; private set; }
        internal bool BoxSpeed(double now) => now < _speedUntil;
        internal bool BoxAltitude(double now) => now < _altitudeUntil;

        // GROUND/TAKEOFF: enter takeoff at >=30 m/s and >=55% throttle, retain at >=22 m/s and >=40%.
        // ROLLOUT: touchdown above 12 m/s, retain until below 8 m/s or throttle >=75%.
        // APPROACH: in atmosphere, descent below -1 m/s with ILS captured under 2500 m AGL
        // or gear down under 1500 m. Retain under 3000 m with ILS or under 2200 m with gear, with v/s <+2 m/s.
        // ENTRY: descending below -5 m/s after a space phase, or at >=50% atmosphere depth.
        // Retain until above -2 m/s or below 40% depth. ASCENT: climbing >5 m/s above 25% depth with
        // >=40% throttle or above 55% depth. Retain above 20% depth and v/s >+2 m/s.
        // TRANSFER: beyond the dense air (Vacuum) and the actual patch chain leaves the current SOI (vessel.orbit ends in
        // an ENCOUNTER or ESCAPE transition; a planned manoeuvre node does not count until it is flown). Checked before ORBIT.
        // ORBIT: KSP orbit/escape after leaving dense air, or airborne outside atmosphere with <=+5 m/s.
        // CLIMB: v/s >+3 m/s, retain above +1.5 m/s. CRUISE covers the remaining airborne cases.
        // Airborne phases need 1 s of stable indication. Ground contact and liftoff apply immediately.
        // Dense-air exit: above 55% depth and q <=0.15 kPa. Reenter below 50% depth or at q >=0.30 kPa.
        // ASCENT/ORBIT/TRANSFER/ENTRY use ORB beyond dense air. Otherwise use IAS in atmosphere or SRF in vacuum.
        // AUX auto: ENTRY while holding AoA, then the approach, manoeuvre or flight page.
        // Altitude enters km above 20 km, returns to m below 18 km. Mode/tape changes box for 10 real seconds.
        internal void Update(SSAVesselState state)
        {
            Vessel vessel = state.Vessel;
            if (vessel.mainBody == null) return;
            var body = vessel.mainBody;
            double now = Time.realtimeSinceStartup, vs = vessel.verticalSpeed, agl = state.RadarAltM;
            float throttle = vessel.ctrlState.mainThrottle;
            bool ground = vessel.Landed || vessel.Splashed;
            double fraction = body.atmosphere ? vessel.altitude / Math.Max(1, body.atmosphereDepth) : 1;
            bool atmosphere = body.atmosphere && fraction < 1;
            Vacuum = !atmosphere || (Vacuum ? fraction >= .50 && state.DynPressKpa < .30 : fraction > .55 && state.DynPressKpa <= .15);
            var afds = state.Afds;
            bool captured = state.Runway.LocValid && (afds.RollMode == AfdsRollMode.VorLoc || afds.PitchMode == AfdsPitchMode.Gs);
            SSAGearState gear = state.Ovh.DisplayGear;
            bool gearDown = gear.Present != 0 && gear.Present == gear.Down;
            bool space = Phase == SSAFlightPhase.Ascent || Phase == SSAFlightPhase.Orbit || Phase == SSAFlightPhase.Entry ||
                Phase == SSAFlightPhase.Transfer;
            bool orbit = vessel.situation == Vessel.Situations.ORBITING || vessel.situation == Vessel.Situations.ESCAPING;
            var transition = vessel.orbit != null ? vessel.orbit.patchEndTransition : Orbit.PatchTransitionType.FINAL;
            bool leavesSoi = transition == Orbit.PatchTransitionType.ENCOUNTER || transition == Orbit.PatchTransitionType.ESCAPE;

            SSAFlightPhase next;
            if (ground)
            {
                if (_initialized && !_grounded) _rollout = vessel.srfSpeed > 12;
                if (_rollout && (vessel.srfSpeed < 8 || throttle >= .75f)) _rollout = false;
                bool takeoff = vessel.srfSpeed >= (Phase == SSAFlightPhase.Takeoff ? 22 : 30) &&
                    throttle >= (Phase == SSAFlightPhase.Takeoff ? .4f : .55f);
                next = _rollout ? SSAFlightPhase.Rollout : takeoff ? SSAFlightPhase.Takeoff : SSAFlightPhase.Ground;
            }
            else if (atmosphere && ((captured && agl < 2500 || gearDown && agl < 1500) && vs < -1 ||
                     Phase == SSAFlightPhase.Approach && (captured && agl < 3000 || gearDown && agl < 2200) && vs < 2))
                next = SSAFlightPhase.Approach;
            else if (atmosphere && ((space || fraction >= .50) && vs < -5 ||
                     Phase == SSAFlightPhase.Entry && fraction >= .40 && vs < -2))
                next = SSAFlightPhase.Entry;
            else if (Vacuum && leavesSoi && !ground)
                next = SSAFlightPhase.Transfer;
            else if (orbit && Vacuum || !atmosphere && vs <= 5)
                next = SSAFlightPhase.Orbit;
            else if ((!atmosphere || fraction >= .25 && throttle >= .4f || fraction >= .55) && vs > 5 ||
                     Phase == SSAFlightPhase.Ascent && fraction >= .20 && vs > 2)
                next = SSAFlightPhase.Ascent;
            else next = vs > (Phase == SSAFlightPhase.Climb ? 1.5 : 3) ? SSAFlightPhase.Climb : SSAFlightPhase.Cruise;

            if (next != _candidate) { _candidate = next; _candidateSince = now; }
            if (!_initialized || ground || ground != _grounded || now - _candidateSince >= 1) Phase = next;
            _grounded = ground;

            bool orbitalTape = Vacuum && (Phase == SSAFlightPhase.Ascent || Phase == SSAFlightPhase.Orbit || Phase == SSAFlightPhase.Entry ||
                Phase == SSAFlightPhase.Transfer);
            Tape = orbitalTape ? SSASpeedTape.Orbit : atmosphere ? SSASpeedTape.Ias : SSASpeedTape.Surface;
            Kilometres = Kilometres ? vessel.altitude >= 18000 : vessel.altitude > 20000;
            if (_initialized && _previousTape != Tape) _speedUntil = now + 10;
            if (_initialized && _previousKm != Kilometres) _altitudeUntil = now + 10;
            float speed = Speed(state);
            float srf = (float)vessel.srfSpeed;
            double dt = now - _lastTime;
            if (_initialized && dt > 0 && dt < 1)
            {
                float blend = (float)Math.Min(1, dt * 2);
                SpeedTrend = _previousTape == Tape ? Mathf.Lerp(SpeedTrend, (float)((speed - _lastIas) / dt) * 10, blend) : 0;
                Acceleration = Mathf.Lerp(Acceleration, (float)((srf - _lastSpeed) / dt), blend);
            }
            else SpeedTrend = Acceleration = 0;
            _lastIas = speed;
            _lastSpeed = srf;
            _lastTime = now;
            _previousTape = Tape;
            _previousKm = Kilometres;
            _initialized = true;

            UpdateFma(state, now);
        }

        // One observation per vessel, shared by both PFDs, the HUDs and the EFB.
        // Box a change of control law or authority for ten seconds. Turning a knob
        // inside that law must not restart the clock on every detent.
        private void UpdateFma(SSAVesselState state, double now)
        {
            var e = state.Entry;
            var af = state.Afds;
            string owner = e.Owner;
            bool coupled = owner == "SAS" || owner == "MJ";
            bool guidance = !e.Active && !coupled && !af.CmdA && !af.CwsOn && af.FdOn && !af.OrbMode;
            string thrust = af.AtMode == AfdsAtMode.Speed ?
                af.FmcSpeed ? "FMC SPD" : af.SpeedIsMach ? "MCP M" : "MCP SPD" : af.GetFmaAtLabel();
            string roll, pitch;
            if (e.Active)
            {
                if (_lastAoa != e.TargetAoa)
                {
                    _lastAoa = e.TargetAoa;
                    _aoaText = "AOA " + e.TargetAoa.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                }
                if (_lastBank != e.TargetBank)
                {
                    _lastBank = e.TargetBank;
                    _bankText = e.TargetBank == 0 ? "BANK 0" :
                        (e.TargetBank < 0 ? "BANK L" : "BANK R") + Math.Abs(e.TargetBank).ToString("0");
                }
                roll = e.RollMode == 0 ? "MAN" : e.RollMode == 1 ? "WINGS LVL" : "BANK";
                pitch = "AOA";
                RollLabel = e.RollMode == 2 ? _bankText : roll;
                PitchLabel = _aoaText;
            }
            else if (coupled)
            {
                RollLabel = roll = e.AttitudeMode;
                PitchLabel = pitch = null;
            }
            else
            {
                bool cmd = af.CmdA && !af.OrbMode;
                string hand = cmd ? (e.FbwActive ? "FBW" : "MAN") : null;
                bool rollSelected = af.CwsOn || (cmd || guidance) && af.RollSelected;
                bool pitchSelected = af.CwsOn || (cmd || guidance) && af.PitchSelected;
                roll = rollSelected ? af.GetFmaRollLabel() : hand;
                RollLabel = roll == "VOR LOC" ? "VOR/LOC" : roll;
                PitchLabel = pitch = pitchSelected ? af.GetFmaPitchLabel() : hand;
            }
            if (_fmaReady)
            {
                if (_thrust != thrust) _fmaUntil[0] = now + 10;
                if (_roll != roll || _guidance != guidance || _coupled != coupled) _fmaUntil[1] = now + 10;
                if (_pitch != pitch || _guidance != guidance || _coupled != coupled) _fmaUntil[2] = now + 10;
                if (Owner != owner) _fmaUntil[3] = now + 10;
            }
            _thrust = thrust;
            _roll = roll;
            _pitch = pitch;
            _coupled = coupled;
            _guidance = guidance;
            Owner = owner;
            _fmaReady = true;
        }

        internal void ReadFma(SSAVesselState state, ref SSAPfdModel m)
        {
            var af = state.Afds;
            var e = state.Entry;
            m.Ap = Owner ?? e.Owner;
            m.RollMode = RollLabel;
            m.PitchMode = PitchLabel;
            m.CoupledAttitude = _coupled;
            m.EntryActive = e.Active;
            m.ControlConflict = e.Conflict;
            m.Unexpected = e.Unexpected;
            // Expected handoffs are already identified by the boxed owner. Reserve the
            // adjacent caution field for an inhibited command or a genuine disconnect.
            bool change = e.Notice == "ENTRY ENGAGED" || e.Notice == "ENTRY OFF" ||
                e.Notice == "SAS SELECTED" || e.Notice == "FBW SELECTED" || e.Notice == "MCP SELECTED" ||
                e.Notice == "PILOT CONTROL";
            m.AfNotice = e.Conflict ? "CTL CONFLICT" :
                e.Unexpected ? (string.IsNullOrEmpty(e.Notice) ? "AP DISC" : e.Notice) :
                e.Active && e.Limited ? "CTL LIMIT" : e.Active && e.Inhibited ? "RCS INHIB" :
                !change && !string.IsNullOrEmpty(e.Notice) ? e.Notice :
                e.Active || _coupled ? null : af.ApDisengagedBar ? "AP DISC" : af.Notice;
            if (e.Active)
            {
                m.RollManual = e.RollMode == 0;
                m.EntryAlpha = (float)e.Alpha;
                m.EntryBeta = (float)e.Beta;
                m.EntryBank = (float)e.Bank;
                m.EntryTarget = (float)e.TargetAoa;
                m.EntryLimited = e.Limited;
                m.Inhibited = e.Inhibited;
                m.JetsActive = e.JetsActive;
                m.MonoFraction = (float)e.MonoFraction;
                m.EntryRcs = !e.RcsOn ? "MASTER OFF" : e.RcsMode == 0 ? "OFF" : e.RcsMode == 1 ? "AUTO" : "ON";
            }
            if (e.Active || _coupled) return;
            m.ArmedRoll = af.RollArm;
            m.ArmedPitch = af.PitchArm ?? (af.VsPreset ? "V/S SEL" : null);
            m.RollManual = af.CmdA && !af.RollSelected;
            m.PitchManual = af.CmdA && !af.PitchSelected;
            m.GuidanceOnly = _guidance;
            m.ShowFd = af.FdOn && !af.OrbMode && !af.CwsOn;
        }

        internal float Speed(SSAVesselState s) =>
            (float)(Tape == SSASpeedTape.Orbit ? s.Vessel.obt_speed : Tape == SSASpeedTape.Ias ? s.IasMs : s.Vessel.srfSpeed);

        internal int FmaBoxes(double now)
        {
            int mask = 0;
            for (int i = 0; i < _fmaUntil.Length; i++)
                if (now < _fmaUntil[i]) mask |= 1 << i;
            return mask;
        }

        internal static SSAReference Reference(Vessel vessel)
        {
            var mode = FlightGlobals.speedDisplayMode;
            if (mode == FlightGlobals.SpeedDisplayModes.Target && vessel.targetObject != null) return SSAReference.Target;
            return mode == FlightGlobals.SpeedDisplayModes.Surface ? SSAReference.Surface : SSAReference.Orbit;
        }

        internal static void CycleReference(Vessel vessel)
        {
            SSAReference mode = Reference(vessel);
            FlightGlobals.SetSpeedMode(mode == SSAReference.Surface ? FlightGlobals.SpeedDisplayModes.Orbit :
                mode == SSAReference.Orbit && vessel.targetObject != null ? FlightGlobals.SpeedDisplayModes.Target : FlightGlobals.SpeedDisplayModes.Surface);
        }

        internal static bool HasNode(Vessel v) => v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0;
        internal SSAAuxPage Aux(SSAVesselState state, int side, out bool manual)
        {
            manual = _aux[side] >= 0;
            if (manual) return (SSAAuxPage)_aux[side];
            if (state.Entry.Active) return SSAAuxPage.Entry;
            if ((Phase == SSAFlightPhase.Approach || Phase == SSAFlightPhase.Rollout) && state.Runway.SignalValid) return SSAAuxPage.Approach;
            if ((Phase == SSAFlightPhase.Ascent || Phase == SSAFlightPhase.Orbit || Phase == SSAFlightPhase.Entry ||
                 Phase == SSAFlightPhase.Transfer) && HasNode(state.Vessel))
                return SSAAuxPage.Node;
            return SSAAuxPage.Flight;
        }

        internal void CycleAux(int side)
        {
            _aux[side] = _aux[side] == (int)SSAAuxPage.Node ? -1 : _aux[side] + 1;
        }
    }
}

