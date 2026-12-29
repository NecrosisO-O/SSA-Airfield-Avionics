using System;

namespace SSAAvionics
{
    internal enum SSAVnavMode { Arm, Climb, Cruise, Altitude, Path, Speed }

    // Shared by both CMD channels. Geometry comes from ACT only. Physical estimates
    // use measured acceleration, air data and thrust, independent of propellant type.
    internal sealed class SSAVnav
    {
        internal SSAVnavMode Mode;
        internal SSAVerticalPlan Plan;
        internal string Reason = "SELECT VNAV";
        internal double BrakeMetres, TurnIas, TurnGs;
        internal bool SlowForTurn;
        internal bool TurnLimitActive => _turnIndex >= 0 && TurnGs > 0;
        internal bool ManagedSpeed { get; private set; }
        internal int VappIas { get; private set; }
        private double _idleResponse = double.NaN;
        internal double IdleResponse
        {
            get => ResponseSeconds;
            set => _idleResponse = value;
        }
        internal double ResponseSeconds => Finite(_idleResponse) && _idleResponse >= 0 ?
            Math.Min(20, _idleResponse) : _response;
        internal double Deceleration => _decel;
        internal double Target, Path, Error, Vs, Extra, ToDescent, Predicted, LimitIas;
        internal bool Valid, Lost, ResumeRequired;
        internal bool Holding => Mode == SSAVnavMode.Cruise || Mode == SSAVnavMode.Altitude;
        private static readonly string[] Labels = { "VNAV ARM", "VNAV CLB", "VNAV CRZ", "VNAV ALT", "VNAV PTH", "VNAV SPD" };
        internal string Fma => Labels[(int)Mode];
        private int _revision, _leg, _parts;
        private double _cruise, _refresh, _dt = .02, _ias, _stall, _twr, _mach, _mass;
        private double _previousIas, _acceleration, _decel = 1.5, _climb, _response = 5;
        private double _hold, _bank, _priorThrust, _resumeAltitude;
        private int _resumeDirection, _speedIndex = -1, _turnIndex = -1;
        private bool _approachSpeed, _hasPath, _wasTurning;
        private bool _blocked, _sensed, _resume, _everValid;
        private SSAFmc _route;
        // The override is attached to one ACT occurrence. Never edit the FMC route.
        private int _skipAltitude = -1;
        internal bool SpeedIntervention { get; private set; }
        internal bool AltitudeIntervention => _skipAltitude >= 0;
        internal bool CurrentRoute => _route != null && _route.HasActiveRoute && !_route.EndPassed &&
            _route.RouteRevision == _revision && _leg == _route.ActiveLegIndex;
        internal string BypassedFix => AltitudeIntervention && CurrentRoute ? _route.ActiveFixes[_skipAltitude].Name : "";

        internal double DescentKm(SSAFmc fmc) => _route == fmc && CurrentRoute && _hasPath ?
            ToDescent * .001 : double.PositiveInfinity;

        internal void SetPerformance(int vappIas, bool managed)
        {
            VappIas = vappIas >= 40 && vappIas <= 1200 ? vappIas : 0;
            ManagedSpeed = managed && VappIas > 0;
            SpeedIntervention = false;
            ResetSpeed();
        }

        private void ResetSpeed()
        {
            _refresh = LimitIas = 0;
            _speedIndex = _turnIndex = -1;
            _approachSpeed = false;
        }

        internal void EndSpeedIntervention()
        {
            if (!SpeedIntervention) return;
            SpeedIntervention = false;
            ResetSpeed();
        }
        internal void ClearInterventions()
        {
            EndSpeedIntervention();
            _skipAltitude = -1;
            _refresh = 0;
        }
        internal void ToggleSpeedIntervention()
        {
            SpeedIntervention = !SpeedIntervention;
            ResetSpeed();
        }
        internal void ToggleAltitudeIntervention()
        {
            _skipAltitude = AltitudeIntervention ? -1 : Plan.AltitudeIndex;
            _refresh = 0;
        }

