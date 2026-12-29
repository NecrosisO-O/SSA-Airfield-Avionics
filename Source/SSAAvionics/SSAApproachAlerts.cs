using System;

namespace SSAAvionics
{
    // The same landing geometry applies to instantaneous closure and to each
    // forward terrain sample. Distances are measured from the ILS touchdown point.
    internal readonly struct SSALandingPath
    {
        private readonly double _distance, _alongSpeed, _slope, _elevation;
        private readonly SSAGlidePath _profile;
        private readonly double _eyeOffset, _error, _errorRate;

        private SSALandingPath(double distance, double alongSpeed, double slope, double elevation,
            SSAGlidePath profile, double eyeOffset, double error, double errorRate)
        {
            _profile = profile;
            _eyeOffset = Math.Max(0,Math.Min(12,eyeOffset));
            _error = error;
            _errorRate = errorRate;
            _distance = distance;
            _alongSpeed = alongSpeed;
            _slope = slope;
            _elevation = elevation;
        }

        internal static SSALandingPath FromIls(double distance, double cross, double halfWidth,
            double trackError, double speed, double vs, double slopeDegrees, double dots, double elevation,
            SSAGlidePath profile = null, double eyeOffset = 0, double pathError = 0)
        {
            if (!(distance > 0 && speed >= 40 && vs < 0 &&
                  Math.Abs(trackError) <= 5 && Math.Abs(cross) <= halfWidth + distance * .0175))
                return default;
            double heading = trackError * Math.PI / 180;
            double forward = speed * Math.Cos(heading);
            double descent = Math.Atan2(-vs, forward) * 180 / Math.PI;
            // A centered needle alone is insufficient if crossing the beam or diving.
            if (!(Math.Abs(cross + distance * Math.Tan(heading)) <= halfWidth &&
                  Math.Abs(descent - slopeDegrees) <= .5)) return default;
            double slope = Math.Tan(slopeDegrees * Math.PI / 180);
            double rate = vs + forward*slope;
            // At the 27R shoreline a metre subtends progressively more dots.
            // Accept a small, decreasing deficit only on a track over the strip.
            // Mode 5 still uses the original deviation and remains independent.
            bool recovering = profile != null && profile.Coastal && distance <= 2500 &&
                dots >= -1.5 && dots < -1 && pathError >= -13 && pathError < 0 && rate > 0;
            if (!(Math.Abs(dots) <= 1 || recovering)) return default;
            return new SSALandingPath(distance, forward, slope, elevation, profile, eyeOffset, pathError, rate);
        }

        internal bool OnSurveyedFinal => _profile != null && _distance > 0 && _distance <= 5500 &&
            Math.Abs(_error) <= 5 && Math.Abs(_errorRate) <= 1;
        internal bool PastTouchdown(double seconds) => _distance > 0 && seconds * _alongSpeed > _distance;

        internal bool ExpectedSurface(double seconds, double terrain, double clearance)
        {
            double remaining = _distance - seconds * _alongSpeed;
            // A tangent extrapolated to the GS station is below the optical
            // ray by the eye-to-vessel offset. Compare like references only
            // over the surveyed deck, never for current RA, a ridge or the coast.
            if (!(_distance > 0 && remaining >= 0 && remaining <= 2500 && terrain <= _elevation + 12)) return false;
            if (_profile == null) return clearance >= Math.Min(60, .5*remaining*_slope);
            if (terrain > _profile.DeckAltitude(remaining) + 2) return false;
            if (seconds > 0 && remaining < 500) clearance += _eyeOffset;
            return clearance >= Math.Min(60, .5*(_profile.Height(remaining) - _profile.Height(0)));
        }

        // Compare both the measured velocity ray and a damped return to the
        // curved beam. Only the known approach surface can qualify for relief.
        // Preserve the instantaneous prediction close in and for every obstacle.
        internal bool ForwardConflict(double seconds, double terrain, double clearance)
        {
            if (clearance >= 60 || ExpectedSurface(seconds, terrain, clearance)) return false;
            double remaining = _distance - seconds*_alongSpeed;
            if (_profile == null || seconds <= 6 || remaining < 0 || remaining > 2500) return true;
            const double tau = 6;
            double error = (_error + (_errorRate + _error/tau)*seconds)*Math.Exp(-seconds/tau);
            // Over the first 500 m of pavement the unflared beam intersects
            // the deck. Blend the residual error out only after the threshold.
            if (remaining < 500) error *= remaining/500;
            double predicted = _profile.Height(remaining) - _eyeOffset + Math.Min(0, error) - terrain;
            return !ExpectedSurface(seconds, terrain, predicted);
        }

        internal bool ExcessClosure(double radioHeight, double terrain, double closure, double vs, bool ridgeClear = false)
        {
            double limit = 10 + (radioHeight - 30) / 18;
            if (!(closure > limit)) return false;
            if (-vs > limit) return true;
            // Only a valid, aligned ILS path with verified live clearance can
            // pass a rise on the mountainous side without a Mode 2 call.
            if (ridgeClear && _profile != null && !_profile.Coastal && _error >= -8) return false;
            return !ExpectedSurface(0, terrain, radioHeight);
        }
    }

