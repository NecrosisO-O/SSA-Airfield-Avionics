using System;
using UnityEngine;

namespace SSAAvionics
{
    // FlightCtrlState signs: pitch up, roll right, yaw right. Angles in degrees,
    // rates in degrees/s. No mode selection, action-group writes or part mutation here.
    internal sealed class SSAEntryLaw
    {
        internal double Alpha, Beta, Bank, RateP, RateR, RateY;
        internal double Pitch, Roll, Yaw, JetPitch, JetRoll, JetYaw;
        internal bool Limited;
        private Axis _pitch, _roll, _yaw;
        private double _alphaOffset, _betaOffset, _manualTime, _manualSign;
        private const double Degrees = 180 / Math.PI;

        private static double Clamp(double x, double lo, double hi) => Math.Max(lo, Math.Min(x, hi));
        private static double Bound(double x, double limit) => Clamp(x, -limit, limit);
        private static double Wrap(double x) => x > 180 ? x - 360 : x < -180 ? x + 360 : x;
        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        internal void Reset()
        {
            _pitch = _roll = _yaw = default;
            _alphaOffset = _betaOffset = _manualTime = _manualSign = 0;
            Alpha = Beta = Bank = RateP = RateR = RateY = 0;
            Pitch = Roll = Yaw = JetPitch = JetRoll = JetYaw = 0;
            Limited = false;
        }

        private bool Invalid()
        {
            Reset();
            return false;
        }

        private static bool FlightPath(SSAVesselState s, out double alpha, out double beta, out double q, out double weight)
        {
            alpha = beta = q = weight = 0;
            var v = s?.Vessel;
            if (v == null || !v.loaded || v.packed || v.ReferenceTransform == null) return false;
            var vel = v.ReferenceTransform.InverseTransformDirection((Vector3)v.srf_velocity);
            // Plane projections agree with FAR PhysicsCalcs even at large incidence.
            // Do not fold reverse flight into a plausible forward-facing attitude.
            if (!(vel.sqrMagnitude > 25 && vel.y > 0 && Finite(vel.sqrMagnitude))) return false;
            alpha = Math.Atan2(vel.z, vel.y) * Degrees;
            beta = Math.Atan2(vel.x, vel.y) * Degrees;
            q = s.DynPressKpa;
            if (!Finite(q) || q < 0) q = v.dynamicPressurekPa;
            if (!Finite(q) || q < 0) return false;
            if (s.FarSample && Math.Abs(s.AoADeg - alpha) < 15 && Math.Abs(s.SideslipDeg - beta) < 15)
                weight = Clamp((q - .002) / .03, 0, 1);
            return true;
        }

        // Also used before engagement for capture and telemetry, including above
        // the atmosphere where a zero from the FAR API is not an AoA measurement.
        internal static bool TryAngles(SSAVesselState s, out double alpha, out double beta)
        {
            if (!FlightPath(s, out alpha, out beta, out _, out double weight)) return false;
            if (weight > 0)
            {
                alpha += weight * (s.AoADeg - alpha);
                beta += weight * (s.SideslipDeg - beta);
            }
            return true;
        }

        internal bool Step(SSAVesselState s, double dt, double targetAoa, double targetBank, int rollMode, double manualRoll)
        {
            if (!FlightPath(s, out double alpha, out double beta, out double q, out double weight)) return Invalid();
            var v = s.Vessel;
            if (v.LandedOrSplashed || v.mainBody == null || v.rootPart == null || v.rootPart.rb == null) return Invalid();
            var frame = v.ReferenceTransform;
            var up = frame.InverseTransformDirection((Vector3)(v.CoM - v.mainBody.position).normalized);
            if (!(up.x * up.x + up.z * up.z > .01)) return Invalid();
            double bank = Math.Atan2(-up.x, -up.z) * Degrees;
            var gyro = -frame.InverseTransformDirection(v.rootPart.rb.angularVelocity);
            // Blend the FAR correction (wind, sampling lag) rather than slowing
            // the body motion itself. Continue tracking surface prograde in vacuum.
            double smooth = dt / (.15 + dt);
            _alphaOffset += smooth * ((weight > 0 ? weight * (s.AoADeg - alpha) : 0) - _alphaOffset);
            _betaOffset += smooth * ((weight > 0 ? weight * (s.SideslipDeg - beta) : 0) - _betaOffset);
            return Advance(dt, targetAoa, targetBank, rollMode, manualRoll, alpha + _alphaOffset, beta + _betaOffset,
                bank, gyro.x * Degrees, gyro.y * Degrees, gyro.z * Degrees, q, q <= 0 ? 0 : s.Mach);
        }

