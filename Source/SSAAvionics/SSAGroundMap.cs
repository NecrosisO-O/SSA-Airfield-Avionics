using System;
using System.Collections.Generic;
using UnityEngine;
using D = SSAAvionics.SSAKsaaData;

namespace SSAAvionics
{
    // Airport local metres, (east,north). Time, position and targets shared by the cockpit.
    // A route ends at the hold line. The runway is only available as an origin.
    internal sealed class SSAGroundMap
    {
        internal sealed class Leg
        {
            internal Vector2 A,B;
            internal string Name;
            internal bool Exit,Runway;
            internal Vector2 Unit;
            internal float Length;
            internal float Project(Vector2 pos) => Mathf.Clamp(Vector2.Dot(pos-A,Unit),0,Length);
            internal float Distance(Vector2 pos) => (pos-A-Unit*Project(pos)).magnitude;
        }
        internal sealed class Destination
        {
            internal string Name;
            internal Vector2 P;
            internal float Heading;
            internal Destination(string name,float x,float y,float h) { Name=name; P=new Vector2(x,y); Heading=h; }
        }
        internal static readonly string[] EntryNames={"A1","A2","A3","A6","A7"};
        internal const float A=-345, B=-695, Hold=-(float)SSAField.Hold;
        internal static readonly Destination[] Targets={
            new Destination("STAND 1",D.Spine,D.StandStops[0],180), new Destination("STAND 2",D.Spine,D.StandStops[1],180),
            new Destination("OPF 1",-2590,D.Bays[0],270), new Destination("OPF 2",-2590,D.Bays[1],270),
            new Destination("09L / A1",D.Entries[0],Hold,0), new Destination("09L / A2",D.Entries[1],Hold,0),
            new Destination("27R / A7",D.Entries[4],Hold,0), new Destination("KSC / K1",D.K[0],-834,180),
            new Destination("KSC / K2",D.K[1],-834,180),new Destination("KSC / K3",D.K[2],-834,180)
        };
        internal static readonly float[] Ranges={100,200,500,1000,2000,5000};
        internal static readonly List<Leg> Roads=new List<Leg>();
        internal static Vector2 Dir(float deg) => new Vector2(Mathf.Sin(deg*Mathf.Deg2Rad),Mathf.Cos(deg*Mathf.Deg2Rad));
        internal static Vector2 Right(Vector2 d) => new Vector2(d.y,-d.x);

        static SSAGroundMap()
        {
            void Add(string name,Vector2 p,Vector2 q,bool exit=false,bool runway=false)
            {
                if(p==q) return;
                Roads.Add(new Leg {Name=name,A=p,B=q,Unit=(q-p).normalized,Length=Vector2.Distance(p,q),Runway=runway,Exit=exit});
            }
            void Link(string name,float x,float y,float u,float v) => Add(name,new Vector2(x,y),new Vector2(u,v));
            void Row(string name,List<float> coords,float y,bool runway=false)
            {
                coords.Sort();
                for(int i=1;i<coords.Count;i++)Add(name,new Vector2(coords[i-1],y),new Vector2(coords[i],y),false,runway);
            }
            var row=new List<float>(D.Entries){D.Spine,-1662.4f,198,1662.5f};
            var outer=new List<float>(row){D.K[1]};
            for(int i=0;i<5;i++)
            {
                float x=D.Entries[i];
                string n=EntryNames[i];
                // North of the hold, traffic is routed outwards only.
                Add(n,new Vector2(x,0),new Vector2(x,Hold),true);
                Link(n,x,Hold,x,A);
                Link(n,x,A,x,B);
            }
            foreach(var line in D.Exits)
            {
                for(int j=2;j<line.Length;j+=2)
                    Add(line[0]<0?"A4":"A5",new Vector2(line[j-2],line[j-1]),new Vector2(line[j],line[j+1]),true);
                row.Add(line[line.Length-2]);
            }
            Row("RWY",new List<float>(D.Entries){(float)SSAField.West,-790,790,(float)SSAField.East},0,true);
            Row("A",row,A); Row("B",outer,B);
            int index=0;
            foreach(float x in new[]{-1662.4f,198f,1662.5f}) Link("B"+(++index),x,A,x,B);
            for(int j=0;j<D.K.Length;j++)
            {
                float x=D.K[j];
                Link("K"+(j+1),x,B,x,-834);
                Add("K"+(j+1),new Vector2(x,-901.5f),new Vector2(x,-834),true);
            }
            float prev=A;
            for(int j=0;j<2;j++)
            {
                float z=D.Bays[j];
                Link("APRON",D.Spine,prev,D.Spine,z);
                Link("APRON",D.Spine,z,D.Spine,D.StandStops[j]);
                Link("OPF "+(j+1),D.Spine,z,-2590,z);
                prev=D.StandStops[j];
            }
            Link("APRON",D.Spine,prev,D.Spine,B);
        }

