using System;
using System.Threading.Tasks;
using System.IO;
using System.Globalization;
using UnityEngine;
using static System.Math;

namespace SSAAvionics
{
    // Per vessel. No guidance or throttle authority. Only a confirmed press on
    // the same physical station may append a single stock maneuver node.
    internal sealed class SSADeorbitSystem
    {
        static readonly Lazy<SSAC6Entry> Table = new Lazy<SSAC6Entry>(()=>new SSAC6Entry());
        int runway=-1, pe=25, alpha=20, reserve=500, station=-1, revision, requested;
        bool power=true;
        double pendingUT, pendingDv, pendingAt, sampled=-1000, lastUT=-1;
        double pinnedUT, pinnedDv;
        ManeuverNode pinned;
        Task<SSADeorbitModel> work;
        SSADeorbitModel page;
        readonly SSADeorbitRecorder recorder = new SSADeorbitRecorder();
        const string Wait="COMPUTING PROFILE";

        internal static bool Match(Vessel v)
        {
            if(v.vesselName==null || v.vesselName.IndexOf("HF1-C6",StringComparison.OrdinalIgnoreCase)<0) return false;
            int wings=0,controls=0,boosters=0,fins=0;
            foreach(Part part in v.parts)
            {
                switch(part.partInfo?.name)
                {
                    case "B9.Aero.Wing.Procedural.TypeA": wings++; break;
                    case "B9.Aero.Wing.Procedural.TypeC": controls++; break;
                    case "LiquidEngineRV-1": boosters++; break;
                    case "airlinerTailFin": fins++; break;
                }
            }
            return wings==14 && controls==14 && boosters==4 && fins==1;
        }

        static ReturnOrbit Snapshot(Vessel v,double ut,RunwaySpec r)
        {
            var body=v.mainBody;
            var up=ReturnVector.Up(v.latitude,v.longitude);
            var east=ReturnVector.East(v.longitude);
            var north=up.Cross(east);
            var vel=v.srf_velocity;
            var speed=east*Vector3d.Dot(vel,v.east)+north*Vector3d.Dot(vel,v.north)
                +up*Vector3d.Dot(vel,(v.CoM-body.position).normalized);
            return new ReturnOrbit(ut,body.Radius,body.gravParameter,2*PI/body.rotationPeriod,
                new ReturnState(up*(body.Radius+v.altitude),speed),r.GsLat,r.GsLon,r.HeadingDeg);
        }

        SSADeorbitModel NewPage(string note) => new SSADeorbitModel
        {
            Pe=pe, Alpha=alpha, Reserve=reserve, Power=power,
            Runway=SSARunwayGuidance.Runways[runway].ShortId, Message=note
        };

        void Invalidate()
        {
            revision++; page=null; station=-1; sampled=-1000;
        }
        internal void Cancel(int i) { if(i==station) station=-1; }

        static void Temperatures(SSAThermalSurvey s,SSADeorbitModel p)
        {
            SSADeorbitModel.Hot Read(SSAHeatPoint x) => new SSADeorbitModel.Hot
                { Label=x.Label, Temp=x.Temp, Limit=x.Valid?x.Limit:0 };
            p.Heat[0]=Read(s.Skin); p.Heat[1]=Read(s.Core); p.Heat[2]=Read(s.Nose);
            p.Heat[3]=Read(s.ForwardRcs); p.Heat[4]=Read(s.Fin); p.Heat[5]=Read(s.Wing);
            p.Heat[6]=Read(s.Engine); p.Heat[7]=Read(s.Intake);
        }

