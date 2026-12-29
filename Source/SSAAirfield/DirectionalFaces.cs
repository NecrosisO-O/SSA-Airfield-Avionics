using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAirfield
{
    [ExecuteAlways]
    public sealed class DirectionalFaces : MonoBehaviour
    {
        struct Face { public Renderer renderer; public float station; public bool positive; }
        Face[] faces;
        sealed class Papi
        {
            public MeshRenderer lens; public Vector3 reference; public float sign, cutoff;
        }
        readonly List<Papi> papi=new List<Papi>();
        Mesh aperture;
        Material red,white;
        void OnEnable() { faces=null; Camera.onPreCull += SelectForCamera; }
        void OnDisable()
        {
            Camera.onPreCull -= SelectForCamera;
            foreach(var unit in papi) if(unit.lens) Destroy(unit.lens.gameObject);
            papi.Clear();
            if(aperture) Destroy(aperture);
        }

        void InitializePapi()
        {
            // KSP loads the two independently coloured DDS textures from the MU.
            var materials=GetComponentsInChildren<MeshRenderer>(true).SelectMany(r=>r.sharedMaterials)
                .Where(m=>m && m.mainTexture).Distinct().ToArray();
            red=materials.First(m=>m.mainTexture.name.EndsWith("L8_Mask_approach_red",StringComparison.OrdinalIgnoreCase));
            white=materials.First(m=>m.mainTexture.name.EndsWith("L8_Mask_approach_white",StringComparison.OrdinalIgnoreCase));
            // The physical vanes still write depth. Drive all emitted light
            // from the aperture to prevent white vane highlights washing out red.
            var vaneBlock=new MaterialPropertyBlock();
            vaneBlock.SetColor("_Color",Color.black);
            vaneBlock.SetColor("_EmissiveColor",Color.black);
            foreach(var vane in GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.name.Contains("_PAPI_leaf_")))
                vane.SetPropertyBlock(vaneBlock);
            aperture=new Mesh{name="PAPI aperture"};
            aperture.vertices=new[]{new Vector3(-1.6f,-.95f,0),new Vector3(1.6f,-.95f,0),new Vector3(1.6f,.95f,0),new Vector3(-1.6f,.95f,0)};
            aperture.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
            aperture.colors=Enumerable.Repeat(Color.white,4).ToArray();
            aperture.triangles=new[]{0,1,2,0,2,3,0,2,1,0,3,2};
            aperture.RecalculateNormals();aperture.normals=Enumerable.Repeat(Vector3.forward,4).ToArray();
            aperture.RecalculateTangents();
            var optics=GetComponentsInChildren<Transform>(true)
                .Where(t=>t.name.EndsWith("_PAPI_OpticalReference",StringComparison.Ordinal))
                .Select(t=>new{optic=t,reference=transform.InverseTransformPoint(t.position)})
                .ToArray();
            foreach(var endGroup in optics.GroupBy(o=>Mathf.Sign(o.reference.x)))
            {
                var ordered=endGroup.OrderBy(o=>Mathf.Abs(o.reference.z)).ToArray();
                for(int slot=0;slot<ordered.Length && slot<4;slot++)
                {
                    var optic=ordered[slot].optic;
                    var reference=ordered[slot].reference;
                    float sign=Mathf.Sign(reference.x);
                    var go=new GameObject("PAPI_ViewSignal"){hideFlags=HideFlags.DontSave};
                    go.layer=optic.gameObject.layer;
                    go.transform.SetParent(transform,false);
                    go.transform.localPosition=reference+Vector3.right*sign*.56f;
                    go.transform.localRotation=Quaternion.LookRotation(Vector3.right*sign,Vector3.up);
                    go.AddComponent<MeshFilter>().sharedMesh=aperture;
                    var lens=go.AddComponent<MeshRenderer>();lens.sharedMaterial=red;
                    lens.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;lens.receiveShadows=false;
                    papi.Add(new Papi{lens=lens,reference=reference,sign=sign,cutoff=3.5f-slot/3f});
                }
            }
        }

        void SelectForCamera(Camera camera)
        {
            if(faces==null)
            {
                faces=GetComponentsInChildren<MeshRenderer>(true)
                    .Where(r=>r.name.StartsWith("SSAA_View",StringComparison.Ordinal))
                    .Select(r=>new Face{renderer=r,station=transform.InverseTransformPoint(r.transform.position).x,
                        positive=r.name.StartsWith("SSAA_ViewP_",StringComparison.Ordinal)}).ToArray();
                if(Application.isPlaying)InitializePapi();
            }
            Vector3 eye=transform.InverseTransformPoint(camera.transform.position);
            float x=eye.x;
            foreach(var face in faces)
            {
                bool hidden=(x>=face.station)!=face.positive;
                if(face.renderer.forceRenderingOff!=hidden)face.renderer.forceRenderingOff=hidden;
            }
            foreach(var unit in papi)
            {
                var delta=eye-unit.reference;
                float forward=delta.x*unit.sign;
                float angle=Mathf.Atan2(delta.y,forward)*Mathf.Rad2Deg;
                bool visible=forward>0 && Mathf.Abs(delta.z)<forward*.325f && angle>=-2 && angle<=25;
                unit.lens.forceRenderingOff=!visible;
                if(!visible)continue;
                var material=angle>=unit.cutoff?white:red;
                if(unit.lens.sharedMaterial!=material)unit.lens.sharedMaterial=material;
                unit.lens.transform.localScale=Vector3.one*Mathf.Clamp(forward/500f,1f,5.5f);
            }
        }
    }
}
