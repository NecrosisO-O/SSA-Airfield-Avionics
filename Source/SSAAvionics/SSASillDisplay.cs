using System;
using System.Collections.Generic;
using UnityEngine;
using AvionicsSystems;

namespace SSAAvionics
{
    public sealed partial class SSAEfbSystem
    {
        internal readonly SSASillDisplay[] SillDisplays=new SSASillDisplay[2];
    }
    public sealed partial class SSAMasProxy
    {
        /// <summary>Touch on the curved side display. side 0 captain, 1 first officer; box counts from the forward end.</summary>
        public double SillPress(double side,double box,double x,double y)
        {
            _s.Efb.SillDisplays[(int)side]?.Press((int)box,(float)x,(float)y);
            return 1;
        }
        public double SillRelease(double side,double box,double x,double y)
        {
            _s.Efb.SillDisplays[(int)side]?.Release((int)box);
            return 1;
        }
    }

    // MAS grants the press (including crew consciousness). Keep tracking the actual cursor
    // across the touch boxes, even after leaving the one that was pressed.
    internal sealed class SillPointer:MonoBehaviour
    {
        internal SSASillDisplay Display;
        internal int Id;
        void OnMouseDrag(){if(Display!=null)Display.Track(Id);}
        void OnMouseOver(){if(Display!=null)Display.Hover();}
    }

    /// <summary>The 15-inch curved display of one pilot: up to three pages, the keys along the glass, and touch.</summary>
    public sealed class SSASillDisplay:InternalModule
    {
        [KSPField] public int sillSide;

        /// <summary>What belongs to one page slot wherever its window is: touch zones, chart, video and map caches.</summary>
        sealed class Slot
        {
            internal readonly SSAEfbRenderer Renderer=new SSAEfbRenderer();
            internal readonly SSAEfbHits Hits=new SSAEfbHits();
            internal readonly SillVideo Video=new SillVideo();
            internal SSANdDisplay Nd;
            internal SillPane Pane;
            internal float Next,Scan;
            internal void Rest(){Video.Dispose();Renderer.ReleaseChart();}
        }

        SSAVesselState state;
        SSAEfbSystem Efb=>state.Efb;
        SillDesk desk;
        readonly Slot[] slots={new Slot(),new Slot(),new Slot()};
        readonly BoxCollider[] boxes=new BoxCollider[SillGlass.Chords];
        SSAGlCanvas canvas;
        RenderTexture target;
        SSAPfdDisplay pfd;
        SSAEicasDisplay eicas;
        SSAMissionDisplay mission;
        int revision=-1,shownEpoch,draws;
        float reportAt,peak,errorAt;
        double elapsed;
        bool keysDirty;

        // the touch in progress: a key of the glass or a point on a window
        int press=-1,key=-1,window=-1,pane=-1,epoch,stamp;
        bool pad;
        float downTime;
        Vector2 start;

        int Screen(int slot)=>SSAEfbScreen.Tablets+3*sillSide+slot;

        void Init()
        {
            int maps=0;
            foreach(var m in internalProp.internalModules){
                if(m is SSAPfdDisplay a)pfd=a;
                if(m is SSANdDisplay b&&maps<3){b.Repeater=true;slots[maps++].Nd=b;}
                if(m is SSAEicasDisplay c)eicas=c;
                if(m is SSAMissionDisplay d)mission=d;
            }
            if(maps<3||pfd==null||eicas==null||mission==null)throw new InvalidOperationException("Side display prop is missing page modules");
            for(int j=0;j<boxes.Length;j++){
                var node=internalProp.FindModelTransform("SideTouch"+j);
                if(node==null||!(boxes[j]=node.GetComponent<BoxCollider>()))throw new InvalidOperationException("Missing touch box "+j);
                var pointer=node.gameObject.AddComponent<SillPointer>();pointer.Display=this;pointer.Id=j;
            }
            Font font=null;
            if(MASLoader.fonts.TryGetValue("Liberation Sans",out var list)&&list.Count>0)font=list[0];
            Shader shader=Shader.Find("GUI/Text Shader");
            if(shader==null)MASLoader.shaders.TryGetValue("MOARdV/TextMonitor",out shader);
            canvas=new SSAGlCanvas(font??Resources.GetBuiltinResource<Font>("Arial.ttf"),shader);
        }

