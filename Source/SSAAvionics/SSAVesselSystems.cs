using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    public sealed class AdaptiveResourceSlot
    {
        public string ResourceName;
        public string ShortLabel;
        public int ColorType; // 0=cyan(LF/OX), 1=green(LH2/LCH4), 2=purple(Fusion), 3=white(Mono), 4=yellow(EC/MJ), 5=orange(Heat), 6=teal(LSS)
        public double Amount;
        public double MaxAmount;
        public double Fraction => MaxAmount > 1e-6 ? Math.Max(0.0, Math.Min(1.0, Amount / MaxAmount)) : 0.0;
    }

    /// <summary>
    /// Complete per-vessel avionics state: dynamic craft resource scanner, FAR/Stock aero & thermal,
    /// Trajectories impact reader, 6-DOF docking overlay telemetry, real overhead/pedestal systems,
    /// CAS warning/caution/advisory engine, and Boeing 737 SSA-AFDS executive controller.
    /// </summary>
    public sealed partial class SSAVesselState
    {
        public readonly Vessel Vessel;
        internal readonly SSALandingSensors LandingSensors = new SSALandingSensors();
        public readonly SSARunwayGuidance Runway = new SSARunwayGuidance();
        internal readonly SSAEntryController Entry;
        public readonly SSAAfdsController Afds = new SSAAfdsController();
        public readonly SSAFmc Fmc;
        public readonly SSAOverhead Ovh;
        public readonly SSAAutobrake Autobrake;
        internal readonly SSAFlightDisplayState DisplayFlight = new SSAFlightDisplayState();
        internal readonly DeckControls Deck = new DeckControls();
        internal readonly SSASystemView Systems = new SSASystemView();
        internal readonly SSAEicasTelemetry DisplayEngines = new SSAEicasTelemetry();
        internal readonly SSACas DisplayCas = new SSACas();
        internal readonly SSALifeSupportDisplay LifeSupport = new SSALifeSupportDisplay();
        public readonly SSAEfbSystem Efb;
        public readonly SSAGpws Gpws;
        internal readonly double[] PfdBaroHpa = { 1013.25, 1013.25 };
        internal double BaroOffsetM(int side) => (PfdBaroHpa[side] - 1013.25) * 8.43;
        /// <summary>The cockpit part carrying the active MAS flight computer.</summary>
        public Part FcPart { get; private set; }
        public bool TrajectoriesAvailable => _trajImpactPos != null;
        /// <summary>Last Trajectories impact (body-fixed latitude / longitude on the current main body, seconds to impact).</summary>
        public bool TrajImpactValid { get; private set; }
        public double TrajImpactLat { get; private set; }
        public double TrajImpactLon { get; private set; }
        public double TrajImpactTime { get; private set; }
        public bool TrajectoriesEnabled
        {
            get
            {
                try { return _trajAlwaysUpdate != null && (bool)_trajAlwaysUpdate.GetValue(null, null); } catch { return false; }
            }
            set
            {
                _trajWanted = value;
                try { _trajAlwaysUpdate?.SetValue(null, value, null); } catch { }
            }
        }
        private bool _trajWanted = true;

        // Dynamic Adaptive Resource Slots (works on ANY current or future craft)
        private static readonly (string Name, string Label, int Color)[] KnownResources =
        {
            ("LiquidFuel", "LF", 0),
            ("Oxidizer", "OX", 0),
            ("LqdHydrogen", "LH2", 1),
            ("LqdMethane", "CH4", 1),
            ("FusionPellets", "FUS", 2),
            ("MonoPropellant", "MONO", 3),
            ("XenonGas", "XE", 3),
            ("ElectricCharge", "EC", 4),
            ("Megajoules", "MW", 4),
            ("WasteHeat", "HEAT", 5),
            ("Food", "FOOD", 6),
            ("Water", "H2O", 6),
            ("Oxygen", "O2", 6),
            ("IntakeAir", "AIR", 0),
            ("IntakeAtm", "ATM", 0)
        };
        public readonly List<AdaptiveResourceSlot> ActiveResources = new List<AdaptiveResourceSlot>();
        private int _lastPartCount = -1;

        // Aero & Thermal telemetry
        public double RadarAltM { get; private set; }
        public double AoADeg { get; private set; }
        public double SideslipDeg { get; private set; }
        public double IasMs { get; private set; }
        public double EasMs { get; private set; }
        public double Mach { get; private set; }
        public double DynPressKpa { get; private set; }
        public double LiftToDrag { get; private set; }
        public double StallFraction { get; private set; }
        internal bool FarSample { get; private set; }
        // Stall alerting is subsonic only: high-AoA hypersonic entry is normal flight, not a stall.
        public bool StallWarning => StallFraction > 0.72 && DynPressKpa > 0.5 && Mach < 1.0 && !Vessel.Landed && !Vessel.Splashed;
        internal readonly SSAThermalSurvey Heat = new SSAThermalSurvey();
        public double PeakSkinHeatFrac { get; private set; }
        public double PeakIntHeatFrac { get; private set; }
        public double GForce { get; private set; }

        // Propulsion & Aircraft States
        public double TotalThrustPct { get; private set; }
        public double CurrentTwr { get; private set; }
        public string EngineModeLabel { get; private set; } = "STBY";
        public bool EnginesActive { get; private set; }
        public bool GimbalLocked { get; private set; }
        public bool RadiatorsDeployed { get; private set; }
        public bool CargoBaysOpen { get; private set; }
        public bool AntennasDeployed { get; private set; }
        public bool SolarDeployed { get; private set; }
        public bool FuelCellsActive => Ovh.FuelCellsActive;
        public bool AirbrakesDeployed => Ovh.TogglePos("Sw_OvhAirbrk");
        public bool ChutesArmedOrDeployed => Ovh.AnyChute;
        public bool StageArmed { get; set; }
        public bool LampTestActive { get; set; }
        public bool MasterWarnAck { get => !HasMasterWarn; set { if (value) { DisplayCas.Acknowledge(SSACasLevel.Warning); Gpws?.AckApDisconnect(); } } }
        public bool MasterCautAck { get => !HasMasterCaut; set { if (value) DisplayCas.Acknowledge(SSACasLevel.Caution); } }

        // Cockpit lighting dimmer controls (0..1)
        public double DimPanel { get; set; } = 0.80;
        public double DimFlood { get; set; } = 0.55;
        public double DimAft { get; set; } = 0.0;        // white work light of the aft station: on demand, it shows in the windows
        public double DimMid { get; set; } = 0.50;
        public double HudBrightness { get; set; } = 0.90;
        /// <summary>ND range steps (km), Boeing-style doubling. Index <see cref="NdGlobalIndex"/> (one past the table) is
        /// GLOBAL: range = pi * body radius (the whole planet, antipode on the outer circle). In the ND space views the
        /// GLOBAL position is AUTO zoom and the km steps are manual true-scale zoom.</summary>
        public static readonly double[] NdRangesKm = { 5, 10, 20, 40, 80, 160, 320, 640 };
        public const int NdGlobalIndex = 8;
        /// <summary>Per-side ND range (index into NdRangesKm, or NdGlobalIndex), 0 = captain, 1 = F/O.</summary>
        public readonly int[] NdRangeIdx = { 2, 2 };
        /// <summary>Per-side ND softkeys: F1 VIEW (0 AUTO, 1 NAV, 2 ORB, 3 TRACK), F2 BODY (flightGlobalsIndex, -1 = AUTO).</summary>
        public readonly int[] NdView = { 0, 0 };
        public readonly int[] NdBody = { -1, -1 };
        /// <summary>Per-side EFIS map keys (SSANdOverlay bits: STA 1, WPT 2, ARPT 4, DATA 8, POS 16).</summary>
        public readonly int[] NdOverlays = { 0, 0 };
        public readonly bool[] NdTerr = new bool[2];
        internal readonly SSANdWeather[] NdWx = { new SSANdWeather(), new SSANdWeather() };
        internal readonly SSAWxSource WxSource = new SSAWxSource();
        public readonly bool[] NdVsd = new bool[2];
        /// <summary>Per-side LEGS STEP index in the displayed route. Count denotes the destination, -1 follows ACT.</summary>
        public readonly int[] NdPlnCentre = { -1, -1 };
        /// <summary>Per-side automatic ND view bookkeeping, shared by every ND module instance of that side
        /// (last resolved view, -1 = none yet; boxed-tag expiry; nav range saved on the auto NAV -> space switch).</summary>
        public readonly int[] NdLastView = { -1, -1 };
        public readonly double[] NdBoxUntil = { 0, 0 };
        public readonly int[] NdSavedNavRange = { -1, -1 };
        /// <summary>Range in km for a range index on the current body (GLOBAL = pi * radius).</summary>
        public double NdRangeKmFor(int index) =>
            index >= NdGlobalIndex ? Math.PI * (Vessel != null && Vessel.mainBody != null ? Vessel.mainBody.Radius : 600000) / 1000 : NdRangesKm[Math.Max(0, index)];
        public int NdRangeIndex { get => NdRangeIdx[0]; set => NdRangeIdx[0] = value; }
        /// <summary>EFIS per side: MODE 0 APP / 1 VOR / 2 MAP / 3 PLN, CTR, minimums reference + value (m).</summary>
        public readonly int[] EfisMode = { 2, 2 };
        public readonly bool[] EfisCtr = { false, false };
        public readonly bool[] MinsBaro = { false, false };
        public readonly double[] MinsM = { 60, 60 };
        /// <summary>HUD per side: brightness 0.1..1, stow command (true = stowed) and when it last changed.</summary>
        public readonly double[] HudBrt = { 0.9, 0.9 };
        public readonly bool[] HudStowed = { false, false };
        public readonly double[] HudStowChanged = { -10, -10 };
        /// <summary>HUD mode per side (S4): 0 AUTO, 1 ATM, 2 ORB, 3 DCLT; real time of the last change (5 s mode box).</summary>
        public readonly int[] HudModeSide = { 0, 0 };
        public readonly float[] HudModeChanged = { -10f, -10f };
        /// <summary>ND renderer CPU cost (ms), averaged / worst over the last 2 s; written by SSANdDisplay.</summary>
        public double NdRenderMsAvg { get; set; }
        public double NdRenderMsMax { get; set; }
        public int NavRadioPreset { get; set; } = 0;
        public string CduScratchpad { get; set; } = "";

        // Unified 6-DOF Docking Telemetry
        public bool DockHasTarget { get; private set; }
        public bool DockOverlay { get; set; } = true;
        public double DockDistZ { get; private set; }
        public double DockVelZ { get; private set; }
        public double DockOffsetX { get; private set; }
        public double DockOffsetY { get; private set; }
        public double DockVelX { get; private set; }
        public double DockVelY { get; private set; }
        public double DockPitchErrDeg { get; private set; }
        public double DockYawErrDeg { get; private set; }
        public double DockRollErrDeg { get; private set; }
        public string DockRefName { get; private set; } = "NO DOCK PORT";
        public string DockTargetName { get; private set; } = "NO TARGET";
        private int _targetPortCursor;

        // Compatibility interface for existing MAS proxy callers.
        public readonly List<(int Severity, string Message)> CasAlerts = new List<(int, string)>(); // 2=WARN(red), 1=CAUT(amber), 0=ADV(green/cyan)
        public bool HasMasterWarn => LampTestActive || DisplayCas.Unacknowledged(SSACasLevel.Warning);
        public bool HasMasterCaut => LampTestActive || DisplayCas.Unacknowledged(SSACasLevel.Caution);

        // Optional Mod Reflection Bridges (FAR + Trajectories)
        private static bool _optModsChecked;
        private static MethodInfo _farAoA, _farSideslip, _farEas, _farDynP, _farLd, _farStall;
        private static MethodInfo _trajImpactPos, _trajImpactTime;
        private static PropertyInfo _trajAlwaysUpdate;

        private int _tickCounter;
        private float _lastFixedTime = -1f;

        public SSAVesselState(Vessel vessel)
        {
            Vessel = vessel;
            Entry = new SSAEntryController(this);
            Ovh = new SSAOverhead(this);
            Autobrake = new SSAAutobrake(vessel);
            Fmc = new SSAFmc(this);
            Efb = new SSAEfbSystem(this);
            Gpws = new SSAGpws(this);
            Gpws.Aural.MixRadio = Deck.MixRadio;
            Gpws.Aural.ReleaseRadio = Deck.ReleaseRadio;
            EnsureOptionalModReflection();
            RescanResources();
        }

        private static void EnsureOptionalModReflection()
        {
            if (_optModsChecked) return;
            _optModsChecked = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string name = asm.GetName().Name;
                    if (name == "FerramAerospaceResearch")
                    {
                        Type farApi = asm.GetType("FerramAerospaceResearch.FARAPI");
                        if (farApi != null)
                        {
                            _farAoA = farApi.GetMethod("ActiveVesselAoA", BindingFlags.Public | BindingFlags.Static);
                            _farSideslip = farApi.GetMethod("ActiveVesselSideslip", BindingFlags.Public | BindingFlags.Static);
                            _farEas = farApi.GetMethod("ActiveVesselEAS", BindingFlags.Public | BindingFlags.Static);
                            _farDynP = farApi.GetMethod("ActiveVesselDynPres", BindingFlags.Public | BindingFlags.Static);
                            _farLd = farApi.GetMethod("ActiveVesselLiftCoeff", BindingFlags.Public | BindingFlags.Static);
                            _farStall = farApi.GetMethod("ActiveVesselStallFrac", BindingFlags.Public | BindingFlags.Static);
                        }
                    }
                    else if (name == "Trajectories")
                    {
                        Type trApi = asm.GetType("Trajectories.API");
                        if (trApi != null)
                        {
                            _trajImpactPos = trApi.GetMethod("GetImpactPosition", BindingFlags.Public | BindingFlags.Static);
                            _trajImpactTime = trApi.GetMethod("GetTimeTillImpact", BindingFlags.Public | BindingFlags.Static);
                            _trajAlwaysUpdate = trApi.GetProperty("AlwaysUpdate", BindingFlags.Public | BindingFlags.Static);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] Optional mod reflection warning: " + ex.Message);
            }
        }

        public void StepFixedUpdate(PartModule masFc)
        {
            if (Vessel == null) return;
            // Guard against multiple MASFlightComputer modules on one vessel double-stepping
            if (Mathf.Approximately(_lastFixedTime, Time.fixedTime)) return;
            _lastFixedTime = Time.fixedTime;
            _tickCounter++;
            if (masFc != null) FcPart = masFc.part;

            UpdateAeroAndThermal();

            // Trajectories impact query (throttled to 5 Hz to stay ultra-light)
            bool trajValid = false;
            double trajLat = 0, trajLon = 0, trajTime = 0;
            if ((_tickCounter % 10) == 0 || Runway.TrajValid || TrajImpactValid)
            {
                QueryTrajectories(out trajValid, out trajLat, out trajLon, out trajTime);
                TrajImpactValid = trajValid;
                TrajImpactLat = trajLat;
                TrajImpactLon = trajLon;
                TrajImpactTime = trajTime;
            }
            else
                trajValid = Runway.TrajValid;

            // ILS receiver powered from the overhead NAV panel
            LandingSensors.Prepare(this);
            if (Ovh.IlsPower) Runway.Update(Vessel, trajValid, trajLat, trajLon, trajTime);
            else Runway.Update(null, false, 0, 0, 0);
            Fmc.ObserveTrack(Vessel, SSAAfdsController.GroundTrack(Vessel),
                Afds.RollMode == AfdsRollMode.Lnav && !Afds.OrbMode, Afds.PlanningBankDeg);
            Fmc.Update();
            Efb.MechJeb.Poll();
            Ovh.SampleEngines();
            Entry.FixedStep();
            Afds.FlightStep(this);
            if (Fmc.ReturnLogging && _tickCounter % 500 == 0 && Vessel == FlightGlobals.ActiveVessel)
            {
                string sample = Fmc.ReturnSample(Planetarium.GetUniversalTime(), Afds.CommandedCourseDeg);
                if (sample != null) Debug.Log(sample);
            }
            UpdateDocking();

            DisplayFlight.Update(this);
            Ovh.FixedStep(_tickCounter);

            // Resource & part-state scan at 5 Hz (every 10 physics ticks)
            if ((_tickCounter % 10) == 1 || Vessel.parts.Count != _lastPartCount)
            {
                UpdateResourcesAndSystems();
                DisplayEngines.Update(this);
                LifeSupport.Sample(Vessel);
                Deck.Restore(this);
                Ovh.ExternalScan();
                DisplayCas.Update(this);
            }

            // docking, undocking and reloads bring in other parts without a change of camera
            if (_tickCounter % 50 == 5)
            {
                SSAWindowCut.Refresh();
                SSAAvionicsBootstrap.RefreshCabinView();
            }
            Autobrake.Step(FcPart != null ? FcPart.transform : Vessel.ReferenceTransform);
            try { Efb.FixedStep(); }
            catch (Exception ex) { Debug.LogWarning("[SSAAvionics] EFB step: " + ex.Message); }
            try {
                Gpws.FixedStep();
                Gpws.Aural.RememberEmergencyMix(Ovh.HornCut, AirframeBreakup && StructureWarning);
            }
            catch (Exception ex) { Debug.LogWarning("[SSAAvionics] GPWS step: " + ex.Message); }
        }

        private void UpdateAeroAndThermal()
        {
            RadarAltM = Math.Max(0.0, Vessel.radarAltitude);
            Mach = Vessel.mach;
            GForce = Vessel.geeForce;
            DynPressKpa = Vessel.dynamicPressurekPa;

            // Default stock fallback
            Vector3d srfVel = Vessel.srf_velocity;
            double spd = srfVel.magnitude;
            IasMs = spd * Math.Sqrt(Math.Max(0.0, Vessel.atmDensity / 1.225));
            EasMs = IasMs;

            if (spd > 2.0)
            {
                Vector3d vDir = srfVel / spd;
                Vector3d fwd = Vessel.ReferenceTransform.up;
                Vector3d up = -Vessel.ReferenceTransform.forward;
                Vector3d right = Vessel.ReferenceTransform.right;
                AoADeg = Math.Atan2(-Vector3d.Dot(vDir, up), Vector3d.Dot(vDir, fwd)) * 180.0 / Math.PI;
                SideslipDeg = Math.Asin(Mathf.Clamp((float)Vector3d.Dot(vDir, right), -1f, 1f)) * 180.0 / Math.PI;
            }
            else
            {
                AoADeg = 0;
                SideslipDeg = 0;
            }
            StallFraction = Math.Max(0.0, Math.Min(1.0, (Math.Abs(AoADeg) - 18.0) / 14.0));

            // Upgrade with FAR precision when available
            FarSample = false;
            if (_farAoA != null)
            {
                try
                {
                    AoADeg = Convert.ToDouble(_farAoA.Invoke(null, null));
                    if (_farSideslip != null) SideslipDeg = Convert.ToDouble(_farSideslip.Invoke(null, null));
                    if (_farEas != null) EasMs = IasMs = Convert.ToDouble(_farEas.Invoke(null, null));
                    if (_farDynP != null) DynPressKpa = Convert.ToDouble(_farDynP.Invoke(null, null));
                    if (_farStall != null) StallFraction = Convert.ToDouble(_farStall.Invoke(null, null));
                    FarSample = _farSideslip != null && _farEas != null && _farDynP != null && _farStall != null && DynPressKpa > 0;
                }
                catch { /* Keep stock fallback */ }
            }

            Heat.Sample(Vessel);
            PeakSkinHeatFrac = Heat.Skin.Fraction;
            PeakIntHeatFrac = Heat.Core.Fraction;
        }

        private void QueryTrajectories(out bool valid, out double lat, out double lon, out double timeSec)
        {
            valid = false;
            lat = lon = timeSec = 0;
            if (_trajImpactPos == null || Vessel.mainBody == null) return;
            try
            {
                if (!_trajWanted) return;
                if (_trajAlwaysUpdate != null && !(bool)_trajAlwaysUpdate.GetValue(null, null))
                    _trajAlwaysUpdate.SetValue(null, true, null);

                object posObj = _trajImpactPos.Invoke(null, null);
                if (posObj is Vector3 relPos && relPos.sqrMagnitude > 1f)
                {
                    Vector3d worldPos = Vessel.mainBody.position + (Vector3d)relPos;
                    lat = Vessel.mainBody.GetLatitude(worldPos);
                    lon = Vessel.mainBody.GetLongitude(worldPos);
                    valid = true;
                    if (_trajImpactTime != null)
                    {
                        object tObj = _trajImpactTime.Invoke(null, null);
                        if (tObj is double t) timeSec = Math.Max(0.0, t);
                    }
                }
            }
            catch { valid = false; }
        }

        private static string ToAsciiLabel(string raw, string fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            var chars = new char[raw.Length];
            int n = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c >= 32 && c <= 126) chars[n++] = char.ToUpperInvariant(c);
            }
            string clean = new string(chars, 0, n).Trim();
            return clean.Length >= 2 ? (clean.Length > 18 ? clean.Substring(0, 18) : clean) : fallback;
        }

        private void UpdateDocking()
        {
            ModuleDockingNode refNode = FindActiveDockingNode();
            DockRefName = refNode != null ? ToAsciiLabel(refNode.part.partInfo?.name, "DOCK PORT") : "NO DOCK PORT";

            ITargetable tgt = Vessel.targetObject;
            if (tgt == null)
            {
                DockHasTarget = false;
                DockTargetName = "NO TARGET";
                DockDistZ = DockVelZ = DockOffsetX = DockOffsetY = DockVelX = DockVelY = 0;
                DockPitchErrDeg = DockYawErrDeg = DockRollErrDeg = 0;
                return;
            }

            DockHasTarget = true;
            DockTargetName = ToAsciiLabel(tgt.GetDisplayName() ?? tgt.GetName(), "TARGET PORT");

            Transform refTf = refNode != null ? refNode.nodeTransform : Vessel.ReferenceTransform;
            Transform tgtTf = tgt.GetTransform();
            if (refTf == null || tgtTf == null) return;

            // Relative position of target expressed in reference docking port frame
            // KSP ModuleDockingNode nodeTransform: +Z is port outward normal, +Y is port up, +X is port right
            Vector3 relWorld = tgtTf.position - refTf.position;
            Vector3 relLocal = refTf.InverseTransformDirection(relWorld);
            DockOffsetX = relLocal.x;
            DockOffsetY = relLocal.y;
            DockDistZ = relLocal.z;

            Vector3 relVelWorld = (Vector3)(Vessel.obt_velocity - tgt.GetObtVelocity());
            Vector3 relVelLocal = refTf.InverseTransformDirection(relVelWorld);
            DockVelX = relVelLocal.x;
            DockVelY = relVelLocal.y;
            DockVelZ = -relVelLocal.z; // negative = closing toward target

            // Alignment angles when target is a docking port (target port normal points opposite to ours)
            Vector3 tgtNormalInRef = refTf.InverseTransformDirection(-tgtTf.forward);
            DockYawErrDeg = Math.Atan2(tgtNormalInRef.x, Math.Max(0.001f, tgtNormalInRef.z)) * 180.0 / Math.PI;
            DockPitchErrDeg = Math.Atan2(tgtNormalInRef.y, Math.Max(0.001f, tgtNormalInRef.z)) * 180.0 / Math.PI;

            Vector3 tgtUpInRef = refTf.InverseTransformDirection(tgtTf.up);
            DockRollErrDeg = Math.Atan2(tgtUpInRef.x, tgtUpInRef.y) * 180.0 / Math.PI;
        }

        public ModuleDockingNode FindActiveDockingNode()
        {
            if (Vessel == null) return null;
            Part refPart = Vessel.GetReferenceTransformPart();
            if (refPart != null)
            {
                var refDock = refPart.FindModuleImplementing<ModuleDockingNode>();
                if (refDock != null) return refDock;
            }
            return Vessel.FindPartModuleImplementing<ModuleDockingNode>();
        }

        private void RescanResources()
        {
            ActiveResources.Clear();
            if (Vessel == null) return;
            _lastPartCount = Vessel.parts.Count;

            var totals = new Dictionary<string, (double amt, double max)>();
            for (int i = 0; i < Vessel.parts.Count; i++)
            {
                var resList = Vessel.parts[i].Resources;
                for (int r = 0; r < resList.Count; r++)
                {
                    PartResource pr = resList[r];
                    if (pr.maxAmount <= 1e-6) continue;
                    totals.TryGetValue(pr.resourceName, out var cur);
                    totals[pr.resourceName] = (cur.amt + pr.amount, cur.max + pr.maxAmount);
                }
            }

            for (int i = 0; i < KnownResources.Length && ActiveResources.Count < 8; i++)
            {
                var spec = KnownResources[i];
                if (totals.TryGetValue(spec.Name, out var val) && val.max > 1e-6)
                {
                    ActiveResources.Add(new AdaptiveResourceSlot
                    {
                        ResourceName = spec.Name,
                        ShortLabel = spec.Label,
                        ColorType = spec.Color,
                        Amount = val.amt,
                        MaxAmount = val.max
                    });
                }
            }
        }

        private void UpdateResourcesAndSystems()
        {
            if (Vessel.parts.Count != _lastPartCount) RescanResources();

            // Refresh resource totals for active slots
            for (int s = 0; s < ActiveResources.Count; s++)
            {
                ActiveResources[s].Amount = 0;
                ActiveResources[s].MaxAmount = 0;
            }

            double curThrust = 0, maxThrust = 0;
            bool engActive = false, gimbalLock = false, radOut = false, bayOpen = false, antOut = false, solarOut = false;
            string engMode = "OFF";

            for (int i = 0; i < Vessel.parts.Count; i++)
            {
                Part p = Vessel.parts[i];
                for (int r = 0; r < p.Resources.Count; r++)
                {
                    PartResource pr = p.Resources[r];
                    for (int s = 0; s < ActiveResources.Count; s++)
                    {
                        if (ActiveResources[s].ResourceName == pr.resourceName)
                        {
                            ActiveResources[s].Amount += pr.amount;
                            ActiveResources[s].MaxAmount += pr.maxAmount;
                            break;
                        }
                    }
                }

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule pm = p.Modules[m];
                    if (pm is ModuleEngines eng)
                    {
                        if (SSAEngineControl.Lit(eng) && eng.isOperational && !eng.flameout)
                        {
                            engActive = true;
                            curThrust += eng.finalThrust;
                            maxThrust += eng.maxThrust;
                        }
                    }
                    else if (pm is MultiModeEngine mme && SSAEngineControl.Cycle(mme))
                    {
                        string live = SSAEngineControl.Air(SSAEngineControl.Selected(mme)) ? "JET" : "RKT";
                        engMode = engMode == "OFF" || engMode == live ? live : "MIXED";
                    }
                    else if (pm is ModuleGimbal g)
                    {
                        if (g.gimbalLock) gimbalLock = true;
                    }
                    else if (pm is ModuleActiveRadiator rad)
                    {
                        if (rad.IsCooling) radOut = true;
                    }
                    else if (pm is ModuleCargoBay)
                    {
                        var anim = p.FindModuleImplementing<ModuleAnimateGeneric>();
                        if (anim != null && anim.Progress > 0.25f) bayOpen = true;
                    }
                    else if (pm is ModuleDeployableAntenna ant)
                    {
                        if (ant.deployState == ModuleDeployablePart.DeployState.EXTENDED) antOut = true;
                    }
                    else if (pm is ModuleDeployableSolarPanel sp)
                    {
                        if (sp.deployState == ModuleDeployablePart.DeployState.EXTENDED) solarOut = true;
                    }

                }
            }

            EnginesActive = engActive;
            GimbalLocked = gimbalLock;
            RadiatorsDeployed = radOut;
            CargoBaysOpen = bayOpen;
            AntennasDeployed = antOut;
            SolarDeployed = solarOut;

            if (engMode == "OFF") engMode = engActive ? "ACT" : "OFF";
            EngineModeLabel = engMode;

            TotalThrustPct = maxThrust > 1e-3 ? (curThrust / maxThrust) * 100.0 : 0.0;
            double grav = Vessel.mainBody != null ? Vessel.mainBody.GeeASL * 9.80665 : 9.80665;
            double weightKn = Math.Max(0.01, Vessel.GetTotalMass() * grav);
            CurrentTwr = curThrust / weightKn;
        }

        /// <summary>Fraction of any resource on the vessel (not limited to the display slots); -1 if absent.</summary>
        public double GetResourceFractionAny(string resourceName)
        {
            double a = 0, m = 0;
            for (int i = 0; i < Vessel.parts.Count; i++)
            {
                PartResource pr = Vessel.parts[i].Resources.Get(resourceName);
                if (pr != null) { a += pr.amount; m += pr.maxAmount; }
            }
            return m > 1e-9 ? a / m : -1.0;
        }

        public double GetResourceFraction(string resourceName)
        {
            for (int i = 0; i < ActiveResources.Count; i++)
                if (ActiveResources[i].ResourceName == resourceName)
                    return ActiveResources[i].Fraction;
            return -1.0;
        }

        // --- Real Aircraft Hardware Controls ---

        public void ToggleCargoBays()
        {
            bool targetOpen = !CargoBaysOpen;
            foreach (Part p in Vessel.parts)
            {
                if (p.FindModuleImplementing<ModuleCargoBay>() == null) continue;
                var anim = p.FindModuleImplementing<ModuleAnimateGeneric>();
                if (anim != null) anim.Toggle();
            }
        }

        public void ToggleRadiators()
        {
            bool enable = !RadiatorsDeployed;
            foreach (Part p in Vessel.parts)
            {
                foreach (var rad in p.FindModulesImplementing<ModuleActiveRadiator>())
                {
                    if (enable) rad.Activate();
                    else rad.Shutdown();
                }
                foreach (var dr in p.FindModulesImplementing<ModuleDeployableRadiator>())
                {
                    if (enable) dr.Extend();
                    else dr.Retract();
                }
            }
        }

        public void ToggleAntennas()
        {
            bool extend = !AntennasDeployed;
            foreach (Part p in Vessel.parts)
            {
                foreach (var ant in p.FindModulesImplementing<ModuleDeployableAntenna>())
                {
                    if (extend) ant.Extend();
                    else ant.Retract();
                }
            }
        }

        public void ToggleSolar()
        {
            bool extend = !SolarDeployed;
            foreach (Part p in Vessel.parts)
            {
                foreach (var sp in p.FindModulesImplementing<ModuleDeployableSolarPanel>())
                {
                    if (extend) sp.Extend();
                    else sp.Retract();
                }
            }
        }

        public void ToggleFuelCells() => Ovh.ToggleFuelCells();

        public void ToggleEngines()
        {
            if (Vessel != null) Ovh.ToggleLeverEngines();
        }

        public void ToggleEngineMode()
        {
            if (Vessel != null) Ovh.ToggleCycles("EICAS_MODE");
        }

        public void ToggleGimbalLock()
        {
            bool lockIt = !GimbalLocked;
            foreach (Part p in Vessel.parts)
            {
                foreach (var g in p.FindModulesImplementing<ModuleGimbal>())
                    g.gimbalLock = lockIt;
            }
        }

        // The pedestal, gear panel and overhead share both stock and FAR surfaces.
        public void ToggleAirbrakes() => Ovh.ToggleAirbrakes();

        public double DeployChutes() => Ovh.DeployDrag();

        public void TriggerStageIfArmed()
        {
            if (!StageArmed) return;
            KSP.UI.Screens.StageManager.ActivateNextStage();
            StageArmed = false;
        }

        public void ControlFromDockPort()
        {
            ModuleDockingNode node = Vessel.FindPartModuleImplementing<ModuleDockingNode>();
            if (node != null) node.MakeReferenceTransform();
        }

        public void CycleTargetDockPort()
        {
            if (Vessel.targetObject == null) return;
            Vessel tv = Vessel.targetObject.GetVessel();
            if (tv == null) return;
            var ports = tv.FindPartModulesImplementing<ModuleDockingNode>();
            if (ports == null || ports.Count == 0) return;
            _targetPortCursor = (_targetPortCursor + 1) % ports.Count;
            FlightGlobals.fetch.SetVesselTarget(ports[_targetPortCursor]);
        }

        public void UndockActivePort()
        {
            var node = FindActiveDockingNode();
            if (node != null && (node.state == "Docked (dockee)" || node.state == "Docked (docker)"))
                node.Undock();
        }
    }
}
