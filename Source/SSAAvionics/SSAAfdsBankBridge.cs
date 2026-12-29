using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        // AA 1.6.1's cruise controller has no bank selector. Restrict only its director's
        // requested roll rate, before AA's adaptive actuator loop. No global AA tuning.
        private static readonly ConditionalWeakTable<object, SSAAfdsController> Directors =
            new ConditionalWeakTable<object, SSAAfdsController>();
        private static bool _bankChecked;
        private static FieldInfo _cruiseDirector;
        private object _bankManager, _bankCruise, _bankDirector;
        private Vessel _bankVessel;

        private static void InstallBankGuard()
        {
            if (_bankChecked) return;
            _bankChecked = true;
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var director = _tCruise.GetField("dir_c", flags);
                var method = director?.FieldType.GetMethod("get_desired_roll_v", flags, null, new[] { typeof(double) }, null);
                if (method == null || method.ReturnType != typeof(float) || _activeController == null)
                    throw new MissingMethodException("AA roll director");
                new Harmony("ssa.avionics.bank").Patch(method, postfix:
                    new HarmonyMethod(typeof(SSAAfdsController), nameof(GuardRollRate)));
                _cruiseDirector = director;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SSAAvionics] Bank director unavailable, course guidance only: " + e.Message);
            }
        }

        partial void BindBankDirector(object manager, object cruise, Vessel vessel)
        {
            InstallBankGuard();
            object director = _cruiseDirector?.GetValue(cruise);
            _directorUnavailable = director == null;
            if (director == null) return;
            _bankManager = manager;
            _bankCruise = cruise;
            _bankVessel = vessel;
            if (ReferenceEquals(director, _bankDirector)) return;
            Directors.Remove(director);
            Directors.Add(director, this);
            _bankDirector = director;
        }

        private static void GuardRollRate(object __instance, ref float __result)
        {
            SSAAfdsController af;
            if (!Directors.TryGetValue(__instance, out af) || !ReferenceEquals(af._bankDirector, __instance) ||
                !af.CmdA || af.ApDisengagedBar || af.OrbMode || af.CwsOn || af.RollMode == AfdsRollMode.Off ||
                (af.BankLimitDeg == 0 && af.ReleaseFraction <= 0) || af._aaSelected != af._bankCruise ||
                _activeController.GetValue(af._bankManager) != af._bankCruise ||
                !GetActive(af._bankManager) || !GetActive(af._bankCruise)) return;

            // AA's positive rate rolls the right wing down. PFD attitude is positive right wing up.
            if (af.ReleaseFraction > 0)
            {
                // Gradually release the rate guard even with a reciprocal course selected.
                double rate = (6 + 90 * Math.Pow(1 - af.ReleaseFraction, 4)) * Math.PI / 180;
                __result = (float)Math.Max(-rate, Math.Min(rate, __result));
                return;
            }
            double bank = -GetVesselRoll(af._bankVessel);
            __result = LimitRollRate(__result, bank, af.BankLimitDeg);
        }

        // Capture the initial turn even if RETURN MONITOR has not been opened.
        // Peak is sampled every physics tick, with at most one line per second after entry.
        private AfdsRollMode _loggedMode;
        private int _loggedSelector;
        private float _traceStart, _traceLast;
        private double _peakBank;
        internal void MonitorBank(Vessel v, float time)
        {
            bool active = CmdA && !OrbMode && !ApDisengagedBar && RollMode != AfdsRollMode.Off;
            bool starting = active && (_loggedMode != RollMode || _loggedSelector != BankIndex);
            bool closing = !active && _loggedMode != AfdsRollMode.Off;
            _loggedMode = active ? RollMode : AfdsRollMode.Off;
            _loggedSelector = BankIndex;
            if (starting) { _traceStart = time; _peakBank = 0; }
            if ((!active && !closing) || _traceLast - _traceStart >= 30 && !starting) return;
            double bank = -GetVesselRoll(v);
            _peakBank = Math.Max(_peakBank, Math.Abs(bank));
            if (!starting && !closing && time - _traceLast < 1) return;
            _traceLast = time;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[SSA BANK] t={0:F2} mode={1} sel={2} gs={3:F1} target={4:F2} guide={5:F2} roll={6:F2} peak={7:F2}",
                time - _traceStart, _loggedMode, BankWindow, v.horizontalSrfSpeed,
                CommandedCourseDeg, AaCourseDeg, bank, _peakBank));
        }

        internal static float LimitRollRate(float requestedRad, double bank, int limit)
        {
            if (limit <= 0 || double.IsNaN(bank) || double.IsInfinity(bank)) return requestedRad;
            const double rad = Math.PI / 180.0;
            // Leave a second to ease out before the stop. If the selector is moved
            // below present bank, command a bounded recovery instead of a snap reversal.
            double rate = Math.Min(6, .25 * limit);
            double lower = Math.Max(-rate, Math.Min(rate, -limit - bank));
            double upper = Math.Max(-rate, Math.Min(rate, limit - bank));
            return (float)Math.Max(lower * rad, Math.Min(upper * rad, requestedRad));
        }
    }
}
