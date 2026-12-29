using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace SSAAvionics
{
    // Snapshots only. No Part or Transform references escape to the EFB or recorder.
    internal struct SSAHeatPoint
    {
        internal string Name, Label;
        internal uint CraftID, FlightID;
        internal double Temp, Limit, Fraction;
        internal bool Valid => Fraction > 0;

        internal void Append(StringBuilder row)
        {
            row.Append(',');
            if (Valid)
                row.AppendFormat(CultureInfo.InvariantCulture, "{0}:{1}:{2}:{3:F2}:{4:F2}",
                    Name, CraftID, FlightID, Temp, Limit);
        }
    }

    internal sealed class SSAThermalSurvey
    {
        internal const string Header = ",heat_skin,heat_core,heat_nose,heat_fwd_rcs,heat_fin,heat_wing,heat_engine,heat_intake";
        internal SSAHeatPoint Skin, Core, Nose, ForwardRcs, Fin, Wing, Engine, Intake;

        private enum Group { Other, Nose, ForwardRcs, Fin, Wing, Engine, Intake }
        private struct Station
        {
            internal Part Part;
            internal string Name, Label;
            internal Group Group;

            internal SSAHeatPoint Read(double temp, double limit, double fraction)
            {
                return new SSAHeatPoint { Name = Name, Label = Label, CraftID = Part.craftID,
                    FlightID = Part.flightID, Temp = temp, Limit = limit, Fraction = fraction };
            }
        }

        private Station[] _stations = new Station[0];
        private Part _root;

        private static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "UNKNOWN";
            var s = new StringBuilder(name.Length);
            foreach (char c in name)
                s.Append(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' ||
                    c == '.' || c == '-' || c == '_' ? c : '_');
            return s.ToString();
        }

        private static Station Describe(Part part, Part root)
        {
            string name = SafeName(part.partInfo?.name);
            var station = new Station { Part = part, Name = name,
                Label = name.Substring(0, Math.Min(12, name.Length)).ToUpperInvariant() };
            bool engine = false, rcs = false, intake = false;
            if (part.Modules != null)
                foreach (PartModule module in part.Modules)
                {
                    engine |= module is ModuleEngines;
                    rcs |= module is ModuleRCS;
                    intake |= module is ModuleResourceIntake;
                }
            // HF1 C6 SPH stations, metres from the Mk3 cockpit origin. Other
            // craft still get vessel-wide peaks, engines and recognised parts.
            bool mk3 = root != null && root.partInfo?.name == "mk3Cockpit.Shuttle";
            if (engine) { station.Group = Group.Engine; station.Label = "ENGINE"; }
            else if (intake) { station.Group = Group.Intake; station.Label = "INTAKE"; }
            else if (name == "airlinerTailFin") { station.Group = Group.Fin; station.Label = "FIN"; }
            else if (name == "mk3Cockpit.Shuttle") { station.Group = Group.Nose; station.Label = "COCKPIT"; }
            else if (mk3 && (name == "dockingPort1" || rcs || name.StartsWith("B9.Aero.Wing.", StringComparison.Ordinal)))
            {
                Transform frame = root.transform;
                Vector3 offset = part.transform.position - frame.position;
                float forward = Vector3.Dot(offset, frame.up);
                if (rcs)
                {
                    if (forward >= -6f) { station.Group = Group.ForwardRcs; station.Label = "FWD RCS"; }
                    else station.Label = "AFT RCS";
                }
                else if (name == "dockingPort1")
                {
                    if (forward > 0) { station.Group = Group.Nose; station.Label = "NOSE DOCK"; }
                }
                else if (Vector3.Dot(offset, -frame.forward) > 3f) station.Label = "TAILPLANE";
                else { station.Group = Group.Wing; station.Label = "WING"; }
            }
            return station;
        }

        internal void Sample(Vessel vessel)
        {
            Skin = Core = Nose = ForwardRcs = Fin = Wing = Engine = Intake = default;
            var parts = vessel.parts;
            if (_stations.Length != parts.Count || !ReferenceEquals(_root, vessel.rootPart))
            {
                _root = vessel.rootPart;
                _stations = new Station[parts.Count];
            }
            for (int i = 0; i < parts.Count; i++)
            {
                Part part = parts[i];
                if (part == null) { _stations[i] = default; continue; }
                ref Station station = ref _stations[i];
                if (!ReferenceEquals(station.Part, part)) station = Describe(part, _root);
                double core = part.maxTemp > 1 ? part.temperature / part.maxTemp : 0;
                if (core > Core.Fraction && !double.IsInfinity(core))
                    Core = station.Read(part.temperature, part.maxTemp, core);
                double fraction = part.skinMaxTemp > 1 ? part.skinTemperature / part.skinMaxTemp : 0;
                if (!(fraction > 0) || double.IsInfinity(fraction)) continue;
                if (fraction > Skin.Fraction)
                    Skin = station.Read(part.skinTemperature, part.skinMaxTemp, fraction);
                switch (station.Group)
                {
                    case Group.Nose: Keep(ref Nose, station, fraction); break;
                    case Group.ForwardRcs: Keep(ref ForwardRcs, station, fraction); break;
                    case Group.Fin: Keep(ref Fin, station, fraction); break;
                    case Group.Wing: Keep(ref Wing, station, fraction); break;
                    case Group.Engine: Keep(ref Engine, station, fraction); break;
                    case Group.Intake: Keep(ref Intake, station, fraction); break;
                }
            }
        }

        private static void Keep(ref SSAHeatPoint point, Station station, double fraction)
        {
            if (fraction > point.Fraction)
                point = station.Read(station.Part.skinTemperature, station.Part.skinMaxTemp, fraction);
        }

        internal string Record()
        {
            var row = new StringBuilder(400);
            Skin.Append(row);
            Core.Append(row);
            Nose.Append(row);
            ForwardRcs.Append(row);
            Fin.Append(row);
            Wing.Append(row);
            Engine.Append(row);
            Intake.Append(row);
            return row.ToString();
        }
    }
}
