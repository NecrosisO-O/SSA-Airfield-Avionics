using System;
using System.Collections.Generic;
using System.Diagnostics;
using KerbalKonstructs.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SSAAirfield
{
    public static class FacilityLightUtil
    {
        // Layer 0 (Parts / aircraft) + Layer 15 (Local Scenery / KK airport pavement & structures)
        internal const int IlluminatedMask = (1 << 0) | (1 << 15);

        // Test hooks (always inactive during normal gameplay)
        public static bool DebugForceLightsOff = false;
        public static bool DebugForceLightsOn = false;
        public static float DebugReilPhaseOverride = -1f; // < 0 = live 2 Hz clock, 0.0 = flash peak, 0.5 = dark trough

        internal static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        internal static void CollectByPrefix(Transform root, string prefix, List<Transform> results)
        {
            if (root == null) return;
            if (root.name.StartsWith(prefix, StringComparison.Ordinal))
                results.Add(root);
            for (int i = 0; i < root.childCount; i++)
                CollectByPrefix(root.GetChild(i), prefix, results);
        }

        internal static float ClosestObserverDistance(Vector3 worldPos)
        {
            float best = float.MaxValue;
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel != null)
            {
                float dv = Vector3.Distance(vessel.transform.position, worldPos);
                if (dv < best) best = dv;
            }
            var cam = Camera.main;
            if (cam != null)
            {
                float dc = Vector3.Distance(cam.transform.position, worldPos);
                if (dc < best) best = dc;
            }
            return best;
        }

        internal static Light CreateSpotLight(Transform parent, string name, Color color, float range, float spotAngle, float intensity)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = color;
            light.range = range;
            light.spotAngle = spotAngle;
            light.intensity = intensity;
            light.renderMode = LightRenderMode.ForcePixel;
            light.shadows = LightShadows.None;
            light.cullingMask = IlluminatedMask;
            light.enabled = false;
            return light;
        }

        internal static Light CreatePointLight(Transform parent, string name, Color color, float range, float intensity)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.renderMode = LightRenderMode.ForcePixel;
            light.shadows = LightShadows.None;
            light.cullingMask = IlluminatedMask;
            light.enabled = false;
            return light;
        }
    }

    public abstract class NightFacility : StaticModule
    {
        OPFLightRig rig;
        Transform[] beacons;
        Vector3[] baseScale;
        bool active, night;
        float nextUpdate;

        protected void Start()
        {
            bool mast = this is ApronFloodlight;
            rig = new OPFLightRig(transform, mast);
            var nodes = new List<Transform>();
            FacilityLightUtil.CollectByPrefix(transform, mast ? "Floodlight_Obstruction" : "OPF_Red_", nodes);
            nodes.RemoveAll(t => t.name.EndsWith("_Housing"));
            beacons = nodes.ToArray();
            baseScale = nodes.ConvertAll(t => t.localScale).ToArray();
            Camera.onPreCull += OnPreCullCamera;
        }

        protected void OnDestroy()
        {
            Camera.onPreCull -= OnPreCullCamera;
            if (rig != null) rig.Dispose();
        }

        protected void LateUpdate()
        {
            if (rig == null || Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + .25f;
            bool dark = false;
            if (Planetarium.fetch != null && Planetarium.fetch.Sun != null)
            {
                double altitude = 90 - Vector3d.Angle((Vector3d)transform.up,
                    Planetarium.fetch.Sun.position - (Vector3d)transform.position);
                dark = altitude < (night ? 2 : 1);
            }
            bool nearby = FacilityLightUtil.ClosestObserverDistance(transform.position) < (active ? 650 : 600);
            if (FacilityLightUtil.DebugForceLightsOn) dark = nearby = true;
            if (FacilityLightUtil.DebugForceLightsOff) dark = false;
            if (night == dark && active == nearby) return;
            night = dark;
            active = nearby;
            rig.Set(night, active);
        }

        void OnPreCullCamera(Camera cam)
        {
            if (!cam || !gameObject.activeInHierarchy || (cam.cullingMask & (1 << 15)) == 0) return;
            for (int i = 0; i < beacons.Length; i++)
            {
                var b = beacons[i];
                if (b) b.localScale = baseScale[i] * Mathf.Clamp(Vector3.Distance(cam.transform.position, b.position) / 350, 1, 8);
            }
        }
    }

    public sealed class ApronFloodlight : NightFacility { }
    public sealed class OPFHangarLighting : NightFacility { }

    /// <summary>
    /// Attached to SSAA_FuelDepot south of OPF-2.
    /// Provides a real warm-amber ForcePixel PointLight under the refueling canopy within 320 m
    /// plus distance-scaled red obstruction glows atop the cryogenic spheres.
    /// </summary>
    public sealed class FuelDepotLighting : StaticModule
    {
        const float ActivateRangeM = 320f;
        const float DeactivateRangeM = 360f;

        Light workLight;
        readonly List<Transform> obsNodes = new List<Transform>();
        readonly List<Vector3> obsBaseScales = new List<Vector3>();
        bool active;

        void Start()
        {
            var anchor = FacilityLightUtil.FindChildRecursive(transform, "FuelDepot_WorkLight");
            if (anchor == null)
            {
                var fallback = new GameObject("FuelDepot_WorkLight_Fallback") { hideFlags = HideFlags.DontSave };
                fallback.transform.SetParent(transform, false);
                fallback.transform.localPosition = new Vector3(4.2f, 4.1f, 0f);
                anchor = fallback.transform;
            }
            workLight = FacilityLightUtil.CreatePointLight(
                anchor, "SSAA_FuelDepotPointLight", new Color(1.0f, 0.86f, 0.62f), 75f, 2.5f);

            FacilityLightUtil.CollectByPrefix(transform, "FuelDepot_Obstruction_", obsNodes);
            foreach (var n in obsNodes) obsBaseScales.Add(n.localScale);
            Camera.onPreCull += OnPreCullCamera;
            Debug.Log("[SSAAirfield] FuelDepotLighting initialized on " + gameObject.name);
        }

        void OnDestroy()
        {
            Camera.onPreCull -= OnPreCullCamera;
            if (workLight != null) Destroy(workLight.gameObject);
        }

        void LateUpdate()
        {
            if (workLight == null) return;
            if (FacilityLightUtil.DebugForceLightsOff) { active = false; workLight.enabled = false; return; }
            if (FacilityLightUtil.DebugForceLightsOn) { active = true; workLight.enabled = true; return; }
            float dist = FacilityLightUtil.ClosestObserverDistance(workLight.transform.position);
            if (!active && dist <= ActivateRangeM) active = true;
            else if (active && dist >= DeactivateRangeM) active = false;
            if (workLight.enabled != active) workLight.enabled = active;
        }

        void OnPreCullCamera(Camera cam)
        {
            if (cam == null || obsNodes.Count == 0 || !gameObject.activeInHierarchy) return;
            if ((cam.cullingMask & (1 << 15)) == 0) return;
            for (int i = 0; i < obsNodes.Count; i++)
            {
                var n = obsNodes[i];
                if (n == null) continue;
                float dist = Vector3.Distance(cam.transform.position, n.position);
                n.localScale = obsBaseScales[i] * Mathf.Clamp(dist / 350f, 1f, 8f);
            }
        }
    }

    /// <summary>
    /// Attached to SSAA_RunwayOps at the airport origin.
    /// 1) Manages 8 SLF-style 6000K xenon Touchdown Zone ForcePixel SpotLights (4 per end, proximity-activated
    ///    within 850 m so at most 4 TDZ lights are active at once).
    /// 2) Drives 4 ICAO/FAA L-849 REIL Runway End Identifier Strobe Lights at synchronized 2.0 Hz (65 ms crisp flash)
    ///    visible across wide +/-85 deg base-to-final angles out to 24 km 24/7.
    /// </summary>
    public sealed class RunwayOpsLighting : StaticModule
    {
        const float TdzActivateRangeM = 520f;
        const float TdzDeactivateRangeM = 580f;
        const double ReilPeriodSec = 0.50; // 2.0 Hz (120 flashes/min)
        const double ReilPulseSec = 0.068; // ~68 ms crisp high-energy strobe
        const float ReilMaxRangeM = 24000f;

        static readonly Stopwatch reilClock = Stopwatch.StartNew();

        readonly List<Light> tdz09L = new List<Light>();
        readonly List<Light> tdz27R = new List<Light>();
        bool active09L, active27R;

        sealed class ReilUnit
        {
            public Transform anchor;
            public GameObject flareGo;
            public MeshRenderer renderer;
            public MaterialPropertyBlock propBlock;
        }

        readonly List<ReilUnit> reils = new List<ReilUnit>();
        Mesh quadMesh;
        Material reilMat;
        int tintProp = -1;
        bool loggedReilDiag;

        void Start()
        {
            var tdzAnchors = new List<Transform>();
            FacilityLightUtil.CollectByPrefix(transform, "SLF_TDZ_Light_", tdzAnchors);
            Color xenonWhite = new Color(0.88f, 0.95f, 1.0f); // crisp 6000K SLF xenon cool-white
            foreach (var a in tdzAnchors)
            {
                // Elevate the virtual SpotLight emitter +8.5 m above the low-profile 2.55 m Xenon housing (11.05 m AGL)
                // placed safely on turf outside the +/-70 m shoulder (|Z|=76 m), aimed directly onto the runway centerline
                // ~86 m inward so Lambert N*L illuminates the full 120 m wide Touchdown Zone asphalt & landing aircraft.
                var rigGo = new GameObject("SSAA_SLF_Rig_" + a.name) { hideFlags = HideFlags.DontSave };
                rigGo.transform.SetParent(transform, false);
                Vector3 upDir = transform.up;
                Vector3 horizAim = Vector3.ProjectOnPlane(a.forward, upDir);
                if (horizAim.sqrMagnitude < 1e-4f) horizAim = a.forward;
                else horizAim.Normalize();
                Vector3 lightWorldPos = a.position + upDir * 8.5f;
                Vector3 groundTarget = a.position - upDir * 2.55f + horizAim * 86f;
                rigGo.transform.position = lightWorldPos;
                rigGo.transform.rotation = Quaternion.LookRotation(groundTarget - lightWorldPos, upDir);

                var light = FacilityLightUtil.CreateSpotLight(rigGo.transform, "SSAA_SLF_Spot_" + a.name, xenonWhite, 320f, 115f, 10.5f);
                if (a.name.Contains("09L")) tdz09L.Add(light);
                else tdz27R.Add(light);
            }

            BuildReilQuad();
            EnsureReilMaterial();
            var reilAnchors = new List<Transform>();
            FacilityLightUtil.CollectByPrefix(transform, "REIL_Strobe_", reilAnchors);
            foreach (var ra in reilAnchors)
            {
                // Unparented world-space billboard flare (matches AerodromeBeaconManager) so Unity renderer batching
                // and world rotation/scale work reliably on the very first Camera.onPreCull call.
                var go = new GameObject("SSAA_REIL_Flare_" + ra.name) { hideFlags = HideFlags.DontSave };
                go.layer = 15;
                go.transform.position = ra.position + ra.forward * 0.35f;
                go.transform.localScale = new Vector3(4f, 4f, 1f);
                go.AddComponent<MeshFilter>().sharedMesh = quadMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (reilMat != null) mr.sharedMaterial = reilMat;
                mr.forceRenderingOff = true;
                reils.Add(new ReilUnit { anchor = ra, flareGo = go, renderer = mr, propBlock = new MaterialPropertyBlock() });
            }

            Camera.onPreCull += OnPreCullCamera;
            Debug.Log("[SSAAirfield] RunwayOpsLighting initialized: SLF_09L=" + tdz09L.Count + ", SLF_27R=" + tdz27R.Count
                + ", REIL=" + reils.Count + ", reilMat=" + (reilMat != null ? (reilMat.shader ? reilMat.shader.name : "noShader") : "NULL"));
        }

        void OnDestroy()
        {
            Camera.onPreCull -= OnPreCullCamera;
            foreach (var l in tdz09L) if (l) Destroy(l.transform.parent != null && l.transform.parent.name.StartsWith("SSAA_SLF_Rig_") ? l.transform.parent.gameObject : l.gameObject);
            foreach (var l in tdz27R) if (l) Destroy(l.transform.parent != null && l.transform.parent.name.StartsWith("SSAA_SLF_Rig_") ? l.transform.parent.gameObject : l.gameObject);
            foreach (var u in reils) if (u.flareGo) Destroy(u.flareGo);
            if (quadMesh) Destroy(quadMesh);
            if (reilMat) Destroy(reilMat);
        }

        void BuildReilQuad()
        {
            quadMesh = new Mesh { name = "SSAA_REILFlareQuad" };
            quadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
            };
            quadMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            quadMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            quadMesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
            quadMesh.normals = new[] { -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward };
            quadMesh.RecalculateTangents();
            quadMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 800f);
        }

        void EnsureReilMaterial()
        {
            if (reilMat != null) return;
            var shader = Shader.Find("KSP/Particles/Additive") ?? Shader.Find("Particles/Additive") ?? Shader.Find("Legacy Shaders/Particles/Additive");
            var tex = GameDatabase.Instance.GetTexture("SSAAirfield/Models/Facilities/Beacon_Flare_White", false);
            if (shader == null || tex == null) return;
            reilMat = new Material(shader) { name = "SSAA_REIL_Additive", mainTexture = tex };
            string prop = reilMat.HasProperty("_TintColor") ? "_TintColor"
                        : reilMat.HasProperty("_Color") ? "_Color" : null;
            if (prop != null)
            {
                tintProp = Shader.PropertyToID(prop);
                reilMat.SetColor(tintProp, new Color(0.5f, 0.5f, 0.5f, 1f));
            }
        }

        void LateUpdate()
        {
            UpdateTdzGroup(tdz09L, ref active09L);
            UpdateTdzGroup(tdz27R, ref active27R);
            EnsureReilMaterial();
            if (reilMat != null)
            {
                for (int i = 0; i < reils.Count; i++)
                {
                    var u = reils[i];
                    if (u.renderer != null && u.renderer.sharedMaterial != reilMat)
                        u.renderer.sharedMaterial = reilMat;
                }
            }
        }

        static void UpdateTdzGroup(List<Light> group, ref bool state)
        {
            if (group.Count == 0) return;
            bool next;
            if (FacilityLightUtil.DebugForceLightsOff) next = false;
            else if (FacilityLightUtil.DebugForceLightsOn) next = true;
            else
            {
                // Average live world positions of all 4 TDZ lights (accurate across floating origin shifts & centered on TDZ).
                Vector3 liveCenter = Vector3.zero;
                int count = 0;
                for (int i = 0; i < group.Count; i++)
                {
                    if (group[i] != null) { liveCenter += group[i].transform.position; count++; }
                }
                if (count == 0) return;
                liveCenter /= count;
                float dist = FacilityLightUtil.ClosestObserverDistance(liveCenter);
                next = state ? (dist < TdzDeactivateRangeM) : (dist <= TdzActivateRangeM);
            }
            if (next != state || (group.Count > 0 && group[0].enabled != next))
            {
                state = next;
                for (int i = 0; i < group.Count; i++)
                    if (group[i] != null) group[i].enabled = state;
            }
        }

        void OnPreCullCamera(Camera cam)
        {
            if (cam == null || reils.Count == 0 || !gameObject.activeInHierarchy) return;
            if ((cam.cullingMask & (1 << 15)) == 0) return;
            string n = cam.name;
            if (n == "Camera ScaledSpace" || n == "GalaxyCamera" || n == "UIMainCamera" || n == "UIVectorCamera" || n.Contains("Map"))
                return;

            EnsureReilMaterial();
            if (reilMat == null) return;

            // Compute synchronized 2.0 Hz flash intensity (all 4 REIL units pulse cleanly)
            float phaseNorm;
            if (FacilityLightUtil.DebugReilPhaseOverride >= 0f)
                phaseNorm = Mathf.Repeat(FacilityLightUtil.DebugReilPhaseOverride, 1f);
            else
                phaseNorm = (float)((reilClock.Elapsed.TotalSeconds % ReilPeriodSec) / ReilPeriodSec);

            float duty = (float)(ReilPulseSec / ReilPeriodSec); // ~0.136
            float pulse;
            if (phaseNorm < duty)
            {
                // Sharp rise, fast decay condenser-discharge strobe envelope
                float u = phaseNorm / duty;
                pulse = Mathf.Sin(u * Mathf.PI);
                pulse = Mathf.Pow(Mathf.Clamp01(pulse), 0.55f);
            }
            else
            {
                pulse = 0f;
            }

            Vector3 camPos = cam.transform.position;
            Quaternion camRot = cam.transform.rotation;

            for (int i = 0; i < reils.Count; i++)
            {
                var u = reils[i];
                if (u.renderer == null || u.anchor == null) continue;
                if (pulse < 0.02f)
                {
                    u.renderer.forceRenderingOff = true;
                    continue;
                }
                Vector3 pos = u.anchor.position + u.anchor.forward * 0.35f;
                Vector3 toCam = camPos - pos;
                float dist = toCam.magnitude;
                if (dist < 1f || dist > ReilMaxRangeM)
                {
                    u.renderer.forceRenderingOff = true;
                    continue;
                }
                // Wide +/-85 deg approach hemisphere (local +Z faces outward toward arriving aircraft)
                Vector3 dir = toCam / dist;
                float dotFwd = Vector3.Dot(dir, u.anchor.forward);
                if (dotFwd < 0.05f) // behind threshold (rolling away) -> hidden to avoid blinding departing pilots
                {
                    u.renderer.forceRenderingOff = true;
                    continue;
                }
                float hemiMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.25f, dotFwd));
                float distFade = dist <= 12000f ? 1f : Mathf.Lerp(1f, 0.45f, Mathf.Clamp01((dist - 12000f) / 12000f));
                float intensity = pulse * hemiMask * distFade;
                if (intensity < 0.02f)
                {
                    u.renderer.forceRenderingOff = true;
                    continue;
                }

                u.flareGo.transform.position = pos;
                u.flareGo.transform.rotation = camRot;
                float size = Mathf.Max(4.0f, dist * 0.018f) * (0.45f + 0.55f * intensity);
                u.flareGo.transform.localScale = new Vector3(size, size, 1f);

                if (u.renderer.sharedMaterial != reilMat) u.renderer.sharedMaterial = reilMat;
                if (tintProp >= 0)
                {
                    float amp = Mathf.Clamp(intensity * 1.0f, 0f, 1.0f);
                    u.propBlock.SetColor(tintProp, new Color(0.95f * amp, 0.98f * amp, 1.0f * amp, Mathf.Clamp01(intensity)));
                    u.renderer.SetPropertyBlock(u.propBlock);
                }
                u.renderer.forceRenderingOff = false;
                if (FacilityLightUtil.DebugReilPhaseOverride >= 0f && !loggedReilDiag && u.anchor.name.Contains("09L_N"))
                {
                    loggedReilDiag = true;
                    Debug.Log("[SSAAirfield] REIL render diag: cam=" + cam.name + " dist=" + dist.ToString("F1")
                        + " dotFwd=" + dotFwd.ToString("F3") + " hemiMask=" + hemiMask.ToString("F3")
                        + " pulse=" + pulse.ToString("F3") + " size=" + size.ToString("F1") + " tintProp=" + tintProp);
                }
            }
        }
    }
}
