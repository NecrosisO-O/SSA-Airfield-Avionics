using UnityEngine;
using D = SSAAvionics.SSAKsaaData;
using G = SSAAvionics.SSAGroundMap;
using static SSAAvionics.SSADisplayStyle;
using static SSAAvionics.SSAGlCanvas;

namespace SSAAvionics
{
    internal static class SSAAmmRenderer
    {
        static readonly Color Ground=Rgb(14,32,34), Pavement=Rgb(64,80,91), Edge=Rgb(127,152,159),
            Water=Rgb(10,35,56), Shore=Rgb(55,103,126), Wall=Rgb(112,141,156),
            Building=Rgb(51,70,86), Paint=Rgb(231,195,101), Ink=Rgb(9,16,24), Route=Rgb(255,103,236);
        internal static void Aircraft(SSAGlCanvas c, Vector2 pos,float heading,float size,Color color)
        {
            Vector2 f=G.Dir(heading); f.y=-f.y;
            Vector2 wing=P(-f.y,f.x);
            for(int k=0;k<2;k++)
            {
                Color pen=k==0?Ink:color;
                float w=k==0?8:4;
                c.Line(pos+f*size,pos-f*size,pen,w);
                c.Line(pos+f*size*.24f,pos-wing*size*.93f-f*size*.28f,pen,w);
                c.Line(pos+f*size*.24f,pos+wing*size*.93f-f*size*.28f,pen,w);
                c.Line(pos-wing*size*.39f-f*size*.82f,pos+wing*size*.39f-f*size*.82f,pen,w);
            }
        }
        internal static void Draw(SSAGlCanvas c,G m,SSAMapView view,bool efb)
        {
            bool guide=m.Guidance && !view.Fit && !view.Free;
            float w=efb?926:guide?920:1280, top=efb?72:64,bottom=efb?656:674;
            float scale=view.Scale;
            bool overview=view.Fit || !m.Local;
            if(overview)scale=(w-86)/7000;
            bool north=overview || view.North;
            float rotation=north?0:m.Heading;
            Vector2 up=G.Dir(rotation),right=G.Right(up);
            Vector2 centre=overview?P(250,-370):m.Nose;
            Vector2 origin=P(w*.5f,top+(bottom-top)*(north?.5f:.64f))+(view.Free?view.Pan:Vector2.zero);
            Vector2 Screen(Vector2 p) => origin+P(Vector2.Dot(p-centre,right),-Vector2.Dot(p-centre,up))*scale;
            Vector2 At(float x,float z) => Screen(P(x,z));
            void Line(float x,float z,float u,float v,Color col,float thick=2) => c.Line(At(x,z),At(u,v),col,thick);
            void Box(float x,float z,float u,float v,Color col)
            {
                var a=At(x,z); var b=At(x,v); var q=At(u,v); var r=At(u,z);
                c.Triangle(a,b,q,col); c.Triangle(a,q,r,col);
            }
            void Trace(float[] coords, Color col,float weight)
            {
                for(int j=2;j<coords.Length;j+=2)c.Line(Screen(G.Point(coords,j-2)),Screen(G.Point(coords,j)),col,weight);
            }
            void Tag(float x,float z,string s,Color col,float width=43)
            {
                Vector2 pt=At(x,z);
                if(m.Local && (pt-Screen(m.Nose)).sqrMagnitude<Mathf.Pow(width*.5f+18,2))return;
                if(m.Goal!=null && (pt-Screen(m.Goal.P)).sqrMagnitude<Mathf.Pow(width*.5f+11,2))return;
                if(pt.x<width*.5f || pt.x>w-width*.5f || pt.y<top+15 || pt.y>bottom-15)return;
                c.Rect(pt.x-width*.5f,pt.y-13,pt.x+width*.5f,pt.y+13,Ink);
                c.Text(pt.x,pt.y,s,19,col,0,width-4);
            }
            void Surface(float[] t,Color color)
            {
                for(int i=0;i<t.Length;i+=6)
                {
                    var p=Screen(G.Point(t,i)); var q=Screen(G.Point(t,i+2));var r=Screen(G.Point(t,i+4));
                    if((p.x<0&&q.x<0&&r.x<0)||(p.x>w&&q.x>w&&r.x>w)||(p.y<top&&q.y<top&&r.y<top)||(p.y>bottom&&q.y>bottom&&r.y>bottom))continue;
                    c.Triangle(p,q,r,color);
                }
            }
            c.Clip(0,top,w,bottom);
            c.Rect(0,top,w,bottom,Ground);
            Surface(D.Water,Water);
            foreach(var coast in D.Coast)Trace(coast,Shore,1.6f);
            Trace(D.Seawall,Wall,1.9f);
            // Offshore approach light pier. Keep its physical width separate from the stopway.
            var pier=D.Pier;
            Line(pier[0],0,pier[1],0,Wall,Mathf.Max(2,pier[2]*scale));
            foreach(float x in D.PierLights)
            {
                float half=Mathf.Max(2.5f,scale*pier[3]*.5f);
                var p=At(x,0);
                var arm=Screen(P(x,1))-p;
                if(scale>.18f || x==D.PierLights[D.PierLights.Length-1])
                    c.Line(p-arm.normalized*half,p+arm.normalized*half,Edge,2);
            }
            Surface(D.Triangles,Pavement);
            foreach(var outline in D.Edges)Trace(outline,Edge,1.3f);
            foreach(var road in G.Roads)
                if(!road.Runway && !(road.Name=="APRON" || road.Name.StartsWith("OPF")))
                    c.Line(Screen(road.A),Screen(road.B),Paint,scale<.4f?1.6f:2.2f);
            foreach(var guideLine in D.Guides)Trace(guideLine,Paint,2.5f);
            Box(-3190,-60,2790,60,Building);
            Box(2790,-60,3190,60,Ink);
            for(int x=2810;x<3170;x+=55)
            {
                Line(x,-49,x+30,0,Paint);Line(x+30,0,x,49,Paint);
            }
            for(int k=-1;k<=1;k+=2)
            {
                Line(-3190,k*60,2790,k*60,White,2);
                Line(k*2790,-60,k*2790,60,Green,4);
            }
            for(int x=-2760;x<2780;x+=90)Line(x,0,x+44,0,White);
            for(int x=-3170;x<-2820;x+=90)
            {
                Line(x,-18,x+36,0,White);Line(x+36,0,x,18,White);
            }
            Box(D.Stock[0],-933,D.Stock[1],-870,Pavement);
            Line(D.Stock[0],-901.5f,D.Stock[1],-901.5f,Grey);
            foreach(var b in D.Buildings)Box(b[0],b[1],b[2],b[3],Building);
            for(int k=0;k<2;k++)
            {
                float y=D.Bays[k],z=D.StandStops[k];
                Box(-2600,y-36,-2525,y+36,Building);
                Line(-2590,y,-2525,y,Paint);
                for(int j=-1;j<=1;j+=2)
                {
                    Line(-2600,y+30*j,-2525,y+30*j,Edge,3);
                    Line(-2525,y+30*j,-2525,y+36*j,Red,4);
                }
                Line(-2590,y-7,-2590,y+7,Paint,3);
                Line(D.Spine-6,z,D.Spine+8,z,Paint,3);
                if(scale>=.5f)
                {
                    for(int j=-1;j<=1;j+=2)
                    {
                        Line(D.Spine+j*46,z-21,D.Spine+j*46,z+65,Red,1.6f);
                        Line(D.Spine-46,z+22+j*43,D.Spine+46,z+22+j*43,Red,1.6f);
                    }
                }
            }
            Box(D.Fuel[0]-9,D.Fuel[1]-13,D.Fuel[0]+9,D.Fuel[1]+13,Amber);
            for(int i=0;i<D.Masts.Length;i+=2)c.Circle(Screen(G.Point(D.Masts,i)),3,Amber,2);
            foreach(float x in D.Entries)Line(x-35,G.Hold,x+35,G.Hold,Red,4);
            for(int i=-1;i<=1;i+=2)
            {
                float x=i*1256;
                Line(x-18*i,-224,x+18*i,-162,Red,3);
                if(scale>.28f)
                {
                    var head=At(i*1170,-143);
                    var a=(head-At(i*1100,-103)).normalized;
                    c.Triangle(head,head-16*a+G.Right(a)*7,head-16*a-G.Right(a)*7,Paint);
                    if(scale>.48f)
                    {
                        var sign=At(i*1366,-258);
                        c.Circle(sign,10,Red,6);
                        c.Line(sign-P(7,0),sign+P(7,0),White,3);
                    }
                }
            }
            if(m.Active)
            {
                Vector2 start=Screen(m.Foot);
                for(int i=m.Next;i<m.Path.Count;i++)
                {
                    Vector2 end=Screen(m.Path[i]);
                    c.Line(start,end,m.OffRoute>36?Amber:Route,5);start=end;
                }
            }
            if(m.Goal!=null)c.Circle(Screen(m.Goal.P),13,Cyan,3);
            Tag(-2700,120,"09L",White,62);Tag(2700,120,"27R",White,62);
            if(scale>.25f)
            {
                for(int j=0;j<5;j++)Tag(D.Entries[j],-230,G.EntryNames[j],Paint);
                Tag(3491,72,"ALS PIER",Wall,98);
                Tag(-1180,-218,"A4",Paint);Tag(1180,-218,"A5",Paint);
                Tag(-1662,-520,"B1",Paint);Tag(198,-520,"B2",Paint);Tag(1662,-520,"B3",Paint);
                for(int j=0;j<3;j++)Tag(D.K[j]+65,-800,"K"+(j+1),Paint);
            }
            if(scale>.56f)
            {
                for(int j=0;j<2;j++)
                {
                    Tag(-2562,D.Bays[j]+18,"OPF "+(j+1),Key,66);
                    Tag(D.Spine+34,D.StandStops[j]+37,"S"+(j+1),Cyan,36);
                }
                Tag(D.Fuel[0],-642,"FUEL",Amber,63);
                Tag(-1900,-520,"BCN",Key,54);
            }
            else if(!m.Local || (m.Position-P(-2365,-520)).magnitude>350)
                Tag(-2470,-520,"APRON 1",Cyan,88);
            int stride=scale<.22f?2600:scale<.6f?1300:460;
            for(int x=-2960;x<2790;x+=stride)
            {
                Tag(x,G.A,"A",Paint,29);Tag(x,G.B,"B",Paint,29);
            }
            Tag(-850,-955,"KSC 09 / 27",Grey,135);
            if(m.Local)
            {
                Vector2 nose=Screen(m.Nose);
                if(m.Speed>.7f)c.Line(nose,nose+(Screen(m.Nose+G.Dir(m.Track))-nose).normalized*Mathf.Min(85,Mathf.Max(29,scale*95)),Cyan,3);
                if(scale>1 && m.C6)
                {
                    var shape=D.C6;
                    Vector2 Wing(int i)=>Screen(m.Position+G.Right(m.Forward)*shape[i]+m.Forward*shape[i+1]);
                    for(int j=2;j<shape.Length;j+=2)c.Line(Wing(j-2),Wing(j),White,2.5f);
                    c.Circle(nose,4,Cyan,3);
                }
                else Aircraft(c,nose,m.Heading-rotation,19,White);
            }
            Vector2 axis=P(w-51,top+58), n=G.Dir(-rotation); n.y=-n.y;
            c.Circle(axis,22,Edge,1.5f);
            c.Line(axis-n*16,axis+n*19,White,2);
            c.Triangle(axis+n*22,axis+n*5+G.Right(n)*6,axis+n*5-G.Right(n)*6,White);
            c.Text(axis.x+n.x*35,axis.y+n.y*35,"N",19,White,0);
            float bar=scale>2?50:scale>1?100:scale>.5f?200:scale>.2f?500:1000;
            c.Rect(10,bottom-53,35+bar*scale,bottom-6,Ink);
            c.Text(21,bottom-34,bar+" m",20,White);
            c.Line(21,bottom-15,21+bar*scale,bottom-15,White,3);
            c.ResetClip();
            if(!efb)
            {
                c.Text(24,32,"KSAA   /   AMM",31,Cyan);
                c.Text(318,32,m.Street,30,White);
                c.Text(597,32,"GS "+m.Speed.ToString("0.0")+" m/s",26,Green);
                c.Text(871,32,"HDG "+m.HeadingTrue.ToString("000"),26,White);
                c.Text(1254,32,overview?"FIELD":G.Ranges[view.Zoom]+" m",25,Key,1);
                if(guide)Parking(c,m,936,90,324);
                KeyStrip(c);
                Softkey(c,0,"EXIT AMM");Softkey(c,1,north?"NORTH UP":"HDG UP");
                Softkey(c,2,view.Fit?"FOLLOW":"FIELD");Softkey(c,3,"REPLAN");
                Softkey(c,4,"ZOOM IN");Softkey(c,5,"ZOOM OUT");
            }
            float yy=bottom+23;
            c.Text(21,yy,m.Goal?.Name??"KSAA",24,Cyan,-1,207);
            string message=!m.Local?"OFF FIELD":!m.Ground?"AIRBORNE":m.Guidance?m.Command:m.Beyond?"PAST HOLD":m.Holding?"HOLD SHORT":m.Status;
            c.Text(236,yy,message,23,m.Beyond || m.ClearanceLow || message=="PAST STOP"?Red:message=="TAXI" || message=="ON LINE"?Green:Amber,-1,240);
            if(m.OnRunway && m.Aligned)c.Text(w-17,yy,"REMAIN  "+Mathf.Max(0,m.RunRemaining).ToString("0")+" m",24,White,1);
            else if(m.Active)c.Text(w-17,yy,m.Remaining.ToString("0")+" m",25,Route,1);
            string note=m.Guidance?"C6    /    ESTIMATED NOSE WHEEL":m.Active?m.Via:m.Goal!=null?"CHECK HEADING AND POSITION":"EFB   /   AMM   /   SELECT DESTINATION";
            c.Text(21,yy+35,note,22,Key,-1,w-36);
        }

