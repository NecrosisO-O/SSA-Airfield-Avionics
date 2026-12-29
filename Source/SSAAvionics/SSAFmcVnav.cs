using System;
using System.Globalization;

namespace SSAAvionics
{
    // All distances in this profile are metres along the ACT route. Altitudes are ASL.
    internal struct SSAVerticalPlan
    {
        internal string Fix, Conflict;
        internal double Cruise, Ceiling, Slope, Distance, Height, Speed, SpeedDistance, ToDescent, TurnSpace;
        internal double TurnGs, TurnDistance, ToFaf, Destination;
        internal int TurnIndex, SpeedIndex;
        internal bool Final, Minimum, Maximum, TurnLimited, CanSkipAltitude;
        internal int AltitudeIndex;
    }

    public sealed partial class SSAFmc
    {
        internal int RouteRevision { get; private set; }
        internal double DescentKm => _state.Afds.Vnav.DescentKm(this);
        private static bool ParseRestriction(SSAFmcFix fix, string text)
        {
            string[] parts = text.Split('/');
            if (parts.Length > 2) return false;
            int speed = 0;
            if (parts.Length == 2 && parts[0].Length > 0 &&
                (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out speed) ||
                 speed < 30 || speed > 1600)) return false;
            string alt = parts[parts.Length-1];
            int bound = alt.EndsWith("A", StringComparison.Ordinal) ? 1 : alt.EndsWith("B", StringComparison.Ordinal) ? -1 : 0;
            if (bound != 0) alt = alt.Substring(0, alt.Length - 1);
            int height = 0;
            if (alt.Length > 0 && (!int.TryParse(alt, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out height) || height < -10000 || height > 100000)) return false;
            if (alt.Length == 0 && (bound != 0 || speed == 0 && text.Length != 0)) return false;
            fix.HasAltitudeConstraint = alt.Length > 0;
            fix.AltitudeConstraintM = height;
            fix.AltitudeBound = bound;
            fix.SpeedLimit = speed;
            return true;
        }

        private static string Restriction(SSAFmcFix fix) =>
            (fix.SpeedLimit > 0 ? fix.SpeedLimit.ToString(CultureInfo.InvariantCulture) + "/" : "") +
            (fix.HasAltitudeConstraint ? Fmt(fix.AltitudeConstraintM, "0") +
                (fix.AltitudeBound > 0 ? "A" : fix.AltitudeBound < 0 ? "B" : "") : "");

