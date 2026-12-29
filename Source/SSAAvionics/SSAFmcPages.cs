using System;
using System.Globalization;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private const int Columns = 24;
        private const int LegsPerPage = 5;
        private const string Cyan = "[#00E5FFFF]";
        private const string White = "[#F5F7FFFF]";
        private const string Magenta = "[#FF55FFFF]";
        private const string Amber = "[#FFCC44FF]";
        private const string Rule = "------------------------";
        private string _page = "INIT";
        private int _pageIndex;
        public string Page => _page;

        private enum Key
        {
            None, Init, Check, Menu, Directory, Choose, Return, Rte, Origin, Destination,
            Depart, Arrive, Fix, Altitude, Erase, Step, Standby, Preset, Transfer,
            OpenDirect, OpenNearest, Direct, Alternate, Divert, OpenRoutes, SaveRoute, LoadRoute, RenameRoute,
            OpenUser, UserName, Latitude, Longitude, Position, SaveUser, UserList, UserPick, UserRecall,
            OpenReturn, ReturnRunways, ReturnProfile, ReturnDest, ReturnPreview, ReturnPick,
            ReturnOther, ReturnAltitude, ReturnReserve, ReturnLog,
            OpenArrivals, ArrivalSelect, OpenPerf, Vapp, UseMcp, UseFmc
        }

        // Both the display and the LSK handler resolve this row, including its absolute item index.
        private struct Row
        {
            public string Label;
            public string Data;
            public Key Left, Right;
            public int Index;

            public Row(string label, string data, Key left = Key.None, Key right = Key.None, int index = 0)
            {
                Label = label;
                Data = data;
                Left = left;
                Right = right;
                Index = index;
            }
        }

        public string Show(string page)
        {
            if (string.IsNullOrEmpty(page)) return _page;
            string p = page.Trim().ToUpperInvariant().Replace(" ", "");
            if (p == "INITREF") p = "INIT";
            switch (p)
            {
                case "INIT": case "MENU": case "CHK": case "CATALOG": case "RTE": case "DEPARR":
                case "DIRTO": case "NEAREST": case "ROUTES": case "USERWPT": case "USERLIST":
                case "LEGS": case "PROG": case "NAVRAD": case "RETURN":
                case "ARRIVALS": case "PERF": break;
                default: return _page;
            }
            if (p != "CATALOG") _choices = null;
            if (_page == "LEGS" && p != "LEGS") ResetStep();
            _page = p;
            _pageIndex = 0;
            if (p == "RETURN") RefreshReturns(true);
            return _page;
        }

        private static int Pages(int count, int size) => Math.Max(1, (count + size - 1) / size);

        private int PageCount
        {
            get
            {
                switch (_page)
                {
                    case "CATALOG": return Pages(Directory.Count, 5);
                    case "RTE": return Pages(Displayed.Visible(0,Displayed.ManualCount) + 1, 4);
                    case "DEPARR": return Pages(_runways.Count, 5);
                    case "LEGS": return Pages(Displayed.Visible(PreviewLegIndex,Displayed.ItemCount), LegsPerPage);
                    case "NAVRAD": return Pages(SSARunwayGuidance.Runways.Length, 4);
                    case "DIRTO": return Pages(_active.Visible(ActiveLegIndex,_active.Fixes.Count), 4);
                    case "NEAREST": return Pages(_nearest.Count, 4);
                    case "RETURN": return 2 + Pages(_runways.Count, 5);
                    case "PROG": return _active.IsReturn ? 2 : 1;
                    case "ROUTES": return Pages(_routeNames.Count, 4);
                    case "USERLIST": return Pages(_users.Count, 5);
                    default: return 1;
                }
            }
        }

        private void ClampPage() { _pageIndex = Math.Min(_pageIndex, PageCount - 1); }
        public double Prev() => _pageIndex = Math.Max(0, _pageIndex - 1);
        public double Next() => _pageIndex = Math.Min(PageCount - 1, _pageIndex + 1);

        public double Lsk(double side, double row)
        {
            if ((side != 0 && side != 1) || row < 1 || row > 6 || row != Math.Truncate(row)) return 0;
            Row item = GetRow((int)row);
            Key key = side == 1 ? item.Right : item.Left;
            if (_message != null && key != Key.Erase) return 0;
            int i = item.Index;
            switch (key)
            {
                case Key.Init: Show("INIT"); break;
                case Key.Check: Show("CHK"); break;
                case Key.Menu: Show("MENU"); break;
                case Key.Directory: OpenDirectory(); break;
                case Key.Choose: return CloseDirectory(i);
                case Key.Return: return CloseDirectory();
                case Key.Rte: Show("RTE"); break;
                case Key.OpenDirect: Show("DIRTO"); break;
                case Key.OpenNearest: Show("NEAREST"); break;
                case Key.OpenReturn: Show("RETURN"); break;
                case Key.OpenArrivals:
                    if (_page=="RETURN") { _arrivalId=SelectedReturn()?.Id ?? _returnId; _entry="AUTO"; }
                    _arrivalTime=float.NegativeInfinity;
                    Show("ARRIVALS"); break;
                case Key.ArrivalSelect: return ArrivalSelect((int)row, side == 1);
                case Key.OpenPerf: Show("PERF"); break;
                case Key.Vapp: case Key.UseMcp: case Key.UseFmc: return PerformanceAction(key);
                case Key.ReturnRunways: _pageIndex = 2; break;
                case Key.ReturnProfile: _pageIndex = 1; break;
                case Key.ReturnLog: ReturnLogging = !ReturnLogging; break;
                case Key.ReturnDest: case Key.ReturnPreview: case Key.ReturnPick: case Key.ReturnOther:
                case Key.ReturnAltitude: case Key.ReturnReserve: return ReturnAction(key, i);
                case Key.OpenRoutes: Show("ROUTES"); break;
                case Key.OpenUser: Show("USERWPT"); break;
                case Key.UserList: Show("USERLIST"); break;
                case Key.Direct: return PreviewDirect(i);
                case Key.Alternate: return SelectAlternate(i);
                case Key.Divert: return !_delete && _input.Length == 0 ?
                    (TryPreviewDivert(AlternateRunway.ShortId) ? 1 : 0) : Error();
                case Key.UserName: case Key.Latitude: case Key.Longitude: case Key.Position: return EnterUserField(key);
                case Key.SaveUser: case Key.UserPick: case Key.UserRecall:
                case Key.SaveRoute: case Key.LoadRoute: case Key.RenameRoute: return LibraryAction(key, i);
                case Key.Origin: return EnterRunway(false);
                case Key.Destination: return EnterRunway(true);
                case Key.Depart: return SelectRunway(_runways[i], false);
                case Key.Arrive: return SelectRunway(_runways[i], true);
                case Key.Fix: return EditFix(i);
                case Key.Altitude: return EditAltitude(i);
                case Key.Erase: return Erase();
                case Key.Step: return Step();
                case Key.Standby: return EnterStandby();
                case Key.Preset: SetStandbyPreset(i); break;
                case Key.Transfer: _state.Runway.SwapActiveStandby(); break;
                default: return 0;
            }
            return 1;
        }

        public string Line(int line)
        {
            if (line < 0 || line > 13) return "";
            if (line == 0) return Cyan + Heading() + White;
            if (line == 13)
            {
                if (_message != null || _delete) return Amber + Scratchpad + White;
                return White + _input + (_input.Length == Columns ? "" : "_");
            }
            Row item = GetRow((line + 1) / 2);
            if (line % 2 == 1) return string.IsNullOrEmpty(item.Label) ? "" : Cyan + Clip(item.Label) + White;
            if (string.IsNullOrEmpty(item.Data)) return "";
            string data = Clip(item.Data);
            if (_page == "PERF" && data.Contains("SLOW FOR TURN")) return Amber + data + White;
            if ((_page == "RETURN" || _page == "PROG") && (data.Contains("LOW FUEL") || data.Contains("RESERVE") ||
                data.Contains("NO DATA") || data.Contains(" HIGH "))) return Amber + data + White;
            if (_page == "LEGS" && data[0] == '>') return Magenta + ">" + White + data.Substring(1);
            return White + data;
        }

        private string Heading()
        {
            string title;
            string status = Modified ? "MOD " : "ACT ";
            switch (_page)
            {
                case "INIT": title = "INIT REF"; break;
                case "CHK": title = "APPROACH CHECKLIST"; break;
                case "CATALOG": title = _choices == null ? "WPT DIRECTORY" : "SELECT WPT"; break;
                case "RTE": title = status + "RTE"; break;
                case "DEPARR": title = status + "DEP ARR"; break;
                case "LEGS": title = status + (Displayed.IsReturn ? "RETURN" :
                    _rerouteTarget.HasValue ? (_divert ? "DIVERT" : "DIR TO") : "RTE LEGS"); break;
                case "DIRTO": title = "DIR TO"; break;
                case "NEAREST": title = "NEAREST RWYS"; break;
                case "RETURN": title = _pageIndex == 0 ? "RETURN PLAN" :
                    _pageIndex == 1 ? "RETURN PROFILE" : "RETURN RUNWAYS"; break;
                case "ROUTES": title = "SAVED ROUTES"; break;
                case "USERWPT": title = "USER WAYPOINT"; break;
                case "USERLIST": title = "USER WAYPOINTS"; break;
                case "PROG": title = _pageIndex == 0 ? "ACT PROGRESS" : "RETURN MONITOR"; break;
                case "NAVRAD": title = "NAV RAD"; break;
                default: title = _page; break;
            }
            string number = (_pageIndex + 1) + "/" + PageCount;
            int offset = Math.Max(0, (Columns - Math.Max(4, number.Length + 1) - title.Length) / 2);
            return Pair(new string(' ', offset) + title, number);
        }

        private Row GetRow(int n)
        {
            switch (_page)
            {
                case "INIT": return InitRow(n);
                case "MENU":
                    if (n == 1) return new Row("", Pair("<INIT REF", "DIRECTORY>"), Key.Init, Key.Directory);
                    if (n == 2) return new Row("", Pair("<CHK", "USER WPT>"), Key.Check, Key.OpenUser);
                    if (n == 3) return new Row("", Pair("<DIR TO", "ROUTES>"), Key.OpenDirect, Key.OpenRoutes);
                    if (n == 4) return new Row("", Pair("<NEAREST / ALTN", "RETURN>"), Key.OpenNearest, Key.OpenReturn);
                    if (n == 5) return new Row("", Pair("<PERF", "ARRIVALS>"), Key.OpenPerf, Key.OpenArrivals);
                    break;
                case "CHK":
                    switch (n)
                    {
                        case 1: return new Row(" CONFIGURATION", Pair("FLAPS", "SPEEDBRAKE"));
                        case 2: return new Row("", Pair("GEAR", "AUTOBRAKE"));
                        case 3: return new Row(" LIGHTS", "LANDING LIGHTS");
                        case 4: return new Row(" NAVIGATION", Pair("ILS IDENT", "LNAV"));
                        case 5: return new Row("", "ALTIMETERS");
                        case 6: return new Row(Rule, "<MENU", Key.Menu);
                    }
                    break;
                case "CATALOG": return DirectoryRow(n);
                case "RTE": return RouteRow(n);
                case "DEPARR": return RunwayRow(n);
                case "LEGS": return LegRow(n);
                case "PROG": return _pageIndex == 0 ? ProgressRow(n) : MonitorRow(n);
                case "NAVRAD": return RadioRow(n);
                case "DIRTO": return DirectRow(n);
                case "NEAREST": return NearestRow(n);
                case "RETURN": return ReturnRow(n);
                case "ARRIVALS": return ArrivalRow(n);
                case "PERF": return PerformanceRow(n);
                case "ROUTES": return SavedRouteRow(n);
                case "USERWPT": return UserRow(n);
                case "USERLIST": return UserListRow(n);
            }
            return default;
        }

        private Row InitRow(int n)
        {
            Vessel v = _state.Vessel;
            switch (n)
            {
                case 1: return new Row(" BODY", (Body?.name ?? "----").ToUpperInvariant());
                case 2: return new Row(Pair(" LATITUDE", "LONGITUDE"),
                    v == null ? Pair("----", "----") : Pair(Fmt(v.latitude, "0.0000"), Fmt(v.longitude, "0.0000")));
                case 3: return new Row(Pair(" GROSS WT T", "DELTA V M/S"),
                    Pair(v == null ? "----" : Fmt(v.GetTotalMass(), "0.0"),
                        v != null && v.VesselDeltaV != null && v.VesselDeltaV.IsReady
                            ? Fmt(v.VesselDeltaV.TotalDeltaVActual, "0") : "----"));
                case 4: return new Row(Pair(" ORIGIN", "DEST"), Pair(ActiveOrigin?.Name ?? "-----", ActiveDestination?.Name ?? "-----"));
                case 6: return new Row(Rule, Pair("<MENU", "RTE>"), Key.Menu, Key.Rte);
                default: return default;
            }
        }

        private Row DirectoryRow(int n)
        {
            if (n == 6) return new Row(Rule, Pair("", "RETURN>"), right: Key.Return);
            int i = _pageIndex * 5 + n - 1;
            if (i >= Directory.Count) return default;
            SSAFmcFix fix = Directory[i];
            string source = fix.User ? "USR" : fix.Runway == null ? "KSP" : fix.Name == fix.Runway.ShortId ? "RWY" :
                fix.Name.EndsWith("IAF", StringComparison.Ordinal) ? "IAF" : "FAF";
            string position = Fmt(fix.Latitude, "+00.0000;-00.0000") + " " + Fmt(fix.Longitude, "+000.0000;-000.0000");
            return new Row(Pair(source, position), fix.Name, Key.Choose, Key.Choose, i);
        }

        private Row Footer(string label, Key right) => new Row(Rule, Pair(Modified ? "<ERASE" : "", label),
            Modified ? Key.Erase : Key.None, right);

        private Row RouteRow(int n)
        {
            FmcRoute route = Displayed;
            if (n == 1) return new Row(Pair(" ORIGIN", "DEST"),
                Pair(route.Origin?.Name ?? "-----", route.Destination?.Name ?? "-----"), Key.Origin, Key.Destination);
            if (n == 6) return Footer("DIRECTORY>", Key.Directory);
            int i = route.AtRow(0,_pageIndex * 4 + n - 2,route.ManualCount);
            if (i > route.ManualCount) return default;
            return new Row(" WAYPOINT " + (_pageIndex * 4 + n - 1), i == route.ManualCount ? "-----" : route.Fixes[i].Name,
                Key.Fix, index: i);
        }

        private Row RunwayRow(int n)
        {
            if (n == 6) return Footer("RTE>", Key.Rte);
            int i = _pageIndex * 5 + n - 1;
            if (i >= _runways.Count) return default;
            SSAFmcFix runway = _runways[i];
            string dep = SameFix(runway, Displayed.Origin) ? " ORIGIN" : " DEP";
            string arr = SameFix(runway, Displayed.Destination) ? "DEST" : "ARR";
            return new Row(Pair(dep, arr + " ILS MHZ"), Pair("<" + runway.Name,
                Fmt(runway.Runway.FrequencyMHz, "0.00") + ">"), Key.Depart, Key.Arrive, i);
        }

        private Row LegRow(int n)
        {
            if (n == 6) return CanStep ? Footer("STEP>", Key.Step) : Footer("", Key.None);
            FmcRoute route = Displayed;
            int i = route.AtRow(PreviewLegIndex,_pageIndex * LegsPerPage + n - 1,route.ItemCount);
            if (i >= route.ItemCount) return default;
            SSAFmcFix fix = route.Item(i);
            bool centre = i == PlanStepIndex;
            if (i == route.Fixes.Count)
                return new Row(Pair(centre ? " DEST CTR" : " DEST", "ILS MHZ"),
                    Pair(" " + fix.Name, Fmt(fix.Runway.FrequencyMHz, "0.00")));
            SSAFmcFix prev = route.From(i);
            string segment = " ---       ---KM";
            if (prev != null && Body != null && OnBody(fix, Body.name))
            {
                double course = Bearing(prev.Latitude, prev.Longitude, fix.Latitude, fix.Longitude);
                double distance=SegmentKm(Body,prev,fix);
                int first=i;
                while(first>PreviewLegIndex && route.Item(first-1).ShapeOnly)
                {
                    first--;
                    distance+=SegmentKm(Body,route.From(first),route.Item(first));
                }
                string km = Fmt(distance,"0.0")+"KM";
                segment = " " + (first<i ? "ARC" : Fmt(Math.Round(course) % 360, "000")) + km.PadLeft(12);
            }
            string label = Pair(segment, centre ? "CTR" : n == 1 ? "ALT M" : "");
            string marker = Target != null && (fix.Id == Target.Id ||
                (!Modified && i==_active.AtRow(ActiveLegIndex,0,_active.ItemCount))) ? ">" : " ";
            string alt = Restriction(fix);
            if (alt.Length == 0) alt = "----";
            return new Row(label, Pair(marker + fix.Name, alt), Key.Fix, Key.Altitude, i);
        }

        private Row ProgressRow(int n)
        {
            Vessel v = _state.Vessel;
            double gs = v == null ? 0 : v.horizontalSrfSpeed;
            bool valid = ValidPosition(v) && OnBody(Target, Body.name);
            switch (n)
            {
                case 1: return new Row(Pair(" ACTIVE WAYPOINT", "T/D KM"), Pair(NextNamedFix,
                    !valid || !Finite(DescentKm) ? "----" : DescentKm <= 0 ? "PASSED" : Fmt(DescentKm, "0.0")));
                case 2: return DistanceRow(valid ? ToNamedFix(v) : double.NaN, gs);
                case 3: return new Row(" DESTINATION", ActiveDestination?.Name ?? Target?.Name ?? "-----");
                case 4:
                    TryGetProgress(out SSAFmcProgress distance);
                    return DistanceRow(distance.RemainingKm, gs);
                case 5: return new Row(Pair(" GS M/S", "XTK KM"),
                    Pair(Finite(gs) && gs >= 0 ? Fmt(gs, "0.0") : "----",
                        valid ? Fmt(LateralKm, "+0.00;-0.00;0.00") : "----"));
                case 6:
                    TryGetProgress(out SSAFmcProgress fuel);
                    return new Row(Pair(" FLOW KG/S", "DEST FUEL KG"),
                        Pair(Finite(fuel.FlowKgPerSecond) ? Fmt(fuel.FlowKgPerSecond, "0.000") : "----",
                            fuel.InsufficientFuel ? "LOW FUEL" :
                            Finite(fuel.ArrivalFuelKg) ? Fmt(fuel.ArrivalFuelKg, "0.0") : "NO DATA"));
                default: return default;
            }
        }

        private static Row DistanceRow(double km, double gs)
        {
            bool valid = Finite(km);
            string ete = valid && Finite(gs) && gs > 1 ? Fmt(km * 1000 / gs, "0") : "----";
            return new Row(Pair(" DIST KM", "ETE S"), Pair(valid ? Fmt(km, "0.0") : "----", ete));
        }

        private Row RadioRow(int n)
        {
            SSARunwayGuidance r = _state.Runway;
            if (n == 1)
                return new Row(Pair("ACTIVE " + (r.ActiveTuned ? r.ActiveRunway.ShortId : "-----"),
                    "STBY " + (r.StandbyTuned ? r.StandbyRunway.ShortId : "-----")),
                    Pair(Fmt(r.ActiveFreqMHz, "0.00"), Fmt(r.StandbyFreqMHz, "0.00")), right: Key.Standby);
            if (n == 6) return new Row(Rule, Pair("", "XFR>"), right: Key.Transfer);
            int i = _pageIndex * 4 + n - 2;
            if (i >= SSARunwayGuidance.Runways.Length) return default;
            RunwaySpec preset = SSARunwayGuidance.Runways[i];
            return new Row(n == 2 ? Pair(" PRESET", "ILS MHZ") : "",
                Pair("<" + preset.ShortId, Fmt(preset.FrequencyMHz, "0.00")), Key.Preset, index: i);
        }

        private static string Clip(string s, int width = Columns) => s.Length <= width ? s : s.Substring(0, width);

        private static string Pair(string left, string right)
        {
            if (right.Length == 0) return Clip(left);
            if (right.Length >= Columns) return Clip(right);
            int width = Columns - right.Length;
            return Clip(left, width - 1).PadRight(width) + right;
        }

        private static string Fmt(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
    }
}
