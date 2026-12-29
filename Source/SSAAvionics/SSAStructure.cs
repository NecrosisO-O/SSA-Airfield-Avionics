using System;
using System.Collections.Generic;
using UnityEngine;
using Role = SSAAvionics.SSAStructureLogic.Role;
using Cause = SSAAvionics.SSAStructureLogic.Cause;

namespace SSAAvionics
{
    public sealed partial class SSAVesselState
    {
        internal bool AirframeBreakup => DisplayCas.AirframeBreakup;
        internal bool StructureWarning => DisplayCas.StructureWarning;
        internal int StructureSerial => DisplayCas.StructureSerial;
    }

    // The bootstrap outlives MAS, so a final cockpit impact can still sound if there
    // will be no next physics tick. Never arm a background vessel or a packed save.
    internal sealed class SSAStructure
    {
        private static SSAStructure _current;
        private readonly SSAVesselState _owner;
        private readonly Part _cockpit;
        private readonly SSAStructureLogic _tree = new SSAStructureLogic();
        private readonly List<PartModule> _wheels = new List<PartModule>();
        private bool _tail, _destructive;
        private float _wheelAt, _lastStep = -1;

        private SSAStructure(SSAVesselState owner, Part cockpit)
        {
            _owner = owner;
            _cockpit = cockpit;
        }

        // KSP's GameEvents read the target object of every handler, so a static method cannot be added: that threw a
        // NullReferenceException at start-up and skipped the rest of the bootstrap (found in the game on 2026-12-27).
        private sealed class Ears
        {
            internal void Dying(Part p) => SSAStructure.Dying(p);
            internal void Impact(EventReport e) => SSAStructure.Impact(e);
            internal void Broken(EventReport e) => SSAStructure.Broken(e);
            internal void Detached(Part p) => SSAStructure.Detached(p);
            internal void Staged(EventReport e) => SSAStructure.Staged(e);
            internal void Undocked(Part p) => SSAStructure.Undocked(p);
            internal void Destroying(Vessel v) => SSAStructure.Destroying(v);
            internal void Unload(Vessel v) => SSAStructure.Unload(v);
        }
        private static readonly Ears _ears = new Ears();

        internal static void Install()
        {
            GameEvents.onPartWillDie.Add(_ears.Dying);
            GameEvents.onCrashSplashdown.Add(_ears.Impact);
            GameEvents.onCrash.Add(_ears.Impact);
            GameEvents.onJointBreak.Add(_ears.Broken);
            GameEvents.onPartDeCoupleComplete.Add(_ears.Detached);
            GameEvents.onStageSeparation.Add(_ears.Staged);
            GameEvents.onPartUndock.Add(_ears.Undocked);
            GameEvents.onVesselWillDestroy.Add(_ears.Destroying);
            GameEvents.onVesselGoOnRails.Add(_ears.Unload);
            GameEvents.onVesselUnloaded.Add(_ears.Unload);
        }

        internal static void Reset() => _current = null;
        private static void Unload(Vessel v) { if (_current?._owner.Vessel == v) Reset(); }
        internal static void Switch(Vessel v) { if (_current?._owner.Vessel != v) Reset(); }

        private static bool Valid(Vessel v) => v != null && v == FlightGlobals.ActiveVessel &&
            HighLogic.LoadedSceneIsFlight && v.loaded && !v.packed;

        private static bool Signal(Part p, Cause cause)
        {
            var monitor = _current;
            if (monitor == null || p == null || !Valid(monitor._owner.Vessel)) return false;
            // Ignore a released payload hitting the ground before the next MAS frame.
            // DecoupleComplete itself deliberately comes from the new vessel.
            if (cause == Cause.Died && p.vessel != monitor._owner.Vessel) return false;
            if (!monitor._tree.Signal(p.GetInstanceID(), cause)) return false;
            if ((cause & (Cause.Broken | Cause.Died)) != 0) monitor._destructive = true;
            return true;
        }

