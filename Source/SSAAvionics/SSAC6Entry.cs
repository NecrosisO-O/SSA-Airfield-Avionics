using System;
using System.IO;
using System.IO.Compression;
using static System.Math;

namespace SSAAvionics
{
// C6 power-off and air-breathing branch of the ascent model.
// Read the frozen SPH/FAR measurements once, only when the return page is used.
internal sealed class SSAC6Entry
{
    public struct Air { public double Mach, Q, Density, T, S; }
    public struct Trim { public double Axial, Normal, Drag, Thrust, Residual; }
    public struct BalancePoint { public double Mass,Y,Z; }
    const double Deg=PI/180;
    readonly double[] a, gas, jets, mesh, tanks;
    static double Clamp(double x,double lo,double hi) => Min(hi,Max(lo,x));
    static int Clamp(int x,int lo,int hi) => Min(hi,Max(lo,x));
    public SSAC6Entry()
    {
        using(var raw=typeof(SSAC6Entry).Assembly.GetManifestResourceStream("SSAAvionics.C6.Entry"))
        using(var input=new GZipStream(raw,CompressionMode.Decompress))
        using(var f=new BinaryReader(input))
        {
            double[] Read(int n) {
                var d=new double[n];
                for(int i=0;i<n;i++) d[i]=f.ReadDouble();
                return d;
            }
            if(new string(f.ReadChars(8))!="SSA6FAR1") throw new InvalidDataException();
            a=Read(28); gas=Read(112*4); jets=Read(37*36*2); mesh=Read(24*37*41*5);
            tanks=Read(12);
            if(a[1]!=600000 || input.ReadByte()!=-1) throw new InvalidDataException();
        }
    }

    // Project observed tank fractions onto the measured tank groups. The impulse
    // uses the centre engine alone, as for circularization. Keep actual mass.
    public double BurnSeconds(double mass,double dv) => mass*(1-Exp(-dv*a[11]/a[16]))/a[11];
    public BalancePoint Load(double mass, double lf, double ox, double mp, double dv)
    {
        double burn=mass*(1-Exp(-dv*a[11]/a[16]));
        double y=a[2]*a[3], z=a[2]*a[4], m=a[2];
        for(int i=0;i<12;i+=4)
        {
            double w=tanks[i+1]*(i==0?lf:i==4?ox:mp);
            if(i==0) w-=burn;
            if(w<0) return default(BalancePoint);
            double d=w-tanks[i];
            m+=d;
            y+=d*tanks[i+2];
            z+=d*tanks[i+3];
        }
        return new BalancePoint {Mass=mass-burn, Y=y/m, Z=z/m};
    }

    static double Mix(double x, double y, double w) => x+w*(y-x);
    static int Cell(double x, int last, out double f)
    {
        int i=Clamp((int)x,0,last-1);
        f=Clamp(x-i,0,1);
        return i;
    }
    public Air Atmos(double h, double v, double seconds)
    {
        int i=Cell((h-14000)/500,111,out double x);
        double G(int c)=>Mix(gas[4*i+c],gas[4*i+4+c],x);
        double density=G(0)*(h>69500?(70000-h)/500:1);
        double sound=G(1), mach=v/sound;
        double Jet(int c)
        {
            if (h>=32000 || mach>5.5) return 0;
            int j=Cell((mach-2)*10,35,out double y), k=2*(36*i+j)+c;
            double flow=Mix(Mix(jets[k],jets[k+2],y),Mix(jets[k+72],jets[k+74],y),x);
            return flow>=.07 ? flow : 0;
        }
        return new Air { Mach=mach, Q=.0005*density*v*v, Density=density,
            T=a[14]*Jet(0)*(1-Exp(-.2*seconds)), S=a[20]*Jet(1)*(1-Exp(-.1*seconds)) };
    }

    // FAR gives forces per kPa at fixed incidence and pitch input. Interpolate
    // the moment about the moving CG in the plane of three SPH balance points.
    // One shared control input drives the elevons, gimbals and enabled wheels.
    public Trim Balance(BalancePoint cg, Air air, double alpha)
    {
        const double wheel=72;
        double y=cg.Y, z=cg.Z;
        double y1=a[24]-a[22], y2=a[26]-a[22], z1=a[25]-a[23], z2=a[27]-a[23];
        double det=y1*z2-y2*z1;
        double f1=((y-a[22])*z2-(z-a[23])*y2)/det, f2=(y1*(z-a[23])-z1*(y-a[22]))/det;
        int mi=Cell((air.Mach-2)*4,23,out double fm), ai=Cell(alpha+8,36,out double fa);
        double t=air.T, j=air.S;
        double ang=alpha*Deg, ca=Cos(ang), sa=Sin(ang);
        double u=0,L=0,D=0,X=0,N=0,M=0;
        // Iterate on moment, retaining the local slope between control knots.
        for (int iter=0; iter<7; ++iter)
        {
            int ui=Cell((u+1)*20,40,out double fu);
            const int da=41*5, dm=37*da;
            int p=mi*dm+ai*da+ui*5;
            double Read(int k)=>Mix(Mix(mesh[k],mesh[k+da],fa),Mix(mesh[k+dm],mesh[k+dm+da],fa),fm);
            double Moment(int k)=>Read(k+2)+f1*Read(k+3)+f2*Read(k+4);
            double m0=Moment(p), m1=Moment(p+5);
            double main=3*u*Deg, side=4.5*u*Deg;
            double tx=t*Cos(main), sx=j*Cos(side);
            X=tx+sx;
            N=-t*Sin(main)-j*Sin(side);
            double tm=y*X+t*Sin(main)*(z-a[17])+j*Sin(side)*(z-a[21]);
            M=air.Q*Mix(m0,m1,fu)+tm+wheel*u;
            double slope=air.Q*(m1-m0)*20+wheel+Deg*(3*tx*(z-a[17])+4.5*sx*(z-a[21]));
            double next=Clamp(u-M/Max(1,slope),-1,1);
            if (Abs(M)<.0005 || iter==6 || Abs(next-u)<1e-7)
            {
                L=air.Q*Mix(Read(p),Read(p+5),fu);
                D=air.Q*Mix(Read(p+1),Read(p+6),fu);
                break;
            }
            u=next;
        }
        return new Trim { Axial=X*ca-N*sa-D, Normal=X*sa+N*ca+L,
            Drag=D, Thrust=j+t, Residual=M };
    }
}
}
