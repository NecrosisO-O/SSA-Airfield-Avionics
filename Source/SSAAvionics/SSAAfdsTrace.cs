using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SSAAvionics
{
    // Hold the preceding 30 seconds in memory. A control handover opens one local
    // file and extends the high-rate window if another handover follows.
    internal sealed class SSAAfdsTrace
    {
        internal const string DiagnosticHeader =
            ",arrival,arrival_turning,loc_armed,app_armed,loc_valid,gs_valid,loc_error_deg,gs_error_deg" +
            ",tod_km,extra_km,vapp_ias,managed_speed,speed_source,turn_gs_ms,turn_ias_ms,slow_for_turn,resume_ready,resume_tones" +
            ",ec_amount,ec_max,ec_net_s,ec_short_net_s,ec_window_s,ec_empty_s,ec_level,ec_cause,ec_ack,ec_recovery_s" +
            ",ec_reset,ec_reset_ut,ec_ground,ec_standby,ec_shed,ec_fuel_cell,efb_mark,efb_mark_ut";
        internal const int ElectricAlert = 1;
        private readonly string[] _history = new string[150];
        private readonly string _directory;
        private readonly string _extraHeader;
        private readonly Func<string> _sample;
        private readonly Action<string> _notify;
        private int _head, _count, _last, _events, _engineSequence;
        private double _pre, _post, _end, _flush, _previousTime;
        private StreamWriter _output;
        internal string ActiveFile => (_output?.BaseStream as FileStream)?.Name;
        private bool _failed, _survey;

        internal SSAAfdsTrace(string directory, Func<string> sample, Action<string> notify, string extraHeader = "")
        {
            _directory = directory;
            _extraHeader = extraHeader;
            _sample = sample;
            _notify = notify;
        }

        internal void Tick(double time, int state, bool trigger = false, bool final = false, int events = 0,
            int engineSequence = 0, bool survey = false, bool burst = false)
        {
            if (_failed) return;
            try
            {
                if (time < _previousTime)
                {
                    Close();
                    _head = _count = _last = _events = _engineSequence = 0;
                    _pre = _post = _end = _flush = 0;
                    _survey = false;
                }
                _previousTime = time;
                bool changed = state != _last || events != _events || engineSequence != _engineSequence ||
                    (trigger && (_output != null || state != 0));
                _engineSequence = engineSequence;
                _last = state;
                _events = events;
                // Retain the end of the ground roll and the coast out of the atmosphere.
                if (_survey && !survey) _end = Math.Max(_end, time + 30);
                _survey = survey;
                if (changed || (survey && _output == null))
                {
                    if (_output == null)
                    {
                        Directory.CreateDirectory(_directory);
                        string path = Path.Combine(_directory, "AFDS_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + ".csv");
                        _output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), Encoding.ASCII);
                        _output.WriteLine("ut,cmd,cws,roll_mode,pitch_mode,thrust_mode,bank_limit,bank,heading,course,guide,alt,mcp,vs,ias,gs,mach,pilot_pitch,pilot_roll,out_pitch,out_roll,out_throttle,path_delta,vs_command,lat,lon,ground_track,leg,fix,along_km,xtk_km,join,join_km,radius_km,leg_event,aa,roll_owner,pitch_owner,hand,trim_pitch,trim_roll,trim_yaw,in_yaw,out_yaw,in_throttle,speed_target,speed_unit,accel,lever,engine_throttle,spool_s,idle_s,brake_km,afds_event,vnav_reason,engines,ils,station_m,cross_m,deck_m,gear_est_m,gear_cal,deck_sink,design_papi,iva_papi,target_descent,actual_descent,cmd_fpa,path_error_m,flare_gate_m,app_advisory,landed,brakes,autobrake,wheel_in,wheel_out,aural,gear_down,eye_registered,chutes,wheels" + DiagnosticHeader + _extraHeader);
                        for (int i=0; i<_count; ++i)
                            _output.WriteLine(_history[(_head - _count + i + _history.Length) % _history.Length]);
                        _notify(path);
                    }
                    _end = time + 30;
                    _post = time;
                }
                if (final && _output != null) _end = Math.Max(_end,time+5);
                if (!survey && _output != null && state == 0 && (events & ElectricAlert) == 0 && time > _end) Close();
                bool history = time >= _pre, high = _output != null && time >= _post;
                if (!history && !high) return;
                string row = _sample();
                if (history)
                {
                    _history[_head] = row;
                    _head = (_head+1) % _history.Length;
                    _count = Math.Min(_count+1, _history.Length);
                    _pre = time - _pre > .2 ? time + .2 : _pre + .2;
                }
                if (high)
                {
                    _output.WriteLine(row);
                    double period = time <= _end || burst ? .05 : survey ? .2 : .5;
                    _post = Math.Max(_post + period, time+.001);
                    if (changed || time >= _flush) { _output.Flush(); _flush = time + 1; }
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Close();
                _notify("trace stopped: " + e.Message);
            }
        }

        internal void Close()
        {
            try { _output?.Dispose(); }
            catch (IOException e) { _notify("trace close: " + e.Message); }
            _output = null;
        }
    }
}
