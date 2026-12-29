using UnityEngine;

namespace SSAAvionics
{
    // EVE composites shadows after the opaque cabin. Without an IVA depth texture
    // it can sample the outside camera's depth, leaving outlines of parts on the panel.
    [DisallowMultipleComponent]
    internal sealed class SSAIvaDepth : MonoBehaviour
    {
        private Camera _camera;
        private bool _addedDepth;

        internal static void Attach()
        {
            if (!SSAGlassView.Inside) return;
            var iva = InternalCamera.Instance;
            if (iva == null || iva.GetComponent<SSAIvaDepth>() != null || !InSuperGlass(iva)) return;
            iva.gameObject.AddComponent<SSAIvaDepth>();
        }

        private static bool InSuperGlass(InternalCamera iva)
        {
            var manager = CameraManager.Instance;
            InternalModel model;
            if (manager.currentCameraMode == CameraManager.CameraMode.IVA)
            {
                var crew = manager.IVACameraActiveKerbal;
                var part = crew == null ? null : crew.InPart;
                model = part == null ? null : part.internalModel;
            }
            else
            {
                // A fixed internal view can belong to a different part than the last seat.
                model = iva.GetComponentInParent<InternalModel>();
            }
            return model != null && model.internalName == SSAGlassView.Internal;
        }

        private void Awake() => _camera = GetComponent<Camera>();

        // TUFX and other camera callbacks can still change depthTextureMode during culling.
        // Read the final flags just before drawing, then release only the bit we requested.
        private void OnPreRender()
        {
            if (_camera == null || (_camera.depthTextureMode & DepthTextureMode.Depth) != 0) return;
            if (!SSAGlassView.Inside || InternalCamera.Instance == null ||
                InternalCamera.Instance.gameObject != gameObject || !InSuperGlass(InternalCamera.Instance)) return;

            // EVE is optional and may register its renderer after the camera change.
            var shadows = GetComponent("ScreenSpaceShadowsRenderer") as Behaviour;
            if (shadows == null || !shadows.isActiveAndEnabled) return;
            _camera.depthTextureMode |= DepthTextureMode.Depth;
            _addedDepth = true;
        }

        private void OnPostRender() => Restore();
        private void OnDisable() => Restore();

        private void Restore()
        {
            if (!_addedDepth) return;
            if (_camera != null) _camera.depthTextureMode &= ~DepthTextureMode.Depth;
            _addedDepth = false;
        }
    }
}
