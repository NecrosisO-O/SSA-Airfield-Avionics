using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KerbalKonstructs.Core;
using UnityEngine;

namespace SSAAirfield
{
    /// <summary>
    /// KerbalKonstructs StaticModule attached to SSAA_AVDGS.
    /// Tracks FlightGlobals.ActiveVessel nose gear at 10 Hz within 160 m, drives the dynamic
    /// 64x88 LED dot-matrix display, toggles twin top red STOP beacons, and publishes
    /// ActiveGuidance telemetry for optional SSAAvionics EFB integration.
    /// </summary>
    public sealed class AvdgsUnit : StaticModule
    {
        // KerbalKonstructs assigns StaticModule fields as strings via reflection.
        public string stopDistanceM = "9.0";
        public string captureRangeM = "85.0";
        public string closingBarM = "30.0";
        public string standLabel = "";

        public static AvdgsTelemetry ActiveGuidance { get; private set; }
        static AvdgsUnit activeOwner;
        static readonly List<AvdgsUnit> AllUnits = new List<AvdgsUnit>();

        const int AtlasW = 256;
        const int AtlasH = 512;

        readonly AvdgsRenderer renderer = new AvdgsRenderer();
        Renderer screenRenderer;
        Material screenMat;
        Texture2D runtimeTex;
        Renderer beaconL;
        Renderer beaconR;

        float stopDist = 9.0f;
        float captureRange = 85.0f;
        float closingBar = 30.0f;
        string resolvedStand = "OPF";
        bool standResolved;

        float nextTickTime;
        float lastEvalTime;
        bool lastNight;

        // Cached active vessel nose-gear reference (zero per-tick allocations)
        Guid cachedVesselId;
        int cachedPartCount = -1;
        Part cachedNosePart;
        string cachedCraftCode = "ORBITER";

        void Start()
        {
            ParseConfig();
            if (!AllUnits.Contains(this)) AllUnits.Add(this);

            var screenTr = FacilityLightUtil.FindChildRecursive(transform, "AVDGS_Screen");
            if (screenTr != null) screenRenderer = screenTr.GetComponent<Renderer>();

            var bL = FacilityLightUtil.FindChildRecursive(transform, "AVDGS_StopBeacon_L");
            var bR = FacilityLightUtil.FindChildRecursive(transform, "AVDGS_StopBeacon_R");
            if (bL != null) beaconL = bL.GetComponent<Renderer>();
            if (bR != null) beaconR = bR.GetComponent<Renderer>();
            SetBeacons(false);

            if (screenRenderer != null)
            {
                screenMat = screenRenderer.material;
                runtimeTex = new Texture2D(AtlasW, AtlasH, TextureFormat.RGBA32, true)
                {
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave
                };
                var init = new Color32[AtlasW * AtlasH];
                var bg = new Color32(7, 8, 10, 255);
                for (int i = 0; i < init.Length; i++) init[i] = bg;
                runtimeTex.SetPixels32(init);
                screenMat.SetTexture("_MainTex", runtimeTex);
                screenMat.SetTexture("_Emissive", runtimeTex);
            }

            ResolveStandLabel();
            lastEvalTime = Time.unscaledTime;
            RenderStandbyNow(Time.unscaledTime);
        }

        void OnDestroy()
        {
            AllUnits.Remove(this);
            if (activeOwner == this)
            {
                activeOwner = null;
                ActiveGuidance = default(AvdgsTelemetry);
            }
            if (runtimeTex != null)
            {
                Destroy(runtimeTex);
                runtimeTex = null;
            }
            if (screenMat != null)
            {
                Destroy(screenMat);
                screenMat = null;
            }
        }

