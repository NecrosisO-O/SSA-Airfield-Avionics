using System;
using System.Collections;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        internal bool OwnsAirAxes => _aaSelected != null;
        internal void Transfer(Vessel v, string reason)
        {
            _restoreSas = _restoreFbw = false;
            Relinquish(v, reason);
        }

        private readonly object[] _lookup = new object[1];
        internal object AirManager(Vessel v)
        {
            if (!AtmosphereAutopilotAvailable) return null;
            object aa = _aaInstanceProp.GetValue(null, null);
            if (aa == null) return null;
            _lookup[0] = v;
            var modules = _aaGetVesselModules.Invoke(aa, _lookup) as IDictionary;
            return modules?[_tManager];
        }
        internal static bool AirRunning(object manager) => manager != null && GetActive(manager);
        internal static bool AirFbw(object manager)
        {
            if (!AirRunning(manager)) return false;
            object active = _activeController?.GetValue(manager);
            return active != null && active.GetType() == _tFbw && GetActive(active);
        }
        internal static void StopAir(object manager)
        {
            // TopModuleManager.OnDeactivate removes its OnAutopilotUpdate delegate.
            // Stopping StandardFlyByWire alone leaves the manager writing stale axes.
            if (AirRunning(manager)) SetActive(manager, false);
        }
        internal static bool StartFbw(object manager)
        {
            if (manager == null) return false;
            _selectAutopilot.Invoke(manager, new object[] { _tFbw });
            return AirFbw(manager);
        }
    }

    internal sealed partial class SSAEntryController
    {
        private readonly SSAVesselState _s;
        private Vessel V => _s.Vessel;
        private SSAAfdsController Af => _s.Afds;
        private SSAMechJeb Mj => _s.Efb.MechJeb;
        internal bool AaMaster => _s.Ovh.AaAllowed;
        internal bool MjActive { get; private set; }
        internal bool FbwActive => !Active && !MjActive && !Sas && AaMaster && (Af.ManagedFbw || (!Af.CwsOn && _fbw));
        internal bool YawAssisted => Active || MjActive || Sas || Af.OwnsAirAxes || Af.CwsOn ||
            SSAAfdsController.AirRunning(_manager);
        internal bool FbwFailed { get; private set; }
        internal bool Unexpected { get; private set; }
        internal string Notice { get; private set; } = "";
        internal bool Conflict => _conflictTime > 0;
        internal string ConflictDetail { get; private set; } = "";
        private bool Sas => V.ActionGroups[KSPActionGroup.SAS];
        private bool Vacuum => V.mainBody != null && (!V.mainBody.atmosphere || V.altitude >= V.mainBody.atmosphereDepth);
        private string _mjMode;
        private object _manager;
        private bool _fbw, _bound, _sawSas, _airFault;
        private double _noticeTime, _conflictTime, _disputed;
        private string _lastOwner = "";
        private Vector3 _expected;
        private bool _checkAxes;
        private float _lastTick;
        internal SSAEntryController(SSAVesselState state) { _s = state; }

        internal string Owner => Active ? "ENTRY" : MjActive ? "MJ" : Sas ? "SAS" :
            Af.CwsOn ? "CWS" : Af.CmdA && !Af.NeedAa ? "CMD ARM" : Af.CmdA ? (Af.CmdChannelB ? "CMD B" : "CMD A") :
            FbwActive ? "FBW" : SSAAfdsController.AirRunning(_manager) ? "AA" : "MAN";
        internal string AttitudeMode
        {
            get
            {
                if (MjActive) return string.IsNullOrEmpty(_mjMode) ? "ATTITUDE" : _mjMode;
                if (!Sas || V.Autopilot == null) return "";
                if (_s.Ovh.Lvlh) return "LVLH";
                switch (V.Autopilot.Mode)
                {
                    case VesselAutopilot.AutopilotMode.StabilityAssist: return "STABILITY";
                    case VesselAutopilot.AutopilotMode.Maneuver: return "NODE";
                    case VesselAutopilot.AutopilotMode.Antinormal: return "ANTI NORMAL";
                    case VesselAutopilot.AutopilotMode.RadialIn: return "RADIAL IN";
                    case VesselAutopilot.AutopilotMode.RadialOut: return "RADIAL OUT";
                    case VesselAutopilot.AutopilotMode.AntiTarget: return "ANTI TARGET";
                    default: return V.Autopilot.Mode.ToString().ToUpperInvariant();
                }
            }
        }
        private void Announce(string text, bool unexpected = false)
        {
            Notice = text;
            Unexpected = unexpected;
            _noticeTime = 6;
            if (!string.IsNullOrEmpty(text)) Debug.Log("[SSA FLT] " + text);
        }
        private void Dispute(string detail)
        {
            if (!Conflict || ConflictDetail != detail) Debug.LogWarning("[SSA FLT] CTL CONFLICT " + detail);
            _conflictTime = 6;
            ConflictDetail = detail;
        }
        private void SilenceAir(string reason)
        {
            if (Af.CmdA || Af.CwsOn || Af.OwnsAirAxes || Af.AutoThrust || Af.OrbMode) Af.Transfer(V, reason);
            SSAAfdsController.StopAir(_manager);
            _fbw = false;
            FbwFailed = false;
        }
        internal void IsolateAa()
        {
            _manager = Af.AirManager(V);
            if (!Active && !MjActive && !Sas) SilenceAir("AA ISOLATED");
            else SSAAfdsController.StopAir(_manager);
            _fbw = FbwFailed = false;
        }
        internal void ToggleSas()
        {
            if (V != FlightGlobals.ActiveVessel) return;
            bool on = !Sas;
            if (on)
            {
                Exit("SAS SELECTED");
                if (Mj.Driving(out _mjMode)) Mj.StopAll();
                _manager = Af.AirManager(V);
                SilenceAir("SAS SELECTED");
            }
            V.ActionGroups.SetGroup(KSPActionGroup.SAS, on);
            _sawSas = Sas;
            if (!on) Af.OrbMode = false;
        }
        internal void ToggleFbw()
        {
            if (V != FlightGlobals.ActiveVessel) return;
            _manager = Af.AirManager(V);
            if (!AaMaster || _manager == null || Vacuum)
            {
                Announce(!AaMaster ? "AA ISOLATED" : Vacuum ? "FBW IN VACUUM" : "AA UNAVAILABLE");
                return;
            }
            if (Af.SelectManualFbw(!Af.ManagedFbw)) return;
            if (SSAAfdsController.AirFbw(_manager) && !Af.CwsOn)
            {
                SSAAfdsController.StopAir(_manager);
                _fbw = FbwFailed = false;
                return;
            }
            if (Mj.Driving(out _mjMode)) Mj.StopAll();
            if (Mj.Driving(out _mjMode)) { Announce("MJ ACTIVE"); return; }
            Exit("FBW SELECTED");
            if (Af.CwsOn || Af.OrbMode || Af.OwnsAirAxes) Af.Transfer(V, "FBW SELECTED");
            if (Sas) V.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            MjActive = _sawSas = false;
            _fbw = SSAAfdsController.StartFbw(_manager);
            FbwFailed = !_fbw;
            if (!_fbw) { SSAAfdsController.StopAir(_manager); Announce("FBW FAILED"); }
        }

        // This runs before KSP dispatches OnAutopilotUpdate. MJ samples already written
        // axes in OnFlyByWire and deliberately ignores its own commands if they look manual.
        private void BeforeInput(FlightCtrlState input)
        {
            _checkAxes = false;
            if (V != FlightGlobals.ActiveVessel || V.packed) return;
            try
            {
                MjActive = Mj.Driving(out _mjMode);
                bool sas = Sas;
                if (MjActive)
                {
                    Exit("MJ ACTIVE");
                    SilenceAir("MECHJEB ACTIVE");
                }
                else if (sas && (!_sawSas || Active || SSAAfdsController.AirRunning(_manager)))
                {
                    Exit("SAS SELECTED");
                    if (Af.OwnsAirAxes || SSAAfdsController.AirRunning(_manager) || !_sawSas && Af.NeedAa)
                        SilenceAir("SAS SELECTED");
                }
                else if (Active || !AaMaster || Vacuum)
                {
                    if (SSAAfdsController.AirRunning(_manager))
                    {
                        SilenceAir(Active ? "ENTRY" : !AaMaster ? "AA ISOLATED" : "AA VACUUM");
                        if (Vacuum && !Active) Announce("FBW OFF - VACUUM");
                    }
                }
                _sawSas = sas;
                if (!sas) Af.OrbMode = false;
                if (Active && (Af.ApDisengagedBar || Af.CmdA || Af.CwsOn))
                    Exit(Af.ApDisengagedBar ? "AP DISC" : "MCP SELECTED");
            }
            catch (Exception e) { OnError(e); }
        }

        private void OnError(Exception e)
        {
            Exit("ENTRY INOP", true);
            if (_airFault) return;
            _airFault = true;
            Debug.LogError("[SSA FLT] " + e);
        }
        internal void Release()
        {
            if (_bound && V != null)
            {
                V.OnPreAutopilotUpdate -= BeforeInput;
                V.OnPostAutopilotUpdate -= Apply;
            }
            _bound = false;
            Exit("");
            _manager = null;
            _fbw = MjActive = _checkAxes = false;
            _law.Reset();
            _partCount = -1;
        }
        internal void FixedStep()
        {
            if (V != FlightGlobals.ActiveVessel) return;
            try
            {
                LoadSettings();
                if (!_bound)
                {
                    V.OnPreAutopilotUpdate += BeforeInput;
                    V.OnPostAutopilotUpdate += Apply;
                    _bound = true;
                }
                double dt = TimeWarp.fixedDeltaTime;
                _lastTick = Time.fixedTime;
                _conflictTime = Math.Max(0, _conflictTime - dt);
                if (!Conflict) ConflictDetail = "";
                if (_noticeTime > 0 && (_noticeTime -= dt) <= 0) { Notice = ""; Unexpected = false; }
                _manager = Af.AirManager(V);
                _fbw = SSAAfdsController.AirFbw(_manager);
                MjActive = Mj.Driving(out _mjMode);
                if (Active && (V.packed || !V.IsControllable || !_s.Ovh.PoweredBus || V.LandedOrSplashed))
                    Exit("ENTRY DISCONNECT", true);
                if (Active && (MjActive || Sas || Af.ApDisengagedBar || Af.CmdA || Af.CwsOn))
                    Exit(MjActive ? "MJ ACTIVE" : Sas ? "SAS SELECTED" : "MCP SELECTED");
                if (MjActive && (Af.CmdA || Af.CwsOn || Af.AutoThrust || SSAAfdsController.AirRunning(_manager)))
                    SilenceAir("MECHJEB ACTIVE");
                if (!AaMaster && (Af.CmdA || Af.CwsOn || Af.OwnsAirAxes || SSAAfdsController.AirRunning(_manager)))
                    SilenceAir("AA ISOLATED");
                if (Af.OrbMode && !Sas) Af.OrbMode = false;
                UpdateActuators(dt);
                if (Active) Drive(dt);
                if (_lastOwner != Owner)
                {
                    _lastOwner = Owner;
                    Debug.Log("[SSA FLT] Owner " + _lastOwner);
                }
            }
            catch (Exception e) { OnError(e); }
        }
    }
}
