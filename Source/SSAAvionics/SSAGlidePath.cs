using System;

namespace SSAAvionics
{
    // Metres from the green lights along the selected direction. A1 enters
    // before the 09L threshold. Only a rejected 09L takeoff can use the east stopway.
    internal static class SSAField
    {
        internal const double Threshold=2790, Extension=400, HalfWidth=60, Hold=101.05;
        internal const double West=-Threshold-Extension, East=Threshold;
        internal static bool Known(string id) => id=="SS09L" || id=="SS27R";
        internal static double First(string id) => id=="SS09L" ? -Extension : 0;
        internal static double Last(string id) => 2*Threshold+(id=="SS27R"?Extension:0);
        internal static double AsdaEnd(string id) => Last(id)+(id=="SS09L"?Extension:0);
        internal static bool OnStrip(string id,double station) => station>=First(id) && station<=Last(id);
        internal static bool Approaching(double cross,double inward, double speed) =>
            Math.Abs(cross)>HalfWidth && Math.Abs(cross)<=Hold+Math.Min(55, Math.Max(22, speed*4)) && inward>.25;
    }

    // Kerbin-fixed longitudinal section of the surveyed SSA installation.
    // d is surface arc before the GS anchor, s is distance after the green lights.
    // The Unity preview and the flight plugin use the same profile.
    internal sealed class SSAGlidePath
    {
        private const double R = 600000, X = 901.18172109, Y = 600067.45195164, Z = 1398.05133792;
        private const double Xu = .964070259676121, Xv = -.006974444800329, Xw = .265555816219008;
        private const double Yu = .265550521334822, Yv = -.001691491298250, Yw = -.964095461806554;
        private const double Zu = .007173215932951, Zv = .999974247656866, Zw = .000221350997605;
        private const double Gs = 2289.45, Light = 2291.21, Lens = 1.12, Green = SSAField.Threshold;
        private const double Near = 7000, Far = 30000, Span = Far-Near;
        private const double Rad = Math.PI/180;
        private static readonly double Slope = Math.Tan(3*Rad);
        private static readonly SSAGlidePath Westbound = new SSAGlidePath(1,77.6);
        private static readonly SSAGlidePath Eastbound = new SSAGlidePath(-1,70.7);
        private readonly double _phi, _numerator, _a, _b, _c, _alt;
        private readonly int _sign;

        internal static SSAGlidePath For(string ident, double angle, double radius)
        {
            if (Math.Abs(angle-3) > .0001 || Math.Abs(radius-R) > .1) return null;
            return ident == "SS27R" ? Westbound : ident == "SS09L" ? Eastbound : null;
        }

        private SSAGlidePath(int sign, double alt)
        {
            _sign = sign;
            _alt = alt;
            _phi = Math.Atan2(sign*X + Gs, Y);
            _numerator = Y + Lens - Slope*(sign*X + Light);
            // Quintic Hermite correction. Match height and first two derivatives
            // at the near join, vanish with both derivatives at the far join.
            _a = Beam(Near) - alt - Slope*Near;
            _b = Span*((Beam(Near+10)-Beam(Near-10))/20-Slope);
            _c = Span*Span*(Beam(Near+10)+Beam(Near-10)-2*Beam(Near))/100;
        }

        private double Beam(double d)
        {
            double phi = _phi + d/R;
            double radial = _numerator/(Math.Cos(phi)-Slope*Math.Sin(phi));
            return Math.Sqrt(radial*radial+Z*Z)-R;
        }

        internal double Height(double d)
        {
            if (d <= Near) return Beam(d);
            double line = _alt + d*Slope;
            if (d >= Far) return line;
            double t = (d-Near)/Span, q = 1-t;
            return line + q*q*q*(_a*(1+3*t+6*t*t)+_b*t*(1+3*t)+.5*_c*t*t);
        }

        internal double Gradient(double d) => (Height(d+1)-Height(d-1))*.5;
        internal double Tangent(double d) => Math.Atan(Gradient(d)*R/(R+Height(d)))/Rad;
        internal double Before(double altitude)
        {
            if (altitude >= Height(Far)) return (altitude-_alt)/Slope;
            double lo=0, hi=Far;
            for (int i=0;i<21;i++)
            {
                double mid=(lo+hi)*.5;
                if (Height(mid)<altitude) lo=mid; else hi=mid;
            }
            return (lo+hi)*.5;
        }

        // Rows of the inverse survey basis. Coordinates
        // use body-fixed lat/lon, independent of Unity floating-origin shifts.
        internal void Project(double lat, double lon, double altitude, out double d,
            out double station, out double height, out double cross)
        {
            Local(lat,lon,altitude,out double east,out height,out double north);
            d = (Math.Atan2(_sign*(east+X),height+Y)-_phi)*R;
            station = Green-_sign*east;
            cross = _sign*north;
        }

        internal static void Local(double lat,double lon,double altitude,out double east,out double height,out double north)
        {
            double r = R+altitude, flat = r*Math.Cos(lat*Rad);
            double u=flat*Math.Cos(lon*Rad), v=r*Math.Sin(lat*Rad), w=flat*Math.Sin(lon*Rad);
            double x = Xu*u + Xv*v + Xw*w;
            double y = Yu*u + Yv*v + Yw*w;
            double z = Zu*u + Zv*v + Zw*w;
            east=x-X;
            height=y-Y;
            north=z-Z;
        }

        // Transpose the orthonormal survey basis to recover the green lights
        // and the white edges on the physical deck for either landing direction.
        internal void Corner(int index, out double lat, out double lon, out double altitude)
        {
            double x = X + _sign*(index < 2 ? Green : -Green);
            double z = Z + _sign*(index == 0 || index == 3 ? -60 : 60);
            double u = Xu*x + Yu*Y + Zu*z;
            double v = Xv*x + Yv*Y + Zv*z;
            double w = Xw*x + Yw*Y + Zw*z;
            double r = Math.Sqrt(u*u + v*v + w*w);
            lat = Math.Asin(v/r)/Rad;
            lon = Math.Atan2(w,u)/Rad;
            altitude = r-R;
        }

        internal double PlaneAngle(double d) => (_phi+d/R)/Rad;
        internal bool Coastal => _sign > 0;
        internal double DeckAltitude(double d)
        {
            double radial = Y / Math.Cos(_phi + d/R);
            return Math.Sqrt(radial*radial + Z*Z) - R;
        }
        internal static double Optical(double s, double h) =>
            s < Green-Light ? Math.Atan2(h-Lens,Green-Light-s)/Rad : double.NaN;
        internal static double OnBeam(double s) => Lens+(Green-Light-s)*Slope;
    }
}
