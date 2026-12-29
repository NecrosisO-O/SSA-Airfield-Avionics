using System;
using System.Collections.Generic;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        // Local coordinates in km, X along the reference course, Y to its right.
        // The pivot is fixed at the corner for a flyby, at the fix for a rejoin.
        private struct Node
        {
            internal double X, Y, S;
            internal SSAFmcFix Geo;
        }
        private readonly List<Node> _join = new List<Node>(128);
        private SSAFmcFix _pivot;
        private int _closest, _joinRev, _joinLeg, _sense;
        private double _arrival, _cursor, _radius, _arcEnd;
        private bool _guided, _missed, _flyby;
        internal int JoinCount => Math.Max(0, _join.Count - _closest - 1);
        internal SSAFmcFix JoinPoint(int i) => _join[_closest + 1 + i].Geo;
        internal double PlannedKm => JoinCount > 0 ? Math.Max(0, _join[_join.Count-1].S - _cursor) : 0;
        internal double RadiusKm { get; private set; }
        internal double TrackAngle { get; private set; } = double.NaN;
        internal string JoinMode => _flyby ? "FLYBY" : _missed ? "REJOIN" : JoinCount > 0 ? "INTERCEPT" :
            TurnActive ? "ARC" : "TRACK";
        internal string LegEvent { get; private set; } = "";
        internal string FixName => Target?.Name ?? "";
        internal double LateralKm { get; private set; }
        internal double AlongRemainingKm { get; private set; }
        internal bool EndPassed => _finalPassed;
        internal double ActiveTrackKm => ValidPosition(_state.Vessel) && OnBody(Target, Body.name)
            ? LegDistance(_state.Vessel) : double.NaN;
        internal double LegDistance(Vessel v) =>
            _finalPassed ? 0 : JoinCount > 0 ? PlannedKm : DistanceToFixKm(v, Target);

        internal void ObserveTrack(Vessel v, double track, bool guided, int bank)
        {
            TrackAngle = track;
            LegEvent = "";
            bool valid = ValidPosition(v) && OnBody(Target, v.mainBody.name) && !_finalPassed;
            bool next = valid && guided && Finite(track) && v.horizontalSrfSpeed > 10;
            if (!valid || _joinRev != RouteRevision || _joinLeg != ActiveLegIndex || _guided != next)
            {
                ClearJoin();
                _joinRev = RouteRevision;
                _joinLeg = ActiveLegIndex;
            }
            _guided = next;
            if (!_guided) { RadiusKm = 0; return; }
            if (_state.Afds.BankIndex == 0)
            {
                _state.Afds.ScheduleBank(v, _state.Runway, this);
                bank = _state.Afds.PlanningBankDeg;
            }
            RadiusKm = .001 * v.horizontalSrfSpeed * v.horizontalSrfSpeed /
                Math.Max(.01, Gravity(v) * Math.Tan(Math.Max(5, bank) * Rad));
        }

        private void ClearJoin(bool keepRollout = false)
        {
            _join.Clear();
            _cursor = _arcEnd = 0;
            _closest = _sense = 0;
            _missed = _flyby = false;
            _rollingOut = keepRollout && _rollingRadius > 0;
            if (!_rollingOut) _rollingRadius = _rollingGs = 0;
        }

        private static double Norm(double a) => SSARunwayGuidance.Normalize180(a);
        private static double Positive(double a) => a - Math.Floor(a / (2 * Math.PI)) * (2 * Math.PI);
        private static double Len(double x, double y) => Math.Sqrt(x*x + y*y);

        private void AddNode(double x, double y)
        {
            double s = 0;
            if (_join.Count > 0)
            {
                var p = _join[_join.Count - 1];
                s = p.S + Len(x - p.X, y - p.Y);
                if (s <= p.S + 1e-6) return;
            }
            _join.Add(new Node { X = x, Y = y, S = s,
                Geo = Project(_pivot, _arrival + Math.Atan2(y, x) / Rad, Len(x, y), "") });
        }

        private void Arc(double cx, double cy, int sign, double angle, double sweep)
        {
            int n = Math.Max(1, (int)Math.Ceiling(sweep / (3 * Rad)));
            for (int i = 1; i <= n; i++)
            {
                double a = angle + sign * sweep * i / n;
                AddNode(cx + sign * _radius * Math.Sin(a), cy - sign * _radius * Math.Cos(a));
            }
        }

        private void StartFlyby(Vessel v, SSAFmcFix pivot, double inbound, double remaining, Turn turn)
        {
            _pivot = pivot;
            _arrival = inbound;
            _joinRev = RouteRevision;
            _joinLeg = ActiveLegIndex;
            _flyby = true;
            _sense = Math.Sign(turn.Angle);
            _radius = _rollingRadius = turn.Radius;
            _rollingGs = turn.Limit;
            double next = SegmentKm(Body, pivot, Target);
            double tx = next * Math.Cos(turn.Angle), ty = next * Math.Sin(turn.Angle);
            double cut = turn.Cut, sweep = Math.Abs(turn.Angle);
            // LNAV may be selected after the nominal tangent. Keep the same
            // turn direction and move the exit tangent to the forward fix.
            if (remaining < cut - .1)
            {
                double dx = tx + remaining, dy = ty - _sense * _radius;
                double distance = Len(dx, dy);
                if (distance > _radius)
                {
                    double angle = Math.Atan2(dy, dx) + Math.Asin(_sense * _radius / distance);
                    double candidate = Positive(_sense * angle);
                    if (candidate <= sweep + 30 * Rad) { cut = remaining; sweep = candidate; }
                }
            }
            AddNode(-Math.Max(remaining, cut), 0);
            AddNode(-cut, 0);
            Arc(-cut, _sense * _radius, _sense, 0, sweep);
            _arcEnd = _join[_join.Count - 1].S;
            AddNode(tx, ty);
            MeasureJoin(v);
        }

        // Prefer a forward common tangent. A close reciprocal entry may have
        // none. In that case leave the first circle on a tangent to the fix,
        // accepting a different inbound course rather than circling for it.
        private void BuildJoin(double x, double y, double h, double lead, bool missed, int sense)
        {
            double r = RadiusKm * 1.08;
            int first = 0, last = 0;
            double best = double.PositiveInfinity, alpha = 0, s1 = 0, s2 = 0;
            for (int a = -1; a <= 1; a += 2)
            {
                if (sense != 0 && sense != a) continue;
                double cx = x - a * r * Math.Sin(h), cy = y + a * r * Math.Cos(h);
                for (int b = -1; b <= 1; b++)
                {
                    double dx = -cx - (b == 0 ? 0 : lead), dy = b * r - cy;
                    double d = Len(dx, dy), offset = (b - a) * r;
                    if (d <= Math.Abs(offset) + 1e-5) continue;
                    double line = Math.Sqrt(d * d - offset * offset);
                    if (b == -a && line < .15 * r) continue;
                    double angle = Math.Atan2(dy, dx) - Math.Asin(offset / d);
                    double sweep1 = Positive(a * (angle - h)), sweep2 = Positive(-b * angle);
                    if (sweep2 > Math.PI * .6 || sweep1 + sweep2 > 1.5 * Math.PI) continue;
                    double cost = line + r * (sweep1 + sweep2) + (b == 0 ? .18 * r : lead);
                    if (cost >= best) continue;
                    best = cost; first = a; last = b; alpha = angle; s1 = sweep1; s2 = sweep2;
                }
            }
            if (first == 0) return;
            ClearJoin();
            _pivot = Target;
            _arrival = Track(Target, Previous) + 180;
            _sense = first;
            _missed = missed;
            _radius = r;
            _joinRev = RouteRevision;
            _joinLeg = ActiveLegIndex;
            AddNode(x, y);
            Arc(x - first * r * Math.Sin(h), y + first * r * Math.Cos(h), first, h, s1);
            if (last != 0)
            {
                AddNode(-lead + last * r * Math.Sin(alpha), last * r * (1 - Math.Cos(alpha)));
                Arc(-lead, last * r, last, alpha, s2);
            }
            _arcEnd = _join[_join.Count - 1].S;
            AddNode(0, 0);
            LateralKm = 0;
            AlongRemainingKm = PlannedKm;
            LegEvent = sense != 0 ? "UPDATE INTERCEPT" : missed ? "MISSED REJOIN" : "PLAN INTERCEPT";
        }

        private double LocalFrame(Vessel v, SSAFmcFix pivot, double axis, out double x, out double y)
        {
            double distance = DistanceToFixKm(v, pivot);
            double outbound = Bearing(pivot.Latitude, pivot.Longitude, v.latitude, v.longitude);
            x = distance * Math.Cos((outbound - axis) * Rad);
            y = distance * Math.Sin((outbound - axis) * Rad);
            if (distance < .001) return axis;
            double inbound = Bearing(v.latitude, v.longitude, pivot.Latitude, pivot.Longitude);
            return axis + Norm(inbound + 180 - outbound);
        }

        // Project onto a moving window of the current path. This window must
        // stay local even when the incoming and outgoing segments cross.
        private void MeasureJoin(Vessel v)
        {
            LocalFrame(v, _pivot, _arrival, out double x, out double y);
            double closest = double.PositiveInfinity, end = _cursor + Math.Max(1, .5 * _radius);
            for (int i = _closest; i < _join.Count - 1; ++i)
            {
                var a = _join[i]; var b = _join[i + 1];
                if (i > _closest && a.S > end) break;
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double f = Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / (dx*dx + dy*dy)));
                double e = Len(a.X + f * dx - x, a.Y + f * dy - y);
                if (e > closest) continue;
                closest = e;
                _closest = i;
                _cursor = Math.Max(_cursor, a.S + f * (b.S - a.S));
                LateralKm = (dx * (y - a.Y) - dy * (x - a.X)) / (b.S - a.S);
            }
            AlongRemainingKm = PlannedKm;
            if (_flyby)
            {
                // Once aligned, steer the outgoing line through the fix. A
                // late turn can leave an offset that needs more than one leg.
                double error = Math.Abs(Norm(TrackAngle - Track(_pivot, Target)));
                if (_cursor >= _arcEnd - .001 || (error < 5 && _cursor > _arcEnd - .5 * _radius))
                {
                    ClearJoin(true);
                    LateralKm = CrossTrackKm(v);
                    AlongRemainingKm = SegmentKm(Body, Previous, Target) - AlongTrackKm(Previous, Target, v);
                }
            }
            if (closest > Math.Max(1.5, .45 * _radius))
            {
                ClearJoin();
                LateralKm = CrossTrackKm(v);
                AlongRemainingKm = SegmentKm(Body, Previous, Target) - AlongTrackKm(Previous, Target, v);
            }
        }

        private double FollowJoin(Vessel v)
        {
            double local = LocalFrame(v, _pivot, _arrival, out double x, out double y);
            double aim = _cursor + PreviewKm(v, _radius);
            for (int i = _closest; i < _join.Count - 1; i++)
            {
                var a = _join[i]; var b = _join[i + 1];
                if (b.S < aim && i + 2 < _join.Count) continue;
                double f = Math.Min(1, (aim - a.S) / (b.S - a.S));
                return SSARunwayGuidance.Normalize360(local + Math.Atan2(a.Y + f*(b.Y - a.Y) - y,
                    a.X + f*(b.X - a.X) - x) / Rad);
            }
            return SSARunwayGuidance.Normalize360(local);
        }

        private double Intercept(Vessel v, double legCourse, double remaining, double xtk)
        {
            if (_flyby) return FollowJoin(v);
            if (Target.ArcRadiusKm > 0 && (ArcSegment(ActiveLegIndex) || remaining <= PreviewKm(v, Target.ArcRadiusKm)))
                return ProcedureCourse(v, remaining);
            double distance = DistanceToFixKm(v, Target);
            double radius = _guided ? RadiusKm : 0;
            double direct = Bearing(v.latitude, v.longitude, Target.Latitude, Target.Longitude);
            double look = _guided ? Math.Max(.5, Math.Min(30, .42 * radius + v.horizontalSrfSpeed * .005)) : 19;
            if (_guided && Target.Automatic && ActiveDestination != null && JoinCount == 0 &&
                Math.Abs(Norm(TrackAngle - legCourse)) < 40 && Math.Abs(xtk) < Math.Max(2, .15 * radius))
            {
                double extension = SegmentKm(Body, Target, ActiveDestination);
                double aim = Math.Min(Math.Max(3, .24 * radius + .003 * v.horizontalSrfSpeed),
                    Math.Max(1, remaining + extension));
                double correction = Math.Max(-20, Math.Min(20, Math.Atan2(xtk, aim) / Rad));
                return SSARunwayGuidance.Normalize360(legCourse - correction);
            }
            if (_guided && radius > .03 && (JoinCount > 0 || distance < Body.Radius * .00055) &&
                radius < Body.Radius * .00019 && !Target.ProcedurePoint && Target.ArcRadiusKm <= 0)
            {
                double axis = Track(Target, Previous) + 180;
                double local = LocalFrame(v, Target, axis, out double x, out double y);
                double heading = Norm(TrackAngle - local);
                bool missed = remaining < -.03;
                bool reverse = Math.Abs(Norm(TrackAngle - direct)) > 72;
                bool outside = Math.Abs(xtk) > Math.Max(.5, .36 * radius) && Math.Abs(heading) > 20;
                if (JoinCount > 0 && PlannedKm < .001 && missed) ClearJoin();
                bool resize = JoinCount > 0 && _cursor < _arcEnd && PlannedKm > radius &&
                    (radius > _radius * 1.15 || radius < _radius * .69);
                if (resize || (JoinCount == 0 && (missed || reverse || outside)))
                {
                    double leg = SegmentKm(Body, Previous, Target);
                    double lead = Corner(v, ActiveLegIndex, axis).Lead;
                    BuildJoin(x, y, heading * Rad, Math.Max(lead, Math.Min(leg * .25, .18 * radius)), missed,
                        resize ? _sense : 0);
                }
                if (JoinCount > 0) return FollowJoin(v);
            }
            else if (JoinCount > 0) ClearJoin();
            if (remaining <= 0) return direct;
            double intercept = Math.Atan2(xtk, Math.Min(look, remaining)) / Rad;
            return SSARunwayGuidance.Normalize360(legCourse - Math.Max(-80, Math.Min(80, intercept)));
        }
    }
}
