using System;
using System.Collections.Generic;
using System.Globalization;

namespace SSAAvionics
{
    /// <summary>Coordinates are body geodetic degrees. Altitudes are metres MSL.</summary>
    public sealed partial class SSAFmcFix
    {
        public string Name;
        public string BodyName;
        public double Latitude;
        public double Longitude;
        public double AltitudeM;
        public double CourseDeg;
        public double AltitudeConstraintM;
        public bool HasAltitudeConstraint;
        public int AltitudeBound, SpeedLimit; // +1 at/above, -1 at/below, IAS in m/s

        // A catalogue entry can occur several times in one route. Only a route copy keeps the same ID.
        internal int Id;
        internal RunwaySpec Runway;
        internal bool Automatic;
        internal bool User;

        public SSAFmcFix Clone() => (SSAFmcFix)MemberwiseClone();
    }

    /// <summary>Per vessel CDU. Flight guidance only uses the last successfully executed route.</summary>
    public sealed partial class SSAFmc
    {
        private const int MaxFixes = 62;
        private const double Rad = Math.PI / 180;
        private readonly SSAVesselState _state;
        private FmcRoute _active = new FmcRoute();
        private FmcRoute _modified;
        private int _nextFixId;
        // Explicit DIR TO and diversion drafts are tied to the ACT occurrence at selection.
        private int? _rerouteTarget;
        private bool _finalPassed;

        private sealed class FmcRoute
        {
            public SSAFmcFix Origin;
            public SSAFmcFix Destination;
            public SSAFmcFix DirectFrom;
            public int DirectIndex;
            public bool IsReturn;
            public double CruiseM;
            internal string Arrival;
            public readonly List<SSAFmcFix> Fixes = new List<SSAFmcFix>();
            public int ManualCount => Fixes.Count - (Destination == null ? 0 : 2);
            public int ItemCount => Fixes.Count + (Destination == null ? 0 : 1);
            // Keep shape vertices for guidance and map drawing, but present the
            // crew with named fixes and the flown distance between those fixes.
            public int Visible(int first,int end)
            {
                int count=0;
                for (int i=first;i<end;i++) if (!Item(i).ShapeOnly) count++;
                return count;
            }
            public int AtRow(int first,int offset,int end)
            {
                for (int i=first;i<end;i++) if (!Item(i).ShapeOnly && offset--==0) return i;
                return end+offset;
            }
            public SSAFmcFix Item(int i) => i == Fixes.Count ? Destination : Fixes[i];
            public SSAFmcFix From(int i) => DirectFrom != null && i == DirectIndex ? DirectFrom :
                i > 0 ? Fixes[i - 1] : Origin;

            public FmcRoute Clone()
            {
                var copy = new FmcRoute { Origin = Origin?.Clone(), Destination = Destination?.Clone(),
                    DirectFrom = DirectFrom?.Clone(), DirectIndex = DirectIndex,
                    IsReturn = IsReturn, CruiseM = CruiseM, Arrival = Arrival };
                foreach (SSAFmcFix fix in Fixes) copy.Fixes.Add(fix.Clone());
                return copy;
            }

            public int IndexOf(int id)
            {
                for (int i = 0; i < ItemCount; i++)
                    if (Item(i).Id == id) return i;
                return -1;
            }
        }

        public SSAFmc(SSAVesselState state) { _state = state; }

        private FmcRoute Displayed => _modified ?? _active;
        private SSAFmcFix Target => HasActiveRoute ? _active.Fixes[ActiveLegIndex] : null;
        private CelestialBody Body => _state.Vessel?.mainBody;
        public bool Modified => _modified != null;
        public int ActiveLegIndex { get; private set; }
        public IReadOnlyList<SSAFmcFix> ActiveFixes => _active.Fixes;
        public bool HasActiveRoute => _active.Fixes.Count > 0;
        public SSAFmcFix ActiveOrigin => _active.Origin;
        public SSAFmcFix ActiveDestination => _active.Destination;
        public SSAFmcFix RouteOrigin => _active.Origin;
        public SSAFmcFix RouteDestination => _active.Destination;
        public IReadOnlyList<SSAFmcFix> ModifiedFixes => _modified?.Fixes;
        public SSAFmcFix ModifiedOrigin => _modified?.Origin;
        public SSAFmcFix ModifiedDestination => _modified?.Destination;
        internal SSAFmcFix ActiveFrom => HasActiveRoute ? Previous : null;
        internal SSAFmcFix PreviewFrom => Modified ? _modified.From(PreviewLegIndex) : null;
        public double DisplayedFixCount => Displayed.Fixes.Count;
        public double ExecLit() => Modified ? 1.0 : 0.0;

