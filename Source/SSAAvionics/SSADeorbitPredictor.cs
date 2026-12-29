using System;
using static System.Math;

namespace SSAAvionics
{
    // No Unity or KSP calls. All inputs are copied at a single UT.
    internal sealed class SSADeorbitPredictor
    {
        readonly ReturnOrbit orbit;
        readonly SSAC6Entry far;
        readonly double mass,lf,ox,mp;
        readonly SSADeorbitModel d;
        SSAC6Entry.BalancePoint cg;
        double ignition, dragScale;
        const double G0=9.80665;
        internal SSADeorbitPredictor(ReturnOrbit o, SSAC6Entry table, SSADeorbitModel display,
            double tonnes,double fuel,double oxidizer,double mono)
        {
            orbit=o; far=table; d=display; mass=tonnes; lf=fuel; ox=oxidizer; mp=mono;
        }

        // Reference cold-wall flux in kW/m² at 300 K, from this installation's
        // FlightIntegrator parameters. It does not model a part's temperature.
        static double Flux(SSAC6Entry.Air a,double v)
        {
            double w=Pow(Max(0,Min(1,(a.Mach-2)/3)),3);
            double h=Sqrt(a.Density)*((1-w)*4*(8.14+v)+w*7e-7*v*v*v);
            double shock=(1-w)*v+w*21*Pow(v,.75);
            return h*Max(0,shock-300)*.001;
        }

        static double Angle(ReturnVector a, ReturnVector b) => Atan2(a.Cross(b).Length,a.Dot(b));
        internal static double Schedule(double alpha,double mach) =>
            10+(alpha-10)*Max(0,Min(1,(mach-3)/1.5));

        ReturnVector Accel(ReturnState s,double time,double cb,double sb,
            out SSAC6Entry.Air air,out SSAC6Entry.Trim trim)
        {
            double r=s.R.Length, v=s.V.Length;
            air=far.Atmos(Min(ReturnOrbit.Edge,r-orbit.Radius),v,Max(0,time-ignition));
            double alpha=time>=ignition ? 10 : Schedule(d.Alpha,air.Mach);
            trim=far.Balance(cg,air,alpha);
            trim.Axial-=trim.Drag*(dragScale-1);
            trim.Drag*=dragScale;
            var rot=orbit.Omega;
            var vertical=s.R.Unit; var dir=s.V.Unit;
            var right=dir.Cross(vertical).Unit;
            var lift=right.Cross(dir)*cb+right*sb;
            return (dir*trim.Axial+lift*trim.Normal)*(1/cg.Mass)-vertical*(orbit.Mu/(r*r))
                -rot.Cross(s.V)*2-rot.Cross(rot.Cross(s.R));
        }