        internal bool Kerbin, Ground, C6, Local;
        internal float Heading, Track, Speed, Altitude;
        internal double Lat,Lon;
        internal string Preferred;
        internal double ThresholdTrackKm=double.NaN;
        internal Vector2 Position;
        internal Vector2 Forward => Dir(Heading);
        internal Vector2 Nose => Position+Forward*(C6?-.078f:0);
        internal string Street="--", Status="SELECT DEST", Via="";
        internal int Target=-1;
        internal Destination Goal => Target<0 ? null:Targets[Target];
        internal bool Parking => Target>=0 && Target<4;
        internal bool Guidance => Parking && Local && Ground && C6 && (Nose-Goal.P).magnitude<135 &&
            Math.Abs(Angle)<55 && Math.Abs(Error)<32 && ToStop > -25;
        internal float Angle => Mathf.DeltaAngle(Goal.Heading,Heading);
        internal float ToStop => Vector2.Dot(Goal.P-Nose,Dir(Goal.Heading));
        internal float Error => Vector2.Dot(Nose-Goal.P,Right(Dir(Goal.Heading)));
        internal float GapLeft,GapRight,Remaining,OffRoute;
        internal bool ClearanceLow => Guidance && Mathf.Min(GapLeft,GapRight)<2;
        internal bool Beyond => Holding && HoldDistance < -1;
        internal string Command => ToStop < -1 ? "PAST STOP" : ClearanceLow ? "STOP / MARGIN" : ToStop<1 ? "STOP" :
            Math.Abs(Error)>.6f ? (Error>0?"STEER LEFT":"STEER RIGHT") :
            Math.Abs(Angle)>2 ? (Angle>0?"ALIGN LEFT":"ALIGN RIGHT") : ToStop<12?"SLOW":"ON LINE";
        internal readonly List<Vector2> Path=new List<Vector2>();
        internal int Next;
        internal Vector2 Foot;
        internal bool Active => Path.Count>1;
        internal float HeadingTrue => Mathf.Repeat(Heading+.4f,360);
        internal bool OnRunway => Local && Mathf.Abs(Position.y)<=60 && Position.x>=SSAField.West && Position.x<=SSAField.East;
        internal bool Aligned => Mathf.Abs(Forward.x)>.85f;
        internal bool Eastbound => Forward.x>0;
        internal float RunRemaining => Eastbound?(float)SSAField.East-Position.x:Position.x-(float)SSAField.West;
        internal bool Holding => Ground && Target>=4 && (Nose-Goal.P).magnitude<40;
        internal float HoldDistance => Vector2.Dot(Goal.P-Nose,Dir(Goal.Heading));
        internal static Vector2 Point(float[] coords,int i) => new Vector2(coords[i],coords[i+1]);

