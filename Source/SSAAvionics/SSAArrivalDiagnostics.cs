using System;
using System.Globalization;

namespace SSAAvionics
{
    // Shared by the automatic AFDS trace and the optional overhead recorder.
    internal static class SSAArrivalDiagnostics
    {
        internal static int Events(SSAVesselState s)
        {
            var e = s.Ovh.Electric;
            var af = s.Afds;
            return (e.Alert ? SSAAfdsTrace.ElectricAlert : 0) |
                (e.Level == SSAElectricLevel.Warning ? 2 : 0) |
                (s.DisplayCas.ElectricAck(e.Level) == "ACK" ? 4 : 0) |
                (s.Efb.ResumeReady ? 8 : 0) | (s.Gpws.Aural.ResumeTones << 4) |
                (af.Vnav.SlowForTurn ? 64 : 0) | (af.FmcSpeed ? 128 : 0) |
                (s.Fmc.ArrivalTurning ? 256 : 0) | (s.Fmc.ArrivalActive ? 512 : 0) |
                (af.VnavSelected && af.Vnav.Reason == "RESET MCP ALT" ? 1024 : 0) | (s.Efb.TraceMark << 11);
        }

        internal static string Row(SSAVesselState s)
        {
            var ovh = s.Ovh;
            var e = ovh.Electric;
            var af = s.Afds;
            var n = af.Vnav;
            var r = s.Runway;
            return string.Format(CultureInfo.InvariantCulture,
                ",{0},{1},{2},{3},{4},{5},{6:F4},{7:F4}" +
                ",{8:F3},{9:F3},{10},{11},{12},{13:F2},{14:F2},{15},{16},{17}" +
                ",{18:F4},{19:F4},{20:F6},{21:F6},{22:F2},{23:F1},{24},{25},{26},{27:F2}" +
                ",{28},{29:F3},{30},{31},{32},{33},{34},{35:F3}",
                s.Fmc.ArrivalName, s.Fmc.ArrivalTurning, af.LocArmed, af.AppArmed, r.LocValid, r.GsValid,
                r.LocValid ? r.LocErrorDeg : double.NaN, r.GsValid ? r.GsErrorDeg : double.NaN,
                s.Fmc.DescentKm, af.VnavSelected && n.Valid ? n.Extra * .001 : double.NaN,
                n.VappIas, n.ManagedSpeed, af.FmcSpeed ? "FMC" : af.SpeedIntervention ? "SPD INTV" : "MCP",
                n.TurnGs, n.TurnIas, n.SlowForTurn, s.Efb.ResumeReady, s.Gpws.Aural.ResumeTones,
                ovh.EcAmount, ovh.EcMax, e.Net, e.ShortNet, e.Span, e.EmptySeconds,
                e.Level, e.Cause, s.DisplayCas.ElectricAck(e.Level), e.RecoverySeconds, e.Reset, e.ResetUt,
                ovh.GroundSupplying, ovh.StandbyEngaged, ovh.LoadsShed, ovh.DisplayFuelCell,
                s.Efb.TraceMark, s.Efb.TraceMarkUt);
        }
    }
}
