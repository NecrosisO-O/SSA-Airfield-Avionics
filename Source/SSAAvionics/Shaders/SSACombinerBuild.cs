using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SSAAvionicsEditor
{
    public static class SSACombinerBuild
    {
        private static readonly string[] Shaders = { "Assets/SSACombiner.shader", "Assets/SSAWindowPane.shader", "Assets/SSAGlassEdge.shader",
            "Assets/SSAHudLens.shader", "Assets/SSAHudLensEdge.shader", "Assets/SSACabinLight.shader" };
        private static readonly string[] Pictures = { "Assets/SSAMirrorA.asset", "Assets/SSAMirrorB.asset", "Assets/SSAMirrorC.asset" };
        private const string LightBox = "Assets/SSACabinLight.asset";

        /// <summary>Six faces side by side (as Cubemap.GetPixels returns them) -> compressed cubemap.</summary>
        private static void Mirror(string file, string asset)
        {
            var strip = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            strip.LoadImage(File.ReadAllBytes(Path.GetFullPath(Path.Combine(Application.dataPath, "../Data", file))));
            int n = strip.height;
            var cube = new Cubemap(n, TextureFormat.RGBA32, true) { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            for (int f = 0; f < 6; f++) cube.SetPixels(strip.GetPixels(f * n, 0, n, n), (CubemapFace)f);
            cube.Apply(true);
            EditorUtility.CompressCubemapTexture(cube, TextureFormat.DXT5, TextureCompressionQuality.Best);
            AssetDatabase.DeleteAsset(asset);
            AssetDatabase.CreateAsset(cube, asset);
            UnityEngine.Object.DestroyImmediate(strip);
        }

        /// <summary>cabin_light.bin.gz: half floats rgba, 40 x 40 x (6 sides x 60) cells.</summary>
        private static void Light(string file)
        {
            const int X = 40, Y = 40, Z = 360;
            var half = new ushort[X * Y * Z * 4];
            using (var zip = new System.IO.Compression.GZipStream(File.OpenRead(Path.GetFullPath(Path.Combine(Application.dataPath, "../Data", file))), System.IO.Compression.CompressionMode.Decompress))
            using (var all = new MemoryStream())
            {
                zip.CopyTo(all);
                if (all.Length != half.Length * 2) throw new InvalidDataException(file + ": " + all.Length + " bytes");
                Buffer.BlockCopy(all.ToArray(), 0, half, 0, half.Length * 2);
            }
            var c = new Color[X * Y * Z];
            for (int i = 0; i < c.Length; i++) c[i] = new Color(Mathf.HalfToFloat(half[4 * i]), Mathf.HalfToFloat(half[4 * i + 1]), Mathf.HalfToFloat(half[4 * i + 2]), Mathf.HalfToFloat(half[4 * i + 3]));
            var box = new Texture3D(X, Y, Z, TextureFormat.RGBAHalf, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            box.SetPixels(c);
            box.Apply(false);
            AssetDatabase.DeleteAsset(LightBox);
            AssetDatabase.CreateAsset(box, LightBox);
        }

        public static void Build()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (string path in Shaders)
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException(path + " cannot compile");
            }
            Mirror("cabin_mirror_a.png", "Assets/SSAMirrorA.asset");
            Mirror("cabin_mirror_b.png", "Assets/SSAMirrorB.asset");
            Mirror("cabin_mirror_c.png", "Assets/SSAMirrorC.asset");
            Light("cabin_light.bin.gz");
            string output = Path.GetFullPath(Path.Combine(Application.dataPath,"../Build"));
            Directory.CreateDirectory(output);
            var bundle = new AssetBundleBuild { assetBundleName = "ssa-hud-windows",
                assetNames = Shaders.Concat(Pictures).Concat(new[] { LightBox }).ToArray() };
            if (!BuildPipeline.BuildAssetBundles(output,new[] { bundle },
                BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64))
                throw new InvalidOperationException("HUD bundle build failed");
            var built = AssetBundle.LoadFromFile(Path.Combine(output,bundle.assetBundleName));
            if (!built || Shaders.Any(p => !built.LoadAsset<Shader>(p).isSupported) || Pictures.Any(p => !built.LoadAsset<Cubemap>(p)) || !built.LoadAsset<Texture3D>(LightBox))
                throw new InvalidOperationException("HUD shader, cabin mirror or cabin light missing from bundle");
            built.Unload(true);
            Debug.Log("SSA_HUD_BUNDLE_PASS " + Application.unityVersion);
        }
    }
}
