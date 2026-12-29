using System;

namespace SSAAvionics
{
    // A short bounce must not count as a second flight. ARM may be selected before departure.
    internal sealed class SSARolloutLogic
    {
        double air, ground, unequal;
        bool flown, touched, contact;
        internal bool Rollout { get; private set; }
        internal bool Asymmetric { get; private set; }
        internal bool AutoOut { get; private set; }
        internal bool CanRelease { get; private set; }

        // +1 auto extend, -1 retract an automatic extension during a go-around.
        internal int Step(double dt, bool landed, bool mains, double speed, double throttle,
            bool armed, bool pair, bool left, bool right)
        {
            dt = Math.Max(0, Math.Min(.1, dt));
            if (!landed && !mains && speed > 20)
            {
                air += dt;
                if (air >= 3) { flown = true; touched = false; }
            }
            else air = 0;
            bool down = flown && landed && mains;
            if (down) touched = true;
            ground = down && contact ? ground + dt : 0;
            contact = down;
            bool go = throttle > .20;
            bool retract = AutoOut && go && speed > 5;
            if (go || speed < 5 || air >= 3) AutoOut = false;
            if (speed < 5 || (go && touched)) { flown = touched = contact = false; ground = 0; }
            Rollout = touched && !go && speed >= 5;
            CanRelease = Rollout && ground >= .5 && throttle < .05 && speed > 15;
            unequal = Rollout && landed && pair && left != right ? unequal + dt : 0;
            Asymmetric = unequal >= 1.6;
            if (retract) return -1;
            if (!armed || !CanRelease) return 0;
            AutoOut = true;
            return 1;
        }

        internal void Manual() { AutoOut = false; }
    }
}
