using System;

namespace SSAAvionics
{
    // Display data only. Flight prediction runs on demand, shared by the four stations.
    internal sealed class SSADeorbitModel
    {
        internal struct Hot
        {
            internal string Label;
            internal double Temp, Limit;
        }

        internal readonly Hot[] Heat = new Hot[8];
        internal string Runway = "", Message = "", Node = "";
        internal int Pe = 25, Alpha = 20, Reserve = 500;
        internal bool Power = true, Ready, Live, Coast, CanAdd, Pinned, C6;
        internal double Epoch, Mass, CurrentKm, Mach, Q, AlphaNow, BankNow, Gap, Turn;
        internal double BurnUT, Dv, BurnSeconds, BurnLat, BurnLon, ActualPe;
        internal double InterfaceUT, EntryLat, EntryLon, EntrySpeed, Gamma, StartKm;
        internal double PeakQ, PeakG, PeakFlux, FluxAltitude, FluxTime, HeatLoad;
        internal double Lift, Drag, EnergyKm, Remaining, GlideLow, GlideHigh;
        internal double ToField, LeftReach, RightReach, Goal;
        internal int ConfirmStation = -1;
        internal bool Wings, Low, Band;
        internal double ShortKm, LongKm;
        internal double EndUT, Range, Alt, EndMach, Along, Right, EndLat, EndLon, AirUT, AirLat, AirLon;
        // Trace of the future path by time from interface, downsampled for the display.
        internal const int MaxSamples = 256;
        internal int Count;
        internal readonly float[] Heights = new float[MaxSamples], Fluxes = new float[MaxSamples];
    }
}