        public double DisplayedFixAltitude(double index)
        {
            int i = (int)Math.Round(index);
            return i >= 0 && i < Displayed.Fixes.Count ? Displayed.Fixes[i].AltitudeConstraintM : 0.0;
        }

        // A stale draft may have removed the new active target. Keep it viewable for ERASE,
        // but never mark a different occurrence as active or commit a changed prefix.
        public int PreviewLegIndex
        {
            get
            {
                if (_rerouteTarget.HasValue) return _modified.DirectIndex;
                if (!Modified || !HasActiveRoute) return ActiveLegIndex;
                int target = _modified.IndexOf(Target.Id);
                return target >= 0 ? target : Math.Min(ActiveLegIndex, _modified.Fixes.Count - 1);
            }
        }

        public void Update()
        {
            if (_state.Vessel == null) return;
            RefreshCatalog();
            BindArrivalStore();
            UpdateProgress(_state.Vessel);
            SyncArrivalStore();
            UpdateNearest();
            if (_page == "RETURN" || _active.IsReturn || _modified?.IsReturn == true)
                SampleLevelFlight();
            if (_rerouteTarget.HasValue && ValidPosition(_state.Vessel) && OnBody(_modified.DirectFrom, Body.name))
            {
                FollowArrivalPreview();
                // Update only the pending PPOS. The executed origin stays fixed for XTK and ND.
                _modified.DirectFrom.Latitude = _state.Vessel.latitude;
                _modified.DirectFrom.Longitude = SSARunwayGuidance.Normalize180(_state.Vessel.longitude);
            }
        }

        private SSAFmcFix NewOccurrence(SSAFmcFix source, bool automatic = false)
        {
            SSAFmcFix fix = source.Clone();
            fix.Id = ++_nextFixId;
            fix.Automatic = automatic;
            fix.AltitudeConstraintM = 0;
            fix.HasAltitudeConstraint = false;
            fix.AltitudeBound = fix.SpeedLimit = 0;
            return fix;
        }

        private static bool SameLocation(SSAFmcFix a, SSAFmcFix b) =>
            Math.Abs(a.Latitude - b.Latitude) < 1e-8 &&
            Math.Abs(SSARunwayGuidance.Normalize180(a.Longitude - b.Longitude)) < 1e-8;

        private static bool SameFix(SSAFmcFix a, SSAFmcFix b) =>
            a == b || (a != null && b != null && a.BodyName == b.BodyName && a.Name == b.Name &&
                a.Runway == b.Runway && SameLocation(a, b) && a.Automatic == b.Automatic && a.User == b.User &&
                a.SpeedLimit == b.SpeedLimit && a.AltitudeBound == b.AltitudeBound &&
                a.HasAltitudeConstraint == b.HasAltitudeConstraint && a.AltitudeConstraintM == b.AltitudeConstraintM);

        private bool MatchesActive(FmcRoute route)
        {
            if (!SameFix(route.Origin, _active.Origin) || !SameFix(route.Destination, _active.Destination) ||
                route.Fixes.Count != _active.Fixes.Count) return false;
            for (int i = 0; i < route.Fixes.Count; i++)
                if (!SameFix(route.Fixes[i], _active.Fixes[i])) return false;
            return true;
        }

        private bool ProtectedLegsIntact(FmcRoute route)
        {
            if (_rerouteTarget.HasValue) return _rerouteTarget.Value == (Target?.Id ?? 0);
            if (!HasActiveRoute) return true;
            if (route.Fixes.Count <= ActiveLegIndex || !SameFix(route.Origin, _active.Origin)) return false;
            for (int i = 0; i <= ActiveLegIndex; i++)
                if (route.Fixes[i].Id != _active.Fixes[i].Id || !SameFix(route.Fixes[i], _active.Fixes[i])) return false;
            return true;
        }

        private static bool ValidRunway(SSAFmcFix fix) =>
            fix != null && fix.Runway != null && fix.Name == fix.Runway.ShortId &&
            fix.Latitude == fix.Runway.GsLat && fix.Longitude == fix.Runway.GsLon;

