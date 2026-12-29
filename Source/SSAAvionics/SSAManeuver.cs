using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAMechJeb
    {
        internal object PlannerTarget => Field(_targetF);
        internal object Executor => Field(_nodeF);
        internal string NodePhase => _nodeState?.GetValue(Executor)?.ToString() ?? "IDLE";
    }

    internal sealed class NodeSetup
    {
        static readonly int[] Leads={3,5,10,30};
        internal bool Auto, Rcs, Running, Available;
        internal double Lead;
        internal string Phase;
        object node, lead;
        FieldInfo warp,rcs;
        PropertyInfo val;
        internal void Read(SSAMechJeb mj)
        {
            Available=Running=Auto=Rcs=false; Lead=0; Phase="MJ OFFLINE";
            try
            {
                if(!mj.NodeStatus(out Running,out bool busy)) return;
                object n=mj.Executor;
                if(n!=node)
                {
                    var t=n.GetType();
                    warp=t.GetField("Autowarp");rcs=t.GetField("RCSOnly");
                    lead=t.GetField("LeadTime").GetValue(n);
                    val=lead.GetType().GetProperty("Val");node=n;
                }
                Auto=(bool)warp.GetValue(n);Rcs=(bool)rcs.GetValue(n);Lead=(double)val.GetValue(lead,null);
                Phase=Running?mj.NodePhase:busy?"MJ BUSY":mj.HasNode?"STANDBY":"NO NODE";
                Available=true;
            }
            catch(Exception){ Phase="MJ API"; }
        }
        internal void Press(SSAVesselState s,int k)
        {
            if(s.Vessel!=FlightGlobals.ActiveVessel || !s.Ovh.PoweredBus) return;
            Read(s.Efb.MechJeb);
            if(k==31)
            {
                if(Available) warp.SetValue(node,false);
                TimeWarp.SetRate(0,true);
            }
            else if(Available)
            {
                if(k==30) warp.SetValue(node,!Auto);
                if(!Running && k==33) rcs.SetValue(node,!Rcs);
                if(!Running && (k==32 || k==34))
                {
                    int i=Array.FindIndex(Leads,x=>x>=Lead);
                    int ix=k==32?(i+1)%4:(i+3)%4;
                    val.SetValue(lead,(double)Leads[ix],null);
                }
            }
            Read(s.Efb.MechJeb);
        }
    }

    internal sealed class ManeuverPlan
    {
        const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        static readonly string[] Types={"Circularize","Apoapsis","Periapsis","Ellipticize","Inclination","Plane",
            "Generic","Generic","Lambert","KillRelVel","CourseCorrection","InterplanetaryTransfer","MoonReturn","Eccentricity","SemiMajor"};
        sealed class Burn { internal double Ut; internal Vector3d World,Local; internal Orbit After; }
        struct Original {internal ManeuverNode Node; internal double Ut;internal Vector3d Dv;}
        readonly List<Burn> burns=new List<Burn>();
        readonly List<Original> original=new List<Original>();
        ITargetable target, candidate;
        Vessel previewVessel;
        double refUt, expires;
        Vector3d pos, vel;
        CelestialBody body;
        ManeuverNode selected;
        Type op;
        object selector;
        string[] times=Array.Empty<string>();
        int timeField;
        internal static bool CanWrite(Vessel v)
            => v!=null && v==FlightGlobals.ActiveVessel && !v.Landed && !v.Splashed &&
               v.patchedConicSolver!=null && TimeWarp.CurrentRate<=1.01f;
        static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
        static string OrbitText(Orbit o)=>o==null?"—":(o.eccentricity>=1?"ESC":(o.ApA/1000).ToString("0.0"))+" × "+(o.PeA/1000).ToString("0.0")+" km    i "+o.inclination.ToString("0.00")+"°";
        static string Name(ITargetable t)=>t is CelestialBody b?b.bodyName:t?.GetName();
        static object Member(object o,string key)=>o.GetType().GetField(key,All).GetValue(o);
        static PropertyInfo Property(object o)=>o.GetType().GetProperty("Val");
        static void Value(object o,string field,double n)
        {
            object ed=Member(o,field);Property(ed).SetValue(ed,n,null);
        }
        static object Ext(Orbit o,string method,double ut,Vector3d dv,Assembly a)=>
            a.GetType("MuMech.OrbitExtensions").GetMethod(method,new[]{typeof(Orbit),typeof(double),typeof(Vector3d)}).Invoke(null,new object[]{o,ut,dv});
        void Init(SSAVesselState s,ManeuverView p)
        {
            p.Valid=false;p.Edit=-1;p.When=0;p.Leg=0;p.Field=0;p.Step=2;p.Note=null;p.Pending=null;
            Array.Clear(p.Labels,0,4);Array.Clear(p.Values,0,4);timeField=0;
            void Param(string name,double n){p.Labels[timeField]=name;p.Values[timeField++]=n;}
            switch(p.Job)
            {
                case 1:Param("APOAPSIS  km",200);break;
                case 2:Param("PERIAPSIS  km",100);break;
                case 3:Param("APOAPSIS  km",200);Param("PERIAPSIS  km",100);break;
                case 4:Param("INCLINATION  °",0);p.Step=1;break;
                case 8:Param("FLIGHT TIME  s",3600);p.Step=4;break;
                case 10:Param("BODY PE  km",100);Param("VESSEL MISS  m",200);break;
                case 12:Param("RETURN PE  km",90);break;
                case 13:Param("ECCENTRICITY",0.1);p.Step=0;break;
                case 14:Param("SEMI MAJOR  km",800);break;
            }
            op=s.Efb.MechJeb.PlannerTarget?.GetType().Assembly.GetType("MuMech.Operation"+Types[p.Job]);
            selector=null;times=Array.Empty<string>();
            var f=op?.GetField("_timeSelector",All);
            if(f!=null)
            {
                selector=f.GetValue(f.IsStatic?null:Activator.CreateInstance(op));
                var list=(Array)Member(selector,"_allowedTimeRef");times=new string[list.Length];
                for(int i=0;i<times.Length;i++)times[i]=list.GetValue(i).ToString();
            }
            SetTime(p);
        }
        void SetTime(ManeuverView p)
        {
            string name=times.Length==0?"COMPUTED":times[p.When];
            p.Event=name.Replace('_',' ');
            p.Labels[timeField]=name=="X_FROM_NOW"?"DELAY  s":name=="ALTITUDE"?"ALTITUDE  km":null;
            p.Values[timeField]=name=="X_FROM_NOW"?120:100;
            if(p.Labels[p.Field]==null)p.Field=0;
        }
        IEnumerable Solve(SSAVesselState s,ManeuverView p,Orbit orbit,double ut)
        {
            object operation=Activator.CreateInstance(op);
            double x=p.Values[0],y=p.Values[1];
            switch(p.Job)
            {
                case 1: Value(operation,"NewApA",x*1000);break;
                case 2: Value(operation,"NewPeA",x*1000);break;
                case 3: Value(operation,"NewApA",x*1000);Value(operation,"NewPeA",y*1000);break;
                case 4: Value(operation,"NewInc",x);break;
                case 6:case 7:
                    op.GetField("Rendezvous").SetValue(operation,p.Job==7);
                    if(target is CelestialBody)op.GetField("PlanCapture").SetValue(operation,false);
                    break;
                case 8: Value(operation,"InterceptInterval",x);break;
                case 10:Value(operation,"CourseCorrectFinalPeA",x*1000);Value(operation,"InterceptDistance",y);break;
                case 12:Value(operation,"MoonReturnAltitude",x*1000);break;
                case 13:Value(operation,"NewEcc",x);break;
                case 14:Value(operation,"NewSma",x*1000);break;
            }
            // MJ shares its TimeSelector across windows. Restore the native selection and
            // editor text even when the operation rejects the requested orbit.
            var tf=selector?.GetType().GetField("_currentTimeRef",All);
            object old=tf?.GetValue(selector),ed=null,ot=null,ov=null;
            PropertyInfo text=null;
            try
            {
                if(tf!=null)
                {
                    tf.SetValue(selector,p.When);
                    string t=times[p.When];
                    if(t=="ALTITUDE"||t=="X_FROM_NOW")
                    {
                        ed=Member(selector,t=="ALTITUDE"?"CircularizeAltitude":"LeadTime");
                        text=ed.GetType().GetProperty("Text");
                        ot=text.GetValue(ed,null);ov=Property(ed).GetValue(ed,null);
                        Property(ed).SetValue(ed,p.Values[timeField]*(t=="ALTITUDE"?1000:1),null);
                    }
                }
                var mj=s.Efb.MechJeb;
                var controller=mj.PlannerTarget;
                if(p.Job>=5&&p.Job<=11 && (target==null || controller.GetType().GetProperty("Target").GetValue(controller,null)!=target))
                    throw new InvalidOperationException("CHECK ACTIVE TARGET");
                var result=op.GetMethod("MakeNodes").Invoke(operation,new object[]{orbit,ut,controller}) as IEnumerable;
                p.Note=(string)op.GetMethod("GetErrorMessage").Invoke(operation,null);
                return result;
            }
            finally
            {
                tf?.SetValue(selector,old);
                if(ed!=null && ov!=null)
                {
                    // Restoring formatted D:H:M:S through the parser can round a fractional lead.
                    Property(ed).SetValue(ed,ov,null);
                    ed.GetType().GetField("TextConfig")?.SetValue(ed,ot);
                }
            }
        }
        void Snapshot(Vessel v)
        {
            original.Clear();previewVessel=v;target=v.targetObject;body=v.mainBody;expires=Time.realtimeSinceStartup+90;
            foreach(var n in v.patchedConicSolver.maneuverNodes)original.Add(new Original{Node=n,Ut=n.UT,Dv=n.DeltaV});
        }
        bool Same(Vessel v)
        {
            var list=v.patchedConicSolver?.maneuverNodes;
            if(v!=previewVessel||list==null||list.Count!=original.Count||target!=v.targetObject||body!=v.mainBody||Time.realtimeSinceStartup>expires)return false;
            for(int i=0;i<list.Count;i++)if(list[i]!=original[i].Node||list[i].UT!=original[i].Ut||(list[i].DeltaV-original[i].Dv).magnitude>1e-6)return false;
            return true;
        }
        void Preview(SSAVesselState s,ManeuverView p,double now)
        {
            p.Valid=false;p.Leg=0;p.Total=0;p.Note=null;burns.Clear();
            var v=s.Vessel;var list=v.patchedConicSolver.maneuverNodes;
            int k=p.Edit<0?list.Count:p.Edit;
            if(p.Edit<0 && ((p.Job==8 && p.Values[0]<=0)||(p.Job==4 && Math.Abs(p.Values[0])>180) ||
                (p.Job==3&&p.Values[0]<=p.Values[1])||(p.Job==13 && p.Values[0]<0)||
                (p.Job==10 && p.Values[1]<0)||(times.Length>0 && times[p.When]=="X_FROM_NOW" && p.Values[timeField]<=0)))
            {p.Note="CHECK PARAMETER RANGE";return;}
            if(p.Edit>=0&&!Same(v)){p.Note="QUEUE CHANGED";return;}
            Snapshot(v);
            Orbit orbit=k==0?v.orbit:list[k-1].nextPatch;
            double start=k==0?now:original[k-1].Ut;
            if(orbit==null||start<now||op==null){p.Note="CHECK PATCH / MJ";return;}
            if(p.Edit>=0)
            {
                double t=original[k].Ut+p.Values[3];
                if(t<=start+1|| (k+1<list.Count&&t>=original[k+1].Ut-1)){p.Note="TIME OUTSIDE LEG";return;}
                Vector3d dv=new Vector3d(p.Values[0],p.Values[1],p.Values[2]);
                // The inverse of MJ's orthonormal world-to-node basis is its transpose.
                double Axis(Vector3d u)=>Vector3d.Dot(dv,(Vector3d)Ext(orbit,"DeltaVToManeuverNodeCoordinates",t,u,op.Assembly));
                burns.Add(new Burn{Ut=t,World=new Vector3d(Axis(new Vector3d(1,0,0)),Axis(new Vector3d(0,1,0)),Axis(new Vector3d(0,0,1)))});
            }
            else
            {
                var r=Solve(s,p,orbit,start);
                if(r==null){if(string.IsNullOrEmpty(p.Note))p.Note="NO SOLUTION";return;}
                if(target is CelestialBody && (p.Job==6||p.Job==7))p.Note="DEPARTURE ONLY   /   PLAN INSERTION AFTER SOI";
                foreach(object item in r)burns.Add(new Burn{Ut=(double)Member(item,"UT"),World=(Vector3d)Member(item,"dV")});
            }
            if(burns.Count==0){p.Note="NO SOLUTION";return;}
            foreach(var b in burns)
            {
                if(!Finite(b.Ut)||b.Ut<=start+0.1||!Finite(b.World.magnitude)||b.World.magnitude<1e-6 ||
                    (orbit.patchEndTransition==Orbit.PatchTransitionType.ESCAPE || orbit.patchEndTransition==Orbit.PatchTransitionType.ENCOUNTER) && b.Ut>=orbit.EndUT)
                { p.Note="CHECK NODE TIME / PATCH";return; }
                b.Local=(Vector3d)Ext(orbit,"DeltaVToManeuverNodeCoordinates",b.Ut,b.World,op.Assembly);
                b.After=(Orbit)Ext(orbit,"PerturbedOrbit",b.Ut,b.World,op.Assembly);
                if(!Finite(b.Local.magnitude)||!Finite(b.After.PeA)){p.Note="NO SOLUTION";return;}
                if(b.After.PeA<0)p.Note="CAUTION   /   PE BELOW SURFACE";
                p.Total+=b.World.magnitude;start=b.Ut;orbit=b.After;
            }
            refUt=burns[0].Ut;pos=v.orbit.getRelativePositionAtUT(refUt);vel=v.orbit.getOrbitalVelocityAtUT(refUt);
            p.Tab=1;p.Legs=burns.Count;p.Valid=true;
        }
        void Commit(SSAVesselState s,ManeuverView p,double now)
        {
            Vessel v=s.Vessel;
            if(!p.Valid||p.Tab!=1||!Same(v)||refUt-now<2||!( (pos-v.orbit.getRelativePositionAtUT(refUt)).magnitude<250 &&
                (vel-v.orbit.getOrbitalVelocityAtUT(refUt)).magnitude<0.5 ))
            {p.Note="PLAN CHANGED   /   RECALCULATE";p.Valid=false;return;}
            p.Valid=false;
            var solver=v.patchedConicSolver;
            try
            {
                foreach(var b in burns)
                {
                    var n=p.Edit>=0?original[p.Edit].Node:solver.AddManeuverNode(b.Ut);
                    if(n.patch!=null&&n.patch.referenceBody!=b.After.referenceBody)throw new InvalidOperationException("SOI CHANGED");
                    var local=n.patch==null?b.Local:(Vector3d)Ext(n.patch,"DeltaVToManeuverNodeCoordinates",b.Ut,b.World,op.Assembly);
                    n.OnGizmoUpdated(local,b.Ut);solver.UpdateFlightPlan();
                    if(n.nextPatch==null||!Finite(n.nextPatch.PeA)||Math.Abs(n.nextPatch.PeA-b.After.PeA)>Math.Max(500,Math.Abs(b.After.PeA)*.001))
                        throw new InvalidOperationException("PATCH MISMATCH");
                }
            }
            catch
            {
                foreach(var n in solver.maneuverNodes.ToArray())if(!original.Exists(t=>t.Node==n))solver.RemoveManeuverNode(n);
                if(p.Edit>=0){var prior=original[p.Edit];prior.Node.OnGizmoUpdated(prior.Dv,prior.Ut);}
                solver.UpdateFlightPlan();throw;
            }
            p.Sel=p.Edit<0?original.Count:p.Edit;p.Tab=2;p.Edit=-1;p.Note="NODE SET   /   CHECK ORBIT";
        }

        internal static ITargetable NextTarget(Vessel v,ITargetable old,int delta=1)
        {
            var targets=new List<ITargetable>();
            foreach(var t in FlightGlobals.Vessels)if(t!=null&&t!=v&&t.mainBody==v.mainBody&&t.vesselType!=VesselType.Debris &&
                t.vesselType!=VesselType.Flag&&!t.Landed&&!t.Splashed)targets.Add(t);
            foreach(var b in FlightGlobals.Bodies)if(b!=v.mainBody && b.orbit!=null)targets.Add(b);
            if(targets.Count==0)return null;
            int pos=targets.IndexOf(old);
            if(pos<0)return targets[delta<0?targets.Count-1:0];
            return targets[(pos+delta+targets.Count)%targets.Count];
        }
        internal void Key(SSAVesselState s,ManeuverView p,int k)
        {
            var v=s.Vessel;var solver=v.patchedConicSolver;var list=solver?.maneuverNodes;var setup=s.Efb.Setup;
            if(v!=FlightGlobals.ActiveVessel || !s.Ovh.PoweredBus)return;
            double now=Planetarium.GetUniversalTime();
            setup.Read(s.Efb.MechJeb);
            try
            {
                if(k!=16)p.Pending=null;
                if(k>=30&&k<=34){setup.Press(s,k);return;}
                if(k==0||k>=100){if(k>=100)p.Job=k-100;p.Tab=0;Init(s,p);return;}
                if(k==2||k==3){p.Tab=k;p.Edit=-1;p.Valid=false;p.Note=null;return;}
                if(k==1){if(p.Valid)p.Tab=1;return;}
                if(k==40){candidate=NextTarget(v,candidate??v.targetObject);p.Candidate=Name(candidate);return;}
                if(k==41&&candidate!=null&&!setup.Running&&setup.Phase!="MJ BUSY"){FlightGlobals.fetch.SetVesselTarget(candidate);p.Note="CHECK ACTIVE TARGET";return;}
                if(k==10&&times.Length>0){p.When=(p.When+1)%times.Length;SetTime(p);p.Note=null;return;}
                if(k==12||k==13){int d=k==12?-1:1;if(p.Tab==1)p.Leg=Mathf.Clamp(p.Leg+d,0,burns.Count-1);else p.Sel=Mathf.Clamp(p.Sel+d,0,Math.Max(0,p.Count-1));return;}
                if(k>=20&&k<24){p.Field=k-20;return;}
                if(k==25){p.Step=(p.Step+1)%ManeuverView.Steps.Length;return;}
                if(k==24||k==26){p.Note=null;if(p.Labels[p.Field]!=null)p.Values[p.Field]+=ManeuverView.Steps[p.Step]*(k==24?-1:1);return;}
                if(!setup.Available||setup.Running||!CanWrite(v))
                {p.Note="CHECK ORBIT / MJ / 1×";return;}
                if(k==11||k==17){Preview(s,p,now);return;}
                if(k==14){Commit(s,p,now);return;}
                if(p.Sel>=list.Count||selected!=list[p.Sel]){p.Note="QUEUE CHANGED";return;}
                if(k==15){Snapshot(v);p.Edit=p.Sel;p.Field=2;p.Step=1;p.Values[3]=0;p.Note="TIME OFFSET IN SECONDS";return;}
                if(k==16)
                {
                    if(p.Pending==null){Snapshot(v);expires=Time.realtimeSinceStartup+7;p.Pending="CONFIRM DELETE";return;}
                    p.Pending=null;
                    if(!Same(v)){p.Note="QUEUE CHANGED";return;}
                    solver.RemoveManeuverNode(selected);solver.UpdateFlightPlan();p.Note="NODE REMOVED";
                }
            }
            catch(Exception ex){p.Note="CHECK MJ   /   "+ex.GetBaseException().Message; Debug.LogWarning("[SSA] Plan: "+ex);}
        }
        internal void Refresh(SSAVesselState s,ManeuverView p,double now)
        {
            var v=s.Vessel;var setup=s.Efb.Setup;setup.Read(s.Efb.MechJeb);
            p.Available=setup.Available;p.Auto=setup.Auto;p.Rcs=setup.Rcs;p.Lead=setup.Lead;p.Phase=setup.Phase;p.Running=setup.Running;
            if(op==null && p.Available && (p.Tab==0||p.Tab==2&&p.Edit<0))Init(s,p);
            p.Warp=TimeWarp.CurrentRate.ToString("0.##")+"×";p.Target=Name(v.targetObject);p.OrbitNow=OrbitText(v.orbit);
            p.Source=p.Rcs?"RCS ONLY":"ENGINES";
            var list=v.patchedConicSolver?.maneuverNodes;
            p.Count=list?.Count??0;p.Sel=Mathf.Clamp(p.Sel,0,Math.Max(0,p.Count-1));
            if(p.Pending!=null&&!Same(v)){p.Pending=null;p.Note="CONFIRM EXPIRED";}
            if(p.Edit>=0&&!Same(v)){p.Edit=-1;p.Valid=false;p.Tab=2;p.Note="QUEUE CHANGED   /   SELECT AGAIN";}
            if(p.Valid&&!Same(v)){p.Valid=false;p.Note="RECALCULATE   /   PLAN CHANGED";}
            double ut;
            if(p.Tab==1&&burns.Count>0)
            {
                Burn b=burns[p.Leg];p.Dv=b.World.magnitude;ut=b.Ut;p.Result=OrbitText(b.After);
                double mass=s.DisplayEngines.BurnMass(p.Total);
                p.Mass=p.Rcs||!Finite(mass)?"—":mass.ToString("0.000")+" t";
            }
            else if(p.Count>0&&p.Tab>=2)
            {
                selected=list[p.Tab==3?0:p.Sel];ut=selected.UT;p.Dv=selected.DeltaV.magnitude;p.Result=OrbitText(selected.nextPatch);
                if(p.Tab==2&&p.Edit<0)
                {
                    p.Labels[0]="RADIAL";p.Labels[1]="NORMAL";p.Labels[2]="PROGRADE";p.Labels[3]="SHIFT  s";
                    p.Values[0]=selected.DeltaV.x;p.Values[1]=selected.DeltaV.y;p.Values[2]=selected.DeltaV.z;p.Values[3]=0;
                }
            }
            else {p.Burn="—";return;}
            double burn=s.DisplayEngines.EstimateBurn(p.Dv);
            p.Dt=ut-now;p.Point=ut.ToString("0.0")+" s";p.Burn=p.Rcs||!Finite(burn)?"—":burn.ToString("0.0")+" s";
        }
    }

    public sealed partial class SSAEfbSystem
    {
        internal readonly NodeSetup Setup=new NodeSetup();
        readonly ManeuverPlan[] planners=Array.ConvertAll(new int[SSAEfbScreen.Count],x=>new ManeuverPlan());
    }
}
