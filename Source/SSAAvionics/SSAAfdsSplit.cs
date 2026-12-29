using System;
using System.Reflection;
using HarmonyLib;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        // A frame exists only inside the callback for the selected manager and state.
        // AA shares the AoA and rate controllers between Cruise and StandardFlyByWire.
        [ThreadStatic] private static SSAAfdsController _frame;
        [ThreadStatic] private static FlightCtrlState _frameState;
        private Action<FlightCtrlState> _fbwApply;
        private static FieldInfo _pcField, _ycField, _moderation, _neutral;
        private static MethodInfo _fbwMethod;
        private object _fbwPitch, _fbwYaw;
        private bool _manualPass, _savedPitchLimit, _savedYawLimit;
        private bool _autoPitchLast;
        private float _lastOutput, _pitchBlend;
        private static void InstallAxisGates(Harmony patch)
        {
            _fbwMethod = AccessTools.DeclaredMethod(_tFbw, "ApplyControl", new[]{typeof(FlightCtrlState)});
            _pcField = AccessTools.Field(_tFbw,"pc");
            _ycField = AccessTools.Field(_tFbw,"yvc");
            _moderation = AccessTools.Field(_pcField.FieldType,"moderate_aoa");
            _neutral = AccessTools.Field(_pcField.FieldType,"neutral_offset");
            if (_fbwMethod == null || _moderation == null || _neutral == null || _ycField == null)
                throw new MissingMemberException("AA FBW axes");
            foreach (string module in new[]{"AoAController","AngularVelAdaptiveController"})
            {
                Type t = _tFbw.Assembly.GetType("AtmosphereAutopilot." + module, true);
                MethodInfo m = AccessTools.DeclaredMethod(t,"ApplyControl",new[]{typeof(FlightCtrlState),typeof(float),typeof(float)});
                if (m == null || AccessTools.Field(t,"axis")?.FieldType != typeof(int))
                    throw new MissingMemberException(module);
                patch.Patch(m, prefix:new HarmonyMethod(typeof(SSAAfdsController),nameof(AllowAxis)));
            }
        }

        private static bool AllowAxis(FlightCtrlState __0, int ___axis)
        {
            var a = _frame;
            if (a == null || !ReferenceEquals(__0,_frameState)) return true;
            bool manual = ___axis == 0 ? !a.PitchSelected : ___axis == 1 ? !a.RollSelected :
                a._restoreFbw && (!a.RollSelected || !a.PitchSelected);
            return manual == a._manualPass;
        }

        // Only blend the capture transient. An override or a hand-flown axis is never filtered.
        private void BlendCapture(FlightCtrlState s, bool pitch)
        {
            if (_aircraft == null) return;
            if (pitch && !_autoPitchLast) _pitchBlend = 4.5f;
            if (pitch && _pitchBlend > 0 && !OnGlide && PitchMode != AfdsPitchMode.ToGa)
            {
                float dt = UnityEngine.Time.fixedDeltaTime;
                float gain = dt / (dt + .105f * Math.Min(1f,_pitchBlend));
                s.pitch = _lastOutput + gain * (s.pitch - _lastOutput);
                _pitchBlend = Math.Max(0,_pitchBlend-dt);
            }
            _lastOutput = s.pitch;
            _autoPitchLast = pitch;
        }

        internal bool ManagedFbw => CmdA && _restoreFbw && _fbwApply != null && OwnsAa();
        internal bool SelectManualFbw(bool enabled)
        {
            if (!CmdA || !OwnsAa() || _fbwApply == null) return false;
            _restoreFbw = enabled;
            return true;
        }
        internal string HandControl => CwsOn ? "CWS" :
            ManagedFbw || (_sensors != null && _sensors.Ovh.IsOn("Sw_Fbw")) ? "FBW" : "MAN";
    }
}
