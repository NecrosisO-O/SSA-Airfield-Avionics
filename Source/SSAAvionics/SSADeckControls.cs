using System;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed class DeckControls
    {
        bool restored;
        internal void Restore(SSAVesselState s)
        {
            if(restored)return;
            var m=s.Ovh.Settings;
            if(m==null)return;
            s.Systems.Reserve=Mathf.Clamp(m.reservePct,0,50);
            s.Systems.Group=Mathf.Clamp(m.monitorGroup,0,5);
            s.Systems.Page=Mathf.Clamp(m.systemsPage,0,7);
            restored=true;
        }
        internal void Save(SSAVesselState s)
        {
            var m=s.Ovh.Settings;if(!restored||m==null)return;
            m.reservePct=(int)s.Systems.Reserve;m.monitorGroup=s.Systems.Group;m.systemsPage=s.Systems.Page;
        }
        internal ITargetable Candidate;
        internal int Selection;
        MonoBehaviour radio;
        FieldInfo volume,initial,reply;
        float retry;
        // Attenuate the two live sources only. Chatterer owns its setting and
        // may write a new level while a warning is playing.
        struct VoiceSource
        {
            AudioSource source;
            float original,last;
            internal void Set(AudioSource next,float gain)
            {
                if(next!=source){
                    Restore();
                    source=next;
                    if(source)original=last=source.volume;
                }
                if(!source)return;
                if(!Mathf.Approximately(source.volume,last))original=source.volume;
                source.volume=last=original*gain;
            }
            internal void Restore()
            {
                if(source&&Mathf.Approximately(source.volume,last))source.volume=original;
                source=null;
            }
        }
        VoiceSource initialVoice,replyVoice;
        float radioGain=1,releaseAt;
        internal void ReleaseRadio()
        {
            initialVoice.Restore();replyVoice.Restore();
            radioGain=1;releaseAt=0;
        }
        internal void MixRadio(bool speaking)
        {
            if(!speaking&&radioGain>=1)return;
            if((!radio&&Com(0)<0)||initial==null||reply==null){ReleaseRadio();return;}
            try
            {
                float now=Time.realtimeSinceStartup;
                if(speaking)releaseAt=now+.15f;
                bool lower=now<releaseAt;
                radioGain=Mathf.MoveTowards(radioGain,lower?.28f:1f,Time.unscaledDeltaTime*(lower?10f:3f));
                if(radioGain==1){ReleaseRadio();return;}
                initialVoice.Set(initial.GetValue(radio) as AudioSource,radioGain);
                replyVoice.Set(reply.GetValue(radio) as AudioSource,radioGain);
            }
            catch(Exception){ReleaseRadio();radio=null;retry=Time.realtimeSinceStartup+15;}
        }
        internal int Com(int dir)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
            try
            {
                if(!radio && Time.realtimeSinceStartup>=retry)
                {
                    retry=Time.realtimeSinceStartup+15;
                    // Asking the assembly binder for an absent optional mod logs an error in KSP.
                    Type t=null;
                    foreach(var mod in AssemblyLoader.loadedAssemblies)
                        if(mod.name=="Chatterer"){t=mod.assembly.GetType("Chatterer.chatterer",false);break;}
                    if(t==null)return -1;
                    radio=UnityEngine.Object.FindObjectOfType(t) as MonoBehaviour;
                    volume=t.GetField("chatter_vol_slider",flags);
                    initial=t.GetField("initial_chatter",flags);reply=t.GetField("response_chatter",flags);
                }
                if(!radio||volume==null)return -1;
                float f=(float)volume.GetValue(radio);
                if(dir!=0)
                {
                    f=Mathf.Clamp01(f+.1f*dir);
                    volume.SetValue(radio,f);
                    foreach(var field in new[]{initial,reply})
                    {
                        AudioSource source=field?.GetValue(radio) as AudioSource;
                        if(source)source.volume=f;
                    }
                }
                return Mathf.RoundToInt(100*f);
            }
            catch(Exception){return -1;}
        }
        internal float LastRead=-1;
        internal double Dv,Seconds;
        internal int Count;
        internal void Update(SSAVesselState s)
        {
            if(Time.realtimeSinceStartup-LastRead<.12f)return;
            LastRead=Time.realtimeSinceStartup;
            s.Efb.Setup.Read(s.Efb.MechJeb);
            Count=s.Vessel.patchedConicSolver?.maneuverNodes?.Count??0;
            Dv=s.Efb.MechJeb.NextNode?.DeltaV.magnitude??0;
            Seconds=Count==0||s.Efb.Setup.Rcs?double.NaN:s.DisplayEngines.EstimateBurn(Dv);
        }
    }
    public sealed partial class SSAMasProxy
    {
        public double DeckCommand(double id,double delta)
        {
            if(!_s.Ovh.PoweredBus||V!=FlightGlobals.ActiveVessel||FlightDriver.Pause)return 0;
            var deck=_s.Deck;var view=_s.Systems;
            int k=(int)id,d=Math.Sign(delta);
            if(k>=30 && k<=34)_s.Efb.Setup.Press(_s,k);
            else if(k<3)_s.Gpws.Mix(k,d);
            else if(k==3)deck.Com(d);
            else if(k==4)view.Reserve=Mathf.Clamp((int)view.Reserve+5*d,0,50);
            else if(k==5)view.Group=Mathf.Clamp(view.Group+d,0,5);
            else if(k==6)
            {
                deck.Selection=(deck.Selection+d+24)%24;
                deck.Candidate=ManeuverPlan.NextTarget(V,deck.Candidate??V.targetObject,d);
            }
            else if(k>=10&&k<18)view.Page=k-10;
            else if(k==18)_s.Ovh.Press("Sw_FuelBal");
            else if(k==19 && deck.Candidate!=null && (!_s.Efb.MechJeb.NodeStatus(out bool run,out bool busy) || !run && !busy))
                FlightGlobals.fetch.SetVesselTarget(deck.Candidate);
            deck.Save(_s);deck.LastRead=-1;
            return 1;
        }
        public double DeckPosition(double id)
        {
            var deck=_s.Deck;int k=(int)id;
            if(k>=0&&k<3)return _s.Gpws.Mix(k,0);
            if(k==3)return Math.Max(0,deck.Com(0));
            var m=_s.Systems;
            if(k==4)return m.Reserve;
            if(k==5)return m.Group;
            if(k==6)return deck.Selection;
            if(!_s.Ovh.PoweredBus)return 0;
            if(k>=10&&k<18)return m.Page==k-10?1:0;
            if(k==18)return _s.Ovh.IsOn("Sw_FuelBal")?1:0;
            deck.Update(_s);
            var setup=_s.Efb.Setup;
            if(k==32)return setup.Lead<4?0:setup.Lead<7.5?1:setup.Lead<20?2:3;
            return (k==30?setup.Auto:k==33&&setup.Rcs)?1:0;
        }
        public string DeckText(double id)
        {
            if(!_s.Ovh.PoweredBus)return "";
            var d=_s.Deck;var m=_s.Systems;int k=(int)id;
            if(k<3)return (20*_s.Gpws.Mix(k,0))+"%";
            if(k==3){int gain=d.Com(0);return gain<0?"--":gain+"%";}
            if(k==4)return m.Reserve+"%";
            if(k==5)return _s.DisplayEngines.Read(_s).FuelTotal.ToString("0.00")+" T";
            if(k==6||k==7)
            {
                var data=_s.DisplayEngines.Read(_s);int g=m.Group;
                var e=(g<3?data.Engines:data.Rockets)[g%3];
                return e.Count==0?"--":k==6?e.Temp.ToString("0.0")+"%":e.Mode;
            }
            if(k==8||k==9)
            {
                var t=k==8?d.Candidate:V.targetObject;
                string name=t is CelestialBody b?b.bodyName:t?.GetName()??"--";
                return name.Length>16?name.Substring(0,16):name;
            }
            d.Update(_s);
            if(k==10)return d.Count>0?"1/"+d.Count:"--";
            if(k==11)return d.Count>0?d.Dv.ToString("0.0"):"--";
            if(k==12)return _s.Efb.Setup.Rcs?"RCS":double.IsNaN(d.Seconds)?"--":d.Seconds.ToString("0.0");
            if(k==13)return _s.Efb.Setup.Available?_s.Efb.Setup.Lead.ToString("0.#"):"--";
            if(k==14)return _s.Ovh.IsOn("Sw_FuelBal")?"ON":"OFF";
            return "";
        }
    }
}
