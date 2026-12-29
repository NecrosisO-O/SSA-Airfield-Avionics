using System;
using System.IO;
using UnityEngine;

namespace SSAAvionics
{
    // The saved object is a view. No pending tap, flight command, target, or computed burn
    // belongs in a preset. The same codec supplies undo, cross-deck copy and vessel saves.
    internal enum SillPage
    {
        Airport, Charts, Takeoff, Landing, Autopilot, Guidance, Planner, Nodes, Deorbit, Orbit, Camera,
        Alarms, Log, Crew, Resources, Science, Pfd, Nd, Eicas, Orb, Dock, Sys, Life,
        Fuel, Feed, Burn, Balance, Thermal, Power, Controls, Entry,
        Nav, Terrain, Weather, Track, Data, Trend, Profile, Count
    }

    internal sealed class SillPane
    {
        internal SillPage Page;
        internal readonly SSAEfbScreen Screen=new SSAEfbScreen();
        internal readonly SSASystemView System=new SSASystemView();
        internal int Range=3,Mode=2,Cells=4,Blank;
        internal bool Link,Ctr,Vsd,Terr,Wx;
        internal readonly int[] Sources={0,1,2,3,4,5},Styles={0,1,2,0,3,3},Units=new int[6];
        internal bool IsSystem=>Page>=SillPage.Fuel&&Page<=SillPage.Entry;
        internal bool IsMirror=>Page>=SillPage.Pfd&&Page<=SillPage.Life;
        internal bool IsNav=>Page>=SillPage.Nav&&Page<=SillPage.Track;
        internal bool IsChart=>Screen.App==SSAEfbApp.Home&&Screen.AirportTab==2;
        internal SillPane(SillPage page)
        {
            Page=page;
            var s=Screen;
            switch(page)
            {
                case SillPage.Airport:s.AirportTab=1;break;
                case SillPage.Charts:s.AirportTab=2;break;
                case SillPage.Takeoff:case SillPage.Landing:s.PerfTab=page==SillPage.Takeoff?1:2;break;
                case SillPage.Autopilot:case SillPage.Guidance:s.App=SSAEfbApp.Autopilot;s.EntryPage=page==SillPage.Guidance;break;
                case SillPage.Planner:case SillPage.Nodes:case SillPage.Orbit:case SillPage.Deorbit:
                    s.App=SSAEfbApp.Orbit;s.ReturnTab=page==SillPage.Orbit?0:page==SillPage.Deorbit?1:5;break;
                case SillPage.Camera:s.App=SSAEfbApp.Cameras;break;
                case SillPage.Alarms:s.App=SSAEfbApp.Alarms;break;
                case SillPage.Log:s.App=SSAEfbApp.Log;break;
                case SillPage.Crew:s.App=SSAEfbApp.Crew;break;
                case SillPage.Resources:s.App=SSAEfbApp.Resources;break;
                case SillPage.Science:s.App=SSAEfbApp.Science;break;
                case SillPage.Terrain:Terr=Vsd=true;break;
                case SillPage.Weather:Wx=true;break;
                case SillPage.Track:Range=8;break;
            }
            if(IsSystem)System.Page=(int)page-(int)SillPage.Fuel;
        }
        internal void Write(BinaryWriter w)
        {
            var s=Screen;var c=s.Charts;var m=s.MapView;
            w.Write((byte)Page);
            foreach(int n in new[]{Range,Mode,Cells,Blank,System.Page,System.Offset,System.Group,(int)System.Reserve,
                    s.Brightness,s.CamIndex,s.ReturnTab,s.AirportTab,s.PerfTab,s.TakeoffFlap,s.LandingFlap,s.ManualVapp,s.PlanBrake,
                    c.Index,c.Section,c.Filter,c.Page,m.Zoom,(int)s.App})w.Write(n);
            foreach(bool b in new[]{Link,Ctr,Vsd,Terr,Wx,s.Night,s.MjPage,s.EntryPage,c.Catalog,c.Live,c.Dark??s.Night,m.Fit,m.North,m.Free,m.Info})w.Write(b);
            foreach(float f in new[]{c.Scale,c.Pan.x,c.Pan.y,m.Pan.x,m.Pan.y})w.Write(f);
            w.Write(c.Favorites??"");w.Write(c.Recent??"");
            for(int j=0;j<6;j++){w.Write((byte)Sources[j]);w.Write((byte)Styles[j]);w.Write((byte)Units[j]);}
        }
        internal static SillPane Read(BinaryReader r)
        {
            int N(int max,int min=0)=>Mathf.Clamp(r.ReadInt32(),min,max);
            float F(){float v=r.ReadSingle();return float.IsNaN(v)?0:Mathf.Clamp(v,-100000,100000);}
            int id=r.ReadByte();if(id>=(int)SillPage.Count)throw new InvalidDataException();
            var p=new SillPane((SillPage)id);var s=p.Screen;var c=s.Charts;var m=s.MapView;
            p.Range=N(8);p.Mode=N(3);p.Cells=N(6,1);if(p.Cells==3||p.Cells==5)p.Cells=4;
            p.Blank=N(2);p.System.Page=N(7);p.System.Offset=N(999);p.System.Group=N(5);p.System.Reserve=N(50);
            s.Brightness=N(5,1);s.CamIndex=N(4096);s.ReturnTab=N(5);s.AirportTab=N(2);s.PerfTab=N(2);
            s.TakeoffFlap=N(1);s.LandingFlap=N(3);s.ManualVapp=N(1200);s.PlanBrake=N(5);
            c.Index=N(4096);c.Section=N(5,-1);c.Filter=N(2);c.Page=N(512);m.Zoom=N(5);s.App=(SSAEfbApp)N((int)SSAEfbApp.Settings,-1);
            p.Link=r.ReadBoolean();p.Ctr=r.ReadBoolean();p.Vsd=r.ReadBoolean();p.Terr=r.ReadBoolean();p.Wx=r.ReadBoolean();
            s.Night=r.ReadBoolean();s.MjPage=r.ReadBoolean();s.EntryPage=r.ReadBoolean();c.Catalog=r.ReadBoolean();
            c.Live=r.ReadBoolean();c.Dark=r.ReadBoolean();m.Fit=r.ReadBoolean();m.North=r.ReadBoolean();m.Free=r.ReadBoolean();m.Info=r.ReadBoolean();
            c.Scale=Mathf.Max(0,F());c.Pan=new Vector2(F(),F());m.Pan=new Vector2(F(),F());
            c.Favorites=r.ReadString();c.Recent=r.ReadString();
            if(p.IsChart){c.Discover();if(c.Index>=c.Files.Count){c.Catalog=true;c.Index=0;}}
            for(int j=0;j<6;j++){p.Sources[j]=r.ReadByte()%SillHistory.Size;p.Styles[j]=r.ReadByte()%4;p.Units[j]=r.ReadByte()%2;}
            return p;
        }
    }