    // Per-vessel flight history. A momentary loss of wheel contact is not an approach.
    internal sealed class SSAApproachAlerts
    {
        internal enum MinimumsCall { None, Approaching, Minimums }
        private double _previousAlt, _setting = double.NaN;
        private bool _baro, _approachCalled, _minimumsCalled;
        private double _recoveryTime, _peakGroundSpeed;
        private bool _lowSpeedCalled;
        internal bool AboveRunwayWindow { get; private set; }
        internal bool Rollout { get; private set; }

        internal void ResetMinimums() => _setting = double.NaN;

        internal MinimumsCall Minimums(double setting, bool baro, double altitude, double vs)
        {
            bool same = _setting == setting && _baro == baro;
            double previous = _previousAlt;
            _setting = setting;
            _baro = baro;
            _previousAlt = altitude;
            if (!same || altitude > setting + 60) _approachCalled = _minimumsCalled = false;
            if (!same || (!baro && setting <= 0) || vs >= -0.5) return MinimumsCall.None;
            if (!_minimumsCalled && previous > setting && altitude <= setting)
            {
                _approachCalled = _minimumsCalled = true;
                return MinimumsCall.Minimums;
            }
            if (!_approachCalled && previous > setting + 30 && altitude <= setting + 30 && altitude > setting)
            {
                _approachCalled = true;
                return MinimumsCall.Approaching;
            }
            return MinimumsCall.None;
        }

        internal bool LowSpeed(bool eligible, double fraction, double dt)
        {
            _recoveryTime = fraction < 0.2 ? _recoveryTime + dt : 0;
            if (_recoveryTime >= 2) _lowSpeedCalled = false;
            if (!eligible || _lowSpeedCalled || fraction <= 0.35) return false;
            _lowSpeedCalled = true;
            return true;
        }

        // Returns true on the first ground sample after an approach. Keep rollout through a bounce.
        internal bool UpdateRunway(bool airborne, bool landed, double radioHeight, double speed, bool brakingOrIdle)
        {
            if (airborne)
            {
                if (radioHeight >= 30) AboveRunwayWindow = true;
                if (AboveRunwayWindow) Rollout = false;
                _peakGroundSpeed = 0;
                return false;
            }
            bool touchdown = landed && AboveRunwayWindow;
            AboveRunwayWindow = false;
            if (!landed || speed <= 20)
            {
                Rollout = false;
                _peakGroundSpeed = 0;
            }
            else
            {
                _peakGroundSpeed = Math.Max(_peakGroundSpeed, speed);
                // A rejected takeoff also needs distance calls. Require a real loss of speed.
                if (touchdown || (brakingOrIdle && _peakGroundSpeed >= 30 && _peakGroundSpeed - speed >= 3))
                    Rollout = true;
            }
            return touchdown;
        }
    }
}
