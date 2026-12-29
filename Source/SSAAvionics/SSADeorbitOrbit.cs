using System;
using static System.Math;

namespace SSAAvionics
{
    // Right-handed axes at the observation UT. +X is longitude zero, +Z north.
    internal struct ReturnVector
    {
        internal double X,Y,Z;
        public ReturnVector(double x,double y,double z) { X=x; Y=y; Z=z; }
        public static ReturnVector operator +(ReturnVector a,ReturnVector b) => new ReturnVector(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static ReturnVector operator -(ReturnVector a,ReturnVector b) => new ReturnVector(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static ReturnVector operator *(ReturnVector a,double b) => new ReturnVector(a.X*b,a.Y*b,a.Z*b);
        internal double Dot(ReturnVector a) => X*a.X+Y*a.Y+Z*a.Z;
        internal ReturnVector Cross(ReturnVector a) => new ReturnVector(Y*a.Z-Z*a.Y,Z*a.X-X*a.Z,X*a.Y-Y*a.X);
        internal double Length => Sqrt(Dot(this));
        internal ReturnVector Unit => this*(1/Max(1e-12,Length));
        internal double Lat => Atan2(Z,Sqrt(X*X+Y*Y))/ReturnOrbit.Deg;
        internal double Lon => Atan2(Y,X)/ReturnOrbit.Deg;
        internal ReturnVector Spin(double r) => new ReturnVector(X*Cos(r)-Y*Sin(r),X*Sin(r)+Y*Cos(r),Z);
        internal static ReturnVector Up(double lat,double lon)
        {
            double b=lat*ReturnOrbit.Deg,l=lon*ReturnOrbit.Deg;
            return new ReturnVector(Cos(b)*Cos(l),Cos(b)*Sin(l),Sin(b));
        }
        internal static ReturnVector East(double lon) => Up(0,lon+90);
    }

    internal struct ReturnState
    {
        internal ReturnVector R,V;
        internal ReturnState(ReturnVector r,ReturnVector v) { R=r; V=v; }
        internal ReturnVector Ahead => R.Cross(V).Cross(R).Unit;
    }

    internal struct ReturnArc
    {
        internal ReturnVector Burn;
        internal ReturnState Air;
        internal double Lead, Dv, Coast, Pe;
    }

    internal sealed class ReturnOrbit
    {
        internal const double Deg=PI/180, Edge=70000;
        internal readonly double Radius, Mu, Spin, Epoch, Period, Pe, Ecc;
        internal readonly ReturnState Now;
        internal readonly ReturnVector Target;
        internal readonly double Heading;
        internal readonly ReturnVector Omega;
        readonly ReturnVector peri, quad;
        readonly double mean0, axis, n;

        internal ReturnOrbit(double epoch,double radius,double mu,double spin,ReturnState ground,
            double lat,double lon,double heading)
        {
            Radius=radius; Mu=mu; Spin=spin; Epoch=epoch; Now=ground;
            Target=ReturnVector.Up(lat,lon); Heading=heading;
            Omega=new ReturnVector(0,0,spin);
            var r=Now.R;
            var v=Now.V+Omega.Cross(r);
            var h=r.Cross(v);
            var eccentric=v.Cross(h)*(1/mu)-r.Unit;
            Ecc=eccentric.Length;
            axis=1/(2/r.Length-v.Dot(v)/mu);
            Pe=h.Dot(h)/(mu*(1+Ecc))-radius;
            n=Sqrt(mu/(axis*axis*axis)); Period=2*PI/n;
            peri=Ecc<1e-10 ? r.Unit : eccentric.Unit;
            quad=h.Unit.Cross(peri);
            mean0=Mean(Atan2(quad.Dot(r),peri.Dot(r)),Ecc);
        }

        static double Mean(double nu,double ecc)
        {
            double ea=Atan2(Sqrt(Max(0,1-ecc*ecc))*Sin(nu),ecc+Cos(nu));
            return ea-ecc*Sin(ea);
        }

        // Scale the entire inertial velocity, preserving the radial component's
        // proportion. Enforce zero radial speed at rp by conservation of energy.
        internal bool Arc(double lead,double targetPe,bool coast,out ReturnArc arc)
        {
            arc=default(ReturnArc);
            double M=mean0+n*lead, E=M;
            for(int i=0;i<7;i++) E-=(E-Ecc*Sin(E)-M)/(1-Ecc*Cos(E));
            double g=Sqrt(1-Ecc*Ecc);
            var r=(peri*(Cos(E)-Ecc)+quad*(g*Sin(E)))*axis;
            var v=(quad*(g*Cos(E))-peri*Sin(E))*(n*axis/(1-Ecc*Cos(E)));
            double d=r.Length, rp=Radius+targetPe, edge=Radius+Edge;
            var u=r.Unit;
            double vr=v.Dot(u), vt=r.Cross(v).Length/d;
            double scale=coast ? 1 : Sqrt(2*Mu*rp*(1-rp/d)/(d*d*vt*vt-rp*rp*v.Dot(v)));
            if(!(scale>0 && scale<=1)) return false;
            arc.Burn=u.Spin(-Spin*lead);
            arc.Dv=v.Length*(1-scale); arc.Lead=lead;
            double h=d*vt*scale, p=h*h/Mu;
            double x=p/d-1,y=vr*scale*h/Mu,e=Sqrt(x*x+y*y);
            double a=p/(1-e*e);
            arc.Pe=a*(1-e)-Radius;
            double c=(p/edge-1)/e;
            if(!(e>0 && e<1 && Abs(c)<=1)) return false;
            double start=Atan2(y,x), end=-Acos(c), dm=Mean(end,e)-Mean(start,e);
            if(dm<0) dm+=2*PI;
            arc.Coast=dm*Sqrt(a*a*a/Mu);
            var tangent=r.Cross(v).Unit.Cross(u);
            double rot=-Spin*(lead+arc.Coast);
            var at=(u*Cos(end-start)+tangent*Sin(end-start)).Spin(rot);
            var dir=(tangent*Cos(end-start)-u*Sin(end-start)).Spin(rot);
            var pos=at*edge;
            arc.Air=new ReturnState(pos,at*(Mu/h*e*Sin(end))+dir*(h/edge)-Omega.Cross(pos));
            return arc.Coast>=0 && arc.Air.V.Length>0;
        }

        internal void Miss(ReturnState end,out double along,out double right)
        {
            var u=end.R.Unit; var f=end.Ahead;
            along=Radius*.001*Atan2(Target.Dot(f),Target.Dot(u));
            right=Radius*.001*Asin(Max(-1,Min(1,Target.Dot(f.Cross(u)))));
        }

        internal double Turn(ReturnState end)
        {
            var e=ReturnVector.East(Target.Lon);
            var inbound=Target.Cross(e)*Cos(Heading*Deg)+e*Sin(Heading*Deg);
            // Parallel transport the track to the runway along the shorter arc.
            var dir=end.Ahead; var u=end.R.Unit;
            var local=dir-(Target+u)*(dir.Dot(Target)/Max(1e-9,1+Target.Dot(u)));
            return Acos(Max(-1,Min(1,local.Dot(inbound))))/Deg;
        }

        // Express one integrated atmospheric segment in the interface's local
        // triad, then rotate that segment cheaply for the trial impulses.
        internal ReturnArc Search(double pe,double reserve,ReturnState air,ReturnState end,double center=0)
        {
            var u=air.R.Unit; var f=air.Ahead; var k=u.Cross(f);
            ReturnVector Relative(ReturnVector p) => new ReturnVector(p.Dot(u),p.Dot(f),p.Dot(k));
            var loc=Relative(end.R.Unit); var dir=Relative(end.Ahead);
            ReturnVector Place(ReturnVector p,ReturnVector a,ReturnVector b)
                => a*p.X+b*p.Y+a.Cross(b)*p.Z;
            double best=double.PositiveInfinity;
            ReturnArc result=default(ReturnArc);
            double Score(double lead)
            {
                if(!Arc(lead,pe,false,out var trial)) return double.PositiveInfinity;
                var a=trial.Air.R.Unit; var b=trial.Air.Ahead;
                Miss(new ReturnState(Place(loc,a,b),Place(dir,a,b)),out double x,out double y);
                double cost=(x-reserve)*(x-reserve)+y*y;
                // Prefer the earlier pass when the difference is negligible.
                cost+=lead/Period;
                if(cost<best) { result=trial; best=cost; }
                return cost;
            }
            const double minLead=45;
            double step=Period/120;
            double min=center>0?Max(minLead,center-Period*.12):minLead;
            double max=center>0?Min(minLead+2*Period,center+Period*.12):minLead+2*Period;
            // Refine each local minimum. Comparing the grid points directly
            // can prefer a second revolution by a fraction of one sample.
            void Refine(double lo,double hi)
            {
                for(int i=0;i<22;i++)
                {
                    double a=(2*lo+hi)/3,b=(lo+2*hi)/3;
                    if(Score(a)<Score(b)) hi=b; else lo=a;
                }
            }
            double left=min,mid=min+step,prev=Score(left),current=Score(mid);
            if(prev<current) Refine(left,mid);
            while(mid<max)
            {
                double last=Min(max,mid+step),next=Score(last);
                if(current<=prev && current<=next) Refine(left,last);
                if(last==max && next<current) Refine(mid,last);
                left=mid; mid=last; prev=current; current=next;
            }
            return result;
        }
    }
}
