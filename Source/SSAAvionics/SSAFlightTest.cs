using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace SSAAvionics
{
    // Optional data for the aircraft named in PluginData/FlightTests.txt.
    // Retain the same CSV layout for the entire life of this trace, even after staging.
    internal sealed class SSAFlightTest
    {
        internal const string Header = ",test_ship,test_vessel,test_parts,tas_ms,q_kpa,aoa_deg,beta_deg,g_load,stall_frac,far_sample" +
            ",mass_t,cg_fwd_m,lf_frac,ox_frac,mp_frac,flaps,spoilers,skin_frac,internal_frac,air_pct,far_surfaces" +
            SSAThermalSurvey.Header;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string Missing = new string(',', Header.Split(',').Length - 1);
        private readonly string _ship;
        private readonly Action<string> _warning;
        private readonly List<PartModule> _controls = new List<PartModule>();
        private int _parts = -1;
        private double _sampleUt = double.NegativeInfinity, _lf, _ox, _mp;
        private bool _warned;

        private SSAFlightTest(string ship, Action<string> warning) { _ship = ship; _warning = warning; }

        internal static SSAFlightTest Open(string folder, string name, Action<string> warning = null)
        {
            // AFDS traces use ASCII. Restrict labels to simple file-safe identifiers.
            if (string.IsNullOrEmpty(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9._-]+\z"))
                return null;
            try
            {
                string path = Path.Combine(folder, "FlightTests.txt");
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                        if (line.Trim() == name) return new SSAFlightTest(name, warning ?? (msg => Debug.LogWarning(msg)));
            }
            catch (Exception e) { Debug.LogWarning("[SSA FDR] FlightTests: " + e.Message); }
            return null;
        }

        private static double Field(PartModule m, string key)
        {
            object value = SSAOverhead.ReadField(m, key);
            return value == null ? double.NaN : Convert.ToDouble(value, Inv);
        }

        private string Surfaces(Vessel v, Transform root)
        {
            if (root == null) return "";
            if (_parts != v.parts.Count)
            {
                _controls.Clear();
                foreach (var part in v.parts)
                    foreach (PartModule m in part.Modules)
                        if (m.moduleName == "FARControllableSurface" &&
                            (Math.Abs(Field(m, "pitchaxis")) > 0 || Math.Abs(Field(m, "rollaxis")) > 0))
                            _controls.Add(m);
                _parts = v.parts.Count;
            }
            var text = new StringBuilder();
            foreach (var m in _controls)
            {
                if (m == null || m.part == null || m.part.vessel != v) { _parts = -1; continue; }
                // Match the SPH TrimSurvey split in the Mk3 root frame. Record flap
                // and control separately: flap deployment can exceed the control stop.
                double height = Vector3.Dot(m.part.transform.position - root.position, -root.forward);
                if (text.Length > 0) text.Append('|');
                text.AppendFormat(Inv, "{0}:{1}:{2:F3}:{3:F3}:{4:F2}:{5:F4}", height > 3 ? "T" : "W",
                    m.part.craftID, Field(m,"AoAcurrentControl"), Field(m,"AoAcurrentFlap"), Field(m,"maxdeflect"), height);
            }
            return text.ToString();
        }

        private void Warn(Exception e)
        {
            if (_warned) return;
            _warned = true;
            _warning("[SSA FDR] Optional flight data: " + e);
        }

        internal string Row(SSAVesselState s)
        {
            try
            {
                Vessel v = s.Vessel;
                double ut = Planetarium.GetUniversalTime();
                if (ut < _sampleUt || ut - _sampleUt >= 1 || v.parts.Count != _parts)
                {
                    _lf = s.GetResourceFractionAny("LiquidFuel");
                    _ox = s.GetResourceFractionAny("Oxidizer");
                    _mp = s.GetResourceFractionAny("MonoPropellant");
                    _sampleUt = ut;
                }
                Transform root = v.rootPart == null ? null : v.rootPart.transform;
                double cg = root == null ? double.NaN : Vector3d.Dot(v.CoMD - (Vector3d)root.position, root.up);
                string surfaces = "";
                try { surfaces = Surfaces(v, root); }
                catch (Exception e) { Warn(e); }
                return string.Format(Inv,
                    ",{0},{1:N},{2},{3:F2},{4:F4},{5:F3},{6:F3},{7:F3},{8:F5},{9}" +
                    ",{10:F4},{11:F4},{12:F5},{13:F5},{14:F5},{15},{16},{17:F4},{18:F4},{19:F1},{20}",
                    _ship, v.id, v.parts.Count, v.srfSpeed, s.DynPressKpa, s.AoADeg, s.SideslipDeg,
                    s.GForce, s.StallFraction, s.FarSample, v.GetTotalMass(), cg, _lf, _ox, _mp,
                    s.Ovh.DisplayFlaps, s.Ovh.DisplaySpeedbrake, s.PeakSkinHeatFrac, s.PeakIntHeatFrac,
                    s.DisplayEngines.IntakePercent, surfaces) + s.Heat.Record();
            }
            catch (Exception e) { Warn(e); return Missing; }
        }
    }
}
