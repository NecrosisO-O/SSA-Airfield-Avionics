using UnityEngine;

namespace SSAAvionics
{
    public sealed class SSASystemDisplay : SSADisplayModule
    {
        public bool RenderSystems(RenderTexture screen,float aspect)=>RenderPage(screen);
        float next;
        internal override void Draw(SSAGlCanvas c)
        {
            DrawView(c,State,State.Systems,ref next);
        }
        internal static void DrawView(SSAGlCanvas c,SSAVesselState State,SSASystemView m,ref float next)
        {
            if(!State.Ovh.PoweredBus)return;
            var e=State.Entry;var v=State.Vessel;
            m.Engine=State.DisplayEngines.Read(State);
            m.Mass=v.GetTotalMass();
            m.Speed=v.horizontalSrfSpeed;
            m.Pressure=State.DynPressKpa;
            m.Pitch=v.ctrlState.pitch;m.Roll=v.ctrlState.roll;m.Yaw=v.ctrlState.yaw;
            m.Balance=State.Ovh.IsOn("Sw_FuelBal");
            m.Cells=State.Ovh.FuelCellsActive;m.APU=State.Ovh.IsOn("Sw_Apu");m.Solar=State.Ovh.IsOn("Sw_Solar");
            m.Active=e.Active;m.Rcs=e.RcsOn;m.Owner=e.Owner;
            m.RollMode=e.RollMode;m.RcsMode=e.RcsMode;m.Jets=e.JetsActive;m.Limited=e.Limited;
            m.Alpha=e.Alpha;m.Bank=e.Bank;m.Beta=e.Beta;m.CmdA=e.TargetAoa;m.CmdB=e.TargetBank;m.Rate=v.verticalSpeed;
            if(m.Page==2)
            {
                m.Target=v.targetObject?.GetName();
                State.Efb.Setup.Read(State.Efb.MechJeb);
                m.RcsOnly=State.Efb.Setup.Rcs;
                m.NodeDv=State.Efb.MechJeb.NextNode?.DeltaV.magnitude??0;
                m.Seconds=m.NodeDv>0?State.DisplayEngines.EstimateBurn(m.NodeDv):double.NaN;
                m.Amount=m.NodeDv>0?State.DisplayEngines.BurnMass(m.NodeDv):double.NaN;
            }
            if(m.Page==5){m.Amount=State.Ovh.EcAmount;m.Capacity=State.Ovh.EcMax;}
            if(m.Page==3&&Time.realtimeSinceStartup>=next)
            {
                next=Time.realtimeSinceStartup+.25f;
                m.Left=m.Right=m.Center=m.Forward=m.Aft=0;
                // Root axes stay fixed when the pilot changes control to a docking port.
                Transform root=v.rootPart.transform;
                Vector3 cg=root.InverseTransformPoint(v.CoMD);
                m.CgX=cg.x;m.CgZ=cg.y;
                foreach(Part part in v.parts)
                {
                    double mass=0;
                    foreach(PartResource r in part.Resources)
                        if(State.DisplayEngines.Propellant(r.info.id))mass+=r.amount*r.info.density;
                    if(mass<=0)continue;
                    Vector3 p=root.InverseTransformPoint(part.transform.TransformPoint(part.CoMOffset));
                    if(p.x<-.05)m.Left+=mass;else if(p.x>.05)m.Right+=mass;else m.Center+=mass;
                    if(p.y>=cg.y)m.Forward+=mass;else m.Aft+=mass;
                }
            }
            m.Draw(c);
        }
    }
    public sealed partial class SSAMasProxy
    {
        public double SystemsKey(double k)
        {
            if(_s.Ovh.PoweredBus&&k>=1&&k<=6){_s.Systems.Select((int)k);_s.Deck.Save(_s);}
            return _s.Systems.Page;
        }
    }
}
