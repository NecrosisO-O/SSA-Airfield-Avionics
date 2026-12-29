using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    public struct SSAFmcProgress
    {
        public double RemainingKm, EteSeconds, FlowKgPerSecond, ArrivalFuelKg;
        public bool InsufficientFuel;
    }

    public sealed partial class SSAFmc
    {
        private struct FuelSample
        {
            public double Density, Amount, UnitsPerSecond;
        }

        private readonly Dictionary<int, FuelSample> _fuel = new Dictionary<int, FuelSample>();
        private float _fuelTime = float.NegativeInfinity;
        private bool _flowValid;
        private int _fuelParts = -1;

        // The first unavailable constituent stops the current engine mix, even if
        // a different tank still contains a large mass of propellant.
        private struct FuelBudget
        {
            internal double Flow, Mass, Seconds;
            internal double Arrival(double seconds) => seconds <= Seconds ?
                Math.Max(0, Mass - Flow * seconds) : double.NaN;
        }

        private bool TryFuelBudget(Vessel v, out FuelBudget result)
        {
            result = new FuelBudget { Seconds = double.PositiveInfinity };
            float now = Time.realtimeSinceStartup;
            if (now < _fuelTime || now - _fuelTime >= .25f || _fuelParts != v.parts?.Count)
            {
                _fuelTime = now;
                _fuelParts = v.parts?.Count ?? -1;
                _flowValid = SampleFuel(v);
            }
            if (!_flowValid) return false;
            foreach (FuelSample sample in _fuel.Values)
            {
                if (!(sample.UnitsPerSecond > 0)) return false;
                result.Flow += sample.UnitsPerSecond * sample.Density;
                result.Mass += sample.Amount * sample.Density;
                result.Seconds = Math.Min(result.Seconds, sample.Amount / sample.UnitsPerSecond);
            }
            return result.Flow > 0 && Finite(result.Flow) && Finite(result.Mass) && Finite(result.Seconds);
        }

        // KSP reports total mixture units/s. Split this by the same ratios as EICAS,
        // then exclude intake gases and resources without mass before summing in kg.
        private bool SampleFuel(Vessel v)
        {
            _fuel.Clear();
            if (v.parts == null) return false;
            for (int i = 0; i < v.parts.Count; i++)
            {
                var part = v.parts[i];
                if (part == null) continue;
                for (int j = 0; j < part.Modules.Count; j++)
                {
                    if (!(part.Modules[j] is ModuleEngines e) || !e.EngineIgnited || e.nonThrustMotor ||
                        e.engineShutdown || !e.isEnabled || e.flameout || !e.isOperational) continue;
                    if (e.fuelFlowGui == 0 && e.finalThrust == 0) continue;
                    if (!(e.fuelFlowGui > 0) || !Finite(e.fuelFlowGui) || !(e.ratioSum > 0) ||
                        !Finite(e.ratioSum) || e.propellants == null || e.propellants.Count == 0) return false;
                    foreach (var prop in e.propellants)
                    {
                        if (prop == null || prop.resourceDef == null || !Finite(prop.ratio) ||
                            prop.ratio < 0 || !Finite(prop.resourceDef.density)) return false;
                        if (prop.name == "IntakeAir" || prop.name == "IntakeAtm" || prop.name == "wbiAtmosphere" ||
                            prop.ratio == 0 || prop.resourceDef.density <= 0) continue;
                        if (!_fuel.TryGetValue(prop.id, out FuelSample sample))
                        {
                            v.GetConnectedResourceTotals(prop.id, out double amount, out double capacity);
                            if (!Finite(amount) || amount < 0 || !Finite(capacity) || capacity <= 0) return false;
                            sample.Density = prop.resourceDef.density * 1000.0;
                            sample.Amount = amount;
                        }
                        sample.UnitsPerSecond += e.fuelFlowGui / e.ratioSum * prop.ratio;
                        _fuel[prop.id] = sample;
                    }
                }
            }
            return _fuel.Count > 0;
        }

        // True means an ACT distance is available. Unavailable estimates are NaN.
        public bool TryGetProgress(out SSAFmcProgress progress)
        {
            progress = new SSAFmcProgress { RemainingKm = double.NaN, EteSeconds = double.NaN,
                FlowKgPerSecond = double.NaN, ArrivalFuelKg = double.NaN };
            Vessel v = _state.Vessel;
            if (!ValidPosition(v) || !OnBody(Target, Body.name)) return false;
            double km = _finalPassed && ActiveDestination != null ? DistanceToFixKm(v, ActiveDestination) : 0;
            if (!_finalPassed)
            {
                double cut = 0;
                for (int i = ActiveLegIndex; i < _active.Fixes.Count; i++)
                    km += ProfileLegKm(v, i, ref cut, out _);
                if (ActiveDestination != null) km += SegmentKm(Body, _active.Fixes[_active.Fixes.Count-1], ActiveDestination);
            }
            if (!Finite(km)) return false;
            progress.RemainingKm = km;
            if (v.horizontalSrfSpeed > 1 && Finite(v.horizontalSrfSpeed))
                progress.EteSeconds = km * 1000 / v.horizontalSrfSpeed;

            if (!TryFuelBudget(v, out FuelBudget fuel)) return true;
            progress.FlowKgPerSecond = fuel.Flow;
            progress.InsufficientFuel = progress.EteSeconds > fuel.Seconds;
            progress.ArrivalFuelKg = fuel.Arrival(progress.EteSeconds);
            return true;
        }

        // Both PROG and VNAV place an anticipated waypoint at the midpoint of
        // the turn. After sequencing, PlannedKm already contains the unflown arc.
        private double ProfileLegKm(Vessel v, int index, ref double prior, out Turn turn)
        {
            turn = PlannedCorner(v, index);
            double leg = index == ActiveLegIndex ? LegDistance(v) :
                SegmentKm(Body, _active.Fixes[index - 1], _active.Fixes[index]);
            double km = Math.Max(0, leg - prior - turn.Saving);
            prior = turn.Saving;
            return km;
        }
    }
}
