using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Parachutes: PARACHUTE panel below the captain's PFD, plus the older controls (gear panel CHUTE = drag chutes; overhead
    /// and centre post CHUTE = main parachutes). Drag chutes are radial drogues and every RealChute unit set to open on ground
    /// contact; all other parachutes are main ones. The craft's own settings are never changed, except the opening altitude
    /// when its knob is turned.
    /// </summary>
    public sealed partial class SSAOverhead
    {
        internal readonly SSARolloutLogic Roll = new SSARolloutLogic();
        internal readonly SSADragChuteLogic Drag = new SSADragChuteLogic();
        internal readonly SSAChuteSwitches Chutes = new SSAChuteSwitches();
        internal string DragLeft { get; private set; } = "-";
        internal string DragRight { get; private set; } = "-";
        internal string DragCenter { get; private set; } = "-";
        internal bool AnyChute => DragActive || _dragWait || Chutes.Armed || _main == SSAMainChute.Wait || MainOut;
        bool _hadPair, _dragStowed, _dragWait;
        readonly List<PartModule> _drag = new List<PartModule>(), _mains = new List<PartModule>();
        readonly int[] _mainCount = new int[7];
        SSAMainChute _main;
        int _mainNumber;
        double _openAlt = double.NaN, _sink = double.NaN, _notArmedUntil;

        internal bool DragPair => _hadPair || (DragLeft != "-" && DragRight != "-");
        internal bool LeftOut => DragLeft == "OUT";
        internal bool RightOut => DragRight == "OUT";
        internal bool DragActive => LeftOut || RightOut || DragCenter == "OUT";
        internal bool MainOut => _main == SSAMainChute.Open || _main == SSAMainChute.Reef;
        /// <summary>DRAG CHUTE ARM: release by itself after touchdown. On unless the pilot has switched it off.</summary>
        internal bool DragArmed { get { Load(); return !F("DragSafe"); } }

        internal string DragMessage => DragActive ?
            (!DragPair ? "DRAG CHUTE OUT" : LeftOut && RightOut ? "DRAG L + R" : LeftOut ? "DRAG L ONLY" : "DRAG R ONLY") :
            _dragWait ? "DRAG CHUTE ARMED" : Drag.Dropped ? "DRAG CHUTE JETT" : null;

        internal string MainMessage
        {
            get
            {
                switch (_main)
                {
                    case SSAMainChute.Open: return "MAIN CHUTES OPEN";
                    case SSAMainChute.Reef: return "MAIN CHUTES REEF";
                    case SSAMainChute.Wait: return "MAIN CHUTES WAIT";
                    default: return Chutes.Armed ? "MAIN CHUTES ARMED" : null;
                }
            }
        }

        static bool Flag(PartModule m, string name) => ReadField(m, name) is bool value && value;
        static bool IsRealChute(PartModule m) => m.moduleName == "RealChuteModule";

        static bool IsDrag(PartModule m) => m.part.partInfo?.name == "radialDrogue" || (IsRealChute(m) && Flag(m, "deployOnGround"));

        static IList Canopies(PartModule m) => ReadField(m, "parachutes") as IList;

        // ======================================================================================
        //  State (5 Hz)
        // ======================================================================================
        void ObserveChutes(Part[] parts)
        {
            DragLeft = DragRight = DragCenter = "-";
            _drag.Clear();
            _mains.Clear();
            _dragStowed = _dragWait = false;
            Array.Clear(_mainCount, 0, _mainCount.Length);
            Transform root = V.rootPart?.transform;
            foreach (Part p in parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleParachute) && !IsRealChute(m)) continue;
                    if (IsDrag(m)) { _drag.Add(m); ObserveDrag(m, root); }
                    else { _mains.Add(m); _mainCount[(int)MainState(m)]++; }
                }
            _main = SSAChuteSwitches.Lead(_mainCount, out _mainNumber);
            _openAlt = OpenAltitude();
            _sink = PredictSink();
            Set("Sw_ChuteArm", _mains.Count > 0, Chutes.Armed);
            Set("Sw_ChuteCut", _mains.Count > 0, MainOut);
            Set("Btn_OvhChute", _mains.Count > 0, MainOut || _main == SSAMainChute.Wait);
            _ann["CHUTE DPL"] = DragActive || MainOut;
        }

        string DragState(PartModule m)
        {
            if (m is ModuleParachute pc)
                switch (pc.deploymentState)
                {
                    case ModuleParachute.deploymentStates.STOWED: return DragArmed ? "AUTO" : "READY";
                    case ModuleParachute.deploymentStates.ACTIVE: return "ARM";
                    case ModuleParachute.deploymentStates.DEPLOYED:
                    case ModuleParachute.deploymentStates.SEMIDEPLOYED: return "OUT";
                    default: return "CUT";
                }
            if (Flag(m, "AnyDeployed")) return "OUT";
            var canopies = Canopies(m);
            if (!m.isEnabled || canopies == null || canopies.Count != 1) return "OFF";
            string state = ReadField(canopies[0], "DeploymentState")?.ToString();
            if (state == "CUT") return "CUT";
            if (Flag(m, "armed") || Flag(m, "staged")) return "ARM";
            return state == "STOWED" ? (DragArmed ? "AUTO" : "READY") : "OFF";
        }

        void ObserveDrag(PartModule m, Transform root)
        {
            string state = DragState(m);
            _dragStowed |= state == "AUTO" || state == "READY";
            _dragWait |= state == "ARM";
            if (root == null) return;
            double x = Vector3.Dot(m.part.transform.position - root.position, root.right);
            if (x < -.15) DragLeft = Merge(DragLeft, state);
            else if (x > .15) DragRight = Merge(DragRight, state);
            else DragCenter = Merge(DragCenter, state);
            _hadPair |= DragLeft != "-" && DragRight != "-";
        }

        static string Merge(string a, string b) =>
            a == "-" || a == b ? b : a == "OUT" || b == "OUT" ? "OUT" : "MIX";

        static SSAMainChute MainState(PartModule m)
        {
            if (m is ModuleParachute pc)
                switch (pc.deploymentState)
                {
                    case ModuleParachute.deploymentStates.STOWED:
                        return pc.deploymentSafeState == ModuleParachute.deploymentSafeStates.SAFE ||
                            pc.deploymentSafeState == ModuleParachute.deploymentSafeStates.NONE ? SSAMainChute.Ready : SSAMainChute.Hot;
                    case ModuleParachute.deploymentStates.ACTIVE: return SSAMainChute.Wait;
                    case ModuleParachute.deploymentStates.SEMIDEPLOYED: return SSAMainChute.Reef;
                    case ModuleParachute.deploymentStates.DEPLOYED: return SSAMainChute.Open;
                    default: return SSAMainChute.Cut;
                }
            var canopies = Canopies(m);
            if (canopies == null || canopies.Count == 0) return SSAMainChute.None;
            int cut = 0;
            bool reef = false;
            foreach (object c in canopies)
                switch (ReadField(c, "DeploymentState")?.ToString())
                {
                    case "DEPLOYED": case "LOWDEPLOYED": return SSAMainChute.Open;
                    case "PREDEPLOYED": reef = true; break;
                    case "CUT": cut++; break;
                }
            if (reef) return SSAMainChute.Reef;
            if (cut == canopies.Count) return SSAMainChute.Cut;
            if (Flag(m, "staged") || Flag(m, "armed")) return SSAMainChute.Wait;
            string safe = ReadField(m, "safeState")?.ToString();
            return safe == null || safe == "SAFE" ? SSAMainChute.Ready : SSAMainChute.Hot;
        }

        // ======================================================================================
        //  Every physics step
        // ======================================================================================
        static FieldInfo _launched;

        void StepChutes(double dt)
        {
            Chutes.Step(dt);
            for (int i = 0; i < _drag.Count; i++)
            {
                PartModule m = _drag[i];
                if (m == null || m.vessel != V || !IsRealChute(m)) continue;
                // RealChute opens on ground contact as soon as this is set, whatever the throttle says. ARM decides instead.
                if (_launched == null) _launched = m.GetType().GetField("launched");
                if (_launched != null) _launched.SetValue(m, false);
            }
            switch (Drag.Step(dt, V.Landed, S.Autobrake.MainContact, V.horizontalSrfSpeed, V.ctrlState.mainThrottle, Get(_on, "Sw_RevArm", false),
                Roll.CanRelease, DragArmed, _dragStowed, DragActive))
            {
                case SSAChuteOrder.Release:
                    int n = ReleaseDrag();
                    Debug.Log($"[SSAAvionics] Drag chutes: {n} released after touchdown at {V.horizontalSrfSpeed:0} m/s");
                    ObserveChutes(V.parts.ToArray());
                    break;
                case SSAChuteOrder.Jettison:
                    Debug.Log($"[SSAAvionics] Drag chutes: jettison at {V.horizontalSrfSpeed:0} m/s, thrust {V.ctrlState.mainThrottle * 100:0} %");
                    CutDrag();
                    ObserveChutes(V.parts.ToArray());
                    break;
            }
        }

        // ======================================================================================
        //  Controls
        // ======================================================================================
        int ReleaseDrag()
        {
            int n = 0;
            foreach (PartModule m in _drag)
            {
                if (m == null) continue;
                string state = DragState(m);
                if (state != "AUTO" && state != "READY") continue;
                if (m is ModuleParachute pc) pc.Deploy();
                else Invoke(m, "GUIDeploy");
                n++;
            }
            if (n > 0) Drag.Commanded();
            return n;
        }

        void CutDrag()
        {
            foreach (PartModule m in _drag)
                if (m != null && DragState(m) == "OUT") Cut(m);
        }

        static void Cut(PartModule m)
        {
            if (m is ModuleParachute pc) pc.CutParachute();
            else Invoke(m, "GUICut");
        }

        /// <summary>DEPLOY of the panel and CHUTE of the gear panel: only while rolling, landing or rejected take-off.</summary>
        internal double DeployDrag()
        {
            if (V == null || !SSADragChuteLogic.Allowed(V.Landed, S.Autobrake.MainContact, V.horizontalSrfSpeed,
                V.ctrlState.mainThrottle, Get(_on, "Sw_RevArm", false))) return 0;
            return ReleaseDrag();
        }

        void DeployMains()
        {
            if (!Chutes.Armed) { _notArmedUntil = Planetarium.GetUniversalTime() + 2; return; }
            foreach (PartModule m in _mains)
            {
                SSAMainChute state = MainState(m);
                if (state != SSAMainChute.Ready && state != SSAMainChute.Hot) continue;
                if (m is ModuleParachute pc) pc.Deploy();
                else Invoke(m, "GUIDeploy");
            }
        }

        /// <summary>ARM back to safe takes back a release that still waits for denser air. Open canopies stay as they are.</summary>
        void RecallMains()
        {
            foreach (PartModule m in _mains)
            {
                if (MainState(m) != SSAMainChute.Wait) continue;
                if (m is ModuleParachute pc) pc.Disarm();
                else Invoke(m, "GUIDisarm");
            }
        }

        void CutMains()
        {
            RecallMains();
            foreach (PartModule m in _mains)
            {
                SSAMainChute state = MainState(m);
                if (state == SSAMainChute.Open || state == SSAMainChute.Reef) Cut(m);
            }
        }

        bool PressChute(string id)
        {
            switch (id)
            {
                case "Btn_DragArm": SetF("DragSafe", !F("DragSafe")); return true;
                case "Btn_DragDeploy": DeployDrag(); return true;
                case "Btn_DragJett": CutDrag(); return true;
                case "Sw_MainArm": Chutes.PressArm(); if (!Chutes.Armed) RecallMains(); return true;
                case "Sw_ChuteArm": if (_mains.Count == 0) return true; Chutes.ToggleArm(); if (!Chutes.Armed) RecallMains(); return true;
                case "Btn_MainDeploy": case "Btn_OvhChute": DeployMains(); return true;
                case "Sw_MainCut": if (Chutes.PressCut()) CutMains(); return true;
                case "Sw_ChuteCut": CutMains(); return true;
            }
            return false;
        }

        // ======================================================================================
        //  Opening altitude and rate of descent
        // ======================================================================================
        double OpenAltitude()
        {
            double low = double.NaN;
            foreach (PartModule m in _mains)
            {
                if (m is ModuleParachute pc) { low = double.IsNaN(low) ? pc.deployAltitude : Math.Min(low, pc.deployAltitude); continue; }
                foreach (object c in Canopies(m) ?? new object[0])
                    if (ReadField(c, "deploymentAlt") is float a) low = double.IsNaN(low) ? a : Math.Min(low, a);
            }
            return low;
        }

        internal double StepOpenAltitude(int direction)
        {
            if (V == null || double.IsNaN(_openAlt)) return 0;
            double a = SSAChuteSwitches.NextAltitude(_openAlt, direction);
            foreach (PartModule m in _mains)
            {
                if (m == null) continue;
                if (m is ModuleParachute pc) { pc.deployAltitude = (float)a; continue; }
                foreach (object c in Canopies(m) ?? new object[0]) WriteField(c, "deploymentAlt", (float)a);
            }
            _openAlt = a;
            return a;
        }

        internal double OpenAltitudeKnob => double.IsNaN(_openAlt) ? 3 : SSAChuteSwitches.KnobAt(_openAlt);

        /// <summary>Descent at the ground below under every main parachute that is not cut. Stock canopies draw their drag from drag cubes: no figure.</summary>
        double PredictSink()
        {
            CelestialBody body = V.mainBody;
            if (body == null || !body.atmosphere || _mains.Count == 0) return double.NaN;
            double area = 0;
            foreach (PartModule m in _mains)
            {
                if (MainState(m) == SSAMainChute.Cut) continue;
                if (!IsRealChute(m)) return double.NaN;
                foreach (object c in Canopies(m) ?? new object[0])
                {
                    if (ReadField(c, "DeploymentState")?.ToString() == "CUT") continue;
                    if (!(ReadField(c, "DeployedArea") is float a) || !(ReadField(c, "mat") is object cloth)) return double.NaN;
                    area += a * Convert.ToDouble(ReadField(cloth, "DragCoefficient") ?? 1.0);
                }
            }
            double h = Math.Max(0, V.terrainAltitude);
            double rho = FlightGlobals.getAtmDensity(body.GetPressure(h), body.GetTemperature(h), body);
            return SSAChuteSwitches.Sink(V.GetTotalMass(), area, rho, body.GeeASL * PhysicsGlobals.GravitationalAcceleration);
        }

        // ======================================================================================
        //  What the panel shows
        // ======================================================================================
        /// <summary>Legend brightness 0..1 of the panel's keys.</summary>
        internal double ChuteLamp(string id)
        {
            Load();
            if (!Powered) return 0;
            if (S.LampTestActive) return 1;
            switch (id)
            {
                case "DragArm": return DragArmed && _drag.Count > 0 ? 1 : 0;
                case "DragDeploy": return DragActive ? 1 : 0;
                case "DragJett": return !DragActive && (DragLeft == "CUT" || DragRight == "CUT" || DragCenter == "CUT") ? 1 : 0;
                case "MainDeploy": return MainOut || _main == SSAMainChute.Wait ? 1 : Chutes.Armed && _mains.Count > 0 ? .30 : 0;
                case "MainOpen": return _main == SSAMainChute.Open ? 1 : 0;
            }
            return 0;
        }

        static string Shown(string state) => state == "AUTO" || state == "READY" ? "RDY" : state == "ARM" ? "WAIT" : state == "-" ? "--" : state;

        /// <summary>Windows: 0 left, 1 right drag chute, 2 main parachutes, 3 opening altitude (m), 4 expected rate of descent (m/s).</summary>
        internal string ChuteText(int i)
        {
            if (!Powered) return "";
            bool pair = DragLeft != "-" || DragRight != "-";
            switch (i)
            {
                case 0: return Shown(pair ? DragLeft : DragCenter);
                case 1: return pair ? Shown(DragRight) : "";
                case 2:
                    if (Planetarium.GetUniversalTime() < _notArmedUntil && !Chutes.Armed) return "ARM ?";
                    switch (_main)
                    {
                        case SSAMainChute.None: return "--";
                        case SSAMainChute.Ready: return _mainNumber + " RDY";
                        default: return _mainNumber + " " + _main.ToString().ToUpperInvariant();
                    }
                case 3: return double.IsNaN(_openAlt) ? "--" : _openAlt.ToString("0");
                case 4: return double.IsNaN(_sink) ? "--.-" : Math.Min(99.9, _sink).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            }
            return "";
        }

        static readonly Color32 White = new Color32(232, 236, 238, 255), Green = new Color32(70, 240, 120, 255),
            Amber = new Color32(255, 176, 64, 255), Red = new Color32(255, 78, 62, 255);

        internal double ChuteColor(int i, int channel)
        {
            Color32 c = White;
            if (i < 2)
            {
                string s = i == 0 && DragLeft == "-" && DragRight == "-" ? DragCenter : i == 0 ? DragLeft : DragRight;
                c = s == "OUT" ? (Drag.Warning ? Red : Green) : s == "CUT" || s == "OFF" || s == "MIX" || s == "ARM" ? Amber : White;
            }
            else if (i == 2)
                c = Planetarium.GetUniversalTime() < _notArmedUntil && !Chutes.Armed ? Amber : _main == SSAMainChute.Open || _main == SSAMainChute.Reef ? Green :
                    _main == SSAMainChute.Hot ? Red : _main == SSAMainChute.Wait || _main == SSAMainChute.Cut ? Amber : White;
            else c = Amber;
            return channel == 0 ? c.r : channel == 1 ? c.g : c.b;
        }

        internal const string RollHeader = ",drag_left,drag_right,drag_center,drag_asym,spoiler_arm,spoiler_out,auto_spoiler,brake_engaged" + SSAEfbSystem.PerfHeader +
            ",drag_arm,drag_warn,main_arm,main_chutes";
        internal string RollRecord() => string.Join(",", "", DragLeft, DragRight, DragCenter,
            Roll.Asymmetric.ToString(), F("SplrArm").ToString(), S.AirbrakesDeployed.ToString(),
            Roll.AutoOut.ToString(), S.Autobrake.Engaged.ToString()) + S.Efb.PerfRecord +
            string.Join(",", "", DragArmed.ToString(), Drag.Warning.ToString(), Chutes.Armed.ToString(), _mainNumber + ":" + _main);
    }
}
