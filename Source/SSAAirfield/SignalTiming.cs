using System;

namespace SSAAirfield
{
    public static class SignalTiming
    {
        static double Integral(double time, double phase, double period, double width)
        {
            double shifted = time - phase;
            double cycles = Math.Floor(shifted / period);
            double remainder = shifted - cycles * period;
            return cycles * width + Math.Min(width, Math.Max(0, remainder));
        }

        public static double Coverage(double start, double end, double phase, double period, double width)
        {
            if (period <= 0 || width <= 0 || width > period || end <= start) return 0;
            double energy = Integral(end, phase, period, width) - Integral(start, phase, period, width);
            return Math.Max(0, Math.Min(1, energy / (end - start)));
        }
    }
}
