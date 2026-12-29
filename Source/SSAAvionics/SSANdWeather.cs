using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
using static SSAAvionics.SSADisplayStyle;

namespace SSAAvionics
{
    // Values are relative simulated returns, never calibrated precipitation or dBZ.
    internal sealed class SSAWxVolume
    {
        internal delegate float Probe(double lat,double lon,double alt,out float type);
        internal Probe Sample;
        internal double Bottom,Top;
        internal string Name;
        internal float[] Weights;

        // Resolve by the configured type name. In particular the default EVE
        // particle density of an ordinary cloud is not evidence of rainfall.
        internal static float Weight(string layer,string type)
        {
            string t=(type??"").Trim().ToLowerInvariant();
            if (t.Contains("fog") || t.Contains("mist")) return 0;
            if (t.Contains("thunder") || t.Contains("storm")) return 1.35f;
            if (t.Contains("rain")) return .78f;
            if (t.Contains("snow")) return .32f;
            if (layer.IndexOf("cumulonimbus",StringComparison.OrdinalIgnoreCase)>=0)
                return t=="core" ? 1.1f : t=="edge" ? .4f : 0;
            return 0;
        }

        internal float Return(float coverage,float type)
        {
            if (!(coverage>=0 && coverage<=4 && type>=0 && type<=1))
                throw new InvalidOperationException("Invalid EVE weather sample");
            float p=type*(Weights.Length-1);
            int i=(int)p;
            float a=Weights[i],b=Weights[Math.Min(i+1,Weights.Length-1)];
            return coverage*(a+(b-a)*(p-i));
        }
    }

    // One sector per vessel side, shared by the DU and its tablet mirror.
    internal sealed class SSANdWeather
    {
        private const int Rays=60, Gates=48;
        private const double Rad=Math.PI/180, HalfBeam=1.8;
        private static class Colors
        {
            internal static readonly Color[] Palette={ Color.clear, Rgb(0,126,54), Rgb(230,184,12), Rgb(221,43,28), Rgb(187,24,169) };
        }
        private sealed class Ray
        {
            internal readonly float[] Cells=new float[Gates];
            internal double Lat,Lon,Alt,Time,Tilt;
            internal float Bearing;
            internal bool Valid;
        }
        private Ray[] _rays;
        private Ray _pending;
        private SSANdPlot _projection;
        private int _ray,_gate,_lastFrame=-1,_generation=-1,_hits,_calls;
        private double _radius,_range,_next,_last=-100,_started,_alt,_lat,_lon;
        private bool _enabled,_complete,_partial,_limited;
        private float _heading;
        internal int Mode,TiltHalf,Gain;
        internal double Tilt { get; private set; }
        internal bool Failed { get; private set; }
        internal bool FullSweep => _complete;
        internal int Sweeps { get; private set; }
        internal int Hits { get; private set; }
        internal int Calls { get; private set; }
        internal double Seconds { get; private set; }
        internal double PeakMs { get; private set; }
        private double _peakMs;
        internal bool Enabled
        {
            get => _enabled;
            set { if (value!=_enabled) { _enabled=value; Invalidate(); } }
        }

        internal void Key(int key)
        {
            if (!Enabled) return;
            if (key==4)
            {
                if (Mode==0) TiltHalf=(int)Math.Round(Tilt*2);
                Mode=(Mode+1)%3;
                if (Mode==0) Invalidate();
            }
            else if (key==5 || key==6)
            {
                int step=key==5 ? -1 : 1;
                if (Mode==2) Gain=Math.Max(-2,Math.Min(2,Gain+step));
                else
                {
                    if (Mode==0) TiltHalf=(int)Math.Round(Tilt*2);
                    Mode=1;
                    TiltHalf=Math.Max(-30,Math.Min(30,TiltHalf+step));
                    Invalidate();
                }
            }
        }

        internal void Invalidate()
        {
            _complete=_partial=false; _ray=_gate=_calls=_hits=0; _lastFrame=-1; _last=-100;
            if (_rays!=null) foreach (var r in _rays) r.Valid=false;
        }
        internal void Fail() { Invalidate(); Failed=true; }

