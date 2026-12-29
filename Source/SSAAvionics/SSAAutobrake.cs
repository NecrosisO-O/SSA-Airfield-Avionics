using System;
using System.Collections.Generic;
using System.Reflection;
using ModuleWheels;
using UnityEngine;

namespace SSAAvionics
{
    public sealed class SSAAutobrake
    {
        private const int Rto = 0, Off = 1;
        private static readonly double[] Deceleration = SSABrakeTargets.Rates;
        private readonly Vessel _vessel;
        private readonly List<Brake> _brakes = new List<Brake>();
        private double _scanIn, _groundTime, _airTime, _previousSpeed, _measuredDecel, _integral;
        private bool _armed, _engaged, _ownsGroup, _changingGroup, _takeoffSpeedReached, _landed;

        private sealed class Brake
        {
            public PartModule Module;
            public ModuleWheelBrakes Stock;
            public ModuleWheelBase StockWheel;
            public PartModule KfWheel;
            public FieldInfo Limit, Grounded;
            public PropertyInfo WheelState;
            public bool Main, Saved;
            public float Original;

            public bool OnGround => StockWheel != null ? StockWheel.isGrounded : KfWheel != null && (bool)Grounded.GetValue(KfWheel);
            public bool Usable => Module != null && (Stock != null ?
                StockWheel != null && StockWheel.InopSystems != null && !StockWheel.InopSystems.HasType(WheelSubsystem.SystemTypes.Brakes) :
                KfWheel != null && WheelState?.GetValue(KfWheel, null)?.ToString() != "BROKEN");

            public void Apply(float percent)
            {
                if (!Saved)
                {
                    Original = Stock != null ? Stock.brakeTweakable : (float)Limit.GetValue(Module);
                    Saved = true;
                }
                SetLimit(percent);
            }

            public void Restore()
            {
                if (Saved && Module != null) SetLimit(Original);
                Saved = false;
            }

            private void SetLimit(float percent)
            {
                if (Stock != null) Stock.brakeTweakable = percent;
                else Limit.SetValue(Module, percent);
            }
        }

        public SSAAutobrake(Vessel vessel) { _vessel = vessel; }
        public int Position { get; private set; } = Off;
        public bool Available => _brakes.Count > 0;
        internal bool Engaged => _engaged;
        internal bool MainContact => Available ? _brakes.Exists(b => b.Main && b.OnGround) : _vessel.Landed;
        public bool Disarmed { get; private set; }

        public void SelectStep(int direction)
        {
            if (!Available) return;
            int next = Math.Max(Rto, Math.Min(Deceleration.Length - 1, Position + direction));
            if (next == Position) return;
            bool landingModeChange = Position > Off && next > Off;
            Position = next;
            if (landingModeChange) return;

            Release();
            _armed = false;
            _takeoffSpeedReached = _landed = false;
            _groundTime = _airTime = 0;
            if (next == Off) Disarmed = false;
            else if (!Disarmed && next == Rto)
                _armed = AnyGearOnGround() && _vessel.horizontalSrfSpeed < 15;
            else if (!Disarmed)
                _armed = !AnyGearOnGround() && !_vessel.LandedOrSplashed;
        }

        internal void ManualBrakes(bool leaveGroupOn)
        {
            // Holding/releasing the (parking) brakes while RTO is merely armed for the takeoff roll is normal and must not
            // trip AUTO BRAKE DISARM; only braking against an engaged autobrake or an armed landing mode disarms it.
            if (_changingGroup || !(_engaged || (_armed && Position != Rto))) return;
            Disarm(leaveGroupOn);
        }

        public void Step(Transform aircraft)
        {
            double dt = TimeWarp.fixedDeltaTime;
            if (dt <= 0) return;
            _scanIn -= dt;
            if (_scanIn <= 0)
            {
                ScanBrakes(aircraft);
                _scanIn = 0.5;
            }

            double speed = _vessel.horizontalSrfSpeed;
            double throttle = _vessel.ctrlState.mainThrottle;
            double sample = (_previousSpeed - speed) / dt;
            _previousSpeed = speed;
            _measuredDecel += (sample - _measuredDecel) * Math.Min(1, dt / 0.25);
            if (!Available || Position == Off || Disarmed) return;

            bool gearGrounded = AnyGearOnGround();
            bool mainGrounded = _brakes.Exists(brake => brake.Main && brake.OnGround);
            if (_vessel.ActionGroups[KSPActionGroup.Brakes] != _ownsGroup && (_engaged || (_armed && Position != Rto)))
            {
                Disarm(_vessel.ActionGroups[KSPActionGroup.Brakes]);
                return;
            }

            if (_engaged)
            {
                if (throttle > 0.20 || !_brakes.TrueForAll(brake => brake.Usable)) Disarm();
                else if (speed < 2)
                {
                    Release();
                    _armed = false;
                }
                else
                {
                    float strength = Position == Rto ? 1f : LandingStrength(dt);
                    foreach (Brake brake in _brakes) brake.Apply(strength * 100f);
                }
                return;
            }

            if (Position == Rto)
            {
                if (!_armed) return;
                _airTime = gearGrounded ? 0 : _airTime + dt;
                // Real 737: RTO disarms silently after lift-off (no DISARM light); the selector stays in RTO.
                if (_airTime >= 10) { Release(); _armed = false; }
                else if (gearGrounded)
                {
                    bool rejected = _takeoffSpeedReached && throttle < 0.05;
                    _takeoffSpeedReached |= speed > 46;
                    if (rejected) Engage();
                }
                return;
            }

            if (!gearGrounded && !_vessel.LandedOrSplashed && !_landed)
                _armed = true;
            if (!_armed) return;
            _groundTime = mainGrounded ? _groundTime + dt : 0;
            _landed |= mainGrounded;
            if (_landed && throttle > 0.20) Disarm();
            else if (_groundTime >= 1 && throttle < 0.05 && speed > 15) Engage();
        }

