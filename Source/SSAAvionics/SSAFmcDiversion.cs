using System;
using System.Collections.Generic;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private readonly List<SSAFmcFix> _nearest = new List<SSAFmcFix>();
        private RunwaySpec _alternate;
        private bool _divert;

        // Return guidance can query the selected alternate without changing ACT or the radio.
        public RunwaySpec AlternateRunway => _alternate != null && Body != null &&
            string.Equals(_alternate.BodyName, Body.name, StringComparison.OrdinalIgnoreCase) ? _alternate : null;

        public bool TryGetNearestRunway(int rank, out RunwaySpec runway, out double km, out double bearing)
        {
            runway = null;
            km = bearing = double.NaN;
            Vessel v = _state.Vessel;
            if (!ValidPosition(v) || rank < 0 || rank >= _nearest.Count || !OnBody(_nearest[rank], Body.name))
                return false;
            runway = _nearest[rank].Runway;
            km = DistanceToFixKm(v, _nearest[rank]);
            bearing = Bearing(v.latitude, v.longitude, runway.GsLat, runway.GsLon);
            return true;
        }

        private void UpdateNearest()
        {
            Vessel v = _state.Vessel;
            if (!ValidPosition(v))
            {
                _nearest.Clear();
                if (_page == "NEAREST") ClampPage();
                return;
            }
            // The database is small. Insertion sort avoids allocating a comparison delegate each tick.
            if (_nearest.Count != _runways.Count)
            {
                _nearest.Clear();
                _nearest.AddRange(_runways);
            }
            for (int i = 1; i < _nearest.Count; i++)
            {
                var item = _nearest[i];
                double range = DistanceToFixKm(v, item);
                int j = i;
                while (j > 0 && DistanceToFixKm(v, _nearest[j - 1]) > range)
                {
                    _nearest[j] = _nearest[j - 1];
                    j--;
                }
                _nearest[j] = item;
            }
        }

        private SSAFmcFix PresentPosition()
        {
            Vessel v = _state.Vessel;
            return ValidPosition(v) ? new SSAFmcFix { Name = "PPOS", BodyName = Body.name, Latitude = v.latitude,
                Longitude = SSARunwayGuidance.Normalize180(v.longitude) } : null;
        }

        private double PreviewDirect(int index)
        {
            if (Modified) return Error("EXEC OR ERASE");
            if (_delete || !ValidPosition(_state.Vessel)) return Error();
            var route = _active.Clone();
            // An explicit DIR TO cancels the published transition and its
            // automatic LOC interlock, even if it rejoins the same final.
            route.Arrival = null;
            route.IsReturn = false;
            if (index < 0)
            {
                SSAFmcFix fix = ResolveWaypoint();
                if (fix == null) return 0;
                // A named direct rejoins at the first matching remaining occurrence.
                for (int i = ActiveLegIndex; i < route.Fixes.Count; i++)
                {
                    var candidate = route.Fixes[i];
                    if (candidate.Name == fix.Name && candidate.Runway == fix.Runway && SameLocation(candidate, fix))
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0)
                {
                    // Rejoin the current leg after the inserted point. Keep an approach pair together.
                    index = Math.Min(ActiveLegIndex, route.ManualCount);
                    route.Fixes.Insert(index, NewOccurrence(fix));
                }
            }
            else if (_input.Length > 0) return Error();
            return PreviewReroute(route, index, false);
        }

        private double PreviewReroute(FmcRoute route, int index, bool divert)
        {
            route.DirectFrom = PresentPosition();
            route.DirectIndex = index;
            if (route.DirectFrom == null || !ValidRoute(route, true)) return Error();
            _rerouteTarget = Target?.Id ?? 0;
            _divert = divert;
            _modified = route;
            ResetInput();
            ResetStep();
            Show("LEGS");
            return 1;
        }

        // Return pages call this only on explicit pilot selection. EXEC still belongs to the CDU.
        public bool TryPreviewDivert(string shortId)
        {
            if (Modified) { Error("EXEC OR ERASE"); return false; }
            SSAFmcFix runway = FindRunway(shortId);
            if (runway == null || !ValidPosition(_state.Vessel)) { Error(); return false; }
            var route = new FmcRoute { Origin = OnBody(ActiveOrigin, Body.name) ? ActiveOrigin.Clone() : null };
            AddArrival(route, runway);
            return PreviewReroute(route, 0, true) == 1;
        }

        private SSAFmcFix FindRunway(string shortId)
        {
            foreach (SSAFmcFix runway in _runways)
                if (runway.Name == shortId && OnBody(runway, Body?.name)) return runway;
            return null;
        }

        private double SelectAlternate(int index)
        {
            if (_delete) _alternate = null;
            else
            {
                SSAFmcFix runway = index < 0 ? FindRunway(_input) : _nearest[index];
                if (runway == null || runway.Runway == ActiveDestination?.Runway ||
                    !OnBody(runway, Body?.name) || (index >= 0 && _input.Length > 0)) return Error();
                _alternate = runway.Runway;
            }
            ResetInput();
            return 1;
        }

        private Row NearestRow(int n)
        {
            if (n == 6) return Footer("MENU>", Key.Menu);
            if (n == 5) return new Row(" ALTERNATE", Pair(AlternateRunway?.ShortId ?? "-----",
                AlternateRunway == null ? "" : "DIVERT>"), Key.Alternate,
                AlternateRunway == null ? Key.None : Key.Divert, -1);
            int i = _pageIndex * 4 + n - 1;
            if (!TryGetNearestRunway(i, out RunwaySpec r, out double km, out double bearing))
                return n == 1 ? new Row("", "NO RUNWAY DATA") : default;
            string tag = r == AlternateRunway ? " ALTN" : r == ActiveDestination?.Runway ? " DEST" : " SET ALTN";
            string course = km < .001 ? "---" : Fmt(Math.Round(bearing) % 360, "000");
            return new Row(Pair(tag, "BRG    DIST KM"), Pair("<" + r.ShortId + " " +
                Fmt(r.FrequencyMHz, "0.00"), course + Fmt(km, "0.0").PadLeft(7)), Key.Alternate, index: i);
        }

        private Row DirectRow(int n)
        {
            if (n == 1) return new Row(" ENTER WAYPOINT", Pair("<-----", "DIRECTORY>"), Key.Direct, Key.Directory, -1);
            if (n == 6) return Footer("MENU>", Key.Menu);
            int i = _active.AtRow(ActiveLegIndex,_pageIndex*4+n-2,_active.Fixes.Count);
            if (i >= _active.Fixes.Count) return default;
            var fix = _active.Fixes[i];
            string range = ValidPosition(_state.Vessel) && OnBody(fix, Body.name)
                ? Fmt(DistanceToFixKm(_state.Vessel, fix), "0.0") + "KM" : "----";
            return new Row(Pair(i == ActiveLegIndex ? " ACT TO" : " TO", range), "<" + fix.Name,
                Key.Direct, index: i);
        }
    }
}
