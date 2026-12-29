using System;

namespace SSAAvionics
{
    internal enum SSAChuteOrder { None, Release, Jettison }

    /// <summary>
    /// When the drag chutes open and when they go. Plain numbers in, one order out, so recorded
    /// flights can be played through it. RealChute's own release on ground contact does not look at the throttle; the ship of
    /// 2026-12-25 lost 31 m/s to it when the wheels touched again seven seconds after lift-off at full thrust.
    /// </summary>
    internal sealed class SSADragChuteLogic
    {
        /// <summary>Slowest release: below this speed the canopy would be dropped again at once.</summary>
        internal const double ReleaseSpeed = 40;
        /// <summary>End of the drag run: 30 m/s is about 58 kt (Space Shuttle: 60 +- 20 kt).</summary>
        internal const double DropSpeed = 30;
        internal const double Idle = .05, GoAround = .20;
        private const double Hold = 5, Note = 10;

        double _air, _warn, _note;
        bool _wasOut, _ours, _spent;

        /// <summary>A canopy is out where it must not be: airborne, or against advancing thrust. Held for five seconds.</summary>
        internal bool Warning => _warn > 0;
        /// <summary>The chutes were dropped by a go-around or at the end of the roll during the last ten seconds.</summary>
        internal bool Dropped => _note > 0;

        /// <summary>DEPLOY key: rolling on the main wheels at idle (or in reverse), landing or rejected take-off alike.</summary>
        internal static bool Allowed(bool landed, bool mains, double speed, double throttle, bool reverse) =>
            landed && mains && speed > ReleaseSpeed && (throttle < Idle || reverse);

        /// <param name="rollout">touched down after a flight, on the main wheels for half a second, thrust at idle (SSARolloutLogic)</param>
        internal SSAChuteOrder Step(double dt, bool landed, bool mains, double speed, double throttle, bool reverse,
            bool rollout, bool armed, bool stowed, bool isOut)
        {
            dt = Math.Max(0, Math.Min(.1, dt));
            bool wheels = landed || mains;
            bool thrust = throttle > GoAround && !reverse;
            _air = wheels ? 0 : _air + dt;
            _warn = Math.Max(0, _warn - dt);
            _note = Math.Max(0, _note - dt);
            if (_air >= 3 && !isOut) _spent = _ours = false;     // a new flight: ARM may work again
            if (isOut && !_wasOut) _ours = _ours && wheels;
            _wasOut = isOut;

            if (isOut)
            {
                if (_air >= .8 || (thrust && !_ours)) _warn = Hold;
                if (thrust || (wheels && speed < DropSpeed))
                {
                    _note = Note;
                    _ours = false;
                    _spent = true;
                    return SSAChuteOrder.Jettison;
                }
                return SSAChuteOrder.None;
            }
            if (!armed || !stowed || _spent || !rollout || !Allowed(landed, mains, speed, throttle, reverse)) return SSAChuteOrder.None;
            Commanded();
            _spent = true;
            return SSAChuteOrder.Release;
        }

        /// <summary>The release came from this cockpit.</summary>
        internal void Commanded() { _ours = true; }
    }

    internal enum SSAMainChute { None, Cut, Ready, Hot, Wait, Reef, Open }

    /// <summary>Guards, bats and texts of the PARACHUTE panel, and the state of a set of main parachutes. No game types.</summary>
    internal sealed class SSAChuteSwitches
    {
        internal const double ShutAfter = 8, CutShut = 1.5, BatBack = .6;
        internal bool ArmGuard { get; private set; }
        internal bool CutGuard { get; private set; }
        internal bool Armed { get; private set; }
        internal bool CutBat => _cutBat > 0;
        double _armOpen, _cutOpen, _cutBat;

        internal void Step(double dt)
        {
            dt = Math.Max(0, Math.Min(.5, dt));
            _cutBat = Math.Max(0, _cutBat - dt);
            if (ArmGuard && !Armed && (_armOpen -= dt) <= 0) ArmGuard = false;      // lifted by mistake: it falls shut again
            if (CutGuard && (_cutOpen -= dt) <= 0) CutGuard = false;
        }

        /// <summary>Closed -> open -> ARM -> safe and closed.</summary>
        internal void PressArm()
        {
            if (!ArmGuard) { ArmGuard = true; _armOpen = ShutAfter; }
            else if (!Armed) Armed = true;
            else Disarm();
        }

        /// <summary>The bare ARM levers of the overhead and the centre post work the same safety.</summary>
        internal void ToggleArm() { if (Armed) Disarm(); else Armed = ArmGuard = true; }

        internal void Disarm() { Armed = ArmGuard = false; }

        /// <summary>Closed -> open -> cut; the bat springs back and the guard falls shut. True when the canopies go.</summary>
        internal bool PressCut()
        {
            if (!CutGuard) { CutGuard = true; _cutOpen = ShutAfter; return false; }
            _cutBat = BatBack;
            _cutOpen = CutShut;
            return true;
        }

        /// <summary>State shown for a group: what is flying counts first.</summary>
        internal static SSAMainChute Lead(int[] count, out int number)
        {
            foreach (var s in new[] { SSAMainChute.Open, SSAMainChute.Reef, SSAMainChute.Wait, SSAMainChute.Hot, SSAMainChute.Ready, SSAMainChute.Cut })
                if (count[(int)s] > 0)
                {
                    number = s == SSAMainChute.Hot ? count[(int)s] + count[(int)SSAMainChute.Ready] : count[(int)s];
                    return s;
                }
            number = 0;
            return SSAMainChute.None;
        }

        internal static readonly double[] Altitudes = { 300, 500, 700, 1000, 1500, 2000, 3000 };

        /// <summary>Next detent of the OPEN ALT knob from any present value.</summary>
        internal static double NextAltitude(double now, int direction)
        {
            if (direction > 0)
            {
                foreach (double a in Altitudes) if (a > now + 1) return a;
                return Altitudes[Altitudes.Length - 1];
            }
            for (int i = Altitudes.Length - 1; i >= 0; i--) if (Altitudes[i] < now - 1) return Altitudes[i];
            return Altitudes[0];
        }

        /// <summary>Knob position 0..6, between two detents for a value set in the hangar.</summary>
        internal static double KnobAt(double altitude)
        {
            if (altitude <= Altitudes[0]) return 0;
            for (int i = 1; i < Altitudes.Length; i++)
                if (altitude <= Altitudes[i]) return i - 1 + (altitude - Altitudes[i - 1]) / (Altitudes[i] - Altitudes[i - 1]);
            return Altitudes.Length - 1;
        }

        /// <summary>Steady descent under canopies: drag area in m2 (sum of Cd * area), mass in t, air density at the ground.</summary>
        internal static double Sink(double tonnes, double dragArea, double density, double gravity) =>
            dragArea > 0 && density > 0 && tonnes > 0 ? Math.Sqrt(2 * tonnes * 1000 * gravity / (density * dragArea)) : double.NaN;
    }
}
