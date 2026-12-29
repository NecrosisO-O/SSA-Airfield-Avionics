using System;
using UnityEngine;

namespace SSAAvionics
{
    // Uniform UT samples shared by all windows. A gap is one invalid observation,
    // never a line connecting the last pre-warp point to the first point after warp.
    internal sealed class SillHistory
    {
        internal const int Size=14,Capacity=240;
        internal static readonly string[] Names={"AOA","DYNAMIC PRESS","PEAK SKIN","BANK","WHEEL DEMAND","MONO FLOW",
            "ALTITUDE","VERT SPEED","SURFACE SPD","MASS","EC","MONO","PITCH INPUT","ROLL INPUT"};
        static readonly string[] U={"DEG","kPa","%","DEG","%","U/s","km","m/s","m/s","t","%","%","%","%"};
        static readonly string[] Alt={"RAD","Pa","RATIO","RAD","RATIO","U/min","m","ft/min","kt","kg","RATIO","RATIO","RATIO","RATIO"};
        static readonly double[] Factor={Math.PI/180,1000,.01,Math.PI/180,.01,60,1000,196.8504,1.943844,1000,.01,.01,.01,.01};
        internal static string Unit(int n,int unit)=>unit==0?U[n]:Alt[n];
        internal static double Convert(int n,int unit,double v)=>v*(unit==0?1:Factor[n]);
        internal static readonly double[] Limits={40,60,100,180,100,5,100,300,2500,200,100,100,100,100};
        internal static bool Signed(int n)=>n==0||n==3||n==7||n>=12;
        internal readonly double[] Values=new double[Size];
        internal readonly double[] Command={double.NaN,double.NaN,double.NaN,double.NaN};
        internal readonly double[,] Samples=new double[Capacity,Size];
        internal int Count,End;
        internal double Last=double.NaN;
        internal bool Gap;
        internal void Push(double ut,bool warp){
            if(warp||ut<Last||ut-Last>1.25){Count=End=0;Gap=true;}
            Last=ut;if(warp)return;
            for(int j=0;j<Size;j++)Samples[End,j]=Values[j];
            End=(End+1)%Capacity;Count=Math.Min(Capacity,Count+1);
            if(Count==Capacity)Gap=false;
        }
        internal double Get(int age,int n)=>age>=Count?double.NaN:Samples[(End+Capacity-1-age)%Capacity,n];
    }

