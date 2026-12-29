using System;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private struct Turn
        {
            internal double Angle, Radius, Cut, Lead, Limit;
            internal double HalfArc => .5 * Radius * Math.Abs(Angle);
            internal double Saving => Cut - HalfArc;
        }

        // The AFDS limits rate, so look ahead through the roll response. The
        // aircraft travels approximately half the preview distance before the
        // bearing to a point on a circle equals its future tangent.
        private static double PreviewKm(Vessel v, double radius) =>
            Math.Max(.12, Math.Min(.52 * radius, .012 * v.horizontalSrfSpeed));

        private static double Gravity(Vessel v)
        {
            double r = v.mainBody.Radius + Math.Max(0, v.altitude);
            double g = v.mainBody.gravParameter / (r * r);
            return Finite(g) && g > 0 ? g : 0;
        }

        private int BankAt(SSAFmcFix fix)
        {
            int bank = _state.Afds.PlanningBankDeg;
            if (_state.Afds.BankIndex != 0 || ActiveDestination == null ||
                !(fix.Automatic || fix.ProcedurePoint || fix.ArcRadiusKm > 0)) return bank;
            double km = SegmentKm(Body, fix, ActiveDestination);
            if (fix.ArcRadiusKm > 0 && (km <= 45 ||
                !(fix.Name ?? "").StartsWith("~E", StringComparison.Ordinal))) bank = Math.Min(bank, 15);
            return km <= 10 ? 10 : km <= 35 ? Math.Min(bank, 15) : bank;
        }

        private static double TurnSpeed(double radiusKm, double g, int bank) =>
            .94 * Math.Sqrt(1000 * radiusKm * g * Math.Tan(Math.Max(5, bank) * Rad));

        private Turn Corner(Vessel v, int index, double inbound)
        {
            if (index + 1 >= _active.Fixes.Count) return default;
            var fix = _active.Fixes[index];
            if (fix.ArcRadiusKm > 0) return default;
            var next = _active.Fixes[index + 1];
            double angle = Norm(Track(fix, next) - inbound) * Rad;
            if (Math.Abs(angle) < 5 * Rad || Math.Abs(angle) >= 145 * Rad) return default;
            double gs = v.horizontalSrfSpeed, g = Gravity(v);
            if (!(gs > 1) || !Finite(gs) || g <= 0) return default;
            int bank = BankAt(fix);
            double tangent = Math.Tan(.5 * Math.Abs(angle));
            double needed = .001 * gs * gs / (g * Math.Tan(bank * Rad)) * tangent;
            // Adjacent turns share a straight. A following straight-through fix
            // leaves more space for rollout (e.g. JOIN -> IAF -> FAF).
            double before = SegmentKm(Body, _active.From(index), fix);
            double after = SegmentKm(Body, fix, next);
            double share = index + 2 < _active.Fixes.Count &&
                TrackChange(fix, next, _active.Fixes[index + 2]) >= 5 ? .45 : .82;
            double room = Math.Min(.45 * before, share * after);
            double cut = Math.Min(room, needed);
            int limitBank = bank;
            if (_state.Afds.BankIndex == 0 && next.Automatic && ActiveDestination != null &&
                SegmentKm(Body, fix, ActiveDestination) - room <= 35) limitBank = Math.Min(15, bank);
            return new Turn { Angle = angle, Cut = cut, Radius = cut / tangent,
                Lead = Math.Min(.95 * before, cut + .002 * gs),
                Limit = TurnSpeed(room / tangent, g, limitBank) };
        }

        private Turn PlannedCorner(Vessel vessel, int i)
        {
            var fix = _active.Fixes[i];
            if (fix.ArcRadiusKm > 0 || i + 1 >= _active.Fixes.Count) return default;
            var from = i == ActiveLegIndex && JoinCount > 0 ? _join[_join.Count - 2].Geo : _active.From(i);
            return Corner(vessel, i, Track(fix, from) + 180);
        }

        private double _rollingRadius, _rollingGs;
        private bool _rollingOut;
        internal bool TurnActive => _rollingRadius > 0 || (_state.Vessel != null && HasActiveRoute && !_finalPassed &&
            Target.ArcRadiusKm > 0 && (ArcSegment(ActiveLegIndex) ||
            AlongRemainingKm <= PreviewKm(_state.Vessel, Target.ArcRadiusKm)));

        private bool ArcSegment(int i)
        {
            var a = _active.From(i);
            var b = _active.Fixes[i];
            // Two sampled turns can be joined by a long common tangent.
            if (a == null || b.ArcRadiusKm <= 0) return false;
            bool entry = a == _active.DirectFrom && (b.Name ?? "").StartsWith("~E", StringComparison.Ordinal);
            return (entry || Math.Abs(a.ArcRadiusKm - b.ArcRadiusKm) < .001) &&
                SegmentKm(Body, a, b) <= .20 * b.ArcRadiusKm;
        }

        private void BeginRollout(double radius, Vessel vessel)
        {
            _rollingOut = true;
            _rollingRadius = radius;
            _rollingGs = TurnSpeed(radius, Gravity(vessel), BankAt(Previous));
        }

        private void UpdateRollout(Vessel vessel, double inbound, double travelled)
        {
            if (!_rollingOut) return;
            if ((Finite(TrackAngle) && Math.Abs(Norm(TrackAngle - inbound)) > 5) ||
                Math.Abs(SSAAfdsController.GetVesselRoll(vessel)) > 6 || travelled < .001 * vessel.horizontalSrfSpeed)
                return;
            _rollingRadius = _rollingGs = 0;
            _rollingOut = false;
        }

        private int ArcDirection(int i)
        {
            var fix = _active.Fixes[i];
            var from = _active.From(i);
            if (i + 1 < _active.Fixes.Count && ArcSegment(i + 1))
                return Math.Sign(Norm(Track(fix, _active.Fixes[i + 1]) - Track(fix, from) - 180));
            if (i > 0 && _active.From(i - 1) != null)
                return Math.Sign(Norm(Track(from, fix) - Track(from, _active.From(i - 1)) - 180));
            return 0;
        }

        // Signed offset of the ideal circle from the chord, zero at both ends.
        private double ArcOffset(int i, double leg, double along)
        {
            double radius = _active.Fixes[i].ArcRadiusKm;
            if (!ArcSegment(i) ||
                along <= 0 || along >= leg) return 0;
            double u = along - .5 * leg;
            return ArcDirection(i) * (Math.Sqrt(radius * radius - .25 * leg * leg) -
                Math.Sqrt(radius * radius - u * u));
        }

        private double ProcedureCourse(Vessel v, double remaining)
        {
            int i = ActiveLegIndex;
            double ahead = PreviewKm(v, Target.ArcRadiusKm);
            double length = SegmentKm(Body, Previous, Target);
            double along = length - remaining + ahead;
            // Walk through consecutive samples before choosing the aim point.
            // The entry and last chords can be much shorter than the preview.
            while (along > length && i + 1 < _active.Fixes.Count && _active.Fixes[i].ArcRadiusKm > 0)
            {
                along -= length;
                ++i;
                length = SegmentKm(Body, _active.From(i), _active.Fixes[i]);
            }
            along = Math.Max(0, Math.Min(length, along));
            var start = _active.From(i);
            double side = ArcOffset(i, length, along);
            double local = LocalFrame(v, start, Track(start, _active.Fixes[i]), out double x, out double y);
            return SSARunwayGuidance.Normalize360(local + Math.Atan2(side - y, along - x) / Rad);
        }
    }
}
