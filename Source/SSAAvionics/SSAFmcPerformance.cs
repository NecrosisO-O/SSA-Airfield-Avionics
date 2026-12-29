using System;
using System.Globalization;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        internal bool SetEfbVapp(int value)
        {
            var vn = _state.Afds.Vnav;
            if (vn.ManagedSpeed || value < 40 || value > 1200) return false;
            vn.SetPerformance(value, false);
            SyncArrivalStore();
            return true;
        }

        private double PerformanceAction(Key key)
        {
            var vn = _state.Afds.Vnav;
            if (key == Key.UseMcp)
            {
                vn.SetPerformance(vn.VappIas, false);
            }
            else if (key == Key.UseFmc)
            {
                if (_input.Length != 0 || _delete) return Error("ENTER VAPP AT 1L");
                if (vn.VappIas == 0) return Error("CONFIRM VAPP");
                vn.SetPerformance(vn.VappIas, true);
            }
            else if (_delete) vn.SetPerformance(0, false);
            else
            {
                if (!int.TryParse(_input, NumberStyles.None, CultureInfo.InvariantCulture, out int ias) ||
                    ias < 40 || ias > 1200) return Error("VAPP 40-1200 M/S");
                // A new VAPP always requires a separate selection of FMC control.
                vn.SetPerformance(ias, false);
            }
            ResetInput();
            SyncArrivalStore();
            return 1;
        }

        private Row PerformanceRow(int n)
        {
            var af = _state.Afds;
            var vn = af.Vnav;
            string source = af.FmcSpeed ? "FMC" : af.SpeedIntervention ? "SPD INTV" : "MCP";
            switch (n)
            {
                case 1: return new Row(Pair(" VAPP IAS M/S", "TARGET"),
                    Pair(vn.VappIas > 0 ? "<" + vn.VappIas : "<----",
                        source + (af.SpeedIsMach ? " M" + Fmt(af.SpeedCommand, "0.00") :
                            " " + Fmt(af.SpeedCommand, "0"))), Key.Vapp);
                case 2: return new Row(Pair(" SPEED CONTROL", "A/T"),
                    Pair(vn.ManagedSpeed ? "<MCP" : "<MCP*", vn.ManagedSpeed ? "FMC*>" : "FMC>"),
                    Key.UseMcp, Key.UseFmc);
                case 3: return new Row(Pair(" TURN GS M/S", "IAS M/S"),
                    Pair(vn.TurnGs > 0 ? Fmt(vn.TurnGs, "0") : "----",
                        vn.TurnIas > 0 ? Fmt(vn.TurnIas, "0") : "----"));
                case 4: return new Row(Pair(" IDLE S", "BRAKE KM"), Pair(Fmt(vn.ResponseSeconds, "0.0"),
                    Fmt(vn.BrakeMetres * .001, "0.0")));
                case 5: return new Row(" GUIDANCE", vn.SlowForTurn ?
                    Pair("SLOW FOR TURN", vn.TurnIas <= 0 ? "GS ONLY" :
                        vn.VappIas > vn.TurnIas ? "VAPP HIGH" : "IAS " + Fmt(vn.TurnIas, "0")) :
                    vn.ManagedSpeed && af.AtMode != AfdsAtMode.Speed ? "SELECT A/T SPEED" :
                    vn.ManagedSpeed && !af.FmcSpeed && !af.SpeedIntervention ? "FMC ARMED" :
                    vn.VappIas > 0 ? "VAPP CONFIRMED" : "MCP SPEED");
                case 6: return new Row(Rule, Pair("<MENU", "ARRIVALS>"), Key.Menu, Key.OpenArrivals);
                default: return default;
            }
        }
    }
}
