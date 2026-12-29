using System;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>Owns only the optics. MAS owns the screen material, texture and brightness.</summary>
    internal sealed class SSAHudOptics
    {
        private static readonly int Deck = Shader.PropertyToID("_LensToDeck");
        private static readonly int Eye = Shader.PropertyToID("_Eye");
        private static readonly int Projection = Shader.PropertyToID("_Projection");
        private Transform _screen;
        private Material _material;
        private bool _disabled;
        private Vector3[] _rim;
        private Vector2[] _aperture;
        private Matrix4x4 _deck;

        internal static Vector3 DesignEye(int side) => new Vector3(side == 0 ? .420f : -.420f, 1.052f, -.254f);

        internal void Bind(InternalProp prop, int side)
        {
            if (_disabled || prop == null || prop.internalModel == null) return;
            try
            {
                if (_material == null || _screen == null)
                {
                    _screen = prop.FindModelTransform("HUDScreenObj");
                    if (_screen == null) return;
                    var renderer = _screen.GetComponent<Renderer>();
                    if (renderer == null || renderer.sharedMaterial == null ||
                        !(renderer.sharedMaterial.mainTexture is RenderTexture)) return;
                    SSAOptics.Load();
                    var shader = SSAOptics.Combiner;
                    if (shader == null) { _disabled = true; return; }
                    var mat = renderer.material;
                    // Keep the instance cached by MASMonitor and MASComponentColorShift.
                    var texture = mat.mainTexture;
                    var brightness = mat.color;
                    mat.shader = shader;
                    mat.renderQueue = shader.renderQueue;
                    mat.mainTexture = texture;
                    mat.color = brightness;
                    mat.SetVector(Eye,DesignEye(side));
                    mat.SetVector(Projection,SSAHudRenderer.Projection(side));
                    _material = mat;
                    var filter = _screen.GetComponent<MeshFilter>();
                    var mesh = filter == null ? null : filter.sharedMesh;
                    if (mesh != null && mesh.isReadable)
                    {
                        // The exported lens is a convex triangle fan. Discard
                        // its centre, then order the rim once in lens space.
                        _rim = Array.FindAll(mesh.vertices, p => p.sqrMagnitude > 1e-8f);
                        Array.Sort(_rim, (a,b) => Math.Atan2(a.y,a.x).CompareTo(Math.Atan2(b.y,b.x)));
                        _aperture = new Vector2[_rim.Length];
                    }
                    Debug.Log("[SSAAvionics] HUD optics active side=" + side + " shader=" + shader.name);
                }
                // The mounting transform can change with the stow animation. Head movement
                // itself is sampled by the GPU for each camera, even between MAS repaints.
                _deck = prop.internalModel.transform.worldToLocalMatrix * _screen.localToWorldMatrix;
                _material.SetMatrix(Deck,_deck);
            }
            catch (Exception ex)
            {
                _disabled = true;
                Debug.LogWarning("[SSAAvionics] HUD optics unavailable: " + ex);
            }
        }

        internal Vector3d ViewOrigin(InternalProp prop, int side, Vessel vessel, out Vector2[] aperture)
        {
            aperture = null;
            if (prop == null || prop.internalModel == null || InternalSpace.Instance == null ||
                FlightGlobals.ActiveVessel != vessel) return vessel.CoMD;
            Transform deck = prop.internalModel.transform;
            var point = DesignEye(side);
            var camera = InternalCamera.Instance;
            if (camera != null)
            {
                var local = deck.InverseTransformPoint(camera.transform.position);
                // The opposite combiner still receives MAS ticks while outside its eye box.
                if ((local-point).sqrMagnitude < .25f*.25f) point = local;
            }
            if (!_disabled && _rim != null && _rim.Length >= 3 &&
                SSAHudRenderer.ProjectRim(_deck,point,side,_rim,_aperture)) aperture = _aperture;
            return InternalSpace.InternalToWorld(deck.TransformPoint(point));
        }
    }
}
