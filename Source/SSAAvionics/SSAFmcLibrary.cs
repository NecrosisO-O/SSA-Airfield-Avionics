using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Folder = System.IO.Directory;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private readonly List<string> _routeNames = new List<string>();
        private readonly List<SSAFmcFix> _users = new List<SSAFmcFix>();
        private string _userName;
        private double? _userLat, _userLon;
        private string _library;

        private static bool ValidName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 10 || name == "PPOS" || name == "DELETE") return false;
            foreach (char c in name)
                if (!(c >= 'A' && c <= 'Z' || c >= '0' && c <= '9')) return false;
            return true;
        }

        private static bool SafeFolder(string text) => !string.IsNullOrWhiteSpace(text) &&
            text != "." && text != ".." && text == text.Trim() && !text.EndsWith(".", StringComparison.Ordinal) &&
            text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

        // One library per save and body, shared by its vessels. A named item is an independent snapshot.
        private static string LibraryPath(string body)
        {
            string save = HighLogic.SaveFolder;
            if (!SafeFolder(save) || !SafeFolder(body)) return null;
            return Path.Combine(KSPUtil.ApplicationRootPath, "saves", save, "SSAAvionics", "FMC", body);
        }

        private static bool StorageError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException;

        private static bool DecimalNumber(string text, out double value) =>
            double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) && Finite(value);

        private static bool Coordinate(string text, bool latitude, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            char hemisphere = text[0];
            bool cardinal = hemisphere == (latitude ? 'N' : 'E') || hemisphere == (latitude ? 'S' : 'W');
            if (cardinal) text = text.Substring(1);
            if ((cardinal && text.StartsWith("-", StringComparison.Ordinal)) || !DecimalNumber(text, out value) ||
                Math.Abs(value) > (latitude ? 90 : 180)) return false;
            if (hemisphere == 'S' || hemisphere == 'W') value = -value;
            return true;
        }

        private void ReadLibrary(string body)
        {
            _users.Clear();
            _routeNames.Clear();
            _library = null;
            try
            {
                _library = LibraryPath(body);
                if (_library == null || !Folder.Exists(_library)) return;
                string[] files = Folder.GetFiles(_library, "*.fmc");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    string key = Path.GetFileNameWithoutExtension(file);
                    if (key.Length <= 2 || !ValidName(key.Substring(2))) continue;
                    string name = key.Substring(2);
                    if (key.StartsWith("R_", StringComparison.Ordinal)) _routeNames.Add(name);
                    if (!key.StartsWith("W_", StringComparison.Ordinal)) continue;
                    try
                    {
                        if (new FileInfo(file).Length > 1024) continue;
                        string[] fields = File.ReadAllText(file).TrimEnd('\r', '\n').Split('\t');
                        if (fields.Length == 4 && fields[0] == "WPT1" && fields[1] == body &&
                            Coordinate(fields[2], true, out double lat) && Coordinate(fields[3], false, out double lon))
                            _users.Add(new SSAFmcFix { Name = name, BodyName = body, User = true,
                                Latitude = lat, Longitude = lon });
                    }
                    catch (Exception e) when (StorageError(e)) { /* A single inaccessible fix does not block others. */ }
                }
            }
            catch (Exception e) when (StorageError(e)) { _library = null; }
        }

        private static void WriteNew(string path, List<string> lines)
        {
            Folder.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, lines);
                File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static List<string> EncodeRoute(FmcRoute route)
        {
            var lines = new List<string> {
                string.Join("\t", "RTE1", route.Origin.BodyName, route.Origin.Name, route.Destination.Name)
            };
            foreach (var fix in route.Fixes)
            {
                string kind = fix.Automatic ? "A" : fix.Runway != null ? "R" : fix.User ? "U" : "K";
                lines.Add(string.Join("\t", kind, fix.Name, Fmt(fix.Latitude, "R"), Fmt(fix.Longitude, "R"),
                    Fmt(fix.AltitudeM, "R"), Restriction(fix)));
            }
            return lines;
        }

        private static bool StoredNumber(string text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && Finite(value);

        private FmcRoute DecodeRoute(string path)
        {
            if (new FileInfo(path).Length > 65536) return null;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length < 3 || lines.Length > MaxFixes + 1) return null;
            string[] header = lines[0].Split('\t');
            if (header.Length != 4 || header[0] != "RTE1" || header[1] != Body.name) return null;
            var origin = FindRunway(header[2]);
            var dest = FindRunway(header[3]);
            if (origin == null || dest == null) return null;
            var route = new FmcRoute { Origin = NewOccurrence(origin), Destination = NewOccurrence(dest) };
            for (int i = 1; i < lines.Length; i++)
            {
                string[] fields = lines[i].Split('\t');
                if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[1]) || fields[1].Length > Columns ||
                    fields[1].IndexOfAny(new[] { '[', ']' }) >= 0 || !StoredNumber(fields[2], out double lat) ||
                    !StoredNumber(fields[3], out double lon) || !StoredNumber(fields[4], out double altitude) ||
                    !ValidCoordinates(lat, lon) || Math.Abs(lon) > 180) return null;
                string kind = fields[0], name = fields[1];
                var point = new SSAFmcFix { Name = name, BodyName = Body.name, Latitude = lat, Longitude = lon,
                    AltitudeM = altitude, User = kind == "U" };
                if (kind == "R" || kind == "A")
                {
                    SSAFmcFix nav = _catalog.Find(x => x.Runway != null && x.Name == name);
                    if (nav == null || !SameLocation(nav, point)) return null;
                    point = nav;
                }
                else if (kind != "K" && !(kind == "U" && ValidName(name))) return null;
                SSAFmcFix fix = NewOccurrence(point, kind == "A");
                if (!ParseRestriction(fix, fields[5])) return null;
                route.Fixes.Add(fix);
            }
            return ValidRoute(route, true) ? route : null;
        }

        private double LoadSavedRoute(string path)
        {
            if (Modified) return Error("EXEC OR ERASE");
            var route = DecodeRoute(path);
            if (route == null) return Error("INVALID ROUTE");
            if (HasActiveRoute)
            {
                if (!SameFix(ActiveOrigin, route.Origin) || route.Fixes.Count <= ActiveLegIndex)
                    return Error("ROUTE CHANGED");
                for (int i = 0; i <= ActiveLegIndex; i++)
                {
                    if (!SameFix(_active.Fixes[i], route.Fixes[i])) return Error("ROUTE CHANGED");
                    route.Fixes[i] = _active.Fixes[i].Clone();
                }
                route.DirectFrom = _active.DirectFrom?.Clone();
                route.DirectIndex = _active.DirectIndex;
            }
            double result = SaveEdit(route);
            if (result == 1) Show("LEGS");
            return result;
        }

        private double LibraryAction(Key key, int index)
        {
            bool user = key == Key.SaveUser || key == Key.UserPick || key == Key.UserRecall;
            bool save = key == Key.SaveUser || key == Key.SaveRoute;
            try
            {
                if (_library == null || _library != LibraryPath(Body?.name)) return Error("NO SAVE DATA");
                string name = save ? (user ? _userName : _input) : (user ? _users[index].Name : _routeNames[index]);
                if (!ValidName(name)) return Error();
                string path = Path.Combine(_library, (user ? "W_" : "R_") + name + ".fmc");
                if (_delete)
                {
                    if (key != Key.UserPick && key != Key.LoadRoute) return Error();
                    File.Delete(path);
                }
                else if (save)
                {
                    if (File.Exists(path)) return Error("NAME IN USE");
                    if (user)
                    {
                        if (_input.Length != 0 || !_userLat.HasValue || !_userLon.HasValue) return Error();
                        if (_catalog.Exists(x => x.Name == name)) return Error("NAME IN USE");
                        WriteNew(path, new List<string> { string.Join("\t", "WPT1", Body.name,
                            Fmt(_userLat.Value, "0.########"), Fmt(_userLon.Value, "0.########")) });
                        ClearUserFields();
                        Show("USERLIST");
                    }
                    else
                    {
                        if (_rerouteTarget.HasValue || !ProtectedLegsIntact(Displayed)) return Error("EXEC OR ERASE");
                        if (Displayed.Origin == null || Displayed.Destination == null || !ValidRoute(Displayed, true))
                            return Error("INCOMPLETE ROUTE");
                        WriteNew(path, EncodeRoute(Displayed));
                    }
                }
                else if (key == Key.RenameRoute)
                {
                    if (!ValidName(_input)) return Error();
                    string destination = Path.Combine(_library, "R_" + _input + ".fmc");
                    if (File.Exists(destination)) return Error("NAME IN USE");
                    File.Move(path, destination);
                    name = _input;
                }
                else if (key == Key.LoadRoute)
                    return _input.Length == 0 ? LoadSavedRoute(path) : Error();
                else if (key == Key.UserPick) return CopyFix(_users[index]);
                else
                {
                    _userName = name;
                    _userLat = _users[index].Latitude;
                    _userLon = _users[index].Longitude;
                    Show("USERWPT");
                    ResetInput();
                    return 1;
                }
                ResetInput();
                _catalogTime = float.NegativeInfinity;
                RefreshCatalog();
                if (save || key == Key.RenameRoute)
                    _pageIndex = Math.Max(0, user ? _users.FindIndex(x => x.Name == name) / 5 : _routeNames.IndexOf(name) / 4);
                return 1;
            }
            catch (Exception e) when (StorageError(e)) { return Error("STORAGE ERROR"); }
        }

        private void ClearUserFields()
        {
            _userName = null;
            _userLat = _userLon = null;
        }

        private double EnterUserField(Key key)
        {
            if (key == Key.Position)
            {
                var position = PresentPosition();
                if (position == null || _delete || _input.Length != 0) return Error();
                _userLat = position.Latitude;
                _userLon = position.Longitude;
            }
            else if (key == Key.UserName)
            {
                if (!_delete && !ValidName(_input)) return Error();
                _userName = _delete ? null : _input;
            }
            else
            {
                bool latitude = key == Key.Latitude;
                double value = 0;
                if (!_delete && !Coordinate(_input, latitude, out value)) return Error();
                double? coordinate = _delete ? (double?)null : value;
                if (latitude) _userLat = coordinate;
                else _userLon = coordinate;
            }
            ResetInput();
            return 1;
        }

        private Row UserRow(int n)
        {
            switch (n)
            {
                case 1: return new Row(" IDENT  1-10 A-Z 0-9", _userName ?? "-----", Key.UserName);
                case 2: return new Row(Pair(" LAT DEG", "LON DEG"),
                    Pair(_userLat.HasValue ? Fmt(_userLat.Value, "0.000000") : "-----",
                        _userLon.HasValue ? Fmt(_userLon.Value, "0.000000") : "-----"), Key.Latitude, Key.Longitude);
                case 3: return new Row("", Pair("<USE PPOS", "SAVE>"), Key.Position, Key.SaveUser);
                case 4: return new Row(" SIGN OR N/S E/W", "N0.0375        W74.7319");
                case 5: return new Row(" LIBRARY", _library == null || Body == null ? "UNAVAILABLE" : Body.name.ToUpperInvariant());
                default: return new Row(Rule, Pair("<MENU", "LIST>"), Key.Menu, Key.UserList);
            }
        }

        private Row UserListRow(int n)
        {
            if (n == 6) return new Row(Rule, Pair("<MENU", "USER WPT>"), Key.Menu, Key.OpenUser);
            int i = _pageIndex * 5 + n - 1;
            if (i >= _users.Count) return n == 1 ? new Row("", "NO USER WAYPOINTS") : default;
            var fix = _users[i];
            return new Row(Pair(Fmt(fix.Latitude, "0.00000"), Fmt(fix.Longitude, "0.00000")),
                Pair("<" + fix.Name, "RECALL>"), Key.UserPick, Key.UserRecall, i);
        }

        private Row SavedRouteRow(int n)
        {
            if (n == 1) return new Row(Pair(" ENTER NAME", Modified ? "MOD" : "ACT"),
                Pair("<SAVE", _library == null || Body == null ? "NO SAVE DATA" : Body.name.ToUpperInvariant()), Key.SaveRoute);
            if (n == 6) return Footer("MENU>", Key.Menu);
            int i = _pageIndex * 4 + n - 2;
            if (i >= _routeNames.Count) return n == 2 ? new Row("", "NO SAVED ROUTES") : default;
            return new Row(Pair(" LOAD / DEL", "NEW NAME"), Pair("<" + _routeNames[i], "RENAME>"),
                Key.LoadRoute, Key.RenameRoute, i);
        }
    }
}
