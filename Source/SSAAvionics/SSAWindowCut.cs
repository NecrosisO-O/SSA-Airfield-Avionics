using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// The stock Mk3 shuttle cockpit has its windows painted on the floor of six shallow recesses. KSP draws the outside of the
    /// ship before the cabin, so the side walls of these recesses would stand in our larger windows as dark ledges. While a
    /// crew member looks out of the SuperGlass cabin, the part is drawn without them; every other view gets the stock mesh.
    /// </summary>
    internal static class SSAWindowCut
    {
        private const string Internal = "SSA_Mk3SuperGlass_IVA";
        private const int Least = 100, Most = 400;               // 228 faces on the stock part; anything far off is another model

        // Middle and outward normal of the painted panes in cabin coordinates, captain's side (the others are mirrored).
        private static readonly Vector3[] Middle = { new Vector3(.3622f, 1.0930f, -.8660f), new Vector3(.8149f, 1.0498f, -.6390f), new Vector3(1.0689f, 1.0460f, -.2690f) };
        private static readonly Vector3[] Normal = { new Vector3(.256f, .654f, -.712f), new Vector3(.516f, .630f, -.580f), new Vector3(.733f, .627f, -.265f) };

        private struct Swap { internal MeshFilter Filter; internal Mesh Stock, Cut; }
        private static readonly List<Swap> Swaps = new List<Swap>();
        private static readonly Dictionary<Mesh, Mesh> Cuts = new Dictionary<Mesh, Mesh>();

        /// <summary>A face that stands across the wall next to one of the front panes (cabin coordinates).</summary>
        internal static bool IsWall(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            float size = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (size < 1e-9f) return false;
            Vector3 m = (a + b + c) / 3;
            for (int i = 0; i < Middle.Length; i++)
            {
                Vector3 q = Middle[i], w = Normal[i];
                if (m.x < 0) { q.x = -q.x; w.x = -w.x; }
                w /= Mathf.Sqrt(w.x * w.x + w.y * w.y + w.z * w.z);
                float depth = Vector3.Dot(m - q, w);
                Vector3 beside = m - q - depth * w;
                if (Mathf.Abs(depth) < .12f && Vector3.Dot(beside, beside) < .42f * .42f && Mathf.Abs(Vector3.Dot(n, w)) < .60f * size) return true;
            }
            return false;
        }

        internal static void Refresh()
        {
            var cameras = CameraManager.Instance;
            bool inside = HighLogic.LoadedSceneIsFlight && cameras != null && FlightGlobals.ActiveVessel != null &&
                (cameras.currentCameraMode == CameraManager.CameraMode.IVA || cameras.currentCameraMode == CameraManager.CameraMode.Internal);
            if (!inside) { Restore(); return; }
            foreach (Part p in FlightGlobals.ActiveVessel.parts)
                if (p.internalModel != null && p.internalModel.internalName == Internal) Open(p);
        }

        private static void Open(Part part)
        {
            foreach (MeshFilter f in part.FindModelComponents<MeshFilter>())
            {
                Mesh stock = f.sharedMesh;
                if (stock == null || Swaps.Exists(s => s.Filter == f && s.Cut == stock)) continue;
                if (!Cuts.TryGetValue(stock, out Mesh cut) || (cut == null && !ReferenceEquals(cut, null))) Cuts[stock] = cut = Make(part, f, stock);
                if (cut == null) continue;
                Swaps.Add(new Swap { Filter = f, Stock = stock, Cut = cut });
                f.sharedMesh = cut;
            }
        }

        private static Mesh Make(Part part, MeshFilter f, Mesh stock)
        {
            if (!stock.isReadable || stock.subMeshCount != 1) return null;
            int[] faces = stock.triangles;
            if (faces.Length < 900) return null;
            // InternalModel stands in its part turned by (90, 180, 0)
            Matrix4x4 m = Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(90, 180, 0))) * part.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
            Vector3[] v = stock.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
            var keep = new List<int>(faces.Length);
            for (int i = 0; i < faces.Length; i += 3)
                if (!IsWall(v[faces[i]], v[faces[i + 1]], v[faces[i + 2]])) { keep.Add(faces[i]); keep.Add(faces[i + 1]); keep.Add(faces[i + 2]); }
            int gone = (faces.Length - keep.Count) / 3;
            if (gone < Least || gone > Most)
            {
                if (gone > 0) Debug.Log($"[SSAAvionics] {part.partInfo?.name}/{f.name}: {gone} faces look like window recesses, left alone");
                return null;
            }
            Mesh cut = Object.Instantiate(stock);
            cut.name = stock.name + " (seen from the cabin)";
            cut.SetTriangles(keep, 0, false);
            Debug.Log($"[SSAAvionics] {part.partInfo?.name}/{f.name}: {gone} of {faces.Length / 3} faces of the window recesses are not drawn in the cabin view");
            return cut;
        }

        internal static void Restore()
        {
            foreach (Swap s in Swaps)
                if (s.Filter != null && s.Filter.sharedMesh == s.Cut) s.Filter.sharedMesh = s.Stock;
            Swaps.Clear();
        }
    }
}