        internal double MachToIas(double target) => _sensed && _mach > .05 ? _ias * target / _mach : 0;

        internal void Start()
        {
            ClearInterventions();
            Valid = Lost = ResumeRequired = _blocked = _resume = _everValid = false;
            ResetSpeed();
            _hasPath = false;
            _route = null;
            _refresh = 0;
            Plan = default;
            Mode = SSAVnavMode.Arm;
            Reason = "CHECKING ACT";
            Vs = Error = Extra = LimitIas = 0;
        }

        internal void Resume() { if (ResumeRequired) { _resume = true; ResumeRequired = false; } }
        internal bool CanResumeAt(double mcp) => Valid && ResumeRequired && !_blocked &&
            (_route == null || _route.RouteRevision == _revision) &&
            (_resumeDirection == 0 || (mcp - _resumeAltitude) * _resumeDirection > 5);

        internal void Sense(double ias, double mach, double stall, double twr, double thrust, double mass, int parts, double dt)
        {
            _dt = Bound(dt, .001, .25);
            if (!(ias > 0) || !Finite(ias) || !Finite(mach) || !Finite(stall) || !Finite(twr) || !Finite(thrust))
            {
                _sensed = false;
                _ias = 0;
                LimitIas = TurnIas = 0;
                return;
            }
            if (!_sensed || parts != _parts || Math.Abs(mass - _mass) > .08 * Math.Max(1, _mass) ||
                Math.Abs(thrust - _priorThrust) > 55)
            {
                _acceleration = _climb = 0;
                _decel = 1.5;
                _response = 5;
                _previousIas = ias;
            }
            _acceleration += _dt / (1.5 + _dt) * ((ias - _previousIas) / _dt - _acceleration);
            if (_acceleration < -.3 && thrust < 20)
                _decel += _dt / (4 + _dt) * (Bound(-_acceleration, .35, 8) - _decel);
            if (Math.Abs(thrust - _priorThrust) > .02)
                _response += _dt / (2 + _dt) * (Bound(35 * _dt / Math.Abs(thrust - _priorThrust), 2, 12) - _response);
            _twr = twr;
            _stall = stall;
            _mach = mach;
            _mass = mass;
            _parts = parts;
            _priorThrust = thrust;
            _previousIas = _ias = ias;
            _sensed = true;
        }

        private static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        private static double Bound(double n, double lo, double hi) => Math.Max(lo, Math.Min(n, hi));

        internal static double ConvertGs(double limit, double gs, double ias)
        {
            if (!(gs > 15) || !Finite(gs) || !Finite(ias) || !Finite(limit) ||
                ias < .08 * gs || ias > 1.5 * gs) return 0;
            double cap = Math.Floor(limit * ias / gs);
            return cap >= 30 && cap <= 1600 ? cap : 0;
        }

        internal double IasForGs(double limit, double gs) => _sensed ? ConvertGs(limit, gs, _ias) : 0;

        // Distance in metres at present GS while the engine spools down,
        // followed by uniform deceleration in IAS, using the local IAS/GS ratio.
        internal static double Brake(double ias, double target, double gs, double decel, double lag)
        {
            if (!(target > 0) || !(ias > target) || !(gs > 0)) return 0;
            double average = .5 * gs * (1 + target / ias);
            return gs * Bound(lag, 0, 20) + average * (ias - target) / Math.Max(.25, decel);
        }

        internal double BrakingDistance(double targetIas, double gs) =>
            Brake(_ias, targetIas, gs, Deceleration, ResponseSeconds);

        private void Unavailable(string why)
        {
            ClearInterventions();
            ResetSpeed();
            Lost = _everValid;
            Valid = _hasPath = ResumeRequired = _blocked = _resume = SlowForTurn = false;
            TurnGs = TurnIas = BrakeMetres = 0;
            ToDescent = double.PositiveInfinity;
            Reason = why;
            Mode = SSAVnavMode.Arm;
        }