        // Midpoint integration in the rotating body frame. The two side cases
        // assume a steady bank through the glide and roll level at relight.
        string Fly(ReturnArc arc,double bank,bool record,out ReturnState end,double drag=1)
        {
            dragScale=drag;
            end=arc.Air;
            cg=far.Load(mass,lf,ox,mp,arc.Dv);
            if(cg.Mass<=0) return "INSUFFICIENT LF";
            if(cg.Mass<71 || cg.Mass>156) return "MASS OUTSIDE C6 TABLE";
            ignition=double.PositiveInfinity;
            double cb=Cos(bank*ReturnOrbit.Deg),sb=Sin(bank*ReturnOrbit.Deg);
            double track=0,prev=0,dt=1.5,lastStep=0;
            if(record) d.Mass=cg.Mass;
            for(double t=0;t<2000;t+=dt)
            {
                double h=end.R.Length-orbit.Radius;
                lastStep=dt;
                if(h<23500) dt=.5;
                if(h<14000) return "BELOW 14 KM GRID";
                if(h>70000.01) return "SKIP ABOVE 70 KM";
                if(d.Power && h<=22000 && double.IsInfinity(ignition))
                {
                    ignition=t; cb=1; sb=0;
                    if(record) { d.AirUT=d.InterfaceUT+t; d.AirLat=end.R.Lat; d.AirLon=end.R.Lon; }
                }
                var a=Accel(end,t,cb,sb,out var air,out var trim);
                if(!(air.Mach>=2 && air.Mach<=7.75)) return "MACH OUTSIDE C6 GRID";
                if(Abs(trim.Residual)>1) return "PITCH TRIM LIMIT";
                double v=end.V.Length;
                bool stop=d.Power ? t>=ignition && end.R.Dot(end.V)>=0 && trim.Thrust>trim.Drag
                                  : air.Mach<=2.5;
                if(record)
                {
                    double flux=Flux(air,v);
                    if(flux>d.PeakFlux)
                    {
                        d.PeakFlux=flux; d.FluxAltitude=h*.001; d.FluxTime=t;
                    }
                    d.PeakQ=Max(d.PeakQ,air.Q);
                    d.PeakG=Max(d.PeakG,Abs(trim.Normal)/(cg.Mass*G0));
                    d.Lift=Max(d.Lift,trim.Normal);
                    d.Drag=Max(d.Drag,trim.Drag);
                    if(t>0) d.HeatLoad+=(prev+flux)*lastStep*.0005;
                    prev=flux;
                    if((t%9==0 || stop) && d.Count<SSADeorbitModel.MaxSamples)
                    {
                        d.Heights[d.Count]=(float)(h*.001);
                        d.Fluxes[d.Count++]=(float)flux;
                    }
                    if(stop)
                    {
                        d.EndUT=d.InterfaceUT+t; d.Range=track; d.EndMach=air.Mach;
                        d.Alt=h*.001; d.EndLat=end.R.Lat; d.EndLon=end.R.Lon;
                        orbit.Miss(end,out d.Along,out d.Right);
                        d.ToField=Angle(end.R,orbit.Target)*orbit.Radius*.001;
                        d.Turn=orbit.Turn(end);
                        Energy(end,air.Mach);
                    }
                }
                if(stop) return null;
                if(t>ignition+60) return "NO LEVEL RECOVERY";
                var mid=new ReturnState(end.R+end.V*(dt*.5),end.V+a*(dt*.5));
                var accel=Accel(mid,t+dt*.5,cb,sb,out _,out _);
                if(record) track+=mid.R.Cross(mid.V).Length/mid.R.Dot(mid.R)*orbit.Radius*dt*.001;
                end=new ReturnState(end.R+mid.V*dt,end.V+accel*dt);
            }
            return "ENTRY TIMEOUT";
        }

        // Mechanical energy per unit weight, relative to runway approach.
        // Piecewise C6 clean L/D from trim samples. 70% is a sensitivity case,
        // not a guarantee. Allocate high-speed energy to the supersonic band.
        void Energy(ReturnState end,double mach)
        {
            double h=Max(0,end.R.Length-orbit.Radius-71),v=end.V.Length;
            double potential=orbit.Mu*(1/(orbit.Radius+71)-1/end.R.Length)/G0;
            double finalSpeed=110*Sqrt(cg.Mass/80);
            double kinetic=Max(0,(v*v-finalSpeed*finalSpeed)/(2*G0));
            double sub=Min(kinetic,Max(0,(300*300-finalSpeed*finalSpeed)/(2*G0)));
            double ld=Min(10.1,Max(8.6,10.1-.028*(cg.Mass-80)));
            double fast=mach>=2 ? 2.55 : 3.2;
            d.EnergyKm=(Max(0,potential)+kinetic)*.001;
            // At M2.5 spend altitude in the transonic segment until ~8 km.
            double lowHeight=Min(h,8000);
            d.GlideHigh=((kinetic-sub)*fast+Max(0,h-lowHeight)*3.2+(sub+lowHeight)*ld)*.001;
            d.GlideLow=.70*d.GlideHigh;
        }

