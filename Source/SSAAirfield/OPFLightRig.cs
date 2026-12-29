using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SSAAirfield
{
    // Shared by the KSP StaticModules and the editor's combined night scene.
    public sealed class OPFLightRig
    {
        readonly List<Light> lights = new List<Light>();
        readonly Renderer[] nightOptics;
        readonly Renderer[] signs;
        readonly MaterialPropertyBlock signProperties = new MaterialPropertyBlock();

        public OPFLightRig(Transform root, bool mast)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            signs = renderers.Where(r => r.name.StartsWith("OPF_Plaque_")).ToArray();
            nightOptics = renderers.Where(r => r.name.StartsWith("HighBay_Lens_") ||
                r.name.StartsWith("HighBay_Glow_") || r.name == "Warm_Neutral_Lens" ||
                r.name == "35m_Feathered_Floodlight_Beam").ToArray();
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
            {
                if (mast && node.name == "Floodlight_SpotAnchor")
                {
                    // Each optical axis points down by more than its half cone.
                    // The central beam intersects concrete at ~110 m, outer beams at ~178 m.
                    Spot(node, "SSAA_ApronSpotLight", 225, 22, 1.85f, 11.2f, 0);
                    Spot(node, "SSAA_ApronWest", 250, 13, 1.02f, 7, -17);
                    Spot(node, "SSAA_ApronNear", 150, 38, 1.12f, 20, 0);
                    Spot(node, "SSAA_ApronEast", 250, 13, 1.02f, 7, 17);
                }
                if (!mast && node.name.StartsWith("HighBay_Anchor_"))
                    Spot(node, "SSAA_HighBay", 44, 98, 1.65f, 90, 0);
                if (!mast && node.name.StartsWith("Header_Spot_"))
                    Spot(node, "SSAA_Forecourt", 106, 53, 1.85f, 28, 90);
                if (!mast && node.name.StartsWith("OPF_Bounce_"))
                {
                    var fill = new GameObject("SSAA_GalleryLight") { hideFlags = HideFlags.DontSave };
                    fill.transform.SetParent(node, false);
                    var lamp = fill.AddComponent<Light>();
                    lamp.type = LightType.Point;
                    lamp.range = 38;
                    lamp.intensity = 1.15f;
                    lamp.color = new Color(1, .86f, .65f);
                    lamp.cullingMask = 1 | (1 << 15);
                    lamp.renderMode = LightRenderMode.ForcePixel;
                    lights.Add(lamp);
                }
            }
            Set(false, false);
        }

        void Spot(Transform node, string name, float range, float cone, float intensity, float pitch, float yaw)
        {
            var lamp = new GameObject(name) { hideFlags = HideFlags.DontSave };
            lamp.transform.SetParent(node, false);
            lamp.transform.localRotation = Quaternion.Inverse(node.localRotation) * Quaternion.Euler(pitch, yaw, 0);
            var light = lamp.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = pitch == 90 ? new Color(1, .82f, .59f) : new Color(1, .94f, .84f);
            light.spotAngle = cone;
            light.range = range;
            light.intensity = intensity;
            light.renderMode = LightRenderMode.ForcePixel;
            light.cullingMask = 1 | (1 << 15);
            light.shadows = LightShadows.None;
            lights.Add(light);
        }

        public void Set(bool night, bool near)
        {
            foreach (var light in lights) if (light) light.enabled = night && near;
            foreach (var renderer in nightOptics) if (renderer) renderer.enabled = night;
            signProperties.SetColor("_EmissiveColor", night ? new Color(1, .95f, .84f, .95f) : new Color(.46f,.48f,.5f,.65f));
            foreach (var sign in signs) if (sign) sign.SetPropertyBlock(signProperties);
        }

        public void Dispose()
        {
            foreach (var lamp in lights) if (lamp) Object.Destroy(lamp.gameObject);
            lights.Clear();
        }
    }
}
