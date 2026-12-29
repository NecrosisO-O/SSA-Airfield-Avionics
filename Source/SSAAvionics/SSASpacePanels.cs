using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Spaceplane panels (2026-12-08): ORBITAL DAP (pedestal), PROPELLANT / RCS and ASCENT / SEPARATION (captain's
    /// left console). Same backend as the P5 overhead (ssa.OvhPress / OvhOn / Ann ...), so duplicated controls share
    /// their state with the overhead. Every control is detected at runtime; absent hardware leaves it dark and inert.
    /// </summary>
    public sealed partial class SSAOverhead
    {
        // ---------------- DAP ----------------
        // Shuttle axes: X = longitudinal (KSP s.Z, H/N), Y = lateral (s.X, J/L), Z = vertical (s.Y, I/K).
        private static readonly string[] TransAxes = { "X", "Y", "Z" };
        private static readonly string[] RotAxes = { "R", "P", "Y" };
        private const double TransPulseSec = 0.25, RotPulseSec = 0.12, LowZScale = 0.25;
        private readonly double[] _transPulseUntil = new double[3], _rotPulseUntil = new double[3];
        private readonly bool[] _transHeld = new bool[3], _rotHeld = new bool[3];
        private readonly float[] _transPulseSign = new float[3], _rotPulseSign = new float[3];
        private bool _dapHooked;
        private Vessel _dapVessel;

        // LVLH attitude hold: vessel attitude relative to the local-vertical / local-horizontal frame
        private bool _lvlhActive;
        private Quaternion _lvlhRel = Quaternion.identity;
        private double _lvlhInputUntil;
        private bool _lvlhNeedCapture;

        // ---------------- RCS tank isolation ----------------
        private readonly List<PartResource> _rcsTankFwd = new List<PartResource>(), _rcsTankAft = new List<PartResource>();

        // ---------------- SRB / ET separation ----------------
        private sealed class SepUnit
        {
            public PartModule Decoupler;            // ModuleDecouplerBase
            public List<Part> Parts = new List<Part>();
            public List<ModuleEngines> Solids = new List<ModuleEngines>();
            public double TankMax;                  // liquid propellant capacity (t)
            public double TankAmt;
        }
        private readonly List<SepUnit> _srbUnits = new List<SepUnit>();
        private SepUnit _etUnit;
        private bool _mainEnginesRunSeen;
        private double _mecoSince = -1;
        private const double EtSepDelay = 5.0;

        // ======================================================================================
        //  Scan (called from Rescan when the vessel changes)
        // ======================================================================================
        private void ScanSpace()
        {
            _rcsTankFwd.Clear(); _rcsTankAft.Clear();

            // RCS propellants actually used by this vessel's thrusters (MonoPropellant on stock / most mods)
            var rcsProps = new HashSet<string>();
            foreach (Part p in V.parts)
                foreach (var r in p.FindModulesImplementing<ModuleRCS>())
                    foreach (var pp in r.propellants) rcsProps.Add(pp.name);
            foreach (Part p in V.parts)
            {
                float y = Local(p.transform.position).y;
                foreach (PartResource pr in p.Resources)
                    if (pr.maxAmount > 1e-6 && rcsProps.Contains(pr.resourceName))
                        (y >= 0f ? _rcsTankFwd : _rcsTankAft).Add(pr);
            }
            ScanSeparation();
        }

        private string _lastSepScan;

        /// <summary>SRB / ET classification. Also re-run every few seconds: tank contents can be switched in flight
        /// (B9 / Configurable Containers) without changing the part count.</summary>
        private void ScanSeparation()
        {
            _srbUnits.Clear(); _etUnit = null;
            Part cockpit = S.FcPart != null ? S.FcPart : V.rootPart;
            // "Below the belly" is measured from the cockpit (fuselage axis), not the CoM: a full ET outweighs the orbiter.
            float cockpitZ = cockpit != null ? Local(cockpit.transform.position).z : 0f;
            float cockpitX = cockpit != null ? Local(cockpit.transform.position).x : 0f;
            double vesselLiquidMax = 0;
            foreach (Part p in V.parts)
                foreach (PartResource pr in p.Resources)
                    if (IsLiquidPropellant(pr.resourceName)) vesselLiquidMax += pr.maxAmount * pr.info.density;

            var etCandidates = new List<SepUnit>();
            foreach (Part p in V.parts)
                foreach (var dm in p.FindModulesImplementing<ModuleDecouplerBase>())
                {
                    if (dm.isDecoupled || dm.isOmniDecoupler) continue;
                    var unit = SeparatedSide(dm, cockpit);
                    if (unit == null || unit.Parts.Count == 0) continue;
                    bool command = false, liquidEngine = false, solid = false;
                    double zSum = 0, xSum = 0, mSum = 0;
                    foreach (Part q in unit.Parts)
                    {
                        if (q.FindModuleImplementing<ModuleCommand>() != null) command = true;
                        foreach (var e in q.FindModulesImplementing<ModuleEngines>())
                        {
                            bool isSolid = e.propellants.Exists(pp => pp.name == "SolidFuel");
                            if (isSolid) { solid = true; unit.Solids.Add(e); }
                            else liquidEngine = true;
                        }
                        foreach (PartResource pr in q.Resources)
                            if (IsLiquidPropellant(pr.resourceName)) unit.TankMax += pr.maxAmount * pr.info.density;
                        float m = Mathf.Max(0.01f, q.mass);
                        Vector3 lq = Local(q.transform.position);
                        zSum += (lq.z - cockpitZ) * m; xSum += (lq.x - cockpitX) * m; mSum += m;
                    }
                    if (command || liquidEngine) continue;
                    // Booster: solid motor(s), (almost) no liquid propellant of its own, and hanging OUTSIDE the fuselage
                    // (>= 2 m off the cockpit's longitudinal axis) - a payload kick motor in the cargo bay is not an SRB.
                    double radial = Math.Sqrt((xSum / mSum) * (xSum / mSum) + (zSum / mSum) * (zSum / mSum));
                    if (solid && unit.TankMax <= 0.05 * Math.Max(1.0, vesselLiquidMax) && radial >= 2.0) _srbUnits.Add(unit);
                    // External tank: big liquid tank without engines of its own (SRBs may still hang on it), well below
                    // the belly (vessel frame z = up), which keeps payload tanks in the cargo bay out.
                    else if (vesselLiquidMax > 0 && unit.TankMax >= 0.30 * vesselLiquidMax && zSum / mSum < -1.5)
                        etCandidates.Add(unit);
                }
            // Keep the smallest units (the individual boosters): drop any unit that also contains another booster
            // unit's decoupler, so SRB SEP never fires a bigger stage that merely carries boosters.
            _srbUnits.Sort((a, b) => a.Parts.Count.CompareTo(b.Parts.Count));
            for (int i = _srbUnits.Count - 1; i >= 0; i--)
                for (int j = 0; j < _srbUnits.Count; j++)
                    if (j != i && _srbUnits[i].Parts.Count >= _srbUnits[j].Parts.Count && _srbUnits[i].Parts.Contains(_srbUnits[j].Decoupler.part))
                    { _srbUnits.RemoveAt(i); break; }
            // ET: exactly one clear candidate (the biggest); ambiguous layouts leave ET SEP dark.
            etCandidates.Sort((a, b) => b.TankMax.CompareTo(a.TankMax));
            if (etCandidates.Count == 1 || (etCandidates.Count > 1 && etCandidates[1].TankMax < etCandidates[0].TankMax * 0.5))
                _etUnit = etCandidates[0];
            string scan = $"RCS tanks fwd {_rcsTankFwd.Count} aft {_rcsTankAft.Count}, SRB units {_srbUnits.Count}, ET {(_etUnit != null ? _etUnit.Parts.Count + " parts" : "none")}";
            if (scan != _lastSepScan) Debug.Log("[SSAAvionics] Space scan: " + scan);
            _lastSepScan = scan;
        }

        private static bool IsLiquidPropellant(string r) =>
            r == "LiquidFuel" || r == "Oxidizer" || r == "LqdHydrogen" || r == "LqdOxygen" || r == "LqdMethane" || r == "Kerosene";

        /// <summary>The parts a decoupler would throw away (the side that does not contain the cockpit).</summary>
        private static SepUnit SeparatedSide(ModuleDecouplerBase dm, Part cockpit)
        {
            Part d = dm.part;
            AttachNode node = dm.ExplosiveNode;
            Part other = node != null ? node.attachedPart : null;
            if (other == null && dm is ModuleAnchoredDecoupler) other = d.parent;
            if (other == null) return null;
            // decouple() splits the link between the lower part and its parent
            Part lower = other == d.parent ? d : other;
            var sub = new HashSet<Part>();
            Collect(lower, sub);
            var unit = new SepUnit { Decoupler = dm };
            if (sub.Contains(cockpit))
            {
                foreach (Part q in d.vessel.parts) if (!sub.Contains(q)) unit.Parts.Add(q);
            }
            else unit.Parts.AddRange(sub);
            return unit;
        }

        private static void Collect(Part p, HashSet<Part> into)
        {
            into.Add(p);
            foreach (Part c in p.children) Collect(c, into);
        }

        // ======================================================================================
        //  Physics-rate step: LVLH hold, AUTO separation, fly-by-wire hook
        // ======================================================================================
        private int _sepScanTick;

        private void StepSpace(double dt)
        {
            if (++_sepScanTick >= 250) { _sepScanTick = 0; ScanSeparation(); }
            SyncDapHook();
            StepLvlh();
            StepAutoSeparation();
        }

        private void SyncDapHook()
        {
            bool want = F("DapPulseX") || F("DapPulseY") || F("DapPulseZ") || F("DapPulseR") || F("DapPulseP") || F("DapPulseY2") || F("DapLowZ");
            if (_dapHooked && (_dapVessel != V || !want))
            {
                if (_dapVessel != null) _dapVessel.OnFlyByWire -= DapFbw;
                _dapHooked = false;
                _dapVessel = null;
            }
            if (want && !_dapHooked && V != null)
            {
                V.OnFlyByWire += DapFbw;
                _dapHooked = true;
                _dapVessel = V;
            }
        }

        /// <summary>
        /// Only the pilot's own input is reshaped (read from FlightInputHandler.state): autopilot commands on an axis
        /// the pilot is not touching pass through untouched.
        /// </summary>
        private void DapFbw(FlightCtrlState s)
        {
            var user = FlightInputHandler.state;
            if (user == null) return;
            double now = Planetarium.GetUniversalTime();
            float[] uT = { user.Z, user.X, user.Y };
            for (int i = 0; i < 3; i++)
            {
                bool held = Mathf.Abs(uT[i]) > 0.1f;
                float v = i == 0 ? s.Z : i == 1 ? s.X : s.Y;
                if (F("DapPulse" + TransAxes[i]))
                {
                    if (held && !_transHeld[i]) { _transPulseUntil[i] = now + TransPulseSec; _transPulseSign[i] = Mathf.Sign(uT[i]); }
                    if (held || now < _transPulseUntil[i]) v = now < _transPulseUntil[i] ? _transPulseSign[i] : 0f;
                }
                if (i == 2 && F("DapLowZ") && (held || now < _transPulseUntil[i])) v *= (float)LowZScale;
                _transHeld[i] = held;
                if (i == 0) s.Z = v; else if (i == 1) s.X = v; else s.Y = v;
            }
            float[] uR = { user.roll, user.pitch, user.yaw };
            string[] keys = { "DapPulseR", "DapPulseP", "DapPulseY2" };
            for (int i = 0; i < 3; i++)
            {
                if (!F(keys[i])) { _rotHeld[i] = Mathf.Abs(uR[i]) > 0.1f; continue; }
                bool held = Mathf.Abs(uR[i]) > 0.1f;
                if (held && !_rotHeld[i]) { _rotPulseUntil[i] = now + RotPulseSec; _rotPulseSign[i] = Mathf.Sign(uR[i]); }
                _rotHeld[i] = held;
                if (!held && now >= _rotPulseUntil[i]) continue;
                float v = now < _rotPulseUntil[i] ? _rotPulseSign[i] : 0f;
                if (i == 0) s.roll = v; else if (i == 1) s.pitch = v; else s.yaw = v;
            }
        }

        private Quaternion LvlhFrame()
        {
            Vector3 up = ((Vector3)(V.CoMD - V.mainBody.position)).normalized;
            Vector3 vel = (Vector3)V.obt_velocity;
            Vector3 fwd = Vector3.ProjectOnPlane(vel, up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(V.mainBody.transform.up, up);
            return Quaternion.LookRotation(fwd.normalized, up);
        }

        private void StepLvlh()
        {
            if (!_lvlhActive) return;
            if (V.Autopilot == null || !V.ActionGroups[KSPActionGroup.SAS] || V.Autopilot.Mode != VesselAutopilot.AutopilotMode.StabilityAssist)
            {
                _lvlhActive = false;
                return;
            }
            var user = FlightInputHandler.state;
            double now = Planetarium.GetUniversalTime();
            if (user != null && (Mathf.Abs(user.pitch) > 0.05f || Mathf.Abs(user.yaw) > 0.05f || Mathf.Abs(user.roll) > 0.05f))
            {
                // Pilot is flying: SAS re-locks on its own; capture the new LVLH-relative attitude once input stops.
                _lvlhInputUntil = now + 0.6;
                _lvlhNeedCapture = true;
                return;
            }
            if (now < _lvlhInputUntil) return;
            Quaternion frame = LvlhFrame();
            if (_lvlhNeedCapture)
            {
                _lvlhRel = Quaternion.Inverse(frame) * V.ReferenceTransform.rotation;
                _lvlhNeedCapture = false;
            }
            V.Autopilot.SAS.LockRotation(frame * _lvlhRel);
        }

        private void EngageLvlh()
        {
            if (V.Autopilot == null || V.mainBody == null) return;
            if (!V.ActionGroups[KSPActionGroup.SAS]) V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            if (!V.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.StabilityAssist)) return;
            V.Autopilot.SetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
            _lvlhRel = Quaternion.Inverse(LvlhFrame()) * V.ReferenceTransform.rotation;
            _lvlhNeedCapture = false;
            _lvlhActive = true;
        }

        // ---------------- separation ----------------
        private bool InFlight => V.situation != Vessel.Situations.PRELAUNCH && !V.LandedOrSplashed;

        /// <summary>
        /// A booster unit is burned out when every motor in it has been lit and is now flamed out or empty. Thrust is NOT
        /// used (right after ignition finalThrust still reads 0 - that would separate the boosters at lift-off), and an
        /// unlit booster never counts (boosters of a later stage stay attached).
        /// </summary>
        private static bool UnitBurnedOut(SepUnit u)
        {
            if (u.Solids.Count == 0) return false;
            foreach (var e in u.Solids)
            {
                if (e == null) continue;
                PartResource sf = e.part.Resources.Get("SolidFuel");
                bool empty = sf == null || sf.maxAmount <= 0 || sf.amount / sf.maxAmount < 0.005;
                if (!(e.EngineIgnited || e.flameout) || !(empty || e.flameout)) return false;
            }
            return true;
        }

        private bool SrbBurnedOut() => _srbUnits.Exists(UnitBurnedOut);

        private bool EtReady()
        {
            if (_etUnit == null || _srbUnits.Count > 0) return false;
            double amt = 0;
            foreach (Part q in _etUnit.Parts)
                foreach (PartResource pr in q.Resources)
                    if (IsLiquidPropellant(pr.resourceName)) amt += pr.amount * pr.info.density;
            _etUnit.TankAmt = amt;
            bool depleted = _etUnit.TankMax > 0 && amt / _etUnit.TankMax < 0.005;
            bool running = false;
            foreach (Part p in V.parts)
            {
                if (_etUnit.Parts.Contains(p)) continue;
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                    // MECO = engines shut down (cut-off levers) or flamed out; a throttle chop alone never drops the ET
                    if (SSAEngineControl.Lit(e) && !e.flameout && !e.propellants.Exists(pp => pp.name == "SolidFuel")) running = true;
            }
            if (running) _mainEnginesRunSeen = true;
            bool meco = _mainEnginesRunSeen && !running;
            double now = Planetarium.GetUniversalTime();
            if (depleted || meco) { if (_mecoSince < 0) _mecoSince = now; }
            else _mecoSince = -1;
            return _mecoSince >= 0 && now - _mecoSince >= EtSepDelay;
        }

        /// <summary>MAN SEP: all boosters. AUTO: only the burned-out units (later booster pairs stay on).</summary>
        private void FireSrbSep(bool burnedOutOnly = false)
        {
            foreach (var u in _srbUnits)
                if ((!burnedOutOnly || UnitBurnedOut(u)) && u.Decoupler is ModuleDecouplerBase dm && !dm.isDecoupled) dm.Decouple();
            _srbUnits.RemoveAll(u => !burnedOutOnly || UnitBurnedOut(u));
        }

        private void FireEtSep()
        {
            if (_etUnit?.Decoupler is ModuleDecouplerBase dm && !dm.isDecoupled) dm.Decouple();
            _etUnit = null;
            _mecoSince = -1;
        }

        private void StepAutoSeparation()
        {
            if (!InFlight) return;
            if (!F("SrbMan") && _srbUnits.Count > 0 && SrbBurnedOut())
            {
                Debug.Log("[SSAAvionics] AUTO SRB SEP");
                FireSrbSep(true);
            }
            if (!F("EtMan") && _etUnit != null && EtReady())
            {
                Debug.Log("[SSAAvionics] AUTO ET SEP");
                FireEtSep();
            }
        }

        // ======================================================================================
        //  5 Hz refresh: availability / lights for every space-panel control
        // ======================================================================================
        private void RefreshSpace(Part[] parts)
        {
            bool rcsAny = false, rotRcs = false, wheels = false, wheelsOn = false;
            foreach (Part p in parts)
            {
                foreach (var r in p.FindModulesImplementing<ModuleRCS>())
                {
                    rcsAny = true;
                    if (r.rcsEnabled && (r.enablePitch || r.enableYaw || r.enableRoll)) rotRcs = true;
                }
                foreach (var w in p.FindModulesImplementing<ModuleReactionWheel>())
                {
                    wheels = true;
                    if (w.wheelState == ModuleReactionWheel.WheelState.Active) wheelsOn = true;
                }
            }
            bool prec = FlightInputHandler.fetch != null && FlightInputHandler.fetch.precisionMode;
            Set("Dap_A", true, !prec);
            Set("Dap_B", true, prec);

            var ap = V.Autopilot;
            bool sas = V.ActionGroups[KSPActionGroup.SAS];
            var mode = ap != null ? ap.Mode : VesselAutopilot.AutopilotMode.StabilityAssist;
            bool hasNode = V.patchedConicSolver != null && V.patchedConicSolver.maneuverNodes.Count > 0;
            bool sasCap = ap != null && ap.CanSetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
            Set("Dap_Free", true, !sas);
            Set("Dap_Inrtl", sasCap, sas && mode == VesselAutopilot.AutopilotMode.StabilityAssist && !_lvlhActive);
            Set("Dap_Lvlh", sasCap && V.mainBody != null, sas && _lvlhActive);
            Set("Dap_Auto", ap != null && (hasNode || mode == VesselAutopilot.AutopilotMode.Maneuver), sas && mode == VesselAutopilot.AutopilotMode.Maneuver);

            for (int i = 0; i < 3; i++)
            {
                bool pulse = F("DapPulse" + TransAxes[i]);
                Set("Dap_Norm" + TransAxes[i], rcsAny, !pulse);
                Set("Dap_Pulse" + TransAxes[i], rcsAny, pulse);
                string rk = i == 0 ? "DapPulseR" : i == 1 ? "DapPulseP" : "DapPulseY2";
                bool rpulse = F(rk);
                Set("Dap_Disc" + RotAxes[i], rcsAny || wheels, !rpulse);
                Set(i == 2 ? "Dap_PulseY2" : "Dap_Pulse" + RotAxes[i], rcsAny || wheels, rpulse);
            }
            Set("Dap_LowZ", rcsAny, F("DapLowZ"));
            Set("Dap_HighZ", rcsAny, !F("DapLowZ"));
            bool vern = F("Vern");
            Set("Dap_Pri", rcsAny, rotRcs && !vern);
            Set("Dap_Alt", wheels, !rotRcs && wheelsOn);
            Set("Dap_Vern", _rcsVern.Count > 0, rotRcs && vern);

            // ---- RCS tank isolation ----
            for (int g = 0; g < 2; g++)
            {
                var l = g == 0 ? _rcsTankFwd : _rcsTankAft;
                string id = g == 0 ? "Sw_RcsIsoFwd" : "Sw_RcsIsoAft";
                bool anyOpen = l.Exists(pr => pr != null && pr.flowState);
                Set(id, l.Count > 0, anyOpen);
            }

            // ---- separation ----
            bool srbAttached = _srbUnits.Count > 0;
            bool srbReady = srbAttached && SrbBurnedOut();
            Set("Sw_SrbSepAuto", true, !F("SrbMan"));
            Set("Sw_EtSepAuto", true, !F("EtMan"));
            Set("Btn_SrbSep", srbAttached, srbReady);
            Set("Btn_EtSep", _etUnit != null, _etUnit != null && EtReady());
            _ann["MAX-Q"] = S.DynPressKpa > 30.0;
        }

        // ======================================================================================
        //  Press handling (returns true when the id belongs to a space panel)
        // ======================================================================================
        private bool PressSpace(string id)
        {
            switch (id)
            {
                case "Dap_A": if (FlightInputHandler.fetch != null) FlightInputHandler.fetch.precisionMode = false; return true;
                case "Dap_B": if (FlightInputHandler.fetch != null) FlightInputHandler.fetch.precisionMode = true; return true;
                case "Dap_Free":
                    _lvlhActive = false;
                    V.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                    return true;
                case "Dap_Inrtl":
                    _lvlhActive = false;
                    if (V.Autopilot == null) return true;
                    if (!V.ActionGroups[KSPActionGroup.SAS]) V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                    if (V.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.StabilityAssist))
                    {
                        V.Autopilot.SetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
                        V.Autopilot.SAS.LockRotation(V.ReferenceTransform.rotation);
                    }
                    return true;
                case "Dap_Lvlh": EngageLvlh(); return true;
                case "Dap_Auto":
                {
                    bool hasNode = V.patchedConicSolver != null && V.patchedConicSolver.maneuverNodes.Count > 0;
                    if (V.Autopilot == null || !hasNode) return true;
                    _lvlhActive = false;
                    if (!V.ActionGroups[KSPActionGroup.SAS]) V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                    if (V.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.Maneuver)) V.Autopilot.SetMode(VesselAutopilot.AutopilotMode.Maneuver);
                    return true;
                }
                case "Dap_LowZ": if (Get(_avail, id, false)) SetF("DapLowZ", true); return true;
                case "Dap_HighZ": if (Get(_avail, id, false)) SetF("DapLowZ", false); return true;
                case "Dap_Pri":
                    if (!Get(_avail, id, false)) return true;
                    SetRcsRotation(true);
                    SetVern(false);
                    return true;
                case "Dap_Vern":
                    if (!Get(_avail, id, false)) return true;
                    SetRcsRotation(true);
                    SetVern(true);
                    return true;
                case "Dap_Alt":
                    if (!Get(_avail, id, false)) return true;
                    SetRcsRotation(false);
                    foreach (Part p in V.parts)
                        foreach (var w in p.FindModulesImplementing<ModuleReactionWheel>())
                            if (w.wheelState == ModuleReactionWheel.WheelState.Disabled) w.OnToggle();
                    return true;
                case "Sw_RcsIsoFwd": ToggleTanks(_rcsTankFwd); return true;
                case "Sw_RcsIsoAft": ToggleTanks(_rcsTankAft); return true;
                case "Sw_SrbSepAuto": SetF("SrbMan", !F("SrbMan")); return true;
                case "Sw_EtSepAuto": SetF("EtMan", !F("EtMan")); return true;
                case "Btn_SrbSep": if (_srbUnits.Count > 0) { Debug.Log("[SSAAvionics] MAN SRB SEP"); FireSrbSep(); } return true;
                case "Btn_EtSep": if (_etUnit != null) { Debug.Log("[SSAAvionics] MAN ET SEP"); FireEtSep(); } return true;
            }
            for (int i = 0; i < 3; i++)
            {
                string t = TransAxes[i];
                if (id == "Dap_Norm" + t) { if (Get(_avail, id, false)) SetF("DapPulse" + t, false); return true; }
                if (id == "Dap_Pulse" + t && t != "Y") { if (Get(_avail, id, false)) SetF("DapPulse" + t, true); return true; }
            }
            // translation Y pulse vs yaw pulse share the "Y" letter: Dap_PulseY = lateral translation, Dap_PulseY2 = yaw
            if (id == "Dap_PulseY") { if (Get(_avail, id, false)) SetF("DapPulseY", true); return true; }
            string[] rk = { "DapPulseR", "DapPulseP", "DapPulseY2" };
            for (int i = 0; i < 3; i++)
            {
                if (id == "Dap_Disc" + RotAxes[i]) { if (Get(_avail, id, false)) SetF(rk[i], false); return true; }
                string pid = i == 2 ? "Dap_PulseY2" : "Dap_Pulse" + RotAxes[i];
                if (id == pid) { if (Get(_avail, id, false)) SetF(rk[i], true); return true; }
            }
            return false;
        }

        private void SetRcsRotation(bool on)
        {
            foreach (Part p in V.parts)
                foreach (var r in p.FindModulesImplementing<ModuleRCS>())
                {
                    r.enablePitch = on; r.enableYaw = on; r.enableRoll = on;
                }
        }

        private void SetVern(bool vern)
        {
            SetF("Vern", vern);
            if (_rcsVern.Count == 0) return;
            foreach (var r in _rcsPrimary) r.rcsEnabled = !vern;
            foreach (var r in _rcsVern) r.rcsEnabled = true;
        }

        private static void ToggleTanks(List<PartResource> tanks)
        {
            if (tanks.Count == 0) return;
            bool open = !tanks.Exists(pr => pr != null && pr.flowState);
            foreach (var pr in tanks) if (pr != null) pr.flowState = open;
        }

        // ======================================================================================
        //  MAS read-outs
        // ======================================================================================
        /// <summary>Talkback flag: 0 = OP, 1 = CL, 2 = barberpole (mixed / no hardware / unpowered).</summary>
        public double Talkback(string id)
        {
            Load();
            if (!Powered || V == null) return 2;
            List<PartResource> l = id == "Tb_RcsIsoFwd" ? _rcsTankFwd : id == "Tb_RcsIsoAft" ? _rcsTankAft : null;
            if (l == null || l.Count == 0) return 2;
            int open = 0;
            foreach (var pr in l) if (pr != null && pr.flowState) open++;
            return open == l.Count ? 0 : open == 0 ? 1 : 2;
        }

        public string RcsQtyLine()
        {
            Load();
            if (!Powered || V == null) return "";
            if (S.LampTestActive) return "FWD 888%  AFT 888%";
            return "FWD " + Pct(_rcsTankFwd) + "  AFT " + Pct(_rcsTankAft);
        }

        private static string Pct(List<PartResource> l)
        {
            double a = 0, m = 0;
            foreach (var pr in l) if (pr != null) { a += pr.amount; m += pr.maxAmount; }
            return m <= 0 ? " ---" : string.Format("{0,3:0}%", a / m * 100.0);
        }

        private void DestroySpace()
        {
            if (_dapHooked && _dapVessel != null) _dapVessel.OnFlyByWire -= DapFbw;
            _dapHooked = false;
            _dapVessel = null;
            _lvlhActive = false;
        }
    }
}