        void ParseConfig()
        {
            float v;
            if (float.TryParse(stopDistanceM, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 1f && v <= 40f)
                stopDist = v;
            if (float.TryParse(captureRangeM, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 20f && v <= 150f)
                captureRange = v;
            if (float.TryParse(closingBarM, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 10f && v <= 60f)
                closingBar = v;
            if (!string.IsNullOrEmpty(standLabel))
            {
                resolvedStand = standLabel.Trim().ToUpperInvariant();
                standResolved = true;
            }
        }

        void ResolveStandLabel()
        {
            if (standResolved) return;
            var opf = FindObjectOfType<OPFHangarLighting>();
            if (opf != null)
            {
                Vector3 rel = opf.transform.InverseTransformPoint(transform.position);
                if (rel.z > 5f)
                {
                    resolvedStand = "OPF-1";
                    standResolved = true;
                    return;
                }
                if (rel.z < -5f)
                {
                    resolvedStand = "OPF-2";
                    standResolved = true;
                    return;
                }
            }
            // Fallback: compare along local +Z (north) against sibling A-VDGS units
            if (AllUnits.Count >= 2)
            {
                float myNorth = Vector3.Dot(transform.position, transform.forward);
                float sumNorth = 0f;
                int count = 0;
                for (int i = 0; i < AllUnits.Count; i++)
                {
                    if (AllUnits[i] == null) continue;
                    sumNorth += Vector3.Dot(AllUnits[i].transform.position, transform.forward);
                    count++;
                }
                if (count >= 2)
                {
                    resolvedStand = myNorth >= (sumNorth / count) ? "OPF-1" : "OPF-2";
                    standResolved = true;
                }
            }
        }

        void LateUpdate()
        {
            if (runtimeTex == null) return;
            float now = Time.unscaledTime;
            if (now < nextTickTime) return;

            if (!standResolved) ResolveStandLabel();

            float obsDist = FacilityLightUtil.ClosestObserverDistance(transform.position);
            if (obsDist > 300f)
            {
                nextTickTime = now + 1.0f;
                if (activeOwner == this)
                {
                    activeOwner = null;
                    ActiveGuidance = default(AvdgsTelemetry);
                }
                return;
            }

            float dt = Mathf.Clamp(now - lastEvalTime, 0.02f, 0.5f);
            lastEvalTime = now;
            nextTickTime = now + (obsDist <= 165f ? 0.10f : 0.50f);

            UpdateEmissiveForTimeOfDay();

            var inp = BuildInput(now, dt);
            var tel = renderer.Render(in inp);
            UploadScreen();
            SetBeacons(tel.RedLampsOn);

            if (tel.Active)
            {
                activeOwner = this;
                ActiveGuidance = tel;
            }
            else if (activeOwner == this)
            {
                activeOwner = null;
                ActiveGuidance = default(AvdgsTelemetry);
            }
        }

        AvdgsInput BuildInput(float now, float dt)
        {
            var inp = new AvdgsInput
            {
                Valid = false,
                StandLabel = resolvedStand,
                AircraftCode = "ORBITER",
                CaptureRangeM = captureRange,
                ClosingBarM = closingBar,
                TimeSec = now,
                DtSec = dt
            };

            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return inp;
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || !vessel.loaded || vessel.packed || vessel.isEVA) return inp;

            // Quick coarse distance rejection before geometry projection
            Vector3 toVessel = vessel.transform.position - transform.position;
            if (toVessel.sqrMagnitude > 165f * 165f) return inp;

            // Require aircraft on or very near the ground (< 15 m above A-VDGS floor grade)
            Vector3 up = transform.up.normalized;
            float heightAboveUnit = Vector3.Dot(toVessel, up);
            if (heightAboveUnit > 14f || heightAboveUnit < -10f) return inp;

            RefreshVesselCache(vessel);
            inp.AircraftCode = cachedCraftCode;

            Vector3 avdgsFwd = transform.right.normalized;   // +X East (out from wall toward approaching craft)
            Vector3 bayInward = -avdgsFwd;                   // -X West (into hangar toward A-VDGS)
            Vector3 pilotRight = Vector3.Cross(up, bayInward).normalized; // +Z North (pilot right when facing -X)
            Vector3 stopWorld = transform.position + avdgsFwd * stopDist;

            Vector3 noseWorld = GetNoseGearWorldPos(vessel);
            Vector3 delta = noseWorld - stopWorld;

            Vector3 vFwd = vessel.ReferenceTransform != null ? vessel.ReferenceTransform.up : vessel.transform.up;
            Vector3 vFwdFlat = Vector3.ProjectOnPlane(vFwd, up);
            float headingCos = vFwdFlat.sqrMagnitude > 1e-4f
                ? Vector3.Dot(vFwdFlat.normalized, bayInward)
                : 0f;

            inp.Valid = true;
            inp.StopDistanceM = Vector3.Dot(delta, avdgsFwd);
            inp.LateralErrorM = Vector3.Dot(delta, pilotRight);
            inp.ClosingSpeedMs = Vector3.Dot((Vector3)vessel.srf_velocity, bayInward);
            inp.HeadingCos = headingCos;
            return inp;
        }

        void RefreshVesselCache(Vessel vessel)
        {
            int count = vessel.parts != null ? vessel.parts.Count : 0;
            if (vessel.id == cachedVesselId && count == cachedPartCount && cachedNosePart != null)
                return;

            cachedVesselId = vessel.id;
            cachedPartCount = count;
            cachedNosePart = null;
            cachedCraftCode = ClassifyAircraft(vessel);

            if (vessel.parts == null || count == 0) return;

            Transform refTr = vessel.ReferenceTransform != null ? vessel.ReferenceTransform : vessel.transform;
            Vector3 vFwd = refTr.up;
            Vector3 origin = vessel.CoM;

            Part bestGear = null;
            float bestGearProj = float.NegativeInfinity;
            Part bestAny = null;
            float bestAnyProj = float.NegativeInfinity;

            for (int i = 0; i < count; i++)
            {
                Part p = vessel.parts[i];
                if (p == null) continue;
                float proj = Vector3.Dot(p.transform.position - origin, vFwd);
                if (proj > bestAnyProj)
                {
                    bestAnyProj = proj;
                    bestAny = p;
                }
                if (IsLandingGearPart(p) && proj > bestGearProj)
                {
                    bestGearProj = proj;
                    bestGear = p;
                }
            }

            cachedNosePart = bestGear != null ? bestGear : bestAny;
        }

        static bool IsLandingGearPart(Part p)
        {
            if (p.Modules != null)
            {
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    var m = p.Modules[i];
                    if (m == null) continue;
                    string mn = m.moduleName;
                    if (mn == "ModuleWheelBase" || mn.IndexOf("Wheel", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            if (p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.name))
            {
                string pn = p.partInfo.name;
                if (pn.IndexOf("Gear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    pn.IndexOf("Wheel", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        Vector3 GetNoseGearWorldPos(Vessel vessel)
        {
            if (cachedNosePart != null)
                return cachedNosePart.transform.position;
            return vessel.transform.position;
        }

        static string ClassifyAircraft(Vessel vessel)
        {
            string raw = vessel.vesselName ?? "";
            string upper = raw.ToUpperInvariant();
            if (upper.Contains("HF1-C6") || upper.Contains("HF1_C6") || upper.EndsWith("C6")) return "HF1-C6";
            if (upper.Contains("HF1-R1") || upper.Contains("HF1_R1") || upper.EndsWith("R1")) return "HF1-R1";
            if (raw.Contains("\u5f00\u62d32") || upper.Contains("PIONEER2") || upper.Contains("PIONEER 2")) return "PIONEER2";
            if (raw.Contains("\u9ad8\u8fb9\u7586") || upper.Contains("FRONTIER")) return "FRONTIER";

            // Extract clean ASCII identifier (up to 7 chars) if available
            var sb = new StringBuilder(8);
            for (int i = 0; i < upper.Length && sb.Length < 7; i++)
            {
                char ch = upper[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '-')
                    sb.Append(ch);
            }
            if (sb.Length >= 2) return sb.ToString();

            // Fallback for purely non-ASCII craft names: classify by measured wingspan (ICAO Aerodrome Reference Code)
            if (vessel.parts != null && vessel.parts.Count > 0)
            {
                Transform refTr = vessel.ReferenceTransform != null ? vessel.ReferenceTransform : vessel.transform;
                Vector3 right = refTr.right;
                float minR = float.PositiveInfinity, maxR = float.NegativeInfinity;
                for (int i = 0; i < vessel.parts.Count; i++)
                {
                    var p = vessel.parts[i];
                    if (p == null) continue;
                    float proj = Vector3.Dot(p.transform.position, right);
                    if (proj < minR) minR = proj;
                    if (proj > maxR) maxR = proj;
                }
                float span = maxR - minR;
                if (span > 52f) return "CODE 4F";
                if (span > 36f) return "CODE 4E";
                if (span > 24f) return "CODE 4D";
                if (span > 12f) return "CODE 4C";
            }
            return "ORBITER";
        }

        void RenderStandbyNow(float now)
        {
            var inp = new AvdgsInput
            {
                Valid = false,
                StandLabel = resolvedStand,
                AircraftCode = "ORBITER",
                TimeSec = now,
                DtSec = 0.1f
            };
            renderer.Render(in inp);
            UploadScreen();
        }

        void UploadScreen()
        {
            if (runtimeTex == null) return;
            runtimeTex.SetPixels32(0, 0, AvdgsRenderer.TexW, AvdgsRenderer.TexH, renderer.Pixels);
            runtimeTex.Apply(true, false);
        }

        void SetBeacons(bool on)
        {
            if (beaconL != null && beaconL.enabled != on) beaconL.enabled = on;
            if (beaconR != null && beaconR.enabled != on) beaconR.enabled = on;
        }

        void UpdateEmissiveForTimeOfDay()
        {
            if (screenMat == null) return;
            bool dark = false;
            if (Planetarium.fetch != null && Planetarium.fetch.Sun != null)
            {
                double altitude = 90.0 - Vector3d.Angle((Vector3d)transform.up,
                    Planetarium.fetch.Sun.position - (Vector3d)transform.position);
                dark = altitude < (lastNight ? 2.0 : 1.0);
            }
            if (FacilityLightUtil.DebugForceLightsOn) dark = true;
            if (FacilityLightUtil.DebugForceLightsOff) dark = false;
            lastNight = dark;
            float e = dark ? 0.88f : 1.15f;
            screenMat.SetColor("_EmissiveColor", new Color(e, e, e, 1f));
        }
    }
}
