using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;

namespace SSAAvionics
{
    // Chart coordinates are in PDF points measured from the top left.
    // All other PNGs are deliberately view-only, without a fabricated position.
    internal sealed class SSAChartView
    {
        internal const float W=841.89f,H=595.276f;
        /// <summary>Where the sheet is shown on the page.</summary>
        internal Rect Frame=new Rect(12,74,1256,644);
        float CX=>Frame.center.x;
        float CY=>Frame.center.y;
        float Width=>Frame.width;
        float Height=>Frame.height;
        internal static string Folder;
        internal const double ThresholdOffsetKm=.50055;
        // The artwork uses local metres on the three airport sheets. Regional plans
        // use equirectangular km, with independent scales on each printed axis.
        internal sealed class Plate
        {
            internal readonly string Stem, Number, Title;
            internal readonly bool Landscape, Airport;
            internal readonly Rect Bounds;
            internal readonly string[] Labels;
            internal readonly Rect[] Windows;
            internal readonly Vector2 Origin, PerUnit;

            internal Plate(string stem,string title,bool landscape,Rect bounds,Vector2 origin,Vector2 unitsToPoints,
                string sections,Rect detail,Rect data,Rect notes)
            {
                Stem=stem;Number=stem.Split('_')[1];Title=title;Landscape=landscape;
                Airport=Number.StartsWith("10-9",StringComparison.Ordinal);
                Bounds=bounds;Origin=origin;PerUnit=unitsToPoints;
                Labels=("FULL|WIDTH|PLAN|"+sections).Split('|');
                Windows=new[]{bounds,detail,data,notes};
            }
            internal Vector2 Point(SSAGroundMap g)
            {
                if(Airport)return Origin+P(g.Position.x*PerUnit.x,-g.Position.y*PerUnit.y);
                const double lat=.03597004694357022, lon=-74.5133345210507;
                double e=(g.Lon-lon)*Math.PI/180*600*Math.Cos(lat*Math.PI/180), n=(g.Lat-lat)*Math.PI/180*600;
                return Origin+P((float)e*PerUnit.x,-(float)n*PerUnit.y);
            }
            internal float Angle(SSAGroundMap g)
            {
                if(Airport)return g.Heading;
                var dir=SSAGroundMap.Dir(g.HeadingTrue);
                return Mathf.Atan2(dir.x*PerUnit.x,dir.y*PerUnit.y)*Mathf.Rad2Deg;
            }
        }
        const float Mm=72/25.4f;
        static Plate Region(string stem,string title,Rect bounds,float west,float east,float south,float north,
                            string sections,Rect detail,Rect data,Rect notes,bool landscape=false)
        {
            var scale=P(bounds.width/(east-west),bounds.height/(north-south));
            var origin=P(bounds.x-west*scale.x,bounds.y+north*scale.y);
            return new Plate(stem,title,landscape,bounds,origin,scale,sections,detail,data,notes);
        }
        static Plate Precision(string runway,float west) =>
            Region("KSAA_11-"+(runway=="09L"?"1":"2")+"_ILS_"+runway,"ILS   "+runway,
                new Rect(24,130,H-48,321.3f),west,west+115.8f,-34,34,"PROFILE|MINIMA|MISSED",
                new Rect(22,455,H-44,172),new Rect(20,627,H-40,192),new Rect(20,28,H-40,98));
        // Keep the original three file keys for saved favorites and recent pages.
        internal static readonly Plate[] Plates={
            new Plate("KSAA_10-9","AIRPORT",true,new Rect(24,75,W-48,303),P(W/2,204),Vector2.one*(Mm/28),
                "APRON|DATA|HEADER",new Rect(W-302,385,278,175),new Rect(22,385,514,175),new Rect(20,0,W-40,88)),
            Precision("09L",-65.9f),Precision("27R",-26.9f),
            new Plate("KSAA_10-9A_Lighting","LIGHTING",true,new Rect(24,49,W-48,319),P(W/2,186),Vector2.one*(Mm/28),
                "27R ALS|SYSTEMS|LEGEND",new Rect(610,111,207,151),new Rect(24,376,W-302,184),new Rect(W-270,376,246,184)),
            new Plate("KSAA_10-9B_Apron_OPF","APRON   /   OPF",true,new Rect(24,50,544,510),
                P(24+544*.51f,305)+P(2445,-520)*(Mm/2.2f),Vector2.one*(Mm/2.2f),
                "STANDS|OPF|DATA",new Rect(284,113,281,382),new Rect(68,182,259,246),new Rect(576,50,W-600,510)),
            // The 09L arrival enters from the west. Its departure leaves to the east.
            Region("KSAA_10-2_STAR","STAR   /   ARRIVALS",new Rect(22,79,H-44,470),-86,86,-34,34,
                "09L|27R|ROUTES",new Rect(22,238,280,307),new Rect(293,121,281,389),new Rect(22,557,H-44,251)),
            Region("KSAA_10-3_SID","SID   /   DEPARTURES",new Rect(22,79,H-44,470),-72,68,-34,34,
                "09L|27R|CLIMB",new Rect(281,222,290,184),new Rect(24,222,310,184),new Rect(22,557,H-44,251)),
            Region("KSAA_10-4_HAC_TAEM","HAC   /   TAEM",new Rect(22,79,H-44,340),-46,46,-24,24,
                "HAC|ENERGY|NOTES",new Rect(97,128,400,242),new Rect(22,427,H-44,232),new Rect(22,665,H-44,143)),
            Region("KSAA_11-3_Steep_Approach","STEEP   15° / 20°",new Rect(22,89,H-44,195),-20,20,-8,8,
                "PROFILE|GATES|BRIEF",new Rect(22,292,H-44,292),new Rect(22,592,H-44,216),new Rect(22,0,H-44,86)),
            Region("KSAA_19-1_VAC","VISUAL   /   VAC",new Rect(24,50,566,510),-22,34,-22,16,
                "CIRCUIT|KSC|DATA",new Rect(80,138,345,257),new Rect(177,223,144,99),new Rect(598,50,W-622,510),true)
        };
        internal Plate Sheet => Index>=0 && Index<Plates.Length ? Plates[Index] : null;
        internal bool Energy => Sheet?.Number=="10-4";
        internal bool Steep => Sheet?.Number=="11-3";
        internal static readonly string[] LocalLabels={"FULL","WIDTH"};
        internal readonly List<string> Files=new List<string>();
        internal string Favorites="",Recent="";
        internal int Page,Index,Section,Filter;
        internal bool Catalog=true,Live=true;
        internal bool? Dark;
        internal float Scale;
        internal Vector2 Pan,DragBase;
        internal float SheetWidth,SheetHeight;
        internal bool ILS => Index==1 || Index==2;
        internal string Ident => Index==1?"SS09L":Index==2?"SS27R":"";
        internal bool Fav(int i) => (";"+Favorites+";").Contains(";"+Files[i]+";");
        internal void Discover()
        {
            if(Files.Count!=0)return;
            foreach(var plate in Plates)Files.Add(plate.Stem);
            try
            {
                if(!Directory.Exists(Folder))return;
                var extra=new List<string>();
                foreach(var f in Directory.GetFiles(Folder,"*.png"))
                {
                    string n=Path.GetFileNameWithoutExtension(f);
                    if(n.EndsWith("_Night",StringComparison.OrdinalIgnoreCase) || Files.Contains(n) ||
                        n.IndexOfAny(new[]{',',';','|','=','{','}'})>=0 || n.Length>80)continue;
                    extra.Add(n);
                }
                extra.Sort(StringComparer.OrdinalIgnoreCase);Files.AddRange(extra);
            }
            catch(Exception ex){Debug.LogWarning("[SSA] EFB charts: "+ex.Message);}
        }
        internal List<int> Visible(string preferred)
        {
            var list=new List<int>();
            if(Filter==2)
            {
                foreach(var f in Recent.Split(';')){int j=Files.IndexOf(f);if(j>=0&&!list.Contains(j))list.Add(j);}
                return list;
            }
            for(int i=0;i<Files.Count;i++)if(Filter==0 || Fav(i))list.Add(i);
            int sel=preferred=="SS09L"?1:preferred=="SS27R"?2:-1;
            if(Filter==0 && list.Remove(sel))
            {
                int other=sel==1?2:1;
                list.Remove(other);
                list.Insert(0,other);
                list.Insert(0,sel);
            }
            return list;
        }
        static string Updated(string source,string item,bool keep,int limit)
        {
            var names=new List<string>();
            if(keep)names.Add(item);
            foreach(string n in source.Split(';'))if(n.Length>0 && n!=item && names.Count<limit)names.Add(n);
            return string.Join(";",names.ToArray());
        }
        internal void Open(int id)
        {
            Discover();
            if(id<0 || id>=Files.Count)return;
            Index=id;Catalog=false;Scale=0;Section=0;Pan=Vector2.zero;
            Recent=Updated(Recent,Files[id],true,10);
        }
        internal void Press(int id)
        {
            if(id>=100){Open(id-100);return;}
            switch(id)
            {
                case 1: Catalog=true;break;
                case 2: Dark=!(Dark??false);break;
                case 3: Live=!Live;break;
                case 4: case 5:
                    float z=Mathf.Clamp(Scale*(id==4?.7142857f:1.4f),Fit,Mathf.Max(9,Fit));
                    Pan*=z/Mathf.Max(.001f,Scale);Scale=z;Section=-1;break;
                case 6: case 7: case 8: case 9: case 10: case 11: Section=id-6;Scale=0;break;
                case 12:case 13:case 14: Filter=id-12;Page=0;break;
                case 15:case 16: Page=Math.Max(0,Page+(id==15?-1:1));break;
                case 17:Favorites=Updated(Favorites,Files[Index],!Fav(Index),32);break;
            }
        }
        float Fit => Mathf.Min(Width/SheetWidth,Height/SheetHeight);
        internal void Layout(float aspect)
        {
            var plate=Sheet;
            SheetWidth=plate==null?600*aspect:plate.Landscape?W:H;
            SheetHeight=plate==null?600:plate.Landscape?H:W;
            if(Scale<=0)
            {
                var r=new Rect(0,0,SheetWidth,SheetHeight);
                if(Section==1)r.height=0;
                else if(plate!=null && Section>=2)r=plate.Windows[Section-2];
                Scale=Mathf.Min(Width/r.width,Height/Mathf.Max(.1f,r.height));
                Pan=(P(SheetWidth,SheetHeight)*.5f-r.center)*Scale;
            }
            float dx=Mathf.Max(0,(SheetWidth*Scale-Width)/2),dy=Mathf.Max(0,(SheetHeight*Scale-Height)/2);
            Pan=P(Mathf.Clamp(Pan.x,-dx,dx),Mathf.Clamp(Pan.y,-dy,dy));
        }
        internal Vector2 At(float x,float y) => P(CX,CY)+Pan+Scale*P(x-SheetWidth/2,y-SheetHeight/2);
        internal Vector2 PlanPoint(SSAGroundMap g)=>Sheet.Point(g);
        internal bool OnPlan(SSAGroundMap g) => g.Kerbin && Sheet!=null &&
            (!Sheet.Airport || g.Local) && Sheet.Bounds.Contains(PlanPoint(g));

