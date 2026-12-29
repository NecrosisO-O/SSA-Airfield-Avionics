using System;
using UnityEngine;

namespace SSAAvionics
{
    public sealed class RunwaySpec
    {
        public string AirportId;
        public string ShortId;
        public string Ident;
        public string DisplayName;
        public string BodyName;
        public double FrequencyMHz;
        public double HeadingDeg;
        public double AltMsl;
        public double GsLat;
        public double GsLon;
        public double LocLat;
        public double LocLon;
        public double DefaultGsDeg;
    }

    /// <summary>
    /// High-precision ILS/DME and Reentry Runway Guidance database calibrated directly to SSAAirfield 0.3.2
    /// and Stock KSC runways. Computes localizer deviation, selectable 3/6/15/20 deg glideslope error,
    /// slant/ground DME range, and Trajectories predicted downrange/crossrange landing offset.
    /// </summary>
    public sealed class SSARunwayGuidance
    {
        public static readonly RunwaySpec[] Runways =
        {
            new RunwaySpec
            {
                AirportId = "SSA", ShortId = "SS09L",
                Ident = "IS9L",
                DisplayName = "SSA AIRFIELD 09L",
                BodyName = "Kerbin",
                FrequencyMHz = 109.50,
                HeadingDeg = 90.4,
                AltMsl = 70.7,
                GsLat = 0.037494619,
                GsLon = -74.731931485,
                LocLat = 0.034104813,
                LocLon = -74.245994239,
                DefaultGsDeg = 3.0
            },
            new RunwaySpec
            {
                AirportId = "SSA", ShortId = "SS27R",
                Ident = "IS27",
                DisplayName = "SSA AIRFIELD 27R",
                BodyName = "Kerbin",
                FrequencyMHz = 109.70,
                HeadingDeg = 270.4,
                AltMsl = 77.6,
                GsLat = 0.034444969,
                GsLon = -74.294740069,
                LocLat = 0.037834524,
                LocLon = -74.780678561,
                DefaultGsDeg = 3.0
            },
            new RunwaySpec
            {
                AirportId = "KSC", ShortId = "KSC09",
                Ident = "IKW",
                DisplayName = "KSC RUNWAY 09",
                BodyName = "Kerbin",
                FrequencyMHz = 108.50,
                HeadingDeg = 90.0,
                AltMsl = 70.0,
                GsLat = -0.04874294553,
                GsLon = -74.69916667,
                LocLat = -0.04874294553,
                LocLon = -74.47000000,
                DefaultGsDeg = 3.0
            },
            new RunwaySpec
            {
                AirportId = "KSC", ShortId = "KSC27",
                Ident = "IWE",
                DisplayName = "KSC RUNWAY 27",
                BodyName = "Kerbin",
                FrequencyMHz = 110.10,
                HeadingDeg = 270.0,
                AltMsl = 70.0,
                GsLat = -0.05023564553,
                GsLon = -74.5175,
                LocLat = -0.05023564553,
                LocLon = -74.7400,
                DefaultGsDeg = 3.0
            }
        };

        public int ActiveIndex { get; private set; }
        public int StandbyIndex { get; private set; } = 1;
        public double ActiveFreqMHz { get; private set; } = 109.50;
        public double StandbyFreqMHz { get; private set; } = 109.70;
        public double SelectedGsDeg { get; private set; } = 3.0;
        /// <summary>True when the ACTIVE / STANDBY frequency actually belongs to a station in the database. A free-tuned
        /// frequency with no station gives no signal (ActiveIndex then only remembers the last valid station).</summary>
        public bool ActiveTuned => FindPreset(ActiveFreqMHz) >= 0;
        public bool StandbyTuned => FindPreset(StandbyFreqMHz) >= 0;

        public bool SignalValid { get; private set; }
        public bool LocValid { get; private set; }
        public bool GsValid { get; private set; }
        public double DmeKm { get; private set; }
        public double BearingToGsDeg { get; private set; }
        public double LocErrorDeg { get; private set; }    // + = fly right, - = fly left
        public double LocDots { get; private set; }        // normalized -1..+1 (+/-2.5 deg full scale)
        public double GsErrorDeg { get; private set; }     // + = aircraft above GS (fly down), - = below (fly up)
        internal double GsDeviationDots { get; private set; } // actual dots, including deviations beyond the display scale
        public double GsDots { get; private set; }         // normalized -1..+1 (+/-0.7 deg full scale at 3 deg, scaled at steep GS)
        public double AlongTrackKm { get; private set; }   // positive before the GS anchor
        internal SSAGlidePath Profile { get; private set; }
        internal double Station, DeckHeight, DeckSink, ForwardSpeed, TargetAngle, PathError;
        internal double EyeUp, EyeForward, EyeAngle, CameraAngle, GroundOffset = 3.5;
        internal bool GroundMeasured, EyeKnown;
        internal double WheelsHeight => DeckHeight - GroundOffset;
        internal double VesselTarget(SSAGlidePath path, double d) =>
            path.Height(d - EyeForward) - EyeUp;
        public double CrossTrackKm { get; private set; }   // positive = right of centerline

