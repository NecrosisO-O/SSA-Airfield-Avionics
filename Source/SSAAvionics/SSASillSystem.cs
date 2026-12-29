using System;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAEfbSystem
    {
        SillDesk[] desks;
        readonly SSAEfbHits[] _sillHits=new SSAEfbHits[SSAEfbScreen.Count];
        readonly SillHistory history=new SillHistory();
        readonly SSANdWeather[] weather=new SSANdWeather[SSAVesselState.NdGlobalIndex+1];
        internal SSANdWeather SillRadar(int range)=>weather[range]??(weather[range]=new SSANdWeather{Enabled=true});
        bool lastPower;
        void InitSills(string packed)
        {
            desks=SillDesk.Unpack(packed);
            foreach(var desk in desks){
                desk.Arrival=()=>_s.Fmc.RouteDestination?.Runway?.ShortId??(_s.Runway.ActiveTuned?_s.Runway.ActiveRunway.ShortId:null);
                desk.OnChange=()=>{Connect(desk);StoreSills();};
                Connect(desk);
            }
            SillPower(_s.Ovh.PoweredBus);
        }
        internal SillDesk Desk(int side)
        {
            Load();
            if(desks==null)InitSills(Module()?.sillState);
            return desks[side];
        }
        void StoreSills()
        {
            var m=Module();
            if(m!=null)m.sillState=SillDesk.Pack(desks);
        }
        void Connect(SillDesk desk)
        {
            for(int j=0;j<3;j++){
                int i=4+desk.Side*3+j;
                var p=desk.Current.Panes[j];
                if(_screens[i]==p.Screen){
                    if(p.Blank!=0)CancelSill(i);
                    continue;
                }
                _screens[i]=p.Screen;
                _screens[i].StationIndex=i;
                CancelSill(i);Touch(i);
            }
        }
        internal void CancelSill(int i)
        {
            _return.Cancel(i);
            _sillHits[i]=null;
            _screens[i].PressedHit=-1;
            _downHit[i]=default;
            _dragging[i]=false;
            _screens[i].Toast=null;
            _screens[i].ToastUntil=0;
            planners[i]=new ManeuverPlan();
            var v=_models[i].Maneuver;
            v.Valid=false;v.Pending=null;v.Note=null;v.Edit=-1;v.Job=v.Sel=v.Field=v.Leg=0;
            v.Tab=desks[(i-4)/3].Current.Panes[(i-4)%3].Page==SillPage.Nodes?2:0;
            _nextRefresh[i]=0;
        }
        void SillPower(bool power)
        {
            if(desks==null||power==lastPower)return;
            lastPower=power;
            foreach(var d in desks)d.Power(power);
            for(int i=4;i<SSAEfbScreen.Count;i++)CancelSill(i);
            if(!power){history.Count=0;history.Gap=true;history.Last=double.NaN;}
        }
        internal void BindHits(int i,SSAEfbHits hits)=>_sillHits[i]=hits;
        internal void SillUp(int i,double nx,double ny)
        {
            var d=Desk((i-4)/3);
            if(!d.Powered||!_s.Ovh.PoweredBus||V!=FlightGlobals.ActiveVessel)return;
            int j=(i-4)%3;
            var s=_screens[i];var p=d.Current.Panes[j];
            var hit=_downHit[i];
            if(!_dragging[i]&&s.PressedHit>=0&&hit.Contains((float)((1-nx)*1280),(float)((1-ny)*800))){
                if(hit.Action==SSAEfbAction.Home){s.PressedHit=-1;d.Browse();return;}
                if(hit.Action==SSAEfbAction.OpenApp&&(hit.Arg==(int)SSAEfbApp.Displays||hit.Arg==(int)SSAEfbApp.Map||
                   hit.Arg==(int)SSAEfbApp.Kos||hit.Arg==(int)SSAEfbApp.Cameras)){s.PressedHit=-1;d.Browse();return;}
            }
            int before=s.ReturnTab;
            bool changing=hit.Action==SSAEfbAction.AfdsTab||hit.Action==SSAEfbAction.PerfTab||
                hit.Action==SSAEfbAction.ReturnPage||hit.Action==SSAEfbAction.Amm&&hit.Arg==0||
                hit.Action==SSAEfbAction.Chart&&hit.Arg==0||hit.Action==SSAEfbAction.Maneuver&&hit.Arg==50;
            var snapshot=changing&&!_dragging[i]&&s.PressedHit>=0?d.Current.Clone():null;
            Up(i,nx,ny);
            if(before==5&&s.ReturnTab!=5)CancelSill(i);
            if(p.IsChart)d.LinkChart(j);
            if(s.App==SSAEfbApp.Orbit)p.Page=s.ReturnTab==5?(_models[i].Maneuver.Tab==2?SillPage.Nodes:SillPage.Planner):s.ReturnTab==0?SillPage.Orbit:SillPage.Deorbit;
            if(s.App==SSAEfbApp.Autopilot)p.Page=s.EntryPage?SillPage.Guidance:SillPage.Autopilot;
            if(s.App==SSAEfbApp.Home)p.Page=s.AirportTab==2?SillPage.Charts:s.AirportTab==1?SillPage.Airport:s.PerfTab==2?SillPage.Landing:SillPage.Takeoff;
            if(snapshot!=null&&(snapshot.Panes[j].Page!=p.Page||before!=s.ReturnTab)){
                d.Undo=snapshot;d.Current.Id=-1;
            }
            d.Changed();
        }
        internal SSADeorbitModel Profile(int i)=>_return.Refresh(_s,i,Planetarium.GetUniversalTime(),2);
        internal SillHistory Values()
        {
            double ut=Planetarium.GetUniversalTime();
            if(ut>=history.Last&&ut-history.Last<.249)return history;
            var e=_s.Entry;var v=V;var a=history.Values;
            a[0]=e.Alpha;a[1]=_s.DynPressKpa;a[2]=100*_s.PeakSkinHeatFrac;a[3]=e.Bank;
            a[4]=e.HasWheels?100*e.WheelDemand:double.NaN;
            a[5]=_resRate.ContainsKey("MonoPropellant")?Rate("MonoPropellant"):double.NaN;
            a[6]=v.altitude*.001;a[7]=v.verticalSpeed;a[8]=v.srfSpeed;a[9]=v.GetTotalMass();
            a[10]=_s.Ovh.EcMax>0?100*_s.Ovh.EcAmount/_s.Ovh.EcMax:double.NaN;
            a[11]=e.MonoFraction<0?double.NaN:e.MonoFraction*100;
            a[12]=100*v.ctrlState.pitch;a[13]=100*v.ctrlState.roll;
            history.Command[0]=e.Active?e.TargetAoa:double.NaN;history.Command[3]=e.Active?e.TargetBank:double.NaN;
            history.Push(ut,TimeWarp.CurrentRate>1.01f);return history;
        }
    }
}
