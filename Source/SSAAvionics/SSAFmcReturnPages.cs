using System;
using System.Globalization;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        internal bool ReturnLogging { get; private set; }

        private string NextNamedFix => HasActiveRoute ?
            _active.Item(_active.AtRow(ActiveLegIndex,0,_active.ItemCount)).Name : "-----";
        private double ToNamedFix(Vessel v)
        {
            double distance=LegDistance(v);
            for(int i=ActiveLegIndex;i<_active.Fixes.Count-1 && _active.Item(i).ShapeOnly;i++)
                distance+=SegmentKm(Body,_active.Item(i),_active.Item(i+1));
            return distance;
        }

        // Monitor follows the committed geometry. Reopening RETURN can propose
        // a different join without changing this profile, even during MOD.
        private Row MonitorRow(int n)
        {
            if (n == 6) return new Row(Rule, Pair(ReturnLogging ? "<LOG ON" : "<LOG OFF", "REPLAN>"),
                Key.ReturnLog, Key.OpenReturn);
            if (!_active.IsReturn || !_returnAvailable || !TryGetProgress(out var leg))
                return n == 1 ? new Row("", "NO RETURN DATA") : default;
            Vessel v = _state.Vessel;
            var iaf = _active.Fixes[_active.ManualCount];
            var faf = _active.Fixes[_active.ManualCount + 1];
            double final = SegmentKm(Body, iaf, faf) + SegmentKm(Body, faf, ActiveDestination);
            double slope = Math.Tan(ActiveDestination.Runway.DefaultGsDeg * Rad);
            double td = Finite(DescentKm) ? DescentKm :
                leg.RemainingKm - final - (_active.CruiseM - iaf.AltitudeM) / (1000 * slope);
            double profile = Math.Min(_active.CruiseM, ActiveDestination.AltitudeM + leg.RemainingKm * slope * 1000);
            var path = SSAGlidePath.For(ActiveDestination.Runway.ShortId, ActiveDestination.Runway.DefaultGsDeg, Body.Radius);
            if (path != null)
            {
                double d = leg.RemainingKm*1000;
                profile = Math.Min(_active.CruiseM, _state.Runway.VesselTarget(path, d));
                slope = path.Gradient(d);
            }
            double gs = v.horizontalSrfSpeed;
            switch (n)
            {
                case 1: return new Row(Pair(" ACT TO", "DEST"), Pair(NextNamedFix, ActiveDestination.Name));
                case 2: return new Row(Pair(" TO T/D KM", "DEST KM"), Pair(_finalPassed ? "FINAL" :
                    td > 0 ? ReturnValue(td) : "DESCENT", ReturnValue(leg.RemainingKm)));
                case 3: return new Row(Pair(" PROFILE M", "ABOVE M"), Pair(ReturnValue(profile, "0"),
                    ReturnValue(v.altitude - profile, "+0;-0;0")));
                case 4: return new Row(Pair(" GS M/S", "DESC M/S"), Pair(ReturnValue(gs),
                    gs > 1 && !v.Landed ? ReturnValue(-slope * gs) : "----"));
                case 5:
                    string status = !v.Landed && TryFuelBudget(v, out var fuel) ?
                        FuelStatus(fuel.Seconds, leg.EteSeconds) : "NO DATA";
                    return new Row(Pair(" ENDURANCE", "RES MIN"), Pair(status, _reserveMinutes.ToString()));
                default: return default;
            }
        }

        internal string ReturnSample(double ut, double course)
        {
            if (!ReturnLogging || !_active.IsReturn || !_returnAvailable || !TryGetProgress(out var p)) return null;
            var v = _state.Vessel;
            return string.Format(CultureInfo.InvariantCulture,
                "[SSA RETURN] ut={0:F2} dest={1} leg={2} alt={3:F1} gs={4:F2} vs={5:F2} course={6:F2} xtk={7:F3} km={8:F3} flow={9:F4} kg={10:F2} arrival={11:F2}",
                ut, ActiveDestination.Name, ActiveLegIndex, v.altitude, v.horizontalSrfSpeed, v.verticalSpeed,
                course, LateralKm, p.RemainingKm, p.FlowKgPerSecond,
                TryFuelBudget(v, out var fuel) ? fuel.Mass : double.NaN, p.ArrivalFuelKg);
        }

        private static void Constrain(SSAFmcFix fix, double metres)
        {
            fix.HasAltitudeConstraint = true;
            fix.AltitudeConstraintM = Math.Round(metres);
        }

        private double PreviewReturn(ReturnOption selected)
        {
            if (Modified) return Error("EXEC OR ERASE");
            if (_input.Length != 0 || _delete) return Error();
            if (!_returnAvailable || selected == null) return Error("NO RETURN DATA");
            var start = PresentPosition();
            var o = PlanReturn(start, selected.Runway, selected.Transition);
            if (o == null) return Error(_arrivalReason ?? "NO ENTRY");
            var route=BuildReturn(start,o);
            double result=PreviewReroute(route, o.SkipIaf ? route.ManualCount+1 : 0, false);
            if (result==1 && o.Transition!=null)
            {
                _previewAnchor=start;
                _previewBank=_state.Afds.BankIndex;
                _previewAt=Time.realtimeSinceStartup;
            }
            return result;
        }

        private SSAFmcFix _previewAnchor;
        private float _previewAt;
        private int _previewBank;

        // A pilot may spend minutes reading the CDU. Refresh the pending
        // connection while it is visible, never the active navigation leg.
        private void FollowArrivalPreview()
        {
            if (_previewAnchor==null || _modified.Arrival==null || _previewBank!=_state.Afds.BankIndex ||
                !_returnAvailable || !ProtectedLegsIntact(_modified)) return;
            float now=Time.realtimeSinceStartup;
            if (now>=_previewAt && now-_previewAt<1) return;
            _previewAt=now;
            var start=PresentPosition();
            if (start==null || !OnBody(_previewAnchor,Body.name) || SegmentKm(Body,start,_previewAnchor)<.12) return;
            // Preserve the selected runway and transition, including an AUTO selection.
            var proposal=PlanReturn(start,_modified.Destination,_modified.Arrival);
            if (proposal==null) return;
            var next=BuildReturn(start,proposal);
            next.DirectFrom=start.Clone();
            next.DirectIndex=proposal.SkipIaf ? next.ManualCount+1 : 0;
            if (!ValidRoute(next,true)) return;
            var step=PlanStepModified ? _modified.Item(PlanStepIndex).Name : null;
            _modified=next;
            _previewAnchor=start;
            _stepId=0;
            if (step!=null)
                for(int i=next.DirectIndex;i<next.ItemCount;i++)
                    if (next.Item(i).Name==step) { _stepId=next.Item(i).Id; break; }
            SyncStep();
            ClampPage();
        }

        private FmcRoute BuildReturn(SSAFmcFix start,ReturnOption o)
        {
            var profile = Profile(o);
            var route = new FmcRoute { IsReturn = true, CruiseM = profile.Cruise, Arrival = o.Transition };
            double travelled = 0;
            int number = 0;
            // Split the oceanic portion so even a half-world transfer has short,
            // unambiguous legs. T/D is a moving vertical event, never an LNAV target.
            void AddLeg(SSAFmcFix end, bool iaf)
            {
                double length = SegmentKm(Body, start, end);
                double course = Track(start, end);
                double limit = Math.Min(200, Math.PI * Body.Radius / 6000);
                int pieces = Math.Max(1, (int)Math.Ceiling(length / limit));
                double td = profile.ToTod - travelled;
                double step = length / pieces;
                for (int part = 1; part <= pieces; part++)
                {
                    double km = step * part;
                    if (part == pieces && iaf) break;
                    var fix = NewOccurrence(part == pieces ? end : Project(start, course, km,
                        "RT" + (++number).ToString("00", CultureInfo.InvariantCulture)));
                    double past = Math.Max(0, km - td);
                    // Published arcs are geometry. Keep them clear of artificial
                    // altitude constraints so VNAV can fly the IAF intercept.
                    if (!fix.ProcedurePoint)
                        Constrain(fix, profile.Cruise - 1000 * past * profile.Slope);
                    route.Fixes.Add(fix);
                }
                travelled += length;
                start = end;
            }
            foreach (var via in o.Via) AddLeg(via, false);
            if (!o.SkipIaf) AddLeg(o.Iaf, true);
            AddArrival(route, o.Runway);
            for (int i = route.ManualCount; i < route.Fixes.Count; i++)
                Constrain(route.Fixes[i], route.Fixes[i].AltitudeM);
            return route;
        }

        private static string ReturnValue(double v, string format = "0.0") =>
            Finite(v) && Math.Abs(v) < 1e7 ? Fmt(v, format) : "----";

        private static string ReturnTime(double seconds)
        {
            if (!(seconds >= 0) || seconds > 3599999) return "----";
            int s = (int)Math.Round(seconds);
            return (s / 3600) + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        private Row ReturnRow(int n)
        {
            if (n == 6 && _pageIndex >= 2) return new Row(Rule, "<RETURN", Key.OpenReturn);
            RefreshReturns();
            var o = SelectedReturn();
            if (n == 6) return new Row(Rule, Pair(_pageIndex == 0 ? "<MENU" : "<RETURN",
                o == null ? "" : "PREVIEW>"), _pageIndex == 0 ? Key.Menu : Key.OpenReturn,
                o == null ? Key.None : Key.ReturnPreview);
            if (_pageIndex >= 2)
            {
                int i = (_pageIndex - 2) * 5 + n - 1;
                if (i >= _runways.Count) return n == 1 ? new Row("", "NO RUNWAY DATA") : default;
                // Stable physical keys, even when two proposed route lengths swap rank.
                var r = _runways[i];
                foreach (var choice in _returns)
                {
                    if (choice.Id != r.Name) continue;
                    string label = choice == o ? " SEL" : choice == _returns[0] ? " BEST" : " RWY";
                    return new Row(Pair(label.PadRight(9) + "KM", "FUEL"), Pair("<" + r.Name + "  " +
                        ReturnValue(choice.Km), Profile(choice).Status), Key.ReturnPick, index: i);
                }
                return new Row("", r.Name + "  UNAVAILABLE");
            }
            if (o == null)
                return n == 1 ? new Row(Pair(" DEST", "SELECT"), Pair("-----", "RWYS>"), Key.ReturnDest, Key.ReturnRunways) :
                    n == 4 && IsSsaArrival(FindRunway(_returnId)) ? new Row("", "<ARRIVALS",Key.OpenArrivals) :
                    n == 3 ? new Row("", _runways.Count == 0 ? "NO RUNWAY DATA" : !_returnAvailable ? "OUTSIDE ATMOSPHERE" : "NO ENTRY") : default;
            var p = Profile(o);
            if (_pageIndex == 1)
            {
                switch (n)
                {
                    case 1: return new Row(Pair(" CRZ M", "GS M/S"), Pair(ReturnValue(p.Cruise,"0") +
                        " " + p.Source, ReturnValue(p.CruiseGs,"0")), Key.ReturnAltitude);
                    case 2: return new Row(Pair(" TO T/D KM", "DESC M/S"), Pair(p.ToTod > 0 ? ReturnValue(p.ToTod) : "NOW",
                        ReturnValue(-p.Slope * p.CruiseGs)));
                    case 3: return new Row(Pair(" IAF M", "FAF M"), Pair(ReturnValue(o.Iaf.AltitudeM,"0"),
                        ReturnValue(o.Faf.AltitudeM,"0")));
                    case 4: return new Row(Pair(" FLOW KG/S", "RES MIN"), Pair(ReturnValue(p.Flow,"0.000"), _reserveMinutes.ToString()));
                    case 5: return new Row(Pair(" APPROACH", "ANGLE"), Pair(o.Id + " VIA " +
                        (o.Via.Length == 0 ? "IAF" : o.Via[0].Name), Fmt(o.Runway.Runway.DefaultGsDeg, "0.0") + " DEG"));
                }
            }
            switch (n)
            {
                case 1: return new Row(Pair(" DEST", "SELECT"), Pair(o.Id + (_returnId == null ? " AUTO" : " SEL"),
                    "RWYS>"), Key.ReturnDest, Key.ReturnRunways);
                case 2: return new Row(Pair(" RES MIN", "CRUISE"), Pair(_reserveMinutes.ToString(),
                    "PROFILE>"), Key.ReturnReserve, Key.ReturnProfile);
                case 3: return new Row(Pair(IsSsaArrival(o.Runway) ? " <ARRIVALS KM" : " ROUTE KM", "ETE H:M:S"),
                    Pair(ReturnValue(o.Km), ReturnTime(p.Seconds)), IsSsaArrival(o.Runway) ? Key.OpenArrivals : Key.None);
                case 4: return new Row(Pair(" RANGE KM", "DEST KG"), Pair(ReturnValue(p.Range), ReturnValue(p.Arrival,"0")));
                case 5:
                    var alt = OtherAirport(o);
                    string altStatus = alt == null ? "" : Profile(alt).Status;
                    string labelAlt = altStatus == "NO DATA" ? "ALT UNRATED" :
                        altStatus == "RESERVE" ? "ALT IN RES" : "OTHER APT";
                    if (altStatus == "LOW FUEL") alt = null;
                    return new Row(Pair(" ENDURANCE", labelAlt), Pair(p.Status, alt == null ? "NO ALT" :
                        alt.Id + ">"), right: alt == null ? Key.None : Key.ReturnOther);
            }
            return default;
        }

        private double ReturnAction(Key key, int index)
        {
            if (key == Key.ReturnDest)
            {
                if (_delete) _returnId = null;
                else if (_input.Length == 0) { _pageIndex = 2; return 1; }
                else if (FindRunway(_input) != null) _returnId = _input;
                else return Error("UNKNOWN RUNWAY");
            }
            else if (key == Key.ReturnAltitude || key == Key.ReturnReserve)
            {
                if (_delete)
                {
                    if (key == Key.ReturnAltitude) _cruiseOverride = double.NaN;
                    else _reserveMinutes = 5;
                }
                else if (!int.TryParse(_input, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                    return Error();
                else if (key == Key.ReturnReserve)
                {
                    if (value > 180) return Error("RES 0 TO 180 MIN");
                    _reserveMinutes = value;
                }
                else
                {
                    var o = SelectedReturn();
                    if (o == null || value < o.Iaf.AltitudeM || value >= Body.atmosphereDepth) return Error("CHECK CRZ ALT");
                    _cruiseOverride = value;
                }
            }
            else
            {
                if (_delete || _input.Length > 0) return Error();
                if (key == Key.ReturnPreview) return PreviewReturn(SelectedReturn());
                if (key == Key.ReturnPick) { _returnId = _runways[index].Name; _pageIndex = 0; }
                if (key == Key.ReturnOther) _returnId = OtherAirport(SelectedReturn()).Id;
            }
            ResetInput();
            return 1;
        }
    }
}