        internal void Update()
        {
            Local=Kerbin && Math.Abs(Lat)<1 && Math.Abs(Lon+74.51)<1 && Mathf.Abs(Position.x)<4050 && Mathf.Abs(Position.y+420)<1250;
            if(!Local || !Ground)
            {
                Street=Local?"AIRBORNE":"OFF FIELD";
                if(Target>=0) Clear();
                return;
            }
            float near=44;
            Street="APRON";
            foreach(var road in Roads)
            {
                float d=road.Distance(Nose);
                if(d>=near)continue;
                near=d;
                Street=road.Name;
            }
            if(OnRunway)Street=!Aligned?"RWY CROSS":Eastbound?"RWY 09L":"RWY 27R";
            else if(near>=44) Street="OFF TAXI";
            if(Target<0)return;
            if(Guidance)
            {
                float projected=0;
                Vector2 wing=Right(Forward), axis=Right(Dir(Goal.Heading));
                GapLeft=GapRight=100;
                float half=Target<2?46:30;
                for(int k=0;k<D.C6.Length;k+=2)
                {
                    projected=Vector2.Dot(Position+wing*D.C6[k]+Forward*D.C6[k+1]-Goal.P,axis);
                    GapLeft=Math.Min(GapLeft,half+projected);
                    GapRight=Math.Min(GapRight,half-projected);
                }
            }
            if(!Active)return;
            float best=float.MaxValue, after=0;
            for(int k=1;k<Path.Count;k++)
            {
                Vector2 a=Path[k-1], b=Path[k], ab=b-a;
                var p=a+ab*Mathf.Clamp01(Vector2.Dot(Nose-a,ab)/Mathf.Max(.001f,ab.sqrMagnitude));
                float d=Vector2.Distance(Nose,p);
                if(d<best)
                {
                    best=d; Foot=p; Next=k; after=Vector2.Distance(p,b);
                }
                else after+=ab.magnitude;
            }
            OffRoute=best;
            Remaining=after;
            Status=Holding?"HOLD SHORT":best>36?"OFF ROUTE":Remaining<2?"AT TARGET":"TAXI";
        }
        internal void Clear()
        {
            Target=-1;Path.Clear();Status="SELECT DEST";Via="";OffRoute=Remaining=0;
        }
        // Search over oriented edges. Reject U-turns, reversing exits, and runway shortcuts.
        sealed class Step
        {
            internal Leg Road;
            internal Vector2 From,To,Dir;
            internal float Cost=float.MaxValue;
            internal Step Prev;
            internal bool Done;
            internal Step(Leg road,bool reverse)
            {
                Road=road;From=reverse?road.B:road.A;To=reverse?road.A:road.B;Dir=reverse?-road.Unit:road.Unit;
            }
        }
        internal void Plan(int target)
        {
            Clear();
            if(!Ground || !Local || target<0 || target>=Targets.Length)return;
            Target=target;
            if(Vector2.Distance(Goal.P,Nose)<1.2f){Status="AT TARGET";Update();return;}
            var all=new List<Step>();
            float near=42;
            foreach(var road in Roads)
            {
                all.Add(new Step(road,false));
                if(!road.Exit)all.Add(new Step(road,true));
                near=Mathf.Min(near,road.Distance(Nose));
            }
            foreach(var s in all)
            {
                float d=s.Road.Distance(Nose);
                if(d>near+3 || d>42 || (s.Road.Runway && !OnRunway))continue;
                if(s.Road.Exit && (s.Road.Name=="A4" || s.Road.Name=="A5") &&
                    OnRunway && Mathf.Abs(Nose.y)<12 && s.Dir.x*Forward.x<0)continue;
                float dot=Vector2.Dot(s.Dir,Forward);
                if(dot<-.42f || s.Road.Runway && dot<.3f)continue;
                s.Cost=d*4+Vector2.Distance(s.To,Nose)+45*(1-dot);
            }
            while(true)
            {
                Step u=null;
                foreach(var s in all)
                    if(!s.Done && s.Cost<float.MaxValue && (u==null || s.Cost<u.Cost))u=s;
                if(u==null){ Status="NO FORWARD PATH";return; }
                u.Done=true;
                if(u.To==Goal.P && Vector2.Dot(u.Dir,Dir(Goal.Heading))>.96f)
                {
                    Build(u);
                    Update();
                    return;
                }
                foreach(var s in all)
                {
                    if(s.Done || u.To!=s.From || (s.Road.Runway && !u.Road.Runway))continue;
                    float turn=Vector2.Dot(s.Dir,u.Dir);
                    if(turn<-.1f)continue;
                    if(s.Road.Exit && (s.Road.Name=="A4"||s.Road.Name=="A5") && u.Road.Runway && turn<.7f)continue;
                    float cost=u.Cost+s.Road.Length+25*(1-turn);
                    if(cost>=s.Cost)continue;
                    s.Cost=cost;s.Prev=u;
                }
            }
        }
        void Build(Step last)
        {
            var chain=new List<Step>();
            for(var s=last;s!=null;s=s.Prev)chain.Add(s);
            chain.Reverse();
            var pts=new List<Vector2>{Nose};
            // Never draw a long diagonal from an offset stand or the side of the runway.
            var first=chain[0];
            var join=first.From+first.Dir*Mathf.Clamp(Vector2.Dot(Nose-first.From,first.Dir),0,first.Road.Length);
            float offset=Vector2.Distance(join,Nose);
            float ahead=Mathf.Min(Vector2.Distance(join,first.To),Mathf.Max(30,offset*2));
            if(offset>2 && ahead>0)pts.Add(join+first.Dir*ahead);
            string name=null;
            foreach(var step in chain)
            {
                if(name!=step.Road.Name)
                {
                    name=step.Road.Name;
                    Via+=(Via.Length>0?" > ":"")+name;
                }
                if((step.To-pts[pts.Count-1]).sqrMagnitude<.01f)continue;
                if(pts.Count>=2 && Vector2.Dot((pts[pts.Count-1]-pts[pts.Count-2]).normalized,(step.To-pts[pts.Count-1]).normalized)>.99999f)
                    pts.RemoveAt(pts.Count-1);
                pts.Add(step.To);
            }
            Path.Add(Nose);
            for(int i=1;i<pts.Count-1;i++)
            {
                Vector2 corner=pts[i],a=corner-pts[i-1],b=pts[i+1]-corner;
                if(Mathf.Abs(Vector2.Dot(a.normalized,b.normalized))>.05f){Path.Add(corner);continue;}
                float r=Mathf.Min(Mathf.Abs(corner.x-D.Spine)<1?36:28,
                    Mathf.Min(a.magnitude*(i==1?.98f:.49f),b.magnitude*(i==pts.Count-2?.98f:.49f)));
                Vector2 p=corner-r*a.normalized;
                for(int k=0;k<=12;k++)
                {
                    float t=k*Mathf.PI/24;
                    Path.Add(p+r*(b.normalized*(1-Mathf.Cos(t))+a.normalized*Mathf.Sin(t)));
                }
            }
            if(pts.Count>1)Path.Add(Goal.P);
            else Status="AT TARGET";
        }
    }
    internal sealed class SSAMapView
    {
        internal bool Active,North,Fit,Free,Info;
        internal int Zoom=2;
        internal Vector2 Pan,DragBase;
        internal float Scale => Fit ? .164f : 300f/SSAGroundMap.Ranges[Zoom];
        internal void Step(int d)
        {
            if(Fit)Zoom=5;
            Fit=false;
            Zoom=Mathf.Clamp(Zoom+d,0,5);
        }
    }
}
