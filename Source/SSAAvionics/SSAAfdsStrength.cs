using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        // AA's cruise controller lowers the strength of its director for the length of one call and puts it
        // back after the call. If the director throws in between (NaN while the aircraft breaks up), the lower
        // value stays, a quarter less with every physics tick, and AA stores it with the aircraft. From then on
        // CMD engages in every flight, but the aircraft hardly follows it.
        private const double DefaultStrength = .95, WeakStrength = .5;
        private static FieldInfo _strengthOwner, _strength;

        private static void InstallStrengthGuard(Harmony patcher)
        {
            try
            {
                FieldInfo owner = AccessTools.Field(_tCruise, "dir_c");
                FieldInfo strength = owner == null ? null : AccessTools.Field(owner.FieldType, "strength");
                MethodInfo apply = AccessTools.DeclaredMethod(_tCruise, "ApplyControl", new[] { typeof(FlightCtrlState) });
                if (strength?.FieldType != typeof(double) || apply == null) throw new MissingFieldException("AA director strength");
                _strengthOwner = owner;
                _strength = strength;
                patcher.Patch(apply, prefix: new HarmonyMethod(typeof(SSAAfdsController), nameof(NoteStrength)),
                    finalizer: new HarmonyMethod(typeof(SSAAfdsController), nameof(KeepStrength)));
            }
            catch (Exception e) { Debug.LogWarning("[SSA AFDS] AA strength guard unavailable: " + e.Message); }
        }

        private static void NoteStrength(object __instance, out object __state) =>
            __state = _strength.GetValue(_strengthOwner.GetValue(__instance));

        // The error itself goes on to KSP as before. No state: another patch has skipped the note.
        private static void KeepStrength(object __instance, object __state, Exception __exception)
        {
            if (__exception != null && __state != null) _strength.SetValue(_strengthOwner.GetValue(__instance), __state);
        }

        // The value may have been spoilt by an earlier crash. Checked when CMD takes the cruise controller,
        // so a value set in AA's own window during the flight is left alone.
        partial void MendStrength(object cruise)
        {
            object director = _strength == null ? null : _strengthOwner.GetValue(cruise);
            if (director == null) return;
            double value = (double)_strength.GetValue(director);
            if (value >= WeakStrength) return; // never true for NaN
            _strength.SetValue(director, DefaultStrength);
            LastEvent = "STRENGTH RESET";
            Debug.LogWarning(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[SSA AFDS] AA director strength was {0:G4}, left over from a crash. Set to {1}.", value, DefaultStrength));
        }
    }
}
