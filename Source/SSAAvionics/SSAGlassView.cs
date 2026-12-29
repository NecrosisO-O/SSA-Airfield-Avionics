using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Own glass of the SuperGlass cabin: window panes, their cut edges and the HUD lenses get the shaders of the optics
    /// bundle, and once per frame the light they need (daylight, lamps, screens, sky, ground, sun). Without the bundle
    /// (other platforms) the stock materials of the model stay.
    /// </summary>
    internal static class SSAGlassView
    {
        internal const string Internal = "SSA_Mk3SuperGlass_IVA";

        /// <summary>Light on the glass in cabin coordinates; plain numbers so that it can be checked without the game.</summary>
        internal struct Light4
        {
            internal Vector4 Cabin, Up, Sky, Ground, Sun;

            /// <param name="up">away from the ground (cabin)</param><param name="toSun">towards the sun (cabin)</param>
            /// <param name="air">pressure / sea level pressure</param><param name="shine">intensity of KSP's sun light where the ship is, 0 in shadow</param>
            /// <param name="low">radius of the body / distance from its centre</param>
            internal static Light4 Of(Vector3 up, Vector3 toSun, float air, float shine, float low, float ambient, float lamps, float map, bool power)
            {
                float high = Vector3.Dot(up, toSun);
                float lit = Smooth(-.10f, .18f, high);
                float haze = Mathf.Pow(Mathf.Clamp01(air), .45f);
                float outside = Mathf.Clamp01(Mathf.Max(lit * Mathf.Lerp(.45f, 1, haze), .30f * Mathf.Clamp01(shine)));
                var l = new Light4();
                l.Cabin = new Vector4(Mathf.Clamp(.5f * ambient / .45f + .5f * shine / 1.15f, 0, 1.25f), Mathf.Clamp(lamps, 0, 2), Mathf.Clamp(map, 0, 1.5f), power ? 1 : 0);
                low = Mathf.Clamp01(low);
                l.Up = new Vector4(up.x, up.y, up.z, -Mathf.Sqrt(1 - low * low));
                float s = lit * haze, g = Mathf.Max(lit, .02f);
                l.Sky = new Vector4(.50f * s, .61f * s, .74f * s, outside);
                l.Ground = new Vector4(.20f * g, .25f * g, .25f * g, 0);
                l.Sun = new Vector4(toSun.x, toSun.y, toSun.z, Mathf.Clamp01(shine));
                return l;
            }

            private static float Smooth(float a, float b, float x)
            {
                x = Mathf.Clamp01((x - a) / (b - a));
                return x * x * (3 - 2 * x);
            }
        }

        private struct Surface
        {
            internal Renderer Target;
            internal Material Original;
        }

        private sealed class Cabin
        {
            internal InternalModel Model;
            internal readonly List<Surface> Glass = new List<Surface>();
            internal readonly Dictionary<string, Light> Lamps = new Dictionary<string, Light>();
            internal float Lamp(string name) => Lamps.TryGetValue(name, out Light l) && l != null && l.isActiveAndEnabled ? l.intensity : 0;
            internal void Release()
            {
                foreach (Surface s in Glass) if (s.Original != null) Object.Destroy(s.Original);
            }
        }

        private static readonly int Deck = Shader.PropertyToID("_SSADeck"), LightId = Shader.PropertyToID("_SSALight"), Up = Shader.PropertyToID("_SSAUp"),
            Sky = Shader.PropertyToID("_SSASky"), Ground = Shader.PropertyToID("_SSAGround"), SunId = Shader.PropertyToID("_SSASun"), Warm = Shader.PropertyToID("_SSAWarm");
        private static readonly List<Cabin> Cabins = new List<Cabin>();
        private static bool _off;

        internal static bool Inside
        {
            get
            {
                var cameras = CameraManager.Instance;
                return HighLogic.LoadedSceneIsFlight && cameras != null && FlightGlobals.ActiveVessel != null &&
                    (cameras.currentCameraMode == CameraManager.CameraMode.IVA || cameras.currentCameraMode == CameraManager.CameraMode.Internal);
            }
        }

        /// <summary>New cabins (camera changes, docking, reloads).</summary>
        internal static void Refresh()
        {
            if (_off || !Inside) return;
            for (int i = Cabins.Count - 1; i >= 0; i--)
                if (Cabins[i].Model == null)
                {
                    Cabins[i].Release();
                    Cabins.RemoveAt(i);
                }
            foreach (Part p in FlightGlobals.ActiveVessel.parts)
                if (p.internalModel != null && p.internalModel.internalName == Internal && !Cabins.Exists(c => c.Model == p.internalModel)) Dress(p.internalModel);
        }

        private static void Dress(InternalModel model)
        {
            if (!SSAOptics.Ready) { _off = true; return; }
            var cabin = new Cabin { Model = model };
            int panes = Put(cabin, model.transform, "Mk3_OpticalGlass", SSAOptics.Pane), edges = Put(cabin, model.transform, "Mk3_GlassEdge", SSAOptics.Edge), lenses = 0;
            foreach (InternalProp prop in model.props)
                if (prop != null && prop.propName != null && prop.propName.StartsWith("SSA_HUDCombiner", System.StringComparison.Ordinal))
                    lenses += Put(cabin, prop.transform, "Hud_Glass", SSAOptics.Lens) + Put(cabin, prop.transform, "Hud_GlassEdge", SSAOptics.LensEdge);
            foreach (Light l in model.GetComponentsInChildren<Light>(true)) cabin.Lamps[l.name] = l;
            Cabins.Add(cabin);
            Debug.Log($"[SSAAvionics] glass of {model.internalName}: {panes} pane, {edges} edge and {lenses} lens renderers, {cabin.Lamps.Count} lamps");
        }

        private static int Put(Cabin cabin, Transform root, string node, Shader shader)
        {
            int n = 0;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != node) continue;
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
                {
                    var mat = new Material(shader) { name = "SSA " + node };
                    mat.SetTexture("_MirrorA", SSAOptics.MirrorA);
                    mat.SetTexture("_MirrorB", SSAOptics.MirrorB);
                    mat.SetTexture("_MirrorC", SSAOptics.MirrorC);
                    r.sharedMaterial = mat;
                    cabin.Glass.Add(new Surface { Target = r, Original = mat });
                    n++;
                }
            }
            return n;
        }

        /// <summary>Called every frame.</summary>
        internal static void Frame()
        {
            if (_off || Cabins.Count == 0 || !Inside || InternalSpace.Instance == null) return;
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody body = v.mainBody;
            Sun star = Sun.Instance;
            if (body == null || star == null || star.sun == null) return;
            Vector3d away = v.CoMD - body.position, light = star.sun.position - v.CoMD;
            Quaternion turn = InternalSpace.WorldToInternal(Quaternion.identity);
            float air = body.atmosphere && body.atmospherePressureSeaLevel > 0 ? (float)(v.staticPressurekPa / body.atmospherePressureSeaLevel) : 0;
            float shine = v.directSunlight && star.sunLight != null ? star.sunLight.intensity : 0;
            Color a = RenderSettings.ambientLight;
            float ambient = .30f * a.r + .59f * a.g + .11f * a.b;
            bool power = SSAAvionicsBootstrap.Powered(v);
            foreach (Cabin c in Cabins)
            {
                if (c.Model == null) continue;
                Transform t = c.Model.transform;
                float lamps = .45f * c.Lamp("Light_FwdFlood") / 1.05f + .30f * c.Lamp("Light_OverheadDome") / .72f + .25f * c.Lamp("Light_AftDock") / .90f + .30f * c.Lamp("Light_Emer") / .45f;
                float map = .75f * (c.Lamp("Light_MapL") + c.Lamp("Light_MapR")) / 5.2f + .25f * c.Lamp("Light_Chart") / 1.8f;
                Light4 l = Light4.Of(t.InverseTransformDirection(turn * (Vector3)away.normalized), t.InverseTransformDirection(turn * (Vector3)light.normalized),
                    air, shine, (float)(body.Radius / away.magnitude), ambient, lamps, map, power);
                Matrix4x4 deck = t.worldToLocalMatrix;
                float warm = SSACabinLight.Level(c.Model);
                foreach (Surface s in c.Glass)
                {
                    // IVA can instantiate a copy after Dress. Follow the renderer without creating another copy.
                    if (s.Target == null || s.Original == null) continue;
                    Material m = s.Target.sharedMaterial;
                    if (m == null || (m != s.Original && m.shader != s.Original.shader)) continue;
                    m.SetMatrix(Deck, deck);
                    m.SetVector(LightId, l.Cabin);
                    m.SetVector(Up, l.Up);
                    m.SetVector(Sky, l.Sky);
                    m.SetVector(Ground, l.Ground);
                    m.SetVector(SunId, l.Sun);
                    m.SetFloat(Warm, warm);
                }
            }
        }

        internal static void Clear()
        {
            foreach (Cabin c in Cabins) c.Release();
            Cabins.Clear();
        }

        internal static void Fail(System.Exception ex)
        {
            _off = true;
            Debug.LogWarning("[SSAAvionics] glass light stopped: " + ex);
        }
    }
}