    internal sealed class SillLayout
    {
        internal static readonly string[] Tasks={"TAXI","ASCENT","CRUISE","ORBIT","DOCK","ENTRY","APP","TEST"};
        internal readonly SillPane[] Panes=new SillPane[3];
        // Pages keep their place in Panes (touch state and planner drafts belong to it). Order says where they are shown:
        // first the main window, then the upper and the lower small one.
        internal readonly int[] Order={0,1,2};
        internal int Id=-1,Split;
        internal void Bring(int pane){int k=Array.IndexOf(Order,pane);Order[k]=Order[0];Order[0]=pane;}
        /// <summary>The page that can stand upright beside another one, -1 without a chart.</summary>
        internal int Sheet{get{foreach(int j in Order)if(Panes[j].IsChart)return j;return -1;}}
        /// <summary>The division actually on the glass: without a chart there is nothing to put beside the page.</summary>
        internal int View=>Split==SillGlass.Chart&&Sheet<0?SillGlass.Three:Split;
        /// <summary>Which page a window shows, -1 for none.</summary>
        internal int Shown(int window)
        {
            int view=View;
            if(view==SillGlass.Three)return window<3?Order[window]:-1;
            if(view==SillGlass.Full)return window==SillGlass.Main?Order[0]:-1;
            int sheet=Sheet;
            if(window==SillGlass.Sheet)return sheet;
            return window!=SillGlass.Main?-1:Order[0]!=sheet?Order[0]:Order[1];
        }
        internal int WindowOf(int pane){for(int w=0;w<SillGlass.Windows;w++)if(Shown(w)==pane)return w;return -1;}
        internal SillLayout Clone()
        {
            using(var m=new MemoryStream()){
                Write(new BinaryWriter(m));m.Position=0;return Read(new BinaryReader(m));
            }
        }
        internal void Write(BinaryWriter w){
            w.Write(Id);w.Write(Split);w.Write(Order[0]);w.Write(Order[1]);
            foreach(var p in Panes)p.Write(w);
        }
        internal static SillLayout Read(BinaryReader r,int version=SillDesk.Version){
            var l=new SillLayout{Id=Mathf.Clamp(r.ReadInt32(),-1,15)};
            int a=r.ReadInt32(),b=r.ReadInt32(),c=r.ReadInt32();
            if(version==1){
                // Three separate screens: number of joined screens, the first of them, the page they shared.
                if(a>=2&&a<=3&&c>=0&&c<3){l.Bring(c);if(a==3)l.Split=SillGlass.Full;}
            }else{
                l.Split=a>=0&&a<=2?a:0;
                if(b>=0&&b<3&&c>=0&&c<3&&b!=c){l.Order[0]=b;l.Order[1]=c;l.Order[2]=3-b-c;}
            }
            for(int i=0;i<3;i++)l.Panes[i]=SillPane.Read(r);
            return l;
        }
        internal static SillLayout Factory(int id){
            var l=new SillLayout{Id=id};var p=l.Panes;
            void Set(SillPage a,SillPage b,SillPage c){p[0]=new SillPane(a);p[1]=new SillPane(b);p[2]=new SillPane(c);}
            switch(id){
                case 0:Set(SillPage.Airport,SillPage.Charts,SillPage.Airport);
                    p[1].Screen.Charts.Open(4);p[1].Screen.Charts.Section=2;
                    p[2].Screen.MapView.Fit=false;p[2].Screen.MapView.Zoom=0;p[2].Screen.MapView.North=false;break;
                case 1:Set(SillPage.Takeoff,SillPage.Eicas,SillPage.Fuel);break;
                case 2:Set(SillPage.Nav,SillPage.Autopilot,SillPage.Feed);break;
                case 3:Set(SillPage.Planner,SillPage.Nodes,SillPage.Burn);break;
                case 4:Set(SillPage.Dock,SillPage.Orb,SillPage.Camera);break;
                case 5:Set(SillPage.Guidance,SillPage.Track,SillPage.Thermal);break;
                case 6:Set(SillPage.Charts,SillPage.Charts,SillPage.Charts);
                    for(int i=0;i<3;i++){p[i].Link=true;p[i].Screen.Charts.Open(2);p[i].Screen.Charts.Section=2+i;}break;
                default:Set(SillPage.Data,SillPage.Controls,SillPage.Power);break;
            }
            return l;
        }
    }

