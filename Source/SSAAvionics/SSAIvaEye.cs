using System;
using HarmonyLib;
using UnityEngine;

namespace SSAAvionics
{
    // KSP positions each crew member's eye before parenting the IVA camera to it.
    // The two SuperGlass front HUDs are registered at 1.052 m in internal space.
    internal static class SSAIvaEye
    {
        internal static void Install(Harmony harmony)
        {
            var enter = AccessTools.Method(typeof(CameraManager), nameof(CameraManager.SetCameraIVA),
                new[] { typeof(Kerbal), typeof(bool) });
            harmony.Patch(enter, postfix: new HarmonyMethod(typeof(SSAIvaEye), nameof(AfterSeatEntry)));
        }

        private static void AfterSeatEntry(CameraManager __instance, Kerbal __0, bool __result)
        {
            if (!__result || __instance.currentCameraMode != CameraManager.CameraMode.IVA ||
                __0 == null || __instance.IVACameraActiveKerbal != __0) return;
            var part = __0.InPart;
            var model = part == null ? null : part.internalModel;
            if (model == null || model.internalName != SSAGlassView.Internal) return;

            // Moving between crew seats can keep the IVA mode without a camera change event.
            SSAIvaDepth.Attach();

            var seat = __0.protoCrewMember?.seat;
            var eye = __0.eyeTransform;
            var camera = InternalCamera.Instance;
            if (seat == null || eye == null || camera == null || camera.transform.parent != eye) return;
            var local = model.transform.InverseTransformPoint(eye.position);
            float height = local.y;
            if (!Align(seat.seatTransformName, ref local)) return;

            // Apply once to the seat eye. KSP owns eyeInitialPos, zoom and look offsets.
            eye.position = model.transform.TransformPoint(local);
            Debug.Log($"[SSAAvionics] {seat.seatTransformName} HUD eye {height:F4} -> {local.y:F4} m");
        }

        internal static bool Align(string seat, ref Vector3 local)
        {
            float x;
            if (seat == "CMDSeat") x = .420f;
            else if (seat == "PLTSeat") x = -.420f;
            else return false;

            // Recognise the measured low eye point, independently of the crew model.
            // Leave custom camera mounts and already aligned seats alone.
            if ((local - new Vector3(x, .985f, -.254f)).sqrMagnitude > .01f * .01f) return false;
            local.y = 1.052f;
            return true;
        }
    }
}
