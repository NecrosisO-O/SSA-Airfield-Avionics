using System;

namespace SSAAvionics
{
    internal sealed class SSAResumeChime
    {
        internal const int SampleRate = 24000;
        internal int Count { get; private set; }
        private double _repeatAt;

        // Muting, a warning or a busy audio channel may delay the first/second chime.
        // Only withdrawing the request resets the allowance.
        internal bool Due(double now, bool requested, bool audible)
        {
            if (!requested) Count = 0;
            return requested && audible && (Count == 0 || Count == 1 && now >= _repeatAt);
        }

        internal void Played(double now)
        {
            Count++;
            _repeatAt = now + 15;
        }

        // C5, E5 with a soft attack, cosine release and a 55 ms gap.
        internal static float[] Samples()
        {
            const int note = SampleRate * 180 / 1000, gap = SampleRate * 55 / 1000;
            var data = new float[2 * note + gap];
            for (int i = 0; i < note; ++i)
            {
                double t = (double)i / SampleRate;
                double rise = Math.Min(t / .015, 1);
                double fall = Math.Max(0, (t - .015) / .165);
                double envelope = .25 * (1 - Math.Cos(Math.PI * rise)) * (1 + Math.Cos(Math.PI * fall));
                data[i] = (float)(envelope * Math.Sin(2 * Math.PI * 523.25 * t));
                data[note + gap + i] = (float)(envelope * Math.Sin(2 * Math.PI * 659.26 * t));
            }
            return data;
        }
    }
}