        public bool TrajValid { get; private set; }
        public double TrajDownrangeKm { get; private set; }
        public double TrajCrossrangeKm { get; private set; }
        public double TrajImpactTimeSec { get; private set; }

        public RunwaySpec ActiveRunway => Runways[ActiveIndex];
        public RunwaySpec StandbyRunway => Runways[StandbyIndex];

        public void SelectPreset(int index)
        {
            if (index < 0 || index >= Runways.Length) return;
            ActiveIndex = index;
            ActiveFreqMHz = Runways[index].FrequencyMHz;
        }

        public void SelectStandbyPreset(int index)
        {
            if (index < 0 || index >= Runways.Length) return;
            StandbyIndex = index;
            StandbyFreqMHz = Runways[index].FrequencyMHz;
        }

        public void SwapActiveStandby()
        {
            int tmpIdx = ActiveIndex;
            double tmpFreq = ActiveFreqMHz;
            ActiveIndex = StandbyIndex;
            TuneFrequency(StandbyFreqMHz);
            StandbyIndex = tmpIdx;
            StandbyFreqMHz = tmpFreq;
        }

        public void StepStandby(bool outer, int direction)
        {
            int hundredths = (int)Math.Round(StandbyFreqMHz * 100);
            int mhz = Math.Max(108, Math.Min(117, hundredths / 100));
            int fraction = hundredths % 100;
            if (outer) mhz = 108 + ((mhz - 108 + direction) % 10 + 10) % 10;
            else fraction = ((int)Math.Round(fraction / 5.0) + direction + 20) % 20 * 5;
            StandbyFreqMHz = mhz + fraction / 100.0;
            int preset = FindPreset(StandbyFreqMHz);
            if (preset >= 0) StandbyIndex = preset;
        }

        public void TuneFrequency(double freqMHz)
        {
            ActiveFreqMHz = Math.Round(freqMHz, 2);
            int preset = FindPreset(ActiveFreqMHz);
            if (preset >= 0) ActiveIndex = preset;
        }

        public void TuneStandbyFrequency(double freqMHz)
        {
            StandbyFreqMHz = Math.Round(freqMHz, 2);
            int preset = FindPreset(StandbyFreqMHz);
            if (preset >= 0) StandbyIndex = preset;
        }

        private static int FindPreset(double freqMHz)
        {
            for (int i = 0; i < Runways.Length; i++)
                if (Math.Abs(Runways[i].FrequencyMHz - freqMHz) < 0.025) return i;
            return -1;
        }

        public void SetGlideSlope(double deg)
        {
            SelectedGsDeg = Mathf.Clamp((float)deg, 2.0f, 25.0f);
        }

        public void CycleGlideSlope()
        {
            if (SelectedGsDeg < 4.5) SelectedGsDeg = 6.0;
            else if (SelectedGsDeg < 10.0) SelectedGsDeg = 15.0;
            else if (SelectedGsDeg < 17.5) SelectedGsDeg = 20.0;
            else SelectedGsDeg = 3.0;
        }