        // Incomplete endpoints are allowed while building a new route.
        private bool ValidRoute(FmcRoute route, bool executing)
        {
            if (!ValidBody(Body) || route.Fixes.Count > MaxFixes || route.ManualCount < 0) return false;
            if (executing && route.DirectFrom == null && (route.Origin == null || route.Destination == null))
                return false;
            if (executing && route.Fixes.Count == 0) return false;
            if (route.DirectFrom != null && (route.DirectIndex < 0 || route.DirectIndex >= route.Fixes.Count ||
                !OnBody(route.DirectFrom, Body.name) || !ValidCoordinates(route.DirectFrom.Latitude, route.DirectFrom.Longitude) ||
                !ValidSegment(route.DirectFrom, route.Fixes[route.DirectIndex]))) return false;
            if (route.Origin != null && !ValidRunway(route.Origin)) return false;
            if (route.Destination != null && !ValidRunway(route.Destination)) return false;
            string body = Body.name;
            SSAFmcFix previous = null;
            for (int i = -1; i < route.ItemCount; i++)
            {
                SSAFmcFix fix = i < 0 ? route.Origin : route.Item(i);
                if (i == -1 && fix == null) continue;
                if (fix == null || !OnBody(fix, body) || !ValidCoordinates(fix.Latitude, fix.Longitude) ||
                    !Finite(fix.AltitudeM) || (previous != null && !ValidSegment(previous, fix))) return false;
                bool approach = i >= route.ManualCount && i < route.Fixes.Count;
                if (approach != fix.Automatic) return false;
                if (approach && (fix.Runway != route.Destination.Runway ||
                    fix.Name != route.Destination.Name + (i == route.ManualCount ? " IAF" : " FAF"))) return false;
                previous = fix;
            }
            return true;
        }

        private double SaveEdit(FmcRoute candidate)
        {
            if (_rerouteTarget.HasValue) return Error("EXEC OR ERASE");
            if (Modified && !ProtectedLegsIntact(_modified)) return Error("ROUTE CHANGED");
            if (!ProtectedLegsIntact(candidate) || !ValidRoute(candidate, false)) return Error();
            bool hadDraft = Modified;
            _modified = MatchesActive(candidate) ? null : candidate;
            ResetInput();
            if (hadDraft && !Modified) ResetStep();
            else SyncStep();
            ClampPage();
            return 1;
        }

        private double SelectRunway(SSAFmcFix runway, bool arrival)
        {
            if (Displayed.Arrival!=null) return Error("USE ARRIVALS");
            if (runway != null && !ValidRunway(runway)) return Error();
            if (SameFix(arrival ? Displayed.Destination : Displayed.Origin, runway))
            {
                ResetInput();
                return 1;
            }
            if (HasActiveRoute && (!arrival || Target.Automatic || runway == null)) return Error();
            FmcRoute route = Displayed.Clone();
            if (!arrival) route.Origin = runway == null ? null : NewOccurrence(runway);
            else
            {
                if (route.Destination != null) route.Fixes.RemoveRange(route.ManualCount, 2);
                route.Destination = null;
                if (runway != null && SameFix(runway, ActiveDestination))
                {
                    // Returning to the original arrival also restores any executed constraints.
                    route.Destination = ActiveDestination.Clone();
                    for (int i = _active.ManualCount; i < _active.Fixes.Count; i++)
                        route.Fixes.Add(_active.Fixes[i].Clone());
                }
                else if (runway != null)
                {
                    AddArrival(route, runway);
                }
            }
            return SaveEdit(route);
        }

        private void AddArrival(FmcRoute route, SSAFmcFix runway)
        {
            route.Destination = NewOccurrence(runway);
            route.Fixes.Add(NewOccurrence(MakeApproachFix(runway.Runway, 25, "IAF"), true));
            route.Fixes.Add(NewOccurrence(MakeApproachFix(runway.Runway, 10, "FAF"), true));
        }

        private double EditFix(int index)
        {
            FmcRoute route = Displayed;
            bool existing = index < route.Fixes.Count;
            if (!_delete && _input.Length == 0)
                return existing ? CopyFix(route.Fixes[index]) : 0;
            if (route.Arrival!=null) return Error("USE ARRIVALS");
            if (HasActiveRoute && index <= ActiveLegIndex) return Error();
            if (_delete)
            {
                if (!existing || route.Fixes[index].Automatic) return Error();
                route = route.Clone();
                route.Fixes.RemoveAt(index);
            }
            else
            {
                if (index > route.ManualCount || route.Fixes.Count >= MaxFixes) return Error();
                SSAFmcFix fix = ResolveWaypoint();
                if (fix == null) return 0;
                route = route.Clone();
                route.Fixes.Insert(index, NewOccurrence(fix));
            }
            return SaveEdit(route);
        }

