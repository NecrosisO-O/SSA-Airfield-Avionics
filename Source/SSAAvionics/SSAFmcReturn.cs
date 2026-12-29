using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        // Positions and courses are body fixed. Distances below are in km, heights in m MSL.
        private sealed class ReturnOption
        {
            internal SSAFmcFix Runway, Iaf, Faf;
            internal SSAFmcFix[] Via;
            internal double Km = double.PositiveInfinity;
            internal string Transition;
            internal bool SkipIaf;
            internal double TurnGs, TurnAt;
            internal string Id => Runway.Name;
        }

        private readonly List<ReturnOption> _returns = new List<ReturnOption>();
        private string _returnId;
        private int _reserveMinutes = 5;
        private double _cruiseOverride = double.NaN;
        private float _optionsTime = float.NegativeInfinity;
        private double _optionsLat, _optionsLon;
        private bool _returnAvailable => ValidPosition(_state.Vessel) && Body.atmosphere &&
            Finite(_state.Vessel.altitude) && _state.Vessel.altitude < Body.atmosphereDepth;

        private void ResetReturn()
        {
            ReturnLogging = false;
            _returns.Clear();
            _returnId = null;
            _optionsTime = _fuelTime = float.NegativeInfinity;
            _cruiseOverride = double.NaN;
            _level = _best = default;
            ResetArrivals();
        }

        private SSAFmcFix Project(SSAFmcFix from, double course, double km, string name)
        {
            double lat = from.Latitude * Rad, brg = course * Rad, angle = km * 1000 / Body.Radius;
            // Work in the departure meridian's Cartesian frame. At a pole the
            // standard longitude formula loses both atan2 terms to cos(latitude).
            double north = Math.Sin(angle) * Math.Cos(brg);
            double x = Math.Cos(lat) * Math.Cos(angle) - Math.Sin(lat) * north;
            double y = Math.Sin(angle) * Math.Sin(brg);
            double z = Math.Sin(lat) * Math.Cos(angle) + Math.Cos(lat) * north;
            double phi = Math.Atan2(z, Math.Sqrt(x*x + y*y));
            double dl = Math.Atan2(y, x);
            return new SSAFmcFix { Name = name, BodyName = Body.name, Latitude = phi / Rad,
                Longitude = SSARunwayGuidance.Normalize180(from.Longitude + dl / Rad) };
        }

        private static double Track(SSAFmcFix a, SSAFmcFix b) =>
            Bearing(a.Latitude, a.Longitude, b.Latitude, b.Longitude);

        private static double TrackChange(SSAFmcFix a, SSAFmcFix b, SSAFmcFix c) =>
            Math.Abs(SSARunwayGuidance.Normalize180(Track(b, c) - Track(b, a) - 180));

        private ReturnOption PlanReturn(SSAFmcFix start, SSAFmcFix runway, string transition = null)
        {
            var o = new ReturnOption { Runway = runway, Iaf = MakeApproachFix(runway.Runway, 25, "IAF"),
                Faf = MakeApproachFix(runway.Runway, 10, "FAF") };
            if (IsSsaArrival(runway) && (transition != null || HasArrivalTrack))
                return PlanArrival(start, o, transition ?? "AUTO");
            double approach = SegmentKm(Body, o.Iaf, o.Faf) + SegmentKm(Body, o.Faf, o.Runway);
            // Size the descent before offering the MOD route. Never amend an ACT
            // route behind the crew's back. Reserve space for the transition to idle.
            var aircraft = _state.Vessel;
            double gs = aircraft.horizontalSrfSpeed;
            double height = aircraft.altitude - o.Iaf.AltitudeM;
            double minimum = 0, turnRadius = 0;
            if (height > 50 && !aircraft.Landed && gs > 10 && Finite(gs))
            {
                double incline = Math.Tan(runway.Runway.DefaultGsDeg*Rad);
                double lag = Math.Max(2, Math.Min(15, _state.Afds.Vnav.IdleResponse));
                minimum = approach + .001*(height / Math.Max(.01,incline) + gs*lag);
                double g = Body.gravParameter / Math.Pow(Body.Radius + aircraft.altitude,2);
                int bank = _state.Afds.BankIndex==0 ? 15 : _state.Afds.PlanningBankDeg;
                turnRadius = .001*gs*gs / Math.Max(.01,g*Math.Tan(bank*Rad));
            }
            bool extending = false;
            double shortestExtension = double.PositiveInfinity;
            // Each candidate ends on the inbound course. Include the entry and circuit,
            // not just distance to the airport, in the cost used for runway selection.
            void Consider(params SSAFmcFix[] via)
            {
                SSAFmcFix previous = start;
                double km = approach, cut = 0;
                for (int i = 0; i <= via.Length; i++)
                {
                    SSAFmcFix current = i == via.Length ? o.Iaf : via[i];
                    SSAFmcFix next = i == via.Length ? o.Faf : i + 1 == via.Length ? o.Iaf : via[i+1];
                    double leg = SegmentKm(Body, previous, current);
                    if (leg < (i == 0 ? 4 : 1) || !ValidSegment(previous, current) ||
                        TrackChange(previous, current, next) > (i == via.Length ? 45 : 115)) return;
                    if (extending)
                    {
                        double angle = TrackChange(previous, current, next)*Rad;
                        double lead = Math.Tan(.5*angle)*turnRadius;
                        // The speed planner can slow for a tighter turn, but a tiny
                        // leg would leave no useful deceleration distance.
                        double available = Math.Min(leg, SegmentKm(Body,current,next));
                        cut += Math.Min(.35*available, Math.Max(0,2*lead - angle*turnRadius));
                    }
                    km += leg;
                    previous = current;
                }
                if (extending)
                {
                    if (km-cut >= minimum && km < shortestExtension)
                    {
                        shortestExtension = o.Km = km;
                        o.Via = via;
                    }
                    return;
                }
                if (km < o.Km) { o.Km = km; o.Via = via; }
            }

            double back = Track(o.Iaf, o.Faf) + 180;
            // At the antipode there is no unique shortest heading. Pick the plane of
            // the final approach and split it before asking LNAV for a bearing.
            double quarter = Math.PI * Body.Radius / 2000;
            if (SegmentKm(Body, start, o.Iaf) > 2 * quarter - 5)
            {
                Consider(Project(o.Iaf, back, quarter, "MID"));
                if (o.Via != null) return o;
            }
            Consider();
            if (o.Via != null && o.Km >= minimum) return o;
            var join = Project(o.Iaf, back, 18, "JOIN");
            Consider(join);
            double inbound = Track(join, o.Iaf);
            for (int side = -1; side <= 1; side += 2)
            {
                var entry = Project(join, inbound + 90 * side, 22, "BASE");
                Consider(entry, join);
                // Arriving from the far side of the runway may otherwise demand a U-turn.
                var downwind = Project(entry, Track(entry, join) + 90 * side, 40, "DOWNWIND");
                Consider(downwind, entry, join);
                // When already inside the circuit, extend out before turning onto
                // the downwind leg. Reversing directly over BASE is not flyable.
                if (o.Via == null) Consider(Project(join, inbound, 40, "OUT"), downwind, entry, join);
            }
            if (o.Via != null && o.Km < minimum && minimum < quarter)
            {
                // Prefer a single dogleg. Add a parallel downwind leg only when
                // the aircraft would otherwise reverse course over the base turn.
                extending = true;
                double scale = Math.Max(12, Math.Max(minimum-approach, turnRadius*2.1));
                foreach (double factor in new[]{.22, .30, .40, .55, .72, 1.0})
                {
                    double span = Math.Min(quarter*.5,scale*factor);
                    var final = Project(o.Iaf, back, span, "JOIN");
                    double axis = Track(final,o.Iaf);
                    for (int side=-1; side<=1; side+=2)
                    {
                        var entry = Project(final,axis+side*90,span,"BASE");
                        Consider(entry,final);
                        foreach (double length in new[]{.7, 1.5})
                        {
                            var outbound = Project(entry,Track(entry,final)+side*90,span*length,"DOWNWIND");
                            Consider(outbound,entry,final);
                        }
                    }
                }
            }
            return o.Via == null ? null : o;
        }

        private void RefreshReturns(bool force = false)
        {
            var v = _state.Vessel;
            if (!_returnAvailable || _runways.Count == 0)
            {
                _returns.Clear();
                _optionsTime = float.NegativeInfinity;
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (!force && now >= _optionsTime && now - _optionsTime < 1 &&
                GreatCircleKm(Body, v.latitude, v.longitude, _optionsLat, _optionsLon) < 1) return;
            _optionsLat = v.latitude;
            _optionsLon = v.longitude;
            _optionsTime = now;
            _returns.Clear();
            var start = PresentPosition();
            foreach (var runway in _runways)
            {
                if (!OnBody(runway, Body.name)) continue;
                var option = PlanReturn(start, runway);
                if (option != null) _returns.Add(option);
            }
            _returns.Sort((a, b) => a.Km == b.Km ? string.CompareOrdinal(a.Id, b.Id) : a.Km.CompareTo(b.Km));
        }

        private ReturnOption SelectedReturn()
        {
            foreach (var r in _returns) if (r.Id == _returnId) return r;
            return _returnId == null && _returns.Count > 0 ? _returns[0] : null;
        }

        private ReturnOption OtherAirport(ReturnOption selected)
        {
            // The two ends of the same runway are not separate alternate airports.
            foreach (var option in _returns)
                if (option.Runway.Runway.AirportId != selected.Runway.Runway.AirportId) return option;
            return null;
        }

        private struct ReturnProfile
        {
            internal double Cruise, CruiseGs, ToTod, Slope, Seconds, Range, Arrival, Flow;
            internal string Status, Source;
        }

        private struct LevelSample
        {
            internal float Time;
            internal double Alt, Gs, Efficiency;
            internal int Count, Parts;
        }
        private LevelSample _level;

        // Retain only sustained, recently demonstrated level-flight performance. The
        // recommendation is separate from the current-rate endurance prediction.
        private void SampleLevelFlight()
        {
            var v = _state.Vessel;
            float now = Time.realtimeSinceStartup;
            if (_level.Count > 0 && now >= _level.Time && now - _level.Time < 1) return;
            if (!_returnAvailable || v.Landed || !(Math.Abs(v.verticalSpeed) < 3) ||
                !(v.horizontalSrfSpeed > 10) || !Finite(v.horizontalSrfSpeed) || !TryFuelBudget(v, out var budget))
            {
                _level = default;
                return;
            }
            double gs = v.horizontalSrfSpeed;
            if (now < _level.Time || now - _level.Time > 3 || _level.Parts != _fuelParts ||
                Math.Abs(_level.Gs - gs) > gs * .08 || Math.Abs(_level.Alt - v.altitude) > 120)
                _level = default;
            _level.Time = now;
            _level.Parts = _fuelParts;
            double weight = 1.0 / Math.Min(20, ++_level.Count);
            _level.Gs += (gs - _level.Gs) * weight;
            _level.Alt += (v.altitude - _level.Alt) * weight;
            _level.Efficiency += (gs / budget.Flow - _level.Efficiency) * weight;
            if (_level.Count >= 10 && (!RecentCruise || _level.Efficiency >= _best.Efficiency ||
                Math.Abs(_best.Alt - _level.Alt) < 120 && Math.Abs(_best.Gs - _level.Gs) < 5)) _best = _level;
        }

        private LevelSample _best;
        private bool RecentCruise => _best.Count >= 10 && _best.Parts == _state.Vessel.parts?.Count &&
            Time.realtimeSinceStartup >= _best.Time && Time.realtimeSinceStartup - _best.Time <= 300;

        private string FuelStatus(double available, double required) => !Finite(required) ? "NO DATA" :
            required > available ? "LOW FUEL" : required + 60 * _reserveMinutes > available ? "RESERVE" : "FUEL OK";

        private ReturnProfile Profile(ReturnOption o)
        {
            var v = _state.Vessel;
            var p = new ReturnProfile { Status = "NO DATA", Flow = double.NaN, Range = double.NaN,
                Arrival = double.NaN, Seconds = double.NaN, CruiseGs = double.NaN };
            double gs = v.horizontalSrfSpeed;
            bool moving = !v.Landed && gs > 1 && Finite(gs);
            if (moving)
            {
                p.Seconds = o.Km * 1000 / gs;
                if (TryFuelBudget(v, out var fuel))
                {
                    p.Flow = fuel.Flow;
                    p.Range = Math.Max(0, fuel.Seconds - 60 * _reserveMinutes) * gs * .001;
                    p.Arrival = fuel.Arrival(p.Seconds);
                    p.Status = FuelStatus(fuel.Seconds, p.Seconds);
                }
            }
            bool learned = RecentCruise;
            p.Source = learned ? "LEARNED" : "CURRENT";
            double h = learned ? _best.Alt : v.altitude;
            if (Finite(_cruiseOverride)) { h = _cruiseOverride; p.Source = "MANUAL"; }
            if (learned) p.CruiseGs = Math.Round(_best.Gs);
            else if (moving) p.CruiseGs = Math.Round(gs);
            p.Slope = Math.Tan(o.Runway.Runway.DefaultGsDeg * Rad);
            double toIaf = o.Km - SegmentKm(Body, o.Iaf, o.Faf) - SegmentKm(Body, o.Faf, o.Runway);
            // Avoid recommending a climb immediately followed by an infeasible descent.
            double ceiling = o.Iaf.AltitudeM + toIaf * 1000 * p.Slope;
            p.Cruise = Math.Max(o.Iaf.AltitudeM, Math.Round(h / 50) * 50);
            if (p.Cruise > ceiling && !Finite(_cruiseOverride))
            {
                p.Cruise = Math.Max(o.Iaf.AltitudeM, Math.Floor(ceiling / 50) * 50);
                p.Source = "DESCEND";
            }
            p.ToTod = toIaf - (p.Cruise - o.Iaf.AltitudeM) / (1000 * p.Slope);
            if (v.altitude > ceiling + 50) p.Source = "HIGH";
            return p;
        }
    }
}
