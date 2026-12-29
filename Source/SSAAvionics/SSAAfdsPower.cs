using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SSAAvionics
{
    public sealed partial class SSAAfdsController
    {
        private readonly List<ModuleEngines> _engines = new List<ModuleEngines>();
        private int _partsSeen, _powerKey;
        private double _scan, _effective, _lagWeight, _previousIas, _iasTrend, _idleLag;
        internal double SpoolSeconds { get; private set; }
        internal double ActualLever => _effective;
        internal double DecelDistance => Vnav.BrakeMetres;
        internal string PowerSource => AtMode == AfdsAtMode.Speed ? "A/T" : AutoThrust ? AtMode.ToString() : "MAN";

        private void SensePower(Vessel v, double dt)
        {
            _scan -= dt;
            if (_scan <= 0 || _partsSeen != v.parts.Count)
            {
                _engines.Clear();
                _partsSeen = v.parts.Count;
                _scan = 1;
                foreach (var part in v.parts)
                    foreach (PartModule m in part.Modules)
                        if (m is ModuleEngines eng) _engines.Add(eng);
            }
            double sum = 0, response = 0, idle = 0, effective = 0;
            int signature = 17;
            foreach (var e in _engines)
            {
                if (!SSAEngineControl.Lit(e) || !e.isOperational || e.flameout ||
                    e.throttleLocked || e.independentThrottle || e.thrustPercentage < .1f) continue;
                double limit = e.thrustPercentage * .01;
                double current = Math.Min(1,Math.Max(0,e.currentThrottle / limit));
                // Normalize to available thrust at the current Mach and density. Do not
                // divide by a nearly stopped engine, or weight only the running ones.
                double weight = current > .02 && e.finalThrust > .01 ? e.finalThrust/current : e.maxThrust*limit;
                if (!(weight > 0) || double.IsInfinity(weight) || double.IsNaN(current)) continue;
                signature = unchecked(signature*31 + e.GetInstanceID());
                sum += weight;
                effective += current*weight;
                if (e.useEngineResponseTime)
                {
                    response += weight/Math.Max(.05,e.engineAccelerationSpeed);
                    idle += weight/Math.Max(.05,e.engineDecelerationSpeed);
                }
            }
            _effective = sum > 0 ? effective/sum : _throttle;
            _idleLag = sum > 0 ? idle/sum : 0;
            SpoolSeconds = sum > 0 ? response/sum : 0;
            _lagWeight = Math.Min(1, (_effective > _throttle ? _idleLag/3 : SpoolSeconds/5));
            if (_powerKey != signature)
            {
                _powerKey = signature;
                _iasTrend = _accel = 0;
                _previousIas = _sensors.IasMs;
                _lastSpeed = SpeedIsMach ? v.srfSpeed : _previousIas;
            }
            if (dt > 0 && !double.IsNaN(_sensors.IasMs) && !double.IsInfinity(_sensors.IasMs))
            {
                _iasTrend += ( (_sensors.IasMs - _previousIas) - dt*_iasTrend ) / (.9+dt);
                _previousIas = _sensors.IasMs;
            }
            Vnav.IdleResponse = _idleLag;
        }

        // One field per frame, stable key per engine including the MultiModeEngine channel.
        private string EngineLog()
        {
            var b = new StringBuilder();
            foreach (var e in _engines)
            {
                if (e == null || e.part == null) continue;
                if (b.Length > 0) b.Append('|');
                b.AppendFormat(CultureInfo.InvariantCulture,"{0}:{1}:{2}:{3:F3}:{4:F3}:{5:F2}",
                    e.part.flightID, Clean(e.engineID), e.EngineIgnited ? e.flameout ? "FLAME" : "ON" : "OFF",
                    e.requestedThrottle,e.currentThrottle,e.finalThrust);
            }
            return b.ToString();
        }
        private static string Clean(string s) => (s ?? "").Replace(',', '/').Replace('|','/').Replace(':','/').Replace('\r',' ').Replace('\n',' ');
    }
}