        private double EditAltitude(int index)
        {
            if (Displayed.Arrival!=null && Displayed.Fixes[index].ProcedurePoint) return Error("PROCEDURE LEG");
            if (!_delete && _input.Length == 0) return 0;
            if (HasActiveRoute && index <= ActiveLegIndex) return Error();
            var route = Displayed.Clone();
            if (!ParseRestriction(route.Fixes[index], _delete ? "" : _input)) return Error();
            return SaveEdit(route);
        }

        public double Exec()
        {
            if (!Modified) return 0;
            if (!ProtectedLegsIntact(_modified)) return Error("ROUTE CHANGED");
            if (_rerouteTarget.HasValue)
            {
                SSAFmcFix position = PresentPosition();
                if (position == null || !OnBody(_modified.DirectFrom, position.BodyName) ||
                    !ValidSegment(position, _modified.Fixes[_modified.DirectIndex])) return Error();
                if (_modified.IsReturn)
                {
                    int i=_modified.DirectIndex;
                    var first=_modified.Fixes[i];
                    var next=_modified.Item(i+1);
                    if (!_returnAvailable || SegmentKm(Body, position, first) < (first.ProcedurePoint ? .12 : .5) ||
                        TrackChange(position,first,next)>125 ||
                        (_modified.Arrival!=null && HasArrivalTrack &&
                        Math.Abs(Norm(SSAAfdsController.GroundTrack(_state.Vessel)-Track(position,first)))>45) ||
                        (_modified.Arrival!=null && !ArrivalStillFeasible(position,_modified)))
                        return Error("REPLAN RETURN");
                }
                _modified.DirectFrom = position;
            }
            if (!ValidRoute(_modified, true)) return Error();
            bool tune = _modified.Destination != null && (_modified.IsReturn || !SameFix(_modified.Destination, ActiveDestination));
            int target = PreviewLegIndex;
            if (_rerouteTarget.HasValue || target < _modified.Fixes.Count - 1) _finalPassed = false;
            _active = _modified;
            RouteRevision++;
            ClearJoin();
            if (_active.IsReturn) _returnId = ActiveDestination.Name;
            else ReturnLogging = false;
            ActiveLegIndex = target;
            if (_alternate == ActiveDestination?.Runway) _alternate = null;
            Erase();
            if (tune) _state.Runway.TuneFrequency(ActiveDestination.Runway.FrequencyMHz);
            SyncArrivalStore();
            return 1;
        }

        private double Erase()
        {
            _modified = null;
            _rerouteTarget = null;
            _previewAnchor = null;
            ResetInput();
            ResetStep();
            ClampPage();
            return 1;
        }

        private readonly bool[] _planVisible = new bool[2];
        private int _stepId;
        public int PlanStepIndex { get; private set; } = -1;
        public bool PlanStepModified => PlanStepIndex >= 0 && Modified;
        private bool CanStep => (_planVisible[0] || _planVisible[1]) && Displayed.ItemCount > PreviewLegIndex &&
            Body != null && OnBody(Displayed.Item(PreviewLegIndex), Body.name);

        /// <summary>The ND reports actual NAV/PLN visibility after resolving its per side view.</summary>
        public void SetPlanVisible(int side, bool visible)
        {
            if (side < 0 || side >= _planVisible.Length || _planVisible[side] == visible) return;
            _planVisible[side] = visible;
            SyncStep();
        }

        private void ResetStep()
        {
            _stepId = 0;
            SyncStep();
        }

        private void SyncStep()
        {
            int i = _stepId == 0 || !CanStep ? -1 : Displayed.IndexOf(_stepId);
            if (i < PreviewLegIndex)
            {
                _stepId = 0;
                i = -1;
            }
            PlanStepIndex = i;
            for (int side = 0; side < _planVisible.Length; side++)
                _state.NdPlnCentre[side] = _planVisible[side] ? i : -1;
        }

        private double Step()
        {
            if (!CanStep) return 0;
            int first = PreviewLegIndex;
            int next = PlanStepIndex < 0 ? Displayed.AtRow(first,_pageIndex * LegsPerPage,Displayed.ItemCount)
                : Displayed.AtRow(PlanStepIndex+1,0,Displayed.ItemCount);
            if (next >= Displayed.ItemCount) next = Displayed.AtRow(first,0,Displayed.ItemCount);
            _pageIndex = Displayed.Visible(first,next) / LegsPerPage;
            _stepId = Displayed.Item(next).Id;
            SyncStep();
            return 1;
        }

