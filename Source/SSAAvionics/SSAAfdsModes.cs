using System;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        private string _event = "MANUAL", _notice;
        private double _noticeSeconds;
        internal string Notice => _noticeSeconds > 0 ? _notice : CanResume ? "RESUME" : null;
        internal string LastEvent
        {
            get => _event;
            private set
            {
                _event = value;
                if (value.EndsWith(" LOST", StringComparison.Ordinal) || value.StartsWith("AA ", StringComparison.Ordinal)
                    || value == "CWS ATTITUDE" || value == "LNAV END" || value == "SPD DATA")
                {
                    _notice = value;
                    _noticeSeconds = 7;
                }
                else if (value == "LOC CAPTURE" || value == "GS CAPTURE" || value == "TO/GA") _noticeSeconds = 0;
            }
        }
        internal double HoldAltitudeM { get; private set; }
        internal bool RollSelected => RollMode != AfdsRollMode.Off && RollMode != AfdsRollMode.VorLocArm;
        internal bool PitchSelected => PitchMode == AfdsPitchMode.Vnav ? Vnav.Valid :
            PitchMode != AfdsPitchMode.Off && PitchMode != AfdsPitchMode.GsArm;
        internal bool NeedAa => CwsOn || (CmdA && (RollSelected || PitchSelected));
        internal bool AutoThrust => AtArm && AtMode != AfdsAtMode.Arm && AtMode != AfdsAtMode.Off;
        internal bool FmcSpeed => AtArm && AtMode == AfdsAtMode.Speed && Vnav.ManagedSpeed &&
            !Vnav.SpeedIntervention && Vnav.LimitIas > 0;
        internal bool SpeedIsMach => MachMode && !FmcSpeed;
        internal double SpeedCommand => FmcSpeed ? Vnav.LimitIas : MachMode ? MachTarget : IasTargetMs;
        internal bool OnGlide => PitchMode == AfdsPitchMode.Gs || PitchMode == AfdsPitchMode.Flare;
        internal bool VnavSelected => PitchMode == AfdsPitchMode.Vnav;
        internal string RollArm => LocArmed && RollMode != AfdsRollMode.VorLoc ? "LOC" : null;
        internal string PitchArm => AppArmed && !OnGlide ? "G/S" : VnavSelected && !Vnav.Valid ? "VNAV" : null;
        internal double VerticalTargetM => PitchMode == AfdsPitchMode.AltHld ? HoldAltitudeM :
            VnavSelected && Vnav.Valid ? Vnav.Target : AltTargetM;
        private bool UseVerticalSpeed => PitchMode == AfdsPitchMode.Vs || (VnavSelected && !Vnav.Holding);
        internal double CommandVs => VnavSelected ? Vnav.Vs : PitchMode == AfdsPitchMode.Vs ? _vsCommand : 0;
        internal readonly SSAVnav Vnav = new SSAVnav();
        private double _vsCommand, _rollTime, _pitchTime;
        private bool _cwsCapture;
        internal double CwsBank, CwsPitch;
        private double _bank, _pitch;
        partial void PrepareAxisBridge(ref bool ready);
        partial void BindAxes(object manager, object controller, object thrust, object fbw, Vessel vessel, bool selected);
        partial void ReleaseBindings(Vessel vessel);

        internal bool CanSpeedIntervene => Vnav.ManagedSpeed && AtArm && AtMode == AfdsAtMode.Speed;
        internal bool CanAltitudeIntervene => CmdA && VnavSelected && Vnav.Valid &&
            (Vnav.AltitudeIntervention || (Vnav.Plan.CanSkipAltitude && !Vnav.ResumeRequired));
        internal bool SpeedIntervention => CanSpeedIntervene && Vnav.SpeedIntervention;
        internal bool AltitudeIntervention => VnavSelected && CmdA && Vnav.Valid && Vnav.AltitudeIntervention;

        internal bool PressSpdIntv()
        {
            if (!CanSpeedIntervene || !Vnav.CurrentRoute) return false;
            Vnav.ToggleSpeedIntervention();
            LastEvent = SpeedIntervention ? "SPD INTV" : "FMC SPD RESTORED";
            return true;
        }

        internal bool PressAltIntv()
        {
            if (!CanAltitudeIntervene || !Vnav.CurrentRoute) return false;
            string fix = Vnav.Plan.Fix;
            Vnav.ToggleAltitudeIntervention();
            LastEvent = AltitudeIntervention ? "ALT INTV " + fix : "VNAV ALT RESTORED";
            return true;
        }

        internal bool CanResume => VnavSelected && Vnav.CanResumeAt(AltTargetM);
        internal bool ResumeVnav()
        {
            if (!CanResume) return false;
            Vnav.Resume();
            LastEvent = "VNAV RESUMED";
            return true;
        }

        public void PressVnav()
        {
            if (VnavSelected) { ReleasePitch("VNAV OFF"); return; }
            PitchMode = AfdsPitchMode.Vnav;
            Vnav.Start();
            LastEvent = "VNAV SELECTED";
        }

        internal void ReleasePitch(string reason)
        {
            PitchMode = AfdsPitchMode.Off;
            Landing.Reset();
            if (AtMode == AfdsAtMode.Retard) AtMode = AfdsAtMode.Arm;
            AppArmed = false;
            _pitchTime = 0;
            LastEvent = reason;
        }

        internal void ReleaseRoll(string reason)
        {
            RollMode = AfdsRollMode.Off;
            LocArmed = AppArmed = false;
            _rollTime = 0;
            _turnDirection = 0;
            if (OnGlide) ReleasePitch(reason);
            LastEvent = reason;
        }

        private void ResetPilotTimers()
        {
            _rollTime = _pitchTime = 0;
            _cwsCapture = true;
        }

        private void DropAxes(string reason)
        {
            CmdA = CwsOn = false;
            VsPreset = false;
            Vnav.ClearInterventions();
            ResetPilotTimers();
            LastEvent = reason;
        }

        internal void Relinquish(Vessel v, string reason)
        {
            DropAxes(reason);
            ReleasePitch(reason);
            ReleaseRoll(reason);
            OrbMode = AtArm = false;
            AtMode = AfdsAtMode.Off;
            if (_aaSelected != null) DeactivateAllAa(v);
            ReleaseBindings(v);
        }

        private double GuideFinal(SSARunwayGuidance rwy, double vs, double pitch)
        {
            Landing.Guide(rwy,vs,pitch,PitchMode == AfdsPitchMode.Flare);
            if (Landing.Active && PitchMode != AfdsPitchMode.Flare)
            {
                PitchMode = AfdsPitchMode.Flare;
                LastEvent = "FLARE";
            }
            if (CmdA && AutoThrust && Landing.EarlyIdle && AtMode != AfdsAtMode.Retard)
            {
                AtMode = AfdsAtMode.Retard;
                LastEvent = "RETARD";
            }
            return Landing.Command;
        }

        // Remember which procedure established LOC after LNAV relinquishes roll.
        private RunwaySpec _arrivalLoc;

        private void UpdateApproach(Vessel v, SSARunwayGuidance rwy, SSAFmc fmc = null)
        {
            if (!AppArmed || RollMode != AfdsRollMode.VorLoc) _arrivalLoc = null;
            if (OnGlide && v.Landed)
            {
                // A late capture or a low-energy inhibit may skip RETARD. Never
                // let approach speed hold advance the throttles during rollout.
                if (CmdA && AutoThrust) AtMode = AfdsAtMode.Arm;
                ReleaseRoll("TOUCHDOWN");
                return;
            }
            bool loc = rwy != null && rwy.LocValid && (_arrivalLoc == null || _arrivalLoc == rwy.ActiveRunway);
            if (PitchMode == AfdsPitchMode.Flare && loc && rwy.DmeKm < 2.5 &&
                RollMode == AfdsRollMode.VorLoc && AppArmed) return;
            if (RollMode == AfdsRollMode.VorLoc && !loc)
            {
                ReleaseRoll("LOC LOST");
                return;
            }
            if (OnGlide && (!AppArmed || RollMode != AfdsRollMode.VorLoc || !loc || !rwy.GsValid))
                ReleasePitch("GS LOST");
            if (!loc || !LocArmed || v.Landed || OnGlide) return;
            double track = SSARunwayGuidance.Normalize180(GroundTrack(v) - rwy.ActiveRunway.HeadingDeg);
            bool joining = AppArmed && RollMode == AfdsRollMode.Lnav && fmc != null && fmc.ArrivalActive;
            if (joining || _arrivalLoc != null)
            {
                if (joining && (fmc.ArrivalTurning || fmc.ActiveDestination?.Runway != rwy.ActiveRunway)) return;
                // The 09L arc can be inside both beams. Require a settled rollout
                // and a small change from the current track to the LOC command.
                double locError = rwy.LocErrorDeg;
                bool aligned = Math.Abs(track) <= 5 && Math.Abs(GetVesselRoll(v)) <= 5 &&
                    Math.Abs(locError) <= 1 && Math.Abs(track - 3*locError) <= 5;
                bool intercept = rwy.GsValid && rwy.GsErrorDeg >= -.10 && rwy.GsErrorDeg <= .02;
                if (rwy.AlongTrackKm < 5 && (!aligned || !intercept))
                {
                    _notice = "UNSTABLE  GO AROUND";
                    _noticeSeconds = 2;
                    return;
                }
                if (!aligned) return;
                // Establish LOC first. While below the beam keep the existing
                // vertical mode through the level segment preceding the IAF.
                CaptureBeams(locError, !joining && intercept, rwy.GsErrorDeg, track);
                _arrivalLoc = rwy.ActiveRunway;
                return;
            }
            CaptureBeams(rwy.LocErrorDeg, rwy.GsValid, rwy.GsErrorDeg, track);
        }

        internal void CaptureBeams(double loc, bool glide, double gs, double headingError)
        {
            if (RollMode != AfdsRollMode.VorLoc && Math.Abs(loc) <= 6 && Math.Abs(headingError) < 65)
            {
                RollMode = AfdsRollMode.VorLoc;
                LastEvent = "LOC CAPTURE";
            }
            if (AppArmed && !OnGlide && RollMode == AfdsRollMode.VorLoc && glide &&
                Math.Abs(headingError) < 30 && Math.Abs(loc) <= 2.5 && gs >= -.55 && gs <= .25)
            {
                PitchMode = AfdsPitchMode.Gs;
                LastEvent = "GS CAPTURE";
            }
        }

        private void UpdateVertical(Vessel v, SSAFmc fmc, double q)
        {
            if (VnavSelected)
            {
                bool hadSpeed = Vnav.SpeedIntervention, hadAltitude = Vnav.AltitudeIntervention;
                Vnav.Update(v, fmc, this, q);
                if (Vnav.Lost) ReleasePitch("VNAV DATA LOST");
                else if ((hadSpeed && !Vnav.SpeedIntervention) || (hadAltitude && !Vnav.AltitudeIntervention))
                    LastEvent = "VNAV PLAN UPDATED";
            }
            else Vnav.Advise(v, fmc, this, q);
            if (PitchMode != AfdsPitchMode.Vs) return;
            double delta = AltTargetM - v.altitude;
            _vsCommand = VsTargetMs * delta > 0 ?
                Math.Sign(delta) * Math.Min(Math.Abs(VsTargetMs), Math.Abs(delta) * .22) : 0;
            if (Math.Abs(delta) < 5 && CmdA)
            {
                HoldAltitudeM = AltTargetM;
                PitchMode = AfdsPitchMode.AltHld;
                LastEvent = "ALT CAPTURE";
            }
        }

        private static bool Override(double value, bool key, double dt, ref double timer)
        {
            double level = Math.Abs(value);
            if (level < .05 && !key) { timer = 0; return false; }
            if (key || level >= .20) timer += dt;
            else timer = 0;
            return (!key && level >= .85) || timer >= (key ? .16 : .25);
        }

        internal void PilotInput(double pitch, double roll, bool pitchKey, bool rollKey, double dt)
        {
            if (!CmdA || CwsOn) return;
            if (PitchSelected && Override(pitch, pitchKey, dt, ref _pitchTime)) ReleasePitch("PILOT PITCH");
            if (RollSelected && Override(roll, rollKey, dt, ref _rollTime)) ReleaseRoll("PILOT ROLL");
        }

        private void UpdateCws(Vessel v)
        {
            CwsAttitude(GetVesselPitch(v), -GetVesselRoll(v));
        }

        internal void CwsAttitude(double pitch, double bank)
        {
            _pitch = pitch;
            _bank = bank;
            if (Math.Abs(_pitch) > 75 || Math.Abs(_bank) > 95) { DropAxes("CWS ATTITUDE"); return; }
            if (_cwsCapture)
            {
                CwsPitch = _pitch;
                CwsBank = Math.Abs(_bank) < 5 ? 0 : _bank;
                _cwsCapture = false;
            }
        }

        // Inputs here request rates from StandardFlyByWire. Let AA close the rate loop.
        internal void CwsInput(ref float pitch, ref float roll)
        {
            if (Math.Abs(pitch) > .05) CwsPitch = _pitch;
            else pitch = (float)Math.Max(-.25, Math.Min(.25, (CwsPitch - _pitch) * .025));
            if (Math.Abs(roll) > .05) CwsBank = Math.Abs(_bank) < 5 ? 0 : _bank;
            else roll = (float)Math.Max(-.3, Math.Min(.3, (CwsBank - _bank) * .018));
        }
    }
}