        private bool Refresh(Vessel v, SSAFmc fmc, SSAAfdsController af, double q)
        {
            if (fmc == null || !fmc.HasActiveRoute) { Unavailable("NO ACT ROUTE"); return false; }
            if (v.Landed || !(v.horizontalSrfSpeed > 15) || !(q > .05))
                { Unavailable("WAIT AIR DATA"); return false; }
            if (fmc != _route || fmc.RouteRevision != _revision)
            {
                ClearInterventions();
                ResetSpeed();
                _cruise = v.altitude;
                _revision = fmc.RouteRevision;
                _route = fmc;
                _resume = ResumeRequired = _blocked = false;
                Vs = v.verticalSpeed;
            }
            if (!af.CanSpeedIntervene) EndSpeedIntervention();
            if (_skipAltitude >= 0 && (fmc.ActiveLegIndex > _skipAltitude || fmc.EndPassed || !af.CmdA || !af.VnavSelected))
            {
                _skipAltitude = -1;
                _refresh = 0;
            }
            _refresh -= _dt;
            if (_refresh <= 0 || _leg != fmc.ActiveLegIndex || _bank != af.PlanningBankDeg ||
                _wasTurning != fmc.TurnActive)
            {
                _wasTurning = fmc.TurnActive;
                _bank = af.PlanningBankDeg;
                _leg = fmc.ActiveLegIndex;
                _refresh = .2;
                _hasPath = fmc.VerticalPlan(v, _cruise, _bank, Math.Tan(Math.PI/60), out Plan,
                    _ias, _decel, ResponseSeconds, SpeedIntervention, _skipAltitude);
                if (!_hasPath && Plan.TurnGs <= 0 && Plan.Speed <= 0)
                    { Unavailable("NO VERTICAL PATH"); return false; }
            }
            return true;
        }

        // Speeds and T/D are also available during LNAV, ALT HOLD and G/S.
        // Computing them here does not arm either VNAV or the autothrottle.
        internal void Advise(Vessel v, SSAFmc fmc, SSAAfdsController af, double q)
        {
            Valid = ResumeRequired = _blocked = _resume = false;
            if (Refresh(v, fmc, af, q))
                SpeedPlan(v.horizontalSrfSpeed, q, af);
        }

        internal void Update(Vessel v, SSAFmc fmc, SSAAfdsController af, double q)
        {
            if (!Refresh(v, fmc, af, q)) return;
            if (!_hasPath)
            {
                Valid = false;
                Lost = _everValid;
                Reason = "NO VERTICAL PATH";
                SpeedPlan(v.horizontalSrfSpeed, q, af);
                return;
            }
            Valid = _everValid = true;
            Solve(v.altitude, v.verticalSpeed, v.horizontalSrfSpeed, q, af);
        }