        private SSAFmcFix Previous => _active.From(ActiveLegIndex);

        // The existing 1 km ILS handoff applies to a runway approach. A standalone
        // waypoint may be less than a kilometre away when a direct is executed.
        private double EndGateKm(double leg) => ActiveDestination != null ? 1.0 : Math.Min(.1, leg * .15);

        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        private static bool ValidBody(CelestialBody body) =>
            body != null && body.Radius > 0 && Finite(body.Radius) && !string.IsNullOrEmpty(body.name);
        private static bool ValidPosition(Vessel v) =>
            v != null && ValidBody(v.mainBody) && ValidCoordinates(v.latitude, v.longitude);

        // A coincident pair or an antipode has no unique great circle heading.
        private bool ValidSegment(SSAFmcFix a, SSAFmcFix b)
        {
            double length = SegmentKm(Body, a, b);
            return length >= .001 && length < Body.Radius * .001 * (Math.PI - 1e-5);
        }

        public bool TryGetLnavCourse(Vessel vessel, out double course)
        {
            course = 0.0;
            if (!ValidPosition(vessel) || !OnBody(Target, vessel.mainBody.name) || _finalPassed) return false;
            if (ActiveLegIndex == _active.Fixes.Count - 1 &&
                DistanceToFixKm(vessel, Target) <= EndGateKm(SegmentKm(vessel.mainBody, Previous, Target)) && PlannedKm <= 1.0) return false;
            double xtk = CrossTrackKm(vessel);
            // Rotate the initial course into the local tangent plane on long great circle legs.
            double start = Bearing(Previous.Latitude, Previous.Longitude, Target.Latitude, Target.Longitude);
            double legCourse = start;
            if (DistanceToFixKm(vessel, Previous) > .001)
            {
                double outbound = Bearing(Previous.Latitude, Previous.Longitude, vessel.latitude, vessel.longitude);
                double inbound = Bearing(vessel.latitude, vessel.longitude, Previous.Latitude, Previous.Longitude) + 180;
                legCourse += SSARunwayGuidance.Normalize180(inbound - outbound);
            }
            double remaining=SegmentKm(vessel.mainBody,Previous,Target)-AlongTrackKm(Previous,Target,vessel);
            course=Intercept(vessel,legCourse,remaining,xtk);
            return Finite(course);
        }

        private void UpdateProgress(Vessel vessel)
        {
            if (!ValidPosition(vessel) || !OnBody(Target, vessel.mainBody.name) || _finalPassed) return;
            double leg = SegmentKm(Body, Previous, Target);
            double remaining = leg - AlongTrackKm(Previous, Target, vessel);
            double inbound = Track(Target, Previous) + 180;
            LateralKm = CrossTrackKm(vessel);
            AlongRemainingKm = remaining;
            double distance = DistanceToFixKm(vessel, Target);
            bool final = ActiveLegIndex == _active.Fixes.Count - 1;
            double gate = final ? EndGateKm(leg) : Math.Min(.03, leg * .15);
            if (JoinCount > 0)
            {
                MeasureJoin(vessel);
                if (JoinCount > 0)
                {
                    // Only the last straight can enter the next turn. A crossing
                    // of the target halfway around a rejoin cannot consume it.
                    if (_closest < _join.Count - 2) return;
                    remaining = SegmentKm(Body, _join[_closest].Geo, Target) -
                        AlongTrackKm(_join[_closest].Geo, Target, vessel);
                    inbound = Track(Target, _join[_closest].Geo) + 180;
                }
            }
            bool arc = Target.ArcRadiusKm > 0;
            bool throughArc = arc && ArcSegment(ActiveLegIndex);
            if (throughArc) LateralKm -= ArcOffset(ActiveLegIndex, leg, leg - remaining);
            UpdateRollout(vessel, inbound, leg - remaining);
            var turn = Corner(vessel, ActiveLegIndex, inbound);
            double lead = turn.Lead;
            bool inboundTrack = !Finite(TrackAngle) || Math.Abs(Norm(TrackAngle - inbound)) < 65;
            double past = Math.Max(gate, Math.Min(.65, Math.Max(.55, vessel.horizontalSrfSpeed * .0012)));
            double corridor = final && ActiveDestination != null ? 1 : Math.Min(1, leg * .25);
            double tolerance = arc ? Math.Max(.45, Math.Min(2, Target.ArcRadiusKm * .14)) :
                Math.Min(corridor, Math.Max(.15, lead * .2));
            bool crossing = inboundTrack && Math.Abs(LateralKm) <= tolerance &&
                remaining >= -past && remaining <= lead;
            // The IAF and FAF are stations on the final course. A settled,
            // forward crossing may continue correcting XTK beyond the IAF.
            bool finalCourse = _guided && Target.Automatic && ActiveDestination != null &&
                Math.Abs(Norm(TrackAngle - inbound)) < 30 && Math.Abs(LateralKm) < (final ? 1 : 2) &&
                remaining >= -past && remaining <= 0;
            // On a sampled procedure the next chord lies ahead even when a
            // displaced aircraft has missed the vertex by more than one gate.
            bool passedArc = throughArc && inboundTrack && remaining <= 0 && remaining >= -leg;
            if (distance > gate && !crossing && !finalCourse && !passedArc) return;
            LegEvent = (final ? "END " : remaining > .05 ? "FLYBY " : "PASS ") + Target.Name;
            var pivot = Target;
            ClearJoin(!final && _rollingOut && turn.Cut <= 0);
            if (final)
            {
                _finalPassed = true;
                return;
            }
            ActiveLegIndex++;
            _joinLeg = ActiveLegIndex;
            if (arc && !ArcSegment(ActiveLegIndex)) BeginRollout(pivot.ArcRadiusKm, vessel);
            if (_guided && turn.Cut > 0 && remaining > gate)
                StartFlyby(vessel, pivot, inbound, remaining, turn);
            else
            {
                LateralKm = CrossTrackKm(vessel);
                AlongRemainingKm = SegmentKm(Body, Previous, Target) - AlongTrackKm(Previous, Target, vessel);
            }
            SyncStep();
            ClampPage();
        }

