using System;
using System.Collections.Generic;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        // Work in the azimuthal plane of the entry tangent. X points along the
        // inbound leg and Y to its right. The two turns can have different radii.
        private List<SSAFmcFix> ArrivalConnection(SSAFmcFix start, double track, SSAFmcFix gate,
            double inbound, double initialR, double entryR, double maxAngle, double gs)
        {
            double range=SegmentKm(Body,start,gate);
            var result=new List<SSAFmcFix>();
            double dir=Track(start,gate);
            if (range<.15)
                return !Finite(track) || Math.Abs(Norm(track-inbound))<12 ? result : null;
            double az=Norm(Track(gate,start)-inbound)*Rad;
            double x=range*Math.Cos(az), y=range*Math.Sin(az);
            double h=(Finite(track) ? Norm(track-dir) : 0)*Rad + az+Math.PI;
            if ((!Finite(track) || Math.Abs(Norm(track-dir))<5) && Math.Abs(Norm(az/Rad+180))<4)
                return result;
            if (range>400)
            {
                // Keep both local manoeuvres close to their own tangent plane.
                // Connect them with a geodesic rather than scaling a turn across Kerbin.
                double enroute=Track(gate,start)+180;
                var outer=Project(gate,enroute+180,175,"RT IN");
                var exit=Project(start,dir,Math.Min(180,range*.45),"RT OUT");
                var a=ArrivalConnection(start,track,exit,Track(exit,outer),initialR,entryR,105,gs);
                var b=ArrivalConnection(outer,Track(outer,exit)+180,gate,inbound,entryR,entryR,maxAngle,gs);
                if (a==null || b==null) return null;
                a.Add(exit); a.Add(outer); a.AddRange(b);
                return a;
            }
            double best=double.PositiveInfinity, a1=0, a2=0, course=0;
            int initial=0, last=0;
            double Wrap(double t) { double u=t-2*Math.PI*Math.Floor(t/(2*Math.PI)); return u>2*Math.PI-1e-6 ? 0 : u; }
            for(int i=-1;i<=1;i+=2)
            for(int j=-1;j<=1;j+=2)
            {
                double cx=x-i*initialR*Math.Sin(h), cy=y+i*initialR*Math.Cos(h);
                double delta=j*entryR-i*initialR;
                double d=Math.Sqrt(cx*cx+(j*entryR-cy)*(j*entryR-cy));
                if (d<=Math.Abs(delta)+1e-6) continue;
                double t=Math.Atan2(j*entryR-cy,-cx)-Math.Asin(delta/d);
                double one=Wrap(i*(t-h)), two=Wrap(-j*t);
                if (one>235*Rad || two>maxAngle*Rad || one+two>280*Rad) continue;
                double straight=Math.Sqrt(d*d-delta*delta);
                if (i!=j && straight<gs*.008 && one>.04 && two>.04) continue;
                double cost=initialR*one+straight+entryR*two;
                if (cost>=best) continue;
                best=cost; initial=i; last=j; a1=one; a2=two; course=t;
            }
            if (initial==0) return null;
            void Sample(double px, double py, double radius,string prefix)
            {
                double d=Math.Sqrt(px*px+py*py);
                if (d<.18) return;
                var point=Project(gate,inbound+Math.Atan2(py,px)/Rad,d,prefix+result.Count);
                if (SegmentKm(Body,result.Count==0?start:result[result.Count-1],point)<.15) return;
                point.ProcedurePoint=true;
                point.ArcRadiusKm=radius;
                result.Add(point);
            }
            // Allocate finer chords on the short published arcs. Very large
            // enroute turns need enough remaining route slots for the approach.
            int n1=(int)Math.Ceiling(a1/(10*Rad));
            for(int i=1;i<=n1;i++)
            {
                double t=h+initial*a1*i/n1;
                Sample(x+initial*initialR*(Math.Sin(t)-Math.Sin(h)),
                    y+initial*initialR*(Math.Cos(h)-Math.Cos(t)),initialR,"~E");
            }
            int n2=(int)Math.Ceiling(a2/(8*Rad));
            for(int i=0;i<n2;i++)
            {
                double t=course+last*a2*i/n2;
                Sample(last*entryR*Math.Sin(t),last*entryR*(1-Math.Cos(t)),entryR,"~C");
            }
            if (n2>0 && gate.ArcRadiusKm==0) gate.ArcRadiusKm=entryR;
            return result;
        }

        // Only evaluate actual candidate corridors, in increasing order of route length.
        // Ignore buildings and transient vessel geometry here. GPWS remains independent.
        private bool ArrivalClear(SSAFmcFix start, ReturnOption o)
        {
            var v=_state.Vessel;
            if (v.Landed) return true;
            double slope=Math.Tan(3*Rad);
            double cruise=Math.Min(v.altitude,Profile(o).Cruise);
            var prev=start;
            double remaining=o.Km,flown=0;
            int count=o.Via.Length;
            for(int j=0;j<=count;j++)
            {
                var point=j<count ? o.Via[j] : o.SkipIaf ? o.Faf : o.Iaf;
                double leg=SegmentKm(Body,prev,point);
                double dir=Track(prev,point);
                // Long connectors can start offshore and end on the western ridge.
                // Refine inside this leg as well as at its named waypoints.
                double km=0;
                while (km<leg)
                {
                    double left=remaining-km;
                    double step=left>184 ? 4 : left>97 ? 1.5 : o.Id=="SS09L" && left<=70 ? .2 : .6;
                    km=Math.Min(leg,km+step);
                    double distance=remaining-km;
                    // The southern arc was screened with an early level-off
                    // at 29 km. Preserve that lower envelope when planning.
                    double altitude=Math.Min(cruise,o.Iaf.AltitudeM+1000*slope*Math.Max(0,distance-(o.Id=="SS09L"?29:25)));
                    if (distance<25)
                        altitude=Math.Min(altitude, SSAGlidePath.For(o.Id,3,Body.Radius).Height(distance*1000));
                    var centre=Project(prev,dir,km,"");
                    double width=Math.Min(2,Math.Min(.1*(km+flown)+.15,.07*distance));
                    double lateral=Track(centre,prev)+90;
                    double margin=Math.Min(300,Math.Min(100+15*(km+flown),distance*20));
                    for(int k=-2;k<=2;k++)
                    {
                        if (distance>105 && Math.Abs(k)==1) continue;
                        var pos=k==0 ? centre : Project(centre,lateral,width*k*.5,"");
                        double terrain;
                        try { terrain=Body.TerrainAltitude(pos.Latitude,pos.Longitude,true); }
                        catch(Exception) { return false; }
                        if (!Finite(terrain) || altitude<Math.Max(0,terrain)+margin) return false;
                    }
                }
                remaining-=leg; flown+=leg; prev=point;
            }
            return true;
        }
    }
}