        private static double AutoTilt(double height,double radius,double km)
        {
            double target=radius+950;
            double limit=Math.Acos(radius/(radius+height))+Math.Acos(radius/target);
            double angle=Math.Min(.6*km*1000/radius,.85*limit);
            return Math.Max(-15,Math.Min(15,Math.Atan2(target*Math.Cos(angle)-radius-height,
                target*Math.Sin(angle))/Rad));
        }

        // Intersect a finite-width beam with a spherical cloud shell at the
        // requested surface range. Beyond the horizon, exclude planet-crossing rays.
        internal static bool Beam(double radius,double altitude,double distance,double tilt,
            out double bottom,out double centre,out double top)
        {
            double arc=distance/radius, r=radius+altitude;
            double horizon=Math.Acos(radius/r);
            double lo=(tilt-HalfBeam)*Rad, mid=tilt*Rad, hi=(tilt+HalfBeam)*Rad;
            if (arc>horizon) lo=Math.Max(lo,-horizon);
            bottom=centre=top=0;
            if (lo>hi || arc+hi>=Math.PI*.5) return false;
            mid=Math.Max(lo,mid);
            double Height(double a) => r*Math.Cos(a)/Math.Cos(arc+a)-radius;
            bottom=Math.Max(0,Height(lo)); centre=Height(mid); top=Height(hi);
            return top>bottom;
        }

        internal static int Band(float strength,int gain)
        {
            float level=strength*(gain==-2 ? .5f : gain==-1 ? .72f : gain==1 ? 1.4f : gain==2 ? 2f : 1f);
            return level<.035f ? 0 : level<.27f ? 1 : level<.56f ? 2 : level<.90f ? 3 : 4;
        }

        private float Sample(IList<SSAWxVolume> layers)
        {
            double km=(_gate+.5)*_range/Gates;
            if (!Beam(_radius,_pending.Alt,km*1000,_pending.Tilt,out double lo,out double mid,out double hi)) return 0;
            double lat=0,lon=0;
            bool located=false;
            float peak=0;
            for (int i=0;i<layers.Count;i++)
            {
                var layer=layers[i];
                double a=Math.Max(lo,layer.Bottom),b=Math.Min(hi,layer.Top);
                if (a>=b) continue;
                if (!located)
                {
                    SSANdPlot.Destination(_pending.Lat,_pending.Lon,_pending.Bearing,km,_radius*.001,out lat,out lon);
                    lon=SSANdNav.Normalize180(lon);
                    located=true;
                }
                double margin=.18*(b-a);
                double height=Math.Max(a+margin,Math.Min(b-margin,mid));
                float coverage=layer.Sample(lat,lon,height,out float type);
                _calls++;
                peak=Math.Max(peak,layer.Return(coverage,type));
            }
            return peak;
        }

        internal void Update(SSANdNavInput n,IList<SSAWxVolume> layers,int generation,int frame,double now,double budgetMs)
        {
            if (!Enabled || frame==_lastFrame) return;
            if (layers==null || layers.Count==0 || !(n.RangeKm>0 && n.BodyKm>0 && n.AltM>=-1000))
            { Fail(); return; }
            if (_rays==null)
            {
                _rays=new Ray[Rays]; _pending=new Ray(); _projection=new SSANdPlot();
                for (int i=0;i<Rays;i++) _rays[i]=new Ray();
            }
            double height=Math.Max(0,n.AltM),km=Math.Min(160,n.RangeKm);
            double radius=n.BodyKm*1000;
            Tilt=Mode==0 ? AutoTilt(height,radius,km) : TiltHalf*.5;
            _limited=n.RangeKm>km;
            if (_generation!=generation || _range!=km || _radius!=radius || now-_last>2 ||
                SSANdPlot.DistanceKm(_lat,_lon,n.Lat,n.Lon,n.BodyKm)>.35*km ||
                Math.Abs(_alt-height)>900 || Math.Abs(Mathf.DeltaAngle(_heading,n.Heading))>28)
            {
                Invalidate();
                _generation=generation; _range=km; _radius=radius; _heading=n.Heading; _alt=height;
                _next=now; _started=now; _peakMs=0;
            }
            _lat=n.Lat; _lon=n.Lon; _last=now; _lastFrame=frame; Failed=false;
            if (now<_next) return;
            long start=Stopwatch.GetTimestamp();
            // Rate limit even when rendered by several monitors. Commit only
            // complete rays, retaining the previous scan during partial work.
            for (int work=0;work<144 && now>=_next;work++)
            {
                if (_gate==0)
                {
                    _pending.Lat=n.Lat; _pending.Lon=n.Lon; _pending.Tilt=Tilt; _pending.Alt=height;
                    _pending.Bearing=n.Heading-59+2*_ray;
                }
                float echo=Sample(layers);
                _pending.Cells[_gate++]=echo;
                if (echo>=.035f) _hits++;
                double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
                _peakMs=Math.Max(_peakMs,ms);
                if (_gate==Gates)
                {
                    _pending.Valid=true; _pending.Time=now;
                    var old=_rays[_ray]; _rays[_ray]=_pending; _pending=old;
                    _gate=0; _next=Math.Max(now-.12,_next+.05);
                    if (++_ray==Rays)
                    {
                        _complete=true; _ray=0; Sweeps++;
                        Seconds=now-_started; Hits=_hits; Calls=_calls; PeakMs=_peakMs;
                        _hits=_calls=0; _peakMs=0; _started=now;
                    }
                }
                if (ms>=budgetMs) break;
            }
        }

