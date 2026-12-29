using System;

namespace SSAAvionics
{
    // Runway-normal speeds are positive down. Only the final command is expressed
    // in the local horizon frame used by AtmosphereAutopilot.
    internal sealed class SSAFlare
    {
        private const double Rad = Math.PI/180, Touch = 1.55, Accel = .85;
        internal double Dt = .02, IdleLag, Power, SpeedMargin, IasTrend, Stall;
        internal bool GearDown = true;
        internal double Trigger, Command = double.NaN;
        internal bool EarlyIdle, Active;
        internal string Advisory;
        private double _sink, _lastPitch, _pitchRate, _trim;
        private bool _tracking;

        private static double Limit(double x, double min, double max) => Math.Max(min, Math.Min(max,x));

        internal void Reset()
        {
            _tracking = Active = EarlyIdle = false;
            _trim = 0;
            Trigger = Command = double.NaN;
            Advisory = null;
        }

        internal void Guide(SSARunwayGuidance r, double vs, double pitch, bool flaring)
        {
            double d = r.AlongTrackKm*1000, speed = Math.Max(1,r.ForwardSpeed);
            double h = r.WheelsHeight, plane = r.Profile.PlaneAngle(d);
            double dt = Limit(Dt,.001,.1);
            // A short filter rejects a single contact/physics spike. Do not
            // restart the flare or chase the needle when passing the GS station.
            if (!_tracking)
            {
                _sink=r.DeckSink;
                _lastPitch=pitch;
                _pitchRate=0;
                _tracking=true;
            }
            _pitchRate += (pitch-_lastPitch-dt*_pitchRate)/(.25+dt);
            _lastPitch=pitch;
            _sink += (r.DeckSink-_sink)*dt/(.32+dt);
            double nominal = speed*Math.Tan(3*Rad);
            double w = Limit(.75*_sink+.25*nominal, 2, 12);
            // A static wheel calibration includes strut compression. On the
            // recorded 27R landing first contact preceded that height by 1.7 m.
            const double contactMargin = 1.8;
            if (!flaring) Trigger = Limit((w*w-Touch*Touch)/(2*Accel)+w+contactMargin, 9, 70);
            bool final = d < 2300 && d > -100 && speed > 30 && Math.Abs(r.CrossTrackKm)<.06;
            bool low = final && h <= Trigger && _sink > .4;
            Active = flaring || low;
            double lag = Limit(IdleLag,0,8);
            double idleTime = Limit(1.3 + lag*1.55 + .7*Power + Limit(SpeedMargin*.08,-1,1),1.2,9);
            double untilContact = Math.Max(0,h-Trigger)/w + 2*Math.Min(Trigger,Math.Max(0,h))/(w+Touch);
            bool losingEnergy = SpeedMargin < -5 || (SpeedMargin < 0 && IasTrend < -1.5) || Stall > .45;
            EarlyIdle = (final || Active) && GearDown && _sink > .4 &&
                (untilContact <= idleTime && !losingEnergy || Active && h<=4 && Stall<.45);
            Advisory = null;
            if (d < 10000 && !GearDown) Advisory="CHECK GEAR";
            else if (d < 1800 && (!r.GroundMeasured && !r.EyeKnown || h < -2)) Advisory="CHECK HEIGHT";
            else if (d < 5000 && losingEnergy && (!Active || Stall>.45)) Advisory="LOW ENERGY";
            else if (d < 5000 && SpeedMargin > 12) Advisory="TOO FAST";
            else if (d < 3000 && (_sink>nominal+2.5 || nominal>10.5 || Math.Abs(r.CrossTrackKm)>.06))
                Advisory="UNSTABLE";
            else if (d < 2300 && !Active && Math.Abs(r.GsDeviationDots)>1.2) Advisory="CHECK PATH";
            if (!Active)
            {
                // Control design-eye height in metres. A dot represents tens
                // of metres outside the FAF and shrinks rapidly near the lights.
                double error = r.PathError;
                double rate = vs + speed*Math.Tan(r.TargetAngle*Rad);
                if (Math.Abs(error)<20 && Math.Abs(rate)<3)
                    _trim = Limit(_trim + .006*error*dt, -1.6, 1.6);
                double lead = r.Profile.Tangent(d - r.EyeForward - 2.5*speed);
                double correction = Math.Atan2(.15*error + .65*rate + _trim,speed)/Rad;
                Command = -lead - Limit(correction,-3,3);
                return;
            }

            // Reduce runway-normal sink at constant acceleration. Lead the
            // response while still descending fast, taper out before ballooning.
            double goal = Math.Sqrt(Touch*Touch + 2*Accel*Math.Max(0,h-contactMargin));
            double floor = Limit(Touch-1.8*(_sink-Touch), -2.3, Touch);
            double gain = _sink < goal ? 4.5 : 2.2;
            double wanted = Limit(goal - 2.8*Accel - gain*(_sink-goal) + _trim, floor, Math.Max(Touch,_sink));
            double angle = -plane-Math.Atan2(wanted,speed)/Rad;
            if (pitch+Math.Max(0,_pitchRate)*.7 > 11 || Stall > .45)
            {
                angle = Math.Min(angle,Math.Atan2(vs,speed)/Rad);
                Advisory = "CHECK PITCH";
            }
            double previous = double.IsNaN(Command) ? Math.Atan2(vs,speed)/Rad : Command;
            Command = Limit(angle,previous-1.6*dt,previous+2.2*dt);
        }
    }
}
