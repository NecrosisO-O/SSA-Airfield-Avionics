using System;

namespace SSAAvionics
{
    internal enum SSAElectricLevel { Normal, Discharging, Caution, Warning }

    // Vessel totals include charge and discharge. Use elapsed UT, not a count of physics ticks.
    internal sealed class SSAElectricTrend
    {
        private struct Sample
        {
            internal double Time, Amount;
        }

        private const double Window = 20, Interval = .5, Recovery = 30;
        internal const double AlertBelow = .50;
        private readonly Sample[] _samples = new Sample[48];
        private int _next, _count;
        private double _capacity, _lastTime, _recoverSince = double.NaN;
        internal SSAElectricLevel Level { get; private set; }
        internal bool Alert => Level >= SSAElectricLevel.Caution;
        internal string Cause { get; private set; } = "NONE";
        internal string Reset { get; private set; } = "START";
        internal double ResetUt { get; private set; }
        internal double Net { get; private set; }
        internal double ShortNet { get; private set; }
        internal double EstimateNet { get; private set; }
        internal double Span { get; private set; }
        internal double EmptySeconds { get; private set; } = double.NaN;
        internal double RecoverySeconds => double.IsNaN(_recoverSince) ? 0 : _lastTime - _recoverSince;

        private Sample Back(int offset) => _samples[(_next - 1 - offset + _samples.Length) % _samples.Length];

        private void Restart(double now, string reason)
        {
            _next = _count = 0;
            Net = ShortNet = EstimateNet = Span = 0;
            EmptySeconds = _recoverSince = double.NaN;
            Level = SSAElectricLevel.Normal;
            Cause = "NONE";
            Reset = reason;
            ResetUt = now;
        }

        internal void Observe(double now, double amount, double capacity)
        {
            if (!(capacity > 0) || !(amount >= 0) || double.IsInfinity(amount) || double.IsInfinity(capacity))
            {
                if (Reset != "NO_DATA" || _count > 0) Restart(now, "NO_DATA");
                return;
            }
            if (_count == 0) Restart(now, Reset == "NO_DATA" ? "POWER_AVAILABLE" : "START");
            else if (now < _lastTime) Restart(now, "TIME_REVERSED");
            else if (now - _lastTime > 5) Restart(now, "SAMPLE_GAP");
            else if (Math.Abs(capacity - _capacity) > capacity * 1e-6) Restart(now, "CAPACITY_CHANGED");
            _capacity = capacity;
            _lastTime = now;

            double fraction = amount / capacity;
            // Check the reserve every physics tick, even between trend samples.
            // Recharging to the cutoff clears any latched alert without losing the rate history.
            if (fraction >= AlertBelow)
            {
                if (Alert)
                {
                    Reset = "RESERVE_RECOVERED";
                    ResetUt = now;
                }
                Level = SSAElectricLevel.Normal;
                Cause = "NONE";
                _recoverSince = double.NaN;
            }
            else if (fraction < .12)
            {
                Level = SSAElectricLevel.Warning;
                Cause = "LOW_BUS";
                _recoverSince = double.NaN;
            }
            if (_count > 0 && now - Back(0).Time < Interval) return;
            _samples[_next] = new Sample { Time = now, Amount = amount };
            _next = (_next + 1) % _samples.Length;
            _count = Math.Min(_count + 1, _samples.Length);
            if (_count < 2) return;

            // Require losses in both halves of the window. A single switched load or resource
            // transfer must not look like a sustained draw, even when the pack is nearly empty.
            Sample start = Back(1), middle = start, recent = start;
            bool rapidDraw = true;
            int shortIntervals = 0;
            double movement = 0, earlyMin = double.MaxValue, earlyMax = 0, lateMin = amount, lateMax = amount;
            double noise = Math.Min(.01, capacity * 1e-6);
            for (int i = 1; i < _count; i++)
            {
                start = Back(i);
                var newer = Back(i - 1);
                double loss = start.Amount - newer.Amount;
                movement += Math.Abs(loss);
                if (now - middle.Time < Window / 2)
                {
                    middle = start;
                    lateMin = Math.Min(lateMin, start.Amount);
                    lateMax = Math.Max(lateMax, start.Amount);
                }
                else
                {
                    earlyMin = Math.Min(earlyMin, start.Amount);
                    earlyMax = Math.Max(earlyMax, start.Amount);
                }
                if (i == 1 || now - recent.Time < 3)
                {
                    recent = start;
                    shortIntervals++;
                    // A single step on top of a small steady draw is not a rapid drain.
                    if (loss <= amount / 120 * (newer.Time - recent.Time)) rapidDraw = false;
                }
                if (now - start.Time >= Window) break;
            }
            Span = now - start.Time;
            Net = (amount - start.Amount) / Span;
            ShortNet = (amount - recent.Amount) / (now - recent.Time);
            // The endpoints of a periodic load can line up as three falling samples.
            // Count intervening recharge. Even under strong cycling, falling peaks and
            // troughs together indicate a real loss. A step must not dominate either half.
            double drop = start.Amount - amount;
            double margin = .05 * (Math.Max(earlyMax, lateMax) - Math.Min(earlyMin, lateMin));
            bool declining = drop > .35 * movement || (earlyMin - lateMin > margin && earlyMax - lateMax > margin);
            bool sustained = Span >= Window && Net < -noise && declining &&
                start.Amount - middle.Amount > .1 * drop && middle.Amount - amount > .1 * drop;
            bool rapid = rapidDraw && shortIntervals >= 3 && now - recent.Time >= 3 && amount < -60 * ShortNet;
            EstimateNet = rapid ? ShortNet : Net;
            EmptySeconds = rapid || sustained ? amount / -EstimateNet : double.NaN;
            if (fraction >= AlertBelow) return;
            bool caution = rapid || (sustained && (fraction < .20 || EmptySeconds < 600));
            bool warning = fraction < .12;
            var desired = warning ? SSAElectricLevel.Warning : caution ? SSAElectricLevel.Caution :
                sustained ? SSAElectricLevel.Discharging : SSAElectricLevel.Normal;
            if (desired < Level && Alert)
            {
                // Hysteresis also covers the 12% and 10 minute boundaries.
                bool hold = Level == SSAElectricLevel.Warning ? fraction < .14 :
                    sustained && (fraction < .22 || EmptySeconds < 720);
                if (hold) _recoverSince = double.NaN;
                else if (double.IsNaN(_recoverSince)) _recoverSince = now;
                if (hold || now - _recoverSince < Recovery) return;
                Reset = Level == SSAElectricLevel.Warning ? "BUS_RECOVERED" : "DRAIN_RECOVERED";
                ResetUt = now;
            }
            _recoverSince = double.NaN;
            Level = desired;
            Cause = warning ? "LOW_BUS" : rapid ? "RAPID_DRAIN" : caution ?
                (fraction < .20 ? "LOW_AND_FALLING" : "UNDER_10_MIN") : sustained ? "NET_DRAIN" : "NONE";
        }
    }
}
