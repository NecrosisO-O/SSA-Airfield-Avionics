using UnityEngine;

namespace SSAAvionics
{
    /// <summary>HUD mode selected with the combiner's MODE key (per side).</summary>
    internal enum SSAHudMode { Auto, Atm, Orb, Declutter }

    /// <summary>
    /// One HUD page. Shared flight data comes from the PFD reader
    /// (<see cref="Pfd"/>); every direction (markers, FPV, runway corners) is already in the COCKPIT body frame as an
    /// azimuthal-equidistant offset from the boresight in degrees: x right, y up, |v| = angle off the nose (0..180).
    /// Pitch / roll / heading are the cockpit part's own (same sign conventions as the PFD: roll &lt; 0 = right bank).
    /// </summary>
    internal struct SSAHudModel
    {
        internal SSAPfdModel Pfd;
        internal int Side;                       // 0 captain, 1 F/O (mirrored boresight)
        internal SSAHudMode Mode;                // selected
        internal bool Orbital;                   // resolved regime: ORB symbology (AUTO picks it from the flight phase)
        internal bool ModeBox;                   // flash box after a mode change (5 s)

        internal float Pitch, Roll, Heading;
        internal Vector2? Fpv;                   // surface velocity (always, for ATM)
        internal Vector3[] RunwayRays;           // right, up, forward in metres from the current seat
        internal Vector2[] Aperture;             // ordered combiner rim on the projected page
        internal float Acceleration, SpeedTrend; // m/s^2 along the surface path, speed trend over 10 s (tape units)
        internal bool ShowGuidance;              // HGS guidance cue (AFDS flight director on, not ORB autopilot mode)
        internal float CuePitch, CueBank;        // FD pitch / bank errors (deg)

        internal float AoA, GForce;
        internal float? SelectedGs;
        internal float? GsReference;             // G/S key angle, drawn when gear down or ILS valid
        internal bool GearDown;
        internal string SpeedLabel;              // IAS / SRF / ORB / TGT

        // ORB data
        internal double? TimeToPe;
        internal bool PeInAtmosphere;
        internal float Inclination;
        internal bool Burning;                   // node burn in progress (engines producing thrust after TIG)
        internal float? ClosingSpeed;            // target: + = closing (m/s)
        internal float? ClosestKm;
        internal double ClosestIn;               // seconds to closest approach
        internal bool TargetRelative;            // speed reference = TGT (pro/retro markers are target relative)
    }
}