        public bool PageActive(bool active,int pageNumber)
        {
            revision=-1;
            if(!active){Cancel();foreach(var s in slots)s.Video.Dispose();}
            return true;
        }

        public bool RenderSill(RenderTexture screen,float aspect)
        {
            if(vessel==null||vessel.mainBody==null)return false;
            var previous=RenderTexture.active;
            try{
                var s=SSAAvionicsBootstrap.GetOrCreateVesselState(vessel);
                if(s==null)return false;
                if(s!=state){state=s;desk=Efb.Desk(sillSide);Cancel();revision=-1;}
                Efb.SillDisplays[sillSide]=this;
                if(canvas==null)Init();
                if(target==null||!target.IsCreated()){
                    if(target!=null){target.Release();Destroy(target);}
                    target=new RenderTexture(SillGlass.PixelsWide,SillGlass.PixelsHigh,0,RenderTextureFormat.ARGB32);
                    target.Create();revision=-1;
                }
                Compose(Time.realtimeSinceStartup);
                Graphics.Blit(target,screen);
                return true;
            }catch(Exception e){
                if(Time.realtimeSinceStartup>=errorAt){Debug.LogError("[SSA Sill] side "+sillSide+" "+e);errorAt=Time.realtimeSinceStartup+10;}
                return false;
            }finally{RenderTexture.active=previous;}
        }