        // Separated from vessel sampling so recorded and simulated flights exercise the same controller.
        internal bool Advance(double dt, double targetAoa, double targetBank, int rollMode, double manualRoll,
            double alpha, double beta, double bank, double rateP, double rateR, double rateY, double q, double mach)
        {
            if (!(dt > 0 && dt <= .16 && targetAoa >= -5 && targetAoa <= 40 && Math.Abs(targetBank) <= 60 &&
                rollMode >= 0 && rollMode <= 2 && Finite(manualRoll) && Math.Abs(alpha) < 80 && Math.Abs(beta) < 70 &&
                Math.Abs(bank) <= 180 && Math.Abs(rateP) <= 360 && Math.Abs(rateR) <= 360 && Math.Abs(rateY) <= 360 &&
                Finite(q) && q >= 0 && Finite(mach) && mach >= 0)) return Invalid();
            Alpha = alpha; Beta = beta; Bank = bank;
            RateP = rateP; RateR = rateR; RateY = rateY;
            // Approximate authority per unit input. At a given pressure the C6
            // elevon response increases as Mach falls. Rate feedback handles trim
            // changes with CG, actual surface effectiveness and wheel availability.
            double load = q / Math.Max(1.8, mach);
            double pGain = 1.5 + 12 * load;
            double rGain = 5 + 7 * load;
            double yGain = 1.5 + 5 * load;
            Pitch = _pitch.Track(dt, alpha, targetAoa - alpha, rateP, pGain, 2.2, 1, load);
            if (rollMode == 0)
            {
                Roll = Bound(manualRoll, 1);
                _roll = default;
                // A held, substantial manual input can still request help when
                // the aircraft is not rolling. Release or reversal cancels it.
                double sign = Math.Sign(Roll);
                if (_manualSign != sign || Math.Abs(Roll) < .55 || rateR * sign >= 1.5)
                    _manualTime = 0;
                else _manualTime += dt;
                _manualSign = sign;
                JetRoll = Clamp((_manualTime - .65) / .25, 0, 1);
            }
            else
            {
                _manualTime = _manualSign = 0;
                double command = rollMode == 1 ? 0 : targetBank;
                Roll = _roll.Track(dt, bank, Wrap(command - bank), rateR, rGain, 4, 2, load);
                JetRoll = _roll.Assist;
            }
            // Positive yaw decreases beta. Rolling about the nose at incidence
            // creates beta; yaw with that roll before a large slip develops.
            double coupled = Bound(rateR * Math.Tan(Bound(alpha, 55) / Degrees), 12);
            Yaw = _yaw.Track(dt, -beta, beta, rateY - coupled, yGain, 2.5, 1, load);
            JetPitch = _pitch.Assist;
            JetYaw = _yaw.Assist;
            Limited = _pitch.Limited || _roll.Limited || _yaw.Limited;
            return true;
        }

        private struct Axis
        {
            private bool _sampled;
            private double _last, _drift, _trim, _demandTime, _hold, _limitTime, _rateCommand;
            internal double Assist;
            internal bool Limited => _limitTime >= 4;

            internal double Track(double dt, double angle, double error, double gyro, double gain,
                double maxRate, double tolerance, double load)
            {
                // The relative angle also moves while the inertial gyro is zero
                // (curved trajectory, local horizon). Estimate only the slow
                // difference, keeping the fast damping path on the gyro.
                if (_sampled)
                {
                    double change = Wrap(angle - _last) / dt;
                    _drift += dt / (.36 + dt) * Bound(change - gyro - _drift, 4);
                    _drift = Bound(_drift, 5);
                }
                _sampled = true;
                _last = angle;
                double rate = gyro + _drift;
                double desired = Bound(.72 * error, maxRate);
                // Ramp a new request, but do not postpone braking at capture.
                if (desired * _rateCommand < 0) _rateCommand = 0;
                double ramp = dt * Math.Min(2 * maxRate, .8 * gain);
                _rateCommand = Bound(_rateCommand + Bound(desired - _rateCommand, ramp), Math.Abs(desired));
                double miss = _rateCommand - rate;
                double damper = Clamp(2.55 / gain, .018, .72);
                // Aerodynamic trim fades on the way out of the atmosphere.
                // Integrating a vacuum slew would carry torque through capture
                // and force repeated jet reversals when wheel authority is low.
                double air = Math.Min(load / .08, 1);
                double integral = air * Math.Min(.15, .027 + .62 * damper);
                _trim *= 1 - dt * (1 - air) * .35;
                // Conditional integration preserves trim while the rate tracks;
                // reverse commands can immediately take the loop off its stop.
                double command = _trim + damper * miss;
                if (Math.Abs(command) < 1 || miss * command < 0)
                    _trim = Bound(_trim + dt * integral * Bound(miss, 3), .96);
                command = Bound(_trim + damper * miss, 1);

                double absError = Math.Abs(error), absMiss = Math.Abs(miss);
                bool lagging = absError > tolerance && rate * Math.Sign(error) < Math.Abs(_rateCommand) * .45;
                bool runaway = absMiss > 1 + Math.Min(load, 2.5) && rate * miss < 0;
                bool weak = lagging || runaway;
                _limitTime = weak ? Math.Min(5, _limitTime + dt) : Math.Max(0, _limitTime - 3 * dt);

                // Permit jets only on the struggling axis, in the corrective
                // direction. A large steady surface deflection alone is normal.
                bool useful = command * miss > 0 && Math.Abs(command) > .09;
                _demandTime = weak && useful ? _demandTime + dt : 0;
                double delay = runaway ? .2 : Math.Abs(command) > .85 ? .48 : 1.15;
                if (_demandTime >= delay) _hold = .28;
                else _hold = Math.Max(0, _hold - dt);
                double request = useful && _hold > 0 ? Clamp(absMiss / maxRate, .2, 1) : 0;
                Assist += Bound(request - Assist, dt * 6);
                if (!useful) Assist = _hold = 0;
                return command;
            }
        }
    }
}