        public void Update(Vessel vessel, bool trajHasImpact, double trajLat, double trajLon, double trajTimeSec)
        {
            Profile = null;
            TargetAngle = SelectedGsDeg;
            Station = DeckHeight = DeckSink = ForwardSpeed = PathError = EyeAngle = CameraAngle = double.NaN;
            if (vessel == null || vessel.mainBody == null)
            {
                SignalValid = LocValid = GsValid = TrajValid = false;
                return;
            }

            RunwaySpec rwy = ActiveRunway;
            bool rightBody = string.Equals(vessel.mainBody.name, rwy.BodyName, StringComparison.OrdinalIgnoreCase);
            if (!rightBody || !ActiveTuned)
            {
                SignalValid = LocValid = GsValid = TrajValid = false;
                DmeKm = 0;
                return;
            }

            double radius = vessel.mainBody.Radius;
            double degToM = radius * Math.PI / 180.0;
            double cosLat = Math.Cos(rwy.GsLat * Math.PI / 180.0);

            // Local tangent-plane vector from GS touchdown anchor to aircraft (East, North) in meters
            double eastM = (vessel.longitude - rwy.GsLon) * degToM * cosLat;
            double northM = (vessel.latitude - rwy.GsLat) * degToM;
            double horizM = Math.Sqrt(eastM * eastM + northM * northM);
            double heightM = vessel.altitude - rwy.AltMsl;
            double slantM = Math.Sqrt(horizM * horizM + heightM * heightM);

            DmeKm = slantM * 0.001;
            // Bearing from aircraft to GS anchor
            double bearingRad = Math.Atan2(-eastM, -northM);
            BearingToGsDeg = Normalize360(bearingRad * 180.0 / Math.PI);

            // Runway inbound unit vector (along HeadingDeg)
            double hdgRad = rwy.HeadingDeg * Math.PI / 180.0;
            double rwyEast = Math.Sin(hdgRad);
            double rwyNorth = Math.Cos(hdgRad);
            // Right-of-runway unit vector (90 deg clockwise from inbound)
            double rightEast = Math.Cos(hdgRad);
            double rightNorth = -Math.Sin(hdgRad);

            // Along-track distance BEFORE threshold (positive on approach, negative past touchdown)
            double alongBeforeM = -(eastM * rwyEast + northM * rwyNorth);
            // Cross-track offset (+ right of centerline, - left of centerline)
            double crossRightM = eastM * rightEast + northM * rightNorth;

            Profile = SSAGlidePath.For(rwy.ShortId, SelectedGsDeg, radius);
            if (Profile != null && horizM <= 65000)
            {
                Profile.Project(vessel.latitude, vessel.longitude, vessel.altitude,
                    out alongBeforeM, out Station, out DeckHeight, out crossRightM);
                double phi = Profile.PlaneAngle(alongBeforeM)*Math.PI/180;
                double track = SSAAfdsController.GroundTrack(vessel);
                ForwardSpeed = double.IsNaN(track) ? 0 : vessel.horizontalSrfSpeed *
                    Math.Cos((track-rwy.HeadingDeg)*Math.PI/180);
                DeckSink = -vessel.verticalSpeed*Math.Cos(phi) - ForwardSpeed*Math.Sin(phi);
                TargetAngle = Profile.Tangent(alongBeforeM - EyeForward);
                PathError = vessel.altitude - VesselTarget(Profile, alongBeforeM);
                EyeAngle = SSAGlidePath.Optical(Station + EyeForward*Math.Cos(phi)-EyeUp*Math.Sin(phi),
                    DeckHeight + EyeUp*Math.Cos(phi)+EyeForward*Math.Sin(phi));
                if (vessel.Landed && vessel.horizontalSrfSpeed < 2 && Math.Abs(crossRightM) < 60 &&
                    SSAField.OnStrip(rwy.ShortId,Station) && DeckHeight > .25 && DeckHeight < 25)
                {
                    GroundOffset = DeckHeight;
                    GroundMeasured = true;
                }
            }
            else Profile = null;

            AlongTrackKm = alongBeforeM * 0.001;
            CrossTrackKm = crossRightM * 0.001;

            // Localizer anchored at far threshold (prevents reversal before touchdown)
            double locEastM = (vessel.longitude - rwy.LocLon) * degToM * cosLat;
            double locNorthM = (vessel.latitude - rwy.LocLat) * degToM;
            double locAlongM = -(locEastM * rwyEast + locNorthM * rwyNorth);
            double locCrossM = locEastM * rightEast + locNorthM * rightNorth;

            // Angular localizer deviation: + means aircraft is LEFT of centerline (need to fly RIGHT)
            double locErrRad = Math.Atan2(-locCrossM, Math.Max(150.0, locAlongM));
            LocErrorDeg = locErrRad * 180.0 / Math.PI;
            LocDots = Mathf.Clamp((float)(LocErrorDeg / 2.5), -1.0f, 1.0f);

            // Glideslope deviation relative to SelectedGsDeg:
            // + = aircraft is ABOVE glideslope (fly down), - = BELOW glideslope (fly up)
            double actualAngleDeg = Math.Atan2(heightM, Math.Max(50.0, alongBeforeM)) * 180.0 / Math.PI;
            GsErrorDeg = Profile == null ? actualAngleDeg - SelectedGsDeg :
                Math.Atan2(PathError, Math.Max(50, alongBeforeM - EyeForward))*180/Math.PI;
            double fullScaleGs = Math.Max(0.7, SelectedGsDeg * 0.22);
            GsDeviationDots = 2 * GsErrorDeg / fullScaleGs;
            GsDots = Mathf.Clamp((float)(GsDeviationDots / 2), -1.0f, 1.0f);

            SignalValid = DmeKm <= 60.0;
            LocValid = SignalValid && DmeKm <= 48.0 && locAlongM > -200.0 && Math.Abs(LocErrorDeg) <= 35.0;
            GsValid = LocValid && DmeKm <= 30.0 && alongBeforeM > -100.0 && Math.Abs(LocErrorDeg) <= 18.0;

            // Trajectories landing impact projection relative to runway threshold
            TrajValid = trajHasImpact;
            TrajImpactTimeSec = trajTimeSec;
            if (trajHasImpact)
            {
                double tEastM = (trajLon - rwy.GsLon) * degToM * cosLat;
                double tNorthM = (trajLat - rwy.GsLat) * degToM;
                // Downrange: + = overshooting past threshold along runway, - = undershooting short
                TrajDownrangeKm = (tEastM * rwyEast + tNorthM * rwyNorth) * 0.001;
                TrajCrossrangeKm = (tEastM * rightEast + tNorthM * rightNorth) * 0.001;
            }
            else
            {
                TrajDownrangeKm = 0;
                TrajCrossrangeKm = 0;
            }
        }

        public static double Normalize360(double deg)
        {
            double r = deg % 360.0;
            return r < 0 ? r + 360.0 : r;
        }

        public static double Normalize180(double deg)
        {
            double r = (deg + 180.0) % 360.0;
            if (r < 0) r += 360.0;
            return r - 180.0;
        }
    }
}