        /// <summary>Every page has its own period. A change of layout redraws all of them at once, otherwise at most one
        /// window per call is drawn, the most overdue first.</summary>
        void Compose(float now)
        {
            bool all=revision!=desk.Revision;
            if(!all&&!desk.Powered)return;
            var layout=desk.Current;
            long begin=System.Diagnostics.Stopwatch.GetTimestamp();
            bool drawn=false;
            if(all){
                RenderTexture.active=target;GL.Clear(false,true,Color.black);
                for(int j=0;j<3;j++)if(!desk.Powered||layout.WindowOf(j)<0)slots[j].Rest();
                if(desk.Powered)for(int w=SillGlass.Windows-1;w>=0;w--){int j=layout.Shown(w);if(j>=0)Window(w,j,now);}
                revision=desk.Revision;shownEpoch=desk.Epoch;keysDirty=true;drawn=true;
            }else{
                int due=-1;float late=float.NegativeInfinity;
                for(int w=0;w<SillGlass.Windows;w++){
                    int j=layout.Shown(w);
                    if(j<0)continue;
                    float age=Efb.Dirty(Screen(j))?1:now-slots[j].Next;
                    if(age>=0&&age>late){late=age;due=w;}
                }
                if(due>=0){Window(due,layout.Shown(due),now);drawn=true;}
            }
            if(keysDirty&&desk.Powered){Keys();keysDirty=false;drawn=true;}
            if(!drawn)return;
            float ms=(float)((System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000.0/System.Diagnostics.Stopwatch.Frequency);
            elapsed+=ms;peak=Math.Max(peak,ms);draws++;
            if(reportAt==0)reportAt=now+30;
            if(now>=reportAt){
                Debug.Log($"[SSA Sill] side {sillSide} view {layout.View} main {layout.Panes[layout.Shown(0)].Page} redraws={draws} cpu={elapsed/draws:0.00} peak={peak:0.00}ms frame={Time.unscaledDeltaTime*1000:0.0}ms");
                reportAt=now+30;elapsed=draws=0;peak=0;
            }
        }

        // Pages are drawn into their own multisampled texture and copied into the glass as a block.
        RenderTexture Sheet(RectInt area)=>RenderTexture.GetTemporary(area.width,area.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,4);
        void Place(RenderTexture page,RectInt area)
        {
            var flat=RenderTexture.GetTemporary(area.width,area.height,0,RenderTextureFormat.ARGB32);
            Graphics.Blit(page,flat);
            Graphics.CopyTexture(flat,0,0,0,0,area.width,area.height,target,0,0,area.x,SillGlass.FromBottom?target.height-area.yMax:area.y);
            RenderTexture.ReleaseTemporary(flat);RenderTexture.ReleaseTemporary(page);
        }

        void Window(int w,int j,float now)
        {
            var slot=slots[j];var p=desk.Current.Panes[j];
            bool main=w==SillGlass.Main,menu=main&&desk.Panel!=SillDesk.Menu.None;
            bool showing=p.Blank==0;
            bool video=(p.Page==SillPage.Camera||p.Page==SillPage.Dock)&&showing&&!menu;
            bool fast=p.IsNav||p.IsMirror||p.Page==SillPage.Airport;
            float period=!showing||menu?.6f:fast?.075f:p.IsChart?.24f:.14f;
            float phase=(3*sillSide+j)/6f;
            slot.Next=(Mathf.Floor(now/period-phase)+1+phase)*period;
            if(slot.Pane!=p){slot.Pane=p;slot.Scan=0;if(pane==j)Cancel();}
            slot.Hits.Begin(0,0,now);Efb.BindHits(Screen(j),slot.Hits);
            if(!showing||menu||!p.IsChart)slot.Renderer.ReleaseChart();
            if(!video)slot.Video.Dispose();
            var area=SillGlass.Area(desk.Current.View,w,sillSide);
            var pixels=SillGlass.Pixels(area);
            var page=Sheet(pixels);
            float level=.4f+.12f*desk.Light;
            if(w==SillGlass.Sheet){
                canvas.Header=0;canvas.SetPageSize((int)area.width,(int)area.height);
                canvas.Begin(page,Color.black);
                try{
                    if(showing){Efb.Refresh(Screen(j));slot.Renderer.Sheet(canvas,Efb.Model(Screen(j)),p.Screen,new Rect(0,SillGlass.SheetBar,area.width,area.height-SillGlass.SheetBar));}
                    canvas.ResetClip();SillView.SheetHeader(canvas,desk,j,area.width);
                    if(level<1)canvas.Rect(0,0,area.width,area.height,new Color(0,0,0,1-level));
                }finally{canvas.End();}
            }else{
                canvas.Header=SillView.Bar;canvas.SetPageSize(1280,800);
                canvas.Begin(page,Color.black);
                try{
                    if(menu)SillView.Menu(canvas,desk);
                    else if(showing)Body(slot,j,p,now);
                    canvas.Header=0;canvas.SetPageSize(1280,800+SillView.Bar);canvas.ResetClip();
                    var v=state.Vessel;
                    string hint=v.Landed&&desk.Current.Id!=0?"TAXI":v.altitude>v.mainBody.atmosphereDepth&&desk.Current.Id!=3?"ORBIT":"";
                    SillView.Header(canvas,desk,j,w,state.Entry.Owner,hint);
                    if(!menu&&(p.IsSystem||p.IsMirror||p.IsNav||p.Page>=SillPage.Data||video))
                        level*=Mathf.Lerp(.45f,1,(p.Screen.Brightness-1)/4f)*(p.Screen.Night?.55f:1);
                    if(level<1)canvas.Rect(0,0,1280,800+SillView.Bar,new Color(0,0,0,1-level));
                }finally{canvas.End();}
            }
            Place(page,pixels);
            Efb.Drawn(Screen(j),0);
        }

        void Keys()
        {
            var bar=SillGlass.Bar(desk.Current.View,sillSide);var pixels=SillGlass.Pixels(bar);
            var page=Sheet(pixels);
            canvas.Header=0;canvas.SetPageSize((int)bar.width,(int)bar.height);
            canvas.Begin(page,Color.black);
            try{
                SillView.Keys(canvas,desk,key);
                float level=.4f+.12f*desk.Light;
                if(level<1)canvas.Rect(0,0,bar.width,bar.height,new Color(0,0,0,1-level));
            }finally{canvas.End();}
            Place(page,pixels);
        }

        void Body(Slot slot,int j,SillPane p,float now)
        {
            if(p.IsSystem){SSASystemDisplay.DrawView(canvas,state,p.System,ref slot.Scan);return;}
            if(p.IsNav||p.Page==SillPage.Nd){slot.Nd.Local=p.IsNav?p:null;slot.Nd.DrawSill(canvas,state);return;}
            if(p.Page==SillPage.Pfd){pfd.DrawSill(canvas,state);return;}
            if(p.Page==SillPage.Eicas){eicas.DrawSill(canvas,state);return;}
            if(p.Page==SillPage.Dock)
                slot.Video.Draw(canvas,state.Ovh.CameraPower?Efb.SillCameraModule(state.Ovh.CameraIndex):null,internalProp.part,new Rect(320,60,640,640));
            if(p.IsMirror){mission.SillPageIndex((int)p.Page-(int)SillPage.Orb);mission.DrawSill(canvas,state);return;}
            if(p.Page==SillPage.Data||p.Page==SillPage.Trend){SillView.Data(canvas,p,Efb.Values());return;}
            if(p.Page==SillPage.Profile){SillView.Profile(canvas,Efb.Profile(Screen(j)));return;}
            Efb.Refresh(Screen(j));
            var m=Efb.Model(Screen(j));
            if(p.Page==SillPage.Camera){
                if(m.Cameras.Count==0){slot.Video.Dispose();SillView.Missing(canvas,"CAMERA","NO MAS CAMERA AVAILABLE");return;}
                int k=Mathf.Clamp(p.Screen.CamIndex,0,m.Cameras.Count-1);
                slot.Video.Draw(canvas,Efb.SillCameraModule(k),internalProp.part,new Rect(0,0,1280,689));
                canvas.Rect(0,689,1280,800,new Color(.04f,.065f,.1f));
                canvas.Text(640,747,m.Cameras[k],34,Color.white,0,756);
                canvas.Text(104,747,"< PREV",32,Color.cyan,0);canvas.Text(1176,747,"NEXT >",32,Color.cyan,0);
                slot.Hits.Add(0,689,240,800,SSAEfbAction.CamPrev);slot.Hits.Add(1040,689,1280,800,SSAEfbAction.CamNext);
                return;
            }
            slot.Renderer.Draw(canvas,m,p.Screen,slot.Hits,now);
            if(p.Screen.ReturnTab==5&&!m.Maneuver.Available)canvas.Text(465,744,"MJ OFFLINE   /   PLANNER UNAVAILABLE",23,new Color(1,.7f,.18f),0);
        }

        // ============================================================================================ touch
        bool Allowed=>isActiveAndEnabled&&desk!=null&&desk.Powered&&state.Ovh.PoweredBus&&vessel==FlightGlobals.ActiveVessel;
        void Cancel()
        {
            if(pad&&pane>=0&&slots[pane].Pane!=null)slots[pane].Pane.Screen.PressedHit=-1;
            if(key>=0)keysDirty=true;
            press=key=window=pane=-1;pad=false;
        }
        /// <summary>Where the cursor meets the glass now, in tenths of a millimetre.</summary>
        bool Cursor(out Vector2 point)
        {
            point=Vector2.zero;
            if(InternalCamera.Instance==null)return false;
            var camera=InternalCamera.Instance.GetComponent<Camera>();
            if(camera==null)return false;
            var ray=camera.ScreenPointToRay(Input.mousePosition);
            float nearest=float.PositiveInfinity;
            for(int j=0;j<boxes.Length;j++){
                if(boxes[j]==null||!boxes[j].Raycast(ray,out var hit,nearest))continue;
                nearest=hit.distance;
                Vector3 q=boxes[j].transform.InverseTransformPoint(hit.point)-boxes[j].center;
                point=SillGlass.Point(sillSide,j,.5f+q.x/boxes[j].size.x,.5f+q.y/boxes[j].size.y);
            }
            return !float.IsPositiveInfinity(nearest);
        }
        int WindowAt(Vector2 p)
        {
            for(int w=0;w<SillGlass.Windows;w++)
                if(desk.Current.Shown(w)>=0&&SillGlass.Area(desk.Current.View,w,sillSide).Contains(p))return w;
            return -1;
        }
        /// <summary>Glass to page: 1280 x 800 below the header, the header itself has negative y.</summary>
        Vector2 Page(int w,Vector2 p)
        {
            var r=SillGlass.Area(desk.Current.View,w,sillSide);
            return new Vector2((p.x-r.x)*1280/r.width,(p.y-r.y)*(800+SillView.Bar)/r.height-SillView.Bar);
        }
        bool Valid(int id)=>press==id&&Allowed&&epoch==desk.Epoch&&stamp==desk.Revision;

        internal void Press(int id,float x,float y)
        {
            Cancel();
            if(!Allowed||revision!=desk.Revision||desk.Epoch!=shownEpoch)return;
            var at=SillGlass.Point(sillSide,id,x,y);
            key=SillGlass.KeyAt(desk.Current.View,sillSide,at);
            window=key>=0?-1:WindowAt(at);
            if(key<0&&window<0)return;
            press=id;stamp=desk.Revision;epoch=desk.Epoch;downTime=Time.realtimeSinceStartup;
            if(key>=0){keysDirty=true;return;}
            pane=desk.Current.Shown(window);start=window==SillGlass.Sheet?at:Page(window,at);
            var p=desk.Current.Panes[pane];
            if(window!=SillGlass.Main||desk.Panel!=SillDesk.Menu.None||start.y<0||
               p.Blank!=0||p.IsMirror||p.IsSystem||p.IsNav||p.Page>=SillPage.Data)return;
            pad=true;desk.Focus=pane;
            Efb.Down(Screen(pane),1-start.x/1280,1-start.y/800);
        }
        internal void Track(int id)
        {
            if(press!=id)return;
            if(!Valid(id)||!Cursor(out var at)){Cancel();return;}
            if(!pad)return;
            var q=Page(window,at);
            Efb.Drag(Screen(pane),1-q.x/1280,1-q.y/800);
        }
        internal void Release(int id)
        {
            bool ok=Valid(id)&Cursor(out var at);
            int k=key,w=window,j=pane;bool page=pad;
            if(!ok){Cancel();return;}
            if(page){
                var q=Page(w,at);pad=false;Cancel();
                if(q.y>=0&&q.y<=800&&q.x>=0&&q.x<=1280)Efb.SillUp(Screen(j),1-q.x/1280,1-q.y/800);
                else desk.Current.Panes[j].Screen.PressedHit=-1;
                return;
            }
            Cancel();
            if(k>=0){
                if(SillGlass.KeyAt(desk.Current.View,sillSide,at)==k)desk.Press(k,Time.realtimeSinceStartup-downTime>=.85f);
                return;
            }
            if(WindowAt(at)!=w)return;
            if(w==SillGlass.Upper||w==SillGlass.Lower){desk.Bring(w);return;}
            if(w==SillGlass.Sheet){
                if((start-at).sqrMagnitude>40*40)return;
                if(at.y-SillGlass.Area(desk.Current.View,w,sillSide).y<SillGlass.SheetBar)desk.PickChart(j);
                else if(desk.Focus!=j){desk.Focus=j;desk.Changed();}
                return;
            }
            Tap(j,Page(w,at));
        }
        /// <summary>A tap on the main window outside the pages that handle their own touches.</summary>
        void Tap(int j,Vector2 q)
        {
            if((start-q).sqrMagnitude>54*54)return;
            if(desk.Panel!=SillDesk.Menu.None){
                int hit=SillView.Hit(desk,q.x,q.y);
                if(hit!=SillView.Hit(desk,start.x,start.y))return;
                if(hit==-2)desk.Dismiss();else desk.Choose(hit);
                return;
            }
            desk.Focus=j;
            var p=desk.Current.Panes[j];
            if(q.y<0){if(q.x>=1050)desk.Setup();else desk.Browse();return;}
            if(p.Blank!=0){desk.Blank();return;}
            if(p.Page==SillPage.Data){desk.Cell(SillView.Cell(p.Cells,q.x,q.y));return;}
            if(p.IsSystem&&q.y>=730){
                int page=p.System.Page,choice=Mathf.Clamp((int)(q.x*6/1280)+1,1,6);
                if(choice<6||page>=3&&page!=4)desk.Mark();
                p.System.Select(choice);
                p.Page=SillPage.Fuel+p.System.Page;
                desk.Changed();return;
            }
            if(p.IsNav||p.Page==SillPage.Trend)desk.Setup();
        }
        /// <summary>The menu entry under the cursor is marked, which also shows what a stored layout contains.</summary>
        internal void Hover()
        {
            if(!Allowed||desk.Panel==SillDesk.Menu.None||revision!=desk.Revision||!Cursor(out var at)||WindowAt(at)!=SillGlass.Main)return;
            var q=Page(SillGlass.Main,at);
            int hit=SillView.Hit(desk,q.x,q.y);
            if(hit<0||hit==desk.Cursor)return;
            desk.Cursor=hit;slots[desk.Current.Shown(SillGlass.Main)].Next=0;
        }

        void OnDisable(){Cancel();foreach(var s in slots)s.Rest();revision=-1;}
        void OnDestroy()
        {
            if(state!=null&&Efb.SillDisplays[sillSide]==this)Efb.SillDisplays[sillSide]=null;
            foreach(var s in slots)s.Rest();
            canvas?.Dispose();
            if(target!=null){target.Release();Destroy(target);}
        }
    }
}