        private double SpeedPlan(double gs, double q, SSAAfdsController af)
        {
            var p = Plan;
            bool manage = ManagedSpeed && !SpeedIntervention && af.AtMode != AfdsAtMode.ToGa;
            double selected = af.MachMode ? MachToIas(af.MachTarget) : af.IasTargetMs;
            bool usable = _sensed && _stall < .35 && q > .25;
            double command = 0;
            double brake = BrakingDistance(p.Speed, gs);
            if (p.Speed <= 0 || _speedIndex != p.SpeedIndex) _speedIndex = -1;
            if (p.Speed > 0 && p.SpeedDistance <= brake + 5 * gs) _speedIndex = p.SpeedIndex;
            if (_speedIndex >= 0) command = p.Speed;

            TurnGs = Math.Floor(p.TurnGs);
            TurnIas = usable ? IasForGs(TurnGs, gs) : 0;
            double turnBrake = TurnIas > 0 ? BrakingDistance(TurnIas, gs) :
                Brake(gs, TurnGs, gs, Deceleration, ResponseSeconds);
            // Once the brake point is reached keep the limit through all the
            // samples and the actual rollout, including brief underspeeds.
            if (TurnGs <= 0 || (!_wasTurning && _turnIndex != p.TurnIndex)) _turnIndex = -1;
            if (TurnGs > 0 && (p.TurnDistance <= turnBrake + 5 * gs || _wasTurning))
                _turnIndex = p.TurnIndex;
            bool due = TurnLimitActive;
            SlowForTurn = due && gs > TurnGs + (SlowForTurn ? 1 : 3);
            if (due && TurnIas > 0) command = command > 0 ? Math.Min(command, TurnIas) : TurnIas;
            if (p.TurnLimited || due) brake = Math.Max(brake, turnBrake);

            bool approach = manage && _route?.ActiveDestination != null && Finite(p.ToFaf);
            if (approach)
            {
                double finalBrake = BrakingDistance(VappIas, gs);
                if (p.ToFaf <= finalBrake + 5 * gs) _approachSpeed = true;
                if (_approachSpeed) command = VappIas;
                brake = Math.Max(brake, finalBrake);
            }
            // A turn limit is a ceiling. It may not command an acceleration
            // above selected cruise or a speed below the confirmed VAPP.
            LimitIas = manage && usable && command > 0 ? Math.Max(VappIas,
                selected > 0 ? Math.Min(command, selected) : command) : 0;
            BrakeMetres = brake;
            double reserve = Math.Min(brake, Math.Min(p.SpeedDistance, Math.Min(p.TurnDistance, p.ToFaf)));
            if (p.Destination > 0) reserve = Math.Min(reserve, Math.Max(0, (p.Destination - 30000) * .5));
            ToDescent = p.ToDescent - reserve - gs * ResponseSeconds;
            return reserve;
        }