        // Profile abscissae use three distinct references: a GS station, a
        // threshold, or remaining FMC track distance in kilometres.
        internal bool ProfilePoint(SSAGroundMap g,out Vector2 p)
        {
            p=Vector2.zero;
            if(!g.Kerbin || g.Ground || !(g.Altitude>=0))return false;
            if(Energy)
            {
                double km=g.ThresholdTrackKm;
                if(!(km>=0 && km<=110 && g.Altitude<=28000))return false;
                p=P(62+(float)((110-km)/110)*(H-98),631-g.Altitude*180/28000);
                return true;
            }
            if(!Track(g,out double d,out double cross) || Math.Abs(cross)>1.2)return false;
            if(Steep)
            {
                if(d< -1.5 || d>12.5 || g.Altitude>4200)return false;
                p=P(62+(float)((12.5-d)/14)*(H-96),557-g.Altitude*242/4200);
            }
            else
            {
                if(d< -10 || d>32 || g.Altitude>2000)return false;
                p=P(58+(float)((32-d)/42)*(H-92),608-g.Altitude*132/2000);
            }
            return true;
        }
        internal bool Track(SSAGroundMap g,out double d,out double cross)
        {
            d=cross=double.NaN;
            string id=Steep?g.Preferred:Ident;
            if(!SSAField.Known(id))return false;
            SSAGlidePath.For(id,3,600000).Project(g.Lat,g.Lon,g.Altitude,out d,out _,out _,out cross);
            d=d/1000-(Steep?ThresholdOffsetKm:0);
            cross/=1000;
            return !double.IsNaN(d) && !double.IsNaN(cross);
        }
    }

