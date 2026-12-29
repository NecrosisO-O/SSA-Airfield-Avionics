using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAEntryController
    {
        private static bool _gateReady;
        private readonly List<ModuleReactionWheel> _wheels = new List<ModuleReactionWheel>();
        private int _partCount = -1;
        private double _rescan, _denied, _noPower;
        private float _firedAt = -100;
        private int _delivered;
        private SSAWheelMonitor _wheel;
        internal bool HasWheels => _wheels.Count>0;
        internal bool WheelHigh => _wheel.High;
        internal bool WheelFault => _wheel.Fault;
        internal double WheelDemand { get; private set; }
        internal bool JetsActive => Active && RcsOn && RcsMode != 0 && Time.fixedTime - _firedAt < .18f;
        internal bool Inhibited => Active && _denied >= .35;
        internal double MonoFraction { get; private set; } = -1;

        internal static void Install(Harmony h)
        {
            try
            {
                var t = typeof(SSAEntryController);
                h.Patch(AccessTools.Method(typeof(Vessel), "FeedInputFeed"),
                    postfix: new HarmonyMethod(t, nameof(AfterInput)));
                // KSP computes inputRot once in Update, then can consume it across
                // several physics steps. Restore that cache even if a step throws.
                h.Patch(AccessTools.DeclaredMethod(typeof(ModuleRCS), "FixedUpdate"),
                    prefix: new HarmonyMethod(t, nameof(BeforeJet)),
                    finalizer: new HarmonyMethod(t, nameof(AfterJet)));
                _gateReady = true;
                Debug.Log("[SSA ENTRY] RCS rotation gate installed");
            }
            catch (Exception e) { Debug.LogError("[SSA ENTRY] RCS unavailable: " + e); }
        }

        private void ClearJets()
        {
            _denied = 0;
            _firedAt = -100;
            _delivered = 0;
        }
        private struct JetFrame
        {
            internal SSAEntryController Unit;
            internal Vector3 Original;
            internal int Axes;
        }

        // The RCS module already applied its axis permissions, dead band, reference
        // rotation and mission adjusters. Leave its independent translation intact.
        private static void BeforeJet(ModuleRCS __instance, ref Vector3 ___inputRot, out JetFrame __state)
        {
            __state = default;
            var v = __instance.vessel;
            var c = SSAAvionicsBootstrap.Controller(v);
            if (c == null || !c.Active || !__instance.rcsEnabled || v.packed || v.ReferenceTransform == null) return;
            __state.Unit = c;
            __state.Original = ___inputRot;
            if (c.RcsMode == 0 || !c.RcsOn || c.Af.ApDisengagedBar)
            {
                ___inputRot = Vector3.zero;
                return;
            }
            Quaternion rot = v.ReferenceTransform.rotation;
            Vector3 local = Quaternion.Inverse(rot) * ___inputRot;
            // The stock input can be one rendered frame behind the control law.
            // Suppress stale impulses on axes that have just reversed.
            if (c.RcsMode == 1)
            {
                if (local.x * c.Pitch <= 0) local.x = 0;
                if (local.y * c.Roll <= 0) local.y = 0;
                if (local.z * c.Yaw <= 0) local.z = 0;
            }
            local.x = __instance.enablePitch ? local.x * (float)c.JetPitch : 0;
            local.y = __instance.enableRoll ? local.y * (float)c.JetRoll : 0;
            local.z = __instance.enableYaw ? local.z * (float)c.JetYaw : 0;
            __state.Axes = Axes(local);
            ___inputRot = __state.Axes == 0 ? Vector3.zero : rot * local;
        }
        private static int Axes(Vector3 a) => (Math.Abs(a.x) > .0001 ? 1 : 0) |
            (Math.Abs(a.y) > .0001 ? 2 : 0) | (Math.Abs(a.z) > .0001 ? 4 : 0);

        private static void AfterJet(ModuleRCS __instance, ref Vector3 ___inputRot, bool ___isOperating, JetFrame __state)
        {
            var c = __state.Unit;
            if (c == null) return;
            var rotation = ___inputRot;
            ___inputRot = __state.Original;
            if (!___isOperating || __state.Axes == 0 || __instance.thrustForces == null) return;
            // A simultaneous translation can fire jets with no rotation contribution.
            // Check the fired nozzle's moment arm against the filtered rotation.
            var ports = __instance.thrusterTransforms;
            for (int i = 0; i < __instance.thrustForces.Length && i < ports.Count; ++i)
            {
                if (!(__instance.thrustForces[i] > 0) || ports[i] == null) continue;
                var normal = __instance.useZaxis ? ports[i].forward : ports[i].up;
                Vector3 arm = ports[i].position - __instance.vessel.CurrentCoM;
                var moment = Vector3.Cross(arm, normal);
                if (Vector3.Dot(rotation, moment) <= .00001f) continue;
                c._firedAt = Time.fixedTime;
                var axis = __instance.vessel.ReferenceTransform.InverseTransformDirection(moment);
                c._delivered |= __state.Axes & Axes(axis);
            }
        }

        private static double LoadRatio(float torque, float max, float limiter) =>
            max > 0 && limiter > 0 ? Math.Min(1, Math.Abs(torque) * 100.0 / (max * limiter)) : 0;

        private void UpdateActuators(double dt)
        {
            if ((_rescan -= dt) <= 0 || _partCount != V.parts.Count)
            {
                _rescan = .5;
                _partCount = V.parts.Count;
                _wheels.Clear();
                foreach (var p in V.parts)
                    foreach (var module in p.Modules)
                        if (module is ModuleReactionWheel w) _wheels.Add(w);
                MonoFraction = _s.GetResourceFractionAny("MonoPropellant");
            }
            bool broken = false, failed = false;
            double pLoad = 0, rLoad = 0, yLoad = 0;
            foreach (var w in _wheels)
            {
                if (w == null) continue;
                if (w.wheelState == ModuleReactionWheel.WheelState.Broken) { broken = true; continue; }
                if (w.wheelState != ModuleReactionWheel.WheelState.Active ||
                    (w.actuatorModeCycle == 1 && !Sas)) continue;
                if (!w.operational) { failed |= w.inputSum > .05; continue; }
                var t = w.inputVector;
                pLoad = Math.Max(pLoad, LoadRatio(t.x, w.PitchTorque, w.authorityLimiter));
                rLoad = Math.Max(rLoad, LoadRatio(t.y, w.RollTorque, w.authorityLimiter));
                yLoad = Math.Max(yLoad, LoadRatio(t.z, w.YawTorque, w.authorityLimiter));
            }
            _noPower = failed ? _noPower + dt : 0;
            WheelDemand = Math.Max(pLoad, Math.Max(rLoad, yLoad));
            var s = V.ctrlState;
            var pilot = FlightInputHandler.state;
            bool manual = pilot != null && (Math.Abs(pilot.pitch - pilot.pitchTrim) > .1 ||
                Math.Abs(pilot.roll - pilot.rollTrim) > .1 || Math.Abs(pilot.yaw - pilot.yawTrim) > .1);
            var rate = V.rootPart != null && V.rootPart.rb != null && V.ReferenceTransform != null
                ? -V.ReferenceTransform.InverseTransformDirection(V.rootPart.rb.angularVelocity) * Mathf.Rad2Deg
                : Vector3.zero;
            bool opposed = !manual && (Sas || MjActive || Active || Af.OwnsAirAxes) &&
                ((pLoad >= .98 && s.pitch * rate.x < -2) || (rLoad >= .98 && s.roll * rate.y < -2) ||
                 (yLoad >= .98 && s.yaw * rate.z < -2));
            _wheel.Step(dt, WheelDemand, opposed, broken || _noPower >= 2, rate.magnitude, !manual && Limited);
            int request = Active ? (_law.JetPitch > .08 && Math.Abs(Pitch) > .05 ? 1 : 0) |
                (_law.JetRoll > .08 && Math.Abs(Roll) > .05 ? 2 : 0) |
                (_law.JetYaw > .08 && Math.Abs(Yaw) > .05 ? 4 : 0) : 0;
            _denied = (request & ~_delivered) != 0 ? _denied + dt : 0;
            _delivered = 0;
        }
    }

    internal struct SSAWheelMonitor
    {
        private double _loaded, _wrongWay, _speed;
        private bool _sampled;
        internal bool High { get; private set; }
        internal bool Fault { get; private set; }
        internal void Step(double dt, double demand, bool opposed, bool failed, double rate, bool limited)
        {
            _loaded = demand >= .95 ? _loaded + dt : 0;
            if (demand < .85) High = false;
            if (_loaded >= 3) High = true;
            // Full reverse torque is expected while arresting a spin.
            _speed = _sampled ? _speed + dt / (.65 + dt) * (rate - _speed) : rate;
            _sampled = true;
            bool divergence = limited || (opposed && rate - _speed > -.2);
            _wrongWay = divergence && demand >= .98 ? _wrongWay + dt : 0;
            Fault = failed || _wrongWay >= 3;
        }
    }
}
