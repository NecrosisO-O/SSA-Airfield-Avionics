using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SSAAvionics
{
    /// <summary>Per-vessel LIFE data. Net rates use elapsed game time, independent of render rate and time warp.</summary>
    internal sealed class SSALifeSupportDisplay
    {
        private static readonly string[] Resources = { "Food", "Water", "Oxygen", "ElectricCharge", "CarbonDioxide", "WasteWater", "Waste" };
        private static readonly string[] Settings = { "FoodConsumptionRate", "WaterConsumptionRate", "OxygenConsumptionRate",
            "ElectricityConsumptionRate", "CO2ProductionRate", "WasteWaterProductionRate", "WasteProductionRate", "BaseElectricityConsumptionRate" };
        private readonly string[] _lines = { "", "", "" };
        internal readonly SSAMissionLife Model = new SSAMissionLife();
        private const int Samples = 31;
        private readonly double[,] _amounts = new double[SSAMissionLife.Rows, Samples];
        private readonly double[] _times = new double[Samples];
        private int _next, _count, _partCount;
        private double _lastTime = double.NaN;
        private readonly double[] _rates = new double[Settings.Length];
        private Type _options, _consumption;
        private FieldInfo _enabled;
        private FieldInfo[] _fields;
        private bool _checked;

        internal int Key(int key)
        {
            switch (key)
            {
                case 1: Model.CrewPage = (Model.CrewPage + Model.Pages - 1) % Model.Pages; break;
                case 2: Model.CrewPage = (Model.CrewPage + 1) % Model.Pages; break;
                case 3: Model.Hourly = !Model.Hourly; break;
                case 4: Model.Hours = !Model.Hours; break;
                case 5: if (Model.HasPlan) Model.Plan = !Model.Plan; break;
                case 6: Model.CrewPage = 0; Model.Plan = Model.Hourly = Model.Hours = false; break;
                default: return 0;
            }
            return key;
        }

        // TAC uses save difficulty settings. Its assembly is optional, and an incompatible API only disables PLAN.
        private void ReadSettings()
        {
            Model.Tac = SSAEfbSystem.TacAvailable;
            Model.TacKnown = Model.TacEnabled = Model.HasPlan = false;
            if (!Model.Tac || HighLogic.CurrentGame == null) return;
            var game = HighLogic.CurrentGame.Parameters;
            try
            {
                if (!_checked)
                {
                    _checked = true;
                    _options = AccessTools.TypeByName("Tac.TAC_SettingsParms");
                    _consumption = AccessTools.TypeByName("Tac.TAC_SettingsParms_Sec2");
                    _enabled = _options?.GetField("enabled");
                    if (_consumption != null) _fields = Array.ConvertAll(Settings, name => _consumption.GetField(name));
                }
                if (_options == null || _enabled == null || game == null) return;
                var options = game.CustomParams(_options);
                if (options == null) return;
                Model.TacEnabled = (bool)_enabled.GetValue(options);
                Model.TacKnown = true;
                if (!Model.TacEnabled || _fields == null) return;
                var ratesObject = game.CustomParams(_consumption);
                if (ratesObject == null) return;
                for (int i = 0; i < Settings.Length; i++)
                {
                    if (_fields[i] == null) return;
                    _rates[i] = Convert.ToDouble(_fields[i].GetValue(ratesObject));
                }
                Model.HasPlan = true;
            }
            catch (Exception ex)
            {
                _options = null;
                Model.HasPlan = false;
                UnityEngine.Debug.LogWarning("[SSAAvionics] LIFE nominal rates unavailable: " + ex.Message);
            }
        }

        private static bool Has(List<ResourceRatio> recipe, string name)
        {
            if (recipe != null)
                for (int i = 0; i < recipe.Count; i++)
                    if (recipe[i].ResourceName == name && recipe[i].Ratio > 0) return true;
            return false;
        }

        private int CrewAndConverters(Vessel vessel)
        {
            var m = Model;
            int occupied = 0;
            m.Seats = vessel.GetCrewCapacity();
            m.Crew.Clear();
            m.Scrub = m.ScrubOn = m.Reclaim = m.ReclaimOn = m.Oxygen = m.OxygenOn = 0;
            foreach (Part p in vessel.parts)
            {
                if (p.protoModuleCrew != null && p.protoModuleCrew.Count > 0)
                {
                    occupied++;
                    foreach (var kerbal in p.protoModuleCrew) m.Crew.Add(kerbal.displayName);
                }
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    if (!(p.Modules[i] is BaseConverter conv)) continue;
                    bool on = conv.isEnabled && conv.IsActivated;
                    if (Has(conv.inputList, "CarbonDioxide")) { ++m.Scrub; if (on) ++m.ScrubOn; }
                    if (Has(conv.inputList, "WasteWater") && Has(conv.outputList, "Water")) { ++m.Reclaim; if (on) ++m.ReclaimOn; }
                    if (Has(conv.outputList, "Oxygen")) { ++m.Oxygen; if (on) ++m.OxygenOn; }
                }
            }
            m.CrewPage %= m.Pages;
            return occupied;
        }

        internal void Sample(Vessel vessel)
        {
            double now = Planetarium.GetUniversalTime();
            if (now >= _lastTime && now - _lastTime < 1) return;
            if (vessel == null || PartResourceLibrary.Instance == null) return;
            var m = Model;
            int previousCrew = m.Crew.Count;
            int occupied = CrewAndConverters(vessel);
            ReadSettings();
            m.Plan &= m.HasPlan;
            m.DaySeconds = GameSettings.KERBIN_TIME ? 21600 : 86400;
            bool reset = now < _lastTime || previousCrew != m.Crew.Count || _partCount != vessel.parts.Count;
            for (int i = 0; i < Resources.Length; ++i)
            {
                var def = PartResourceLibrary.Instance.GetDefinition(Resources[i]);
                double amount = 0, capacity = 0;
                if (def != null) vessel.GetConnectedResourceTotals(def.id, out amount, out capacity);
                reset |= Math.Abs(capacity - m.Stores[i].Capacity) > 1e-5;
                m.Stores[i].Amount = amount;
                m.Stores[i].Capacity = capacity;
                m.Stores[i].Nominal = !m.HasPlan ? double.NaN :
                    (i < 4 ? -1 : 1) * _rates[i] * m.Crew.Count - (i == 3 ? _rates[7] * occupied : 0);
            }

            // Do not treat a capacity change, staging, crew transfer or an earlier save as consumption.
            if (reset) _count = _next = 0;
            int first = (_next + Samples - _count) % Samples;
            double dt = now - _times[first];
            for (int i = 0; i < Resources.Length; ++i)
            {
                ref SSAMissionResource r = ref m.Stores[i];
                r.Net = _count > 0 && dt >= 3 ? (r.Amount - _amounts[i, first]) / dt : double.NaN;
                _amounts[i, _next] = r.Amount;
                if (i < 3)
                {
                    string label = i == 2 ? "O2" : SSAMissionLife.Labels[i];
                    _lines[i] = r.Capacity <= 0 ? "" : r.Net < -1e-12
                        ? $"{label,-6} {r.Amount / (-r.Net * m.DaySeconds):0.0} D" : $"{label,-6} --- D";
                }
            }
            _times[_next] = _lastTime = now;
            _next = (_next + 1) % Samples;
            _count = Math.Min(_count + 1, Samples - 1);
            _partCount = vessel.parts.Count;
        }

        internal string Line(int index) => index >= 0 && index < _lines.Length ? _lines[index] : "";
    }
}