    internal sealed partial class SSAEfbRenderer
    {
        sealed class ChartTexture
        {
            internal int Readers;
            internal Texture2D Image;
        }
        static readonly Dictionary<string,ChartTexture> openCharts=new Dictionary<string,ChartTexture>();
        string cacheKey;
        Texture2D chartImage;
        string chartFile;
        bool nightMissing;
        internal void ReleaseChart()
        {
            if(cacheKey!=null&&openCharts.TryGetValue(cacheKey,out var chart)&&--chart.Readers==0){
                SSAGlCanvas.Destroy(chart.Image);
                openCharts.Remove(cacheKey);
            }
            cacheKey=null;chartImage=null;chartFile=null;
        }
        void LoadChart(SSAChartView v)
        {
            string stem=Path.Combine(SSAChartView.Folder,v.Files[v.Index]);
            string file=stem+(v.Dark==true?"_Night":"")+".png";
            if(chartFile==file)return;
            ReleaseChart();chartFile=file;
            nightMissing=v.Dark==true && !File.Exists(file);
            if(nightMissing)file=stem+".png";
            if(openCharts.TryGetValue(file,out var shared)){
                cacheKey=file;chartImage=shared.Image;shared.Readers++;return;
            }
            try
            {
                var info=new FileInfo(file);
                if(!info.Exists || info.Length>48000000)return;
                byte[] data=File.ReadAllBytes(file);
                int Size(int i)=>data[i]<<24|data[i+1]<<16|data[i+2]<<8|data[i+3];
                if(data.Length<32 || Size(0)!=unchecked((int)0x89504e47) || Size(16)<1 || Size(20)<1 ||
                    Size(16)>4096 || Size(20)>4096)return;
                chartImage=new Texture2D(2,2,TextureFormat.RGB24,true);
                if(!ImageConversion.LoadImage(chartImage,data,true))throw new IOException("image decode");
                chartImage.wrapMode=TextureWrapMode.Clamp;chartImage.filterMode=FilterMode.Trilinear;
                cacheKey=file;openCharts.Add(file,new ChartTexture{Readers=1,Image=chartImage});
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[SSA] Chart unavailable: "+ex.Message);
                if(chartImage!=null)SSAGlCanvas.Destroy(chartImage);
                chartImage=null;
            }
        }
        void ChartPage(SSAGlCanvas c,SSAEfbModel m)
        {
            var v=_s.Charts;var g=m.Ground;
            v.Discover(); if(!v.Dark.HasValue)v.Dark=_s.Night;
            void Key(float x,float y,float w,string label,int id,bool lit=false,bool en=true) =>
                Button(c,x,y,x+w,y+52,label,SSAEfbAction.Chart,id,22,lit?Cyan:Txt,lit?Cyan:Ln,en);
            BarButton(c,10,"‹ HOME",SSAEfbAction.Home,0,137);
            if(v.Catalog)
            {
                ReleaseChart();
                BarButton(c,160,"AMM",SSAEfbAction.Amm,0,128);
                c.Text(640,33,"FLIGHT CHARTS",30,Txt,0);
                Key(1087,6,176,v.Dark==true?"NIGHT":"DAY",2);
                Key(27,88,172,"ALL",12,v.Filter==0);
                Key(212,88,231,"FAVORITES",13,v.Filter==1);
                Key(456,88,195,"RECENT",14,v.Filter==2);
                string preferred=SSAField.Known(g.Preferred)?g.Preferred:null;
                c.Text(1244,115,preferred==null?"KSAA    /    C-3":"ARRIVAL    "+preferred,24,Cyan,1);
                var rows=v.Visible(preferred);
                const int pageSize=10;
                int pages=Math.Max(1,(rows.Count+pageSize-1)/pageSize);
                v.Page=Mathf.Clamp(v.Page,0,pages-1);
                for(int k=0;k<pageSize && pageSize*v.Page+k<rows.Count;k++)
                {
                    int j=rows[pageSize*v.Page+k];
                    var plate=j<SSAChartView.Plates.Length?SSAChartView.Plates[j]:null;
                    float x=28+(k/5)*619,y=173+(k%5)*106;
                    bool rec=j==1&&preferred=="SS09L" || j==2&&preferred=="SS27R";
                    int hit=_hits.Add(x,y,x+605,y+89,SSAEfbAction.Chart,100+j);
                    Card(c,x,y,x+605,y+89,Pressed(hit)?Prs:Panel,rec?Cyan:Ln);
                    c.Text(x+18,y+45,plate?.Number??"LOCAL",25,plate!=null?Cyan:Dim,-1,104);
                    c.Text(x+133,y+45,plate?.Title??v.Files[j],24,Txt,-1,319);
                    bool fav=v.Fav(j);
                    c.Text(x+548,y+(fav?29:45),rec?"ARRIVAL":plate!=null?"GEO":"VIEW",19,rec?Cyan:Dim,1,92);
                    if(fav)c.Text(x+548,y+60,"FAV",18,Amb,1);
                    c.Text(x+578,y+43,"›",32,rec?Cyan:Dim,0);
                }
                if(rows.Count==0)c.Text(640,391,"NO CHARTS IN THIS LIST",28,Dim,0);
                Key(28,724,184,"‹ PREV",15,false,v.Page>0);
                Key(1068,724,184,"NEXT ›",16,false,v.Page+1<pages);
                c.Text(640,751,$"{rows.Count} CHARTS    /    PAGE {v.Page+1} OF {pages}",22,Dim,0);
                return;
            }
            Key(158,6,107,"LIST",1);
            Key(275,6,111,v.Fav(v.Index)?"FAV ON":"FAV",17,v.Fav(v.Index));
            Key(396,6,126,v.Dark==true?"NIGHT":"DAY",2);
            bool geo=v.Sheet!=null;
            Key(532,6,111,"LIVE",3,geo && v.Live,geo);
            LoadChart(v);
            string head=geo?"KSAA  "+v.Sheet.Number:"LOCAL";
            c.Text(662,32,head,22,Txt);
            if(chartImage!=null)
            {
                v.Layout(chartImage.width/(float)chartImage.height);
                Vector2 o=v.At(0,0);
                c.Clip(12,74,1268,718);
                Graphics.DrawTexture(new Rect(o.x,o.y,v.SheetWidth*v.Scale,v.SheetHeight*v.Scale),chartImage);
                if(v.Live && geo && g.Kerbin)DrawPosition(c,v,g);
                if(_k<.96f && v.Dark!=true)c.Rect(12,74,1268,718,new Color(0,0,0,1-_k));
                c.ResetClip();
                if(nightMissing)c.Text(1256,32,"DAY ONLY",21,Amb,1);
                else if(!geo || !v.Live)c.Text(1256,32,"VIEW ONLY",21,Dim,1);
                else if(!g.Kerbin)c.Text(1256,32,"OFF CHART",21,Dim,1);
                else if(v.ILS && v.Track(g,out double d,out double cross))
                {
                    double Range(double to) => Math.Sqrt((d-to)*(d-to)+cross*cross);
                    string notice=Math.Abs(cross)>1.2?"OFF AXIS":$"GS {d:0.0} km";
                    c.Text(1260,18,notice+"   /   "+g.Altitude.ToString("0")+" m",19,Cyan,1,414);
                    c.Text(1260,46,$"KM   IAF {Range(25):0.0}   FAF {Range(10):0.0}   THR {Range(SSAChartView.ThresholdOffsetKm):0.0}",18,Dim,1,414);
                }
                else if(v.Energy || v.Steep)
                {
                    string status=v.OnPlan(g)?"ON PLAN":"OFF PLAN";
                    if(v.Energy)
                    {
                        if(g.ThresholdTrackKm>=0)status=$"{g.Preferred}   FMC   DTG {g.ThresholdTrackKm:0.0} km";
                        else status+="   /   NO FMC DTG";
                    }
                    else if(v.Track(g,out double km,out double offset))
                        status=g.Preferred+(Math.Abs(offset)>1.2?"   /   OFF AXIS":$"   THR {km:0.0} km");
                    else status+="   /   SET RWY";
                    c.Text(1260,18,status,19,Cyan,1,412);
                    c.Text(1260,46,$"MSL {g.Altitude:0} m   /   REFERENCE",18,Dim,1,412);
                }
                else c.Text(1256,32,v.OnPlan(g)?$"HDG {g.HeadingTrue:000}°T   /   {g.Altitude:0} m":"OFF CHART",21,Dim,1,414);
            }
            else c.Text(640,397,"CHART UNAVAILABLE   /   CHECK PNG",28,Amb,0);
            string[] labels=v.Sheet?.Labels??SSAChartView.LocalLabels;
            for(int i=0;i<labels.Length;i++)Key(12+162*i,736,154,labels[i],6+i,v.Section==i);
            Key(993,736,128,"−",4);Key(1132,736,136,"+",5);
        }
        readonly SSAChartView upright=new SSAChartView(),detail=new SSAChartView();
        /// <summary>
        /// The whole sheet standing beside another page, without keys. A landscape sheet takes the upper part and leaves
        /// the room below to its enlarged detail.
        /// </summary>
        internal void Sheet(SSAGlCanvas c,SSAEfbModel m,SSAEfbScreen s,Rect area)
        {
            Theme(s);
            c.Rect(area.x,area.y,area.xMax,area.yMax,Color.black);
            var v=s.Charts;v.Discover();
            if(!v.Dark.HasValue)v.Dark=s.Night;
            LoadChart(v);
            if(chartImage==null){c.Text(area.center.x,area.center.y,"CHART UNAVAILABLE",40,Amb,0);return;}
            float aspect=chartImage.width/(float)chartImage.height;
            void Draw(SSAChartView q,Rect frame,int section)
            {
                q.Index=v.Index;q.Frame=frame;q.Section=section;q.Scale=0;q.Files.Clear();q.Files.AddRange(v.Files);
                q.Layout(aspect);
                c.Clip(frame.x,frame.y,frame.xMax,frame.yMax);
                Vector2 o=q.At(0,0);
                Graphics.DrawTexture(new Rect(o.x,o.y,q.SheetWidth*q.Scale,q.SheetHeight*q.Scale),chartImage);
                if(v.Live && v.Sheet!=null && m.Ground.Kerbin)DrawPosition(c,q,m.Ground);
                if(_k<.96f && v.Dark!=true)c.Rect(frame.x,frame.y,frame.xMax,frame.yMax,new Color(0,0,0,1-_k));
                c.ResetClip();
            }
            if(aspect<1 || v.Sheet==null){Draw(upright,area,0);return;}
            float high=Mathf.Min(area.width/aspect,area.height);
            Draw(upright,new Rect(area.x,area.y,area.width,high),0);
            if(area.height-high>area.height*.2f)Draw(detail,new Rect(area.x,area.y+high+14,area.width,area.height-high-14),3);
        }
        static void DrawPosition(SSAGlCanvas c,SSAChartView v,SSAGroundMap g)
        {
            var marker=SSADisplayStyle.Rgb(255,34,151);
            void Plot(Vector2 p,Rect bounds,float hdg)
            {
                var lo=v.At(bounds.xMin,bounds.yMin);
                var hi=v.At(bounds.xMax,bounds.yMax);
                var f=v.Frame;
                float left=Mathf.Max(f.x,lo.x),right=Mathf.Min(f.xMax,hi.x);
                float top=Mathf.Max(f.y,lo.y),bottom=Mathf.Min(f.yMax,hi.y);
                if(right<=left || bottom<=top)return;
                c.Clip(left,top,right,bottom);
                SSAAmmRenderer.Aircraft(c,v.At(p.x,p.y),hdg,15,marker);
                c.Clip(f.x,f.y,f.xMax,f.yMax);
            }
            if(v.OnPlan(g))Plot(v.PlanPoint(g),v.Sheet.Bounds,v.Sheet.Angle(g));
            if(v.Index==0 && g.Local)
            {
                var inset=P(SSAChartView.W-163+(g.Position.x+2449.7f)*72/254,481-(g.Position.y+520)*72/254);
                var area=new Rect(SSAChartView.W-302,402,278,158);
                if(area.Contains(inset))Plot(inset,area,g.Heading);
            }
            if(!v.ProfilePoint(g,out Vector2 profile))return;
            var pt=v.At(profile.x,profile.y);
            c.Circle(pt,8,Color.black,6);c.Circle(pt,8,marker,3);c.Line(pt.x-14,pt.y,pt.x+14,pt.y,marker,2);
        }
    }
}
