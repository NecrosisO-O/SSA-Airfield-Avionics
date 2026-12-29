using System;
using System.Collections;
using UnityEngine;

namespace SSAAvionics
{
    internal struct StowGroup
    {
        internal int Count, In, Moving, Fault;
        internal void Add(int state)
        {
            Count++;
            if(state==0)In++;else if(state==2)Moving++;else if(state==3)Fault++;
        }
        internal bool Clear=>Count==In;
        internal string Text=>Count==0?"--":Fault>0?"CHECK":Moving>0?"MOV":Count>1?In+"/"+Count:Clear?"IN":"OUT";
    }
    public sealed partial class SSAOverhead
    {
        internal static readonly string[] Equipment={"SOLAR","ANT","RAD","BAY","DOCK","LDR"};
        internal readonly StowGroup[] Groups=new StowGroup[7];
        internal string ExternalNote {get;private set;}
        internal int StowLock {get;private set;}
        static int Position(ModuleDeployablePart p)
        {
            switch(p.deployState)
            {
                case ModuleDeployablePart.DeployState.RETRACTED:return 0;
                case ModuleDeployablePart.DeployState.EXTENDED:return 1;
                case ModuleDeployablePart.DeployState.EXTENDING:
                case ModuleDeployablePart.DeployState.RETRACTING:return 2;
                default:return 3;
            }
        }
        static int Position(ModuleAnimateGeneric a,float closed)
        {
            if(a==null)return 3;
            if(a.aniState==ModuleAnimateGeneric.animationStates.MOVING)return 2;
            if(Math.Abs(a.Progress-closed)<.005f)return 0;
            return Math.Abs(a.Progress-(1-closed))<.005f?1:3;
        }
        internal void ExternalScan(int command=-1)
        {
            Array.Clear(Groups,0,Groups.Length);
            StowLock=0;
            foreach(var part in V.parts)
            for(int i=0;i<part.Modules.Count;i++)
            {
                var module=part.Modules[i];
                if(module is ModuleDeployablePart d)
                {
                    bool dish=module.moduleName=="ModuleDeployableReflector";
                    int g=d is ModuleDeployableSolarPanel?0:d is ModuleDeployableAntenna||dish?1:d is ModuleDeployableRadiator?2:-1;
                    if(g<0||!d.useAnimation)continue;
                    int state=Position(d);
                    Groups[g].Add(!d.retractable&&state==1?3:state);
                    if(dish)Groups[6].Add(state);
                    if((command==g || command==6&&dish)&&state==1&&d.retractable)d.Retract();
                    if(command==7&&dish&&state==0&&d.retractable)d.Extend();
                }
                else if(module is RetractableLadder ladder)
                {
                    bool inside=ladder.Events["Extend"]?.active==true, outside=ladder.Events["Retract"]?.active==true;
                    int state=inside&&ladder.StateName=="Retracted"?0:outside&&ladder.StateName=="Extended"?1:!inside&&!outside?2:3;
                    Groups[5].Add(state);
                    if(command==5&&state==1)ladder.Retract();
                }
                else if(module is ModuleCargoBay bay)
                {
                    int ix=bay.DeployModuleIndex;
                    var a=ix<0||ix>=part.Modules.Count?null:part.Modules[ix] as ModuleAnimateGeneric;
                    int state=Position(a,bay.closedPosition);
                    Groups[3].Add(state);
                    if(command==3&&state==1&&!a.isOneShot&&a.allowManualControl)a.Toggle();
                }
                else if(module is ModuleDockingNode port)
                {
                    var cover=DockShield(port);
                    if(cover==null)continue;
                    bool locked=port.otherNode!=null || port.state==null || !(port.state=="Ready"||port.state=="Disabled"||port.state=="Disengage");
                    if(locked)StowLock|=1<<4;
                    int state=Position(cover,0);
                    Groups[4].Add(state);
                    if(command==4&&state==1&&!locked&&!cover.isOneShot)cover.Toggle();
                }
            }
            string note=null;
            for(int k=0;k<6;k++)if(!Groups[k].Clear)note=(note??"STOW")+ " "+Equipment[k];
            ExternalNote=note;
        }
        internal string Stow(int k)
        {
            ExternalScan();
            if(k<0||k>7||Groups[Math.Min(k,6)].Count==0)return "NOT FITTED";
            if((StowLock&(1<<k))!=0)return "DOCK IN USE";
            if(k==2&&(S.PeakSkinHeatFrac>=.75 || S.PeakIntHeatFrac>=.75 || Get(_ann,"CORE HOT",false)))return "RAD   /   HOT";
            if(k==7&&(S.DynPressKpa>.05 || S.Entry.Active))return "DISH   /   CHECK Q";
            ExternalScan(k);
            return k==7?"DISH   /   CHECK EXT":"STOW   /   "+(k==6?"DISH":Equipment[k]);
        }
    }

    public sealed partial class SSAMasProxy
    {
        int stowSerial;
        const float HoldSeconds=.8f;
        int dishHold;
        float dishUntil;
        static readonly string[] Countdown={"","0.1","0.2","0.3","0.4","0.5","0.6","0.7","0.8"};
        int DishCountdown => dishHold==stowSerial && dishHold!=0 ?
            Mathf.Clamp(Mathf.CeilToInt((dishUntil-Time.realtimeSinceStartup)*10),0,8) : 0;

        public double StowHold(double group,double down)
        {
            int serial=++stowSerial;
            if(down>0&&V!=null&&_s.Ovh.PoweredBus&&V==FlightGlobals.ActiveVessel)
                _fc.StartCoroutine(WaitStow(serial,(int)group));
            return 1;
        }
        IEnumerator WaitStow(int serial,int group)
        {
            var owner=_s;
            var vessel=V;
            float t=Time.realtimeSinceStartup;
            if(group==6||group==7){dishHold=serial;dishUntil=t+HoldSeconds;}
            while(stowSerial==serial&&owner==_s&&vessel!=null&&vessel==V&&HighLogic.LoadedSceneIsFlight&&
                Input.GetMouseButton(0)&&!FlightDriver.Pause&&Application.isFocused&&
                _s.Ovh.PoweredBus&&V==FlightGlobals.ActiveVessel&&_fc.vessel==V&&CameraManager.Instance!=null&&
                CameraManager.Instance.currentCameraMode==CameraManager.CameraMode.IVA)
            {
                if(Time.realtimeSinceStartup-t>=HoldSeconds)
                {
                    dishHold=0;
                    NodeNotice(_s.Ovh.Stow(group));yield break;
                }
                yield return null;
            }
            if(dishHold==serial)dishHold=0;
        }
        public string StowStatus(double group)
        {
            if(!_s.Ovh.PoweredBus)return "";
            int k=(int)group;
            int ticks=DishCountdown;
            if(k==6&&ticks>0)return Countdown[ticks];
            if(k==7)return CommNet.CommNetScenario.CommNetEnabled && V.Connection!=null?
                (V.Connection.IsConnected?(100*V.Connection.SignalStrength).ToString("0")+"%":"LOSS"):"--";
            var g=_s.Ovh.Groups[k];return k==6&&g.Count==1&&g.In==0&&g.Moving==0&&g.Fault==0?"EXT":g.Text;
        }
        public double StowLamp(double group)
        {
            if(group==6)return _s.Ovh.PoweredBus && DishCountdown>0 ? 1 : 0;
            var g=_s.Ovh.Groups[(int)group];
            return _s.Ovh.PoweredBus&&(_s.LampTestActive||!g.Clear)?1:0;
        }
    }
}