        internal SSADeorbitModel Refresh(SSAVesselState state,int i,double ut,int tab)
        {
            Vessel v=state.Vessel;
            if(runway<0) runway=state.Runway.ActiveIndex;
            var solver=v.patchedConicSolver;
            var nodes=solver?.maneuverNodes;
            if(pinned!=null && (nodes==null || !nodes.Contains(pinned) || Abs(pinned.UT-pinnedUT)>.1 ||
                (pinned.DeltaV-new Vector3d(0,0,-pinnedDv)).magnitude>.1))
            {
                if(ut<pinnedUT-20) recorder.Created=null;
                pinned=null; Invalidate();
            }
            if(ut<lastUT-.05) recorder.Created=null;
            if(ut<lastUT-.05 || ut-lastUT>30) Invalidate();
            lastUT=ut;
            if(work!=null && work.IsCompleted)
            {
                if(work.IsFaulted) Debug.LogWarning("[SSA] Deorbit: "+work.Exception.GetBaseException());
                if(requested==revision)
                {
                    page=work.IsFaulted?NewPage("PROFILE UNAVAILABLE"):work.Result;
                    if(page.Ready) recorder.Sample(state,page);
                }
                work=null;
            }
            if(page==null) page=NewPage(Wait);
            if(work==null && (ut-sampled>=(v.altitude<=70000?1:4) || sampled<0))
            {
                sampled=ut;
                var d=NewPage("");
                d.C6=Match(v);
                if(pinned!=null && ut>pinnedUT+10 && v.orbit.PeA>=70000) d.Message="NODE TIME PASSED";
                else if(!d.C6) d.Message="REQUIRES HF1-C6 AIRFRAME";
                else if(v.mainBody.bodyName!="Kerbin" || Abs(v.mainBody.Radius-600000)>1 ||
                        Abs(v.mainBody.atmosphereDepth-70000)>1) d.Message="STOCK KERBIN REQUIRED";
                else if(v.LandedOrSplashed) d.Message="ON GROUND";
                else
                {
                    d.Mach=state.Mach;
                    var o=Snapshot(v,ut,SSARunwayGuidance.Runways[runway]);
                    double mass=v.GetTotalMass();
                    double lf=state.GetResourceFractionAny("LiquidFuel");
                    double ox=state.GetResourceFractionAny("Oxidizer");
                    double mp=state.GetResourceFractionAny("MonoPropellant");
                    double lead=pinned==null?-1:Max(0,pinnedUT-ut);
                    requested=revision;
                    work=Task.Run(() => {
                        new SSADeorbitPredictor(o,Table.Value,d,mass,lf,ox,mp).Predict(lead);
                        return d;
                    });
                }
                if(work==null) page=d;
            }

            var p=page;
            p.AlphaNow=state.Entry.Alpha; p.BankNow=state.Entry.Bank; p.Q=state.DynPressKpa;
            Temperatures(state.Heat,p);
            p.Pinned=pinned!=null;
            bool blocked=nodes!=null && nodes.Count!=0;
            bool miss=Abs(p.Right)>Min(100,p.Reserve*.4) || Abs(p.Gap)>50;
            bool warp=TimeWarp.CurrentRate>1.01f;
            p.Node=!p.Ready?"NO SOLUTION":p.Live || p.Coast?"INBOUND":p.Pinned?"NODE SET":
                blocked?"NODE EXISTS":solver==null?"NO SOLVER":miss?"OUT OF CORRIDOR":
                p.BurnUT-ut<30?"TOO LATE":warp?"RETURN TO 1x":"ADD NODE";
            p.CanAdd=p.Node=="ADD NODE";
            if(!p.CanAdd || Abs(p.BurnUT-pendingUT)>.75 || Abs(p.Dv-pendingDv)>.15 ||
               Time.realtimeSinceStartup-pendingAt>10) station=-1;
            p.ConfirmStation=station;
            return p;
        }

        internal string Edit(SSAVesselState s,int i,int key,SSADeorbitModel shown)
        {
            if(page==null || shown!=page) return "REFRESH PROFILE";
            if(key==9 || key==10) return Node(s,i,key==10);
            if(pinned!=null && (key==4 || key==5)) return "NODE SET";
            switch(key)
            {
                case 3: runway=(runway+1)%SSARunwayGuidance.Runways.Length; break;
                case 4: pe=Max(15,pe-5); break;
                case 5: pe=Min(40,pe+5); break;
                case 6: alpha=Max(14,alpha-2); break;
                case 7: alpha=Min(20,alpha+2); break;
                case 8: power=!power; break;
                case 11: reserve=Max(100,reserve-100); break;
                case 12: reserve=Min(900,reserve+100); break;
                default: return null;
            }
            Invalidate();
            return null;
        }

