using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private readonly List<SSAFmcFix> _catalog = new List<SSAFmcFix>();
        private readonly List<SSAFmcFix> _runways = new List<SSAFmcFix>();
        private readonly List<SSAFmcFix> _kspWaypoints = new List<SSAFmcFix>();
        public IReadOnlyList<SSAFmcFix> KspWaypoints => _kspWaypoints;
        private string _catalogBody;
        private float _catalogTime;

        private string _input = "";
        private string _message;
        private bool _delete;
        private SSAFmcFix _picked;
        public string Scratchpad => _message ?? (_delete ? "DELETE" : _input);

        private double Error(string message = "INVALID ENTRY")
        {
            _message = message;
            _delete = false;
            return 0;
        }

        private void ResetInput()
        {
            _message = null;
            _delete = false;
            _picked = null;
            _input = "";
        }

        // "200/" or "/": an optional ASCII-digit speed and the single slash before an altitude.
        private static bool IsSpeedPrefix(string text)
        {
            if (!text.EndsWith("/", StringComparison.Ordinal)) return false;
            for (int i = 0; i < text.Length - 1; i++)
                if (text[i] < '0' || text[i] > '9') return false;
            return true;
        }

        // Toggles the sign of the altitude after "[speed]/", or of the whole entry without a slash.
        // The altitude may still be empty ("200/" <-> "200/-"), but A/B needs at least one digit before it.
        // Decimal points are only for plain numbers (USER WPT coordinates), never with a slash or A/B.
        private static bool ToggleSign(ref string text)
        {
            int start = text.IndexOf('/') + 1;
            if (start > 0 && !IsSpeedPrefix(text.Substring(0, start))) return false;
            bool negative = start < text.Length && text[start] == '-';
            int first = negative ? start + 1 : start;
            int end = text.Length;
            bool bound = end > first && (text[end - 1] == 'A' || text[end - 1] == 'B');
            if (bound) end--;
            if (bound && end == first) return false;
            bool allowDecimal = start == 0 && !bound;
            for (int i = first; i < end; i++)
                if ((text[i] < '0' || text[i] > '9') && !(allowDecimal && text[i] == '.')) return false;
            text = negative ? text.Remove(start, 1) : text.Insert(start, "-");
            return true;
        }

        public double Append(string value)
        {
            if (string.IsNullOrEmpty(value) || _message != null) return Scratchpad.Length;
            string text = _delete ? "" : _input;
            if (value == "+/-")
            {
                if (!ToggleSign(ref text)) return Error();
            }
            else
            {
                foreach (char c in value.ToUpperInvariant())
                {
                    if (text.Length >= Columns || !((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                        c == '.' || c == '/' || c == ' ' ||
                        (c == '-' && (text.Length == 0 || IsSpeedPrefix(text))))) return Error();
                    text += c;
                }
            }
            if (text.Length > Columns) return Error();
            _delete = false;
            _picked = null;
            _input = text;
            return _input.Length;
        }

        public double Clear()
        {
            if (_message != null) _message = null;
            else if (_delete) _delete = false;
            else if (_input.Length > 0)
            {
                _input = _input.Substring(0, _input.Length - 1);
                _picked = null;
            }
            return Scratchpad.Length;
        }

        public double Delete()
        {
            if (_message != null) return 0;
            _delete = true;
            return 1;
        }

        private double CopyFix(SSAFmcFix fix)
        {
            if (fix == null || fix.Name.Length > Columns || Body == null || !OnBody(fix, Body.name)) return Error();
            ResetInput();
            _picked = fix;
            _input = fix.Name;
            return 1;
        }

        private double EnterRunway(bool arrival)
        {
            if (_delete) return SelectRunway(null, arrival);
            if (_input.Length == 0)
            {
                SSAFmcFix existing = arrival ? Displayed.Destination : Displayed.Origin;
                return existing == null ? 0 : CopyFix(existing);
            }
            foreach (SSAFmcFix runway in _runways)
                if (_input == runway.Name && (_picked == null || _picked.Runway == runway.Runway))
                    return SelectRunway(runway, arrival);
            return Error();
        }

        private SSAFmcFix ResolveWaypoint()
        {
            string alternate = _input.Replace('/', ' ');
            List<SSAFmcFix> matches = new List<SSAFmcFix>();
            foreach (SSAFmcFix fix in _catalog)
            {
                if (fix.Name != _input && !(fix.Runway != null && fix.Name == alternate)) continue;
                if (_picked != null && (_picked.Runway != fix.Runway || _picked.User != fix.User || !SameLocation(_picked, fix) ||
                    _picked.BodyName != fix.BodyName)) continue;
                matches.Add(fix);
            }
            if (matches.Count == 1 || (_picked != null && matches.Count > 0)) return matches[0];
            if (matches.Count == 0) Error();
            else OpenDirectory(matches);
            return null;
        }

        private string _returnPage;
        private int _returnIndex;
        private List<SSAFmcFix> _choices;
        private List<SSAFmcFix> Directory => _choices ?? _catalog;

        private void OpenDirectory(List<SSAFmcFix> choices = null)
        {
            _returnPage = _page;
            _returnIndex = _pageIndex;
            _choices = choices;
            Show("CATALOG");
        }

        private double CloseDirectory(int selection = -1)
        {
            if (selection >= 0 && CopyFix(Directory[selection]) == 0) return 0;
            Show(_returnPage ?? "RTE");
            _pageIndex = _returnIndex;
            ClampPage();
            return 1;
        }

        private static bool OnBody(SSAFmcFix fix, string body) => fix != null &&
            string.Equals(fix.BodyName, body, StringComparison.OrdinalIgnoreCase);

        private static bool ValidCoordinates(double lat, double lon) =>
            Math.Abs(lat) <= 90 && Math.Abs(lon) <= 360;

        // Project backwards from the glide slope transmitter on the runway's own body.
        private SSAFmcFix MakeApproachFix(RunwaySpec runway, double km, string suffix)
        {
            double heading = (runway.HeadingDeg + 180) * Rad;
            double distance = km * 1000 / Body.Radius;
            double lat0 = runway.GsLat * Rad;
            double lat = Math.Asin(Math.Sin(lat0) * Math.Cos(distance) +
                Math.Cos(lat0) * Math.Sin(distance) * Math.Cos(heading));
            double dl = Math.Atan2(Math.Sin(heading) * Math.Sin(distance) * Math.Cos(lat0),
                Math.Cos(distance) - Math.Sin(lat0) * Math.Sin(lat));
            return new SSAFmcFix
            {
                Name = runway.ShortId + " " + suffix, BodyName = runway.BodyName, Runway = runway,
                Latitude = lat / Rad, Longitude = SSARunwayGuidance.Normalize180(runway.GsLon + dl / Rad),
                AltitudeM = SSAGlidePath.For(runway.ShortId, runway.DefaultGsDeg, Body.Radius)?.Height(km*1000)
                    ?? runway.AltMsl + Math.Tan(runway.DefaultGsDeg * Rad) * km * 1000,
                CourseDeg = runway.HeadingDeg
            };
        }

        private void RefreshCatalog()
        {
            string body = Body?.name ?? "";
            float now = Time.realtimeSinceStartup;
            bool changed = _catalogBody != body;
            if (!changed && now >= _catalogTime && now - _catalogTime < 10) return;
            _catalogTime = now;
            _catalogBody = body;
            _catalog.Clear();
            _runways.Clear();
            _kspWaypoints.Clear();
            if (changed)
            {
                _choices = null;
                _nearest.Clear();
                _alternate = null;
                ResetReturn();
                ClearUserFields();
                ResetStep();
            }
            foreach (RunwaySpec r in SSARunwayGuidance.Runways)
            {
                if (!string.Equals(r.BodyName, body, StringComparison.OrdinalIgnoreCase)) continue;
                var runway = new SSAFmcFix
                {
                    Name = r.ShortId, BodyName = r.BodyName, Runway = r,
                    Latitude = r.GsLat, Longitude = r.GsLon, AltitudeM = r.AltMsl, CourseDeg = r.HeadingDeg
                };
                _runways.Add(runway);
                _catalog.Add(runway);
                _catalog.Add(MakeApproachFix(r, 25, "IAF"));
                _catalog.Add(MakeApproachFix(r, 10, "FAF"));
            }
            if (body.Length > 0) ReadWaypoints(body);
            ReadLibrary(body);
            _kspWaypoints.AddRange(_users);
            _catalog.AddRange(_kspWaypoints);
            ClampPage();
        }

        private void ReadWaypoints(string body)
        {
            // The stock manager may be absent while KSP is creating its map camera.
            var manager = FinePrint.WaypointManager.Instance();
            if (manager == null || manager.Waypoints == null) return;
            foreach (var wp in manager.Waypoints)
            {
                if (wp == null || !string.Equals(wp.celestialName, body, StringComparison.OrdinalIgnoreCase) ||
                    !ValidCoordinates(wp.latitude, wp.longitude) || !Finite(wp.altitude) || string.IsNullOrWhiteSpace(wp.name)) continue;
                string name = wp.name.Trim().ToUpperInvariant();
                if (name.IndexOfAny(new[] { '[', ']', '\n', '\r', '\t' }) >= 0) continue;
                _kspWaypoints.Add(new SSAFmcFix
                {
                    Name = name, BodyName = body, Latitude = wp.latitude,
                    Longitude = SSARunwayGuidance.Normalize180(wp.longitude), AltitudeM = wp.altitude
                });
            }
        }

        public double SetStandbyPreset(double index)
        {
            int i = (int)Math.Round(index);
            if (i < 0 || i >= SSARunwayGuidance.Runways.Length) return -1;
            _state.Runway.SelectStandbyPreset(i);
            ResetInput();
            return i;
        }

        private double EnterStandby()
        {
            int dot = _input.IndexOf('.');
            bool validFormat = dot < 0 ? _input.Length == 3 : dot == 3 && (_input.Length == 5 || _input.Length == 6);
            if (_delete || !validFormat ||
                !double.TryParse(_input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double freq) ||
                !(freq >= 108 && freq <= 118)) return Error();
            _state.Runway.TuneStandbyFrequency(freq);
            ResetInput();
            return 1;
        }
    }
}