        public void Predict(double fixedLead=-1)
        {
            var now=orbit.Now;
            double height=now.R.Length-orbit.Radius;
            d.Epoch=orbit.Epoch;
            d.CurrentKm=height*.001;
            d.Remaining=Angle(now.R,orbit.Target)*orbit.Radius*.001;
            d.ActualPe=orbit.Pe*.001;
            d.Live=height<=70000;
            d.Coast=!d.Live && orbit.Pe<70000;
            double pe=d.Pe*1000;
            ReturnArc arc;
            if(d.Live)
            {
                if(height<14000 || d.Mach<2.5)
                {
                    cg=far.Load(mass,lf,ox,mp,0);
                    if(cg.Mass>0 && height>100 && d.Mach>0 && d.Mach<2.5)
                    {
                        d.Low=true; d.Mass=cg.Mass; d.ToField=d.Remaining;
                        Energy(now,d.Mach); orbit.Miss(now,out d.Along,out d.Right);
                        d.Turn=orbit.Turn(now);
                    }
                    d.Message="BELOW ENTRY PROFILE"; return;
                }
                arc=new ReturnArc {Air=now,Pe=orbit.Pe};
            }
            else
            {
                if(!(orbit.Ecc<.95 && orbit.Period>0)) { d.Message="BOUND ORBIT REQUIRED"; return; }
                if(!d.Coast && (orbit.Ecc>.08 || orbit.Pe>300000))
                { d.Message="USE LOW KERBIN ORBIT"; return; }
                if(!orbit.Arc(d.Coast?0:Max(0,fixedLead),pe,d.Coast,out arc))
                { d.Message="NO DESCENDING INTERFACE"; return; }
                if(!d.Coast && fixedLead<0)
                {
                    for(int i=0;i<4;i++)
                    {
                        string error=Fly(arc,0,false,out var guess);
                        if(error!=null) { d.Message=error; return; }
                        var next=orbit.Search(pe,d.Reserve,arc.Air,guess,i==0?0:arc.Lead);
                        if(next.Lead==0) { d.Message="NO WINDOW"; return; }
                        double change=Abs(arc.Lead-next.Lead);
                        arc=next;
                        if(change<.08 || orbit.Ecc<1e-5 && Abs(now.R.Cross(now.V).Unit.Z)>.999999) break;
                    }
                }
            }
            d.BurnUT=orbit.Epoch+arc.Lead; d.Dv=arc.Dv;
            d.BurnSeconds=far.BurnSeconds(mass,arc.Dv);
            d.BurnLat=arc.Burn.Lat; d.BurnLon=arc.Burn.Lon;
            d.InterfaceUT=d.BurnUT+arc.Coast;
            d.EntryLat=arc.Air.R.Lat; d.EntryLon=arc.Air.R.Lon;
            d.EntrySpeed=arc.Air.V.Length; d.StartKm=(arc.Air.R.Length-orbit.Radius)*.001;
            d.Gamma=Asin(arc.Air.V.Unit.Dot(arc.Air.R.Unit))/ReturnOrbit.Deg;
            string fail=Fly(arc,0,true,out var end);
            if(fail!=null) { d.Message=fail; return; }
            d.Gap=d.Along-d.Reserve;
            d.Goal=d.Power && height<=22000 ? 10 : Schedule(d.Alpha,d.Mach);
            if(Fly(arc,-25,false,out var left)==null && Fly(arc,25,false,out var right)==null)
            {
                var lateral=end.Ahead.Cross(end.R.Unit);
                double Offset(ReturnState x) => orbit.Radius*.001*Asin(Max(-1,Min(1,x.R.Unit.Dot(lateral))));
                d.LeftReach=Max(0,-Offset(left)); d.RightReach=Max(0,Offset(right)); d.Wings=true;
            }
            // Replay both drag perturbations without moving the selected burn.
            // These are sensitivity cases, not confidence bounds.
            if(Fly(arc,0,false,out var lo,1.05)==null && Fly(arc,0,false,out var hi,.95)==null)
            {
                var u=end.R.Unit;
                var forward=end.Ahead;
                double Extra(ReturnState x) => orbit.Radius*.001*Atan2(x.R.Dot(forward),x.R.Dot(u));
                d.ShortKm=Min(Extra(lo),Extra(hi)); d.LongKm=Max(Extra(lo),Extra(hi));
                d.Band=true;
            }
            d.Ready=true;
        }
    }
}