        string Node(SSAVesselState s,int i,bool confirm)
        {
            Vessel v=s.Vessel;
            double ut=Planetarium.GetUniversalTime();
            var solver=v.patchedConicSolver;
            if(!page.CanAdd || !ManeuverPlan.CanWrite(v) || solver.maneuverNodes.Count!=0 ||
                (s.Efb.MechJeb.NodeStatus(out bool burning,out _) && burning) ||
                !s.Ovh.PoweredBus || !Match(v) || v.mainBody.bodyName!="Kerbin")
            { station=-1; return "CHECK ORBIT / NODES"; }
            if(!confirm)
            {
                station=i; pendingUT=page.BurnUT; pendingDv=page.Dv;
                pendingAt=Time.realtimeSinceStartup;
                return null;
            }
            if(i!=station || Time.realtimeSinceStartup-pendingAt>10) return "CONFIRM EXPIRED";
            station=-1;
            var o=Snapshot(v,ut,SSARunwayGuidance.Runways[runway]);
            if(pendingUT-ut<30 || o.Pe<70000 || !o.Arc(pendingUT-ut,pe*1000,false,out var arc) ||
                Abs(arc.Dv-pendingDv)>.15 || (arc.Air.R.Unit-ReturnVector.Up(page.EntryLat,page.EntryLon)).Length>.003)
            { Invalidate(); return "ORBIT CHANGED"; }
            ManeuverNode node=null;
            try
            {
                node=solver.AddManeuverNode(pendingUT);
                node.DeltaV=new Vector3d(0,0,-pendingDv);
                solver.UpdateFlightPlan();
                if(node.nextPatch==null || !(Abs(node.nextPatch.PeA-pe*1000)<500))
                    throw new InvalidOperationException("Pe mismatch");
                pinned=node; pinnedUT=pendingUT; pinnedDv=pendingDv;
                recorder.Created=page;
                Invalidate();
                return "NODE SET   /   MANUAL BURN";
            }
            catch(Exception ex)
            {
                if(node!=null && solver.maneuverNodes.Contains(node)) solver.RemoveManeuverNode(node);
                Debug.LogWarning("[SSA] Deorbit node: "+ex.Message);
                Invalidate(); return "CHECK NODE / PE";
            }
        }
    }

    // Independent from the flight recorder's write loop. Record only already
    // computed forecasts while a C6 flight-test trace is running.
    internal sealed class SSADeorbitRecorder
    {
        internal SSADeorbitModel Created;
        double last=-1000;
        string file;
        bool failed;

        internal void Sample(SSAVesselState state,SSADeorbitModel d)
        {
            if(failed || !d.Live || d.StartKm<=22 || d.CurrentKm>70) return;
            try
            {
                string trace=state.Afds.FlightTrace;
                if(string.IsNullOrEmpty(trace)) return;
                string path=Path.Combine(Path.GetDirectoryName(trace),"RETURN_"+Path.GetFileName(trace).Substring(5));
                bool first=path!=file;
                if(!first && d.Epoch>=last && d.Epoch-last<10) return;
                using(var w=new StreamWriter(path,true,System.Text.Encoding.ASCII))
                {
                    if(w.BaseStream.Length==0) w.WriteLine("vessel,source,ut,rwy,pe,alpha,reserve,power,burn_ut,dv,entry_ut,alt_km,air_ut,air_lat,air_lon,end_ut,end_lat,end_lon,field_km,peak_q,peak_g,flux_kw_m2");
                    void Write(string source,SSADeorbitModel p)
                    {
                        w.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "{0:N},{1},{2:F3},{3},{4:F3},{5},{6},{7},{8:F3},{9:F3},{10:F3},{11:F3},{12:F3},{13:F7},{14:F7},{15:F3},{16:F7},{17:F7},{18:F2},{19:F3},{20:F3},{21:F1}",
                            state.Vessel.id,source,p.Epoch,p.Runway,source=="NODE"?p.Pe:p.ActualPe,p.Alpha,p.Reserve,
                            p.Power?1:0,p.BurnUT,p.Dv,p.InterfaceUT,p.StartKm,p.AirUT,p.AirLat,p.AirLon,
                            p.EndUT,p.EndLat,p.EndLon,p.ToField,p.PeakQ,p.PeakG,p.PeakFlux));
                    }
                    if(first && Created!=null && Created.BurnUT<=d.Epoch && Abs(Created.InterfaceUT-d.Epoch)<1800)
                        Write("NODE",Created);
                    Write("LIVE",d);
                }
                file=path; last=d.Epoch;
            }
            catch(Exception e)
            {
                failed=true;
                Debug.LogWarning("[SSA] Return forecast log: "+e.Message);
            }
        }
    }
}