        internal bool VerticalPlan(Vessel v, double cruise, double bank, double descentSlope, out SSAVerticalPlan p,
            double ias = 0, double decel = 1.5, double response = 5,
            bool selectedSpeed = false, int skipAltitude = -1)
        {
            p = default;
            if (!ValidPosition(v) || !OnBody(Target, v.mainBody.name) || !v.mainBody.atmosphere ||
                !Finite(v.altitude) || !Finite(v.horizontalSrfSpeed) || !Finite(v.verticalSpeed)) return false;
            if (_finalPassed && ActiveDestination == null) return false;
            p.Cruise = _active.IsReturn ? _active.CruiseM : cruise;
            p.Ceiling = p.SpeedDistance = p.ToDescent = p.ToFaf = p.TurnDistance = double.PositiveInfinity;
            p.Slope = descentSlope;
            double g = Gravity(v);
            double gs = v.horizontalSrfSpeed;
            double distance = 0, lastHeight = 0, lastDist = 0, firstBrake = double.PositiveInfinity;
            double turnBrake = double.PositiveInfinity, prior = 0;
            if (_rollingGs > 0)
            {
                p.TurnGs = _rollingGs;
                p.TurnIndex = ActiveLegIndex - 1;
                p.TurnDistance = 0;
                turnBrake = 0;
            }
            var dest = ActiveDestination?.Runway;
            var profile = dest == null ? null : SSAGlidePath.For(dest.ShortId, dest.DefaultGsDeg, Body.Radius);
            bool haveLast = false;
            for (int i = ActiveLegIndex; i < _active.Fixes.Count; ++i)
            {
                var fix = _active.Fixes[i];
                distance += 1000 * ProfileLegKm(v, i, ref prior, out Turn turn);
                if (_finalPassed) distance = 0;
                if (fix.Automatic && i == _active.Fixes.Count - 1)
                {
                    p.ToFaf = distance;
                    p.Destination = _finalPassed ? 1000 * DistanceToFixKm(v, ActiveDestination) :
                        distance + 1000 * SegmentKm(Body, fix, ActiveDestination);
                }
                // Evaluate a sampled arc once, at its entry. A chord between
                // consecutive samples is not the room available for a new turn.
                if (turn.Limit > 0 || (fix.ArcRadiusKm > 0 && (i == ActiveLegIndex || !ArcSegment(i))))
                {
                    bool sampled = fix.ArcRadiusKm > 0;
                    double cap = sampled ? TurnSpeed(fix.ArcRadiusKm, g, BankAt(fix)) : turn.Limit;
                    double at = sampled && ArcSegment(i) ? 0 : Math.Max(0, distance - 1000 * turn.HalfArc - 2 * gs);
                    double iasCap = SSAVnav.ConvertGs(cap, gs, ias);
                    double brake = iasCap > 0 ? SSAVnav.Brake(ias, iasCap, gs, decel, response) :
                        SSAVnav.Brake(gs, cap, gs, decel, response);
                    double begin = Math.Max(0, at - brake - 5 * gs);
                    if (cap > 0 && (begin < turnBrake || (begin == turnBrake && cap < p.TurnGs)))
                    {
                        p.TurnGs = cap;
                        p.TurnDistance = at;
                        p.TurnIndex = i;
                        p.TurnSpace = Math.Max(0, brake - at);
                        turnBrake = begin;
                    }
                }
                if (!selectedSpeed && fix.SpeedLimit > 0)
                {
                    double brake = SSAVnav.Brake(ias, fix.SpeedLimit, gs, decel, response);
                    double begin = Math.Max(0, distance - brake - 5 * gs);
                    if (begin < firstBrake || (begin == firstBrake && fix.SpeedLimit < p.Speed))
                    {
                        p.SpeedIndex = i;
                        p.Speed = fix.SpeedLimit;
                        p.SpeedDistance = distance;
                        firstBrake = begin;
                    }
                }
                if (!fix.HasAltitudeConstraint && !fix.Automatic) continue;
                if (i == skipAltitude && !fix.Automatic) continue;
                if (p.Fix != null && !_active.Fixes[p.AltitudeIndex].Automatic)
                    p.CanSkipAltitude = true;
                double altitude = fix.HasAltitudeConstraint ? fix.AltitudeConstraintM : fix.AltitudeM;
                bool surveyed = profile != null && fix.Automatic && (!fix.HasAltitudeConstraint ||
                    (_active.IsReturn && Math.Abs(altitude - fix.AltitudeM) <= .51));
                double finalLeg = surveyed ? 1000 * SegmentKm(Body, fix, ActiveDestination) : 0;
                if (surveyed && ArrivalActive)
                    altitude = _state.Runway.VesselTarget(profile, finalLeg) - BeamOffset(finalLeg);
                double slope = fix.Automatic && ActiveDestination != null ?
                    Math.Tan(ActiveDestination.Runway.DefaultGsDeg * Rad) : descentSlope;
                if (p.Fix == null)
                {
                    p.AltitudeIndex = i;
                    p.Fix = fix.Name;
                    p.Height = altitude;
                    p.Distance = distance;
                    p.Minimum = fix.AltitudeBound > 0;
                    p.Maximum = fix.AltitudeBound < 0;
                    p.Final = fix.Automatic && i == _active.Fixes.Count - 1;
                }
                if (fix.AltitudeBound <= 0)
                {
                    double ceiling = altitude + distance * slope;
                    double tod = distance - (p.Cruise - altitude) / slope;
                    if (surveyed)
                    {
                        // The remaining distance already includes the whole route up to this fix.
                        double d = distance + finalLeg;
                        double bias = ArrivalActive ? BeamOffset(d) : 0;
                        ceiling = _state.Runway.VesselTarget(profile, d) - bias;
                        slope = profile.Gradient(d - _state.Runway.EyeForward);
                        if (ArrivalActive) slope -= (BeamOffset(d + 1) - BeamOffset(d - 1)) * .5;
                        tod = d - profile.Before(p.Cruise + _state.Runway.EyeUp) - _state.Runway.EyeForward;
                    }
                    if (ceiling < p.Ceiling)
                    {
                        p.Ceiling = ceiling;
                        p.Slope = slope;
                    }
                    if (altitude < p.Cruise - 5)
                        p.ToDescent = Math.Min(p.ToDescent, tod);
                    if (haveLast && p.Conflict == null && lastHeight > altitude + (distance-lastDist)*.105 + 20)
                        p.Conflict = fix.Name;
                }
                if (fix.AltitudeBound >= 0)
                {
                    haveLast = true;
                    lastHeight = altitude;
                    lastDist = distance;
                }
            }
            p.TurnLimited = p.TurnGs > 0 && turnBrake <= firstBrake;
            return p.Fix != null && Finite(p.Distance) && Finite(p.Cruise);
        }

        // Ease under the beam outside LOC capture, then taper away the bias
        // before the FAF if the crew has elected to remain in VNAV.
        private static double BeamOffset(double metres)
        {
            double u = Math.Max(0, Math.Min(1, Math.Min((metres - 10000) / 15000, (40000 - metres) / 10000)));
            return 20 * u * u * (3 - 2 * u);
        }
    }
}
