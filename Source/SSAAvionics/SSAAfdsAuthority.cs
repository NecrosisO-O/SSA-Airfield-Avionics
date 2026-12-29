using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        private static readonly ConditionalWeakTable<object,SSAAfdsController> Owners =
            new ConditionalWeakTable<object,SSAAfdsController>();
        private static bool _bridgeChecked, _bridgeValid;
        private static FieldInfo _speedEnabled;
        private object _manager, _aaThrust;
        private Vessel _aircraft;
        private bool _restoreSas, _throttleBound;
        private double _throttle, _accel, _lastSpeed;
        private bool _lastMach;
        private SSAVesselState _sensors;
        private SSAAfdsTrace _trace;
        internal string FlightTrace => _flightTest == null ? null : _trace?.ActiveFile;
        private SSAFlightTest _flightTest;
        private float _pilotPitch, _pilotRoll;

        private string _lastRecordedEvent;
        private float _pt, _rt, _yt, _yaw, _inputThrottle;

        private string TraceSample()
        {
            var v = _sensors.Vessel;
            var output = v.ctrlState;
            var input = FlightInputHandler.state;
            var f = _sensors.Fmc;
            bool aa = _aaSelected != null;
            var entry = _sensors.Entry;
            string hand = entry.Active || entry.MjActive || v.ActionGroups[KSPActionGroup.SAS] ? entry.Owner : HandControl;
            string owner = _aaSelected?.GetType().Name ?? (hand=="FBW" ? "StandardFlyByWire" : "NONE");
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:F3},{1},{2},{3},{4},{5},{6},{7:F2},{8:F2},{9:F2},{10:F2},{11:F1},{12:F1},{13:F2},{14:F2},{15:F2},{16:F3},{17:F3},{18:F3},{19:F3},{20:F3},{21:F3},{22:F2},{23:F2}",
                Planetarium.GetUniversalTime(), CmdA, CwsOn, RollMode, VnavSelected ? Vnav.Fma : PitchMode.ToString(),
                AtMode, BankLimitDeg, -GetVesselRoll(v), GetVesselHeading(v), CommandedCourseDeg, AaCourseDeg,
                v.altitude, AltTargetM, v.verticalSpeed, _sensors.IasMs, v.horizontalSrfSpeed, v.mach,
                _aaSelected == null ? input.pitch - input.pitchTrim : _pilotPitch, _aaSelected == null ? input.roll - input.rollTrim : _pilotRoll,
                output.pitch, output.roll, output.mainThrottle, VnavSelected && Vnav.Valid ? Vnav.Error : double.NaN,
                UseVerticalSpeed ? CommandVs : double.NaN) +
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    ",{0:F7},{1:F7},{2:F2},{3},{4},{5:F3},{6:F3},{7},{8:F3},{9:F3},{10},{11},{12},{13},{14},{15:F3},{16:F3},{17:F3},{18:F3},{19:F3},{20:F3},{21:F3},{22},{23:F3},{24:F3},{25:F3},{26:F2},{27:F2},{28:F3},{29},{30},{31}",
                    v.latitude, v.longitude, f.TrackAngle, f.ActiveLegIndex, Clean(f.FixName),
                    f.AlongRemainingKm, f.LateralKm, f.JoinMode, f.PlannedKm, f.RadiusKm, Clean(f.LegEvent),
                    owner, entry.Active && entry.RollMode == 0 ? "MAN" : aa && CmdA && RollSelected ? "AFDS" : hand, aa && CmdA && PitchSelected ? "AFDS" : hand, hand,
                    aa ? _pt : input.pitchTrim, aa ? _rt : input.rollTrim, aa ? _yt : input.yawTrim,
                    aa ? _yaw : input.yaw, output.yaw, aa ? _inputThrottle : input.mainThrottle, SpeedCommand,
                    SpeedIsMach ? "MACH" : "IAS", _accel, _throttle, _effective, SpoolSeconds, _idleLag,
                    VnavSelected ? DecelDistance*.001 : double.NaN, Clean(LastEvent), VnavSelected ? Clean(Vnav.Reason) : "", EngineLog()) +
                    _sensors.LandingSensors.Log(_sensors) + SSAArrivalDiagnostics.Row(_sensors) + _sensors.Ovh.EngineRecord() +
                    (_flightTest?.Row(_sensors) ?? "") + entry.Log() + _sensors.Ovh.RollRecord();
        }

        internal void CloseTrace()
        {
            _trace?.Close();
            _trace = null;
        }

        internal void EndFlight(Vessel v)
        {
            CloseTrace();
            _flightTest = null;
            Relinquish(v, "FLIGHT EXIT");
        }

        partial void PrepareAxisBridge(ref bool ready)
        {
            if (!_bridgeChecked)
            {
                _bridgeChecked = true;
                try
                {
                    var patcher = new Harmony("ssa.avionics.axes");
                    var type = typeof(SSAAfdsController);
                    _speedEnabled = AccessTools.Field(_tThrust, "spd_control_enabled");
                    if (_speedEnabled?.FieldType != typeof(bool) || _activeController == null)
                        throw new MissingFieldException("AA controller state");
                    InstallAxisGates(patcher);
                    patcher.Patch(AccessTools.DeclaredMethod(_tManager, "ApplyControl", new[] {typeof(FlightCtrlState)}),
                        prefix: new HarmonyMethod(type, nameof(BeforeAa)), finalizer: new HarmonyMethod(type, nameof(AfterAa)));
                    patcher.Patch(AccessTools.DeclaredMethod(_tCruise, "OnUpdate"),
                        prefix: new HarmonyMethod(type, nameof(CruiseKeys)));
                    _bridgeValid = true;
                    InstallStrengthGuard(patcher);
                }
                catch (Exception ex) { Debug.LogWarning("[SSA AFDS] Manual axis bridge unavailable: " + ex.Message); }
            }
            ready = _bridgeValid;
        }

        partial void BindAxes(object manager, object controller, object thrust, object fbw, Vessel vessel, bool selected)
        {
            _aircraft = vessel;
            _aaThrust = thrust;
            if (!selected && ReferenceEquals(_manager, manager) && Owners.TryGetValue(controller, out var old) && old == this) return;
            _manager = manager;
            _fbwApply = fbw == null ? null : (Action<FlightCtrlState>)Delegate.CreateDelegate(
                typeof(Action<FlightCtrlState>), fbw, _fbwMethod);
            _fbwPitch = fbw == null ? null : _pcField.GetValue(fbw);
            _fbwYaw = fbw == null ? null : _ycField.GetValue(fbw);
            _pitchBlend = 0;
            _autoPitchLast = false;
            if (vessel != null) _lastOutput = vessel.ctrlState.pitch;
            _savedPitchLimit = _fbwPitch != null && (bool)_moderation.GetValue(_fbwPitch);
            _savedYawLimit = _fbwYaw != null && (bool)_moderation.GetValue(_fbwYaw);
            Owners.Remove(manager);
            Owners.Add(manager, this);
            Owners.Remove(controller);
            Owners.Add(controller, this);
        }

        // OnUpdate converts pitch/yaw keys into setpoint changes. Never change AA's static key preferences.
        private static bool CruiseKeys(object __instance) =>
            !Owners.TryGetValue(__instance, out var af) || !ReferenceEquals(__instance, af._aaSelected) || !af.OwnsAa();

        private bool OwnsAa() => _aaSelected != null && !ApDisengagedBar && !OrbMode &&
            _manager != null && _activeController.GetValue(_manager) == _aaSelected &&
            GetActive(_manager) && GetActive(_aaSelected);

        private struct Stick
        {
            internal SSAAfdsController Af;
            internal float Pitch, Roll, Yaw, PT, RT, YT, Throttle;
            internal bool SpeedEnabled, Cws, Split;
            internal FlightCtrlState PreviousState;
            internal SSAAfdsController Previous;
        }

        private static void BeforeAa(object __instance, FlightCtrlState __0, out Stick __state)
        {
            __state = default;
            if (!Owners.TryGetValue(__instance, out var af) || !af.OwnsAa()) return;
            var s = __0;
            __state = new Stick { Af = af, Pitch = s.pitch, Roll = s.roll, Yaw = s.yaw,
                PT = s.pitchTrim, RT = s.rollTrim, YT = s.yawTrim, Throttle = s.mainThrottle,
                Cws = af.CwsOn && af._aaSelected.GetType() == _tFbw,
                SpeedEnabled = af._aaThrust != null && (bool)_speedEnabled.GetValue(af._aaThrust) };
            if (__state.SpeedEnabled) _speedEnabled.SetValue(af._aaThrust, false);
            // AA ControlUtils.get_neutralized_user_input subtracts trim from KSP's state.
            // Preserve the original state for pass-through, use stick displacement for override.
            af._pt = s.pitchTrim; af._rt = s.rollTrim; af._yt = s.yawTrim;
            af._yaw = s.yaw; af._inputThrottle = s.mainThrottle;
            af._pilotPitch = s.pitch - s.pitchTrim;
            af._pilotRoll = s.roll - s.rollTrim;
            bool live = af._aircraft != null;
            af.PilotInput(af._pilotPitch, af._pilotRoll, live && (GameSettings.PITCH_UP.GetKey() || GameSettings.PITCH_DOWN.GetKey()),
                live && (GameSettings.ROLL_LEFT.GetKey() || GameSettings.ROLL_RIGHT.GetKey()),
                live ? UnityEngine.Time.fixedDeltaTime : .02);
            if (!__state.Cws && af.CmdA)
            {
                __state.Previous = _frame;
                __state.PreviousState = _frameState;
                _frame = af;
                _frameState = s;
                af._manualPass = false;
                __state.Split = af._restoreFbw && af._fbwApply != null && (!af.RollSelected || !af.PitchSelected);
                // Director normally treats any residual roll input as an override.
                // Use the debounced decision above and keep the raw inputs for FBW.
                if (af.PitchSelected) s.pitch = s.pitchTrim;
                if (af.RollSelected) s.roll = s.rollTrim;
                if (af._fbwPitch != null && af.PitchSelected) _neutral.SetValue(af._fbwPitch,0f);
            }
            if (__state.Cws)
            {
                float p = af._pilotPitch, r = af._pilotRoll;
                af.CwsInput(ref p, ref r);
                s.pitch = Math.Max(-1, Math.Min(1, p + s.pitchTrim));
                s.roll = Math.Max(-1, Math.Min(1, r + s.rollTrim));
            }
        }

        // Finalizer runs on the same AA call, even if an optional controller throws.
        private static void AfterAa(FlightCtrlState __0, Stick __state, Exception __exception)
        {
            var af = __state.Af;
            if (af == null) return;
            var s = __0;
            bool cmd = af.CmdA && af._aaSelected?.GetType() == _tCruise && __exception == null;
            bool cws = __state.Cws && __exception == null;
            try
            {
                if (!cws && (!cmd || !af.PitchSelected)) { s.pitch = __state.Pitch; s.pitchTrim = __state.PT; }
                if (!cws && (!cmd || !af.RollSelected)) { s.roll = __state.Roll; s.rollTrim = __state.RT; }
                if ((!cws && (!cmd || !af.RollSelected)) || __state.Split || Math.Abs(__state.Yaw - __state.YT) > .05)
                    { s.yaw = __state.Yaw; s.yawTrim = __state.YT; }
                if (cmd && __state.Split)
                {
                    // The director has already computed the selected axes. Run just the
                    // complementary FBW loops (including AA's coordinated turn handling).
                    af._manualPass = true;
                    if (!af.PitchSelected && af._fbwPitch != null) _moderation.SetValue(af._fbwPitch,af._savedPitchLimit);
                    if (af._fbwYaw != null) _moderation.SetValue(af._fbwYaw,af._savedYawLimit);
                    af._fbwApply(s);
                    if (af.PitchSelected && af._fbwPitch != null) _neutral.SetValue(af._fbwPitch,0f);
                }
                af.BlendCapture(s, cmd && af.PitchSelected);
            }
            finally
            {
                if (ReferenceEquals(_frame,af) && ReferenceEquals(_frameState,s))
                {
                    _frame = __state.Previous;
                    _frameState = __state.PreviousState;
                }
                af._manualPass = false;
                if (__state.SpeedEnabled) _speedEnabled.SetValue(af._aaThrust, true);
                s.mainThrottle = __state.Throttle;
            }
        }

        internal void FlightStep(SSAVesselState s)
        {
            var v = s.Vessel;
            if (v != FlightGlobals.ActiveVessel) return;
            _sensors = s;
            _noticeSeconds = Math.Max(0, _noticeSeconds - UnityEngine.Time.fixedDeltaTime);
            BankTick(UnityEngine.Time.fixedDeltaTime);
            SensePower(v, UnityEngine.Time.fixedDeltaTime);
            Vnav.Sense(s.IasMs, s.Mach, s.StallFraction, s.CurrentTwr, s.TotalThrustPct,
                v.GetTotalMass(), v.parts.Count, UnityEngine.Time.fixedDeltaTime);
            if ((CmdA || CwsOn || AutoThrust) && (s.Entry.MjActive || s.Entry.Active || s.Efb.MechJeb.Engaged))
            {
                _restoreSas = _restoreFbw = false;
                Relinquish(v, s.Entry.Active ? "ENTRY" : "MECHJEB ACTIVE");
            }
            if (NeedAa && !OrbMode && v.ActionGroups[KSPActionGroup.SAS])
            {
                if (_aaSelected != null)
                {
                    _restoreSas = _restoreFbw = false;
                    Relinquish(v, "SAS SELECTED");
                }
                else
                {
                    _restoreSas = true;
                    v.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                }
            }
            var gear = s.Ovh.DisplayGear;
            Landing.GearDown = gear.Present != 0 && gear.Down == gear.Present;
            Landing.Dt = UnityEngine.Time.fixedDeltaTime;
            Landing.IdleLag = _idleLag;
            Landing.Power = _effective;
            Landing.SpeedMargin = !AutoThrust ? 0 : SpeedIsMach ?
                v.srfSpeed-SpeedCommand*v.speedOfSound : s.IasMs-SpeedCommand;
            Landing.IasTrend = _iasTrend;
            Landing.Stall = s.StallFraction;
            Step(v, s.Runway, s.RadarAltM, s.DynPressKpa, s.Fmc);
            if (_aaSelected != null && v.ActionGroups[KSPActionGroup.SAS] && !_restoreSas)
            {
                _restoreFbw = false;
                Relinquish(v, "SAS SELECTED");
            }
            if (!NeedAa && _restoreSas) RestoreSas(v);
            if (AutoThrust && !OrbMode && !ApDisengagedBar)
            {
                if (!_throttleBound)
                {
                    _throttle = FlightInputHandler.state.mainThrottle;
                    _lastMach = SpeedIsMach;
                    _lastSpeed = _lastMach ? v.srfSpeed : s.IasMs;
                    _accel = _lastMach ? 0 : _iasTrend;
                    v.OnPostAutopilotUpdate += ThrottleStep;
                    _throttleBound = true;
                }
            }
            else StopThrottle(v);
            MonitorBank(v, UnityEngine.Time.fixedTime);
            if (_trace == null)
            {
                string folder = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData/SSAAvionics/PluginData");
                _flightTest = SSAFlightTest.Open(folder, v.vesselName);
                _trace = new SSAAfdsTrace(System.IO.Path.Combine(folder, "FDR"), TraceSample,
                    msg => Debug.Log("[SSA AFDS] " + msg), SSAOverhead.EngineHeader + (_flightTest == null ? "" : SSAFlightTest.Header) + SSAEntryController.Header + SSAOverhead.RollHeader);
            }
            int state = CwsOn ? 2 : CmdA ? 1 | (int)RollMode << 2 | (int)PitchMode << 6 : 0;
            if (AutoThrust) state |= (int)AtMode << 11;
            if (s.Entry.Active) state |= 1 << 28;
            if (s.Entry.Conflict || s.Entry.WheelFault) state |= 1 << 29;
            if (s.Entry.MjActive) state |= 1 << 30;
            if (!CmdA && OnGlide) state |= 1<<27;
            if (state != 0)
                state |= BankIndex << 16 | (LocArmed ? 1<<20 : 0) | (AppArmed ? 1<<21 : 0) |
                    (CanResume ? 1<<22 : 0) | (_restoreFbw ? 1<<23 : 0) |
                    (VsPreset ? 1<<24 : 0) | (SpeedIntervention ? 1<<25 : 0) | (AltitudeIntervention ? 1<<26 : 0);
            double now = Planetarium.GetUniversalTime();
            bool survey = s.Entry.Active || _flightTest != null && v.atmDensity > 0 && v.srfSpeed > 2;
            bool burst = s.Entry.Active || survey && (s.RadarAltM < 200 || (s.Mach >= .8 && s.Mach <= 1.2));
            _trace.Tick(now, state, !string.IsNullOrEmpty(s.Fmc.LegEvent) || LastEvent != _lastRecordedEvent,
                s.LandingSensors.RecordFinal(s,now), SSAArrivalDiagnostics.Events(s), s.Ovh.EngineSequence, survey, burst);
            _lastRecordedEvent = LastEvent;
        }

        private void RestoreSas(Vessel v)
        {
            if (_restoreSas && v != null && !OrbMode && LastEvent != "AA EXTERNAL" && !_sensors.Efb.MechJeb.Engaged)
                v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            _restoreSas = false;
        }

        private void StopThrottle(Vessel v)
        {
            if (_throttleBound && v != null) v.OnPostAutopilotUpdate -= ThrottleStep;
            _throttleBound = false;
        }

        partial void ReleaseBindings(Vessel vessel)
        {
            StopThrottle(vessel);
            RestoreSas(vessel);
            _aaSelected = null;
            _restoreFbw = false;
        }

        private void ThrottleStep(FlightCtrlState state)
        {
            if (!AutoThrust || OrbMode || ApDisengagedBar || _sensors.Vessel != FlightGlobals.ActiveVessel) return;
            if (GameSettings.THROTTLE_UP.GetKey() || GameSettings.THROTTLE_DOWN.GetKey() ||
                GameSettings.THROTTLE_CUTOFF.GetKey() || GameSettings.THROTTLE_FULL.GetKey() ||
                Math.Abs(FlightInputHandler.state.mainThrottle - _throttle) > .08)
            {
                AtMode = AfdsAtMode.Arm;
                Vnav.EndSpeedIntervention();
                LastEvent = "PILOT THRUST";
                return;
            }
            double dt = Math.Max(.001, UnityEngine.Time.fixedDeltaTime);
            if (AtMode != AfdsAtMode.Speed)
            {
                _throttle = AtMode == AfdsAtMode.Retard ? Math.Max(0, _throttle - dt*.65) : 1;
                state.mainThrottle = FlightInputHandler.state.mainThrottle = (float)_throttle;
                _lastSpeed = SpeedIsMach ? _sensors.Vessel.srfSpeed : _sensors.IasMs;
                _accel = SpeedIsMach ? 0 : _iasTrend;
                return;
            }
            double speed = SpeedIsMach ? _sensors.Mach * _sensors.Vessel.speedOfSound : _sensors.IasMs;
            double target = SpeedIsMach ? SpeedCommand * _sensors.Vessel.speedOfSound : SpeedCommand;
            if (double.IsNaN(speed) || double.IsInfinity(speed) || !(target > 0))
            {
                AtMode = AfdsAtMode.Arm;
                Vnav.EndSpeedIntervention();
                LastEvent = "SPD DATA";
                return;
            }
            if (SpeedIsMach != _lastMach) { _lastSpeed = speed; _accel = 0; _lastMach = SpeedIsMach; }
            _accel += dt / (.9 + dt) * ((speed - _lastSpeed) / dt - _accel);
            _lastSpeed = speed;
            _throttle = ResponseThrottle(_throttle, speed, target, _accel, dt, _effective, _lagWeight);
            state.mainThrottle = FlightInputHandler.state.mainThrottle = (float)_throttle;
        }

        internal static double SpeedThrottle(double throttle, double speed, double target, double acceleration, double dt)
        {
            return ResponseThrottle(throttle,speed,target,acceleration,dt,throttle,0);
        }

        internal static double ResponseThrottle(double throttle, double speed, double target, double acceleration,
            double dt, double effective, double lagWeight)
        {
            double error = target - speed;
            double rate = .004 * error - .070 * acceleration - .25 * lagWeight * (throttle - effective);
            if (Math.Abs(error) < .35 && Math.Abs(acceleration) < .05 && Math.Abs(rate) < .004)
                rate *= .25;
            rate = Math.Max(-.28, Math.Min(.28, rate));
            return Math.Max(0, Math.Min(1, throttle + rate * dt));
        }
    }
}
