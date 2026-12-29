using System;
using AvionicsSystems;
using KSP.UI.Screens;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Native MAS proxy exposed as `ssa.*` across all MAS monitors, HUDs, and physical cockpit props.
    /// Every method is null-safe and returns deterministic numeric or string telemetry with zero exceptions.
    /// </summary>
    public sealed partial class SSAMasProxy
    {
        private readonly PartModule _fc;
        private SSAVesselState _s;
        internal void Bind(SSAVesselState state)
        {
            if (_s != state) CancelNodeHold();
            _s = state;
        }

        public SSAMasProxy(PartModule flightComputer, SSAVesselState state)
        {
            _fc = flightComputer;
            _s = state;
        }

        private Vessel V => _s?.Vessel;

        // ==================== IDENTITY & HEALTH ====================
        [MASProxy(Immutable = true)]
        public double Available() => 1.0;

        [MASProxy(Immutable = true)]
        public string Version() => "0.1.0";

        // ==================== BOEING 737 MCP / SSA-AFDS ====================
        public double McpCourse() => _s.Afds.CourseDeg;
        public double McpIas() => _s.Afds.MachMode ? _s.Afds.MachTarget : _s.Afds.IasTargetMs;
        public double McpMachMode() => _s.Afds.MachMode ? 1.0 : 0.0;
        public double McpHdg() => _s.Afds.SelectedHeading;
        public double McpAlt() => _s.Afds.AltTargetM;
        public double McpVs() => _s.Afds.VsTargetMs;

        public double AfdsFdOn() => _s.Afds.FdOn ? 1.0 : 0.0;
        public double AfdsAtArm() => _s.Afds.AtArm ? 1.0 : 0.0;
        public double AfdsCmdA() => _s.Afds.CmdA ? 1.0 : 0.0;
        public double AfdsCws() => _s.Afds.CwsOn ? 1.0 : 0.0;
        public double AfdsOrbMj() => _s.Afds.OrbMode ? 1.0 : 0.0;
        public double AfdsDisengaged() => _s.Afds.ApDisengagedBar ? 1.0 : 0.0;
        public double AfdsAppActive() => _s.Afds.AppArmed ? 1.0 : 0.0;
        public double AfdsLocActive() => (_s.Afds.RollMode == AfdsRollMode.VorLoc || _s.Afds.LocArmed) ? 1.0 : 0.0;
        public double AfdsHdgActive() => _s.Afds.RollMode == AfdsRollMode.HdgSel ? 1.0 : 0.0;
        public double AfdsLnavActive() => _s.Afds.RollMode == AfdsRollMode.Lnav ? 1.0 : 0.0;
        public double AfdsVnavActive() => _s.Afds.VnavSelected ? 1 : 0;
        public double AfdsResumeRequired() => _s.Afds.CanResume ? 1 : 0;
        public double AfdsWaiting() => _s.Afds.CmdA ? 0 : 1;
        public double AfdsLocWaiting() => _s.Afds.RollMode == AfdsRollMode.VorLoc ? AfdsWaiting() : 1;
        public double AfdsAppWaiting() => _s.Afds.OnGlide ? AfdsWaiting() : 1;
        public double AfdsVnavWaiting() => _s.Afds.Vnav.Valid ? AfdsWaiting() : 1;
        public double AfdsCommandedCourse() => _s.Afds.CommandedCourseDeg;
        public double AfdsAltActive() => _s.Afds.PitchMode == AfdsPitchMode.AltHld ? 1.0 : 0.0;
        public double AfdsLvlChgActive() => _s.Afds.PitchMode == AfdsPitchMode.LvlChg ? 1.0 : 0.0;
        public double AfdsVsActive() => _s.Afds.PitchMode == AfdsPitchMode.Vs ? 1.0 : 0.0;
        public double AfdsVsPreset() => _s.Afds.VsPreset ? 1 : 0;
        public double AfdsVsWaiting() => _s.Afds.VsPreset ? 1 : AfdsWaiting();
        public double AfdsCanSpdIntv() => _s.Afds.CanSpeedIntervene && _s.Afds.Vnav.CurrentRoute ? 1 : 0;
        public double AfdsCanAltIntv() => _s.Afds.CanAltitudeIntervene && _s.Afds.Vnav.CurrentRoute ? 1 : 0;
        public double AfdsSpdIntv() => _s.Afds.SpeedIntervention ? 1 : 0;
        public double AfdsAltIntv() => _s.Afds.AltitudeIntervention ? 1 : 0;
        public double McpPressSpdIntv() => _s.Afds.PressSpdIntv() ? 1 : 0;
        public double McpPressAltIntv() => _s.Afds.PressAltIntv() ? 1 : 0;
        public double AfdsSpeedActive() => _s.Afds.AtMode == AfdsAtMode.Speed ? 1.0 : 0.0;
        public double AfdsN1Active() => _s.Afds.AtMode == AfdsAtMode.N1 ? 1.0 : 0.0;
        public double AfdsAaAvailable() => _s.Afds.AtmosphereAutopilotAvailable ? 1.0 : 0.0;

        public double FdPitchErr() => _s.Afds.FdPitchErrDeg;
        public double FdBankErr() => _s.Afds.FdBankErrDeg;

        public string FmaAt() => _s.Afds.GetFmaAtLabel();
        public string FmaRoll() => _s.Afds.GetFmaRollLabel();
        public string FmaPitch() => _s.Afds.GetFmaPitchLabel();
        public string FmaStatus() => _s.Afds.GetFmaStatusLabel();

        // MCP Physical Button & Knob Actions
        public double McpToggleFd() { _s.Afds.ToggleFd(); return _s.Afds.FdOn ? 1.0 : 0.0; }
        public double McpToggleAtArm() { _s.Afds.ToggleAtArm(); return _s.Afds.AtArm ? 1.0 : 0.0; }
        public double McpPressN1() { _s.Afds.PressN1(); return 1.0; }
        public double McpPressSpeed() { _s.Afds.PressSpeed(); return 1.0; }
        public double McpToggleMach() { _s.Afds.ToggleMachMode(V, _s.IasMs); return _s.Afds.MachMode ? 1.0 : 0.0; }
        public double McpPressHdgSel() { _s.Afds.PressHdgSel(V); return 1.0; }
        public double McpPressVnav() { _s.Afds.PressVnav(); return AfdsVnavActive(); }
        public double McpResume() => _s.Afds.ResumeVnav() ? 1 : 0;
        public double McpPressLnav() { _s.Afds.PressLnav(); return 1.0; }
        public double McpPressVorLoc() { _s.Afds.PressVorLoc(); return 1.0; }
        public double McpPressApp() { _s.Afds.PressApp(_s.Runway); return 1.0; }
        public double McpPressAltHld() { _s.Afds.PressAltHld(V); return 1.0; }
        public double McpPressLvlChg() { _s.Afds.PressLvlChg(); return 1.0; }
        public double McpPressVs() { _s.Afds.PressVs(V); return 1.0; }
        // CMD A / CMD B: one autopilot, two engage channels (pressing the other channel while engaged transfers to it).
        public double McpPressCmdA()
        {
            if (_s.Afds.CmdA && _s.Afds.CmdChannelB) { _s.Afds.CmdChannelB = false; return 1.0; }
            _s.Afds.CmdChannelB = false; _s.Afds.PressCmdA(V); return 1.0;
        }
        public double McpPressCmdB()
        {
            if (_s.Afds.CmdA && !_s.Afds.CmdChannelB) { _s.Afds.CmdChannelB = true; return 1.0; }
            _s.Afds.CmdChannelB = true; _s.Afds.PressCmdA(V); return 1.0;
        }
        public double AfdsCmdALit() => _s.Afds.CmdA && !_s.Afds.CmdChannelB ? 1.0 : 0.0;
        public double AfdsCmdBLit() => _s.Afds.CmdA && _s.Afds.CmdChannelB ? 1.0 : 0.0;

        // MCP readout windows (amber 7-segment TEXT_LABELs). Blank without bus power; 8s during the lamp test;
        // The V/S window also shows the pilot preset before engagement.
        private bool McpPowered => _s.Ovh == null || _s.Ovh.PoweredBus;
        private static string Deg3(double d) { int v = ((int)Math.Round(d)) % 360; if (v < 0) v += 360; return v.ToString("000"); }
        public string McpWinCrs() => !McpPowered ? "" : _s.LampTestActive ? "888" : Deg3(_s.Afds.CourseDeg);
        public double McpBankIndex() => _s.Afds.BankIndex;
        public double McpBumpBank(double direction) { _s.Afds.StepBank(direction); return McpBankIndex(); }
        public double McpBankAuto() { _s.Afds.SetBank(0); return McpBankIndex(); }
        public string McpWinBank() => !McpPowered ? "" : _s.LampTestActive ? "888" : _s.Afds.BankWindow;
        public string McpWinHdg() => !McpPowered ? "" : _s.LampTestActive ? "888" : _s.Afds.SelectedHeading.ToString("000");
        public string McpWinIas()
        {
            if (!McpPowered) return "";
            if (_s.LampTestActive) return "8888";
            if (_s.Afds.MachMode)
            {
                double m = _s.Afds.MachTarget;
                return m < 0.995 ? "." + ((int)Math.Round(m * 100.0)).ToString("00") : m.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            }
            return ((int)Math.Round(_s.Afds.IasTargetMs)).ToString();
        }
        public string McpWinAlt() => !McpPowered ? "" : _s.LampTestActive ? "88888" : ((int)Math.Round(_s.Afds.AltTargetM)).ToString();
        public string McpWinVs()
        {
            if (!McpPowered) return "";
            if (_s.LampTestActive) return "+8888";
            if (!_s.Afds.VsPreset && _s.Afds.PitchMode != AfdsPitchMode.Vs) return "";
            double v = _s.Afds.VsTargetMs;
            if (Math.Abs(v) < 0.05) return "0";
            return (v > 0 ? "+" : "-") + Math.Abs(v).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }
        public double McpPressCws() { _s.Afds.PressCws(); return 1.0; }
        public double McpPressOrbMj() { _s.Afds.PressOrbMj(V); return 1.0; }
        public double McpDisengageBar()
        {
            _s.Entry.Exit("AP DISC");
            _s.Afds.PressDisengageBar(V);
            // MCP priority (2026-12-11): the MCP disengage bar also stops every MechJeb program
            if (_s.Afds.ApDisengagedBar) _s.Efb.MechJeb.StopAll();
            _s.Gpws.AckApDisconnect();   // second push silences the A/P disconnect wailer
            return 1.0;
        }
        public double TriggerToGa() { _s.Afds.TriggerToGa(V); return 1.0; }

        public double McpBumpCourse(double d) { _s.Afds.BumpCourse(d); return _s.Afds.CourseDeg; }
        // An isolated detent is fine. Repeated clicks accelerate only on the same knob
        // in the same direction. No keyboard modifiers that could move the KSP throttle.
        private int _detent, _repeats;
        private float _lastClick;
        private double StepSize(int knob, double d)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            int direction = knob * Math.Sign(d);
            _repeats = direction == _detent && now-_lastClick < .42f ? Math.Min(5,_repeats+1) : 0;
            _detent = direction;
            _lastClick = now;
            return d * (_repeats < 2 ? .2 : _repeats < 5 ? 1 : 4);
        }
        public double McpBumpSpeed(double d) { _s.Afds.BumpSpeed(StepSize(_s.Afds.MachMode ? 3 : 1,d)); return McpIas(); }
        public double McpBumpHdg(double d)
        {
            _s.Afds.BumpHdg(d);
            LogHeading();
            return McpHdg();
        }
        public double McpBumpAlt(double d) { _s.Afds.BumpAlt(StepSize(2,d)); return _s.Afds.AltTargetM; }
        public double McpBumpVs(double d) { _s.Afds.BumpVs(d); return _s.Afds.VsTargetMs; }

        public double McpSyncCourse() { _s.Afds.SyncCourse(_s.Runway); return 1.0; }
        public double McpSyncSpeed() { _s.Afds.SyncIas(V, _s.IasMs); return 1.0; }
        public double McpSyncHdg() { _s.Afds.SyncHdg(V); LogHeading(); return 1.0; }
        private void LogHeading()
        {
            if (V != null)
                UnityEngine.Debug.Log($"[SSA HDG] MCP vessel={V.GetInstanceID()} selected={_s.Afds.SelectedHeading:000} mode={_s.Afds.RollMode}");
        }
        public double McpSyncAlt() { _s.Afds.SyncAlt(V); return 1.0; }

        // ==================== ILS / RUNWAY / TRAJECTORIES ====================
        public string RwyShortId() => _s.Runway.ActiveTuned ? _s.Runway.ActiveRunway.ShortId : "-----";
        public string RwyIdent() => _s.Runway.ActiveTuned ? _s.Runway.ActiveRunway.Ident : "----";
        public string RwyName() => _s.Runway.ActiveTuned ? _s.Runway.ActiveRunway.DisplayName : "NO STATION";
        public string RwyStbyId() => _s.Runway.StandbyTuned ? _s.Runway.StandbyRunway.ShortId : "-----";
        public double RwyFreq() => _s.Runway.ActiveFreqMHz;
        public double RwyStbyFreq() => _s.Runway.StandbyFreqMHz;
        public double RwyHeading() => _s.Runway.ActiveRunway.HeadingDeg;
        public double IlsGsAngle() => _s.Runway.SelectedGsDeg;
        public double IlsSignalValid() => _s.Runway.SignalValid ? 1.0 : 0.0;
        public double IlsLocValid() => _s.Runway.LocValid ? 1.0 : 0.0;
        public double IlsGsValid() => _s.Runway.GsValid ? 1.0 : 0.0;
        public double IlsDmeKm() => _s.Runway.DmeKm;
        public double IlsBearing() => _s.Runway.BearingToGsDeg;
        public double IlsLocErrDeg() => _s.Runway.LocErrorDeg;
        public double IlsLocDots() => _s.Runway.LocDots;
        public double IlsGsErrDeg() => _s.Runway.GsErrorDeg;
        public double IlsGsDots() => _s.Runway.GsDots;
        public double IlsAlongKm() => _s.Runway.AlongTrackKm;
        public double IlsCrossKm() => _s.Runway.CrossTrackKm;

        public double TrajValid() => _s.Runway.TrajValid ? 1.0 : 0.0;
        public double TrajDownrangeKm() => _s.Runway.TrajDownrangeKm;
        public double TrajCrossrangeKm() => _s.Runway.TrajCrossrangeKm;
        public double TrajImpactTime() => _s.Runway.TrajImpactTimeSec;

        public double SelectRunway(double idx) { _s.Runway.SelectPreset((int)idx); return _s.Runway.ActiveIndex; }
        public double SelectStbyRunway(double idx) { _s.Runway.SelectStandbyPreset((int)idx); return _s.Runway.StandbyIndex; }
        public double SwapNavRadio() { _s.Runway.SwapActiveStandby(); return _s.Runway.ActiveFreqMHz; }
        public double TransferNavRadio() => McpPowered ? SwapNavRadio() : _s.Runway.ActiveFreqMHz;
        public double StepNavRadio(double outer, double dir)
        {
            if (McpPowered) _s.Runway.StepStandby(outer > 0, Math.Sign(dir));
            return _s.Runway.StandbyFreqMHz;
        }

        public string NavWindow(double active) => !McpPowered ? "" : _s.LampTestActive ? "888.88" :
            (active > 0 ? _s.Runway.ActiveFreqMHz : _s.Runway.StandbyFreqMHz).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        public double FlapLevel() => _s.Ovh.FlapLevel;
        public double StepFlaps(double dir) { _s.Ovh.StepFlaps(Math.Sign(dir)); return FlapLevel(); }
        // Cutoff levers 1 / 2 / 3 -> engine group index 0 / 1 / 2 (left / centre / right). Empty group: lever stays at CUTOFF, inert.
        public double CutoffIdle(double group) => _s.Ovh.EngineGroupIgnited((int)group) ? 1 : 0;
        public double ToggleCutoff(double group) { _s.Ovh.ToggleEngineGroup((int)group); return CutoffIdle(group); }

        public double CyclePfdReference() { SSAFlightDisplayState.CycleReference(V); return 1; }
        public double CyclePfdAux(double side) { _s.DisplayFlight.CycleAux(Side(side)); return 1; }
        public double RecallCas() { _s.DisplayCas.Recall(); _s.Ovh.RecallSixPack(); return 1; }
        public string LifeSupportLine(double index) => _s.LifeSupport.Line((int)index);
        public double LifeKey(double key) => _s.LifeSupport.Key((int)key);
        public double PfdBaro(double side) => _s.PfdBaroHpa[side > 0 ? 1 : 0];
        public double PfdBaroStd(double side) => PfdBaro(side) == 1013.25 ? 1 : 0;
        public double SetPfdBaro(double side, double step)
        {
            int index = side > 0 ? 1 : 0;
            if (McpPowered)
                _s.PfdBaroHpa[index] = step == 0 ? 1013.25 : Math.Max(940, Math.Min(1060, PfdBaro(side) + Math.Sign(step)));
            return _s.PfdBaroHpa[index];
        }
        public double PfdAltitude(double side) => _s.Vessel.altitude + (PfdBaro(side) - 1013.25) * 8.43;

        public double AutobrakePosition() => _s.Autobrake.Position;
        public double StepAutobrake(double dir) { _s.Autobrake.SelectStep(Math.Sign(dir)); return AutobrakePosition(); }
        public double AutobrakeDisarmLit() => McpPowered && _s.Autobrake.Available &&
            (_s.Autobrake.Disarmed || _s.LampTestActive) ? 1 : 0;

        public double DockOverlay() => _s.DockOverlay ? 1 : 0;
        public double ToggleDockOverlay()
        {
            if (McpPowered) _s.DockOverlay = !_s.DockOverlay;
            return DockOverlay();
        }
        public double DockPortTarget() => _s.Vessel.targetObject is ModuleDockingNode ? 1 : 0;
        public double SetGlideSlope(double deg) { _s.Runway.SetGlideSlope(deg); return _s.Runway.SelectedGsDeg; }
        public double CycleGlideSlope() { _s.Runway.CycleGlideSlope(); return _s.Runway.SelectedGsDeg; }

        // ==================== AERO / THERMAL / ADAPTIVE EICAS ====================
        public double RadarAlt() => _s.RadarAltM;
        public double AoA() => _s.AoADeg;
        public double Sideslip() => _s.SideslipDeg;
        public double Ias() => _s.IasMs;
        public double Mach() => _s.Mach;
        public double DynPressKpa() => _s.DynPressKpa;
        public double StallFrac() => _s.StallFraction;
        public double PeakSkinHeat() => _s.PeakSkinHeatFrac;
        public double PeakIntHeat() => _s.PeakIntHeatFrac;
        public double GForce() => _s.GForce;
        public double ThrustPct() => _s.TotalThrustPct;
        public double Twr() => _s.CurrentTwr;
        public string EngineMode() => _s.EngineModeLabel;

        // Dynamic Resource Auto-Scanner Slots (0..7)
        public double ResCount() => _s.ActiveResources.Count;
        public string ResLabel(double idx)
        {
            int i = (int)idx;
            return (i >= 0 && i < _s.ActiveResources.Count) ? _s.ActiveResources[i].ShortLabel : "";
        }
        public double ResFrac(double idx)
        {
            int i = (int)idx;
            return (i >= 0 && i < _s.ActiveResources.Count) ? _s.ActiveResources[i].Fraction : 0.0;
        }
        public double ResPct(double idx) => ResFrac(idx) * 100.0;
        public double ResExists(double idx) => ((int)idx >= 0 && (int)idx < _s.ActiveResources.Count) ? 1.0 : 0.0;

        // ==================== CAS ALERTS & MASTER WARN/CAUT ====================
        public double MasterWarn() => _s.HasMasterWarn ? 1.0 : 0.0;
        public double MasterCaut() => _s.HasMasterCaut ? 1.0 : 0.0;
        public double AckMasterWarn() { if (_s.Ovh != null) _s.Ovh.AckFireWarn(); else _s.MasterWarnAck = true; return 0.0; }
        public double AckMasterCaut() { if (_s.Ovh != null) _s.Ovh.AckMasterCaut(); else _s.MasterCautAck = true; return 0.0; }

        // ==================== P7 GLARESHIELD: FIRE WARN / MASTER CAUTION / SIX-PACKS / GEAR LIGHTS ====================
        public double FireWarnLit() => _s.Ovh != null && _s.Ovh.FireWarnLit ? 1.0 : 0.0;
        public double MasterCautLit() => _s.Ovh != null && _s.Ovh.MasterCautLit ? 1.0 : 0.0;
        public double FireBell() => _s.Ovh != null && _s.Ovh.FireBell ? 1.0 : 0.0;
        public double SixPack(string key) => _s.Ovh != null && _s.Ovh.SixPackLit(key) ? 1.0 : 0.0;
        public double RecallSixPack() { _s.Ovh?.RecallSixPack(); return 1.0; }
        public double GearLamp(double i) => _s.Ovh != null && _s.Ovh.GearLamp((int)i) ? 1.0 : 0.0;
        public double ToggleLampTest() { _s.LampTestActive = !_s.LampTestActive; return _s.LampTestActive ? 1.0 : 0.0; }
        public double LampTest() => _s.LampTestActive ? 1.0 : 0.0;

        public string CasText(double idx)
        {
            int i = (int)idx;
            return (i >= 0 && i < _s.CasAlerts.Count) ? _s.CasAlerts[i].Message : "";
        }
        public double CasSeverity(double idx)
        {
            int i = (int)idx;
            return (i >= 0 && i < _s.CasAlerts.Count) ? _s.CasAlerts[i].Severity : -1.0;
        }

        // ==================== UNIFIED 6-DOF DOCKING ====================
        public double DockHasTarget() => _s.DockHasTarget ? 1.0 : 0.0;
        public double DockDistZ() => _s.DockDistZ;
        public double DockVelZ() => _s.DockVelZ;
        public double DockOffsetX() => _s.DockOffsetX;
        public double DockOffsetY() => _s.DockOffsetY;
        public double DockVelX() => _s.DockVelX;
        public double DockVelY() => _s.DockVelY;
        public double DockPitchErr() => _s.DockPitchErrDeg;
        public double DockYawErr() => _s.DockYawErrDeg;
        public double DockRollErr() => _s.DockRollErrDeg;
        public string DockRefName() => _s.DockRefName;
        public string DockTargetName() => _s.DockTargetName;
        public double DockControlFromPort() { _s.ControlFromDockPort(); return 1.0; }
        public double DockCycleTargetPort() { _s.CycleTargetDockPort(); return 1.0; }
        public double DockUndock() { _s.UndockActivePort(); return 1.0; }

        // ==================== EFIS / DISPLAYS / DIMMERS ====================
        public double HudBrt() => _s.HudBrightness;
        public double BumpHudBrt(double d) { _s.HudBrightness = Mathf.Clamp((float)(_s.HudBrightness + d), 0.15f, 1.0f); return _s.HudBrightness; }

        public double NdRangeKm() => _s.NdRangeKmFor(_s.NdRangeIndex);
        private static int Side(double side) => side >= 0.5 ? 1 : 0;
        public double NdRangeIdx(double side) => _s.Efb?.OnMap(Side(side))==true ? _s.Efb.NdMaps[Side(side)].Zoom : _s.NdRangeIdx[Side(side)];
        public double NdRangeKmSide(double side) => _s.NdRangeKmFor(_s.NdRangeIdx[Side(side)]);
        /// <summary>EFIS RANGE knob: 5 .. 640 km, then GLOBAL (index 8).</summary>
        public double BumpNdRangeSide(double side, double step)
        {
            int i = Side(side);
            if(_s.Efb?.OnMap(i)==true)
            {
                var map=_s.Efb.NdMaps[i];map.Step(Math.Sign(step));return SSAGroundMap.Ranges[map.Zoom]*.001;
            }
            _s.NdRangeIdx[i] = Mathf.Clamp(_s.NdRangeIdx[i] + Math.Sign(step), 0, SSAVesselState.NdGlobalIndex);
            return _s.NdRangeKmFor(_s.NdRangeIdx[i]);
        }

        // ==================== ND: EFIS map keys + DU softkeys (per side) ====================
        /// <summary>EFIS map key (momentary, no light): bit 1 STA, 2 WPT, 4 ARPT, 8 DATA, 16 POS. Shown in green on the ND.</summary>
        public double NdToggleOverlay(double side, double bit)
        {
            int i = Side(side), b = (int)bit & 31;
            _s.NdOverlays[i] ^= b;
            return (_s.NdOverlays[i] & b) != 0 ? 1.0 : 0.0;
        }
        public double NdOverlayOn(double side, double bit) => (_s.NdOverlays[Side(side)] & (int)bit) != 0 ? 1.0 : 0.0;
        public double NdToggleTerr(double side)
        {
            int i=Side(side);
            if (_s.NdTerr[i] ^= true) _s.NdWx[i].Enabled=false;
            return _s.NdTerr[i] ? 1 : 0;
        }
        public double NdToggleWx(double side)
        {
            int i=Side(side);
            var wx=_s.NdWx[i];
            wx.Enabled=!wx.Enabled;
            if (wx.Enabled) _s.NdTerr[i]=false;
            return wx.Enabled ? 1 : 0;
        }
        public double NdWxOn(double side) => _s.NdWx[Side(side)].Enabled ? 1 : 0;
        public double NdWxKey(double side,double key)
        {
            int i=Side(side);
            if(_s.Efb?.OnMap(i)==true)
            {
                if((int)key==4){var g=_s.Efb.SampleAirport();g.Plan(g.Target);}
                else _s.Efb.NdMaps[i].Step((int)key==5?-1:1);
                return 1;
            }
            var wx=_s.NdWx[i];
            if (!wx.Enabled || _s.EfisMode[i]!=(int)SSANdMode.Map ||
                _s.NdRangeIdx[i]==SSAVesselState.NdGlobalIndex || _s.NdLastView[i]!=(int)SSANdView.Nav) return 0;
            wx.Key((int)key);
            return 1;
        }
        public double NdToggleVsd(double side)
        {
            int i=Side(side);
            if(_s.Efb?.OnMap(i)==true)return (_s.Efb.NdMaps[i].Fit^=true)?1:0;
            return (_s.NdVsd[i]^=true)?1:0;
        }
        public double NdTerrOn(double side) => _s.NdTerr[Side(side)] ? 1.0 : 0.0;
        public double NdVsdOn(double side) => _s.NdVsd[Side(side)] ? 1.0 : 0.0;
        /// <summary>ND F1 VIEW: AUTO -> NAV -> ORB -> TRACK -> AUTO.</summary>
        public double NdCycleView(double side)
        {
            int i = Side(side);
            if(_s.Efb?.OnMap(i)==true){_s.Efb.NdMaps[i].Active=false;return _s.NdView[i];}
            _s.NdView[i] = (_s.NdView[i] + 1) % 4;
            return _s.NdView[i];
        }
        /// <summary>ND F2 BODY: AUTO -> current body -> its moons -> its parent -> AUTO (manual centre body of the ORB view).</summary>
        public double NdCycleBody(double side)
        {
            int i = Side(side);
            if(_s.Efb?.MapAvailable==true && (_s.Efb.NdMaps[i].Active || _s.NdLastView[i]==(int)SSANdView.Nav))
            {
                var map=_s.Efb.NdMaps[i];
                if(map.Active){map.North=!map.North;map.Fit=false;}
                map.Active=true;
                return 1;
            }
            _s.NdBody[i] = SSANdDisplay.NextBody(V, _s.NdBody[i]);
            return _s.NdBody[i];
        }

        // ==================== EFIS CONTROL PANEL (per side) ====================
        public double EfisMode(double side) => _s.EfisMode[Side(side)];
        public string EfisModeLabel(double side)
        {
            switch (_s.EfisMode[Side(side)]) { case 0: return "APP"; case 1: return "VOR"; case 3: return "PLN"; default: return "MAP"; }
        }
        public double StepEfisMode(double side, double dir)
        {
            int i = Side(side);
            _s.EfisMode[i] = Mathf.Clamp(_s.EfisMode[i] + Math.Sign(dir), 0, 3);
            return _s.EfisMode[i];
        }
        public double EfisCtr(double side) => _s.EfisCtr[Side(side)] ? 1.0 : 0.0;
        public double ToggleEfisCtr(double side) { int i = Side(side); _s.EfisCtr[i] = !_s.EfisCtr[i]; return _s.EfisCtr[i] ? 1.0 : 0.0; }
        /// <summary>Minimums: RADIO = radar altitude (5 m steps, 0..300 m), BARO = barometric altitude (10 m steps, -300..5000 m).</summary>
        public double MinsBaro(double side) => _s.MinsBaro[Side(side)] ? 1.0 : 0.0;
        public double SetMinsBaro(double side, double baro)
        {
            int i = Side(side);
            bool b = baro > 0.5;
            if (b != _s.MinsBaro[i]) { _s.MinsBaro[i] = b; _s.MinsM[i] = b ? 100 : 60; }
            return b ? 1.0 : 0.0;
        }
        public double BumpMins(double side, double dir)
        {
            int i = Side(side);
            _s.MinsM[i] = _s.MinsBaro[i] ? Math.Max(-300, Math.Min(5000, _s.MinsM[i] + Math.Sign(dir) * 10))
                                         : Math.Max(0, Math.Min(300, _s.MinsM[i] + Math.Sign(dir) * 5));
            return _s.MinsM[i];
        }
        public double MinsM(double side) => _s.MinsM[Side(side)];
        /// <summary>1 when the aircraft is at or below the selected minimums (descending through it on approach).</summary>
        public double MinsReached(double side)
        {
            int i = Side(side);
            if (V == null || V.LandedOrSplashed) return 0;
            if (!_s.MinsBaro[i] && (_s.MinsM[i] <= 0 || V.radarAltitude < 0)) return 0;
            double alt = _s.MinsBaro[i] ? V.altitude + _s.BaroOffsetM(i) : V.radarAltitude;
            return alt <= _s.MinsM[i] && V.verticalSpeed < 0 ? 1.0 : 0.0;
        }

        // ==================== HUD (per side) ====================
        public double HudBrtSide(double side) => _s.HudBrt[Side(side)];
        public double BumpHudBrtSide(double side, double d)
        {
            int i = Side(side);
            _s.HudBrt[i] = Math.Max(0.1, Math.Min(1.0, _s.HudBrt[i] + d));
            return _s.HudBrt[i];
        }
        /// <summary>HUD MODE key of each combiner: AUTO -> ATM -> ORB -> DCLT (S4).</summary>
        public double CycleHudModeSide(double side)
        {
            int i = Side(side);
            _s.HudModeSide[i] = (_s.HudModeSide[i] + 1) % 4;
            _s.HudModeChanged[i] = Time.realtimeSinceStartup;
            return _s.HudModeSide[i];
        }
        public double HudModeSide(double side) => _s.HudModeSide[Side(side)];
        public double HudStowCmd(double side) => _s.HudStowed[Side(side)] ? 1.0 : 0.0;
        public double ToggleHudStow(double side)
        {
            int i = Side(side);
            _s.HudStowed[i] = !_s.HudStowed[i];
            _s.HudStowChanged[i] = Planetarium.GetUniversalTime();
            return _s.HudStowed[i] ? 1.0 : 0.0;
        }
        /// <summary>Symbology only while powered and the combiner is locked down (1.3 s after the deploy command).</summary>
        public double HudScreenOn(double side)
        {
            int i = Side(side);
            if (!_s.Ovh.HudPower || _s.HudStowed[i]) return 0;
            return Planetarium.GetUniversalTime() - _s.HudStowChanged[i] > 1.3 ? 1.0 : 0.0;
        }

        public double NdRenderMsAvg() => _s.NdRenderMsAvg;
        public double NdRenderMsMax() => _s.NdRenderMsMax;
        public double BumpNdRange(double step)
        {
            _s.NdRangeIndex = Mathf.Clamp(_s.NdRangeIndex + (int)step, 0, SSAVesselState.NdGlobalIndex);
            return _s.NdRangeKmFor(_s.NdRangeIndex);
        }

        public double DimPanel() => _s.DimPanel;
        public double DimFlood() => _s.DimFlood;
        public double DimAft() => _s.DimAft;
        public double DimMid() => _s.DimMid;
        public double BumpDimPanel(double d) { _s.DimPanel = Mathf.Clamp((float)(_s.DimPanel + d), 0f, 1f); return _s.DimPanel; }
        public double BumpDimFlood(double d) { _s.DimFlood = Mathf.Clamp((float)(_s.DimFlood + d), 0f, 1f); return _s.DimFlood; }
        public double BumpDimAft(double d) { _s.DimAft = Mathf.Clamp((float)(_s.DimAft + d), 0f, 1f); return _s.DimAft; }
        public double BumpDimMid(double d) { _s.DimMid = Mathf.Clamp((float)(_s.DimMid + d), 0f, 1f); return _s.DimMid; }

        // ==================== OVERHEAD & PEDESTAL HARDWARE ====================
        public double EnginesActive() => _s.EnginesActive ? 1.0 : 0.0;
        public double GimbalLocked() => _s.GimbalLocked ? 1.0 : 0.0;
        public double RadiatorsOut() => _s.RadiatorsDeployed ? 1.0 : 0.0;
        public double CargoBayOpen() => _s.CargoBaysOpen ? 1.0 : 0.0;
        public double AntennasOut() => _s.AntennasDeployed ? 1.0 : 0.0;
        public double SolarOut() => _s.SolarDeployed ? 1.0 : 0.0;
        public double FuelCellsOn() => _s.FuelCellsActive ? 1.0 : 0.0;
        public double AirbrakesOut() => _s.AirbrakesDeployed ? 1.0 : 0.0;
        public double ChutesActive() => _s.ChutesArmedOrDeployed ? 1.0 : 0.0;
        public double StageArmed() => _s.StageArmed ? 1.0 : 0.0;

        public double ToggleCargoBays() { _s.ToggleCargoBays(); return 1.0; }
        public double ToggleRadiators() { _s.ToggleRadiators(); return 1.0; }
        public double ToggleAntennas() { _s.ToggleAntennas(); return 1.0; }
        public double ToggleSolar() { _s.ToggleSolar(); return 1.0; }
        public double ToggleFuelCells() { _s.ToggleFuelCells(); return 1.0; }
        public double ToggleEngines() { _s.ToggleEngines(); return 1.0; }
        public double ToggleEngineMode() { _s.ToggleEngineMode(); return 1.0; }
        public double ToggleGimbalLock() { _s.ToggleGimbalLock(); return 1.0; }
        public double ToggleAirbrakes() { _s.ToggleAirbrakes(); return 1.0; }
        public double DeployChutes() => _s.DeployChutes();
        // ---- PARACHUTE panel (SSADragChutes.cs); keys and guards go through OvhPress ----
        /// <summary>Key legend 0..1: DragArm, DragDeploy, DragJett, MainDeploy, MainOpen.</summary>
        public double ChuteLamp(string id) => _s.Ovh.ChuteLamp(id);
        /// <summary>Guard open: 0 = MAIN ARM, 1 = MAIN CUT.</summary>
        public double ChuteGuard(double i) => ((int)i == 0 ? _s.Ovh.Chutes.ArmGuard : _s.Ovh.Chutes.CutGuard) ? 1.0 : 0.0;
        public double ChuteBat(double i) => ((int)i == 0 ? _s.Ovh.Chutes.Armed : _s.Ovh.Chutes.CutBat) ? 1.0 : 0.0;
        /// <summary>Windows: 0 left, 1 right drag chute, 2 main parachutes, 3 opening altitude, 4 expected rate of descent.</summary>
        public string ChuteText(double i) => _s.Ovh.ChuteText((int)i);
        public double ChuteColor(double i, double channel) => _s.Ovh.ChuteColor((int)i, (int)channel);
        public double ChuteAltitudeStep(double direction) => _s.Ovh.StepOpenAltitude(Math.Sign(direction));
        public double ChuteAltitudeKnob() => _s.Ovh.OpenAltitudeKnob;

        public double ToggleStageArm() { _s.StageArmed = !_s.StageArmed; return _s.StageArmed ? 1.0 : 0.0; }
        public double FireStage() { _s.TriggerStageIfArmed(); return 1.0; }
        public double ResetTrim()
        {
            if (V != null) V.ctrlState.ResetTrim();
            return 1.0;
        }
        public double TogglePrecisionRcs()
        {
            if (FlightInputHandler.fetch != null)
                FlightInputHandler.fetch.precisionMode = !FlightInputHandler.fetch.precisionMode;
            return (FlightInputHandler.fetch != null && FlightInputHandler.fetch.precisionMode) ? 1.0 : 0.0;
        }

        // ==================== CDU SCRATCHPAD NUMERIC KEYPAD ====================
        // --- P5 overhead panel (SSAOverheadSystems.cs) ---
        public double OvhPress(string id) => _s.Ovh.Press(id);
        public double OvhOn(string id) => _s.Ovh.IsOnLit(id) ? 1.0 : 0.0;
        public double OvhOff(string id) => _s.Ovh.IsOffLit(id) ? 1.0 : 0.0;
        public double OvhFault(string id) => _s.Ovh.IsFaultLit(id) ? 1.0 : 0.0;
        public double OvhToggle(string id) => _s.Ovh.TogglePos(id) ? 1.0 : 0.0;
        public double Ann(string key) => _s.Ovh.Ann(key) ? 1.0 : 0.0;
        public double OvhKnob(string id) => _s.Ovh.KnobAngle(id);
        public double OvhKnobStep(string id, double dir) => _s.Ovh.KnobStep(id, dir);
        /// <summary>Detent knob as a 0..1 fraction (sidewall MAP / CHART dimmers: OFF = 0, BRT = 1).</summary>
        public double OvhKnobFrac(string id) => _s.Ovh.KnobFraction(id);
        /// <summary>Overhead MAP / CHART light level 0..1 = sidewall LIGHTS dimmer (STORM = full). On/off stays the overhead switch.</summary>
        public double OvhLightLevel(string light)
        {
            if (_s.Ovh.IntLight("Sw_Storm")) return 1.0;
            switch (light)
            {
                case "MapL": return _s.Ovh.KnobFraction("Knob_SwMapL");
                case "MapR": return _s.Ovh.KnobFraction("Knob_SwMapR");
                default: return Math.Max(_s.Ovh.KnobFraction("Knob_SwChart"), _s.Ovh.KnobFraction("Knob_SwChartR"));
            }
        }
        public double OvhGauge(string id) => _s.Ovh.Gauge(id);
        public double SpcTalkback(string id) => _s.Ovh.Talkback(id);
        /// <summary>Pitch trim -1 (nose down) .. +1 (nose up) for the stab trim wheels / indicator.</summary>
        public double TrimPos() => FlightInputHandler.state != null ? FlightInputHandler.state.pitchTrim : 0.0;
        /// <summary>1 while the brakes action group is set (parking brake handle).</summary>
        public double BrakesOn() => _s.Vessel != null && _s.Vessel.ActionGroups[KSPActionGroup.Brakes] ? 1.0 : 0.0;
        public string SpcRcsQty() => _s.Ovh.RcsQtyLine();
        public double OvhDim(string id) => _s.Ovh.Dim(id);
        public double OvhIntLight(string id) => _s.Ovh.IntLight(id) ? 1.0 : 0.0;
        /// <summary>Glow of the hidden light lines 0..1.</summary>
        public double OvhAmbient() => SSACabinLight.Works ? Math.Sqrt(_s.Ovh.AmbientLight) : 0.0;
        /// <summary>Light_FwdFlood: only STORM, or FLOOD where the ambient light cannot be shown.</summary>
        public double OvhWhiteFlood() => _s.Ovh.WhiteFlood;
        public double OvhEmerLight() => _s.Ovh.EmergencyLight ? 1.0 : 0.0;
        public string OvhElec1() => _s.Ovh.ElecLine1();
        public string OvhElec2() => _s.Ovh.ElecLine2();
        public double CamPower() => _s.Ovh.CameraPower ? 1.0 : 0.0;
        public double CamIndex() => _s.Ovh.CameraIndex;
        public double CamCycle() => _s.Ovh.KnobIndex("Knob_BayCam") >= 3 ? _s.Ovh.KnobStep("Knob_BayCam", -3) : _s.Ovh.KnobStep("Knob_BayCam", 1);
        public double HudPower() => _s.Ovh.HudPower ? 1.0 : 0.0;
        /// <summary>Aural master-warning horn: active warning, not silenced by HORN CUT / acknowledge.</summary>
        // ---- S5 GPWS panel / aural ----
        /// <summary>GPWS panel lamp: BelowGs, Steep, Inop.</summary>
        public double GpwsLamp(string id) => _s.Gpws.Lamp(id) ? 1.0 : 0.0;
        /// <summary>Guarded INHIBIT switch 0 GEAR / 1 TERR / 2 RAAS: guard open (1/0).</summary>
        public double GpwsGuard(double i) { int k = (int)i; return k >= 0 && k < 3 && _s.Gpws.GuardOpen[k] ? 1.0 : 0.0; }
        /// <summary>Guarded INHIBIT switch bat: 1 = INHIBIT.</summary>
        public double GpwsInhibit(double i) { int k = (int)i; return k >= 0 && k < 3 && _s.Gpws.Inhibit[k] ? 1.0 : 0.0; }
        public string GpwsDebug() => _s.Gpws.DebugLine();
        public double WarnHorn() => (_s.HasMasterWarn && !_s.Ovh.HornCut) ? 1.0 : 0.0;

        public double OvhPowered() => _s.Ovh.PoweredBus ? 1.0 : 0.0;

        // ==================== EFB / MS-station touchscreens (S6) ====================
        // COLLIDER_ADVANCED: onClick EfbDown, onDrag EfbDrag, onRelease fc.SetPersistent(monitor, EfbUp) + softkey + zoom.
        private static int Efb(double screen) => Mathf.Clamp((int)Math.Round(screen), 0, SSAEfbScreen.Tablets - 1);
        public double EfbDown(double screen, double x, double y) { _s.Efb.Down(Efb(screen), x, y); return 1.0; }
        public double EfbDrag(double screen, double x, double y) { _s.Efb.Drag(Efb(screen), x, y); return 1.0; }
        public string EfbUp(double screen, double x, double y) => _s.Efb.Up(Efb(screen), x, y);
        public string EfbPage(double screen) => _s.Efb.PageName(Efb(screen));
        public double EfbSoftkey(double screen) => _s.Efb.TakeSoftkey(Efb(screen));
        public double EfbZoom(double screen) => _s.Efb.TakeZoom(Efb(screen));
        public double EfbCam(double screen, double slot) => _s.Efb.CameraInSlot(Efb(screen), (int)Math.Round(slot));
        public double EfbCamOn(double screen, double slot) => _s.Efb.CameraInSlot(Efb(screen), (int)Math.Round(slot)) >= 0 ? 1.0 : 0.0;
        public double EfbPowered() => _s.Ovh.PoweredBus ? 1.0 : 0.0;

        // --- Centre post ---
        public double PostVolume() => _s.Gpws.AuralVol;
        public double PostVolumeStep(double direction)
        {
            _s.Gpws.SetAuralVol(Math.Sign(direction));
            return PostVolume();
        }
        public double EntryCommand(double key) { _s.Entry.Command((int)key); return 1.0; }
        public double EntryLamp(double n) => _s.Entry.Lamp((int)n);
        public string EntryText(double n) => _s.Entry.Text((int)n);

        public double PostChr() { _s.Ovh.PostChr(); return 1.0; }
        public double PostEt() { _s.Ovh.PostEt(); return 1.0; }
        public double PostChrReset() { _s.Ovh.PostReset(); return 1.0; }
        public double PostClockMode() { _s.Ovh.PostMode(); return 1.0; }
        public string PostChronoLine() => _s.Ovh.ChronoLine();
        public double IsfdApp() { _s.Ovh.IsfdToggleApp(); return 1.0; }
        public double IsfdAppOn() => _s.Ovh.IsfdApp ? 1.0 : 0.0;
        public double IsfdHp() { _s.Ovh.IsfdToggleHp(); return 1.0; }
        public double IsfdBrt(double d) => _s.Ovh.IsfdBrightness(d);
        public double IsfdBrtVal() => _s.Ovh.IsfdBrt;
        public double IsfdBaro(double dir) { _s.Ovh.IsfdBaroStep(dir); return 1.0; }
        public double IsfdBaroStd() { _s.Ovh.IsfdBaroStd(); return 1.0; }
        public string IsfdBaroText() => _s.Ovh.IsfdBaroText();
        public double IsfdAlt() => _s.Ovh.IsfdAltitude;
        public double PostReentry() => (_s.LampTestActive || (_s.PeakSkinHeatFrac > 0.50 && _s.Vessel.mainBody != null && _s.Vessel.mainBody.atmosphere && _s.Vessel.altitude < _s.Vessel.mainBody.atmosphereDepth && _s.Vessel.srfSpeed > 800)) ? 1.0 : 0.0;
        public double PostMaxQ() => (_s.LampTestActive || _s.DynPressKpa > 30.0) ? 1.0 : 0.0;
        public double PostStall() => (_s.LampTestActive || _s.StallWarning || _s.Ovh.StallTestActive) ? 1.0 : 0.0;

        public string CduScratchpad() => _s.Fmc.Scratchpad;
        public double CduAppend(string ch)
        {
            return _s.Fmc.Append(ch);
        }
        public double CduClear() => _s.Fmc.Clear();
        public double CduExecFreq() => _s.Fmc.Exec();

        // ==================== Compact 737 FMC / CDU ====================
        public string FmcShow(string page) => _s.Fmc.Show(page);
        public string FmcLine(double line) => _s.Fmc.Line((int)Math.Round(line));
        public double FmcPrev() => _s.Fmc.Prev();
        public double FmcNext() => _s.Fmc.Next();
        public double FmcAppend(string value) => _s.Fmc.Append(value);
        public double FmcClear() => _s.Fmc.Clear();
        public double FmcDelete() => _s.Fmc.Delete();
        public double FmcExec() => _s.Fmc.Exec();
        public double FmcExecLit() => _s.Fmc.ExecLit();
        public double FmcLsk(double side, double row) => _s.Fmc.Lsk(side, row);
        public double FmcSelectStbyPreset(double index) => _s.Fmc.SetStandbyPreset(index);
        public double FmcActiveLeg() => _s.Fmc.ActiveLegIndex;
        public double FmcFixCount() => _s.Fmc.ActiveFixes.Count;
        public string FmcFixName(double index)
        {
            int i = (int)Math.Round(index);
            return i >= 0 && i < _s.Fmc.ActiveFixes.Count ? _s.Fmc.ActiveFixes[i].Name : "";
        }
        public double FmcFixLat(double index)
        {
            int i = (int)Math.Round(index);
            return i >= 0 && i < _s.Fmc.ActiveFixes.Count ? _s.Fmc.ActiveFixes[i].Latitude : 0.0;
        }
        public double FmcFixLon(double index)
        {
            int i = (int)Math.Round(index);
            return i >= 0 && i < _s.Fmc.ActiveFixes.Count ? _s.Fmc.ActiveFixes[i].Longitude : 0.0;
        }
        public double FmcFixAlt(double index)
        {
            int i = (int)Math.Round(index);
            return i >= 0 && i < _s.Fmc.ActiveFixes.Count ? _s.Fmc.ActiveFixes[i].AltitudeConstraintM : 0.0;
        }
        public double FmcDisplayedFixAlt(double index) => _s.Fmc.DisplayedFixAltitude(index);
        public double FmcDisplayedFixCount() => _s.Fmc.DisplayedFixCount;
    }
}