    internal sealed class SillSlot
    {
        internal string Name,Label;
        internal SillLayout Layout;
    }

    internal sealed partial class SillDesk
    {
        internal const int Version=2;
        internal SillLayout Current=SillLayout.Factory(0),Undo;
        internal readonly SillSlot[] Slots=new SillSlot[16];
        internal readonly int[] Bindings={0,3,5,6};
        internal int Focus,Light=4,Revision,Epoch;
        internal bool Powered,Advice=true;
        internal readonly int Side;
        internal SillDesk Other;
        internal Action OnChange;
        internal Func<string> Arrival;
        internal SillDesk(int side)
        {
            Side=side;
            for(int i=0;i<8;i++)Slots[i]=new SillSlot{Name=SillLayout.Tasks[i],Label=SillLayout.Tasks[i],Layout=SillLayout.Factory(i)};
        }
        internal string Label(int key)=>Bindings[key]<0?"--":Slots[Bindings[key]]?.Label??"--";
        internal void Changed()
        {
            if(Current.WindowOf(Focus)<0)Focus=Current.Shown(SillGlass.Main);     // menus always act on a page in view
            Revision++;OnChange?.Invoke();
        }
        internal void Power(bool on)
        {
            if(on==Powered)return;
            Powered=on;Close();Undo=null;Epoch++;Revision++;
        }
        internal void Mark(){Undo=Current.Clone();Current.Id=-1;}
        internal void Restore(SillLayout l)
        {
            Undo=Current.Clone();Current=l.Clone();Focus=Current.Shown(SillGlass.Main);Close();Changed();
        }
        internal void Save(BinaryWriter w)
        {
            w.Write((byte)Focus);w.Write((byte)Light);w.Write(Advice);
            foreach(int key in Bindings)w.Write(key);
            Current.Write(w);
            for(int i=8;i<16;i++){
                var slot=Slots[i];w.Write(slot!=null);
                if(slot!=null){w.Write(slot.Name);w.Write(slot.Label);slot.Layout.Write(w);}
            }
        }
        internal void Load(BinaryReader r,int version)
        {
            Focus=r.ReadByte()%3;Light=Mathf.Clamp((int)r.ReadByte(),1,5);Advice=r.ReadBoolean();
            for(int j=0;j<4;j++)Bindings[j]=Mathf.Clamp(r.ReadInt32(),-1,15);
            Current=SillLayout.Read(r,version);
            // The selected one of the three old screens becomes the main window.
            if(version==1&&Current.Split==SillGlass.Three)Current.Bring(Focus);
            for(int i=8;i<16;i++)if(r.ReadBoolean())Slots[i]=new SillSlot{Name=r.ReadString(),Label=r.ReadString(),Layout=SillLayout.Read(r,version)};
            for(int j=0;j<4;j++)if(Bindings[j]>=0&&Slots[Bindings[j]]==null)Bindings[j]=-1;
            if(Current.Id>=0&&Slots[Current.Id]==null)Current.Id=-1;
            if(Current.WindowOf(Focus)<0)Focus=Current.Shown(SillGlass.Main);
        }
        internal static string Pack(SillDesk[] desks){
            using(var m=new MemoryStream()){
                var w=new BinaryWriter(m);w.Write(Version);
                foreach(var d in desks)d.Save(w);
                // A KSP ConfigNode treats // as a comment even within a field.
                return Convert.ToBase64String(m.ToArray()).TrimEnd('=').Replace('/','_').Replace('+','-');
            }
        }
        internal static SillDesk[] Unpack(string data){
            var d=new[]{new SillDesk(0),new SillDesk(1)};
            if(!string.IsNullOrEmpty(data)&&data.Length<196608){
                try{
                    var bytes=Convert.FromBase64String(data.Replace('_','/').Replace('-','+').PadRight((data.Length+3)/4*4,'='));
                    using(var r=new BinaryReader(new MemoryStream(bytes))){
                        int version=r.ReadInt32();
                        if(version<1||version>Version)throw new InvalidDataException();
                        foreach(var desk in d)desk.Load(r,version);
                    }
                }catch(Exception e){Debug.LogWarning("[SSA Sill] Invalid layout: "+e.Message);return Unpack(null);}
            }
            d[0].Other=d[1];d[1].Other=d[0];return d;
        }
    }
}