    internal static class SillView
    {
        internal const int Bar=60;
        static readonly Color Bg=new Color(.026f,.045f,.070f),Plate=new Color(.063f,.093f,.136f),
            Edge=new Color(.17f,.245f,.305f),Muted=new Color(.57f,.66f,.75f),White=new Color(.91f,.945f,.97f),
            Cyan=new Color(.08f,.865f,.947f),Green=new Color(.26f,.94f,.66f),Amber=new Color(1,.73f,.19f);
        static readonly Color Lit=new Color(.045f,.215f,.275f),Held=new Color(.13f,.20f,.27f);
        /// <summary>The keys along the glass, in tenths of a millimetre from the corner of their bar.</summary>
        internal static void Keys(SSAGlCanvas c,SillDesk d,int pressed)
        {
            int split=d.Current.View;var bar=SillGlass.Bar(split,d.Side);
            c.Rect(0,0,bar.width,bar.height,Color.black);
            Rect lastDim=default,firstBright=default;
            for(int k=0;k<SillGlass.Keys;k++){
                var r=SillGlass.Key(split,d.Side,k);
                if(r.width<=0)continue;
                r.x-=bar.x;r.y-=bar.y;
                bool layout=k>=SillGlass.Layouts&&k<SillGlass.Splits,division=k>=SillGlass.Splits&&k<SillGlass.Dim;
                bool on=k==SillGlass.MenuKey?d.Panel!=SillDesk.Menu.None:layout?d.Current.Id>=0&&d.Bindings[k-SillGlass.Layouts]==d.Current.Id:
                    division&&split==k-SillGlass.Splits;
                c.RoundRect(r.x+2,r.y+2,r.xMax-2,r.yMax-2,14,pressed==k?Held:on?Lit:Plate);
                c.Box(r.x+2,r.y+2,r.xMax-2,r.yMax-2,on?Cyan:Edge,14,4);
                var ink=on?Cyan:White;
                if(division)Pictogram(c,r.center,k-SillGlass.Splits,d.Side,ink);
                else if(k>=SillGlass.Dim){
                    c.Line(r.center.x-22,r.center.y,r.center.x+22,r.center.y,ink,7);
                    if(k==SillGlass.Bright){c.Line(r.center.x,r.center.y-22,r.center.x,r.center.y+22,ink,7);firstBright=r;}else lastDim=r;
                }
                else c.Text(r.center.x,r.center.y,layout?d.Label(k-SillGlass.Layouts):on?"CLOSE":"MENU",layout||split!=SillGlass.Chart?50:44,ink,0,r.width-24);
            }
            if(firstBright.width<=0)return;
            float mid=(lastDim.xMax+firstBright.x)/2,y=lastDim.center.y;
            c.Text(mid,y-26,"BRT",34,Muted,0);
            for(int j=0;j<5;j++)c.Rect(mid-52+22*j,y+14-3*j,mid-38+22*j,y+34,j<d.Light?Cyan:Edge);
        }
        // Small pictures of the glass itself: main page with two small ones, chart beside a page, one page.
        static void Pictogram(SSAGlCanvas c,Vector2 at,int split,int side,Color ink)
        {
            const float w=140,h=88;
            void Pane(float a,float top,float b,float low){
                if(side==1){float t=1-b;b=1-a;a=t;}
                c.Box(at.x-w/2+a*w,at.y-h/2+top*h,at.x-w/2+b*w,at.y-h/2+low*h,ink,0,5);
            }
            if(split==SillGlass.Three){Pane(0,0,.29f,.45f);Pane(0,.55f,.29f,1);Pane(.38f,0,1,1);}
            else if(split==SillGlass.Chart){Pane(0,0,.56f,1);Pane(.65f,0,1,1);}
            else Pane(0,0,1,1);
        }
        /// <summary>Header of the upright chart, in tenths of a millimetre.</summary>
        internal static void SheetHeader(SSAGlCanvas c,SillDesk d,int pane,float wide)
        {
            const float h=SillGlass.SheetBar;
            var v=d.Current.Panes[pane].Screen.Charts;bool focus=d.Focus==pane;
            c.Rect(0,0,wide,h,Bg);
            c.Rect(0,0,196,h,focus?Cyan:Plate);c.Text(98,h/2,"CHART",42,focus?Bg:Muted,0);
            c.Text(224,h/2,v.Sheet!=null?v.Sheet.Number+"   "+v.Sheet.Title:"LOCAL",42,White,-1,wide-224-216);
            c.Rect(wide-196,0,wide,h,Plate);c.Text(wide-98,h/2,"LIST  +",38,Cyan,0);
        }
        internal static void Header(SSAGlCanvas c,SillDesk d,int pane,int window,string owner,string hint)
        {
            var p=d.Current.Panes[pane];bool focus=d.Focus==pane;
            string title=p.IsSystem?SSASystemView.Pages[p.System.Page]:SillDesk.Titles[(int)p.Page];
            c.Rect(0,0,1280,Bar,Bg);
            if(window!=SillGlass.Main){
                // A small window is read from the same seat at half the scale: number, title, nothing to press.
                c.Rect(0,0,104,Bar,Plate);c.Text(52,31,window==SillGlass.Upper?"2":"3",46,White,0);
                c.Text(136,31,title,46,White,-1,860);
                c.Text(1252,31,p.Link?"LINK":p.IsMirror?"MIRROR":"",34,p.Link?Green:Muted,1);
                c.Line(0,Bar-1,1280,Bar-1,Edge,3);
                return;
            }
            c.Rect(0,0,132,Bar,focus?Cyan:Plate);
            c.Text(66,30,"MAIN",31,focus?Bg:Muted,0);
            c.Text(159,30,title,29,White,-1,307);
            c.Text(487,30,p.IsMirror?"MIRROR":p.Link?"LINK":"LOCAL",22,p.Link?Green:Muted);
            bool flight=p.Screen.App==SSAEfbApp.Autopilot||p.Screen.ReturnTab==5;
            string note=flight?owner:p.IsChart&&!p.Screen.Charts.Catalog&&p.Screen.Charts.ILS?d.Active+"   "+p.Screen.Charts.Ident:d.Advice&&!string.IsNullOrEmpty(hint)?"SUG  "+hint:d.Active;
            c.Text(835,30,note,24,White,0,398);
            c.Rect(1050,0,1280,Bar,Plate);c.Text(1165,30,d.Panel!=SillDesk.Menu.None?"CLOSE":"VIEW  +",25,Cyan,0);
            c.Line(0,Bar-1,1280,Bar-1,focus?Cyan:Edge,2);
        }
        static Rect Button(SillDesk d,int index)
        {
            int n=d.Options.Count;
            bool titles=d.Panel==SillDesk.Menu.Charts;
            int cols=titles?3:n>16?8:n>6?4:2;
            float h=titles?88:n>16?102:n>12?126:143;
            float w=1196f/cols;
            return new Rect(42+(index%cols)*w,170+(index/cols)*h,w-12,h-12);
        }
        internal static int Hit(SillDesk d,float x,float y)
        {
            if(y<0||y<116&&x>=1040)return -2;
            for(int i=0;i<d.Options.Count;i++)if(Button(d,i).Contains(new Vector2(x,y)))return i;
            return -1;
        }
        internal static void Menu(SSAGlCanvas c,SillDesk d)
        {
            c.Rect(0,0,1280,800,Bg);
            c.Text(45,53,(d.Side==0?"CAPT":"F/O")+"    /    "+d.Place(d.Focus)+"    /    MENU",26,Cyan);
            c.Text(45,112,d.Title,42,White,-1,968);
            c.RoundRect(1048,29,1226,112,12,Plate);c.Text(1137,70,"BACK",27,Cyan,0);
            for(int j=0;j<d.Options.Count;j++){
                var r=Button(d,j);bool sel=j==d.Cursor;
                c.RoundRect(r.x,r.y,r.xMax,r.yMax,12,sel?new Color(.06f,.215f,.275f):Plate);
                c.Box(r.x,r.y,r.xMax,r.yMax,sel?Cyan:Edge,12,sel?3:1);
                string text=d.Options[j];
                c.Text(r.center.x,r.center.y,text,text.Length==1?38:30,text=="DELETE"?Amber:sel?Cyan:White,0,r.width-24);
            }
            c.Line(42,707,1226,707,Edge,2);
            c.Text(44,748,d.Subtitle,27,Muted,-1,1176);
        }
        internal static void Missing(SSAGlCanvas c,string title,string message)
        {
            c.Text(640,353,title,42,Amber,0);c.Text(640,425,message,29,Muted,0,1140);
        }
        static int Cols(int n)=>n==1?1:n==6?3:2;
        internal static int Cell(int n,float x,float y){
            int cols=Cols(n);
            return Mathf.Clamp((int)(y*n/cols/800),0,n/cols-1)*cols+Mathf.Clamp((int)(x*cols/1280),0,cols-1);
        }
        static bool Ok(double x)=>!double.IsInfinity(x)&&!double.IsNaN(x);
        static string Num(double n)=>Ok(n)?n.ToString(Math.Abs(n)<1?"0.000":Math.Abs(n)<100?"0.0":"0"):"--";
        static float Ratio(int id,double n){
            float k=(float)(n/SillHistory.Limits[id]);
            return Mathf.Clamp01(SillHistory.Signed(id)?.5f+.5f*k:k);
        }
        static void Plot(SSAGlCanvas c,Rect r,SillHistory h,int id)
        {
            for(int k=0;k<=4;k++)c.Line(r.x,r.y+k*r.height/4,r.xMax,r.y+k*r.height/4,Edge,1);
            Vector2 prev=Vector2.zero;bool visible=false;
            for(int j=0;j<=SillHistory.Capacity;j++){
                float t=(float)j/SillHistory.Capacity;
                double v=h.Get(Mathf.RoundToInt((1-(float)j/SillHistory.Capacity)*(SillHistory.Capacity-1)),id);
                if(!Ok(v)){visible=false;continue;}
                var next=new Vector2(r.x+t*r.width,r.yMax-r.height*Ratio(id,v));
                if(visible)c.Line(prev,next,Cyan,4);
                prev=next;visible=true;
            }
            if(h.Count<SillHistory.Capacity)c.Text(r.x+9,r.y+18,h.Gap?"GAP   /   UT":"NEW RECORD",19,Muted);
        }
        internal static void Data(SSAGlCanvas c,SillPane p,SillHistory h)
        {
            bool wide=p.Page==SillPage.Trend;
            int n=wide?1:p.Cells,cols=Cols(n);
            float w=1280f/cols,yh=800f*cols/n;
            for(int j=0;j<n;j++){
                int id=p.Sources[j],unit=p.Units[j],style=wide?3:p.Styles[j];
                double v=h.Values[id];float x=j%cols*w,y=j/cols*yh;
                Color color=id==2&&v>85?Amber:Green;
                c.RoundRect(x+9,y+9,x+w-9,y+yh-9,16,Plate);
                c.Text(x+31,y+47,SillHistory.Names[id],27,Cyan,-1,w-159);
                c.Text(x+w-31,y+47,SillHistory.Unit(id,unit),24,Muted,1,117);
                float mid=x+w/2;
                int size=n==1?112:n<=2?94:70;
                if(style==2){
                    float radius=Mathf.Min(w*.39f,yh*.44f);
                    var origin=new Vector2(mid,y+yh*.68f);
                    c.Arc(origin,radius,180,360,Edge,14,68);
                    if(Ok(v))c.Arc(origin,radius,180,180+180*Ratio(id,v),color,14,68);
                }
                c.Text(mid,y+yh*(style==3?.32f:style==2?.59f:.46f),Num(SillHistory.Convert(id,unit,v)),
                    style==3?size*2/3:size,Ok(v)?White:Muted,0,w-74);
                if(style==1){
                    float left=x+42,right=x+w-42,top=y+yh*.66f;
                    c.Rect(left,top,right,top+19,Edge);
                    if(Ok(v))c.Rect(left,top,Mathf.Lerp(left,right,Ratio(id,v)),top+19,color);
                }
                if(style==3)Plot(c,new Rect(x+29,y+yh*.47f,w-58,yh*.34f),h,id);
                string bottom=wide?"UT   /   LAST 60 s":
                    id<4&&Ok(h.Command[id])?"CMD   "+Num(SillHistory.Convert(id,unit,h.Command[id])):style==3?"UT    60 s":"EDIT   +";
                c.Text(mid,y+yh-40,bottom,22,Muted,0);
            }
        }
        internal static void Profile(SSAGlCanvas c,SSADeorbitModel m)
        {
            if(m==null||m.Count<2){Missing(c,"DEORBIT   /   PROFILE",m?.Message??"NO PREDICTION");return;}
            c.Text(36,58,"ALTITUDE    km",32,Cyan);
            c.Text(1240,58,"HEAT FLUX    kW/m2",30,Amber,1);
            for(int k=0;k<=4;k++){
                float y=137+k*124;c.Line(112,y,1150,y,Edge,2);
                c.Text(96,y,(80-20*k).ToString(),23,Muted,1);
                c.Text(1170,y,Num(m.PeakFlux*(4-k)/4),21,Muted);
            }
            for(int j=0;j<=256;j++){
                float t=j/256f*(m.Count-1);
                int k=Math.Min((int)t,m.Count-2);
                float x=112+1038*j/256f;
                float At(float[] series,float scale)=>633-496*Mathf.Clamp01(Mathf.Lerp(series[k],series[k+1],t-k)/scale);
                if(j>0){
                    float prior=t-(m.Count-1)/256f;
                    int a=Mathf.Clamp((int)prior,0,m.Count-2);
                    void Segment(float[] s,float max,Color color)=>c.Line(x-1038/256f,633-496*Mathf.Clamp01(Mathf.Lerp(s[a],s[a+1],prior-a)/max),x,At(s,max),color,4);
                    Segment(m.Heights,80,Cyan);Segment(m.Fluxes,Mathf.Max(1,(float)m.PeakFlux),Amber);
                }
            }
            c.Text(40,730,m.Runway+"    /    ENTRY",29,White);
            c.Text(1230,730,"RECOVERY   "+Num(m.Alt)+" km     /     FIELD   "+Num(m.ToField)+" km",29,Green,1);
        }
    }
}