        private static void Dying(Part p)
        {
            if (Signal(p, Cause.Died) && p == _current._cockpit) _current.Tail();
        }
        private static void Impact(EventReport e) => Signal(e?.origin, Cause.Died);
        private static void Broken(EventReport e) => Signal(e?.origin, Cause.Broken);
        private static void Detached(Part p) => Signal(p, Cause.Detached);
        private static void Staged(EventReport e) => Signal(e?.origin, Cause.Command);
        private static void Undocked(Part p) => Signal(p, Cause.Command);
        private static void Destroying(Vessel v)
        {
            var monitor = _current;
            if (monitor == null || v != monitor._owner.Vessel) return;
            if (monitor._destructive && Valid(v) && (monitor._cockpit == null ||
                monitor._cockpit.State == PartStates.DEAD || v.parts.Count == 0)) monitor.Tail();
            Reset();
        }

        private void Tail()
        {
            if (_tail) return;
            _tail = true;
            SSAAural.CrashTail(_owner.Vessel);
        }

        internal static void Step(SSAVesselState state, Part cockpit)
        {
            if (state == null || cockpit == null || !Valid(state.Vessel)) return;
            try
            {
                // Several MAS computers on a docked vessel may call us in the same physics frame.
                if (_current == null || _current._owner != state || _current._cockpit == null ||
                    _current._cockpit.vessel != state.Vessel)
                    _current = new SSAStructure(state, cockpit);
                _current.Tick();
            }
            catch (Exception e)
            {
                // A malformed third-party part should not interrupt flight control.
                Reset();
                if ((Time.frameCount & 255) == 0) Debug.LogWarning("[SSA structure] scan failed: " + e.Message);
            }
        }

        private void Tick()
        {
            float now = Time.fixedTime;
            if (_lastStep == now) return;
            _lastStep = now;
            var v = _owner.Vessel;
            bool scan = _tree.Count != v.parts.Count || _tree.Pending;
            if (!scan && now < _wheelAt) return;
            SSALoss loss = SSALoss.None;
            if (scan)
            {
                _wheels.Clear();
                foreach (Part part in v.parts)
                {
                    if (part == null) continue;
                    if (part.State == PartStates.DEAD)
                    {
                        _tree.SampleDying(part.GetInstanceID());
                        continue;
                    }
                    int parent = part.parent == null ? 0 : part.parent.GetInstanceID();
                    _tree.Sample(part.GetInstanceID(), parent, Classify(part), part.mass);
                }
                loss = _tree.Finish(_cockpit.GetInstanceID(), now);
                _destructive = false;
                if (loss != SSALoss.None)
                    Debug.Log($"[SSA structure] {loss} lost={_tree.LostCount} aboard={_tree.Count} UT={Planetarium.GetUniversalTime():F2}");
            }
            _wheelAt = now + .2f;
            _owner.DisplayCas.RecordDamage(loss, BrokenWheel());
        }

        private Role Classify(Part p)
        {
            Role role = Role.Other;
            string id = p.partInfo?.name ?? "";
            if (id.IndexOf("fuselage", StringComparison.OrdinalIgnoreCase) >= 0) role |= Role.Body;
            foreach (PartModule m in p.Modules)
            {
                if (m == null) continue;
                string name = m.moduleName ?? "";
                if (m is ModuleEngines) role |= Role.Engine;
                if (m is ModuleLiftingSurface || name == "WingProcedural" || name == "FARWingAerodynamicModel" ||
                    name == "FARControllableSurface") role |= Role.Surface;
                if (m is ModuleWheelBase || name == "KSPWheelBase") role |= Role.Gear;
                if (m is ModuleWheels.ModuleWheelDamage || name == "KSPWheelBase") _wheels.Add(m);
                if (m is ModuleDecouplerBase || m is ModuleDockingNode || m is ModuleGrappleNode ||
                    name == "LaunchClamp" || name == "ModuleProceduralFairing" ||
                    name.IndexOf("decoupl", StringComparison.OrdinalIgnoreCase) >= 0)
                    role |= Role.Release;
            }
            return role;
        }

        private bool BrokenWheel()
        {
            foreach (PartModule module in _wheels)
            {
                if (module == null) continue;
                if (module is ModuleWheels.ModuleWheelDamage stock)
                {
                    if (stock.isDamaged) return true;
                }
                else if (Convert.ToString(SSAOverhead.ReadProp(module, "wheelState")) == "BROKEN") return true;
            }
            return false;
        }
    }
}
