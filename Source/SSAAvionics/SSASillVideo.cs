using System;
using System.Reflection;
using UnityEngine;
using HarmonyLib;

namespace SSAAvionics
{
    public sealed partial class SSAEfbSystem
    {
        internal PartModule SillCameraModule(int index)
        {
            if(index<0||index>=CameraNames().Count||_masCams==null)return null;
            var vc=V.gameObject.GetComponent(_masVcType);
            if(vc!=null&&_masCams.GetValue(vc) is Array cameras&&index<cameras.Length)
                return cameras.GetValue(index) as PartModule;
            return null;
        }
    }

    // MASCamera is internal. Subscribe only for a visible video window, using the
    // same renderCallback and post-processing material as MASPageCamera.
    internal sealed class SillVideo:IDisposable
    {
        PartModule source;
        MethodInfo remove;
        RenderTexture image;
        bool failed,live;
        readonly Action<RenderTexture,Material> callback;
        internal SillVideo(){callback=Frame;}
        void Frame(RenderTexture frame,Material effect)
        {
            live=frame!=null;
            if(!live||image==null)return;
            var previous=RenderTexture.active;
            try{
                if(effect==null)Graphics.Blit(frame,image);else Graphics.Blit(frame,image,effect);
            }finally{RenderTexture.active=previous;}
        }
        internal void Draw(SSAGlCanvas c,PartModule module,Part seat,Rect bounds)
        {
            if(module==null){Dispose();return;}
            if(failed){SillView.Missing(c,"MAS CAMERA","VIDEO INTERFACE UNAVAILABLE");return;}
            if(module!=source||image!=null&&(image.width!=(int)bounds.width||image.height!=(int)bounds.height)){
                Dispose();
                try{
                    const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                    var type=module.GetType();
                    var computer=AccessTools.TypeByName("AvionicsSystems.MASFlightComputer");
                    var instance=AccessTools.Method(computer,"Instance",new[]{typeof(Part)}).Invoke(null,new object[]{seat});
                    type.GetMethod("UpdateFlightComputer",flags).Invoke(module,new[]{instance});
                    var ev=type.GetEvent("renderCallback",flags);
                    remove=ev.GetRemoveMethod(true);
                    image=new RenderTexture((int)bounds.width,(int)bounds.height,0,RenderTextureFormat.ARGB32);
                    image.Create();
                    ev.GetAddMethod(true).Invoke(module,new object[]{callback});
                    source=module;
                }catch(Exception e){
                    Debug.LogWarning("[SSA Sill] MAS camera: "+e.GetBaseException().Message);
                    failed=true;Dispose();return;
                }
            }
            if(live){c.ResetClip();Graphics.DrawTexture(bounds,image);}
            else c.Text(bounds.center.x,bounds.center.y,"CAMERA   /   STANDBY",27,Color.gray,0);
        }
        public void Dispose()
        {
            if(source!=null){
                try{remove.Invoke(source,new object[]{callback});}
                catch(Exception e){Debug.LogWarning("[SSA Sill] Camera release: "+e.GetBaseException().Message);}
            }
            source=null;live=false;
            if(image!=null){image.Release();UnityEngine.Object.Destroy(image);image=null;}
        }
    }
}
