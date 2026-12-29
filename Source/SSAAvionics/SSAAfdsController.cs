using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    public enum AfdsAtMode { Off, Arm, N1, Speed, ToGa, Retard }
    public enum AfdsRollMode { Off, HdgSel, Lnav, VorLocArm, VorLoc, ToGa }
    public enum AfdsPitchMode { Off, AltHld, LvlChg, Vs, GsArm, Gs, Flare, ToGa, Vnav }

    /// <summary>
    /// Dual-Domain Boeing 737 NG/MAX Automatic Flight Director System (SSA-AFDS).
    /// - Atmospheric Domain: Drives AtmosphereAutopilot (CruiseController, ProgradeThrustController,
    ///   StandardFlyByWire) via safe reflection — supports HDG SEL, ALT HLD, LVL CHG, V/S, SPEED/A-T,
    ///   VOR LOC, APP (ILS LOC + GS + auto-FLARE + RETARD), TO/GA go-around, CWS, and live magenta F/D bars.
    /// - Orbital Domain: ORB engages stock SAS in vacuum. MechJeb is driven only from the EFB AUTOPILOT app and is
    ///   detected before AFDS issues commands so an external program can take over.
    /// </summary>
    public sealed partial class SSAAfdsController
    {
        // Boeing 737 MCP Window Setpoints
        public double CourseDeg = 90.0;
        public double IasTargetMs = 145.0;
        public double MachTarget = 0.80;
        public bool MachMode;
        public double HdgTargetDeg = 90.0;
        // The MCP has a three digit window. Use the same wrapped selection on all displays.
        internal int SelectedHeading => (int)SSARunwayGuidance.Normalize360(Math.Round(HdgTargetDeg));
        // Mechanical stops are AUTO, 10 through 30 degrees, then OFF.
        public int BankIndex { get; private set; }
        private int _autoBank = 25;
        private bool _fast;
        private int _turnDirection;
        internal double AaCourseDeg { get; private set; }
        private bool _directorUnavailable = false;
        public int BankLimitDeg => BankIndex == 0 ? _autoBank : BankIndex == 6 ? 0 : 5 + BankIndex * 5;
        internal int PlanningBankDeg => BankLimitDeg == 0 ? 25 : BankLimitDeg;
        internal string BankWindow => BankLimitDeg == 0 ? "OFF" :
            (_directorUnavailable && CmdA && RollMode != AfdsRollMode.Off ? "Err" :
            (BankIndex == 0 ? "A" : "") + BankLimitDeg.ToString(System.Globalization.CultureInfo.InvariantCulture));
        private double _release, _oldBank;
        private bool _inTurn;
        internal double ReleaseFraction => _release;
        internal void SetBank(int index)
        {
            int next = index >= 0 && index <= 6 ? index : 0;
            if (next == BankIndex) return;
            _oldBank = BankLimitDeg;
            _release = next == 6 && _inTurn && CmdA && RollSelected ? 1 : 0;
            BankIndex = next;
        }
        internal void StepBank(double direction)
        {
            if (direction > 0 && BankIndex < 6) SetBank(BankIndex + 1);
            if (direction < 0 && BankIndex > 0) SetBank(BankIndex - 1);
        }
        internal void BankTick(double dt)
        {
            _inTurn = CmdA && RollSelected && !OrbMode && !ApDisengagedBar;
            _release = _inTurn ? Math.Max(0, _release - dt / 7) : 0;
        }

        internal void ScheduleBank(Vessel v, SSARunwayGuidance rwy, SSAFmc fmc)
        {
            // Hysteresis at the high-speed boundary. Tuning a receiver alone is not an approach.
            _fast = v.horizontalSrfSpeed >= (_fast ? 280 : 300);
            double remaining = RollMode == AfdsRollMode.Lnav && fmc != null
                ? fmc.ApproachDistanceKm(v) : double.PositiveInfinity;
            if ((RollMode == AfdsRollMode.VorLoc || AppArmed || LocArmed) && rwy != null && rwy.SignalValid)
                remaining = Math.Min(remaining, rwy.DmeKm);
            _autoBank = PitchMode == AfdsPitchMode.Flare || remaining <= 10 ? 10 :
                remaining <= 35 ? 15 : _fast ? 20 : 25;
        }

        // Track a short piece of the requested arc instead of handing a large step to
        // CruiseController. Never accumulate a lead when the vehicle cannot turn fast enough.
        internal double CourseForAa(double track, double course, double speed, double gravity)
        {
            if ((BankLimitDeg == 0 && _release <= 0) || !(speed > 5) || !(gravity > 0)) return course;
            const double rad = Math.PI / 180;
            double lead = Math.Max(0.5, Math.Min(15, 5 * gravity * Math.Tan((_release > 0 ? _oldBank : BankLimitDeg) * rad) / (speed * rad)));
            if (_release > 0) lead += (180 - lead) * Math.Pow(1 - _release, 3);
            double error = SSARunwayGuidance.Normalize180(course - track);
            // Near a reciprocal course, small track noise can swap the shortest turn each tick.
            if (Math.Abs(error) < 165) _turnDirection = 0;
            if (Math.Abs(error) >= 175 && _turnDirection == 0) _turnDirection = Math.Sign(error);
            if (_turnDirection != 0) error = _turnDirection * Math.Abs(error);
            return SSARunwayGuidance.Normalize360(track + Math.Max(-lead, Math.Min(lead, error)));
        }

        private double GuideCourse(Vessel v, double course)
        {
            if ((BankLimitDeg == 0 && _release <= 0) || RollMode == AfdsRollMode.Off || !(v.horizontalSrfSpeed > 5)) return course;
            Vector3d up = (v.CoM - v.mainBody.position).normalized;
            Vector3d north = ProjectOnPlane((Vector3d)v.mainBody.transform.up, up).normalized;
            Vector3d velocity = v.srf_velocity;
            if (north.sqrMagnitude < 1e-6 || ProjectOnPlane(velocity, up).sqrMagnitude < 1) return course;
            double track = Math.Atan2(Vector3d.Dot(velocity, Vector3d.Cross(up, north)),
                Vector3d.Dot(velocity, north)) * 180 / Math.PI;
            double r = v.mainBody.Radius + Math.Max(0, v.altitude);
            return CourseForAa(track, course, v.horizontalSrfSpeed, v.mainBody.gravParameter / (r * r));
        }

        // The optional AA adapter is compiled only into the flight plugin.
        partial void BindBankDirector(object manager, object cruise, Vessel vessel);
        partial void MendStrength(object cruise);

        public double AltTargetM = 3000.0;
        public double VsTargetMs = 0.0;
        internal bool VsPreset { get; private set; }

        // MCP Hardware States
        public bool FdOn = true;
        public bool AtArm;
        public bool CmdA;
        public bool CmdChannelB;   // CMD B engaged instead of CMD A (same autopilot, different engage light)
        public bool CwsOn;
        public bool OrbMode;
        public bool ApDisengagedBar;
        public bool AppArmed;
        public bool LocArmed;

        public AfdsAtMode AtMode { get; private set; } = AfdsAtMode.Off;
        public AfdsRollMode RollMode { get; private set; } = AfdsRollMode.Off;
        private AfdsPitchMode _pitchMode;
        public AfdsPitchMode PitchMode
        {
            get => _pitchMode;
            private set
            {
                if (_pitchMode == AfdsPitchMode.Vnav && value != _pitchMode) Vnav.ClearInterventions();
                _pitchMode = value;
                VsPreset = false;
            }
        }

        // Live Flight Director Magenta Cross-Bar Outputs (degrees relative to current attitude)
        public double FdPitchErrDeg { get; private set; }
        public double FdBankErrDeg { get; private set; }
        public double CommandedCourseDeg { get; private set; }

        // Reflection cache for AtmosphereAutopilot (optional mod)
        private static bool _aaChecked;
        private static bool _aaAvailable;
        private static PropertyInfo _aaInstanceProp;
        private static MethodInfo _aaGetVesselModules;
        private static Type _tCruise, _tThrust, _tFbw, _tManager;
        private static MethodInfo _selectAutopilot;
        private static FieldInfo _activeController;
        private static PropertyInfo _pActive;
        private static MethodInfo _mActivate, _mDeactivate;
        private static FieldInfo _fCruiseMode, _fHeightMode, _fDesiredCourse, _fDesiredAlt, _fDesiredVert, _fVertCtrl, _fPseudoFlc;
        private static PropertyInfo _pDelayedFloatVal;
        private static Type _eCruiseMode, _eHeightMode;

        public bool AtmosphereAutopilotAvailable
        {
            get { EnsureAaReflection(); return _aaAvailable; }
        }

        private static void EnsureAaReflection()
        {
            if (_aaChecked) return;
            _aaChecked = true;
            try
            {
                Type aaType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name == "AtmosphereAutopilot")
                    {
                        aaType = asm.GetType("AtmosphereAutopilot.AtmosphereAutopilot");
                        _tCruise = asm.GetType("AtmosphereAutopilot.CruiseController");
                        _tThrust = asm.GetType("AtmosphereAutopilot.ProgradeThrustController");
                        _tFbw = asm.GetType("AtmosphereAutopilot.StandardFlyByWire");
                        _tManager = asm.GetType("AtmosphereAutopilot.TopModuleManager");
                        break;
                    }
                }
                if (aaType == null || _tCruise == null || _tThrust == null || _tFbw == null || _tManager == null) return;
                _selectAutopilot = _tManager.GetMethod("activateAutopilot", new[] { typeof(Type) });
                _activeController = _tManager.GetField("active_controller",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                _aaInstanceProp = aaType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                _aaGetVesselModules = aaType.GetMethod("getVesselModules", BindingFlags.Public | BindingFlags.Instance);
                Type baseMod = _tCruise.BaseType;
                while (baseMod != null && baseMod.Name != "AutopilotModule") baseMod = baseMod.BaseType;
                if (baseMod == null) return;

                _pActive = baseMod.GetProperty("Active", BindingFlags.Public | BindingFlags.Instance);
                _mActivate = baseMod.GetMethod("Activate", BindingFlags.Public | BindingFlags.Instance);
                _mDeactivate = baseMod.GetMethod("Deactivate", BindingFlags.Public | BindingFlags.Instance);

                _fCruiseMode = _tCruise.GetField("current_mode", BindingFlags.Public | BindingFlags.Instance);
                _fHeightMode = _tCruise.GetField("height_mode", BindingFlags.Public | BindingFlags.Instance);
                _fDesiredCourse = _tCruise.GetField("desired_course", BindingFlags.Public | BindingFlags.Instance);
                _fDesiredAlt = _tCruise.GetField("desired_altitude", BindingFlags.Public | BindingFlags.Instance);
                _fDesiredVert = _tCruise.GetField("desired_vertsetpoint", BindingFlags.Public | BindingFlags.Instance);
                _fVertCtrl = _tCruise.GetField("vertical_control", BindingFlags.Public | BindingFlags.Instance);
                _fPseudoFlc = _tCruise.GetField("pseudo_flc", BindingFlags.Public | BindingFlags.Instance);
                _eCruiseMode = _tCruise.GetNestedType("CruiseMode", BindingFlags.Public | BindingFlags.NonPublic);
                _eHeightMode = _tCruise.GetNestedType("HeightMode", BindingFlags.Public | BindingFlags.NonPublic);
                if (_fDesiredCourse != null)
                    _pDelayedFloatVal = _fDesiredCourse.FieldType.GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);

                _aaAvailable = _aaInstanceProp != null && _aaGetVesselModules != null && _pActive != null &&
                    _mActivate != null && _mDeactivate != null && _selectAutopilot != null &&
                    _fCruiseMode != null && _eCruiseMode != null && _pDelayedFloatVal?.CanWrite == true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] AtmosphereAutopilot bridge unavailable: " + ex.Message);
            }
        }

        // --- Boeing 737 MCP Physical Button & Knob Actions ---

        public void ToggleFd() { FdOn = !FdOn; }

        private void ReleaseSelectedSpeed()
        {
            if (!Vnav.SpeedIntervention) return;
            Vnav.EndSpeedIntervention();
            LastEvent = "SPD INTV END";
        }

        public void ToggleAtArm()
        {
            AtArm = !AtArm;
            if (!AtArm) { AtMode = AfdsAtMode.Off; ReleaseSelectedSpeed(); }
            else if (AtMode == AfdsAtMode.Off) AtMode = AfdsAtMode.Arm;
        }

        public void PressN1()
        {
            if (!AtArm) AtArm = true;
            ReleaseSelectedSpeed();
            AtMode = (AtMode == AfdsAtMode.N1) ? AfdsAtMode.Arm : AfdsAtMode.N1;
        }

        public void PressSpeed()
        {
            if (!AtArm) AtArm = true;
            ReleaseSelectedSpeed();
            AtMode = (AtMode == AfdsAtMode.Speed) ? AfdsAtMode.Arm : AfdsAtMode.Speed;
        }

        public void ToggleMachMode(Vessel v, double ias = double.NaN)
        {
            MachMode = !MachMode;
            if (v != null && v.mach > 0.15)
            {
                if (MachMode) MachTarget = Math.Round(Mathf.Clamp((float)v.mach, 0.2f, 5.0f), 2);
                else IasTargetMs = Math.Round(Mathf.Clamp((float)(ias > 0 ? ias : v.srfSpeed), 40f, 1200f));
            }
        }

        public void PressHdgSel(Vessel v)
        {
            if (OnGlide) ReleasePitch("HDG SELECT");
            AppArmed = LocArmed = false;
            RollMode = (RollMode == AfdsRollMode.HdgSel) ? AfdsRollMode.Off : AfdsRollMode.HdgSel;
            // 000 is a valid selection. Only the knob's sync action should recenter it here.
        }

        public void PressLnav()
        {
            if (OnGlide) ReleasePitch("LNAV SELECT");
            AppArmed = LocArmed = false;
            RollMode = (RollMode == AfdsRollMode.Lnav) ? AfdsRollMode.Off : AfdsRollMode.Lnav;
        }

        public void PressVorLoc()
        {
            AppArmed = false;
            LocArmed = !LocArmed;
            if (!LocArmed && RollMode == AfdsRollMode.VorLoc) RollMode = AfdsRollMode.Off;
        }

        public void PressApp(SSARunwayGuidance rwy)
        {
            // Keep flying the selected modes until each beam is captured.
            AppArmed = !AppArmed;
            LocArmed = AppArmed;
            if (AppArmed && rwy != null && rwy.ActiveTuned) CourseDeg = Math.Round(rwy.ActiveRunway.HeadingDeg);
            if (!AppArmed)
            {
                if (RollMode == AfdsRollMode.VorLoc) RollMode = AfdsRollMode.Off;
                if (OnGlide) ReleasePitch("APP OFF");
            }
        }

        public void PressAltHld(Vessel v)
        {
            AppArmed = false;
            if (PitchMode == AfdsPitchMode.AltHld)
            {
                PitchMode = AfdsPitchMode.Off;
            }
            else
            {
                HoldAltitudeM = v?.altitude ?? AltTargetM;
                PitchMode = AfdsPitchMode.AltHld;
            }
            LastEvent = PitchMode == AfdsPitchMode.AltHld ? "ALT HLD" : "ALT HLD OFF";
        }

        public void PressLvlChg()
        {
            AppArmed = false;
            PitchMode = (PitchMode == AfdsPitchMode.LvlChg) ? AfdsPitchMode.Off : AfdsPitchMode.LvlChg;
            LastEvent = PitchMode == AfdsPitchMode.LvlChg ? "LVL CHG" : "LVL CHG OFF";
        }

        public void PressVs(Vessel v)
        {
            AppArmed = false;
            if (PitchMode == AfdsPitchMode.Vs)
            {
                PitchMode = AfdsPitchMode.Off;
                LastEvent = "V/S OFF";
            }
            else
            {
                if (!VsPreset && v != null) VsTargetMs = Math.Round(Mathf.Clamp((float)v.verticalSpeed, -50f, 50f));
                _vsCommand = 0;
                LastEvent = VsPreset ? "V/S SELECTED" : "V/S CAPTURE";
                PitchMode = AfdsPitchMode.Vs;
            }
        }

        public void PressCmdA(Vessel v)
        {
            if (ApDisengagedBar) ApDisengagedBar = false;
            CmdA = !CmdA;
            ResetPilotTimers();
            if (CmdA)
            {
                if (VnavSelected) Vnav.Start();
                CwsOn = false;
                OrbMode = v != null && IsVacuumDomain(v);
                if (OrbMode) PressOrbital(v);
                else LastEvent = "CMD SELECTED";
            }
            else
            {
                VsPreset = false;
                Vnav.ClearInterventions();
                LastEvent = "CMD OFF";
            }
        }

        public void PressCws()
        {
            if (ApDisengagedBar) ApDisengagedBar = false;
            CwsOn = !CwsOn;
            ResetPilotTimers();
            LastEvent = CwsOn ? "CWS SELECTED" : "CWS OFF";
            if (CwsOn)
            {
                VsPreset = false;
                Vnav.ClearInterventions();
                CmdA = false;
                OrbMode = false;
            }
        }

        public void PressOrbMj(Vessel v)
        {
            OrbMode = !OrbMode;
            if (OrbMode) PressOrbital(v);
            else if (v != null) v.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
        }

        private void PressOrbital(Vessel v)
        {
            Relinquish(v, "ORBIT / SAS");
            OrbMode = true;
            if (v != null) v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
        }

        public void PressDisengageBar(Vessel v)
        {
            ApDisengagedBar = !ApDisengagedBar;
            if (ApDisengagedBar) Relinquish(v, "AP DISC");
        }

        public void TriggerToGa(Vessel v)
        {
            ApDisengagedBar = false;
            AppArmed = LocArmed = false;
            _arrivalLoc = null;
            Landing.Reset();
            OrbMode = false;
            FdOn = true;
            AtArm = true;
            AtMode = AfdsAtMode.ToGa;
            LastEvent = "TO/GA";
            RollMode = AfdsRollMode.ToGa;
            PitchMode = AfdsPitchMode.ToGa;
            if (v != null)
            {
                HdgTargetDeg = Math.Round(GetVesselHeading(v));
                AltTargetM = Math.Max(AltTargetM, Math.Round((v.altitude + 1500.0) / 100.0) * 100.0);
            }
        }

        public void SyncHdg(Vessel v) { if (v != null) HdgTargetDeg = Math.Round(GetVesselHeading(v)); }
        public void SyncAlt(Vessel v) { if (v != null) AltTargetM = Math.Round(v.altitude / 50.0) * 50.0; }
        public void SyncIas(Vessel v, double ias = double.NaN)
        {
            if (v == null) return;
            if (MachMode) MachTarget = Math.Round(Mathf.Clamp((float)v.mach, 0.2f, 5.0f), 2);
            else IasTargetMs = Math.Round(Mathf.Clamp((float)(ias > 0 ? ias : v.srfSpeed), 40f, 1200f));
        }
        public void SyncCourse(SSARunwayGuidance rwy) { if (rwy != null && rwy.ActiveTuned) CourseDeg = Math.Round(rwy.ActiveRunway.HeadingDeg); }

        public void BumpCourse(double delta) { CourseDeg = SSARunwayGuidance.Normalize360(CourseDeg + delta); }
        public void BumpHdg(double delta) { HdgTargetDeg = SSARunwayGuidance.Normalize360(HdgTargetDeg + delta); }
        public void BumpAlt(double delta) { AltTargetM = Mathf.Clamp((float)(AltTargetM + delta), 0f, 50000f); }
        public void BumpVs(double delta)
        {
            if (OrbMode || delta == 0 || double.IsNaN(delta) || double.IsInfinity(delta)) return;
            if (PitchMode != AfdsPitchMode.Vs && !VsPreset)
            {
                // Start at the zero detent. Even a preset of zero is an explicit request.
                VsTargetMs = 0;
                VsPreset = true;
                LastEvent = "V/S PRESET";
            }
            VsTargetMs = Mathf.Clamp((float)(VsTargetMs + delta), -100f, 100f);
        }
        public void BumpSpeed(double delta)
        {
            if (MachMode) MachTarget = Math.Round(Mathf.Clamp((float)(MachTarget + delta * 0.01), 0.2f, 6.0f), 2);
            else IasTargetMs = Math.Round(Mathf.Clamp((float)(IasTargetMs + delta), 30f, 1600f));
        }

        internal readonly SSAFlare Landing = new SSAFlare();
        // --- Physics Tick Executive Loop ---

        public void Step(Vessel v, SSARunwayGuidance rwy, double radarAltM, double dynPressKpa, SSAFmc fmc = null)
        {
            if (v == null) return;

            bool vacuum = IsVacuumDomain(v, dynPressKpa);
            if ((CmdA || CwsOn || AutoThrust) && !OrbMode && vacuum)
            {
                if (CmdA || CwsOn) PressOrbital(v);
                else { AtArm = false; AtMode = AfdsAtMode.Off; }
            }
            if (OrbMode || vacuum) { FdPitchErrDeg = FdBankErrDeg = 0; return; }

            // Evaluate ILS LOC & GS capture state machine
            double commandedCourse = HdgTargetDeg;
            double commandedFpaDeg = 0.0;
            bool useFpa = false;

            UpdateApproach(v, rwy, fmc);
            if (RollMode == AfdsRollMode.VorLoc)
            {
                double intercept = Math.Max(-28, Math.Min(28, rwy.LocErrorDeg * 3));
                commandedCourse = SSARunwayGuidance.Normalize360(rwy.ActiveRunway.HeadingDeg + intercept);
            }
            else if (RollMode == AfdsRollMode.Lnav)
            {
                if (fmc != null && fmc.TryGetLnavCourse(v, out double course)) commandedCourse = course;
                else if (rwy != null && rwy.SignalValid && (!CmdA || fmc?.ActiveDestination?.Runway == rwy.ActiveRunway)) commandedCourse = rwy.BearingToGsDeg;
                else if (CmdA) ReleaseRoll("LNAV END");
            }
            CommandedCourseDeg = SSARunwayGuidance.Normalize360(commandedCourse);

            UpdateVertical(v, fmc, dynPressKpa);
            if (AtMode == AfdsAtMode.Retard && (!CmdA || !OnGlide)) AtMode = AfdsAtMode.Arm;
            bool surveyed = OnGlide && rwy?.Profile != null;
            if (!surveyed) Landing.Reset();
            if (surveyed)
            {
                commandedFpaDeg = GuideFinal(rwy,v.verticalSpeed,GetVesselPitch(v));
                useFpa = true;
            }
            else if (OnGlide)
            {
                if (radarAltM <= 20 && rwy.DmeKm < 2.5 && !v.Landed) PitchMode = AfdsPitchMode.Flare;
                if (PitchMode == AfdsPitchMode.Flare)
                {
                    if (CmdA && AutoThrust) AtMode = AfdsAtMode.Retard;
                    commandedFpaDeg = -0.8;
                }
                else commandedFpaDeg = -rwy.SelectedGsDeg - Math.Max(-4, Math.Min(4, rwy.GsErrorDeg * 1.6));
                useFpa = true;
            }
            else if (PitchMode == AfdsPitchMode.ToGa)
            {
                commandedFpaDeg = 10.0;
                useFpa = true;
            }

            if (CwsOn) UpdateCws(v);
            ScheduleBank(v, rwy, fmc);
            if (!CmdA || (BankLimitDeg == 0 && _release <= 0) || RollMode == AfdsRollMode.Off || OrbMode || ApDisengagedBar)
                _turnDirection = 0;
            AaCourseDeg = CmdA && !OrbMode && !ApDisengagedBar ? GuideCourse(v, commandedCourse) : CommandedCourseDeg;
            // Compute live Boeing Magenta Flight Director cross-bar commands (even when hand-flying!)
            UpdateFlightDirector(v, commandedCourse, commandedFpaDeg, useFpa);

            // Drive AtmosphereAutopilot inner loops if in atmospheric domain
            if (!ApDisengagedBar && (NeedAa || _aaSelected != null))
            {
                if (AtmosphereAutopilotAvailable) DriveAtmosphereAutopilot(v, AaCourseDeg, commandedFpaDeg, useFpa);
                if (NeedAa && _aaSelected == null) DropAxes("AA UNAVAILABLE");
            }
        }

        private void UpdateFlightDirector(Vessel v, double targetCourseDeg, double targetFpaDeg, bool useFpa)
        {
            if (!FdOn || CwsOn)
            {
                FdPitchErrDeg = 0;
                FdBankErrDeg = 0;
                return;
            }

            double curHdg = GetVesselHeading(v);
            double curPitch = GetVesselPitch(v);
            // The attitude indicator uses right-wing-up positive. Heading errors are right-turn positive.
            double curRoll = -GetVesselRoll(v);
            double curFpa = v.srfSpeed > 10.0 ? Math.Asin(Mathf.Clamp((float)(v.verticalSpeed / v.srfSpeed), -1f, 1f)) * 180.0 / Math.PI : 0.0;

            // Roll / Bank F/D command
            if (RollMode != AfdsRollMode.Off)
            {
                double hdgErr = SSARunwayGuidance.Normalize180(targetCourseDeg - curHdg);
                if (_turnDirection != 0) hdgErr = _turnDirection * Math.Abs(hdgErr);
                double desiredBank = hdgErr * 1.4;
                if (BankLimitDeg > 0) desiredBank = Math.Max(-BankLimitDeg, Math.Min(BankLimitDeg, desiredBank));
                FdBankErrDeg = Mathf.Clamp((float)(desiredBank - curRoll), -30f, 30f);
            }
            else FdBankErrDeg = 0;

            // Pitch F/D command
            double desiredFpa = curFpa;
            if (useFpa)
            {
                desiredFpa = targetFpaDeg;
            }
            else if (PitchMode == AfdsPitchMode.AltHld || PitchMode == AfdsPitchMode.LvlChg)
            {
                double altErr = VerticalTargetM - v.altitude;
                double maxAngle = PitchMode == AfdsPitchMode.LvlChg ? 14.0 : 8.0;
                desiredFpa = Mathf.Clamp((float)(altErr * 0.02), (float)-maxAngle, (float)maxAngle);
            }
            else if (UseVerticalSpeed)
            {
                desiredFpa = v.srfSpeed > 15.0
                    ? Math.Asin(Mathf.Clamp((float)(CommandVs / v.srfSpeed), -0.5f, 0.5f)) * 180.0 / Math.PI
                    : 0.0;
            }
            else
            {
                FdPitchErrDeg = 0;
                return;
            }

            // Approximate required pitch delta from FPA delta
            FdPitchErrDeg = Mathf.Clamp((float)(desiredFpa - curFpa), -15f, 15f);
        }

        private void DriveAtmosphereAutopilot(Vessel v, double commandedCourse, double commandedFpaDeg, bool useFpa)
        {
            object aa = _aaInstanceProp?.GetValue(null, null);
            var modules = aa == null ? null : _aaGetVesselModules.Invoke(aa, new object[] { v }) as IDictionary;
            if (modules == null)
            {
                DropAxes("AA UNAVAILABLE");
                _aaSelected = null;
                return;
            }
            DriveAaModules(modules, v, commandedCourse, commandedFpaDeg, useFpa);
        }

        private void DriveAaModules(IDictionary modules, Vessel v, double commandedCourse, double commandedFpaDeg, bool useFpa)
        {
            // AA creates the cruise and FBW controllers lazily. Its manager owns the
            // vessel callback, so activating a child alone cannot select a control law.
            bool ready = true;
            if (NeedAa) PrepareAxisBridge(ref ready);
            if (!ready) DropAxes("AA AXIS INOP");
            object previous = _aaSelected;
            if (!SelectController(modules, NeedAa ? (CwsOn ? _tFbw : _tCruise) : null))
            {
                if (NeedAa) DropAxes("AA SELECT FAILED");
                return;
            }
            if (_aaSelected != null) BindAxes(modules[_tManager], _aaSelected, modules[_tThrust], modules[_tFbw], v, previous != _aaSelected);
            object cruise = modules.Contains(_tCruise) ? modules[_tCruise] : null;

            if (CmdA && NeedAa && cruise != null)
            {
                BindBankDirector(modules[_tManager], cruise, v);
                if (previous != _aaSelected) MendStrength(cruise);
                // Lateral mode
                if (_fCruiseMode != null && _eCruiseMode != null)
                {
                    object cm = Enum.Parse(_eCruiseMode, RollMode == AfdsRollMode.Off ? "LevelFlight" : "CourseHold");
                    _fCruiseMode.SetValue(cruise, cm);
                }
                SetDelayedFloat(_fDesiredCourse, cruise, (float)commandedCourse);

                // Vertical mode
                bool vertOn = PitchSelected;
                _fVertCtrl?.SetValue(cruise, vertOn);
                if (vertOn && _fHeightMode != null && _eHeightMode != null)
                {
                    if (useFpa)
                    {
                        _fHeightMode.SetValue(cruise, Enum.Parse(_eHeightMode, "FlightPathAngle"));
                        SetDelayedFloat(_fDesiredVert, cruise, (float)commandedFpaDeg);
                        _fPseudoFlc?.SetValue(cruise, false);
                    }
                    else if (UseVerticalSpeed)
                    {
                        _fHeightMode.SetValue(cruise, Enum.Parse(_eHeightMode, "VerticalSpeed"));
                        SetDelayedFloat(_fDesiredVert, cruise, (float)CommandVs);
                        _fPseudoFlc?.SetValue(cruise, false);
                    }
                    else
                    {
                        _fHeightMode.SetValue(cruise, Enum.Parse(_eHeightMode, "Altitude"));
                        SetDelayedFloat(_fDesiredAlt, cruise, (float)VerticalTargetM);
                        _fPseudoFlc?.SetValue(cruise, PitchMode == AfdsPitchMode.LvlChg);
                    }
                }
            }
        }

        private object _aaSelected;
        private bool _restoreFbw;

        private bool SelectController(IDictionary modules, Type requested)
        {
            if (_aaSelected == null && requested == null) return true;
            object top = modules[_tManager];
            if (top == null)
            {
                _aaSelected = null;
                DropAxes("AA MANAGER LOST");
                return false;
            }
            if (_aaSelected != null && (!GetActive(top) || !GetActive(_aaSelected) ||
                (_activeController != null && _activeController.GetValue(top) != _aaSelected)))
            {
                // Respect an external mode change or master disconnect on the AA panel.
                _aaSelected = null;
                _restoreFbw = AtArm = false;
                DropAxes("AA EXTERNAL");
                AtMode = AfdsAtMode.Off;
                return false;
            }
            if (requested == null)
            {
                if (_restoreFbw) _selectAutopilot.Invoke(top, new object[] { _tFbw });
                else SetActive(top, false);
                _aaSelected = null;
                _restoreFbw = false;
                return true;
            }
            if (_aaSelected?.GetType() == requested) return true;
            if (_aaSelected == null)
                _restoreFbw = GetActive(top) && _activeController?.GetValue(top)?.GetType() == _tFbw &&
                    modules[_tFbw] != null && GetActive(modules[_tFbw]);
            object selected = _selectAutopilot.Invoke(top, new object[] { requested });
            if (selected == null || selected != modules[requested] || !GetActive(top)) return false;
            if (!GetActive(selected)) SetActive(selected, true);
            _aaSelected = selected;
            return true;
        }

        private void DeactivateAllAa(Vessel v)
        {
            if (v == null || !AtmosphereAutopilotAvailable) return;
            object aa = _aaInstanceProp?.GetValue(null, null);
            if (aa == null) return;
            var modules = _aaGetVesselModules.Invoke(aa, new object[] { v }) as IDictionary;
            if (modules == null) return;
            SelectController(modules, null);
        }

        private static bool GetActive(object mod) => (bool)_pActive.GetValue(mod, null);
        private static void SetActive(object mod, bool on)
        {
            if (on) _mActivate?.Invoke(mod, null);
            else _mDeactivate?.Invoke(mod, null);
        }

        private static void SetDelayedFloat(FieldInfo field, object target, float val)
        {
            if (field == null || _pDelayedFloatVal == null) return;
            object df = field.GetValue(target);
            if (df != null) _pDelayedFloatVal.SetValue(df, val, null);
        }

        public static bool IsVacuumDomain(Vessel v, double dynPressKpa = -1)
        {
            if (v == null || v.mainBody == null) return true;
            if (!v.mainBody.atmosphere) return true;
            if (v.altitude > v.mainBody.atmosphereDepth * 0.72) return true;
            if (dynPressKpa >= 0 && v.altitude > 22000 && dynPressKpa < 0.15) return true;
            return false;
        }

        private static Vector3d ProjectOnPlane(Vector3d vec, Vector3d unitNormal)
        {
            return vec - unitNormal * Vector3d.Dot(vec, unitNormal);
        }

        internal static double GroundTrack(Vessel v)
        {
            if (v == null || v.horizontalSrfSpeed<1) return double.NaN;
            Vector3d up=(v.CoM-v.mainBody.position).normalized;
            Vector3d north=ProjectOnPlane((Vector3d)v.mainBody.transform.up,up).normalized;
            if (north.sqrMagnitude<1e-8) return double.NaN;
            return SSARunwayGuidance.Normalize360(Math.Atan2(Vector3d.Dot(v.srf_velocity,Vector3d.Cross(up,north)),
                Vector3d.Dot(v.srf_velocity,north))*180/Math.PI);
        }

        public static double GetVesselHeading(Vessel v)
        {
            if (v == null) return 0;
            Vector3d up = (v.CoM - v.mainBody.position).normalized;
            // Body north pole = CelestialBody.transform.up. (The previous angularVelocity-based axis points south in
            // KSP's left-handed frame, which made every AFDS heading 180 deg off the PFD/ND compass: MCP showed 271
            // on runway 09, and VOR/LOC compared that reversed heading with the true runway course.)
            Vector3d north = ProjectOnPlane((Vector3d)v.mainBody.transform.up, up).normalized;
            Vector3d east = Vector3d.Cross(up, north).normalized;
            Vector3d fwd = v.ReferenceTransform.up;
            Vector3d proj = ProjectOnPlane(fwd, up);
            if (proj.sqrMagnitude < 1e-6) return 0;
            double hdg = Math.Atan2(Vector3d.Dot(proj, east), Vector3d.Dot(proj, north)) * 180.0 / Math.PI;
            return SSARunwayGuidance.Normalize360(hdg);
        }

        public static double GetVesselPitch(Vessel v)
        {
            if (v == null) return 0;
            Vector3d up = (v.CoM - v.mainBody.position).normalized;
            Vector3d fwd = v.ReferenceTransform.up;
            return 90.0 - Math.Acos(Mathf.Clamp((float)Vector3d.Dot(up, fwd), -1f, 1f)) * 180.0 / Math.PI;
        }

        public static double GetVesselRoll(Vessel v)
        {
            if (v == null) return 0;
            Vector3d up = (v.CoM - v.mainBody.position).normalized;
            Vector3d right = v.ReferenceTransform.right;
            Vector3d fwd = v.ReferenceTransform.up;
            Vector3d projUp = ProjectOnPlane(up, fwd).normalized;
            Vector3d vesselUp = -v.ReferenceTransform.forward;
            double roll = Math.Atan2(Vector3d.Dot(right, projUp), Vector3d.Dot(vesselUp, projUp)) * 180.0 / Math.PI;
            return roll;
        }

        public string GetFmaAtLabel()
        {
            switch (AtMode)
            {
                case AfdsAtMode.Speed: return SpeedIsMach ? $"M{SpeedCommand:0.00}" : $"SPD {SpeedCommand:0}";
                case AfdsAtMode.N1: return "N1";
                case AfdsAtMode.ToGa: return "TO/GA";
                case AfdsAtMode.Retard: return "RETARD";
                case AfdsAtMode.Arm: return "ARM";
                default: return "---";
            }
        }

        public string GetFmaRollLabel()
        {
            if (OrbMode) return "ORB/SAS";
            if (CwsOn) return "CWS R";
            if (CmdA && !RollSelected) return "MAN";
            switch (RollMode)
            {
                case AfdsRollMode.HdgSel: return "HDG SEL";
                case AfdsRollMode.Lnav: return "LNAV";
                case AfdsRollMode.VorLocArm: return "LOC ARM";
                case AfdsRollMode.VorLoc: return "VOR LOC";
                case AfdsRollMode.ToGa: return "TO/GA";
                default: return "---";
            }
        }

        public string GetFmaPitchLabel()
        {
            if (OrbMode) return "VACUUM";
            if (CwsOn) return "CWS P";
            if (CmdA && !PitchSelected) return "MAN";
            switch (PitchMode)
            {
                case AfdsPitchMode.Vnav: return Vnav.Fma;
                case AfdsPitchMode.AltHld: return "ALT HLD";
                case AfdsPitchMode.LvlChg: return "LVL CHG";
                case AfdsPitchMode.Vs: return "V/S";
                case AfdsPitchMode.GsArm: return "G/S ARM";
                case AfdsPitchMode.Gs: return "G/S";
                case AfdsPitchMode.Flare: return "FLARE";
                case AfdsPitchMode.ToGa: return "TO/GA";
                default: return "---";
            }
        }

        public string GetFmaStatusLabel()
        {
            if (ApDisengagedBar) return "AP DISC";
            if (OrbMode) return "ORB";
            if (CmdA) return !NeedAa ? "CMD ARM" : CmdChannelB ? "CMD B" : "CMD A";
            if (CwsOn) return "CWS P/R";
            if (FdOn) return "FD";
            return "MAN";
        }
    }
}
