using System;

namespace SSAAvionics
{
    internal static class SSABrakeTargets
    {
        internal static readonly double[] Rates = {0, 0, 1.2, 1.5, 2.2, 4.3};
    }

    // Display and flight share the same SI units and the measured C6 lookup table.
    internal sealed class SSAEfbPerf
    {
        // C6 approach reference speeds for each payload.
        static readonly double[] Weight = { 75.809, 79.978, 84.147, 88.316, 104.395 };
        static readonly double[] Balance = { -12.0078, -11.9344, -11.8683, -11.8084, -11.4767 };
        static readonly int[,] Ref = { {101,99,97,98}, {104,102,100,101}, {107,105,103,104},
                                      {110,108,106,107}, {122,119,117,119} };
        internal static readonly string[] BrakeLabels = {"RTO","OFF","1","2","3","MAX"};
        internal double Length => SSAField.Last(Runway);
        internal double From => SSAField.First(Runway);
        internal bool C6, Kerbin, OnDeck, Ground, Rollout, Managed, Armed, Spoilers, Asym, Brakes, Engaged, Disarm;
        internal int ActualFlap, ActualBrake, Stored, Engines;
        internal double Mass, Cg, Twr, Station, Gs, Ias, Pitch, Bank, Height, HeadingError;
        internal string Runway, Left = "-", Right = "-", Center = "-";
        internal bool Field => Kerbin && SSAField.Known(Runway);
        internal bool Profile => C6 && Kerbin;
        internal bool TakeoffData => Profile && Mass >= 150 && Mass <= 155.3 && Math.Abs(Cg + 11.274) <= .2;
        internal int Vr(int flap) => TakeoffData ? (int)Math.Ceiling((flap == 0 ? 134.71 : 133.88) * Math.Sqrt(Mass / 155.2)) : 0;
        // Same three airbreathers and field conditions as the two logged departures.
        internal double TakeoffRun(int flap) => TakeoffData && Field ?
            (flap == 0 ? 2496.24 : 2518.77) * Math.Pow(Mass / 155.2, 2) : double.NaN;

        internal int Vref(int flap)
        {
            if (!Profile || !(Mass >= Weight[0]-.05 && Mass <= Weight[4]+.05) || flap < 0 || flap > 3) return 0;
            int i=1;
            while (i<4 && Mass>Weight[i]) i++;
            double t = Math.Min(1,Math.Max(0,(Mass-Weight[i-1])/(Weight[i]-Weight[i-1])));
            double trim = Balance[i-1] + t*(Balance[i]-Balance[i-1]);
            if (!(Math.Abs(Cg-trim) <= .20)) return 0;
            return (int)Math.Ceiling(Ref[i-1,flap] + t*(Ref[i,flap]-Ref[i-1,flap]) - 1e-6);
        }
        internal int Vapp(int flap) { int v=Vref(flap); return v==0 ? 0 : v+5; }
        internal bool CanSend(int flap, int manual, int shown)
        {
            return !Managed && !Rollout && shown >= 40 && shown <= 1200 &&
                shown == (manual > 0 ? manual : Vapp(flap));
        }
        // Test estimate. Fractional IAS loss on the single full-flap approach was 11.2%.
        internal double TouchIas(int flap, int app) => Vref(flap)>0 && app>=Vref(flap) &&
            app<=Vref(flap)+20 ? Math.Max(.89*app,.90*Vref(flap)) : double.NaN;
        internal double End(int brake, double td)
        {
            if (!Field || !Profile || brake<2 || brake>5 || (!Rollout && double.IsNaN(td))) return double.NaN;
            if (Rollout && (!OnDeck || Disarm || !Engaged)) return double.NaN;
            // 27R measured IAS/GS at touchdown. Both SSA thresholds are near 75 m MSL.
            double speed=Rollout ? Gs : td/.9165;
            double start=Rollout ? Station : 500;
            double delay=Rollout && Engaged ? 0 : 2.2;
            return start + speed*delay + speed*speed/(2*SSABrakeTargets.Rates[brake]);
        }
        internal int Recommend(double td)
        {
            if (!Brakes || Rollout) return 0;
            for(int k=2;k<=5;k++) if (End(k,td) <= Length*.85) return k;
            return 0;
        }

        // Geometric screen, 0.20 m assumed suspension compression, worst of both sides.
        internal double PitchLimit()
        {
            if(!Profile || Height>25 || !(Math.Abs(Bank)<=5)) return double.NaN;
            double b=Math.Abs(Bank);
            return b<=1 ? 14.32-.85*b : b<=3 ? 13.47-1.365*(b-1) : 10.74-1.60*(b-3);
        }
    }
}