        internal void Solve(double altitude, double vertical, double gs, double q, SSAAfdsController af)
        {
            var p = Plan;
            double mcp = af.AltTargetM;
            double ias = _sensed ? _ias : gs;
            double slowdown = p.Speed > 0 ? Math.Max(0, ias - p.Speed) : 0;
            double reserve = SpeedPlan(gs, q, af);
            double referenceSpeed = af.AtMode == AfdsAtMode.Speed ?
                (LimitIas > 0 ? LimitIas : af.MachMode ? MachToIas(af.MachTarget) : af.IasTargetMs) : 0;
            bool low = _sensed && (_stall > .42 || q < .25 || (referenceSpeed > 0 &&
                ias < .93 * referenceSpeed && _acceleration < -.15));
            double desiredClimb = Bound(gs * .09, 3, 60);
            if (_sensed)
            {
                if (vertical > 1 && Math.Abs(_acceleration) < .5)
                    _climb += _dt / (4 + _dt) * (vertical - _climb);
                desiredClimb = Math.Min(desiredClimb, Math.Max(_climb, gs * Bound(_twr * .18, .018, .16)));
            }
            double minH = p.Maximum ? double.NegativeInfinity : p.Height;
            double cruise = Math.Max(minH, p.Cruise);
            // Permit a planned early descent for speed reduction without cutting through a hard fix.
            double floor = p.Maximum ? Math.Min(cruise, p.Height) : p.Height;
            Path = Math.Max(floor, Math.Min(cruise, p.Ceiling - p.Slope * reserve));
            if (p.Minimum) Path = Math.Max(minH, Path);
            if (p.Maximum && altitude < p.Height) Path = Math.Min(Path, altitude);
            Error = altitude - Path;
            double remaining = Math.Max(1, p.Distance);
            double time = remaining / gs;
            double maxDown = Bound(gs * .095, 2, 85);
            double needed = Math.Max(0, altitude - p.Height);
            Extra = p.Minimum ? 0 : Math.Max(0, needed / p.Slope + reserve - remaining);
            bool unable = p.Conflict != null || (!p.Minimum && needed > maxDown * time + 45) ||
                (!p.Maximum && p.Height - altitude > desiredClimb * time + 45);
            bool descend = Error > 12 || (ToDescent <= 0 && altitude > p.Height + 4);
            bool climb = !descend && Path > altitude + 12 && !p.Maximum;
            if (p.Final && remaining < 100) { descend = altitude > p.Height + 8; climb = false; }
            double goal = descend ? (p.Minimum ? Math.Max(p.Height, Path) : Math.Min(Path, p.Height)) : Path;
            bool blocked = (descend && mcp >= altitude - 5) || (climb && mcp <= altitude + 5);
            bool beyond = (descend && mcp > goal) || (climb && mcp < goal);
            if (beyond && blocked)
            {
                if (!_blocked) _hold = Math.Abs(mcp-altitude) < 10 ? mcp : altitude;
                _blocked = true;
                _resume = ResumeRequired = false;
            }
            else if (_blocked)
            {
                ResumeRequired = Math.Abs(Error) > 150 && !blocked && (descend || climb);
                _resumeDirection = descend ? -1 : 1;
                _blocked = false;
            }
            _resumeAltitude = altitude;
            if (_resume || blocked || !(descend || climb) || (descend ? -1 : 1) != _resumeDirection)
                ResumeRequired = false;
            double permitted = descend ? Math.Max(goal, mcp) : climb ? Math.Min(goal, mcp) : goal;
            double rate = 0;
            if (_blocked || ResumeRequired)
            {
                Mode = SSAVnavMode.Altitude;
                Target = _hold;
                Reason = ResumeRequired ? "CONFIRM RESUME" : "RESET MCP ALT";
            }
            else if (!descend && !climb)
            {
                Mode = SSAVnavMode.Cruise;
                Target = Path;
                Reason = p.Final ? "ARM APP" : "MONITOR T/D";
            }
            else
            {
                Target = permitted;
                Mode = climb ? SSAVnavMode.Climb : SSAVnavMode.Path;
                double feed = ToDescent <= 0 || p.Ceiling <= cruise + 1 ? gs * p.Slope : 0;
                rate = climb ? desiredClimb : -Bound(feed + Error / 24, 0, maxDown);
                if (low)
                {
                    Mode = SSAVnavMode.Speed;
                    rate = climb ? 0 : -Math.Min(maxDown, Math.Max(gs * .04, -rate));
                }
                rate = Bound(rate, Math.Min(0, (Target-altitude)*.22), Math.Max(0, (Target-altitude)*.22));
                if (Math.Abs(Target - altitude) <= 7)
                {
                    Mode = beyond ? SSAVnavMode.Altitude : SSAVnavMode.Cruise;
                    rate = 0;
                }
                Reason = low ? "LOW ENERGY" : unable ? "UNABLE PATH" :
                    slowdown > 5 && BrakeMetres > p.SpeedDistance ? "DRAG REQUIRED" :
                    beyond ? "MCP LIMIT" : Error > 100 ? "HIGH ON PATH" :
                    climb ? "CLIMB TO FIX" : "TRACK PATH";
            }
            if (!_blocked && !ResumeRequired && !low && !unable)
            {
                if (SlowForTurn) Reason="SLOW FOR TURN";
                else if (p.TurnSpace>500) Reason="TURN SPACE";
            }
            if (Holding) Vs = 0;
            else
            {
                double step = _dt * Bound(.014 * gs, 1.2, 5);
                Vs += Bound(rate - Vs, -step, step);
                Vs = Bound(Vs, Math.Min(0, (Target-altitude)*.25), Math.Max(0, (Target-altitude)*.25));
            }
            double estimate = altitude + rate * time;
            Predicted = Holding ? Target : rate < 0 ? Math.Max(Target, estimate) : Math.Min(Target, estimate);
        }
    }
}