        internal static void Parking(SSAGlCanvas c,G m,float x,float y,float w)
        {
            float mid=x+w/2;
            c.Text(mid,y+21,"PARKING   /   C6",23,Key,0);
            c.Text(mid,y+68,m.Goal.Name,34,White,0);
            Color col=m.ClearanceLow || m.ToStop< -1 ?Red:m.ToStop<1?Amber:Green;
            c.Text(mid,y+128,m.Command,31,col,0,w-8);
            c.Text(mid,y+185,Mathf.Abs(m.ToStop).ToString("0.0")+" m",46,White,0);
            c.Line(mid,y+225,mid,y+290,Dim,2);
            c.Line(x+19,y+258,x+w-19,y+258,Dim,2);
            Aircraft(c,P(mid+Mathf.Clamp(m.Error*13,-w*.38f,w*.38f),y+258),m.Angle,20,Cyan);
            c.Text(mid,y+326,"OFFSET   "+m.Error.ToString("+0.00;-0.00;0")+" m",23,White,0);
            c.Text(mid,y+365,"HDG ERR   "+m.Angle.ToString("+0.0;-0.0;0")+"°",23,White,0);
            {
                c.Text(mid,y+416,m.Target>=2?"DOOR MARGIN   /   EST":"STAND MARGIN   /   EST",20,Key,0);
                c.Text(mid,y+453,$"L {m.GapLeft:0.0}     R {m.GapRight:0.0} m",24,Mathf.Min(m.GapLeft,m.GapRight)<3?Amber:White,0);
            }
        }
    }

