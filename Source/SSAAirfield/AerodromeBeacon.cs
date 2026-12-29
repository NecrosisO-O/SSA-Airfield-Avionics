using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using KerbalKonstructs.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SSAAirfield
{
    /// <summary>
    /// KK StaticModule attached to SSAA_BeaconTower.
    /// Drives smooth 12 RPM physical rotation of Beacon_RotatingHead (L-802A drum + 120m volumetric beams),
    /// keeps the 2 red obstruction light sprites camera-facing 24/7, and binds the tower to AerodromeBeaconManager
    /// for 0..100 km horizon-checked directional white/green optical flashes.
    /// </summary>
    public sealed class AerodromeBeacon : StaticModule
    {
        public string rpm = "12";

        internal Transform rotatingHead;
        internal float rpmValue = 12f;
        readonly List<Transform> obstructionSprites = new List<Transform>();
        readonly List<Vector3> obstructionBaseScales = new List<Vector3>();

        void Start()
        {
            float parsed;
            if (Single.TryParse(rpm, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && parsed > 0.5f && parsed <= 60f)
                rpmValue = parsed;

            rotatingHead = FindChildRecursive(transform, "Beacon_RotatingHead");
            if (rotatingHead == null)
                Debug.LogWarning("[SSAAirfield] AerodromeBeacon: Beacon_RotatingHead transform not found on " + gameObject.name);

            Material whiteMat = ExtractFlareMaterial("Beacon_FlareMat_White");
            Material greenMat = ExtractFlareMaterial("Beacon_FlareMat_Green");

            foreach (string obsName in new[] { "Beacon_Obstruction_A", "Beacon_Obstruction_B" })
            {
                var obs = FindChildRecursive(transform, obsName);
                if (obs != null)
                {
                    obstructionSprites.Add(obs);
                    obstructionBaseScales.Add(obs.localScale);
                }
            }

            AerodromeBeaconManager.RegisterActiveTower(this, whiteMat, greenMat);
            Debug.Log("[SSAAirfield] AerodromeBeacon initialized on " + gameObject.name + " at " + rpmValue.ToString("F1", CultureInfo.InvariantCulture) + " RPM.");
        }

        void OnDestroy()
        {
            AerodromeBeaconManager.UnregisterActiveTower(this);
        }

        void LateUpdate()
        {
            if (rotatingHead != null)
            {
                float yaw = AerodromeBeaconManager.GetPhaseAngleDeg(rpmValue);
                rotatingHead.localRotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        internal void UpdateObstructionForCamera(Camera cam)
        {
            if (obstructionSprites.Count == 0 || !gameObject.activeInHierarchy) return;
            Vector3 camPos = cam.transform.position;
            for (int i = 0; i < obstructionSprites.Count; i++)
            {
                var t = obstructionSprites[i];
                if (t == null) continue;
                float dist = Vector3.Distance(camPos, t.position);
                // Beacon_Obstruction_A/B are multi-directional crossed glow cards; scale gently with distance 24/7.
                float scaleMul = Mathf.Clamp(dist / 350f, 1f, 10f);
                t.localScale = obstructionBaseScales[i] * scaleMul;
            }
        }

        Material ExtractFlareMaterial(string childName)
        {
            var t = FindChildRecursive(transform, childName);
            if (t == null) return null;
            var r = t.GetComponent<MeshRenderer>();
            if (r == null) return null;
            var mat = r.sharedMaterial;
            r.enabled = false;
            return mat;
        }

        static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }

    /// <summary>
    /// Persistent long-range optical controller for SSAA_BeaconTower (0..100+ km, 24/7 full intensity).
    /// Renders camera-facing directional white/green sweeping starburst flashes even beyond KK's 25 km
    /// static visibility range, strictly clipped by Kerbin's spherical horizon.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class AerodromeBeaconManager : MonoBehaviour
    {
        // Optional test hook (< 0 = live continuous 12 RPM rotation).
        public static float DebugAngleOverrideDeg = -1f;

        const float DefaultRpm = 12f;
        const float BeaconHeadHeightOffsetM = 32.30f;
        const float MaxRangeM = 115000f;
        const float KscHeadingOffsetDeg = 0.40f; // KSC_Builtin +X is 90.4 deg true (+Z is 0.4 deg true)

        static AerodromeBeaconManager instance;
        static readonly Stopwatch phaseClock = Stopwatch.StartNew();

        sealed class BeaconRecord
        {
            public string uuid;
            public string bodyName;
            public double latitude;
            public double longitude;
            public double altitudeM;
            public float rpm = DefaultRpm;
            public AerodromeBeacon activeTower;
            public GameObject flareGo;
            public MeshRenderer flareRenderer;
            public MaterialPropertyBlock propBlock;
        }

        readonly List<BeaconRecord> beacons = new List<BeaconRecord>();
        Mesh quadMesh;
        Material whiteMat;
        Material greenMat;
        int whiteColorProp = -1;
        int greenColorProp = -1;
        Color whiteBaseColor = Color.white;
        Color greenBaseColor = new Color(0.55f, 1.0f, 0.72f, 1f);
        float nextScanTime;

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
            BuildQuadMesh();
        }

        void OnEnable()
        {
            Camera.onPreCull += OnCameraPreCull;
        }

        void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            foreach (var b in beacons)
                if (b.flareGo) Destroy(b.flareGo);
            beacons.Clear();
            if (quadMesh) Destroy(quadMesh);
        }

        public static float GetPhaseAngleDeg(float rpm)
        {
            if (DebugAngleOverrideDeg >= 0f)
                return Mathf.Repeat(DebugAngleOverrideDeg, 360f);
            double deg = phaseClock.Elapsed.TotalSeconds * rpm * 6.0; // 12 RPM => 72 deg/s => 24 flashes/min (white/green every 2.5s)
            return (float)(deg % 360.0);
        }

        public static void RegisterActiveTower(AerodromeBeacon tower, Material whiteTemplate, Material greenTemplate)
        {
            if (instance == null || tower == null) return;
            instance.AdoptTemplates(whiteTemplate, greenTemplate);
            instance.BindTower(tower);
        }

        public static void UnregisterActiveTower(AerodromeBeacon tower)
        {
            if (instance == null || tower == null) return;
            foreach (var b in instance.beacons)
                if (b.activeTower == tower) b.activeTower = null;
        }

        void Update()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.SPACECENTER)
                return;
            if (Time.realtimeSinceStartup >= nextScanTime)
            {
                nextScanTime = Time.realtimeSinceStartup + 2.0f;
                DiscoverBeaconStatics();
            }
        }

        void BuildQuadMesh()
        {
            quadMesh = new Mesh { name = "SSAA_BeaconFlareQuad" };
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
            // Front normal faces -Z so when rotation = cam.transform.rotation it faces directly toward the camera.
            quadMesh.normals = new[] { -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward };
            quadMesh.RecalculateTangents();
            quadMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
        }

        void AdoptTemplates(Material whiteTemplate, Material greenTemplate)
        {
            // Prefer KSP/Particles/Additive (pure fragment Blend SrcAlpha One, zero tangent/viewDir surface-shader issues).
            var particleAdd = Shader.Find("KSP/Particles/Additive") ?? Shader.Find("Particles/Additive") ?? Shader.Find("Legacy Shaders/Particles/Additive");
            if (whiteMat == null && whiteTemplate != null)
            {
                if (particleAdd != null && whiteTemplate.mainTexture != null)
                    whiteMat = new Material(particleAdd) { name = "SSAA_BeaconFlare_White", mainTexture = whiteTemplate.mainTexture };
                else
                    whiteMat = new Material(whiteTemplate);
                ConfigureColorProp(whiteMat, out whiteColorProp, out whiteBaseColor, Color.white);
                Debug.Log("[SSAAirfield] Beacon white flare shader: " + (whiteMat.shader ? whiteMat.shader.name : "NULL") + ", tex: " + (whiteMat.mainTexture ? whiteMat.mainTexture.name : "NULL"));
            }
            if (greenMat == null && greenTemplate != null)
            {
                if (particleAdd != null && greenTemplate.mainTexture != null)
                    greenMat = new Material(particleAdd) { name = "SSAA_BeaconFlare_Green", mainTexture = greenTemplate.mainTexture };
                else
                    greenMat = new Material(greenTemplate);
                ConfigureColorProp(greenMat, out greenColorProp, out greenBaseColor, new Color(0.55f, 1.0f, 0.72f, 1f));
            }
        }

        void EnsureMaterials()
        {
            if (whiteMat != null && greenMat != null) return;
            var shader = Shader.Find("KSP/Particles/Additive") ?? Shader.Find("Particles/Additive") ?? Shader.Find("Legacy Shaders/Particles/Additive");
            if (shader == null) return;

            if (whiteMat == null)
            {
                var tex = GameDatabase.Instance.GetTexture("SSAAirfield/Models/Facilities/Beacon_Flare_White", false);
                if (tex != null)
                {
                    whiteMat = new Material(shader) { name = "SSAA_BeaconFlare_White", mainTexture = tex };
                    ConfigureColorProp(whiteMat, out whiteColorProp, out whiteBaseColor, Color.white);
                }
            }
            if (greenMat == null)
            {
                var tex = GameDatabase.Instance.GetTexture("SSAAirfield/Models/Facilities/Beacon_Flare_Green", false);
                if (tex != null)
                {
                    greenMat = new Material(shader) { name = "SSAA_BeaconFlare_Green", mainTexture = tex };
                    ConfigureColorProp(greenMat, out greenColorProp, out greenBaseColor, new Color(0.55f, 1.0f, 0.72f, 1f));
                }
            }
        }

        static void ConfigureColorProp(Material mat, out int propId, out Color baseCol, Color desiredBase)
        {
            string prop = mat.HasProperty("_TintColor") ? "_TintColor"
                        : mat.HasProperty("_EmissiveColor") ? "_EmissiveColor"
                        : mat.HasProperty("_Color") ? "_Color" : null;
            if (prop != null)
            {
                propId = Shader.PropertyToID(prop);
                // KSP/Particles/Additive multiplies by 2.0 * _TintColor * tex.
                baseCol = desiredBase;
                mat.SetColor(propId, new Color(desiredBase.r * 0.5f, desiredBase.g * 0.5f, desiredBase.b * 0.5f, 1f));
            }
            else
            {
                propId = -1;
                baseCol = desiredBase;
            }
        }

        void DiscoverBeaconStatics()
        {
            var all = StaticDatabase.GetAllStatics();
            if (all == null) return;
            foreach (var st in all)
            {
                if (st == null || st.gameObject == null) continue;
                bool match = st.gameObject.name.IndexOf("SSAA_BeaconTower", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!match) continue;

                var rec = beacons.FirstOrDefault(b => b.uuid == st.UUID);
                if (rec == null)
                {
                    rec = new BeaconRecord
                    {
                        uuid = st.UUID,
                        bodyName = st.CelestialBody != null ? st.CelestialBody.name : "Kerbin",
                        latitude = st.RefLatitude,
                        longitude = st.RefLongitude,
                        altitudeM = st.RadiusOffset + BeaconHeadHeightOffsetM,
                        propBlock = new MaterialPropertyBlock(),
                    };
                    CreateFlareObject(rec);
                    beacons.Add(rec);
                }

                // Refine exact Kerbin geodetic coordinates whenever the GameObject transform is live.
                if (st.gameObject != null && st.CelestialBody != null)
                {
                    var headT = st.gameObject.GetComponentsInChildren<Transform>(true)
                        .FirstOrDefault(t => t.name == "Beacon_RotatingHead");
                    Vector3 worldHead = headT != null ? headT.position : st.gameObject.transform.TransformPoint(new Vector3(0f, BeaconHeadHeightOffsetM, 0f));
                    double alt = st.CelestialBody.GetAltitude(worldHead);
                    if (!double.IsNaN(alt) && alt > -100.0 && alt < 10000.0)
                    {
                        rec.latitude = st.CelestialBody.GetLatitude(worldHead);
                        rec.longitude = st.CelestialBody.GetLongitude(worldHead);
                        rec.altitudeM = alt;
                    }
                    if (rec.activeTower == null)
                    {
                        var comp = st.gameObject.GetComponentInChildren<AerodromeBeacon>(true);
                        if (comp != null) rec.activeTower = comp;
                    }
                }
            }
        }

        void BindTower(AerodromeBeacon tower)
        {
            DiscoverBeaconStatics();
            var rec = beacons.FirstOrDefault(b => b.activeTower == tower);
            if (rec == null)
            {
                var st = StaticDatabase.GetAllStatics()?.FirstOrDefault(s =>
                    s != null && s.gameObject != null &&
                    (s.gameObject == tower.gameObject || tower.transform.IsChildOf(s.gameObject.transform)));
                if (st != null) rec = beacons.FirstOrDefault(b => b.uuid == st.UUID);
            }
            if (rec == null)
            {
                var body = FlightGlobals.GetBodyByName("Kerbin");
                Vector3 wp = tower.rotatingHead != null ? tower.rotatingHead.position : tower.transform.TransformPoint(new Vector3(0f, BeaconHeadHeightOffsetM, 0f));
                rec = new BeaconRecord
                {
                    uuid = tower.gameObject.GetInstanceID().ToString(CultureInfo.InvariantCulture),
                    bodyName = "Kerbin",
                    latitude = body != null ? body.GetLatitude(wp) : 0.0,
                    longitude = body != null ? body.GetLongitude(wp) : 0.0,
                    altitudeM = body != null ? body.GetAltitude(wp) : 100.0,
                    propBlock = new MaterialPropertyBlock(),
                };
                CreateFlareObject(rec);
                beacons.Add(rec);
            }
            rec.activeTower = tower;
            rec.rpm = tower.rpmValue;
        }

        void CreateFlareObject(BeaconRecord rec)
        {
            var go = new GameObject("SSAA_BeaconOpticalFlare_" + rec.uuid) { hideFlags = HideFlags.DontSave };
            go.layer = 15; // Local Scenery: rendered by KSP Camera 00 (near), Camera 01 (far up to 750 km), and SpaceCenter camera
            DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>().sharedMesh = quadMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.forceRenderingOff = true;
            rec.flareGo = go;
            rec.flareRenderer = r;
        }

        void OnCameraPreCull(Camera cam)
        {
            if (cam == null || beacons.Count == 0) return;
            if (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.SPACECENTER)
            {
                HideAllFlares();
                return;
            }
            if (!IsWorldSceneCamera(cam)) return;

            EnsureMaterials();
            if (whiteMat == null || greenMat == null) return;

            for (int i = 0; i < beacons.Count; i++)
            {
                var b = beacons[i];
                if (b.activeTower != null)
                    b.activeTower.UpdateObstructionForCamera(cam);
                UpdateBeaconFlare(b, cam);
            }
        }

        void HideAllFlares()
        {
            for (int i = 0; i < beacons.Count; i++)
                if (beacons[i].flareRenderer != null)
                    beacons[i].flareRenderer.forceRenderingOff = true;
        }

        static bool IsWorldSceneCamera(Camera cam)
        {
            if ((cam.cullingMask & (1 << 15)) == 0) return false;
            string n = cam.name;
            if (n == "Camera ScaledSpace" || n == "GalaxyCamera" || n == "UIMainCamera" || n == "UIVectorCamera"
                || n == "InternalCamera" || n == "Camera IVA" || n.Contains("Map"))
                return false;
            return true;
        }

        void UpdateBeaconFlare(BeaconRecord b, Camera cam)
        {
            if (b.flareRenderer == null) return;
            var body = FlightGlobals.GetBodyByName(b.bodyName);
            if (body == null)
            {
                b.flareRenderer.forceRenderingOff = true;
                return;
            }

            // Use live rotatingHead position when KK static is active; fall back to exact Kerbin surface position beyond KK range.
            Vector3 headWorld;
            bool towerLive = b.activeTower != null && b.activeTower.gameObject.activeInHierarchy && b.activeTower.rotatingHead != null;
            if (towerLive)
                headWorld = b.activeTower.rotatingHead.position;
            else
                headWorld = body.GetWorldSurfacePosition(b.latitude, b.longitude, b.altitudeM);

            Vector3 toCam = cam.transform.position - headWorld;
            float dist = toCam.magnitude;
            if (dist < 1.0f || dist > MaxRangeM)
            {
                b.flareRenderer.forceRenderingOff = true;
                return;
            }

            // Exact 3D spherical chord-to-planet horizon occlusion check (no piercing through Kerbin curvature).
            Vector3d p0 = (Vector3d)headWorld - body.position;
            Vector3d p1 = (Vector3d)cam.transform.position - body.position;
            Vector3d seg = p1 - p0;
            double segLenSq = seg.sqrMagnitude;
            double tClosest = segLenSq > 1e-6 ? Math.Max(0.0, Math.Min(1.0, -Vector3d.Dot(p0, seg) / segLenSq)) : 0.0;
            double minAlt = (p0 + seg * tClosest).magnitude - body.Radius;
            float horizonMask = Mathf.InverseLerp(-18f, 32f, (float)minAlt);
            if (horizonMask <= 0.001f)
            {
                b.flareRenderer.forceRenderingOff = true;
                return;
            }

            Vector3 up = ((Vector3)p0).normalized;
            Vector3 dir = toCam / dist;
            float elevDeg = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 horiz = dir - up * Vector3.Dot(dir, up);
            float horizMag = horiz.magnitude;
            if (horizMag < 1e-4f)
            {
                b.flareRenderer.forceRenderingOff = true;
                return;
            }
            horiz /= horizMag;

            // Compute exact horizontal direction of the rotating white beam (+Z on Beacon_RotatingHead).
            Vector3 whiteDir;
            if (towerLive)
            {
                whiteDir = Vector3.ProjectOnPlane(b.activeTower.rotatingHead.forward, up);
                if (whiteDir.sqrMagnitude < 1e-5f) whiteDir = horiz;
                else whiteDir.Normalize();
            }
            else
            {
                Vector3 north = Vector3.ProjectOnPlane(body.transform.up, up).normalized;
                Vector3 east = Vector3.Cross(up, north).normalized;
                // Verify east matches positive longitude direction in WORLD space (accounts for Kerbin spin rotation).
                Vector3 eastWorld = body.GetWorldSurfacePosition(b.latitude, b.longitude + 0.01, b.altitudeM) - headWorld;
                if (Vector3.Dot(east, eastWorld) < 0f) east = -east;
                float yawRad = (GetPhaseAngleDeg(b.rpm) + KscHeadingOffsetDeg) * Mathf.Deg2Rad;
                whiteDir = (north * Mathf.Cos(yawRad) + east * Mathf.Sin(yawRad)).normalized;
            }

            float cosW = Mathf.Clamp(Vector3.Dot(horiz, whiteDir), -1f, 1f);
            float azWhiteDeg = Mathf.Acos(cosW) * Mathf.Rad2Deg;
            float azGreenDeg = 180f - azWhiteDeg;
            bool isWhite = azWhiteDeg <= 90f;
            float azErr = isWhite ? azWhiteDeg : azGreenDeg;

            // Crisp FAA L-802A sweep envelope: FWHM ~14 deg (~195 ms flash at 12 RPM).
            // Pure flash-trough contrast so close sideways views of the 3D drum stay crystal clear.
            float azGain = Mathf.Exp(-0.5f * (azErr / 6.0f) * (azErr / 6.0f));

            // Vertical intensity profile: ICAO Annex 14 + FAA +5 deg peak, extended smoothly for high shuttle approaches.
            float vertGain;
            if (elevDeg < -4f) vertGain = 0f;
            else if (elevDeg < 0f) vertGain = Mathf.Lerp(0.25f, 1.0f, (elevDeg + 4f) / 4f);
            else if (elevDeg <= 10f) vertGain = 1.0f;
            else if (elevDeg <= 35f) vertGain = Mathf.Lerp(1.0f, 0.50f, (elevDeg - 10f) / 25f);
            else if (elevDeg <= 68f) vertGain = Mathf.Lerp(0.50f, 0.16f, (elevDeg - 35f) / 33f);
            else vertGain = 0.12f;

            // Gentle long-range atmospheric falloff past 55 km while staying clearly visible out to ~95-100 km.
            float distFade = dist <= 55000f ? 1.0f : Mathf.Lerp(1.0f, 0.55f, Mathf.Clamp01((dist - 55000f) / 45000f));
            // 24/7 full intensity (no day/night dimming per user preference).
            float intensity = azGain * vertGain * horizonMask * distFade;
            if (intensity < 0.015f)
            {
                b.flareRenderer.forceRenderingOff = true;
                return;
            }

            // Offset flare slightly toward the active lens face when close so it sits centered on the Fresnel aperture.
            Vector3 lensShift = dist < 2000f ? (isWhite ? whiteDir : -whiteDir) * 0.90f : Vector3.zero;
            b.flareGo.transform.position = headWorld + lensShift;
            b.flareGo.transform.rotation = cam.transform.rotation;

            // Distance-adaptive angular sizing: maintains crisp ~0.22 deg bright core + ~0.75 deg starburst halo out to 100 km.
            float baseSize = Mathf.Max(3.2f, dist * 0.0135f);
            float size = baseSize * (0.45f + 0.55f * intensity);
            b.flareGo.transform.localScale = new Vector3(size, size, 1f);

            var mat = isWhite ? whiteMat : greenMat;
            int colorProp = isWhite ? whiteColorProp : greenColorProp;
            Color col = isWhite ? whiteBaseColor : greenBaseColor;

            // KSP/Particles/Additive uses 2.0 * _TintColor * tex; boost slightly so white & green blaze clearly at 45-90 km 24/7.
            float gain = isWhite ? 0.85f : 0.95f;
            float amp = Mathf.Clamp(intensity * gain, 0f, 1.0f);
            col.r *= amp;
            col.g *= amp;
            col.b *= amp;
            col.a = Mathf.Clamp01(intensity);

            if (b.flareRenderer.sharedMaterial != mat)
                b.flareRenderer.sharedMaterial = mat;
            if (colorProp >= 0)
            {
                b.propBlock.SetColor(colorProp, col);
                b.flareRenderer.SetPropertyBlock(b.propBlock);
            }
            b.flareRenderer.forceRenderingOff = false;
        }
    }
}
