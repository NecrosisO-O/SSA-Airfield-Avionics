using System;
using System.IO;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>Shaders, cabin mirror pictures and the ambient light from the embedded bundle (Windows only), loaded once.</summary>
    internal static class SSAOptics
    {
        internal static Shader Combiner { get; private set; }
        internal static Shader Pane { get; private set; }
        internal static Shader Edge { get; private set; }
        internal static Shader Lens { get; private set; }
        internal static Shader LensEdge { get; private set; }
        internal static Cubemap MirrorA { get; private set; }
        internal static Cubemap MirrorB { get; private set; }
        internal static Cubemap MirrorC { get; private set; }
        internal static Shader Ambient { get; private set; }
        internal static Texture3D LightBox { get; private set; }
        private static bool _tried;

        /// <summary>Everything the windows and the lens need is there.</summary>
        internal static bool Ready
        {
            get
            {
                Load();
                return Pane != null && Edge != null && Lens != null && LensEdge != null && MirrorA != null && MirrorB != null && MirrorC != null;
            }
        }

        /// <summary>Everything the ambient light needs is there.</summary>
        internal static bool AmbientReady
        {
            get
            {
                Load();
                return Ambient != null && LightBox != null;
            }
        }

        internal static void Load()
        {
            if (_tried) return;
            _tried = true;
            if (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor) return;
            using (var data = typeof(SSAOptics).Assembly.GetManifestResourceStream("SSAAvionics.Hud.Windows"))
            {
                if (data == null) throw new FileNotFoundException("SSA optics resource");
                var bundle = AssetBundle.LoadFromStream(data);
                if (bundle == null) throw new InvalidDataException("SSA optics bundle");
                try
                {
                    Combiner = Get(bundle, "SSACombiner");
                    Pane = Get(bundle, "SSAWindowPane");
                    Edge = Get(bundle, "SSAGlassEdge");
                    Lens = Get(bundle, "SSAHudLens");
                    LensEdge = Get(bundle, "SSAHudLensEdge");
                    MirrorA = Keep(bundle.LoadAsset<Cubemap>("Assets/SSAMirrorA.asset"));
                    MirrorB = Keep(bundle.LoadAsset<Cubemap>("Assets/SSAMirrorB.asset"));
                    MirrorC = Keep(bundle.LoadAsset<Cubemap>("Assets/SSAMirrorC.asset"));
                    Ambient = Get(bundle, "SSACabinLight");
                    if (SystemInfo.supports3DTextures) LightBox = Keep(bundle.LoadAsset<Texture3D>("Assets/SSACabinLight.asset"));
                }
                finally { bundle.Unload(false); }
            }
        }

        private static Shader Get(AssetBundle bundle, string name)
        {
            var shader = Keep(bundle.LoadAsset<Shader>("Assets/" + name + ".shader"));
            if (shader != null && shader.isSupported) return shader;
            Debug.LogWarning("[SSAAvionics] shader " + name + " is not available");
            return null;
        }

        private static T Keep<T>(T item) where T : UnityEngine.Object
        {
            if (item != null) item.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return item;
        }
    }
}
