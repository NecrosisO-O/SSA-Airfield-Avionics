using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// P7 glareshield logic (Boeing 737 NG/MAX master caution system), evaluated in the 5 Hz overhead refresh:
    ///  * WARNING (red)      - unacknowledged red CAS warnings and the lamp test. The separate fire bell
    ///                         sounds for fire conditions. Push acknowledges the warning and cuts the bell.
    ///  * MASTER CAUTION     - driven by unacknowledged CAS cautions, including six-pack conditions.
    ///  * Six-packs          - 12 system annunciators fed by the existing overhead caution / FAULT lights. A system the
    ///                         vessel does not have can never light. Push either six-pack = RECALL (shows every active
    ///                         caution for a few seconds).
    ///  * Gear lights        - NOSE / LEFT / RIGHT green when that retractable gear group is down and locked,
    ///                         GEAR TRANSIT red while any gear moves or disagrees with the lever. Fixed gear = dark.
    /// </summary>
    public sealed partial class SSAOverhead
    {
        public static readonly string[] SixPackKeys =
        {
            "SP_FLT", "SP_NAV", "SP_FUEL", "SP_ELEC", "SP_APUFC", "SP_OVHT",
            "SP_THRM", "SP_LSS", "SP_DOOR", "SP_ENG", "SP_OVHD", "SP_COMM",
        };

        private static readonly string[] FltCtlFaults = { "Sw_Fbw", "Sw_AaPwr", "Sw_YawDmp", "Sw_TrimSrv", "Sw_AoaLim", "Sw_FltCtrlA", "Sw_FltCtrlB", "Sw_SpoilerArm", "Sw_AltFlaps", "Sw_Gimbal", "Sw_GimbalTrim" };
        private static readonly string[] NavFaults = { "Sw_IlsPwr", "Sw_TrajPwr", "Sw_MjBus", "Sw_HudPwr", "Sw_KosPwr" };
        private static readonly string[] FuelFaults = { "Sw_PumpLAft", "Sw_PumpLFwd", "Sw_PumpCtrLF", "Sw_PumpCtrOX", "Sw_PumpRFwd", "Sw_PumpRAft", "Sw_FuelBal", "Sw_FuelDump", "Sw_BoilOff" };
        private static readonly string[] ElecFaults = { "Sw_Batt", "Sw_Solar", "Sw_EcShed", "Sw_GrdPwr", "Sw_StbyPwr", "Sw_EmerPwr" };
        private static readonly string[] ApuFaults = { "Sw_Apu", "Sw_FuelCell", "Sw_FuelCell2" };
        private static readonly string[] ThermFaults = { "Sw_Rad", "Sw_RadAct", "Sw_LoopA", "Sw_LoopB", "Sw_HShld" };
        private static readonly string[] LssFaults = { "Sw_Lss", "Sw_Scrub", "Sw_H2oRcl", "Sw_Vent" };
        private static readonly string[] EngFaults = { "Sw_Eng", "Sw_Eng2", "Sw_Eng3", "Sw_Ign", "Sw_Mode", "Sw_Afterburn", "Sw_Intk", "Sw_RevArm", "Sw_ThrLim" };
        private static readonly string[] CommFaults = { "Sw_Ant", "Sw_Relay", "Sw_Data", "Sw_Sci", "Sw_BayCam", "Sw_FdrRec" };
        private static HashSet<string> _classifiedFaults;

        private readonly Dictionary<string, bool> _spActive = new Dictionary<string, bool>();
        private static readonly string[] SixPackMessages =
        {
            "FLT CONTROLS", "NAV SYSTEM", "FUEL SYSTEM", "ELECTRICAL", "APU/FUEL CELL", "OVERHEAT",
            "THERMAL SYS", "LIFE SUPPORT", "DOOR OPEN", "ENGINE SYSTEM", "OVERHEAD SYS", "COMM SYSTEM",
        };
        private double _recallUntil;
        private bool _fireActive, _fireAck;
        private readonly int[] _gearCount = new int[4], _gearDown = new int[4];
        internal SSAGearState DisplayGear { get; private set; }
        internal int DisplayFlaps => Get(_avail, "Sw_AltFlaps", false) ? FlapLevel : -1;
        internal bool DisplayFuelCell => Get(_ann, "FC ON", false);
        internal string DisplaySpeedbrake => !Get(_avail, "Sw_SpoilerArm", false)
            ? null : S.AirbrakesDeployed ? "OUT" : F("SplrArm") ? "ARMED" : "DN";

        internal void AddOverheadCas(SSACas cas)
        {
            cas.Set("eng1-fire", "ENG 1 FIRE", SSACasLevel.Warning, Get(_ann, "ENG1 FIRE", false));
            cas.Set("eng2-fire", "ENG 2 FIRE", SSACasLevel.Warning, Get(_ann, "ENG2 FIRE", false));
            cas.Set("eng3-fire", "ENG 3 FIRE", SSACasLevel.Warning, Get(_ann, "ENG3 FIRE", false));
            cas.Set("apu-fire", "APU FIRE", SSACasLevel.Warning, Get(_ann, "APU FIRE", false));
            for (int i = 0; i < SixPackKeys.Length; i++)
                cas.Set(SixPackKeys[i], SixPackMessages[i], SSACasLevel.Caution, Get(_spActive, SixPackKeys[i], false));
        }

        private bool AnyFault(string[] ids)
        {
            foreach (var id in ids) if (Get(_fault, id, false)) return true;
            return false;
        }

        private void UpdateGlareshield(Part[] parts, bool inAtmo)
        {
            if (_classifiedFaults == null)
            {
                _classifiedFaults = new HashSet<string>();
                foreach (var set in new[] { FltCtlFaults, NavFaults, FuelFaults, ElecFaults, ApuFaults, ThermFaults, LssFaults, EngFaults, CommFaults })
                    foreach (var id in set) _classifiedFaults.Add(id);
            }
            bool A(string k) => Get(_ann, k, false);
            bool airborne = !V.Landed && !V.Splashed;

            bool otherFault = false;
            foreach (var kv in _fault)
                if (kv.Value && !_classifiedFaults.Contains(kv.Key)) { otherFault = true; break; }

            _spActive["SP_FLT"] = S.Entry.WheelFault || AnyFault(FltCtlFaults);
            _spActive["SP_NAV"] = AnyFault(NavFaults) || (S.Afds.AppArmed && !F("IlsPwr"));
            _spActive["SP_FUEL"] = A("LOW FUEL") || A("IMBAL") || A("FUEL TEMP") || AnyFault(FuelFaults);
            _spActive["SP_ELEC"] = (EcMax > 0 && A("LOW EC")) || A("BUS OVLD") || A("SHED ACT") || A("STBY PWR") || AnyFault(ElecFaults);
            _spActive["SP_APUFC"] = A("FC LOW") || AnyFault(ApuFaults);
            _spActive["SP_OVHT"] = A("OVHT") || A("CORE HOT");
            _spActive["SP_THRM"] = A("SHLD LOW") || AnyFault(ThermFaults);
            _spActive["SP_LSS"] = A("CO2 HI") || A("O2 LOW") || A("H2O LOW") || AnyFault(LssFaults);
            _spActive["SP_DOOR"] = (A("BAY OPN") || A("LDR EXT")) && inAtmo && airborne && V.srfSpeed > 20.0;
            _spActive["SP_ENG"] = A("ENG FAIL") || A("INTK LOW") || A("ENG LOCK") || AnyFault(EngFaults);
            _spActive["SP_OVHD"] = A("RCS LOW") || A("CRYO VNT") || otherFault;
            _spActive["SP_COMM"] = A("NO LINK") || AnyFault(CommFaults);

            _fireActive = A("ENG1 FIRE") || A("ENG2 FIRE") || A("ENG3 FIRE") || A("APU FIRE");
            if (!_fireActive) _fireAck = false;

            UpdateGearLamps(parts);
        }

        private void UpdateGearLamps(Part[] parts)
        {
            Array.Clear(_gearCount, 0, _gearCount.Length);
            Array.Clear(_gearDown, 0, _gearDown.Length);
            var display = new SSAGearState();
            bool leverDown = V.ActionGroups[KSPActionGroup.Gear];
            foreach (Part p in parts)
            {
                // Stock retractable gear (ModuleWheelDeployment) or Kerbal Foundries retractable gear
                // (KSPWheelBase + KSPWheelDeployment / KSPWheelAdjustableGear). Fixed gear has no lights.
                string state = null;
                var wd = p.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>();
                if (wd != null && wd.fsm != null && wd.fsm.CurrentState != null)
                    state = wd.fsm.CurrentState == wd.st_deployed ? "DEPLOYED" : wd.fsm.CurrentState == wd.st_retracted ? "RETRACTED" : "MOVING";
                else if (p.Modules.Contains("KSPWheelDeployment") || p.Modules.Contains("KSPWheelAdjustableGear"))
                {
                    var kfBase = p.Modules.Contains("KSPWheelBase") ? p.Modules["KSPWheelBase"] : null;
                    string ks = kfBase != null ? Convert.ToString(ReadProp(kfBase, "wheelState")) : null;
                    if (ks == "DEPLOYED" || ks == "RETRACTED") state = ks;
                    else if (ks == "DEPLOYING" || ks == "RETRACTING") state = "MOVING";
                }
                if (state == null) continue;
                Vector3 local = Local(p.transform.position);   // same left/right convention as the fuel pump groups
                int g = Math.Abs(local.x) < 0.6f ? 1 : (local.x < 0 ? 2 : 3);
                int bit = 1 << (g - 1);
                display.Present |= bit;
                _gearCount[g]++;
                if (state == "DEPLOYED") _gearDown[g]++;
                if (state == "MOVING" || (state == "DEPLOYED") != leverDown) display.Moving |= bit;
            }
            for (int g = 1; g <= 3; g++)
                if (_gearCount[g] > 0 && _gearDown[g] == _gearCount[g]) display.Down |= 1 << (g - 1);
            DisplayGear = display;
        }

        // ---------------- queries / actions for the MAS proxy ----------------
        public bool SixPackLit(string key)
        {
            Load();
            if (!Powered) return false;
            if (S.LampTestActive) return true;
            if (!Get(_spActive, key, false)) return false;
            return S.DisplayCas.Unacknowledged(key) || Planetarium.GetUniversalTime() < _recallUntil;
        }

        public bool MasterCautLit { get { Load(); return Powered && S.HasMasterCaut; } }
        public bool FireWarnLit { get { Load(); return Powered && S.HasMasterWarn; } }
        public bool FireBell => Powered && _fireActive && !_fireAck && !F("HornCut");

        public void AckMasterCaut()
        {
            S.MasterCautAck = true;
        }

        public void AckFireWarn()
        {
            if (_fireActive) _fireAck = true;
            S.MasterWarnAck = true;
        }

        public void RecallSixPack() { _recallUntil = Planetarium.GetUniversalTime() + 3.0; }

        public bool GearLamp(int i)
        {
            Load();
            return Powered && i >= 0 && i < 4 && (S.LampTestActive ||
                (i == 0 ? DisplayGear.Moving != 0 : (DisplayGear.Down & (1 << (i - 1))) != 0));
        }
    }
}