        internal void Draw(SSAGlCanvas c,SSANdModel m,SSANdNavInput n)
        {
            if (Failed || _rays==null) return;
            var a=m.MapAnchor;
            float ppk=(float)(m.MapRadius/n.RangeKm), step=(float)(_range*ppk/Gates);
            _projection.BeginNav(n.Lat,n.Lon,m.Up,ppk,a,n.BodyKm);
            c.Clip(0,0,SSANdLayout.W,m.MapBottom);
            _partial=false;
            foreach (Ray ray in _rays)
            {
                if (!ray.Valid || _last-ray.Time>10) { _partial=true; continue; }
                Vector2 origin=_projection.Project(ray.Lat,ray.Lon);
                if ((origin-a).sqrMagnitude>m.MapRadius*m.MapRadius*.25f) { _partial=true; continue; }
                float direction=ray.Bearing-m.Up-90;
                var left=SSAGlCanvas.Polar(Vector2.zero,step,direction-1.03f);
                var right=SSAGlCanvas.Polar(Vector2.zero,step,direction+1.03f);
                for (int i=0;i<Gates;)
                {
                    int band=Band(ray.Cells[i],Gain),end=i+1;
                    if (band==0) { i++; continue; }
                    while (end<Gates && band==Band(ray.Cells[end],Gain)) end++;
                    Vector2 p=origin+left*i, q=origin+right*i;
                    Vector2 u=origin+left*end, v=origin+right*end;
                    c.Triangle(p,q,v,Colors.Palette[band]); c.Triangle(p,v,u,Colors.Palette[band]);
                    i=end;
                }
            }
            var beam=SSAGlCanvas.Polar(a,step*Gates,n.Heading-m.Up-150+2*_ray);
            c.Line(a,beam,Rgb(39,85,83),1.5f);
            c.ResetClip();
        }

        internal void Annunciate(SSAGlCanvas c, float y)
        {
            string label=Failed ? "WXR INOP" : !_complete ? "WX SCAN" : _partial ? "WX DATA" :
                Calls==0 ? "WX NO BEAM" : _limited ? "WX 160 KM" : "WX SIM";
            c.Text(20,y,label,23,Failed || _complete && (_partial || Calls==0) ? Amber : !_complete ? Cyan : Green);
            string info=string.Format(CultureInfo.InvariantCulture,"{0} {1:+0.0;-0.0;0.0}°   G {2:+0;-0;0}",
                Mode==0 ? "AUTO" : "TILT",Tilt,Gain);
            c.Text(180,y,info,22,Cyan);
        }

        internal void Keys(SSAGlCanvas c)
        {
            Softkey(c,3,Mode==0 ? "WX AUTO" : Mode==1 ? "WX TILT" : "WX GAIN");
            Softkey(c,4,Mode==2 ? "GAIN -" : "TILT -");
            Softkey(c,5,Mode==2 ? "GAIN +" : "TILT +");
        }
    }
}
