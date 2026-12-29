using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Warm ambient light of the SuperGlass cabin, dimmed by the overhead FLOOD knob. The light of the hidden lines is worked
    /// out beforehand (SSA/CabinLight); here every matt surface of the cabin, the props and the crew gets that shader as a
    /// second layer, and the knob is handed over once per frame. It takes the place of the white lamp Light_FwdFlood, which
    /// stays dark while this works and comes back where the optics bundle is not available.
    /// </summary>
    internal static class SSACabinLight
    {
        private const float FadeSeconds = 0.5f;

        private sealed class Cabin
        {
            internal InternalModel Model;
            internal readonly Dictionary<Look, Material> Layers = new Dictionary<Look, Material>();
            internal float Level;
            internal bool On;
        }

        /// <summary>What a layer needs to know about the surface below; surfaces that look alike share one.</summary>
        private struct Look : System.IEquatable<Look>
        {
            internal Texture Texture; internal Vector4 Place; internal Color Tint;
            public bool Equals(Look o) => Texture == o.Texture && Place.Equals(o.Place) && Tint.Equals(o.Tint);
            public override bool Equals(object o) => o is Look l && Equals(l);
            public override int GetHashCode() => (Texture != null ? Texture.GetInstanceID() : 0) ^ Place.GetHashCode() ^ Tint.GetHashCode() * 397;
        }

        private static readonly int Deck = Shader.PropertyToID("_SSADeck"), Warm = Shader.PropertyToID("_SSAWarm"),
            MainTex = Shader.PropertyToID("_MainTex"), Tint = Shader.PropertyToID("_Color");
        private static readonly List<Cabin> Cabins = new List<Cabin>();
        private static readonly List<Material> Had = new List<Material>();
        private static bool _off;

        /// <summary>The ambient light can be shown here; otherwise the white lamp has to do.</summary>
        internal static bool Works
        {
            get
            {
                if (_off) return false;
                try { if (!SSAOptics.AmbientReady) _off = true; }
                catch (System.Exception ex) { Fail(ex); }
                return !_off;
            }
        }

        /// <summary>Knob position 0..1 as shown at the moment (fading).</summary>
        internal static float Level(InternalModel model)
        {
            foreach (Cabin c in Cabins) if (c.Model == model) return c.Level;
            return 0;
        }

        /// <summary>Plain decisions, checked without the game.</summary>
        internal static class Rule
        {
            /// <summary>Wanted knob position: nothing without power, everything with STORM.</summary>
            internal static float Wanted(bool powered, bool storm, double knob) => !powered ? 0 : storm ? 1 : Mathf.Clamp01((float)knob);

            /// <summary>Light_FwdFlood: STORM, or the stand-in for the ambient light.</summary>
            internal static double WhiteFlood(bool powered, bool storm, double knob, bool works) => !powered ? 0 : storm ? 1.9 : works ? 0 : 1.9 * knob;

            /// <summary>Surfaces that take light: opaque ones with a shader of the game. Screens in full brightness, glass and lettering do not.</summary>
            // In IVA a translucent material can move from its shader's queue 3000 to 1999.
            internal static bool Takes(string shader, int queue, int shaderQueue, bool crew) =>
                queue <= 2500 && shaderQueue <= 2500 && shader.IndexOf("Unlit", System.StringComparison.Ordinal) < 0 && !shader.StartsWith("SSA/", System.StringComparison.Ordinal)
                && (crew || shader.StartsWith("KSP/", System.StringComparison.Ordinal));
        }

        /// <summary>New cabins, crew members and props; called once a second and after changes of the camera.</summary>
        internal static void Refresh()
        {
            if (!SSAGlassView.Inside || !Works) return;
            for (int i = Cabins.Count - 1; i >= 0; i--)
                if (Cabins[i].Model == null)
                {
                    foreach (Material m in Cabins[i].Layers.Values) Object.Destroy(m);
                    Cabins.RemoveAt(i);
                }
            foreach (Part p in FlightGlobals.ActiveVessel.parts)
            {
                InternalModel model = p.internalModel;
                if (model == null || model.internalName != SSAGlassView.Internal) continue;
                Cabin cabin = Cabins.Find(c => c.Model == model);
                bool fresh = cabin == null;
                if (fresh) Cabins.Add(cabin = new Cabin { Model = model, Level = SSAAvionicsBootstrap.AmbientLight(FlightGlobals.ActiveVessel) });
                int added = Cover(cabin, model.transform);
                foreach (InternalProp prop in model.props) if (prop != null) added += Cover(cabin, prop.transform);
                foreach (InternalSeat seat in model.seats) if (seat != null && seat.kerbalRef != null) added += Cover(cabin, seat.kerbalRef.transform, crew: true);
                if (fresh) Debug.Log($"[SSAAvionics] ambient light of {model.internalName}: {added} surfaces, {cabin.Layers.Count} layers");
            }
        }

        private static int Cover(Cabin cabin, Transform root, bool crew = false)
        {
            int n = 0;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                r.GetSharedMaterials(Had);
                if (Had.Count == 0 || Had[0] == null || Had[Had.Count - 1] == null || Had[Had.Count - 1].shader == SSAOptics.Ambient) continue;
                Material below = Had[Had.Count - 1];                   // Unity draws a surplus material over the last part of the mesh
                Shader shader = below.shader;
                if (!Rule.Takes(shader.name, below.renderQueue, shader.renderQueue, crew || r.GetComponentInParent<Kerbal>() != null)) continue;
                Had.Add(Layer(cabin, below));
                r.sharedMaterials = Had.ToArray();
                n++;
            }
            Had.Clear();
            return n;
        }

        private static Material Layer(Cabin cabin, Material below)
        {
            var look = new Look { Tint = below.HasProperty(Tint) ? below.color : Color.white };
            if (below.HasProperty(MainTex))
            {
                Vector2 scale = below.mainTextureScale, offset = below.mainTextureOffset;
                look.Texture = below.mainTexture;
                look.Place = new Vector4(scale.x, scale.y, offset.x, offset.y);
            }
            else look.Place = new Vector4(1, 1, 0, 0);
            if (cabin.Layers.TryGetValue(look, out Material m) && m != null) return m;
            m = new Material(SSAOptics.Ambient) { name = "SSA ambient light", color = look.Tint, mainTexture = look.Texture,
                mainTextureScale = new Vector2(look.Place.x, look.Place.y), mainTextureOffset = new Vector2(look.Place.z, look.Place.w) };
            m.SetTexture("_Light", SSAOptics.LightBox);
            m.SetShaderPassEnabled("Always", cabin.On);
            return cabin.Layers[look] = m;
        }

        /// <summary>Called every frame, before the glass.</summary>
        internal static void Frame()
        {
            if (_off || Cabins.Count == 0 || !SSAGlassView.Inside) return;
            float wanted = SSAAvionicsBootstrap.AmbientLight(FlightGlobals.ActiveVessel);
            foreach (Cabin c in Cabins)
            {
                if (c.Model == null) continue;
                c.Level = Mathf.MoveTowards(c.Level, wanted, Time.unscaledDeltaTime / FadeSeconds);
                bool on = c.Level > 0.001f;
                if (on != c.On)
                {
                    c.On = on;
                    foreach (Material m in c.Layers.Values) m.SetShaderPassEnabled("Always", on);           // off: costs nothing
                }
                if (!on) continue;
                Matrix4x4 deck = c.Model.transform.worldToLocalMatrix;
                foreach (Material m in c.Layers.Values)
                {
                    m.SetMatrix(Deck, deck);
                    m.SetFloat(Warm, c.Level);
                }
            }
        }

        internal static void Clear()
        {
            foreach (Cabin c in Cabins) foreach (Material m in c.Layers.Values) if (m != null) Object.Destroy(m);
            Cabins.Clear();
        }

        internal static void Fail(System.Exception ex)
        {
            _off = true;
            foreach (Cabin c in Cabins)
            {
                c.Level = 0;
                foreach (Material m in c.Layers.Values) if (m != null) m.SetShaderPassEnabled("Always", false);
            }
            Debug.LogWarning("[SSAAvionics] ambient light stopped, white lamp instead: " + ex);
        }
    }
}
