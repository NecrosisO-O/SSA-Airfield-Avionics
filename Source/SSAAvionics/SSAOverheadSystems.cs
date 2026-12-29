using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Persistent per-vessel overhead panel state (logical switch positions that KSP itself does not store).
    /// KSP saves VesselModule [KSPField(isPersistant)] fields automatically with the vessel.
    /// </summary>
    public sealed class SSAOverheadVesselModule : VesselModule
    {
        [KSPField(isPersistant = true)] public string ovhFlags = "";
        [KSPField(isPersistant = true)] public string ovhKnobs = "";
        /// <summary>Flap lever state: "level|persistentId:moduleIndex=originalDeployAngle|...". Stock surfaces persist the
        /// scaled deployAngle, so the unscaled angle must be kept here or a reload would shrink the flap for good.</summary>
        [KSPField(isPersistant = true)] public string flapState = "";
        /// <summary>Per-side EFIS / HUD state (ND range, MODE, CTR, MINS, HUD brightness, combiner stowed).</summary>
        [KSPField(isPersistant = true)] public string avState = "";
        [KSPField(isPersistant = true)] public string fmcArrival = "";
        [KSPField(isPersistant = true)] public string entrySettings = "";
        /// <summary>EFB / MS-station screens (app, mirror page, camera, brightness...) and the EFB flight log.</summary>
        [KSPField(isPersistant = true)] public string efbState = "";
        [KSPField(isPersistant = true)] public string sillState = "";
        [KSPField(isPersistant = true)] public string efbLog = "";
        /// <summary>S5 aural / GPWS panel: aural volume, AP/PE callouts, STEEP APP, INHIBIT switches.</summary>
        [KSPField(isPersistant = true)] public string auralState = "";
        [KSPField(isPersistant = true)] public int reservePct=20;
        [KSPField(isPersistant = true)] public int monitorGroup;
        [KSPField(isPersistant = true)] public int systemsPage;
    }

    /// <summary>
    /// Boeing 737-style P5 overhead systems for the SSA Mk3 SuperGlass IVA.
    /// Each control ID below matches a collider on the overhead panel. Functions act on whatever
    /// parts the current vessel actually carries (detected at runtime). A function whose hardware is absent
    /// reports "unavailable": its pushbutton stays dark and pressing it does nothing.
    /// </summary>
    public sealed partial class SSAOverhead
    {
        private readonly SSAVesselState S;
        private Vessel V => S.Vessel;

        // ---------------- persistent logical switches ----------------
        private readonly HashSet<string> _flags = new HashSet<string>();
        private readonly Dictionary<string, double> _knobs = new Dictionary<string, double>();
        private bool _loaded;

        private bool F(string f) => _flags.Contains(f);
        private void SetF(string f, bool on) { if (on) _flags.Add(f); else _flags.Remove(f); Save(); }

        // ---------------- live state caches (5 Hz) ----------------
        private readonly Dictionary<string, bool> _on = new Dictionary<string, bool>();
        private readonly Dictionary<string, bool> _fault = new Dictionary<string, bool>();
        private readonly Dictionary<string, bool> _avail = new Dictionary<string, bool>();
        private readonly Dictionary<string, bool> _ann = new Dictionary<string, bool>();
        private readonly Dictionary<string, double> _gauge = new Dictionary<string, double>();

        // ---------------- part classification (rebuilt on vessel change) ----------------
        private int _scanParts = -1;
        private uint _scanRoot;
        private readonly List<PartResource>[] _pumpRes = new List<PartResource>[6];
        private static readonly string[] PumpIds = { "Sw_PumpLAft", "Sw_PumpLFwd", "Sw_PumpCtrLF", "Sw_PumpCtrOX", "Sw_PumpRFwd", "Sw_PumpRAft" };
        private readonly List<PartResource> _propL = new List<PartResource>(), _propR = new List<PartResource>(), _propAll = new List<PartResource>();
        // Lever engines (air-breathing / multimode) in groups 1/2/3 = left / centre (|x| <= 0.3 m) / right, and pure
        // rockets in the same three positions (ROCKET ENG panel). Every engine module is in exactly one list.
        private readonly List<ModuleEngines>[] _engGroup = { new List<ModuleEngines>(), new List<ModuleEngines>(), new List<ModuleEngines>() };
        private readonly List<ModuleEngines>[] _rktGroup = { new List<ModuleEngines>(), new List<ModuleEngines>(), new List<ModuleEngines>() };
        private readonly Dictionary<uint, int> _engineSlot = new Dictionary<uint, int>();
        private readonly List<BaseConverter> _fc1 = new List<BaseConverter>(), _fc2 = new List<BaseConverter>(), _apu = new List<BaseConverter>();
        private readonly List<PartModule> _odfc1 = new List<PartModule>(), _odfc2 = new List<PartModule>();
        private readonly List<BaseConverter> _lss = new List<BaseConverter>(), _scrub = new List<BaseConverter>(), _h2o = new List<BaseConverter>(), _shedConv = new List<BaseConverter>();
        private readonly List<PartResource> _batteries = new List<PartResource>();
        private readonly List<ModuleRCS> _rcsPrimary = new List<ModuleRCS>(), _rcsVern = new List<ModuleRCS>(), _rcsFwd = new List<ModuleRCS>();
        private readonly Dictionary<string, List<PartModule>> _lightGroups = new Dictionary<string, List<PartModule>>();
        private readonly List<PartModule> _hullCams = new List<PartModule>();
        private readonly List<int> _loopIds = new List<int>();

        // ---------------- transient processes ----------------
        internal readonly SSAElectricTrend Electric = new SSAElectricTrend();
        internal bool GroundSupplying => _grdSupplying;
        internal bool StandbyEngaged => _stbyEngaged;
        internal bool LoadsShed => _shedActive;
        internal bool SeparateElectricFault => _shedActive || _stbyEngaged || F("EmerPwr") || AnyFault(ElecFaults);
        private bool _stbyEngaged, _shedActive, _grdSupplying, _balActive, _dumpActive, _ventActive;
        private double _ovhtTestUntil, _stallTestUntil;
        private bool _yawHooked;
        private Vessel _yawVessel;
        private StreamWriter _fdr;

        private bool _fdrError;
        private readonly bool[] _extgArmed = new bool[3];
        private static string Lk(int g) => "Lock" + (g + 1);

        public SSAOverhead(SSAVesselState state)
        {
            S = state;
            for (int i = 0; i < 6; i++) _pumpRes[i] = new List<PartResource>();
        }

        // ======================================================================================
        //  Persistence
        // ======================================================================================
        private SSAOverheadVesselModule Module()
        {
            if (V == null) return null;
            foreach (var vm in V.vesselModules)
                if (vm is SSAOverheadVesselModule m) return m;
            return null;
        }

        internal SSAOverheadVesselModule Settings => Module();
        internal bool AaAllowed { get { Load(); return !F("AaIsolated"); } }
        internal bool Lvlh => _lvlhActive;

        private void Load()
        {
            if (_loaded) return;
            _loaded = true;
            var m = Module();
            _flags.Clear();
            _knobs.Clear();
            if (m != null) LoadAvState(m.avState);
            bool fresh = m == null || (string.IsNullOrEmpty(m.ovhFlags) && string.IsNullOrEmpty(m.ovhKnobs));
            if (fresh)
            {
                // Factory defaults: protections armed, aircraft systems normal.
                foreach (var f in new[] { "LesArm", "StbyArmed", "IlsPwr", "HudPwr", "FltA", "FltB", "Sw_DomeLt" }) _flags.Add(f);
                Save();
                return;
            }
            foreach (var f in m.ovhFlags.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) _flags.Add(f.Trim());
            foreach (var kv in m.ovhKnobs.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = kv.Split('=');
                if (p.Length == 2 && double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
                    _knobs[p[0].Trim()] = v;
            }
        }

        // ---------------- per-side EFIS / HUD state ----------------
        private string AvStateString()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(ci, "r={0},{1};m={2},{3};c={4},{5};mb={6},{7};mm={8:0},{9:0};hb={10:0.##},{11:0.##};hs={12},{13};nv={14},{15};nb={16},{17};nk={18},{19};hm={20},{21};nt={22},{23};vsd={24},{25};bank={26};wx={27},{28};wxm={29},{30};wxt={31},{32};wxg={33},{34}",
                S.NdRangeIdx[0], S.NdRangeIdx[1], S.EfisMode[0], S.EfisMode[1], S.EfisCtr[0] ? 1 : 0, S.EfisCtr[1] ? 1 : 0,
                S.MinsBaro[0] ? 1 : 0, S.MinsBaro[1] ? 1 : 0, S.MinsM[0], S.MinsM[1], S.HudBrt[0], S.HudBrt[1],
                S.HudStowed[0] ? 1 : 0, S.HudStowed[1] ? 1 : 0, S.NdView[0], S.NdView[1], S.NdBody[0], S.NdBody[1],
                S.NdOverlays[0], S.NdOverlays[1], S.HudModeSide[0], S.HudModeSide[1],
                S.NdTerr[0] ? 1 : 0, S.NdTerr[1] ? 1 : 0, S.NdVsd[0] ? 1 : 0, S.NdVsd[1] ? 1 : 0, S.Afds.BankIndex,
                S.NdWx[0].Enabled ? 1 : 0, S.NdWx[1].Enabled ? 1 : 0, S.NdWx[0].Mode, S.NdWx[1].Mode,
                S.NdWx[0].TiltHalf, S.NdWx[1].TiltHalf, S.NdWx[0].Gain, S.NdWx[1].Gain);
        }

        private void SaveAvState()
        {
            var m = Module();
            if (m == null) return;
            string st = AvStateString();
            if (m.avState != st) m.avState = st;
        }

        private void LoadAvState(string data)
        {
            if (string.IsNullOrEmpty(data)) return;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var item in data.Split(';'))
            {
                int eq = item.IndexOf('=');
                if (eq < 0) continue;
                if (item.StartsWith("bank=", StringComparison.Ordinal))
                {
                    int index;
                    S.Afds.SetBank(int.TryParse(item.Substring(eq + 1), System.Globalization.NumberStyles.None, ci, out index) ? index : 0);
                    continue;
                }
                var v = item.Substring(eq + 1).Split(',');
                if (v.Length != 2) continue;
                double a, b;
                if (!double.TryParse(v[0], System.Globalization.NumberStyles.Float, ci, out a) ||
                    !double.TryParse(v[1], System.Globalization.NumberStyles.Float, ci, out b)) continue;
                switch (item.Substring(0, eq))
                {
                    case "r": S.NdRangeIdx[0] = Mathf.Clamp((int)a, 0, SSAVesselState.NdGlobalIndex); S.NdRangeIdx[1] = Mathf.Clamp((int)b, 0, SSAVesselState.NdGlobalIndex); break;
                    case "nv": S.NdView[0] = Mathf.Clamp((int)a, 0, 3); S.NdView[1] = Mathf.Clamp((int)b, 0, 3); break;
                    case "nb": S.NdBody[0] = Math.Max(-1, (int)a); S.NdBody[1] = Math.Max(-1, (int)b); break;
                    case "nk": S.NdOverlays[0] = (int)a & 31; S.NdOverlays[1] = (int)b & 31; break;
                    case "wx": S.NdWx[0].Enabled=a>.5; S.NdWx[1].Enabled=b>.5; break;
                    case "wxm": S.NdWx[0].Mode=Mathf.Clamp((int)a,0,2); S.NdWx[1].Mode=Mathf.Clamp((int)b,0,2); break;
                    case "wxt": S.NdWx[0].TiltHalf=Mathf.Clamp((int)a,-30,30); S.NdWx[1].TiltHalf=Mathf.Clamp((int)b,-30,30); break;
                    case "wxg": S.NdWx[0].Gain=Mathf.Clamp((int)a,-2,2); S.NdWx[1].Gain=Mathf.Clamp((int)b,-2,2); break;
                    case "nt": S.NdTerr[0] = a > 0.5; S.NdTerr[1] = b > 0.5; break;
                    case "vsd": S.NdVsd[0] = a > 0.5; S.NdVsd[1] = b > 0.5; break;
                    case "m": S.EfisMode[0] = Mathf.Clamp((int)a, 0, 3); S.EfisMode[1] = Mathf.Clamp((int)b, 0, 3); break;
                    case "c": S.EfisCtr[0] = a > 0.5; S.EfisCtr[1] = b > 0.5; break;
                    case "mb": S.MinsBaro[0] = a > 0.5; S.MinsBaro[1] = b > 0.5; break;
                    case "mm": S.MinsM[0] = a; S.MinsM[1] = b; break;
                    case "hb": S.HudBrt[0] = Math.Max(0.1, Math.Min(1, a)); S.HudBrt[1] = Math.Max(0.1, Math.Min(1, b)); break;
                    case "hs": S.HudStowed[0] = a > 0.5; S.HudStowed[1] = b > 0.5; break;
                    case "hm": S.HudModeSide[0] = Mathf.Clamp((int)a, 0, 3); S.HudModeSide[1] = Mathf.Clamp((int)b, 0, 3); break;
                }
            }
            for (int i=0;i<2;i++) if (S.NdTerr[i]) S.NdWx[i].Enabled=false;
        }

        private void Save()
        {
            var m = Module();
            if (m == null) return;
            m.ovhFlags = string.Join(",", _flags);
            var sb = new StringBuilder();
            foreach (var kv in _knobs)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
            m.ovhKnobs = sb.ToString();
        }

        // ======================================================================================
        //  Knobs (positions are detent indices; dimmers are continuous 0..1)
        // ======================================================================================
        private static readonly Dictionary<string, double[]> KnobTicks = new Dictionary<string, double[]>
        {
            { "Knob_DcBus", new double[] { -120, -40, 40, 120 } },
            { "Knob_GenBus", new double[] { -120, -40, 40, 120 } },
            { "Knob_FuelXfeed", new double[] { -55, 55 } },
            { "Knob_Eng1Mode", new double[] { -115, -35, 35, 115 } },
            { "Knob_Eng2Mode", new double[] { -115, -35, 35, 115 } },
            { "Knob_Eng3Mode", new double[] { -115, -35, 35, 115 } },
            { "Knob_Ign", new double[] { -120, -60, 0, 60, 120 } },   // OFF / 1 / 2 / 3 / ALL
            { "Knob_RwMode", new double[] { -115, -35, 35, 115 } },
            // S6 sidewall LIGHTS plates: MAP / CHART dimmers OFF .. BRT (5 detents), shared with the overhead MAP / CHART lights
            { "Knob_SwMapL", new double[] { -130, -65, 0, 65, 130 } }, { "Knob_SwChart", new double[] { -130, -65, 0, 65, 130 } },
            { "Knob_SwMapR", new double[] { -130, -65, 0, 65, 130 } }, { "Knob_SwChartR", new double[] { -130, -65, 0, 65, 130 } },
            { "Knob_SasMode", new double[] { -120, -60, 0, 60, 120 } },
            { "Knob_CtrlRef", new double[] { -115, -35, 35, 115 } },
            { "Knob_LoopSel", new double[] { -70, 0, 70 } },
            { "Knob_BayCam", new double[] { -105, -35, 35, 105 } },
            { "Knob_DockPort", new double[] { -90, 0, 90 } },
        };
        private static readonly Dictionary<string, int> KnobDefault = new Dictionary<string, int>
        {
            { "Knob_DcBus", 0 }, { "Knob_GenBus", 1 }, { "Knob_FuelXfeed", 1 }, { "Knob_Eng1Mode", 1 }, { "Knob_Eng2Mode", 1 }, { "Knob_Eng3Mode", 1 },
            { "Knob_SwMapL", 4 }, { "Knob_SwChart", 4 }, { "Knob_SwMapR", 4 }, { "Knob_SwChartR", 4 },
            { "Knob_Ign", 0 }, { "Knob_RwMode", 3 }, { "Knob_SasMode", 0 }, { "Knob_CtrlRef", 0 }, { "Knob_LoopSel", 1 },
            { "Knob_BayCam", 0 }, { "Knob_DockPort", 1 },
        };
        private static readonly string[] Dimmers = { "Dim_Panel", "Dim_Flood", "Dim_Mcp", "Dim_Aft", "Dim_Mid", "Dim_Ovhd" };

        public double KnobFraction(string id)
        {
            int n = KnobTicks.TryGetValue(id, out var t) ? t.Length : 2;
            return n > 1 ? Mathf.Clamp01(KnobIndex(id) / (float)(n - 1)) : 0;
        }

        public int KnobIndex(string id)
        {
            Load();
            int pos = _knobs.TryGetValue(id, out double v) ? (int)Math.Round(v) :
                KnobDefault.TryGetValue(id, out int d) ? d : 0;
            int group = Array.IndexOf(ModeKnobs, id);
            return group < 0 ? pos : ModeIndex(group, pos);
        }

        public double Dim(string id)
        {
            Load();
            if (_knobs.TryGetValue(id, out double v)) return v;
            switch (id)
            {
                case "Dim_Panel": return S.DimPanel;
                case "Dim_Flood": return S.DimFlood;
                case "Dim_Aft": return S.DimAft;
                case "Dim_Mid": return S.DimMid;
                default: return 0.80;
            }
        }

        /// <summary>Rotation angle (deg) of a knob pointer for MAS ROTATION.</summary>
        public double KnobAngle(string id)
        {
            if (Array.IndexOf(Dimmers, id) >= 0) return -130.0 + 260.0 * Dim(id);
            if (!KnobTicks.TryGetValue(id, out var ticks)) return 0;
            int i = Mathf.Clamp(KnobIndex(id), 0, ticks.Length - 1);
            return ticks[i];
        }

        public double KnobStep(string id, double dir)
        {
            Load();
            if (Array.IndexOf(Dimmers, id) >= 0)
            {
                double v = Math.Max(0.0, Math.Min(1.0, Dim(id) + 0.1 * Math.Sign(dir)));
                _knobs[id] = v;
                switch (id)
                {
                    case "Dim_Panel": S.DimPanel = v; break;
                    case "Dim_Flood": S.DimFlood = v; break;
                    case "Dim_Aft": S.DimAft = v; break;
                    case "Dim_Mid": S.DimMid = v; break;
                }
                Save();
                return v;
            }
            if (!KnobTicks.TryGetValue(id, out var ticks)) return 0;
            if (V != null && Array.IndexOf(ModeKnobs, id) >= 0) EnsureEngines();
            int cur = KnobIndex(id);
            int next = Mathf.Clamp(cur + Math.Sign(dir), 0, ticks.Length - 1);
            if (next == cur) return cur;
            _knobs[id] = next;
            Save();
            OnKnobChanged(id, next);
            return next;
        }

        private void OnKnobChanged(string id, int pos)
        {
            if (V == null) return;
            switch (id)
            {
                case "Knob_Eng1Mode": ApplyEngineMode(0, pos); break;
                case "Knob_Eng2Mode": ApplyEngineMode(1, pos); break;
                case "Knob_Eng3Mode": ApplyEngineMode(2, pos); break;
                case "Knob_RwMode": ApplyWheelMode(pos); break;
                case "Knob_SasMode": ApplySasMode(pos); break;
                case "Knob_CtrlRef": ApplyControlRef(pos); break;
                case "Knob_FuelXfeed": ApplyCrossfeed(pos == 0); break;
            }
        }

        // ======================================================================================
        //  Public query API (used by MAS through SSAMasProxy)
        // ======================================================================================
        private bool Powered => S.GetResourceFraction("ElectricCharge") > 0.0005 || S.GetResourceFraction("ElectricCharge") < 0;

        public bool IsOn(string id) { Load(); return Powered && Get(_avail, id, true) && Get(_on, id, false); }
        public bool IsOffLit(string id) { Load(); return Powered && (S.LampTestActive || (Get(_avail, id, false) && !Get(_on, id, false))); }
        public bool IsOnLit(string id) { Load(); return Powered && (S.LampTestActive || (Get(_avail, id, false) && Get(_on, id, false))); }
        public bool IsFaultLit(string id) { Load(); return Powered && (S.LampTestActive || (Get(_avail, id, false) && Get(_fault, id, false))); }
        public bool Ann(string key) { Load(); return Powered && (S.LampTestActive || Get(_ann, key, false)); }
        public double Gauge(string id) { return -135.0 + 270.0 * Math.Max(0.0, Math.Min(1.0, Get(_gauge, id, 0.0))); }
        /// <summary>Toggle switch lever position (1 = up/ON) - mechanical, so independent of bus power.</summary>
        public bool TogglePos(string id) { Load(); return Get(_on, id, false); }

        private static T Get<T>(Dictionary<string, T> d, string k, T def) => d.TryGetValue(k, out T v) ? v : def;

        // ======================================================================================
        //  Periodic update (called from SSAVesselState.StepFixedUpdate at physics rate)
        // ======================================================================================
        public void FixedStep(int tick)
        {
            if (V == null) return;
            Load();
            double dt = TimeWarp.fixedDeltaTime;

            ContinuousProcesses(dt);
            StepSpace(dt);
            if ((tick % 10) == 3) Refresh();
            if ((tick % 50) == 7) RecordFdr();
            SyncYawDamper();
        }

        // --------------------------------------------------------------------------------------
        private static bool IsPropellant(string r)
        {
            switch (r)
            {
                case "ElectricCharge": case "MonoPropellant": case "IntakeAir": case "IntakeAtm": case "wbiAtmosphere": case "Ablator": case "Ore":
                case "Food": case "Water": case "Oxygen": case "CarbonDioxide": case "Waste": case "WasteWater":
                case "Megajoules": case "WasteHeat": case "ThermalPower": case "ChargedParticles": case "Soil": case "Snacks":
                case "SolidFuel": case "EVA Propellant": case "XenonGas": case "ArgonGas": case "Lithium":
                    return false;
            }
            return true;
        }

        private static bool IsOxidizer(string r) => r == "Oxidizer" || r == "LqdOxygen";
        private static readonly string[] LsResources = { "Food", "Water", "Oxygen", "CarbonDioxide", "Waste", "WasteWater" };

        private Transform RefTf => V.ReferenceTransform != null ? V.ReferenceTransform : V.transform;

        /// <summary>Vessel-frame position relative to CoM: x = right, y = nose, z = up.</summary>
        private Vector3 Local(Vector3 world)
        {
            Transform t = RefTf;
            Vector3 d = world - (Vector3)V.CoMD;
            return new Vector3(Vector3.Dot(d, t.right), Vector3.Dot(d, t.up), Vector3.Dot(d, -t.forward));
        }

        /// <summary>Lateral offset (m, + = right) of a part from the vessel centreline (root part plane).</summary>
        private float CentrelineX(Part p)
        {
            Vector3 origin = V.rootPart != null ? V.rootPart.transform.position : (Vector3)V.CoMD;
            return Vector3.Dot(p.transform.position - origin, RefTf.right);
        }

        /// <summary>True when any engine module on the part breathes air (jets, RAPIER-style multimode).</summary>
        internal static bool AirBreathingPart(Part p)
        {
            foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                if (SSAEngineControl.Air(e)) return true;
            return false;
        }

        /// <summary>EICAS slot of an engine part: 0..2 = lever group 1..3, 3..5 = rocket group 1..3, -1 = none.</summary>
        public int EngineSlot(Part p) => p != null && _engineSlot.TryGetValue(p.flightID, out int s) ? s : -1;

        private Vector3 LocalDir(Vector3 dir)
        {
            Transform t = RefTf;
            return new Vector3(Vector3.Dot(dir, t.right), Vector3.Dot(dir, t.up), Vector3.Dot(dir, -t.forward));
        }

        private static bool OutputsEc(BaseConverter c)
        {
            foreach (var r in c.outputList) if (r.ResourceName == "ElectricCharge") return true;
            return false;
        }
        private static bool UsesRes(List<ResourceRatio> list, string name)
        {
            foreach (var r in list) if (r.ResourceName == name) return true;
            return false;
        }
        private static bool UsesAny(List<ResourceRatio> list, string[] names)
        {
            foreach (var r in list) if (Array.IndexOf(names, r.ResourceName) >= 0) return true;
            return false;
        }

        private void Rescan()
        {
            _scanParts = V.parts.Count;
            _scanRoot = V.rootPart != null ? V.rootPart.flightID : 0;
            foreach (var l in _pumpRes) l.Clear();
            _propL.Clear(); _propR.Clear(); _propAll.Clear();
            for (int g = 0; g < 3; g++) { _engGroup[g].Clear(); _rktGroup[g].Clear(); }
            _engineSlot.Clear();
            _fc1.Clear(); _fc2.Clear(); _apu.Clear(); _odfc1.Clear(); _odfc2.Clear();
            _lss.Clear(); _scrub.Clear(); _h2o.Clear(); _shedConv.Clear();
            _batteries.Clear();
            _rcsPrimary.Clear(); _rcsVern.Clear(); _rcsFwd.Clear();
            _lightGroups.Clear();
            _hullCams.Clear();

            var fcAll = new List<BaseConverter>();
            var odfcAll = new List<PartModule>();
            var engines = new List<(ModuleEngines e, float x, int grp)>();
            var rcsAll = new List<ModuleRCS>();
            float maxRcs = 0f;
            var dockParts = new List<Part>();
            foreach (Part p in V.parts)
                if (p.FindModuleImplementing<ModuleDockingNode>() != null) dockParts.Add(p);

            foreach (Part p in V.parts)
            {
                Vector3 lp = Local(p.transform.position);
                bool hasEngine = false;
                bool isCommand = p.FindModuleImplementing<ModuleCommand>() != null;

                // --- tanks / batteries ---
                for (int r = 0; r < p.Resources.Count; r++)
                {
                    PartResource pr = p.Resources[r];
                    if (pr.maxAmount <= 1e-6) continue;
                    if (pr.resourceName == "ElectricCharge" && !isCommand) _batteries.Add(pr);
                    if (!IsPropellant(pr.resourceName)) continue;
                    _propAll.Add(pr);
                    bool fwd = lp.y >= 0f;
                    if (lp.x < -0.75f) { (fwd ? _pumpRes[1] : _pumpRes[0]).Add(pr); _propL.Add(pr); }
                    else if (lp.x > 0.75f) { (fwd ? _pumpRes[4] : _pumpRes[5]).Add(pr); _propR.Add(pr); }
                    else (IsOxidizer(pr.resourceName) ? _pumpRes[3] : _pumpRes[2]).Add(pr);
                }

                foreach (PartModule pm in p.Modules)
                {
                    switch (pm)
                    {
                        case ModuleEngines eng:
                            hasEngine = true;
                            if (eng.nonThrustMotor) break;
                            int grp = 0;
                            var idg = p.Modules.Contains("MASIdEngineGroup") ? p.Modules["MASIdEngineGroup"] : null;
                            if (idg != null)
                            {
                                object g = ReadField(idg, "partId") ?? ReadField(idg, "groupId");
                                if (g != null) int.TryParse(g.ToString(), out grp);
                            }
                            engines.Add((eng, CentrelineX(p), grp));
                            break;
                        case ModuleRCS rcs:
                            rcsAll.Add(rcs);
                            maxRcs = Mathf.Max(maxRcs, rcs.thrusterPower);
                            if (lp.y > 2.0f) _rcsFwd.Add(rcs);
                            break;
                        case BaseConverter conv:
                            bool ls = UsesAny(conv.inputList, LsResources) || UsesAny(conv.outputList, LsResources);
                            if (ls)
                            {
                                _lss.Add(conv);
                                if (UsesRes(conv.inputList, "CarbonDioxide")) _scrub.Add(conv);
                                if (UsesRes(conv.inputList, "WasteWater")) _h2o.Add(conv);
                            }
                            else if (OutputsEc(conv))
                            {
                                bool apu = p.Modules.Contains("KFAPUController") || UsesRes(conv.inputList, "IntakeAir") || UsesRes(conv.inputList, "IntakeAtm")
                                           || (conv.ConverterName ?? "").ToUpperInvariant().Contains("APU");
                                if (apu) _apu.Add(conv); else fcAll.Add(conv);
                            }
                            else if (UsesRes(conv.inputList, "ElectricCharge")) _shedConv.Add(conv);
                            break;
                    }
                    switch (pm.moduleName)
                    {
                        case "ODFC": odfcAll.Add(pm); break;
                        case "MuMechModuleHullCamera": case "MuMechModuleHullCameraZoom": _hullCams.Add(pm); break;
                    }
                }

                ClassifyLights(p, lp, hasEngine, dockParts);
            }

            // Fuel cells split into FC 1 / FC 2 (alternating, so symmetric pairs land on both buses)
            var lg = new List<string>();
            foreach (var kv in _lightGroups) lg.Add(kv.Key + ":" + kv.Value.Count);
            Debug.Log($"[SSAAvionics] Overhead scan: {V.parts.Count} parts, light groups [{string.Join(" ", lg)}], fc {fcAll.Count}, apu {_apu.Count}, lss {_lss.Count}, engines {engines.Count}, loops {_loopIds.Count}");
            for (int i = 0; i < fcAll.Count; i++) (i % 2 == 0 ? _fc1 : _fc2).Add(fcAll[i]);
            for (int i = 0; i < odfcAll.Count; i++) (i % 2 == 0 ? _odfc1 : _odfc2).Add(odfcAll[i]);

            // Engine groups: per part, MASIdEngineGroup 1/2/3 overrides the position; otherwise left / centre / right with a
            // 0.3 m centre band. Lever (air-breathing or multimode) vs rocket is decided per part.
            foreach (var e in engines)
            {
                int g = e.grp >= 1 && e.grp <= 3 ? e.grp - 1 : e.x < -0.3f ? 0 : e.x > 0.3f ? 2 : 1;
                bool lever = AirBreathingPart(e.e.part);
                (lever ? _engGroup : _rktGroup)[g].Add(e.e);
                _engineSlot[e.e.part.flightID] = lever ? g : g + 3;
            }
            for (int g = 0; g < 3; g++)
                if (_rktGroup[g].Count == 0 && F("RktSel" + (g + 1))) SetF("RktSel" + (g + 1), false);
            _retryPairs = 100;
            ScanCycles();

            // Vernier RCS = thrusters below 35% of the strongest block (only if both classes exist)
            foreach (var r in rcsAll)
                (r.thrusterPower < maxRcs * 0.35f ? _rcsVern : _rcsPrimary).Add(r);
            if (_rcsVern.Count == 0 || _rcsPrimary.Count == 0) { _rcsVern.Clear(); _rcsPrimary.Clear(); }

            // SystemHeat loops present on this vessel
            _loopIds.Clear();
            foreach (Part p in V.parts)
                foreach (PartModule pm in p.Modules)
                    if (pm.moduleName == "ModuleSystemHeat")
                    {
                        object id = ReadField(pm, "currentLoopID");
                        if (id is int li && !_loopIds.Contains(li)) _loopIds.Add(li);
                    }
            _loopIds.Sort();
            ScanSpace();
        }

        // --------------------------------------------------------------------------------------
        //  Exterior light grouping: kOS name tag first, geometry fallback
        // --------------------------------------------------------------------------------------
        private static readonly Dictionary<string, string> TagMap = new Dictionary<string, string>
        {
            { "LDGL", "LDG_L" }, { "RETRL", "LDG_L" }, { "LANDINGL", "LDG_L" },
            { "LDGR", "LDG_R" }, { "RETRR", "LDG_R" }, { "LANDINGR", "LDG_R" },
            { "FIXL", "FIX_L" }, { "FIXEDL", "FIX_L" }, { "FIXR", "FIX_R" }, { "FIXEDR", "FIX_R" },
            { "RWYL", "RWY_L" }, { "RWYR", "RWY_R" }, { "TAXI", "TAXI" }, { "LOGO", "LOGO" },
            { "NAV", "NAV" }, { "BEACON", "BEACON" }, { "STROBE", "STROBE" }, { "WING", "WING" },
            { "BAY", "BAY" }, { "BAYLT", "BAY" }, { "DOCK", "DOCK" }, { "DOCKLT", "DOCK" },
        };

        private void AddLight(string grp, PartModule pm)
        {
            if (!_lightGroups.TryGetValue(grp, out var l)) _lightGroups[grp] = l = new List<PartModule>();
            l.Add(pm);
        }

        private void ClassifyLights(Part p, Vector3 lp, bool hasEngine, List<Part> dockParts)
        {
            var lights = new List<PartModule>();
            foreach (PartModule pm in p.Modules)
                if (pm is ModuleLight || pm.moduleName == "ModuleNavLight") lights.Add(pm);
            if (lights.Count == 0) return;

            string grp = null;
            if (p.Modules.Contains("KOSNameTag"))
            {
                string tag = ReadField(p.Modules["KOSNameTag"], "nameTag") as string;
                if (!string.IsNullOrEmpty(tag))
                {
                    string norm = tag.ToUpperInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
                    TagMap.TryGetValue(norm, out grp);
                }
            }

            if (grp == null)
            {
                string pn = (p.partInfo != null ? p.partInfo.name : p.name).ToLowerInvariant();
                if (lights[0].moduleName == "ModuleNavLight")
                    grp = pn.Contains("beacon") ? "BEACON" : pn.Contains("strobe") ? "STROBE" : "NAV";
                else if (p.FindModuleImplementing<ModuleCargoBay>() != null || (p.parent != null && p.parent.FindModuleImplementing<ModuleCargoBay>() != null))
                    grp = "BAY";
                else if (dockParts.Exists(d => d != p && (d.transform.position - p.transform.position).sqrMagnitude < 2.25f) || p.FindModuleImplementing<ModuleDockingNode>() != null)
                    grp = "DOCK";
                else
                {
                    Vector3 dir = p.transform.up;
                    var lc = p.FindModelComponent<Light>();
                    if (lc != null && lc.type == LightType.Spot) dir = lc.transform.forward;
                    Vector3 d = LocalDir(dir);
                    bool onGear = p.Modules.Contains("KSPWheelBase") || p.FindModuleImplementing<ModuleWheelBase>() != null
                                  || (p.parent != null && (p.parent.Modules.Contains("KSPWheelBase") || p.parent.FindModuleImplementing<ModuleWheelBase>() != null));
                    bool retract = p.FindModuleImplementing<ModuleAnimateGeneric>() != null;
                    string side = lp.x < 0 ? "_L" : "_R";
                    if (d.y > 0.6f)
                    {
                        if (onGear || Mathf.Abs(lp.x) < 0.5f) grp = "TAXI";
                        else grp = (retract ? "LDG" : "FIX") + side;
                    }
                    else if (d.z > 0.6f) grp = "LOGO";
                    else if (Mathf.Abs(d.x) > 0.6f && Mathf.Sign(d.x) == Mathf.Sign(lp.x) && lp.y > 0f) grp = "RWY" + side;
                    else grp = "WING";
                }
            }
            foreach (var pm in lights) AddLight(grp, pm);
        }

        private static bool LightIsOn(PartModule pm)
        {
            if (pm is ModuleLight ml) return ml.isOn;
            object v = ReadProp(pm, "IsLightTurnedOn");
            return v is bool b && b;
        }

        private static void SetLight(PartModule pm, bool on)
        {
            if (pm is ModuleLight ml) { if (on) ml.LightsOn(); else ml.LightsOff(); return; }
            Invoke(pm, on ? "SetCurrentModeOn" : "SetLightOff");
        }

        private bool GroupOn(string g)
        {
            if (!_lightGroups.TryGetValue(g, out var l)) return false;
            foreach (var pm in l) if (LightIsOn(pm)) return true;
            return false;
        }

        private void ToggleGroup(string g)
        {
            if (!_lightGroups.TryGetValue(g, out var l) || l.Count == 0) return;
            bool on = !GroupOn(g);
            foreach (var pm in l) SetLight(pm, on);
        }

        // ======================================================================================
        //  Reflection helpers (soft dependencies)
        // ======================================================================================
        internal static object ReadField(object o, string name)
        {
            if (o == null) return null;
            var t = o.GetType();
            var f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) return f.GetValue(o);
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return pr != null ? pr.GetValue(o, null) : null;
        }
        internal static object ReadProp(object o, string name) => ReadField(o, name);
        internal static bool WriteField(object o, string name, object value)
        {
            if (o == null) return false;
            var t = o.GetType();
            var f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) { f.SetValue(o, Convert.ChangeType(value, f.FieldType)); return true; }
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (pr != null && pr.CanWrite) { pr.SetValue(o, Convert.ChangeType(value, pr.PropertyType), null); return true; }
            return false;
        }
        internal static object Invoke(object o, string method, params object[] args)
        {
            if (o == null) return null;
            foreach (var m in o.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                if (m.Name == method && m.GetParameters().Length == args.Length)
                {
                    try { return m.Invoke(o, args); } catch (Exception ex) { Debug.LogWarning($"[SSAAvionics] {method} failed: {ex.InnerException?.Message ?? ex.Message}"); return null; }
                }
            return null;
        }
        private static float FloatField(PartModule pm, string name, float def = 0f)
        {
            object v = ReadField(pm, name);
            if (v == null) return def;
            try { return Convert.ToSingle(v); } catch { return def; }
        }

        // ---------------- AtmosphereAutopilot bridge ----------------
        private static bool _aaChecked;
        private static Type _aaType, _aaTop, _aaPitch, _aaYaw;
        private static void EnsureAa()
        {
            if (_aaChecked) return;
            _aaChecked = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != "AtmosphereAutopilot") continue;
                _aaType = asm.GetType("AtmosphereAutopilot.AtmosphereAutopilot");
                _aaTop = asm.GetType("AtmosphereAutopilot.TopModuleManager");
                _aaPitch = asm.GetType("AtmosphereAutopilot.PitchAngularVelocityController");
                _aaYaw = asm.GetType("AtmosphereAutopilot.YawAngularVelocityController");
            }
        }
        private object AaModule(Type t)
        {
            EnsureAa();
            if (_aaType == null || t == null) return null;
            try
            {
                object inst = _aaType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
                if (inst == null) return null;
                var dict = _aaType.GetMethod("getVesselModules")?.Invoke(inst, new object[] { V }) as System.Collections.IDictionary;
                if (dict == null || !dict.Contains(t)) return null;
                return dict[t];
            }
            catch { return null; }
        }
        // ======================================================================================
        //  5 Hz state refresh
        // ======================================================================================
        private void Set(string id, bool avail, bool on, bool fault = false)
        {
            _avail[id] = avail;
            _on[id] = avail && on;
            _fault[id] = avail && fault;
        }

        private void Refresh()
        {
            SaveAvState();
            Part[] parts = V.parts.ToArray();
            double ecFrac = Math.Max(0.0, S.GetResourceFraction("ElectricCharge"));
            bool inAtmo = V.mainBody != null && V.mainBody.atmosphere && V.altitude < V.mainBody.atmosphereDepth;

            // ---------------- FLIGHT CONTROLS ----------------
            ReadFlaps(out bool flapCap, out int flapLevel);
            _flapLevel = flapLevel;
            if (flapLevel == 0) RestoreFlapAngles();
            bool flaps = flapLevel > 0;
            SampleSurfaces();
            Set("Sw_AltFlaps", flapCap, flaps);
            _ann["FLAP EXT"] = flaps;

            EnsureAa();
            object aaTop = AaModule(_aaTop), aaPitch = AaModule(_aaPitch);
            bool aaOk = aaTop != null;
            bool fbwOn = S.Entry.FbwActive;
            bool aoaLim = aaPitch != null && ReadField(aaPitch, "moderate_aoa") is bool ma && ma;
            bool gLim = aaPitch != null && ReadField(aaPitch, "moderate_g") is bool mg && mg;
            Set("Sw_AaPwr", aaOk, AaAllowed, false);
            Set("Sw_Fbw", aaOk, fbwOn, S.Entry.FbwFailed);
            Set("Sw_AoaLim", aaPitch != null, aoaLim);
            _ann["FBW ON"] = fbwOn;
            _ann["AOA LIM"] = fbwOn && aoaLim;
            _ann["G LIM"] = fbwOn && gLim;

            bool gimbals = false, gimbalLocked = false, gmblLim = false;
            foreach (Part p in parts)
                foreach (var g in p.FindModulesImplementing<ModuleGimbal>())
                {
                    gimbals = true;
                    if (g.gimbalLock) gimbalLocked = true;
                    if (g.gimbalLimiter < 99f) gmblLim = true;
                }
            Set("Sw_Gimbal", gimbals, !gimbalLocked);
            Set("Sw_GimbalTrim", gimbals, gmblLim);
            _ann["GIMB LCK"] = gimbalLocked;

            bool yd = F("YawDmp");
            Set("Sw_YawDmp", true, yd);
            _ann["YAW DMP"] = yd && CanDampYaw(V);

            var st = FlightInputHandler.state;
            bool trimAct = st != null && (Mathf.Abs(st.pitchTrim) > 0.001f || Mathf.Abs(st.yawTrim) > 0.001f || Mathf.Abs(st.rollTrim) > 0.001f);
            Set("Sw_TrimSrv", true, trimAct);
            _ann["TRIM ACT"] = trimAct;

            // ---------------- ELECTRICAL ----------------
            bool battIso = false;
            foreach (var pr in _batteries) if (!pr.flowState) battIso = true;
            Set("Sw_Batt", _batteries.Count > 0, !battIso, ecFrac < 0.05);
            ConverterGroup("Sw_FuelCell", _fc1, _odfc1);
            ConverterGroup("Sw_FuelCell2", _fc2, _odfc2);
            ConverterGroup("Sw_Apu", _apu, null);

            bool solarAny = false, solarOut = false, solarBroken = false;
            foreach (Part p in parts)
                foreach (var sp in p.FindModulesImplementing<ModuleDeployableSolarPanel>())
                {
                    if (!sp.isBreakable && sp.animationName == "" ) { /* fixed panel: not deployable */ }
                    solarAny = true;
                    if (sp.deployState == ModuleDeployablePart.DeployState.EXTENDED || sp.deployState == ModuleDeployablePart.DeployState.EXTENDING) solarOut = true;
                    if (sp.deployState == ModuleDeployablePart.DeployState.BROKEN) solarBroken = true;
                }
            Set("Sw_Solar", solarAny, solarOut, solarBroken);
            Set("Sw_StbyPwr", true, F("StbyArmed"));
            Set("Sw_EmerPwr", true, F("EmerPwr"));
            Set("Sw_EcShed", true, F("ShedArmed"));
            bool homeLanded = V.mainBody == FlightGlobals.GetHomeBody() && (V.Landed || V.situation == Vessel.Situations.PRELAUNCH) && V.srfSpeed < 0.5;
            Set("Sw_GrdPwr", true, F("GrdPwr"), F("GrdPwr") && !homeLanded);

            _ann["BATT OK"] = !battIso && ecFrac > 0.25;
            _ann["LOW EC"] = EcMax > 0 && ecFrac < (Get(_ann, "LOW EC", false) ? .22 : .20);
            _ann["FC ON"] = Get(_on, "Sw_FuelCell", false) || Get(_on, "Sw_FuelCell2", false);
            _ann["FC LOW"] = Get(_fault, "Sw_FuelCell", false) || Get(_fault, "Sw_FuelCell2", false);
            _ann["SOLAR"] = solarOut;
            _ann["SOL STOW"] = solarAny && !solarOut;
            _ann["APU RUN"] = Get(_on, "Sw_Apu", false) && !Get(_fault, "Sw_Apu", false);
            _ann["STBY PWR"] = _stbyEngaged || F("EmerPwr");
            _ann["SHED ACT"] = _shedActive;
            _ann["GRD PWR"] = _grdSupplying;
            _ann["BAT DSCH"] = Electric.Level != SSAElectricLevel.Normal && EcNet < 0 && !_grdSupplying;
            _ann["BUS OVLD"] = Electric.Alert && ecFrac < 0.30 && EcNet < 0;

            // ---------------- FUEL ----------------
            double propAmt = 0, propMax = 0;
            foreach (var pr in _propAll) { propAmt += pr.amount; propMax += pr.maxAmount; }
            for (int i = 0; i < 6; i++)
            {
                var l = _pumpRes[i];
                bool flow = false; double a = 0, m = 0;
                foreach (var pr in l) { if (pr.flowState) flow = true; a += pr.amount; m += pr.maxAmount; }
                Set(PumpIds[i], l.Count > 0, flow, flow && m > 0 && a / m < 0.01);
            }
            bool lp = Get(_on, "Sw_PumpLAft", false) || Get(_on, "Sw_PumpLFwd", false);
            bool rp = Get(_on, "Sw_PumpRAft", false) || Get(_on, "Sw_PumpRFwd", false);
            bool cp = Get(_on, "Sw_PumpCtrLF", false) || Get(_on, "Sw_PumpCtrOX", false);
            _ann["L PUMP"] = lp && !Get(_fault, "Sw_PumpLAft", false) && !Get(_fault, "Sw_PumpLFwd", false);
            _ann["R PUMP"] = rp && !Get(_fault, "Sw_PumpRAft", false) && !Get(_fault, "Sw_PumpRFwd", false);
            _ann["CTR PUMP"] = cp && !Get(_fault, "Sw_PumpCtrLF", false) && !Get(_fault, "Sw_PumpCtrOX", false);
            _ann["LOW FUEL"] = propMax > 0 && propAmt / propMax < 0.10;
            Set("Sw_FuelDump", _propAll.Count > 0, F("Dump"));
            Set("Sw_FuelBal", _propL.Count > 0 && _propR.Count > 0, F("Bal"));
            _ann["FUEL DUMP"] = _dumpActive;
            _ann["BAL ACT"] = _balActive;
            double lm = 0, rm = 0;
            foreach (var pr in _propL) lm += pr.amount * pr.info.density;
            foreach (var pr in _propR) rm += pr.amount * pr.info.density;
            _ann["IMBAL"] = (lm + rm) > 0.05 && Math.Abs(lm - rm) / (lm + rm) > 0.10;

            bool cryo = false, cryoOn = false, boil = false, hotTank = false;
            foreach (Part p in parts)
            {
                foreach (PartModule pm in p.Modules)
                    if (pm.moduleName == "ModuleCryoTank" && ReadProp(pm, "HasAnyBoiloffResource") is bool hb && hb)
                    {
                        cryo = true;
                        if (ReadField(pm, "CoolingEnabled") is bool ce && ce) cryoOn = true;
                        if (ReadField(pm, "BoiloffOccuring") is bool bo && bo) boil = true;
                    }
            }
            foreach (var pr in _propAll)
                if (pr.part.maxTemp > 1 && pr.part.temperature / pr.part.maxTemp > 0.80) { hotTank = true; break; }
            Set("Sw_BoilOff", cryo, cryoOn);
            _ann["CRYO VNT"] = boil;
            _ann["FUEL TEMP"] = hotTank;

            bool xfeedParts = false, xfeedOn = false;
            foreach (Part p in parts)
            {
                var tc = p.FindModuleImplementing<ModuleToggleCrossfeed>();
                if (tc == null) continue;
                xfeedParts = true;
                if (p.fuelCrossFeed) xfeedOn = true;
            }
            _ann["X-FEED"] = xfeedParts && xfeedOn;

            // fuel flow gauge
            double ff = 0, ffMax = 0;
            foreach (Part p in parts)
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (!SSAEngineControl.Enabled(e)) continue;
                    ffMax += e.maxFuelFlow;
                    if (e.EngineIgnited && !e.flameout) ff += e.maxFuelFlow * e.currentThrottle;
                }
            _gauge["Gauge_FuelPress"] = ffMax > 0 ? ff / ffMax : 0;

            // ---------------- ENGINES ----------------
            for (int g = 0; g < 3; g++)
            {
                var list = _engGroup[g];
                bool run = false, fail = false, hot = false;
                foreach (var e in list)
                {
                    if (SSAEngineControl.Lit(e))
                    {
                        if (e.isOperational && !e.flameout) run = true;
                        if (e.flameout) fail = true;
                    }
                    if (e.part.maxTemp > 1 && e.part.temperature / e.part.maxTemp > 0.90) hot = true;
                }
                int n = g + 1;
                Set(g == 0 ? "Sw_Eng" : "Sw_Eng" + n, list.Count > 0, EngineGroupIgnited(g), fail || hot);
                _ann[$"ENG{n} RUN"] = run;
                _ann[$"ENG{n} FIRE"] = list.Count > 0 && (hot || Planetarium.GetUniversalTime() < _ovhtTestUntil);
                _ann[$"ENG{n} LOCK"] = F(Lk(g));
                Set($"Btn_Eng{n}Fire", list.Count > 0, hot || Planetarium.GetUniversalTime() < _ovhtTestUntil);
                Set(ExtgIds[g], list.Count > 0, _extgArmed[g] || F(Lk(g)), F(Lk(g)));
            }
            _ann["ENG LOCK"] = F("Lock1") || F("Lock2") || F("Lock3");
            RefreshRockets();

            bool airCycle = false, closedCycle = false, abAny = false, abOn = false, intkAny = false, intkOpen = false, revAny = false, revOn = false, jettAny = false;
            bool anyFlameout = false, thrLim = false;
            foreach (Part p in parts)
            {
                foreach (var mm in p.FindModulesImplementing<MultiModeEngine>())
                {
                    if (IsWetDry(mm)) { abAny = true; if (IsWetMode(mm)) abOn = true; }
                    else if (SSAEngineControl.Cycle(mm))
                    {
                        if (SSAEngineControl.Air(SSAEngineControl.Selected(mm))) airCycle = true;
                        else closedCycle = true;
                    }
                }
                foreach (var it in p.FindModulesImplementing<ModuleResourceIntake>())
                {
                    intkAny = true;
                    if (it.intakeEnabled) intkOpen = true;
                }
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (!SSAEngineControl.Enabled(e)) continue;
                    if (SSAEngineControl.Lit(e) && e.flameout) anyFlameout = true;
                    if (e.thrustPercentage < 99.5f) thrLim = true;
                }
                if (p.FindModuleImplementing<ModuleEngines>() != null)
                {
                    foreach (var an in p.FindModulesImplementing<ModuleAnimateGeneric>())
                        if (!string.IsNullOrEmpty(an.animationName) && an.animationName.ToLowerInvariant().Contains("revers"))
                        {
                            revAny = true;
                            if (an.Progress > 0.5f) revOn = true;
                        }
                    foreach (var j in p.FindModulesImplementing<ModuleJettison>())
                        if (!j.isJettisoned) jettAny = true;
                }
            }
            Set("Sw_Mode", CanSwitchCycle, closedCycle);
            Set("Sw_Afterburn", abAny, abOn);
            Set("Sw_Intk", intkAny, intkOpen);
            Set("Sw_RevArm", revAny, revOn);
            Set("Sw_Jett", jettAny, jettAny);
            Set("Sw_ThrLim", true, thrLim);
            Set("Sw_StgArm", true, S.StageArmed);
            int ign = KnobIndex("Knob_Ign");
            bool selRun = false;
            for (int g = 0; g < 3; g++)
                if ((ign == g + 1 || ign == 4) && _engGroup[g].Exists(e => SSAEngineControl.Lit(e) && !e.flameout)) selRun = true;
            Set("Sw_Ign", _engGroup[0].Count + _engGroup[1].Count + _engGroup[2].Count > 0 && ign > 0, selRun);
            _ann["AIR CYC"] = airCycle;
            _ann["RKT CYC"] = closedCycle;
            _ann["AB ON"] = abOn;
            _ann["INTK OPN"] = intkOpen;
            _ann["STG ARM"] = S.StageArmed;
            _ann["REV ARM"] = revOn;
            _ann["ENG FAIL"] = anyFlameout;
            _ann["THR LIM"] = thrLim;
            _ann["INTK LOW"] = inAtmo && S.DisplayEngines.IntakeLow;

            // ---------------- RCS / SAS / WHEELS ----------------
            bool rcsAny = false, rot = false, trn = false;
            bool ep = false, ey = false, er = false, ex = false, eyT = false, ez = false;
            foreach (Part p in parts)
                foreach (var r in p.FindModulesImplementing<ModuleRCS>())
                {
                    rcsAny = true;
                    ep |= r.enablePitch; ey |= r.enableYaw; er |= r.enableRoll;
                    ex |= r.enableX; eyT |= r.enableY; ez |= r.enableZ;
                }
            bool rcsOn = V.ActionGroups[KSPActionGroup.RCS];
            double mono = S.GetResourceFraction("MonoPropellant");
            Set("Sw_Rcs", rcsAny, rcsOn, rcsOn && mono >= 0 && mono < 0.05);
            Set("Sw_Prec", true, FlightInputHandler.fetch != null && FlightInputHandler.fetch.precisionMode);
            Set("Sw_Vern", _rcsVern.Count > 0, F("Vern"));
            bool fwdOn = _rcsFwd.Exists(r => r.rcsEnabled);
            Set("Sw_RcsFwd", _rcsFwd.Count > 0, fwdOn);
            Set("Sw_RcsRotP", rcsAny, ep); Set("Sw_RcsRotY", rcsAny, ey); Set("Sw_RcsRotR", rcsAny, er);
            Set("Sw_RcsTrnX", rcsAny, ex); Set("Sw_RcsTrnY", rcsAny, eyT); Set("Sw_RcsTrnZ", rcsAny, ez);
            rot = rcsOn && (ep || ey || er);
            trn = rcsOn && (ex || eyT || ez);
            bool sasOn = V.ActionGroups[KSPActionGroup.SAS];
            Set("Sw_OvhSas", true, sasOn, sasOn && V.Autopilot != null && !V.Autopilot.CanSetMode(V.Autopilot.Mode));
            bool wheels = false, wheelsOn = false;
            foreach (Part p in parts)
                foreach (var w in p.FindModulesImplementing<ModuleReactionWheel>())
                {
                    wheels = true;
                    if (w.wheelState == ModuleReactionWheel.WheelState.Active) wheelsOn = true;
                }
            Set("Sw_RwAll", wheels, wheelsOn);
            _ann["RCS ON"] = rcsOn;
            _ann["PREC ON"] = Get(_on, "Sw_Prec", false);
            _ann["RW ACT"] = wheelsOn;
            _ann["SAS ON"] = sasOn;
            _ann["TRN ON"] = trn;
            _ann["ROT ON"] = rot;
            _ann["RW SAT"] = S.Entry.WheelHigh;
            _ann["RCS LOW"] = mono >= 0 && mono < 0.10;
            // keep SAS MODE knob in sync with the game
            SyncSasKnob();

            // ---------------- THERMAL ----------------
            bool radDeploy = false, radOut = false, radAct = false, radActOn = false;
            foreach (Part p in parts)
            {
                foreach (var dr in p.FindModulesImplementing<ModuleDeployableRadiator>())
                {
                    radDeploy = true;
                    if (dr.deployState == ModuleDeployablePart.DeployState.EXTENDED) radOut = true;
                }
                foreach (var ar in p.FindModulesImplementing<ModuleActiveRadiator>())
                {
                    radAct = true;
                    if (ar.IsCooling) radActOn = true;
                }
            }
            Set("Sw_Rad", radDeploy, radOut);
            Set("Sw_RadAct", radAct, radActOn);
            _ann["RAD EXT"] = radOut;
            _ann["RAD STOW"] = radDeploy && !radOut;
            for (int li = 0; li < 2; li++)
            {
                string id = li == 0 ? "Sw_LoopA" : "Sw_LoopB";
                if (li >= _loopIds.Count) { Set(id, false, false); _ann[li == 0 ? "LOOP A" : "LOOP B"] = false; continue; }
                LoopInfo(_loopIds[li], out double t, out double nom, out bool radsOn);
                Set(id, true, radsOn, nom > 0 && t > nom * 1.05);
                _ann[li == 0 ? "LOOP A" : "LOOP B"] = radsOn;
            }
            double loopFrac = 0;
            int sel = KnobIndex("Knob_LoopSel");
            for (int li = 0; li < Math.Min(2, _loopIds.Count); li++)
            {
                if (sel == 0 && li != 0) continue;
                if (sel == 2 && li != 1) continue;
                LoopInfo(_loopIds[li], out double t, out double nom, out _);
                if (nom > 0) loopFrac = Math.Max(loopFrac, t / nom / 1.5);
            }
            _gauge["Gauge_CoolLoop"] = loopFrac;
            _gauge["Gauge_SkinTemp"] = S.PeakSkinHeatFrac;
            _ann["OVHT"] = S.PeakSkinHeatFrac > 0.80 || S.PeakIntHeatFrac > 0.80 || Planetarium.GetUniversalTime() < _ovhtTestUntil;

            bool shield = false, shieldLow = false, coreHot = false;
            foreach (Part p in parts)
            {
                var abl = p.FindModuleImplementing<ModuleAblator>();
                if (abl != null)
                {
                    PartResource ar = p.Resources.Get(abl.ablativeResource);
                    if (p.FindModuleImplementing<ModuleDecouple>() is ModuleDecouple dc && !dc.isDecoupled) shield = true;
                    if (ar != null && ar.maxAmount > 0 && ar.amount / ar.maxAmount < 0.20) shieldLow = true;
                }
                foreach (PartModule pm in p.Modules)
                {
                    if (pm.moduleName == "ModuleSystemHeatFissionReactor" || pm.moduleName == "ModuleSystemHeatFissionEngine")
                    {
                        float core = FloatField(pm, "InternalCoreTemperature"), crit = FloatField(pm, "CriticalTemperature", 1400f);
                        if (crit > 0 && core > crit * 0.92f) coreHot = true;
                    }
                }
            }
            Set("Sw_HShld", shield, shield);
            _ann["SHLD LOW"] = shieldLow;
            _ann["CORE HOT"] = coreHot;

            // ---------------- CARGO / DOCK / LSS ----------------
            Set("Sw_Bay", parts.Length > 0 && HasModule<ModuleCargoBay>(parts), S.CargoBaysOpen);
            _ann["BAY OPN"] = S.CargoBaysOpen;
            bool shields = false, shieldOpen = false, docked = false;
            foreach (Part p in parts)
                foreach (var dn in p.FindModulesImplementing<ModuleDockingNode>())
                {
                    if (dn.state != null && dn.state.StartsWith("Docked")) docked = true;
                    var sh = DockShield(dn);
                    if (sh != null) { shields = true; if (sh.Progress > 0.5f) shieldOpen = true; }
                }
            Set("Sw_OvhDock", shields, shieldOpen);
            _ann["DOCK SHD"] = shields && !shieldOpen;
            _ann["DOCKED"] = docked;
            Set("Sw_BayLit", _lightGroups.ContainsKey("BAY"), GroupOn("BAY"));
            Set("Sw_DockLit", _lightGroups.ContainsKey("DOCK"), GroupOn("DOCK"));
            int camCount = CameraCount();
            Set("Sw_BayCam", camCount > 0, F("CamPwr"));

            double o2 = S.GetResourceFractionAny("Oxygen"), h2o = S.GetResourceFractionAny("Water"), food = S.GetResourceFractionAny("Food"), co2 = S.GetResourceFractionAny("CarbonDioxide");
            bool lsPresent = o2 >= 0 || food >= 0 || h2o >= 0;
            bool lsCrit = (o2 >= 0 && o2 < 0.10) || (h2o >= 0 && h2o < 0.10) || (food >= 0 && food < 0.10) || (co2 >= 0 && co2 > 0.90);
            ConverterGroup("Sw_Lss", _lss, null, lsCrit);
            ConverterGroup("Sw_Scrub", _scrub, null);
            ConverterGroup("Sw_H2oRcl", _h2o, null);
            Set("Sw_Vent", co2 >= 0 || S.GetResourceFractionAny("Waste") >= 0, F("Vent"));
            _ann["LSS OK"] = lsPresent && !lsCrit && (o2 < 0 || o2 > 0.20) && (h2o < 0 || h2o > 0.20) && (food < 0 || food > 0.20);
            _ann["CO2 HI"] = co2 >= 0 && co2 > 0.80;
            _ann["O2 LOW"] = o2 >= 0 && o2 < 0.15;
            _ann["H2O LOW"] = h2o >= 0 && h2o < 0.15;
            bool ladders = false, ladderOut = false;
            foreach (Part p in parts)
                foreach (PartModule pm in p.Modules)
                    if (pm.moduleName == "RetractableLadder")
                    {
                        ladders = true;
                        if (pm.Events["Retract"] != null && pm.Events["Retract"].active) ladderOut = true;
                    }
            Set("Sw_Airlock", ladders, ladderOut);
            _ann["LDR EXT"] = ladderOut;

            // ---------------- COMMS / AVIONICS ----------------
            bool antDirect = false, antDirectOut = false, antRelay = false, antRelayOut = false, txBusy = false, sciData = false, sciAvail = false;
            foreach (Part p in parts)
            {
                var tx = p.FindModuleImplementing<ModuleDataTransmitter>();
                foreach (var da in p.FindModulesImplementing<ModuleDeployableAntenna>())
                {
                    bool relay = tx != null && tx.antennaType == AntennaType.RELAY;
                    bool ext = da.deployState == ModuleDeployablePart.DeployState.EXTENDED;
                    if (relay) { antRelay = true; antRelayOut |= ext; } else { antDirect = true; antDirectOut |= ext; }
                }
                if (tx != null && tx.IsBusy()) txBusy = true;
                foreach (var sc in p.FindModulesImplementing<IScienceDataContainer>())
                    if (sc.GetScienceCount() > 0) sciData = true;
                foreach (var se in p.FindModulesImplementing<ModuleScienceExperiment>())
                    if (!se.Deployed && !se.Inoperable) sciAvail = true;
            }
            bool hasTx = HasModule<ModuleDataTransmitter>(parts);
            Set("Sw_Ant", antDirect, antDirectOut);
            Set("Sw_Relay", antRelay, antRelayOut);
            Set("Sw_Data", hasTx, txBusy);
            Set("Sw_Sci", sciAvail || sciData, sciData);
            bool conn = V.Connection != null && V.Connection.IsConnected;
            _ann["COMM OK"] = conn;
            _ann["NO LINK"] = V.Connection != null && !conn;
            _ann["DATA TX"] = txBusy;
            _ann["SCI DATA"] = sciData;
            // Out of range of every runway is normal, not a receiver fault (signal state shows on PFD/ND).
            Set("Sw_IlsPwr", true, F("IlsPwr"));
            _ann["ILS ACT"] = F("IlsPwr") && S.Runway.LocValid;
            Set("Sw_HudPwr", true, F("HudPwr"));
            bool traj = S.TrajectoriesAvailable;
            Set("Sw_TrajPwr", traj, traj && S.TrajectoriesEnabled);
            _ann["TRAJ ON"] = traj && S.TrajectoriesEnabled && S.Runway.TrajValid;
            bool mj = false, mjOn = false;
            foreach (Part p in parts)
                foreach (PartModule pm in p.Modules)
                    if (pm.moduleName == "MechJebCore") { mj = true; if (ReadField(pm, "running") is bool r && r) mjOn = true; }
            Set("Sw_MjBus", mj, mjOn);
            _ann["MJ BUS"] = mjOn;
            Set("Sw_FdrRec", true, F("Fdr"), _fdrError);
            _ann["REC ON"] = F("Fdr") && _fdr != null;
            bool kos = false, kosOn = false;
            foreach (Part p in parts)
                foreach (PartModule pm in p.Modules)
                    if (pm.moduleName == "kOSProcessor")
                    {
                        kos = true;
                        object mode = ReadProp(pm, "ProcessorMode");
                        if (mode != null && mode.ToString() != "OFF") kosOn = true;
                    }
            Set("Sw_KosPwr", kos, kosOn);

            // ---------------- EXTERIOR / COCKPIT LIGHTS (toggle levers) ----------------
            foreach (var kv in ExtLightSwitch) Set(kv.Key, _lightGroups.ContainsKey(kv.Value), GroupOn(kv.Value));
            foreach (var t in new[] { "Sw_DomeLt", "Sw_Storm", "Sw_MapL", "Sw_MapR", "Sw_ChartLt", "Sw_MS1Read", "Sw_MS2Read" }) Set(t, true, F(t));
            Set("Sw_IndTest", true, S.LampTestActive);
            Set("Sw_EmerLt", true, F("Sw_EmerLt"));

            // ---------------- FIRE / EMERGENCY ----------------
            ObserveChutes(parts);
            Set("Sw_LesArm", true, F("LesArm"));
            _ann["LES ARMD"] = F("LesArm");
            Set("Btn_Abort", true, V.ActionGroups[KSPActionGroup.Abort]);
            Set("Sw_HornCut", true, F("HornCut"));
            Set("Btn_OvhWarn", true, S.HasMasterWarn);
            bool apuHot = false;
            foreach (var c in _apu) if (c.part.maxTemp > 1 && c.part.temperature / c.part.maxTemp > 0.90) apuHot = true;
            _ann["APU FIRE"] = apuHot || Planetarium.GetUniversalTime() < _ovhtTestUntil;
            _ann["STALL"] = Planetarium.GetUniversalTime() < _stallTestUntil;
            RefreshSpace(parts);
            UpdateGlareshield(parts, inAtmo);
        }

        private static readonly Dictionary<string, string> ExtLightSwitch = new Dictionary<string, string>
        {
            { "Sw_LdgLt", "LDG_L" }, { "Sw_LdgR", "LDG_R" }, { "Sw_FixL", "FIX_L" }, { "Sw_FixR", "FIX_R" },
            { "Sw_RwyL", "RWY_L" }, { "Sw_RwyR", "RWY_R" }, { "Sw_TaxiLt", "TAXI" }, { "Sw_LogoLt", "LOGO" },
            { "Sw_NavLt", "NAV" }, { "Sw_Beacon", "BEACON" }, { "Sw_Strobe", "STROBE" }, { "Sw_WingLt", "WING" },
        };

        private static bool HasModule<T>(Part[] parts) where T : class
        {
            foreach (Part p in parts) if (p.FindModuleImplementing<T>() != null) return true;
            return false;
        }
        private static bool HasModuleNamed(Part[] parts, string name)
        {
            foreach (Part p in parts) if (p.Modules.Contains(name)) return true;
            return false;
        }

        private void ConverterGroup(string id, List<BaseConverter> convs, List<PartModule> odfc, bool extraFault = false)
        {
            bool any = convs.Count > 0 || (odfc != null && odfc.Count > 0);
            bool on = false, fault = extraFault;
            foreach (var c in convs)
            {
                if (c.IsActivated)
                {
                    on = true;
                    string s = (c.status ?? "").ToLowerInvariant();
                    if (s.Contains("missing") || s.Contains("full") && !s.Contains("load") || s.Contains("insufficient")) fault = true;
                }
            }
            if (odfc != null)
                foreach (var m in odfc)
                    if (ReadField(m, "fuelCellIsEnabled") is bool b && b) on = true;
            Set(id, any, on, on && fault);
        }

        private void LoopInfo(int loopId, out double temp, out double nominal, out bool radsOn)
        {
            temp = 0; nominal = 0; radsOn = false;
            foreach (Part p in V.parts)
            {
                PartModule sh = null;
                foreach (PartModule pm in p.Modules) if (pm.moduleName == "ModuleSystemHeat") { sh = pm; break; }
                if (sh == null || !(ReadField(sh, "currentLoopID") is int id) || id != loopId) continue;
                temp = Math.Max(temp, FloatField(sh, "currentLoopTemperature"));
                nominal = Math.Max(nominal, FloatField(sh, "nominalLoopTemperature"));
                foreach (var ar in p.FindModulesImplementing<ModuleActiveRadiator>()) if (ar.IsCooling) radsOn = true;
            }
        }

        private static ModuleAnimateGeneric DockShield(ModuleDockingNode dn)
        {
            if (dn.deployAnimationController < 0 || dn.deployAnimationController >= dn.part.Modules.Count) return null;
            return dn.part.Modules[dn.deployAnimationController] as ModuleAnimateGeneric;
        }

        private static bool IsWetDry(MultiModeEngine mm)
        {
            string a = (mm.primaryEngineID ?? "").ToLowerInvariant(), b = (mm.secondaryEngineID ?? "").ToLowerInvariant();
            return a.Contains("wet") || b.Contains("wet") || a.Contains("dry") || b.Contains("dry") || a.Contains("afterburn") || b.Contains("afterburn");
        }
        private static bool IsWetMode(MultiModeEngine mm)
        {
            string cur = (mm.runningPrimary ? mm.primaryEngineID : mm.secondaryEngineID) ?? "";
            cur = cur.ToLowerInvariant();
            return cur.Contains("wet") || cur.Contains("afterburn");
        }

        // ======================================================================================
        //  Continuous processes (physics rate)
        // ======================================================================================
        private void ContinuousProcesses(double dt)
        {
            double now = Planetarium.GetUniversalTime();
            double ecAmt = 0, ecMax = 0;
            foreach (Part p in V.parts)
            {
                PartResource pr = p.Resources.Get("ElectricCharge");
                if (pr != null) { ecAmt += pr.amount; ecMax += pr.maxAmount; }
            }
            Electric.Observe(now, ecAmt, ecMax);
            double ecFrac = ecMax > 0 ? ecAmt / ecMax : 0;
            EcAmount = ecAmt; EcMax = ecMax;

            // Standby power / emergency power / load shedding
            double thr = new[] { 0.05, 0.10, 0.25, 0.50 }[Mathf.Clamp(KnobIndex("Knob_GenBus"), 0, 3)];
            if (F("StbyArmed") && ecMax > 0 && ecFrac < thr && !_stbyEngaged) { _stbyEngaged = true; EngageStandby(); }
            if (_stbyEngaged && ecFrac > thr + 0.10) _stbyEngaged = false;
            if (F("ShedArmed") && ecMax > 0 && ecFrac < thr && !_shedActive) { _shedActive = true; ShedLoads(); }
            if (_shedActive && ecFrac > thr + 0.15) _shedActive = false;

            // Ground power: Kerbin surface, stationary
            _grdSupplying = false;
            if (F("GrdPwr") && ecMax > 0 && ecAmt < ecMax - 0.01 && V.mainBody == FlightGlobals.GetHomeBody()
                && (V.Landed || V.situation == Vessel.Situations.PRELAUNCH) && V.srfSpeed < 0.5)
            {
                double give = Math.Min(ecMax - ecAmt, 50.0 * dt);
                V.rootPart.RequestResource("ElectricCharge", -give, ResourceFlowMode.ALL_VESSEL);
                _grdSupplying = true;
            }

            // Fuel dump: 1 %/s of tank capacity until empty
            _dumpActive = false;
            if (F("Dump"))
                foreach (var pr in _propAll)
                    if (pr.amount > 0) { pr.amount = Math.Max(0, pr.amount - pr.maxAmount * 0.01 * dt); _dumpActive = true; }

            // Lateral fuel balance
            _balActive = false;
            if (F("Bal") && _propL.Count > 0 && _propR.Count > 0) _balActive = BalanceStep(dt);

            // CO2 / waste vent overboard
            _ventActive = false;
            if (F("Vent"))
                foreach (Part p in V.parts)
                    foreach (var name in new[] { "CarbonDioxide", "Waste", "WasteWater" })
                    {
                        PartResource pr = p.Resources.Get(name);
                        if (pr != null && pr.amount > 0) { pr.amount = Math.Max(0, pr.amount - pr.maxAmount * 0.02 * dt); _ventActive = true; }
                    }

            int action = Roll.Step(dt, V.Landed, S.Autobrake.MainContact, V.horizontalSrfSpeed,
                V.ctrlState.mainThrottle, F("SplrArm"), DragPair, LeftOut, RightOut);
            if (action != 0)
            {
                SetAirbrakes(action > 0);
                if (action > 0) SetF("SplrArm", false);
                SampleSurfaces();
            }

            StepChutes(dt);

            // Engine fire lockout: keep locked groups shut down
            for (int g = 0; g < 3; g++)
                if (F(Lk(g)))
                    foreach (var e in _engGroup[g]) if (e.EngineIgnited) e.Shutdown();
        }

        public double EcAmount { get; private set; }
        public double EcMax { get; private set; }
        public double EcNet => Electric.Net;

        private bool BalanceStep(double dt)
        {
            bool moved = false;
            var names = new HashSet<string>();
            foreach (var pr in _propL) names.Add(pr.resourceName);
            foreach (string n in names)
            {
                double la = 0, lm = 0, ra = 0, rm = 0;
                foreach (var pr in _propL) if (pr.resourceName == n) { la += pr.amount; lm += pr.maxAmount; }
                foreach (var pr in _propR) if (pr.resourceName == n) { ra += pr.amount; rm += pr.maxAmount; }
                if (lm <= 0 || rm <= 0) continue;
                double lf = la / lm, rf = ra / rm;
                if (Math.Abs(lf - rf) < 0.01) continue;
                double rate = Math.Min((lm + rm) * 0.01 * dt, Math.Abs(lf - rf) * Math.Min(lm, rm) * 0.5);
                var from = lf > rf ? _propL : _propR;
                var to = lf > rf ? _propR : _propL;
                double took = Drain(from, n, rate);
                double put = Fill(to, n, took);
                if (put < took) Fill(from, n, took - put);
                moved |= took > 0;
            }
            return moved;
        }
        private static double Drain(List<PartResource> list, string n, double amt)
        {
            double tot = 0;
            foreach (var pr in list) if (pr.resourceName == n) tot += pr.amount;
            if (tot <= 0) return 0;
            amt = Math.Min(amt, tot);
            foreach (var pr in list) if (pr.resourceName == n) pr.amount -= amt * pr.amount / tot;
            return amt;
        }
        private static double Fill(List<PartResource> list, string n, double amt)
        {
            double space = 0;
            foreach (var pr in list) if (pr.resourceName == n) space += pr.maxAmount - pr.amount;
            if (space <= 0) return 0;
            amt = Math.Min(amt, space);
            foreach (var pr in list) if (pr.resourceName == n) pr.amount += amt * (pr.maxAmount - pr.amount) / space;
            return amt;
        }

        private void EngageStandby()
        {
            foreach (var pr in _batteries) pr.flowState = true;
            foreach (var c in _fc1) c.StartResourceConverter();
            foreach (var c in _fc2) c.StartResourceConverter();
            foreach (var c in _apu) c.StartResourceConverter();
            foreach (var m in _odfc1) WriteField(m, "fuelCellIsEnabled", true);
            foreach (var m in _odfc2) WriteField(m, "fuelCellIsEnabled", true);
        }

        private void ShedLoads()
        {
            foreach (var kv in _lightGroups)
                foreach (var pm in kv.Value) SetLight(pm, false);
            foreach (var c in _shedConv) c.StopResourceConverter();
        }

        // ======================================================================================
        //  Yaw damper (adds rudder opposing nose yaw rate; inside atmosphere, airborne)
        // ======================================================================================
        private void SyncYawDamper()
        {
            bool want = F("YawDmp");
            if (_yawHooked && (_yawVessel != V || !want))
            {
                if (_yawVessel != null) _yawVessel.OnFlyByWire -= YawDamperFbw;
                _yawHooked = false;
                _yawVessel = null;
            }
            if (want && !_yawHooked)
            {
                V.OnFlyByWire += YawDamperFbw;
                _yawHooked = true;
                _yawVessel = V;
            }
        }

        // This manual-flight rudder damper runs after the autopilot callbacks.
        // Keep the switch armed when another controller owns yaw or in vacuum.
        private bool CanDampYaw(Vessel v) => v != null && v == FlightGlobals.ActiveVessel &&
            !v.LandedOrSplashed && v.mainBody != null && v.mainBody.atmosphere &&
            v.altitude < v.mainBody.atmosphereDepth && v.rootPart != null && v.rootPart.Rigidbody != null &&
            v.srfSpeed >= 30 && !S.Entry.YawAssisted;

        private void YawDamperFbw(FlightCtrlState s)
        {
            var v = _yawVessel;
            if (!CanDampYaw(v)) return;
            Transform t = v.ReferenceTransform;
            Vector3 w = v.rootPart.Rigidbody.angularVelocity;
            Vector3 nose = t.up;
            float yawRate = Vector3.Dot(Vector3.Cross(w, nose), t.right); // + = nose swinging right
            float cmd = Mathf.Clamp(-yawRate * 2.0f, -0.35f, 0.35f);
            s.yaw = Mathf.Clamp(s.yaw + cmd, -1f, 1f);
        }

        // ======================================================================================
        //  Flight data recorder (1 Hz CSV into GameData/SSAAvionics/PluginData/FDR)
        // ======================================================================================
        private void RecordFdr()
        {
            if (!F("Fdr")) { CloseFdr(); return; }
            try
            {
                if (_fdr == null)
                {
                    string dir = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/SSAAvionics/PluginData/FDR");
                    Directory.CreateDirectory(dir);
                    string safe = string.Join("_", (V.vesselName ?? "vessel").Split(Path.GetInvalidFileNameChars()));
                    string file = Path.Combine(dir, $"{safe}_{(long)Planetarium.GetUniversalTime()}.csv");
                    _fdr = new StreamWriter(file, false, Encoding.ASCII);
                    _fdr.WriteLine("ut,alt_m,radar_m,srf_ms,mach,aoa_deg,gforce,thrust_pct,ec_frac,lat,lon" +
                        SSAAfdsTrace.DiagnosticHeader + EngineHeader + SSAEntryController.Header);
                }
                _fdr.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:F1},{1:F1},{2:F1},{3:F2},{4:F3},{5:F2},{6:F2},{7:F1},{8:F3},{9:F5},{10:F5}",
                    Planetarium.GetUniversalTime(), V.altitude, S.RadarAltM, V.srfSpeed, S.Mach, S.AoADeg, S.GForce, S.TotalThrustPct,
                    EcMax > 0 ? EcAmount / EcMax : double.NaN, V.latitude, V.longitude) + SSAArrivalDiagnostics.Row(S) + EngineRecord() + S.Entry.Log());
                _fdr.Flush();
                _fdrError = false;
            }
            catch (Exception ex)
            {
                _fdrError = true;
                Debug.LogWarning("[SSAAvionics] FDR write failed: " + ex.Message);
                CloseFdr();
            }
        }
        internal void CloseFdr()
        {
            if (_fdr == null) return;
            try { _fdr.Close(); } catch { }
            _fdr = null;
        }

        // ======================================================================================
        //  Knob actions
        // ======================================================================================
        private void ApplyWheelMode(int pos)
        {
            foreach (Part p in V.parts)
                foreach (var w in p.FindModulesImplementing<ModuleReactionWheel>())
                {
                    if (w.wheelState == ModuleReactionWheel.WheelState.Broken) continue;
                    bool wantActive = pos != 0;
                    if ((w.wheelState == ModuleReactionWheel.WheelState.Active) != wantActive) w.OnToggle();
                    if (pos == 1) w.actuatorModeCycle = 1;
                    else if (pos == 2) w.actuatorModeCycle = 2;
                    else if (pos == 3) w.actuatorModeCycle = 0;
                }
        }

        private static readonly VesselAutopilot.AutopilotMode[] SasModes =
        {
            VesselAutopilot.AutopilotMode.StabilityAssist, VesselAutopilot.AutopilotMode.Prograde, VesselAutopilot.AutopilotMode.Retrograde,
            VesselAutopilot.AutopilotMode.Normal, VesselAutopilot.AutopilotMode.Target,
        };

        private void ApplySasMode(int pos)
        {
            if (V.Autopilot == null) return;
            var mode = SasModes[Mathf.Clamp(pos, 0, SasModes.Length - 1)];
            if (!V.ActionGroups[KSPActionGroup.SAS]) V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            if (V.Autopilot.CanSetMode(mode)) V.Autopilot.SetMode(mode);
        }

        private VesselAutopilot.AutopilotMode _lastSasMode = (VesselAutopilot.AutopilotMode)(-1);
        private void SyncSasKnob()
        {
            // Follow mode changes made elsewhere (navball, MechJeb...) while SAS is engaged; the knob keeps its
            // own selection while SAS is off or the selected mode is not available yet.
            if (V.Autopilot == null || !V.ActionGroups[KSPActionGroup.SAS]) return;
            var mode = V.Autopilot.Mode;
            if (mode == _lastSasMode) return;
            _lastSasMode = mode;
            int idx = Array.IndexOf(SasModes, mode);
            if (idx >= 0) _knobs["Knob_SasMode"] = idx;
        }

        private ModuleDockingNode SelectedPort()
        {
            int sel = KnobIndex("Knob_DockPort");
            ModuleDockingNode best = null;
            float bestScore = -2f;
            foreach (Part p in V.parts)
                foreach (var dn in p.FindModulesImplementing<ModuleDockingNode>())
                {
                    if (dn.nodeTransform == null) continue;
                    Vector3 d = LocalDir(dn.nodeTransform.forward);
                    float score = sel == 0 ? d.y : sel == 1 ? d.z : -d.y;
                    if (score > bestScore) { bestScore = score; best = dn; }
                }
            return best;
        }

        private void ApplyControlRef(int pos)
        {
            Part cockpit = S.FcPart;
            switch (pos)
            {
                case 0:
                case 1:
                    if (cockpit == null) return;
                    var cmd = cockpit.FindModuleImplementing<ModuleCommand>();
                    cockpit.SetReferenceTransform(null);
                    V.SetReferenceTransform(cockpit);
                    if (cmd != null && cmd.controlPoints != null && cmd.controlPoints.Count > 1)
                    {
                        string want = null;
                        for (int i = 0; i < cmd.controlPoints.Count; i++)
                        {
                            string n = (cmd.controlPoints.At(i).name ?? "").ToLowerInvariant();
                            if (pos == 1 && (n.Contains("up") || n.Contains("top") || n.Contains("dock"))) want = cmd.controlPoints.At(i).name;
                            if (pos == 0 && i == 0) want = cmd.controlPoints.At(i).name;
                        }
                        if (want != null) cmd.SetControlPoint(want);
                    }
                    break;
                case 2:
                    SelectedPort()?.MakeReferenceTransform();
                    break;
                case 3:
                    ModuleDockingNode aft = null;
                    float best = 0.5f;
                    foreach (Part p in V.parts)
                        foreach (var dn in p.FindModulesImplementing<ModuleDockingNode>())
                        {
                            if (dn.nodeTransform == null) continue;
                            float s = -LocalDir(dn.nodeTransform.forward).y;
                            if (s > best) { best = s; aft = dn; }
                        }
                    aft?.MakeReferenceTransform();
                    break;
            }
        }

        private void ApplyCrossfeed(bool open)
        {
            foreach (Part p in V.parts)
            {
                var tc = p.FindModuleImplementing<ModuleToggleCrossfeed>();
                if (tc == null) continue;
                if (p.fuelCrossFeed != open)
                {
                    Invoke(tc, open ? "EnableXFeed" : "DisableXFeed");
                    if (p.fuelCrossFeed != open) { p.fuelCrossFeed = open; WriteField(tc, "crossfeedStatus", open); }
                }
            }
            GameEvents.onPartCrossfeedStateChange.Fire(V.rootPart);
        }

        // ======================================================================================
        //  Cameras (MAS cameras feed the DOCK page; CAM PWR gates the feed)
        // ======================================================================================
        private int CameraCount()
        {
            int n = 0;
            foreach (Part p in V.parts) if (p.Modules.Contains("MASCamera")) n++;
            return n;
        }
        public bool CameraPower => F("CamPwr");
        public int CameraIndex
        {
            get
            {
                int n = Math.Max(1, CameraCount());
                return Mathf.Clamp(KnobIndex("Knob_BayCam"), 0, n - 1);
            }
        }

        public bool IlsPower { get { Load(); return F("IlsPwr"); } }
        public bool HudPower { get { Load(); return F("HudPwr"); } }
        public bool HornCut { get { Load(); return F("HornCut"); } }
        public bool IntLight(string id) { Load(); return Powered && (F(id) || (id != "Sw_EmerLt" && F("Sw_Storm"))); }
        public float AmbientLight { get { Load(); return SSACabinLight.Rule.Wanted(Powered, F("Sw_Storm"), Dim("Dim_Flood")); } }
        public double WhiteFlood { get { Load(); return SSACabinLight.Rule.WhiteFlood(Powered, F("Sw_Storm"), Dim("Dim_Flood"), SSACabinLight.Works); } }
        public bool EmergencyLight { get { Load(); return F("Sw_EmerLt") || (!Powered); } }

        public string ElecLine1()
        {
            switch (KnobIndex("Knob_DcBus"))
            {
                case 1: return string.Format("NET {0,8:+0.00;-0.00} EC/S", EcNet);
                case 2:
                    bool draining = !double.IsNaN(Electric.EmptySeconds);
                    if (!draining && !(EcNet >= .01)) return "TIME   --:--:--";
                    double secs = draining ? Electric.EmptySeconds : (EcMax - EcAmount) / EcNet;
                    var ts = TimeSpan.FromSeconds(Math.Max(0, Math.Min(secs, 359999)));
                    return string.Format("{0} {1:00}:{2:00}:{3:00}", draining ? "EMPTY" : "FULL ", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
                case 3:
                    return string.Format("SOL{0} FC{1} APU{2}", Get(_on, "Sw_Solar", false) ? "+" : "-",
                        (Get(_on, "Sw_FuelCell", false) || Get(_on, "Sw_FuelCell2", false)) ? "+" : "-", Get(_on, "Sw_Apu", false) ? "+" : "-");
                default:
                    return string.Format("EC {0,6:0} {1,3:0}%", EcAmount, EcMax > 0 ? EcAmount / EcMax * 100 : 0);
            }
        }
        public string ElecLine2()
        {
            double thr = new[] { 5, 10, 25, 50 }[Mathf.Clamp(KnobIndex("Knob_GenBus"), 0, 3)];
            return string.Format("SHED {0,2}% {1}{2}", thr, F("ShedArmed") ? "ARM" : "OFF", _stbyEngaged ? " STBY" : "");
        }

        // ======================================================================================
        //  PRESS: execute the control's real function
        // ======================================================================================
        public double Press(string id)
        {
            if (V == null) return 0;
            Load();
            EnsureEngines();
            try { DoPress(id); }
            catch (Exception ex) { Debug.LogWarning($"[SSAAvionics] Overhead {id} failed: {ex.Message}"); }
            Refresh();
            return 1;
        }

        private void DoPress(string id)
        {
            double now = Planetarium.GetUniversalTime();
            if (PressSpace(id) || PressChute(id)) return;
            if (S.Gpws != null && S.Gpws.Press(id)) return;
            if (id.StartsWith("Sw_Pump"))
            {
                int i = Array.IndexOf(PumpIds, id);
                if (i < 0 || _pumpRes[i].Count == 0) return;
                bool on = !_pumpRes[i].Exists(r => r.flowState);
                foreach (var pr in _pumpRes[i]) pr.flowState = on;
                return;
            }
            if (ExtLightSwitch.TryGetValue(id, out string grp)) { ToggleGroup(grp); return; }

            switch (id)
            {
                // ---- flight controls ----
                case "Sw_FltCtrlA": SetF("FltA", !F("FltA")); ApplyAxes(); break;
                case "Sw_FltCtrlB": SetF("FltB", !F("FltB")); ApplyAxes(); break;
                case "Sw_AltFlaps": ToggleFlaps(); break;
                case "Sw_SpoilerArm": SetF("SplrArm", !F("SplrArm")); break;
                case "Sw_OvhAirbrk": ToggleAirbrakes(); break;
                case "Sw_Gimbal": S.ToggleGimbalLock(); break;
                case "Sw_GimbalTrim":
                {
                    bool lim = !Get(_on, "Sw_GimbalTrim", false);
                    foreach (Part p in V.parts) foreach (var g in p.FindModulesImplementing<ModuleGimbal>()) g.gimbalLimiter = lim ? 50f : 100f;
                    break;
                }
                case "Sw_YawDmp": SetF("YawDmp", !F("YawDmp")); break;
                case "Sw_TrimSrv":
                {
                    var st = FlightInputHandler.state;
                    if (st != null) { st.pitchTrim = 0; st.yawTrim = 0; st.rollTrim = 0; }
                    break;
                }
                case "Sw_Fbw": S.Entry.ToggleFbw(); break;
                case "Sw_AoaLim":
                {
                    object pc = AaModule(_aaPitch), yc = AaModule(_aaYaw);
                    if (pc == null) break;
                    bool on = !(ReadField(pc, "moderate_aoa") is bool b && b);
                    WriteField(pc, "moderate_aoa", on); WriteField(pc, "moderate_g", on);
                    if (yc != null) { WriteField(yc, "moderate_aoa", on); WriteField(yc, "moderate_g", on); }
                    break;
                }
                case "Sw_AaPwr":
                    SetF("AaIsolated", AaAllowed);
                    if (!AaAllowed) S.Entry.IsolateAa();
                    break;

                // ---- electrical ----
                case "Sw_Batt":
                {
                    bool connect = _batteries.Exists(r => !r.flowState);
                    foreach (var pr in _batteries) pr.flowState = connect;
                    break;
                }
                case "Sw_FuelCell": ToggleConverters(_fc1, _odfc1); break;
                case "Sw_FuelCell2": ToggleConverters(_fc2, _odfc2); break;
                case "Sw_Apu": ToggleConverters(_apu, null); break;
                case "Sw_Solar": S.ToggleSolar(); break;
                case "Sw_StbyPwr": SetF("StbyArmed", !F("StbyArmed")); break;
                case "Sw_EmerPwr": SetF("EmerPwr", !F("EmerPwr")); if (F("EmerPwr")) EngageStandby(); break;
                case "Sw_EcShed": SetF("ShedArmed", !F("ShedArmed")); break;
                case "Sw_GrdPwr": SetF("GrdPwr", !F("GrdPwr")); break;

                // ---- fuel ----
                case "Sw_FuelDump": SetF("Dump", !F("Dump")); break;
                case "Sw_FuelBal": SetF("Bal", !F("Bal")); break;
                case "Sw_BoilOff":
                {
                    bool on = !Get(_on, "Sw_BoilOff", false);
                    foreach (Part p in V.parts)
                        foreach (PartModule pm in p.Modules)
                            if (pm.moduleName == "ModuleCryoTank") Invoke(pm, on ? "Enable" : "Disable");
                    break;
                }

                // ---- engines ----
                case "Sw_Mode":
                    ToggleCycles("OVH_MODE");
                    break;
                case "Sw_Afterburn":
                {
                    bool wet = !Get(_on, "Sw_Afterburn", false);
                    foreach (Part p in V.parts)
                        foreach (var mm in p.FindModulesImplementing<MultiModeEngine>())
                            if (IsWetDry(mm) && IsWetMode(mm) != wet) mm.ModeEvent();
                    break;
                }
                case "Sw_Intk":
                {
                    bool open = !Get(_on, "Sw_Intk", false);
                    foreach (Part p in V.parts) foreach (var it in p.FindModulesImplementing<ModuleResourceIntake>()) it.intakeEnabled = open;
                    break;
                }
                case "Sw_Ign":
                {
                    StartSelected(KnobIndex("Knob_Ign"));
                    break;
                }
                case "Sw_ThrLim":
                {
                    bool lim = !Get(_on, "Sw_ThrLim", false);
                    foreach (Part p in V.parts) foreach (var e in p.FindModulesImplementing<ModuleEngines>()) e.thrustPercentage = lim ? 70f : 100f;
                    break;
                }
                case "Sw_RevArm":
                {
                    bool rev = !Get(_on, "Sw_RevArm", false);
                    foreach (Part p in V.parts)
                    {
                        if (p.FindModuleImplementing<ModuleEngines>() == null) continue;
                        foreach (var an in p.FindModulesImplementing<ModuleAnimateGeneric>())
                            if (!string.IsNullOrEmpty(an.animationName) && an.animationName.ToLowerInvariant().Contains("revers") && (an.Progress > 0.5f) != rev)
                                an.Toggle();
                    }
                    break;
                }
                case "Sw_StgArm": S.StageArmed = !S.StageArmed; break;
                case "Sw_Jett":
                    foreach (Part p in V.parts)
                    {
                        if (p.FindModuleImplementing<ModuleEngines>() == null) continue;
                        foreach (var j in p.FindModulesImplementing<ModuleJettison>())
                            if (!j.isJettisoned) j.JettisonAction(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate));
                    }
                    break;

                // ---- RCS / SAS ----
                case "Sw_Rcs": V.ActionGroups.ToggleGroup(KSPActionGroup.RCS); break;
                case "Sw_Prec": if (FlightInputHandler.fetch != null) FlightInputHandler.fetch.precisionMode = !FlightInputHandler.fetch.precisionMode; break;
                case "Sw_OvhSas": S.Entry.ToggleSas(); break;
                case "Sw_Vern":
                {
                    bool vern = !F("Vern");
                    SetF("Vern", vern);
                    foreach (var r in _rcsPrimary) r.rcsEnabled = !vern;
                    foreach (var r in _rcsVern) r.rcsEnabled = true;
                    break;
                }
                case "Sw_RwAll":
                {
                    bool on = !Get(_on, "Sw_RwAll", false);
                    foreach (Part p in V.parts)
                        foreach (var w in p.FindModulesImplementing<ModuleReactionWheel>())
                            if (w.wheelState != ModuleReactionWheel.WheelState.Broken && (w.wheelState == ModuleReactionWheel.WheelState.Active) != on) w.OnToggle();
                    break;
                }
                case "Sw_RcsFwd":
                {
                    bool on = !_rcsFwd.Exists(r => r.rcsEnabled);
                    foreach (var r in _rcsFwd) r.rcsEnabled = on;
                    break;
                }
                case "Sw_RcsRotP": RcsAxis(r => r.enablePitch, (r, v) => r.enablePitch = v); break;
                case "Sw_RcsRotY": RcsAxis(r => r.enableYaw, (r, v) => r.enableYaw = v); break;
                case "Sw_RcsRotR": RcsAxis(r => r.enableRoll, (r, v) => r.enableRoll = v); break;
                case "Sw_RcsTrnX": RcsAxis(r => r.enableX, (r, v) => r.enableX = v); break;
                case "Sw_RcsTrnY": RcsAxis(r => r.enableY, (r, v) => r.enableY = v); break;
                case "Sw_RcsTrnZ": RcsAxis(r => r.enableZ, (r, v) => r.enableZ = v); break;
                case "Btn_OvhKillRot":
                    V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                    if (V.Autopilot != null) V.Autopilot.SetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
                    break;
                case "Btn_OvhTgtAln":
                    V.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                    if (V.Autopilot != null && V.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.Target)) V.Autopilot.SetMode(VesselAutopilot.AutopilotMode.Target);
                    break;
                case "Btn_OvhCtrlPrt": SelectedPort()?.MakeReferenceTransform(); break;

                // ---- thermal ----
                case "Sw_Rad":
                {
                    bool ext = !Get(_on, "Sw_Rad", false);
                    foreach (Part p in V.parts) foreach (var dr in p.FindModulesImplementing<ModuleDeployableRadiator>()) { if (ext) dr.Extend(); else dr.Retract(); }
                    break;
                }
                case "Sw_RadAct":
                {
                    bool on = !Get(_on, "Sw_RadAct", false);
                    foreach (Part p in V.parts) foreach (var ar in p.FindModulesImplementing<ModuleActiveRadiator>()) { if (on) ar.Activate(); else ar.Shutdown(); }
                    break;
                }
                case "Sw_LoopA": case "Sw_LoopB":
                {
                    int li = id == "Sw_LoopA" ? 0 : 1;
                    if (li >= _loopIds.Count) break;
                    int loop = _loopIds[li];
                    bool on = !Get(_on, id, false);
                    foreach (Part p in V.parts)
                    {
                        PartModule sh = null;
                        foreach (PartModule pm in p.Modules) if (pm.moduleName == "ModuleSystemHeat") { sh = pm; break; }
                        if (sh == null || !(ReadField(sh, "currentLoopID") is int lid) || lid != loop) continue;
                        foreach (var ar in p.FindModulesImplementing<ModuleActiveRadiator>()) { if (on) ar.Activate(); else ar.Shutdown(); }
                    }
                    break;
                }
                case "Sw_HShld":
                    foreach (Part p in V.parts)
                        if (p.FindModuleImplementing<ModuleAblator>() != null && p.FindModuleImplementing<ModuleDecouple>() is ModuleDecouple dc && !dc.isDecoupled)
                            dc.Decouple();
                    break;

                // ---- cargo / dock / LSS ----
                case "Sw_Bay": S.ToggleCargoBays(); break;
                case "Sw_OvhDock":
                {
                    bool open = !Get(_on, "Sw_OvhDock", false);
                    foreach (Part p in V.parts)
                        foreach (var dn in p.FindModulesImplementing<ModuleDockingNode>())
                        {
                            var sh = DockShield(dn);
                            if (sh != null && (sh.Progress > 0.5f) != open) sh.Toggle();
                        }
                    break;
                }
                case "Sw_BayLit": ToggleGroup("BAY"); break;
                case "Sw_DockLit": ToggleGroup("DOCK"); break;
                case "Sw_BayCam": SetF("CamPwr", !F("CamPwr")); break;
                case "Sw_Lss": ToggleConverters(_lss, null); break;
                case "Sw_Scrub": ToggleConverters(_scrub, null); break;
                case "Sw_H2oRcl": ToggleConverters(_h2o, null); break;
                case "Sw_Vent": SetF("Vent", !F("Vent")); break;
                case "Sw_Airlock":
                {
                    bool ext = !Get(_on, "Sw_Airlock", false);
                    foreach (Part p in V.parts)
                        foreach (PartModule pm in p.Modules)
                            if (pm.moduleName == "RetractableLadder")
                            {
                                var ev = pm.Events[ext ? "Extend" : "Retract"];
                                if (ev != null && ev.active) ev.Invoke();
                            }
                    break;
                }

                // ---- comms / avionics ----
                case "Sw_Ant": ToggleAntennas(false); break;
                case "Sw_Relay": ToggleAntennas(true); break;
                case "Sw_Data": TransmitAll(); break;
                case "Sw_Sci":
                    foreach (Part p in V.parts)
                        foreach (var se in p.FindModulesImplementing<ModuleScienceExperiment>())
                            if (!se.Deployed && !se.Inoperable) se.DeployExperiment();
                    break;
                case "Sw_IlsPwr": SetF("IlsPwr", !F("IlsPwr")); break;
                case "Sw_HudPwr": SetF("HudPwr", !F("HudPwr")); break;
                case "Sw_TrajPwr": S.TrajectoriesEnabled = !S.TrajectoriesEnabled; break;
                case "Sw_MjBus":
                {
                    bool on = !Get(_on, "Sw_MjBus", false);
                    foreach (Part p in V.parts)
                        foreach (PartModule pm in p.Modules)
                            if (pm.moduleName == "MechJebCore") WriteField(pm, "running", on);
                    break;
                }
                case "Sw_FdrRec": SetF("Fdr", !F("Fdr")); if (!F("Fdr")) CloseFdr(); break;
                case "Sw_KosPwr":
                {
                    bool on = !Get(_on, "Sw_KosPwr", false);
                    foreach (Part p in V.parts)
                        foreach (PartModule pm in p.Modules)
                            if (pm.moduleName == "kOSProcessor")
                            {
                                object mode = ReadProp(pm, "ProcessorMode");
                                bool isOn = mode != null && mode.ToString() != "OFF";
                                if (isOn != on) Invoke(pm, "TogglePower");
                            }
                    break;
                }

                // ---- cockpit lighting ----
                case "Sw_DomeLt": case "Sw_Storm": case "Sw_MapL": case "Sw_MapR": case "Sw_ChartLt": case "Sw_EmerLt":
                case "Sw_MS1Read": case "Sw_MS2Read":
                    SetF(id, !F(id)); break;
                case "Sw_IndTest": S.LampTestActive = !S.LampTestActive; break;

                // ---- fire / emergency ----
                case "Btn_Eng1Fire": case "Btn_Eng2Fire": case "Btn_Eng3Fire":
                {
                    int g = id[7] - '1';
                    if (_engGroup[g].Count > 0) _extgArmed[g] = !_extgArmed[g];
                    break;
                }
                case "Sw_ExtgL": case "Sw_ExtgR": case "Sw_Extg3":
                {
                    int g = Array.IndexOf(ExtgIds, id);
                    string lk = Lk(g);
                    if (F(lk)) { SetF(lk, false); _extgArmed[g] = false; break; }   // reset lockout
                    if (!_extgArmed[g]) break;                                      // handle not pulled: no discharge
                    SetF(lk, true);
                    foreach (var e in _engGroup[g]) if (e.EngineIgnited) e.Shutdown();
                    break;
                }
                // ---- ROCKET ENG panel (captain's left console) ----
                case "Sw_RktMasterArm": RocketArmToggle(); break;
                case "Btn_Rkt1": case "Btn_Rkt2": case "Btn_Rkt3": RocketSelect(id[7] - '1'); break;
                case "Btn_RktThrustOnCover": RocketCover(!_rktCoverOpen); break;
                case "Btn_RktThrustOn": if (_rktCoverOpen) { RocketThrust(true); _rktCoverCloseAt = now + 1.0; } break;
                case "Btn_RktThrustOff": RocketThrust(false); break;
                case "Btn_Abort":
                    if (F("LesArm")) V.ActionGroups.SetGroup(KSPActionGroup.Abort, true);
                    break;
                case "Sw_LesArm": SetF("LesArm", !F("LesArm")); break;
                case "Sw_HornCut": SetF("HornCut", !F("HornCut")); if (F("HornCut")) { S.MasterWarnAck = true; S.MasterCautAck = true; } break;
                case "Btn_OvhWarn": AckFireWarn(); break;
                case "Btn_LampTest": S.LampTestActive = !S.LampTestActive; break;
                case "Btn_OvhtTest": _ovhtTestUntil = now + 3.0; break;
                case "Btn_StallTest": _stallTestUntil = now + 3.0; break;
            }
        }

        public bool StallTestActive => Planetarium.GetUniversalTime() < _stallTestUntil;

        private void ApplyAxes()
        {
            bool a = F("FltA"), b = F("FltB");
            foreach (Part p in V.parts)
                foreach (PartModule pm in p.Modules)
                {
                    if (pm is ModuleControlSurface cs && !(pm is ModuleAeroSurface))
                    {
                        cs.ignorePitch = !a; cs.ignoreRoll = !a; cs.ignoreYaw = !b;
                    }
                    else if (pm.moduleName == "FARControllableSurface")
                    {
                        RestoreOrZero(pm, "pitchaxis", a);
                        RestoreOrZero(pm, "rollaxis", a);
                        RestoreOrZero(pm, "yawaxis", b);
                    }
                }
        }

        private readonly Dictionary<string, float> _farAxisMemory = new Dictionary<string, float>();
        private void RestoreOrZero(PartModule pm, string field, bool on)
        {
            string key = pm.part.flightID + ":" + field;
            float cur = FloatField(pm, field);
            if (!on)
            {
                if (Mathf.Abs(cur) > 0.01f) _farAxisMemory[key] = cur;
                WriteField(pm, field, 0f);
            }
            else if (Mathf.Abs(cur) < 0.01f && _farAxisMemory.TryGetValue(key, out float v))
                WriteField(pm, field, v);
        }

        private static bool IsFarSpoiler(PartModule pm) =>
            pm.moduleName == "FARControllableSurface" && ReadField(pm, "isSpoiler") is bool spoiler && spoiler;

        private bool SampleSurfaces()
        {
            bool anySurf = false, available = false, deployed = false;
            foreach (Part p in V.parts)
                foreach (PartModule pm in p.Modules)
                {
                    if (pm is ModuleControlSurface || pm.moduleName == "FARControllableSurface") anySurf = true;
                    if (pm is ModuleAeroSurface stock) { available = true; deployed |= stock.deploy; }
                    else if (IsFarSpoiler(pm) && ReadField(pm, "brake") is bool brake)
                    {
                        available = true;
                        deployed |= brake;
                    }
                }
            Set("Sw_FltCtrlA", anySurf, F("FltA"));
            Set("Sw_FltCtrlB", anySurf, F("FltB"));
            Set("Sw_SpoilerArm", available, F("SplrArm"));
            Set("Sw_OvhAirbrk", available, deployed);
            _ann["AIRBRK_L"] = deployed;
            return deployed;
        }

        // A keyboard or action group command may have arrived since the last panel refresh.
        internal void ToggleAirbrakes()
        {
            if (V == null) return;
            Roll.Manual();
            if (F("SplrArm")) SetF("SplrArm", false);
            SetAirbrakes(!SampleSurfaces());
            SampleSurfaces();
        }

        private void SetAirbrakes(bool deploy)
        {
            foreach (Part p in V.parts)
                foreach (PartModule pm in p.Modules)
                {
                    if (pm is ModuleAeroSurface ab) ab.deploy = deploy;
                    else if (IsFarSpoiler(pm)) WriteField(pm, "brake", deploy);
                }
        }

        private static bool ConverterOn(List<BaseConverter> list, List<PartModule> odfc)
        {
            foreach (var c in list) if (c != null && c.IsActivated) return true;
            if (odfc != null) foreach (var m in odfc) if (m != null && ReadField(m, "fuelCellIsEnabled") is bool b && b) return true;
            return false;
        }

        internal bool FuelCellsActive => ConverterOn(_fc1, _odfc1) || ConverterOn(_fc2, _odfc2);

        internal void ToggleFuelCells()
        {
            if (V == null) return;
            if (_scanParts != V.parts.Count || (V.rootPart != null && V.rootPart.flightID != _scanRoot)) Rescan();
            bool enable = !FuelCellsActive;
            SetConverters(_fc1, _odfc1, enable);
            SetConverters(_fc2, _odfc2, enable);
            Refresh();
        }

        private void ToggleConverters(List<BaseConverter> list, List<PartModule> odfc)
            => SetConverters(list, odfc, !ConverterOn(list, odfc));

        private void SetConverters(List<BaseConverter> list, List<PartModule> odfc, bool on)
        {
            foreach (var c in list) { if (on) c.StartResourceConverter(); else c.StopResourceConverter(); }
            if (odfc != null) foreach (var m in odfc) WriteField(m, "fuelCellIsEnabled", on);
        }

        public bool EngineGroupIgnited(int g) => g >= 0 && g < 3 && _engGroup[g].Exists(e => SSAEngineControl.Lit(e));
        public bool EngineGroupPresent(int g) => g >= 0 && g < 3 && _engGroup[g].Count > 0;
        private static readonly string[] ExtgIds = { "Sw_ExtgL", "Sw_ExtgR", "Sw_Extg3" };

        // ======================================================================================
        //  ROCKET ENG panel: MASTER ARM (guarded), RKT 1/2/3 select, THRUST ON / THRUST OFF
        // ======================================================================================
        public bool RocketArmed { get { Load(); return F("RktArm"); } }
        public bool RocketPresent(int g) => g >= 0 && g < 3 && _rktGroup[g].Count > 0;
        public bool RocketSelected(int g) => RocketArmed && RocketPresent(g) && F("RktSel" + (g + 1));
        public bool RocketIgnited(int g) => g >= 0 && g < 3 && _rktGroup[g].Exists(e => SSAEngineControl.Lit(e));
        public bool RocketFailed(int g) => g >= 0 && g < 3 && _rktGroup[g].Exists(e => SSAEngineControl.Lit(e) && (e.flameout || !e.isOperational));
        public bool AnyRocketIgnited => RocketIgnited(0) || RocketIgnited(1) || RocketIgnited(2);

        // THRUST ON flip cover (smoked clear, hinged): not persisted - it always comes back closed.
        // Opened by clicking the cover; snaps shut 1 s after THRUST ON is pressed, and when MASTER ARM goes SAFE.
        private bool _rktCoverOpen;
        private double _rktCoverCloseAt;

        private void RocketCover(bool open)
        {
            _rktCoverOpen = open;
            _rktCoverCloseAt = 0;
            Set("Btn_RktThrustOnCover", true, open);
        }

        private void ShutdownRockets(int g)
        {
            foreach (var e in _rktGroup[g]) if (e.EngineIgnited && e.allowShutdown) e.Shutdown();
        }

        /// <summary>Guarded MASTER ARM: SAFE shuts every rocket down once and clears the selections.</summary>
        public void RocketArmToggle()
        {
            Load();
            bool arm = !F("RktArm");
            SetF("RktArm", arm);
            if (arm) return;
            RocketCover(false);
            for (int g = 0; g < 3; g++) { ShutdownRockets(g); SetF("RktSel" + (g + 1), false); }
        }

        /// <summary>RKT n: (de)select the group; deselecting a burning group shuts it down at once.</summary>
        public void RocketSelect(int g)
        {
            Load();
            if (!RocketArmed || !RocketPresent(g)) return;
            string f = "RktSel" + (g + 1);
            bool sel = !F(f);
            SetF(f, sel);
            if (!sel) ShutdownRockets(g);
        }

        /// <summary>THRUST ON ignites every selected group in the same frame (needs ARM);
        /// THRUST OFF stops all rockets and leaves MASTER ARM / selections as they are (works even in SAFE).</summary>
        public void RocketThrust(bool on)
        {
            Load();
            for (int g = 0; g < 3; g++)
            {
                if (!on) { ShutdownRockets(g); continue; }
                if (!RocketSelected(g)) continue;
                foreach (var e in _rktGroup[g]) SSAEngineControl.Start(e);
            }
        }

        private void RefreshRockets()
        {
            bool arm = F("RktArm"), present = RocketPresent(0) || RocketPresent(1) || RocketPresent(2);
            if (_rktCoverCloseAt > 0 && Planetarium.GetUniversalTime() >= _rktCoverCloseAt) RocketCover(false);
            Set("Sw_RktMasterArm", true, arm);
            Set("Btn_RktThrustOnCover", true, _rktCoverOpen);
            bool anySel = false, burning = AnyRocketIgnited;
            for (int g = 0; g < 3; g++)
            {
                bool failed = RocketFailed(g);
                anySel |= RocketSelected(g);
                // SEL (white) = on, FAIL (amber) = fault, IGN (green, ssa.Ann) = burning and healthy
                Set("Btn_Rkt" + (g + 1), RocketPresent(g), RocketSelected(g), failed);
                _ann["RKT" + (g + 1) + " IGN"] = RocketIgnited(g) && !failed;
            }
            // THRUST ON: READY (white) = armed + something selected + nothing burning; THRUST (green) = a rocket burns
            _ann["RKT READY"] = arm && anySel && !burning;
            Set("Btn_RktThrustOn", present, burning);
            // THRUST CUT: white while any rocket burns (also staged ones, works in SAFE)
            Set("Btn_RktThrustOff", present, burning);
        }

        private void RcsAxis(Func<ModuleRCS, bool> get, Action<ModuleRCS, bool> set)
        {
            bool any = false;
            foreach (Part p in V.parts) foreach (var r in p.FindModulesImplementing<ModuleRCS>()) if (get(r)) any = true;
            foreach (Part p in V.parts) foreach (var r in p.FindModulesImplementing<ModuleRCS>()) set(r, !any);
        }

        private void ToggleAntennas(bool relay)
        {
            bool target = !Get(_on, relay ? "Sw_Relay" : "Sw_Ant", false);
            foreach (Part p in V.parts)
            {
                var tx = p.FindModuleImplementing<ModuleDataTransmitter>();
                bool isRelay = tx != null && tx.antennaType == AntennaType.RELAY;
                if (isRelay != relay) continue;
                foreach (var da in p.FindModulesImplementing<ModuleDeployableAntenna>())
                {
                    if (target) da.Extend(); else da.Retract();
                }
            }
        }

        private void TransmitAll()
        {
            ModuleDataTransmitter best = null;
            foreach (Part p in V.parts)
                foreach (var tx in p.FindModulesImplementing<ModuleDataTransmitter>())
                    if (tx.CanTransmit() && !tx.IsBusy() && (best == null || tx.antennaPower > best.antennaPower)) best = tx;
            if (best == null) return;
            var all = new List<ScienceData>();
            var owners = new List<(IScienceDataContainer c, ScienceData d)>();
            foreach (Part p in V.parts)
                foreach (var sc in p.FindModulesImplementing<IScienceDataContainer>())
                    foreach (var d in sc.GetData()) { all.Add(d); owners.Add((sc, d)); }
            if (all.Count == 0) return;
            best.TransmitData(all);
            foreach (var o in owners) o.c.DumpData(o.d);
        }

        // ======================================================================================
        //  Centre post: chronograph strip + ISFD + eyes-up recovery plate
        // ======================================================================================
        private double _chrStart = -1, _chrAccum, _etStart = -1, _etAccum;
        private bool _clockUtc, _isfdApp, _isfdInHg;
        private double _isfdBrt = 0.9, _qnh = 1013.25;

        public void PostChr()
        {
            double now = Planetarium.GetUniversalTime();
            if (_chrStart >= 0) { _chrAccum += now - _chrStart; _chrStart = -1; }      // run -> stop
            else if (_chrAccum > 0) _chrAccum = 0;                                     // stop -> reset
            else _chrStart = now;                                                      // reset -> run
        }
        public void PostEt()
        {
            double now = Planetarium.GetUniversalTime();
            if (_etStart >= 0) { _etAccum += now - _etStart; _etStart = -1; } else _etStart = now;
        }
        public void PostReset() { _chrStart = -1; _chrAccum = 0; _etStart = -1; _etAccum = 0; }
        public void PostMode() { _clockUtc = !_clockUtc; }

        private static string Hms(double s)
        {
            if (s < 0) s = 0;
            long t = (long)s;
            return string.Format("{0:00}:{1:00}:{2:00}", t / 3600, (t / 60) % 60, t % 60);
        }

        public string ChronoLine(int row = 0)
        {
            if (V == null) return "";
            double now = Planetarium.GetUniversalTime();
            string clock = _clockUtc ? "UT  " + KSPUtil.PrintDateCompact(now, true) : "MET " + Hms(V.missionTime);
            double chr = _chrAccum + (_chrStart >= 0 ? now - _chrStart : 0);
            double et = _etAccum + (_etStart >= 0 ? now - _etStart : 0);
            // With the ET reset and a manoeuvre node planned, the ET window counts down to ignition (TIG = node time
            // minus the time to burn half the node delta-v with the engines currently lit). Starting the ET clock
            // takes the window back to elapsed time.
            string etField = "ET  " + Hms(et);
            if (_etStart < 0 && _etAccum <= 0)
            {
                double tig = NextTig(now);
                if (!double.IsNaN(tig))
                    etField = (tig >= now ? "TIG-" : "TIG+") + Hms(Math.Abs(tig - now));
            }
            if (row == 2) return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0,-24} G {1,4:0.0}",
                _clockUtc ? "UT  " + Hms(now) : clock, S.GForce);
            if (row == 3) return "CHR " + Hms(chr) + "   " + etField;
            return string.Format("{0,-24} CHR {1}  {2,-12} G {3,4:0.0}", clock, Hms(chr), etField, S.GForce);
        }

        /// <summary>UT of ignition for the next manoeuvre node, or NaN when no node is planned.</summary>
        internal double NextTigUt(double now) => V == null ? double.NaN : NextTig(now);

        private double NextTig(double now)
        {
            var solver = V.patchedConicSolver;
            if (solver == null || solver.maneuverNodes.Count == 0) return double.NaN;
            var node = solver.maneuverNodes[0];
            S.Deck.Update(S);
            if(S.Efb.Setup.Rcs) return node.UT;
            double dv = node.GetBurnVector(V.orbit).magnitude;
            double thrust = 0, flow = 0;                                     // kN, t/s
            double atm = V.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres;
            foreach (Part p in V.parts)
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                {
                    if (!SSAEngineControl.Lit(e) || e.flameout || !e.isOperational) continue;
                    double f = e.maxThrust * e.thrustPercentage * 0.01;
                    double isp = e.atmosphereCurve.Evaluate((float)atm);
                    if (f <= 0 || isp <= 0) continue;
                    thrust += f;
                    flow += f / (isp * PhysicsGlobals.GravitationalAcceleration);
                }
            if (thrust <= 0 || flow <= 0 || dv <= 0) return node.UT;
            double ve = thrust / flow;                                       // m/s
            double halfBurn = V.GetTotalMass() / flow * (1.0 - Math.Exp(-dv * 0.5 / ve));
            return node.UT - halfBurn;
        }

        public void IsfdToggleApp() { _isfdApp = !_isfdApp; }
        public bool IsfdApp => _isfdApp;
        public void IsfdToggleHp() { _isfdInHg = !_isfdInHg; }
        public double IsfdBrightness(double d) { _isfdBrt = Math.Max(0.2, Math.Min(1.0, _isfdBrt + d)); return _isfdBrt; }
        public double IsfdBrt => Powered ? _isfdBrt : 0;
        public void IsfdBaroStep(double dir) { _qnh = Math.Max(940, Math.Min(1060, _qnh + Math.Sign(dir))); }
        public void IsfdBaroStd() { _qnh = 1013.25; }
        /// <summary>Barometric altitude (m): ASL corrected for the selected QNH (~8.43 m per hPa).</summary>
        public double IsfdAltitude => V == null ? 0 : V.altitude + (_qnh - 1013.25) * 8.43;
        public string IsfdBaroText()
        {
            if (Math.Abs(_qnh - 1013.25) < 0.01) return "STD";
            return _isfdInHg ? string.Format("{0:0.00}IN", _qnh * 0.02953) : string.Format("{0:0}HPA", _qnh);
        }
        public bool PoweredBus => Powered;

        public void OnDestroy()
        {
            S.Deck.ReleaseRadio();
            RestoreFlapAngles(persist: false);   // keep flapState: the vessel may be saved after this scene teardown
            if (_yawHooked && _yawVessel != null) _yawVessel.OnFlyByWire -= YawDamperFbw;
            _yawHooked = false;
            DestroySpace();
            CloseFdr();
        }
    }
}