        internal double ApproachDistanceKm(Vessel v)
        {
            return Target != null && (Target.Automatic || Target.ProcedurePoint || Target.ArcRadiusKm > 0) &&
                ActiveDestination != null && ValidPosition(v) && OnBody(ActiveDestination, v.mainBody.name)
                ? DistanceToFixKm(v, ActiveDestination) : double.PositiveInfinity;
        }

        private static double AlongTrackKm(SSAFmcFix previous, SSAFmcFix target, Vessel vessel)
        {
            double radius = vessel.mainBody.Radius * 0.001;
            double angle = DistanceToFixKm(vessel, previous) / radius;
            double offset = Bearing(previous.Latitude, previous.Longitude, vessel.latitude, vessel.longitude)
                - Bearing(previous.Latitude, previous.Longitude, target.Latitude, target.Longitude);
            return Math.Atan2(Math.Sin(angle) * Math.Cos(offset * Rad), Math.Cos(angle)) * radius;
        }

        private static double DistanceToFixKm(Vessel vessel, SSAFmcFix fix) =>
            GreatCircleKm(vessel.mainBody, vessel.latitude, vessel.longitude, fix.Latitude, fix.Longitude);

        private static double SegmentKm(CelestialBody body, SSAFmcFix a, SSAFmcFix b) =>
            GreatCircleKm(body, a.Latitude, a.Longitude, b.Latitude, b.Longitude);

        private static double GreatCircleKm(CelestialBody body, double lat1, double lon1, double lat2, double lon2)
        {
            double dp = (lat2 - lat1) * Rad, dl = (lon2 - lon1) * Rad;
            double a = Math.Sin(dp * 0.5) * Math.Sin(dp * 0.5) + Math.Cos(lat1 * Rad) * Math.Cos(lat2 * Rad) *
                Math.Sin(dl * 0.5) * Math.Sin(dl * 0.5);
            return body.Radius * 0.002 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        }

        private double CrossTrackKm(Vessel vessel)
        {
            double radius = vessel.mainBody.Radius * 0.001;
            double d13 = DistanceToFixKm(vessel, Previous) / radius;
            double brg13 = Bearing(Previous.Latitude, Previous.Longitude, vessel.latitude, vessel.longitude);
            double brg12 = Bearing(Previous.Latitude, Previous.Longitude, Target.Latitude, Target.Longitude);
            return radius * Math.Asin(Math.Max(-1, Math.Min(1, Math.Sin(d13) * Math.Sin((brg13 - brg12) * Rad))));
        }

        private static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * Rad, p2 = lat2 * Rad, dl = (lon2 - lon1) * Rad;
            return SSARunwayGuidance.Normalize360(Math.Atan2(Math.Sin(dl) * Math.Cos(p2),
                Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl)) / Rad);
        }
    }
}
