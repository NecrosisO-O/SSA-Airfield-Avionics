using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    [Flags]
    internal enum SSALoss { None = 0, Equipment = 1, Gear = 2, Engine = 4, Structure = 8, Breakup = 16 }

    internal sealed class SSACas
    {
        private struct Alert
        {
            internal SSACasLevel Level;
            internal string Text;
            internal long Started;
            internal bool Seen, Acknowledged;
        }

        private sealed class Priority : IComparer<Alert>
        {
            public int Compare(Alert a, Alert b)
            {
                int severity = b.Level.CompareTo(a.Level);
                if (severity != 0) return severity;
                if (a.Text == BreakupText && b.Text != BreakupText) return -1;
                if (b.Text == BreakupText && a.Text != BreakupText) return 1;
                return b.Started.CompareTo(a.Started);
            }
        }

        private static readonly Priority Order = new Priority();
        private readonly Dictionary<(string Code, int Channel, uint Part), Alert> _active =
            new Dictionary<(string, int, uint), Alert>();
        private readonly List<(string Code, int Channel, uint Part)> _keys = new List<(string, int, uint)>();
        private readonly List<Alert> _ordered = new List<Alert>();
        private long _sequence;
        private float _recallTime;
        private bool _recalling, _separateElectricFault;
        internal SSACasMessage[] Messages { get; private set; } = new SSACasMessage[32];
        internal int Offset { get; private set; }
        internal int Count { get; private set; }

        private const string BreakupText = "AIRFRAME BREAKUP";
        private SSALoss _loss;
        private bool _brokenWheel;
        internal bool AirframeBreakup => _loss == SSALoss.Breakup;
        internal bool StructureWarning => Unacknowledged("breakup") || Unacknowledged("structure") || Unacknowledged("eng-loss");
        internal int StructureSerial { get; private set; }

        // Keep confirmed physical losses latched for this vehicle. An intact wheel can be repaired in flight.
        internal void RecordDamage(SSALoss loss, bool brokenWheel)
        {
            if (AirframeBreakup || (loss == SSALoss.None && brokenWheel == _brokenWheel)) return;
            _brokenWheel = brokenWheel;
            if ((loss & SSALoss.Breakup) != 0)
            {
                _active.Remove(("equipment", 0, 0));
                _active.Remove(("gear-damage", 0, 0));
                _active.Remove(("eng-loss", 0, 0));
                _active.Remove(("structure", 0, 0));
                _loss = SSALoss.Breakup;
                StructureSerial++;
            }
            else
            {
                // Another physical loss after ACK must rearm even if the message text is identical.
                if ((loss & SSALoss.Equipment) != 0 && !Unacknowledged("equipment")) _active.Remove(("equipment", 0, 0));
                if ((loss & SSALoss.Gear) != 0 && !Unacknowledged("gear-damage")) _active.Remove(("gear-damage", 0, 0));
                bool newEngine = (loss & SSALoss.Engine) != 0 && !Unacknowledged("eng-loss");
                bool newStructure = (loss & SSALoss.Structure) != 0 && !Unacknowledged("structure");
                if (newEngine) _active.Remove(("eng-loss", 0, 0));
                if (newStructure) _active.Remove(("structure", 0, 0));
                if (newEngine || newStructure) StructureSerial++;
                _loss |= loss;
                if ((_loss & SSALoss.Gear) == 0 && !brokenWheel) _active.Remove(("gear-damage", 0, 0));
            }
            if (StructureWarning || (loss & (SSALoss.Engine | SSALoss.Structure | SSALoss.Breakup)) != 0)
                Offset = 0;
            DamageMessages();
        }

        private void DamageMessages()
        {
            Set("equipment", "EQUIP DAMAGE", SSACasLevel.Caution, (_loss & SSALoss.Equipment) != 0);
            Set("gear-damage", "GEAR DAMAGE", SSACasLevel.Caution, !AirframeBreakup && (_brokenWheel || (_loss & SSALoss.Gear) != 0));
            Set("eng-loss", "ENGINE SEPARATION", SSACasLevel.Warning, (_loss & SSALoss.Engine) != 0);
            Set("structure", "STRUCTURAL DAMAGE", SSACasLevel.Warning, (_loss & SSALoss.Structure) != 0);
            Set("breakup", BreakupText, SSACasLevel.Warning, AirframeBreakup);
        }

        internal void Set(string code, string text, SSACasLevel level, bool active)
        {
            // LOW EC and BUS OVLD already have a specific entry. An independent equipment
            // fault, standby power or load shed still raises the six-pack caution.
            if (code == "SP_ELEC" && !_separateElectricFault) return;
            if (active) Mark((code, 0, 0), text, level);
        }

        internal void Set(int channel, uint part, string text, SSACasLevel level, bool active)
        {
            if (active) Mark((null, channel, part), text, level);
        }

        private void Mark((string, int, uint) key, string text, SSACasLevel level)
        {
            if (!_active.TryGetValue(key, out Alert alert))
            {
                bool downgrade = key.Item1 == "discharge" && _active.ContainsKey(("bus", 0, 0));
                alert = new Alert { Level = level, Started = ++_sequence, Acknowledged = downgrade };
                if (level == SSACasLevel.Caution && !downgrade)
                {
                    NewCautions++;
                    Debug.Log($"[SSA CAS] caution={text} code={key.Item1} channel={key.Item2} part={key.Item3}");
                }
            }
            alert.Seen = true;
            alert.Text = text;
            _active[key] = alert;
        }

        internal bool Unacknowledged(SSACasLevel level)
        {
            foreach (Alert alert in _active.Values)
                if (alert.Level == level && !alert.Acknowledged) return true;
            return false;
        }

        /// <summary>Count of cautions raised so far (S5 caution chime edge detector).</summary>
        internal int NewCautions { get; private set; }

        /// <summary>Unacknowledged red warning that sounds the master warning tone: not A/P DISENGAGED (own wailer) and
        /// not STALL (own voice); fire warnings are handled by the caller (bell instead of the tone).</summary>
        internal bool UnacknowledgedTone()
        {
            foreach (var entry in _active)
                if (entry.Value.Level == SSACasLevel.Warning && !entry.Value.Acknowledged &&
                    entry.Key.Code != "ap" && entry.Key.Code != "stall") return true;
            return false;
        }

        internal bool Unacknowledged(string code) =>
            (_active.TryGetValue((code, 0, 0), out Alert alert) && !alert.Acknowledged) ||
            (code == "SP_ELEC" && _active.TryGetValue(("discharge", 0, 0), out alert) && !alert.Acknowledged);

        internal string ElectricAck(SSAElectricLevel level)
        {
            // The recorder runs faster than CAS. Never attach an old amber ACK to a new red event.
            if (level < SSAElectricLevel.Caution) return "";
            string code = level == SSAElectricLevel.Warning ? "bus" : "discharge";
            if (!_active.TryGetValue((code, 0, 0), out Alert a)) return "PENDING";
            return a.Acknowledged ? "ACK" : "NEW";
        }

        internal void Acknowledge(SSACasLevel level)
        {
            _keys.Clear();
            foreach (var entry in _active)
                if (entry.Value.Level == level && !entry.Value.Acknowledged) _keys.Add(entry.Key);
            foreach (var key in _keys)
            {
                Alert alert = _active[key];
                alert.Acknowledged = true;
                _active[key] = alert;
            }
        }

        internal void Update(SSAVesselState s)
        {
            Vessel vessel = s.Vessel;
            var ovh = s.Ovh;
            bool airborne = !vessel.Landed && !vessel.Splashed;
            bool atmosphere = vessel.mainBody != null && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth;
            _separateElectricFault = ovh.SeparateElectricFault;
            DamageMessages();
            ovh.AddOverheadCas(this);
            bool inbound=s.Entry.Active || (airborne && vessel.mainBody.atmosphere && vessel.verticalSpeed < -1 &&
                vessel.altitude < vessel.mainBody.atmosphereDepth + 15000 && vessel.srfSpeed > 800);
            Set("extstow",ovh.ExternalNote??"EXT CONFIG",SSACasLevel.Advisory,inbound && ovh.ExternalNote!=null);
            s.DisplayEngines.AddCas(this);
            Set("stall", "STALL WARNING", SSACasLevel.Warning, ovh.StallTestActive || s.StallWarning);
            Set("thermal", "THERMAL OVHT", SSACasLevel.Warning, s.PeakSkinHeatFrac > .8 || s.PeakIntHeatFrac > .8);
            Set("bus", "LOW ELECTRIC BUS", SSACasLevel.Warning, ovh.Electric.Level == SSAElectricLevel.Warning);
            Set("ap", "A/P DISENGAGED", SSACasLevel.Warning, s.Afds.ApDisengagedBar);
            Set("gear", "CHECK LANDING GEAR", SSACasLevel.Caution, airborne && atmosphere && ovh.DisplayGear.Present != 0 &&
                s.RadarAltM < 180 && vessel.verticalSpeed < -2 && !vessel.ActionGroups[KSPActionGroup.Gear]);
            Set("discharge", "ELEC DISCHARGE", SSACasLevel.Caution, ovh.Electric.Level == SSAElectricLevel.Caution);
            Set("discharging", "ELEC DISCHARGING", SSACasLevel.Memo, ovh.Electric.Level == SSAElectricLevel.Discharging);

            Set("airbrakes", "AIRBRK DEPLOYED", SSACasLevel.Advisory, s.AirbrakesDeployed);
            Set("drag_out", "DRAG CHUTE OUT", SSACasLevel.Warning, ovh.Drag.Warning);
            Set("chute", ovh.DragMessage, SSACasLevel.Advisory, ovh.DragMessage != null && !ovh.Drag.Warning && !ovh.Roll.Asymmetric);
            Set("main_chute", ovh.MainMessage, SSACasLevel.Advisory, ovh.MainMessage != null);
            Set("drag_asym", ovh.LeftOut ? "DRAG R NOT OUT" : "DRAG L NOT OUT",
                SSACasLevel.Caution, ovh.Roll.Asymmetric);
            Set("stage", "STAGE ARMED", SSACasLevel.Advisory, s.StageArmed);
            Set("fc", "FUEL CELL ON", SSACasLevel.Memo, ovh.DisplayFuelCell);
            Set("cargo", "CARGO BAY OPEN", SSACasLevel.Memo, s.CargoBaysOpen);
            Set("gear-green", "GEAR 3 GREEN", SSACasLevel.Memo, ovh.DisplayGear.Down == 7);
            if (s.Runway.LocValid)
            {
                RunwaySpec runway = s.Runway.ActiveRunway;
                if (_lockedRunway != runway) { _lockedRunway = runway; _runwayMemo = runway.ShortId + " LOCKED"; }
                Set("runway", _runwayMemo, SSACasLevel.Memo, true);
            }
            Set("rad", "RADIATORS EXT", SSACasLevel.Memo, s.RadiatorsDeployed);
            if (s.Gpws != null)
            {
                Set("gpws-inop", "GPWS INOP", SSACasLevel.Caution, s.Gpws.Inop);
                Set("gear-inhib", "GEAR INHIB", SSACasLevel.Memo, s.Gpws.GearInhibit);
                Set("terr-inhib", "TERR INHIB", SSACasLevel.Memo, s.Gpws.TerrInhibit);
                Set("raas-inhib", "RAAS INHIB", SSACasLevel.Memo, s.Gpws.RaasInhibit);
                Set("steep-app", "STEEP APP", SSACasLevel.Memo, s.Gpws.Steep);
            }
            Set("sas", "SAS ON", SSACasLevel.Memo, vessel.ActionGroups[KSPActionGroup.SAS]);
            Set("rcs", "RCS ON", SSACasLevel.Memo, vessel.ActionGroups[KSPActionGroup.RCS]);
            Publish(s);
        }

        private RunwaySpec _lockedRunway;
        private string _runwayMemo;

        private void Publish(SSAVesselState state)
        {
            _ordered.Clear();
            _keys.Clear();
            foreach (var entry in _active) _keys.Add(entry.Key);
            foreach (var key in _keys)
            {
                Alert alert = _active[key];
                if (!alert.Seen) _active.Remove(key);
                else
                {
                    _ordered.Add(alert);
                    alert.Seen = false;
                    _active[key] = alert;
                }
            }
            _ordered.Sort(Order);
            int count = state.LampTestActive ? 3 : _ordered.Count;
            if (Messages.Length < count) Messages = new SSACasMessage[Math.Max(Messages.Length * 2, count)];
            Count = count;
            if (state.LampTestActive)
            {
                Messages[0] = new SSACasMessage(SSACasLevel.Warning, "LAMP TEST ACTIVE");
                Messages[1] = new SSACasMessage(SSACasLevel.Caution, "CAS ANNUNCIATOR OK");
                Messages[2] = new SSACasMessage(SSACasLevel.Memo, "ALL BUSES NOMINAL");
            }
            else for (int i = 0; i < count; i++) Messages[i] = new SSACasMessage(_ordered[i].Level, _ordered[i].Text);
            if (Offset >= count || Time.realtimeSinceStartup > _recallTime) Offset = 0;
            state.CasAlerts.Clear();
            for (int i = 0; i < count; i++) state.CasAlerts.Add((Math.Max(0, (int)Messages[i].Level - 1), Messages[i].Text));
        }

        internal void Recall()
        {
            float now = Time.realtimeSinceStartup;
            int rows = SSAEicasRenderer.CasRows - 1;
            Offset = _recalling && now < _recallTime && Count > SSAEicasRenderer.CasRows && Offset + rows < Count ? Offset + rows : 0;
            _recallTime = now + 8;
            _recalling = true;
        }
    }
}

