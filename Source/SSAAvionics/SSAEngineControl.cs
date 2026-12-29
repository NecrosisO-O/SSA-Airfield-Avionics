using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SSAAvionics
{
    // A stock MultiModeEngine owns two ModuleEnginesFX objects. The inactive
    // object still accepts Activate() and can retain flameout after a switch.
    internal static class SSAEngineControl
    {
        internal static bool AirPropellant(string name) =>
            name == "IntakeAir" || name == "IntakeAtm" || name == "wbiAtmosphere";

        internal static bool Air(ModuleEngines e)
        {
            if (e == null || e.propellants == null) return false;
            foreach (var p in e.propellants)
                if (AirPropellant(p.name)) return true;
            return false;
        }

        internal static bool Cycle(MultiModeEngine mm) =>
            mm != null && mm.PrimaryEngine != null && mm.SecondaryEngine != null &&
            mm.PrimaryEngine.propellants != null && mm.PrimaryEngine.propellants.Count != 0 &&
            mm.SecondaryEngine.propellants != null && mm.SecondaryEngine.propellants.Count != 0 &&
            Air(mm.PrimaryEngine) != Air(mm.SecondaryEngine);

        internal static ModuleEngines Selected(MultiModeEngine mm) =>
            mm.runningPrimary ? mm.PrimaryEngine : mm.SecondaryEngine;

        internal static bool Enabled(ModuleEngines e) =>
            e != null && !e.nonThrustMotor && e.isEnabled && !e.manuallyOverridden;

        internal static bool Lit(ModuleEngines e) => Enabled(e) && e.EngineIgnited && !e.engineShutdown;

        internal static void Start(ModuleEngines e)
        {
            if (!Enabled(e) || Lit(e) || (e.engineShutdown && !e.allowRestart)) return;
            // Also guard against an incompletely bound pair on the first physics tick.
            for (int j = 0; j < e.part.Modules.Count; j++)
            {
                if (!(e.part.Modules[j] is MultiModeEngine mm)) continue;
                if (mm.PrimaryEngine == null || mm.SecondaryEngine == null)
                {
                    if (e.engineID == mm.primaryEngineID || e.engineID == mm.secondaryEngineID) return;
                }
                else if ((e == mm.PrimaryEngine || e == mm.SecondaryEngine) && e != Selected(mm)) return;
            }
            e.Activate();
        }

        internal static void Stop(ModuleEngines e)
        {
            if (e != null && e.EngineIgnited && e.allowShutdown) e.Shutdown();
        }

        internal static void Select(MultiModeEngine mm, int pos)
        {
            if (!Cycle(mm)) return;
            if (pos == 3)
            {
                if (mm.autoSwitchAvailable && !mm.autoSwitch) mm.EnableAutoSwitch();
                return;
            }
            if (mm.autoSwitch) mm.DisableAutoSwitch();
            if (pos == 0) return;
            bool primary = Air(mm.PrimaryEngine) == (pos == 1);
            if (primary == mm.runningPrimary) return;
            // Native switch transfers ignition and carryOverThrottle, and fires the KSP event.
            if (primary) mm.SetPrimary(true);
            else mm.SetSecondary(true);
        }
    }

    public sealed partial class SSAOverhead
    {
        private static readonly string[] ModeKnobs = { "Knob_Eng1Mode", "Knob_Eng2Mode", "Knob_Eng3Mode" };
        private sealed class Cycle
        {
            internal MultiModeEngine Mode;
            internal int Group, Last;
            internal bool AirPrimary;
            internal bool Air => Mode.runningPrimary == AirPrimary;
            internal int State
            {
                get
                {
                    var e = SSAEngineControl.Selected(Mode);
                    return (Air ? 1 : 2) | (Mode.autoSwitch ? 4 : 0) |
                        (SSAEngineControl.Lit(e) ? e.flameout ? 16 : 8 : 0);
                }
            }
        }

        private readonly List<Cycle> _cycles = new List<Cycle>();
        private readonly HashSet<MultiModeEngine> _rollout = new HashSet<MultiModeEngine>();
        private int _retryPairs;
        internal bool CanSwitchCycle => _cycles.Count != 0;

        // FlightDriver fires OnVesselRollout only for a new ship, before its
        // initial save. A quickload on the runway can also be PRELAUNCH.
        internal static void Rollout(ShipConstruct ship)
        {
            if (ship == null || ship.parts == null) return;
            foreach (var p in ship.parts)
            {
                if (!SSAAvionicsBootstrap.UsesSuperGlass(p) || p.vessel == null) continue;
                var ovh = SSAAvionicsBootstrap.GetOrCreateVesselState(p.vessel).Ovh;
                foreach (var part in ship.parts)
                    if (part != null && part.vessel == p.vessel)
                        foreach (PartModule module in part.Modules)
                            if (module is MultiModeEngine mm) ovh._rollout.Add(mm);
                ovh.Load();
                ovh.Rescan();
                return;
            }
        }

        private void ScanCycles()
        {
            bool pending = false;
            _cycles.Clear();
            foreach (var p in V.parts)
            {
                int g = EngineSlot(p);
                if (g < 0 || g > 2) continue;
                foreach (PartModule module in p.Modules)
                {
                    if (!(module is MultiModeEngine mm) || IsWetDry(mm)) continue;
                    if (mm.PrimaryEngine == null || mm.SecondaryEngine == null)
                    {
                        pending = true;
                        continue;
                    }
                    if (!SSAEngineControl.Cycle(mm)) continue;
                    var c = new Cycle { Mode = mm, Group = g, AirPrimary = SSAEngineControl.Air(mm.PrimaryEngine) };
                    c.Last = c.State;
                    _cycles.Add(c);
                }
            }
            if (!pending) _retryPairs = 0;
            if (_rollout.Count != 0)
            {
                bool changed = false;
                foreach (var c in _cycles)
                {
                    if (!_rollout.Remove(c.Mode)) continue;
                    _knobs.Remove(ModeKnobs[c.Group]);
                    SSAEngineControl.Select(c.Mode, 1);
                    changed = true;
                }
                if (changed)
                {
                    Save();
                    ObserveCycles("ROLLOUT");
                }
                if (_retryPairs == 0) _rollout.Clear();
            }
        }

        private void EnsureEngines()
        {
            Load();
            if (V.parts.Count != _scanParts || (V.rootPart != null && V.rootPart.flightID != _scanRoot)) Rescan();
            else if (_retryPairs > 0 && --_retryPairs % 10 == 0) ScanCycles();
        }

        internal void SampleEngines()
        {
            EnsureEngines();
            ObserveCycles();
        }

        private int ModeIndex(int group, int stored)
        {
            foreach (var c in _cycles)
            {
                if (c.Group != group || c.Mode == null) continue;
                if (stored == 0 && !c.Mode.autoSwitch && !SSAEngineControl.Lit(SSAEngineControl.Selected(c.Mode))) return 0;
                return c.Mode.autoSwitch ? 3 : c.Air ? 1 : 2;
            }
            return stored;
        }

        private void ApplyEngineMode(int g, int pos)
        {
            EnsureEngines();
            if (pos == 0) SetGroupPower(g, false);
            foreach (var c in _cycles)
                if (c.Group == g) SSAEngineControl.Select(c.Mode, pos);
            ObserveCycles("SELECTOR");
        }

        internal void ToggleCycles(string source)
        {
            EnsureEngines();
            foreach (var c in _cycles)
            {
                _knobs.Remove(ModeKnobs[c.Group]);
                SSAEngineControl.Select(c.Mode, c.Air ? 2 : 1);
            }
            Save();
            ObserveCycles(source);
        }

        private void SetGroupPower(int g, bool on)
        {
            if (on && (F(Lk(g)) || KnobIndex(ModeKnobs[g]) == 0)) return;
            foreach (var e in _engGroup[g])
                if (on) SSAEngineControl.Start(e);
                else SSAEngineControl.Stop(e);
        }

        public void ToggleEngineGroup(int g)
        {
            if (g < 0 || g > 2 || V == null) return;
            EnsureEngines();
            SetGroupPower(g, !EngineGroupIgnited(g));
            ObserveCycles("LEVER");
        }

        internal void ToggleLeverEngines()
        {
            EnsureEngines();
            bool on = !EngineGroupIgnited(0) && !EngineGroupIgnited(1) && !EngineGroupIgnited(2);
            for (int g = 0; g < 3; g++) SetGroupPower(g, on);
            ObserveCycles("EICAS_ENG");
        }

        private void StartSelected(int sel)
        {
            for (int g = 0; g < 3; g++)
                if (sel == g + 1 || sel == 4) SetGroupPower(g, true);
            ObserveCycles("START");
        }

        internal const string EngineHeader = ",engine_cycles,engine_event_id,engine_event_ut,engine_event";
        internal int EngineSequence { get; private set; }
        private string _engineEvent = "";
        private double _engineTime = double.NaN;

        private static string DescribeCycle(int state) =>
            ((state & 1) != 0 ? "AIR" : "CLSD") + ((state & 4) != 0 ? ":AUTO:" : ":MAN:") +
            ((state & 16) != 0 ? "FLAME" : (state & 8) != 0 ? "ON" : "OFF");

        private void ObserveCycles(string source = null)
        {
            StringBuilder changes = null;
            foreach (var c in _cycles)
            {
                if (c.Mode == null || c.Mode.part == null) continue;
                int current = c.State;
                if (current == c.Last) continue;
                if (source == null && _knobs.TryGetValue(ModeKnobs[c.Group], out double stored) && stored == 0)
                {
                    _knobs.Remove(ModeKnobs[c.Group]);
                    Save();
                }
                if (changes == null) changes = new StringBuilder();
                else changes.Append('|');
                string cause = source ?? (((current ^ c.Last) & 3) != 0 && (current & c.Last & 4) != 0 ? "AUTO" : "NATIVE");
                changes.Append(c.Mode.part.flightID).Append(':').Append(cause).Append(':')
                    .Append(DescribeCycle(c.Last)).Append('>').Append(DescribeCycle(current));
                c.Last = current;
            }
            if (changes == null) return;
            _engineTime = Planetarium.GetUniversalTime();
            _engineEvent = changes.ToString();
            EngineSequence++;
        }

        internal string EngineRecord()
        {
            var b = new StringBuilder(",");
            foreach (var c in _cycles)
            {
                if (c.Mode == null || c.Mode.part == null) continue;
                if (b.Length > 1) b.Append('|');
                b.Append(c.Mode.part.flightID).Append(':').Append(DescribeCycle(c.State));
            }
            return b.AppendFormat(CultureInfo.InvariantCulture, ",{0},{1:F3},{2}", EngineSequence, _engineTime, _engineEvent).ToString();
        }
    }
}
