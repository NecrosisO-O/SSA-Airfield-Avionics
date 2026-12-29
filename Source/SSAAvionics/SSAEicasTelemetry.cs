using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed class SSAEicasTelemetry
    {
        private sealed class Engine
        {
            internal Part Part;
            internal ModuleEngines Primary, Secondary;
            internal MultiModeEngine Multi;
            internal string Name, Type, Key;
            internal int ModuleIndex, Slot = -1;
            internal ModuleEngines Selected => Multi == null || Multi.runningPrimary ? Primary : Secondary;
        }

        private sealed class Fuel
        {
            internal int Id;
            internal string Label;
            internal double Density, Amount, Capacity, Rate, Locked, Demand;
        }

        private struct Intake
        {
            internal double Supply, Active, Closed;
        }

        private readonly List<Engine> _engines = new List<Engine>();
        private readonly Dictionary<int, Fuel> _fuel = new Dictionary<int, Fuel>();
        private readonly List<Fuel> _fuelOrder = new List<Fuel>();
        private readonly Dictionary<int, Intake> _intakes = new Dictionary<int, Intake>();
        private readonly List<int> _airIds = new List<int>();
        // Lever groups 1..3 (air-breathing / multimode) and rocket groups 1..3; grouping comes from SSAOverhead.EngineSlot
        // so the EICAS columns, the cutoff levers, the ROCKET ENG panel and the CAS numbers always agree.
        private readonly SSAEngineIndication[] _indications = new SSAEngineIndication[3];
        private readonly SSAEngineIndication[] _rockets = new SSAEngineIndication[3];
        private static readonly string[] FlameoutText = { "ENG 1 FLAMEOUT", "ENG 2 FLAMEOUT", "ENG 3 FLAMEOUT", "RKT 1 FAIL", "RKT 2 FAIL", "RKT 3 FAIL" };
        private static readonly string[] HotText = { "ENG 1 OVERHEAT", "ENG 2 OVERHEAT", "ENG 3 OVERHEAT", "RKT 1 OVERHEAT", "RKT 2 OVERHEAT", "RKT 3 OVERHEAT" };
        private static readonly string[] WarmText = { "ENG 1 TEMP HIGH", "ENG 2 TEMP HIGH", "ENG 3 TEMP HIGH", "RKT 1 TEMP HIGH", "RKT 2 TEMP HIGH", "RKT 3 TEMP HIGH" };
        private SSAFuelIndication[] _fuelIndications = Array.Empty<SSAFuelIndication>();
        private readonly int[] _activeGroup = new int[6];
        private readonly List<Part> _parts = new List<Part>();
        private Part _hottest;
        private string _hottestTitle;
        private int _fuelCount;
        private double _lastAirTime, _ignitionThrust, _ignitionFlow, _mass;
        private float _air, _airTrend, _lastAir, _limit;
        private bool _airSample, _hasAir, _airAvailable, _hasAirDemand, _closedAvailable, _lowPropellant, _canMode, _canEngine;
        private double _total, _endurance;

        private static bool AirProp(string name) => SSAEngineControl.AirPropellant(name);
        internal bool IntakeLow => _hasAirDemand && _air < 100;
        internal double IntakePercent => _hasAirDemand ? _air : double.NaN;

        private static bool AirEngine(ModuleEngines engine) => SSAEngineControl.Air(engine);

        private static string Title(Part part) => (part.partInfo?.title ?? part.name ?? "").ToUpperInvariant();

        private void Scan(Vessel vessel)
        {
            _engines.Clear();
            _fuel.Clear();
            _fuelOrder.Clear();
            _intakes.Clear();
            _airIds.Clear();
            _parts.Clear();
            _airSample = false;
            _airTrend = 0;
            RegisterFuel(PartResourceLibrary.Instance.GetDefinition("MonoPropellant"));
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                Part p = vessel.parts[i];
                _parts.Add(p);
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is MultiModeEngine multi && multi.PrimaryEngine != null && multi.SecondaryEngine != null)
                        AddEngine(p, multi.PrimaryEngine, multi.SecondaryEngine, multi, j);
                    else if (p.Modules[j] is ModuleEngines engine && !engine.nonThrustMotor && !IsPaired(p, engine))
                        AddEngine(p, engine, null, null, j);
                }
            }
            _fuelIndications = new SSAFuelIndication[_fuel.Count];
        }

        private static bool IsPaired(Part p, ModuleEngines engine)
        {
            for (int i = 0; i < p.Modules.Count; i++)
                if (p.Modules[i] is MultiModeEngine multi && multi.PrimaryEngine != null && multi.SecondaryEngine != null &&
                    (multi.PrimaryEngine == engine || multi.SecondaryEngine == engine)) return true;
            return false;
        }

        private void AddEngine(Part part, ModuleEngines primary, ModuleEngines secondary, MultiModeEngine multi, int module)
        {
            bool air = AirEngine(primary) || AirEngine(secondary);
            string name = Title(part);
            if (name.Contains("R.A.P.I.E.R.")) name = "RAPIER";
            else if (name.Contains("NERV")) name = "NERV";
            else if (name.Contains("WHIPLASH")) name = "WHIPLASH";
            else if (name.Contains("PANTHER")) name = "PANTHER";
            string key = (part.partInfo?.name ?? part.name) + "/" + module;
            _engines.Add(new Engine { Part = part, Primary = primary, Secondary = secondary, Multi = multi,
                Name = name, Type = air ? secondary == null || AirEngine(primary) && AirEngine(secondary) ? "AIR" : "AIR+RKT" : "RKT",
                Key = key, ModuleIndex = module });
            RegisterEngineFuel(primary);
            RegisterEngineFuel(secondary);
        }

        private void RegisterEngineFuel(ModuleEngines engine)
        {
            if (engine?.propellants == null) return;
            foreach (Propellant prop in engine.propellants)
            {
                if (AirProp(prop.name))
                {
                    if (!_intakes.ContainsKey(prop.id)) { _intakes.Add(prop.id, default(Intake)); _airIds.Add(prop.id); }
                }
                else RegisterFuel(prop.resourceDef);
            }
        }

        private void RegisterFuel(PartResourceDefinition def)
        {
            if (def == null || def.density <= 0 || _fuel.ContainsKey(def.id)) return;
            string label;
            switch (def.name)
            {
                case "LiquidFuel": label = "LF"; break;
                case "Oxidizer": label = "OX"; break;
                case "MonoPropellant": label = "MONO"; break;
                case "LqdHydrogen": label = "LH2"; break;
                case "LqdOxygen": label = "LOX"; break;
                case "LqdMethane": label = "CH4"; break;
                case "SolidFuel": label = "SOLID"; break;
                case "XenonGas": label = "XE"; break;
                default: label = def.displayName.ToUpperInvariant(); break;
            }
            var fuel = new Fuel { Id = def.id, Density = def.density, Label = label };
            _fuel.Add(def.id, fuel);
            if (label == "LF") _fuelOrder.Insert(0, fuel);
            else if (label == "OX") _fuelOrder.Insert(_fuelOrder.Count > 0 && _fuelOrder[0].Label == "LF" ? 1 : 0, fuel);
            else _fuelOrder.Add(fuel);
        }

        private bool TopologyChanged(Vessel vessel)
        {
            if (vessel.parts.Count != _parts.Count || _parts.Count == 0) return true;
            for (int i = 0; i < _parts.Count; i++)
                if (_parts[i] != vessel.parts[i]) return true;
            return false;
        }

        internal void Update(SSAVesselState state)
        {
            Vessel vessel = state.Vessel;
            if (TopologyChanged(vessel)) Scan(vessel);
            Array.Clear(_indications, 0, _indications.Length);
            Array.Clear(_rockets, 0, _rockets.Length);
            Array.Clear(_activeGroup, 0, _activeGroup.Length);
            foreach (Fuel f in _fuelOrder) f.Amount = f.Capacity = f.Rate = f.Locked = f.Demand = 0;
            foreach (int id in _airIds) _intakes[id] = default(Intake);
            float hottest = 0;
            Part hotPart = null;
            for (int i = 0; i < _parts.Count; i++)
            {
                Part part = _parts[i];
                float heat = (float)Math.Max(part.maxTemp > 0 ? part.temperature / part.maxTemp : 0,
                    part.skinMaxTemp > 0 ? part.skinTemperature / part.skinMaxTemp : 0);
                if (heat > hottest) { hottest = heat; hotPart = part; }
                for (int j = 0; j < part.Resources.Count; j++)
                {
                    PartResource r = part.Resources[j];
                    if (_fuel.TryGetValue(r.info.id, out Fuel f)) { f.Amount += r.amount; f.Capacity += r.maxAmount; if (!r.flowState) f.Locked += r.amount; }
                }
                for (int j = 0; j < part.Modules.Count; j++)
                    if (part.Modules[j] is ModuleResourceIntake intake && intake.intakeEnabled &&
                        intake.resourceDef != null && _intakes.TryGetValue(intake.resourceDef.id, out Intake sample))
                    {
                        sample.Supply += Math.Max(0, intake.airFlow);
                        _intakes[intake.resourceDef.id] = sample;
                    }
            }
            if (hotPart != _hottest)
            {
                _hottest = hotPart;
                _hottestTitle = hotPart != null ? Title(hotPart) : null;
            }

            _ignitionThrust = _ignitionFlow = 0;
            _mass = vessel.GetTotalMass();
            _canEngine = _canMode = false;
            float allLimits = 0, activeLimits = 0;
            int activeCount = 0;
            for (int i = 0; i < _engines.Count; i++)
            {
                Engine track = _engines[i];
                ModuleEngines engine = track.Selected;
                if (engine == null) continue;
                bool active = SSAEngineControl.Lit(engine);
                bool air = AirEngine(engine);
                bool toggle = active ? engine.allowShutdown : engine.allowRestart || !engine.engineShutdown;
                _canMode |= SSAEngineControl.Cycle(track.Multi);
                allLimits += engine.thrustPercentage;
                float command = Command(vessel, engine);
                float temp = (float)(track.Part.maxTemp > 0 ? 100 * track.Part.temperature / track.Part.maxTemp : 0);
                float isp = engine.realIsp;
                if (active && isp <= 0 && engine.atmosphereCurve != null)
                    isp = engine.atmosphereCurve.Evaluate((float)vessel.staticPressurekPa / 101.325f);
                double fuelKgPerSecond = 0;
                if (active)
                {
                    activeLimits += engine.thrustPercentage;
                    activeCount++;
                    if (air) AddDemand(engine, command, false);
                    else
                    {
                        ModuleEngines other = track.Secondary == engine ? track.Primary : track.Secondary;
                        if (AirEngine(other)) AddDemand(other, Command(vessel, other), true);
                    }
                    if (engine.isOperational && !engine.flameout && isp > 0)
                    {
                        double maxT = engine.maxFuelFlow * Math.Max(0, engine.flowMultiplier) * engine.multFlow * engine.thrustPercentage / 100 *
                            isp * engine.g * engine.multIsp;
                        _ignitionThrust += maxT;
                        double designFlow = maxT / (isp * engine.g * engine.multIsp);
                        _ignitionFlow += designFlow;
                        foreach (Propellant prop in engine.propellants)
                            if (_fuel.TryGetValue(prop.id,out Fuel f)) f.Demand += designFlow * engine.mixtureDensityRecip * prop.ratio;
                    }
                    fuelKgPerSecond = CountFuelFlow(engine);
                }

                int index = track.Slot = state.Ovh.EngineSlot(track.Part);
                if (index < 0) continue;
                _canEngine |= index < 3 && toggle;
                SSAEngineIndication[] column = index < 3 ? _indications : _rockets;
                ref SSAEngineIndication dial = ref column[index % 3];
                if (index >= 3) dial.Selected = state.Ovh.RocketSelected(index - 3);
                dial.Name = track.Name;
                dial.Type = track.Type;
                dial.Count++;
                dial.Temp += temp;
                dial.Limit += engine.thrustPercentage;
                dial.HasFlow |= engine.propellants != null && engine.propellants.Count > 0;
                dial.HasIsp |= engine.atmosphereCurve != null;
                string mode = air ? "AIR" : track.Type == "AIR+RKT" ? "CLSD" : RocketMode(engine);
                dial.Mode = dial.Mode == null || dial.Mode == mode ? mode : "MIXED";
                if (!active) continue;
                dial.Active = true;
                dial.Fail |= engine.flameout || !engine.isOperational;
                _activeGroup[index]++;
                dial.Thrust += engine.maxThrust > 0 ? 100 * engine.finalThrust / engine.maxThrust : 0;
                dial.Command += command * 100;
                dial.Flow += (float)fuelKgPerSecond;
                dial.Isp += Mathf.Max(0, isp);
            }
            for (int i = 0; i < 6; i++)
            {
                ref SSAEngineIndication dial = ref (i < 3 ? _indications : _rockets)[i % 3];
                if (dial.Count == 0) continue;
                dial.Temp /= dial.Count;
                dial.Limit /= dial.Count;
                dial.Thrust /= dial.Count;
                dial.Command /= dial.Count;
                dial.Flow /= dial.Count;
                if (_activeGroup[i] > 0) dial.Isp /= _activeGroup[i];
            }
            _limit = activeCount > 0 ? activeLimits / activeCount : _engines.Count > 0 ? allLimits / _engines.Count : float.NaN;
            UpdateFuel();
            UpdateAir();
        }

        private static string RocketMode(ModuleEngines engine) => engine.propellants != null && engine.propellants.Count == 1 && engine.propellants[0].name == "LiquidFuel" ? "LF" : "RKT";

        private static float Command(Vessel vessel, ModuleEngines engine)
        {
            float throttle = engine.independentThrottle ? engine.independentThrottlePercentage / 100 : vessel.ctrlState.mainThrottle;
            return (engine.throttleLocked ? 1 : Mathf.Clamp01(throttle)) * engine.thrustPercentage / 100;
        }

        private void AddDemand(ModuleEngines engine, float throttle, bool closed)
        {
            // Match stock density/Mach flow curves for the unused air mode as well as the engaged one.
            float flow = 1;
            if (engine.atmChangeFlow)
            {
                float density = (float)(engine.part.atmDensity / 1.225);
                flow = engine.useAtmCurve ? engine.atmCurve.Evaluate(density) : density;
            }
            if (engine.useVelCurve) flow *= engine.velCurve.Evaluate((float)engine.part.machNumber);
            if (flow > engine.flowMultCap)
            {
                float extra = flow - engine.flowMultCap;
                flow = engine.flowMultCap + extra / (engine.flowMultCapSharpness + extra / engine.flowMultCap);
            }
            float maximum = Mathf.Max(0, flow) * engine.maxFuelFlow * engine.multFlow;
            foreach (Propellant prop in engine.propellants)
            {
                if (!_intakes.TryGetValue(prop.id, out Intake sample)) continue;
                // The commanded 0% reference is the engine's minimum sustainable air-mode setting.
                float sustained = Mathf.Max(throttle, Mathf.Max(engine.throttleMin, engine.ignitionThreshold));
                double units = maximum * engine.mixtureDensityRecip * prop.ratio * sustained;
                if (closed) sample.Closed += units;
                else sample.Active += units;
                _intakes[prop.id] = sample;
            }
        }

        private double CountFuelFlow(ModuleEngines engine)
        {
            if (engine.fuelFlowGui <= 0 || engine.ratioSum <= 0 || engine.propellants == null) return 0;
            // KSP's PAW flow is total propellant units/s, including intake gases.
            double unitsPerRatio = engine.fuelFlowGui / engine.ratioSum;
            double tonnes = 0;
            foreach (Propellant prop in engine.propellants)
            {
                if (!_fuel.TryGetValue(prop.id, out Fuel fuel)) continue;
                double units = unitsPerRatio * prop.ratio;
                fuel.Rate += units;
                tonnes += units * fuel.Density;
            }
            return tonnes * 1000;
        }

        private void UpdateFuel()
        {
            _total = 0;
            _fuelCount = 0;
            _endurance = double.NaN;
            _lowPropellant = false;
            foreach (Fuel fuel in _fuelOrder)
            {
                if (fuel.Capacity <= 0) continue;
                double tonnes = fuel.Amount * fuel.Density;
                _total += tonnes;
                _fuelIndications[_fuelCount++] = new SSAFuelIndication { Name = fuel.Label, Tonnes = tonnes, Capacity = fuel.Capacity*fuel.Density, Units=fuel.Amount, Rate=fuel.Rate*fuel.Density, Locked=fuel.Locked*fuel.Density, Demand=fuel.Demand*fuel.Density };
                if (fuel.Amount / fuel.Capacity < .10) _lowPropellant = true;
                if (fuel.Rate <= 1e-7) continue;
                double seconds = fuel.Amount / fuel.Rate;
                if (double.IsNaN(_endurance) || seconds < _endurance) _endurance = seconds;
            }
        }

        private void UpdateAir()
        {
            _hasAir = _airIds.Count > 0;
            _airAvailable = _hasAirDemand = false;
            bool closedDemand = false;
            double active = double.PositiveInfinity, potential = double.PositiveInfinity;
            foreach (int id in _airIds)
            {
                Intake air = _intakes[id];
                _airAvailable |= air.Supply > 0;
                if (air.Active > 0)
                {
                    _hasAirDemand = true;
                    active = Math.Min(active, air.Supply / air.Active);
                }
                if (air.Closed > 0) closedDemand = true;
                if (air.Active + air.Closed > 0) potential = Math.Min(potential, air.Supply / (air.Active + air.Closed));
            }
            _closedAvailable = closedDemand && potential >= 1;
            double ratio = _hasAirDemand ? active : potential;
            _air = double.IsInfinity(ratio) ? 0 : (float)Math.Min(ratio * 100, 999);
            double now = Planetarium.GetUniversalTime(), dt = now - _lastAirTime;
            if (_airSample && dt > 0 && dt < 2)
                _airTrend = Mathf.Lerp(_airTrend, (float)((_air - _lastAir) / dt), .28f);
            else _airTrend = 0;
            _airSample = true;
            _lastAir = _air;
            _lastAirTime = now;
        }

        internal void AddCas(SSACas cas)
        {
            cas.Set("intake-low", "INTAKE AIR LOW", SSACasLevel.Caution, IntakeLow);
            cas.Set("air-margin", "AIR MARGIN LOW", SSACasLevel.Advisory, _hasAirDemand && _air >= 100 && _air < 130);
            cas.Set("air-mode", "AIR MODE AVAIL", SSACasLevel.Memo, _closedAvailable);
            cas.Set("propellant", "LOW PROPELLANT", SSACasLevel.Caution, _lowPropellant);
            for (int i = 0; i < _engines.Count; i++)
            {
                Engine track = _engines[i];
                ModuleEngines engine = track.Selected;
                if (!SSAEngineControl.Lit(engine)) continue;
                if (track.Slot < 0) continue;
                uint id = track.Part.flightID;
                int channel = track.ModuleIndex;
                bool hot = track.Part.maxTemp > 0 && track.Part.temperature >= track.Part.maxTemp;
                bool warm = track.Part.maxTemp > 0 && track.Part.temperature >= .85 * track.Part.maxTemp;
                cas.Set(channel * 3, id, FlameoutText[track.Slot], SSACasLevel.Caution, engine.flameout);
                cas.Set(channel * 3 + 1, id, HotText[track.Slot], SSACasLevel.Warning, hot);
                cas.Set(channel * 3 + 2, id, WarmText[track.Slot], SSACasLevel.Caution, warm && !hot);
            }
        }

        internal bool Propellant(int id) => _fuel.ContainsKey(id);
        internal double BurnMass(double dv) => EstimateBurn(dv) * _ignitionFlow;

        internal double EstimateBurn(double deltaV)
        {
            if (_mass <= 0 || _ignitionThrust <= 0 || _ignitionFlow <= 0) return double.NaN;
            double exhaustVelocity = _ignitionThrust / _ignitionFlow;
            return _mass * (1 - Math.Exp(-deltaV / exhaustVelocity)) / _ignitionFlow;
        }

        internal SSAEicasModel Read(SSAVesselState state)
        {
            Vessel v = state.Vessel;
            bool vacuum = !v.mainBody.atmosphere || v.altitude >= v.mainBody.atmosphereDepth;
            return new SSAEicasModel
            {
                ThrustMode = ThrustMode(state),
                Limit = _limit, Twr = (float)state.CurrentTwr, Vacuum = vacuum, Sat = (float)(v.atmosphericTemperature - 273.15),
                CanToggleEngines = _canEngine, CanToggleMode = _canMode,
                Engines = _indications, Rockets = _rockets, RocketArm = state.Ovh.RocketArmed,
                DialRockets = LeverGroups() == 0 && (_rockets[0].Count + _rockets[1].Count + _rockets[2].Count) > 0,
                EngineCount = LeverGroups(), EngineOverflow = 0,
                Fuel = _fuelIndications, FuelCount = _fuelCount, FuelTotal = _total, Endurance = _endurance,
                FuelOffset = _fuelCount <= 6 ? 0 : (int)(Time.realtimeSinceStartup / 6) % ((_fuelCount + 5) / 6) * 6,
                Electric = state.Ovh.EcMax > 0 ? 100 * state.Ovh.EcAmount / state.Ovh.EcMax : double.NaN, ElectricRate = state.Ovh.EcNet,
                ElectricRateCaution = state.Ovh.EcAmount < state.Ovh.EcMax * SSAElectricTrend.AlertBelow && state.Ovh.EcNet < -.05,
                Cas = state.DisplayCas.Messages, CasCount = state.DisplayCas.Count, CasOffset = state.DisplayCas.Offset,
                HasAirSystem = _hasAir, Air = _air, AirTrend = _airTrend, AirAvailable = _airAvailable, AirModeAvailable = _closedAvailable,
                Skin = (float)(100 * state.PeakSkinHeatFrac), InternalHeat = (float)(100 * state.PeakIntHeatFrac), Hottest = _hottestTitle,
                Flaps = state.Ovh.DisplayFlaps, Gear = state.Ovh.DisplayGear
            };
        }

        private int LeverGroups() => (_indications[0].Count > 0 ? 1 : 0) + (_indications[1].Count > 0 ? 1 : 0) + (_indications[2].Count > 0 ? 1 : 0);

        private static string ThrustMode(SSAVesselState state)
        {
            if (state.CurrentTwr < .005) return "IDLE";
            switch (state.DisplayFlight.Phase)
            {
                case SSAFlightPhase.Takeoff: return "TO";
                case SSAFlightPhase.Climb: return "CLB";
                case SSAFlightPhase.Cruise: return "CRZ";
                case SSAFlightPhase.Ascent: return "ASC";
                case SSAFlightPhase.Orbit: return "ORB";
                case SSAFlightPhase.Transfer: return "XFER";
                case SSAFlightPhase.Entry: return "ENT";
                case SSAFlightPhase.Approach: return "APPR";
                default: return "THR";
            }
        }
    }
}