    internal sealed partial class SSAEfbRenderer
    {
        void Airport(SSAGlCanvas c,SSAEfbModel m)
        {
            var g=m.Ground;
            var v=_s.MapView;
            Page(c,m,"KSAA    /    GROUND");
            BarButton(c,10,"‹ HOME",SSAEfbAction.Home,0,154);
            BarButton(c,176,"CHARTS",SSAEfbAction.Chart,0,154);
            BarButton(c,891,v.Info?"TAXI":"INFO",SSAEfbAction.Amm,9,113);
            SSAAmmRenderer.Draw(c,g,v,true);
            void Key(float x,float y,float w,string text,int id,bool on=false,bool enable=true) =>
                Button(c,x,y,x+w,y+55,text,SSAEfbAction.Amm,id,22,on?Cyan:Txt,on?Cyan:Ln,enable);
            Card(c,939,73,1269,728);
            if(v.Info)
            {
                c.Text(1104,112,"KSAA   /   C-3",26,Cyan,0);
                for(int j=0;j<2;j++)
                {
                    int y=155+j*136;
                    c.Text(1104,y,j==0?"09L   090.4°   109.50":"27R   270.4°   109.70",24,Txt,0);
                    c.Text(1104,y+33,j==0?$"A1    {SSAField.East-D.Entries[0]:0} m   /   A2    {SSAField.East-D.Entries[1]:0} m":$"A7    {D.Entries[4]-SSAField.West:0} m",21,Grn,0);
                    string id=j==0?"SS09L":"SS27R";
                    c.Text(1104,y+66,$"LDA {SSAField.Last(id):0}   /   TORA {SSAField.Last(id)-SSAField.First(id):0}",21,Dim,0);
                    c.Line(955,y+100,1250,y+100,Ln,2);
                }
                c.Text(1104,429,"A4   /   A5    EXIT ONLY",22,Amb,0);
                c.Text(1104,470,"OPF     60 x 19 m   DOORS",21,Txt,0);
                c.Text(1104,509,"FUEL   /   KK MERCHANT",21,Txt,0);
                c.Text(1104,545,"K1   K2   K3    TO KSC",20,Dim,0);
            }
            else if(g.Guidance && !v.Fit && !v.Free)
                SSAAmmRenderer.Parking(c,g,943,81,322);
            else
            {
                c.Text(1104,107,g.Street,26,Cyan,0);
                c.Text(1104,150,$"{g.HeadingTrue:000}°T   /   {g.Speed:0.0} m/s",23,Txt,0);
                for(int i=0;i<G.Targets.Length;i++)Key(949+156*(i%2),185+69*(i/2),151,G.Targets[i].Name,10+i,g.Target==i,g.Local&&g.Ground);
                c.Text(1104,552,"FUEL   /   SW OF STAND 2",19,Dim,0);
            }
            Key(951,584,146,"REPLAN",5,false,g.Goal!=null);Key(1107,584,146,"CLEAR",6,false,g.Goal!=null);
            Key(951,653,302,"SEND TO ND   L + R",7,false,g.Local&&g.Ground);
            Key(13,735,179,"FIELD",1,v.Fit);Key(202,735,179,"FOLLOW",2,!v.Fit&&!v.Free);
            Key(391,735,213,v.North?"NORTH UP":"HDG UP",3); Key(615,735,144,"−",4);Key(770,735,144,"+",8);
            c.Text(1103,763,g.C6?"C6   /   EST NOSE WHEEL":"REFERENCE POINT",20,Dim,0);
        }
    }
}