        private float LandingStrength(double dt)
        {
            double error = Deceleration[Position] - _measuredDecel;
            double output = 0.22 * error + _integral;
            if ((output < 1 || error < 0) && (output > 0 || error > 0))
                _integral = Math.Max(0, Math.Min(1, _integral + 0.32 * error * dt));
            return Mathf.Clamp01((float)(0.22 * error + _integral));
        }

        private void Engage()
        {
            // RTO takes over even if the pilot is already braking (maximum braking is wanted); a landing mode yields to
            // manual braking.
            if (!_brakes.TrueForAll(brake => brake.Usable) || (Position != Rto && _vessel.ActionGroups[KSPActionGroup.Brakes]))
            {
                Disarm(true);
                return;
            }
            _engaged = _ownsGroup = true;
            _integral = 0;
            float strength = Position == Rto ? 1f : LandingStrength(TimeWarp.fixedDeltaTime);
            foreach (Brake brake in _brakes) brake.Apply(strength * 100f);
            SetBrakeGroup(true);
        }

        private bool AnyGearOnGround() => _brakes.Exists(brake => brake.OnGround);

        private void ScanBrakes(Transform aircraft)
        {
            for (int i = _brakes.Count - 1; i >= 0; i--)
            {
                Brake brake = _brakes[i];
                if (brake.Module != null && brake.Module.vessel == _vessel) continue;
                brake.Restore();
                _brakes.RemoveAt(i);
            }
            foreach (Part part in _vessel.parts)
                foreach (PartModule module in part.Modules)
                {
                    if (!(module is ModuleWheelBrakes) && module.moduleName != "KSPWheelBrakes") continue;
                    if (_brakes.Exists(brake => brake.Module == module)) continue;
                    if (module is ModuleWheelBrakes stock && stock.maxBrakeTorque > 0 &&
                        stock.Actions["BrakeAction"].actionGroup == KSPActionGroup.Brakes)
                    {
                        var wheel = part.Modules[stock.baseModuleIndex] as ModuleWheelBase;
                        if (wheel != null) _brakes.Add(new Brake { Module = module, Stock = stock, StockWheel = wheel });
                    }
                    else if (module.moduleName == "KSPWheelBrakes" && module.Actions["brakesAction"].actionGroup == KSPActionGroup.Brakes)
                    {
                        var wheel = SSAOverhead.ReadField(module, "controller") as PartModule;
                        if (wheel == null) continue;
                        var limit = module.GetType().GetField("brakeLimit");
                        var grounded = wheel.GetType().GetField("grounded");
                        if (limit != null && grounded != null && SSAOverhead.ReadField(module, "maxBrakeTorque") is float torque && torque > 0 &&
                            !(SSAOverhead.ReadField(module, "brakesLocked") is bool locked && locked))
                            _brakes.Add(new Brake { Module = module, KfWheel = wheel, Limit = limit, Grounded = grounded,
                                WheelState = wheel.GetType().GetProperty("wheelState") });
                    }
                }

            if (!Available)
            {
                if (_armed || _engaged) Disarm();
                return;
            }
            // Main gear is normally aft of the CoM. Use the rearmost gear station for other layouts.
            Vector3 com = (Vector3)_vessel.CoMD;
            float rearmost = float.PositiveInfinity;
            foreach (Brake brake in _brakes)
                rearmost = Mathf.Min(rearmost, Vector3.Dot(brake.Module.part.transform.position - com, aircraft.up));
            foreach (Brake brake in _brakes)
                brake.Main = Vector3.Dot(brake.Module.part.transform.position - com, aircraft.up) <= rearmost + 0.25f;
        }

        private void Disarm(bool leaveGroupOn = false)
        {
            Disarmed = Position != Off;
            Release(leaveGroupOn);
            _armed = false;
        }

        internal void Release(bool leaveGroupOn = false)
        {
            foreach (Brake brake in _brakes) brake.Restore();
            if (_ownsGroup && _vessel != null && !leaveGroupOn) SetBrakeGroup(false);
            _ownsGroup = _engaged = false;
        }

        private void SetBrakeGroup(bool active)
        {
            _changingGroup = true;
            try { _vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, active); }
            finally { _changingGroup = false; }
        }
    }
}
