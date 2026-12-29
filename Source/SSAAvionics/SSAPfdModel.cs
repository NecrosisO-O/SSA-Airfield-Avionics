using UnityEngine;

namespace SSAAvionics
{
    internal enum SSAFlightPhase { Ground, Takeoff, Climb, Cruise, Ascent, Orbit, Entry, Approach, Rollout, Transfer }
    internal enum SSAReference { Surface, Orbit, Target }
    internal enum SSAAuxPage { Flight, Approach, Node, Entry }
    internal enum SSAMarkerKind { Prograde, Retrograde, Normal, AntiNormal, RadialOut, RadialIn, Node, Target }
    internal enum SSASpeedTape { Ias, Surface, Orbit }

    internal struct SSAPfdMarker
    {
        internal SSAMarkerKind Kind;
        internal Vector2 Direction;
    }

    internal struct SSAPfdModel
    {
        internal string At, RollMode, PitchMode, Ap;
        internal string AfNotice;
        internal bool CoupledAttitude, ControlConflict, Unexpected;
        internal bool EntryActive, EntryLimited, JetsActive, Inhibited;
        internal float EntryAlpha, EntryTarget, EntryBeta, EntryBank, MonoFraction;
        internal string EntryRcs;
        internal float? FmaSpeed;
        internal bool FmaMach, FmcSpeed, SlowForTurn, TurnIsGs;
        internal float TurnTarget;
        internal int FmaBoxes;
        internal SSAFlightPhase Phase;
        internal float Pitch, Roll, Slip, FdPitch, FdRoll;
        internal bool ShowFd, HidePitchBar, HideRollBar, RollManual, PitchManual, GuidanceOnly;
        internal string ArmedPitch, ArmedRoll;
        internal Vector2? Fpv;
        internal float AccelerationCaret;
        internal SSAReference Reference;
        internal SSAPfdMarker[] Markers;
        internal int MarkerCount;
        internal float? TargetKm;
        internal Vector2[] Runway, Centerline, CenterTicks;
        internal int CenterlineCount, CenterTickCount;
        internal bool ShowRunway;

        internal string IlsId, RunwayId;
        internal float Dme, ThresholdKm, Course, Frequency, Elevation;
        internal float? Loc, Glideslope, RadioAltitude, Minimums, SpeedTarget, SpeedBug, AltitudeTarget, Ground, ApKm, PeKm;
        internal bool BaroMinimums, BoxSpeed, BoxAltitude, Vacuum, Kilometres, SpeedTargetMach;
        internal SSASpeedTape SpeedTape;
        internal float Speed, SpeedTrend, Mach, GroundSpeed, OtherSpeed, DynamicPressure, Altitude, Qnh, VerticalSpeed;
        internal float Heading, SelectedHeading, Track;
        internal double? TimeToAp;

        internal SSAAuxPage Aux;
        internal bool AuxManual;
        internal string VesselName, Link, Speedbrake, Autobrake;
        internal double Met, Ignition, BurnSeconds;
        internal float NodeDeltaV, NodeFraction, NodeApKm, NodePeKm;
        internal bool HasNode, HasPostBurnOrbit;
        internal int Flaps;
        internal SSAGearState Gear;
    }
}

