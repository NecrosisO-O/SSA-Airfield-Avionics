using System;
using System.Globalization;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAEntryController
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly SSAEntryLaw _law = new SSAEntryLaw();
        internal bool Active { get; private set; }
        internal bool Limited => Active && _law.Limited;
        internal bool RcsOn => V.ActionGroups[KSPActionGroup.RCS];
        internal double TargetAoa { get; private set; } = 20;
        internal double TargetBank { get; private set; }
        internal int RollMode { get; private set; } = 1;
        internal int RcsMode { get; private set; } = 1;
        internal double Alpha => Active ? _law.Alpha : SSAEntryLaw.TryAngles(_s, out double a, out _) ? a : _s.AoADeg;
        internal double Beta => Active ? _law.Beta : SSAEntryLaw.TryAngles(_s, out _, out double b) ? b : _s.SideslipDeg;
        internal double Bank => Active ? _law.Bank : -SSAAfdsController.GetVesselRoll(V);
        internal double Pitch => Active ? _law.Pitch : 0;
        internal double Roll => Active ? _law.Roll : 0;
        internal double Yaw => Active ? _law.Yaw : 0;
        internal double JetPitch => Gain(_law.JetPitch);
        internal double JetRoll => Gain(_law.JetRoll);
        internal double JetYaw => Gain(_law.JetYaw);
        private bool _entryPage, _loaded;
        private double Gain(double request) => !Active || !RcsOn || RcsMode == 0 ? 0 : RcsMode == 2 ? 1 : request;
        private static double Clip(double v, double lo, double hi) => Math.Min(hi, Math.Max(lo, v));

        private void LoadSettings()
        {
            if (_loaded) return;
            var module = _s.Ovh.Settings;
            if (module == null) return;
            _loaded = true;
            string[] p = (module.entrySettings ?? "").Split(',');
            if (p.Length == 4 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b)
                && int.TryParse(p[2], out int r) && int.TryParse(p[3], out int j)
                && a >= -10 && a <= 80 && b >= -60 && b <= 60 && r >= 0 && r <= 2 && j >= 0 && j <= 2)
            {
                TargetAoa = a * .5;
                TargetBank = b;
                RollMode = r;
                RcsMode = j;
            }
        }

        internal void Command(int key)
        {
            if (V == null || V != FlightGlobals.ActiveVessel) return;
            LoadSettings();
            switch (key)
            {
                case 1: Engage(); return;
                case 2: Exit("ENTRY OFF"); return;
                case 3: case 4: case 14: case 15:
                    TargetAoa = Clip(TargetAoa + (key == 3 ? -.5 : key == 4 ? .5 : key == 14 ? -5 : 5), -5, 40);
                    break;
                case 5:
                    if (!SSAEntryLaw.TryAngles(_s, out double sync, out _) || sync < -5 || sync > 40) { Announce("AOA SYNC INOP"); return; }
                    TargetAoa = Math.Round(sync * 2, MidpointRounding.AwayFromZero) * .5;
                    break;
                case 6: case 7: case 16: case 17:
                    TargetBank = Clip(TargetBank + (key == 6 ? -1 : key == 7 ? 1 : key == 16 ? -5 : 5), -60, 60);
                    break;
                case 8: TargetBank = 0; break;
                case 9: case 10: RcsMode = (int)Clip(RcsMode + (key == 9 ? 1 : -1), 0, 2); break;
                case 11: case 12: RollMode = (int)Clip(RollMode + (key == 11 ? 1 : -1), 0, 2); break;
                case 13: _entryPage = !_entryPage; return;
                default: return;
            }
            // Only detents and target values survive a reload. Never restore control authority.
            var m = _s.Ovh.Settings;
            if (m != null) m.entrySettings = string.Format(Inv, "{0},{1},{2},{3}", (int)(TargetAoa*2), (int)TargetBank, RollMode, RcsMode);
        }

        private double ManualRoll()
        {
            var s = FlightInputHandler.state;
            return s == null ? 0 : Clip(s.roll, -1, 1);
        }
        private void Engage()
        {
            if (Active) return;
            if (Af.ApDisengagedBar) { Announce("RESET AP DISC"); return; }
            if (!_s.Ovh.PoweredBus || !V.IsControllable || !_bound || !_gateReady) { Announce("ENTRY INOP"); return; }
            if (Mj.Driving(out _mjMode)) { Announce("MJ ACTIVE"); return; }
            _law.Reset();
            if (!_law.Step(_s, TimeWarp.fixedDeltaTime, TargetAoa, TargetBank, RollMode, ManualRoll()))
            { Announce("ENTRY DATA"); return; }
            _manager = Af.AirManager(V);
            Af.Transfer(V, "ENTRY");
            SSAAfdsController.StopAir(_manager);
            if (SSAAfdsController.AirRunning(_manager)) { Announce("AA ACTIVE"); return; }
            if (Sas) V.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            if (Sas) { Announce("SAS ACTIVE"); return; }
            _fbw = _sawSas = FbwFailed = MjActive = false;
            _entryPage = Active = true;
            _disputed = 0;
            ClearJets();
            Announce("ENTRY ENGAGED");
        }
        internal void Exit(string reason, bool unexpected = false)
        {
            if (!Active) return;
            Active = _checkAxes = false;
            _law.Reset();
            ClearJets();
            Announce(reason, unexpected);
        }
        private void Drive(double dt)
        {
            if (!_law.Step(_s, dt, TargetAoa, TargetBank, RollMode, ManualRoll())) Exit("ENTRY DATA", true);
        }
        private void Apply(FlightCtrlState command)
        {
            if (V != FlightGlobals.ActiveVessel || V.packed) return;
            var stick = FlightInputHandler.state;
            bool pilot = stick != null && (Math.Abs(stick.pitch - stick.pitchTrim) > .12 ||
                Math.Abs(stick.yaw - stick.yawTrim) > .12 || (RollMode != 0 && Math.Abs(stick.roll - stick.rollTrim) > .12));
            if (Active)
            {
                if (pilot) { Exit("PILOT CONTROL"); return; }
                if (Sas || Af.ApDisengagedBar || MjActive || !V.IsControllable ||
                    Math.Abs(Time.fixedTime - _lastTick) > .25f) { Exit("ENTRY DISCONNECT", true); return; }
                command.pitch = (float)Pitch;
                if (RollMode != 0) command.roll = (float)Roll;
                command.yaw = (float)Yaw;
            }
            if (!pilot && (Active || Af.OwnsAirAxes || FbwActive || Sas && !MjActive))
            {
                _expected = new Vector3(command.pitch, command.roll, command.yaw);
                _checkAxes = true;
            }
        }

        // Detect a later OnFlyByWire writer without fighting it. Deliberate stick input
        // and the free roll axis do not count against the discrepancy timer.
        private static void AfterInput(Vessel __instance)
        {
            var c = SSAAvionicsBootstrap.Controller(__instance);
            if (c == null || !c._bound) return;
            if (!c._checkAxes || __instance.packed) { c._disputed = 0; return; }
            var cmd = __instance.ctrlState;
            bool p = Math.Abs(c._expected.x - cmd.pitch) > .15;
            bool r = Math.Abs(c._expected.y - cmd.roll) > .15 && (!c.Active || c.RollMode != 0);
            bool y = Math.Abs(c._expected.z - cmd.yaw) > .15;
            c._disputed = p || r || y ? c._disputed + TimeWarp.fixedDeltaTime : 0;
            if (c._disputed < .4) return;
            c.Dispute(c.Owner + " OVERRIDE" + (p ? " PITCH" : "") + (r ? " ROLL" : "") + (y ? " YAW" : ""));
            c.Exit("CTL CONFLICT", true);
        }

        internal const string Header = ",ctl_owner,ctl_mode,ctl_conflict,ctl_detail,entry_event,entry_active,entry_roll_mode,entry_rcs_mode,entry_aoa_sel,entry_bank_sel,entry_alpha,entry_beta,entry_bank,entry_rate_p,entry_rate_r,entry_rate_y,entry_pitch,entry_roll,entry_yaw,jet_p,jet_r,jet_y,rcs_master,rcs_act,rcs_inhib,entry_limited,entry_mp_frac,rw_peak,rw_high,rw_fault";
        internal string Log()
        {
            return string.Format(Inv, ",{0},{1},{2},{3},{4},{5},{6},{7},{8:F1},{9:F0},{10:F3},{11:F3},{12:F3},{13:F3},{14:F3},{15:F3},{16:F3},{17:F3},{18:F3},{19:F3},{20:F3},{21:F3},{22},{23},{24},{25},{26:F5},{27:F3},{28},{29}",
                Owner, AttitudeMode.Replace(',', '/'), Conflict, ConflictDetail, Notice, Active, RollMode, RcsMode,
                TargetAoa, TargetBank, Alpha, Beta, Bank, _law.RateP, _law.RateR, _law.RateY,
                Pitch, Roll, Yaw, JetPitch, JetRoll, JetYaw, RcsOn, JetsActive, Inhibited, Limited,
                MonoFraction, WheelDemand, WheelHigh, WheelFault);
        }

        internal double Lamp(int n)
        {
            LoadSettings();
            switch (n)
            {
                case 3: return RcsMode;
                case 4: return RollMode;
                case 5: return (TargetAoa - 17.5) * (300.0 / 45);
                case 6: return TargetBank * 2.5;
            }
            if (!_s.Ovh.PoweredBus) return 0;
            return (_s.LampTestActive || (n == 0 && Active) || (n == 1 && JetsActive) ||
                (n == 2 && Inhibited) || (n == 7 && _entryPage)) ? 1 : 0;
        }
        internal string Text(int n)
        {
            LoadSettings();
            if (!_s.Ovh.PoweredBus) return "";
            if (_s.LampTestActive) return n == 0 ? "88.8" : n == 1 ? "888" : "88888888888888888888888888888888";
            if (n == 0) return TargetAoa.ToString("0.0", Inv);
            if (n == 1) return TargetBank == 0 ? "000" : (TargetBank < 0 ? "L" : "R") + Math.Abs(TargetBank).ToString("00", Inv);
            if (n != 2 && n != 3) return "";
            if (!_entryPage) return _s.Ovh.ChronoLine(n);
            if (n == 2) return string.Format(Inv, "AOA {0,6:+0.0;-0.0;0.0} BETA {1,5:+0.0;-0.0;0.0} {2,4:0.0}G", Alpha, Beta, _s.GForce);
            return string.Format(Inv, "Q {0,5:0.0}kPa SKIN {1,3:0}% MP {2,3}%", _s.DynPressKpa,
                _s.PeakSkinHeatFrac * 100, MonoFraction < 0 ? "---" : (MonoFraction*100).ToString("0", Inv));
        }
    }
}
