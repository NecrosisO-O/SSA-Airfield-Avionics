using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Reflection bridge to MechJeb2 (verified against 2.15.3). Used by the EFB AUTOPILOT app
    /// and by the MCP-priority interlock (the MCP always wins): while the MCP autopilot is
    /// engaged, or when its disengage bar is pressed, every MechJeb program is stopped.
    /// Programs: 0 ASCENT, 1 LAND, 2 NODE, 3 RENDEZVOUS, 4 DOCKING, 5 ATTITUDE (SmartASS).
    /// </summary>
    internal sealed partial class SSAMechJeb
    {
        internal static readonly string[] ProgramNames = { "ASCENT", "LAND", "NODE", "RENDEZVOUS", "DOCKING", "ATTITUDE" };

        // SmartASS targets offered on the EFB (enum MuMech.MechJebModuleSmartASS.Target values)
        private static readonly int[] AttitudeTargets = { 0, 1, 4, 5, 6, 7, 8, 9, 12, 13, 2 };

        private static bool _resolved, _available;
        private static MethodInfo _usersAdd, _getMaster, _getModule, _landTarget, _landUntargeted, _stopLanding, _execOne, _abortNode, _engageSass;
        private static FieldInfo _users, _ascentSettingsF, _landingF, _nodeF, _targetF, _sassTarget, _ascStatus, _rvStatus, _dkStatus,
            _desiredAlt, _desiredInc, _attitudeF;
        private static PropertyInfo _enabled, _ascentP, _posTargetExists, _editVal;
        private static Type _sassTargetType;

        private readonly Vessel _vessel;
        private object _core;
        private static FieldInfo _nodeState;

        // The EFB polls the complete module list twice a second. Handoffs must see the
        // attitude controller and node executor before AA processes the next stick sample.
        internal bool Driving(out string mode)
        {
            mode = "";
            if (Core() == null) return false;
            try
            {
                object node = Field(_nodeF);
                if (On(node))
                {
                    string state=_nodeState?.GetValue(node)?.ToString();
                    mode = state=="BURN"?"NODE BURN":state=="LEAD"?"NODE LEAD":"NODE ALIGN";
                    return true;
                }
                if (!On(Field(_attitudeF)) && !(Engaged && Program >= 0 && Program <= 4 && Program != 2)) return false;
                mode = Program == 5 && ActiveAttitude != 0 ? SSAEfbRenderer.MjAttitudeName(ActiveAttitude) :
                    (Program >= 0 && Program <= 4 && Program != 2 ? ShortName : "ATTITUDE");
                return true;
            }
            catch (Exception) { return Engaged; }
        }
        private float _nextPoll;

        internal bool Present { get; private set; }
        internal bool Engaged { get; private set; }
        internal int Program { get; private set; } = -1;
        internal string Status { get; private set; } = "";
        internal int AttitudeIndex;               // EFB selection (index into AttitudeTargets)
        internal int ActiveAttitude;              // engaged SmartASS target as an AttitudeTargets index (0 = OFF)
        internal double AscentKm = 80, AscentInc;

        internal SSAMechJeb(Vessel vessel) { _vessel = vessel; }

        internal static bool Installed { get { Resolve(); return _available; } }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                Assembly asm = null;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "MechJeb2") { asm = a; break; }
                if (asm == null) return;
                const BindingFlags I = BindingFlags.Instance | BindingFlags.Public;
                Type core = asm.GetType("MuMech.MechJebCore"), cm = asm.GetType("MuMech.ComputerModule"), ext = asm.GetType("MuMech.VesselExtensions");
                Type ascS = asm.GetType("MuMech.MechJebModuleAscentSettings"), ascB = asm.GetType("MuMech.MechJebModuleAscentBaseAutopilot");
                Type land = asm.GetType("MuMech.MechJebModuleLandingAutopilot"), node = asm.GetType("MuMech.MechJebModuleNodeExecutor");
                Type sass = asm.GetType("MuMech.MechJebModuleSmartASS"), tgt = asm.GetType("MuMech.MechJebModuleTargetController");
                Type rv = asm.GetType("MuMech.MechJebModuleRendezvousAutopilot"), dk = asm.GetType("MuMech.MechJebModuleDockingAutopilot");
                Type ed = asm.GetType("MuMech.EditableDoubleMult");
                _getMaster = ext.GetMethod("GetMasterMechJeb", BindingFlags.Static | BindingFlags.Public);
                _getModule = core.GetMethod("GetComputerModule", new[] { typeof(string) });
                _enabled = cm.GetProperty("Enabled", I);
                _users = cm.GetField("Users", I);
                _usersAdd = _users?.FieldType.GetMethod("Add", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(object) }, null);
                _ascentSettingsF = core.GetField("AscentSettings", I);
                _ascentP = core.GetProperty("Ascent", I);
                _landingF = core.GetField("Landing", I);
                _nodeF = core.GetField("Node", I);
                _nodeState = node.GetField("State", I);
                _targetF = core.GetField("Target", I);
                _attitudeF = core.GetField("Attitude", I);
                _desiredAlt = ascS.GetField("DesiredOrbitAltitude", I);
                _desiredInc = ascS.GetField("DesiredInclination", I);
                _ascStatus = ascB.GetField("Status", I);
                _landTarget = land.GetMethod("LandAtPositionTarget", I);
                _landUntargeted = land.GetMethod("LandUntargeted", I);
                _stopLanding = land.GetMethod("StopLanding", I);
                _execOne = node.GetMethod("ExecuteOneNode", I, null, new[] { typeof(object) }, null);
                _abortNode = node.GetMethod("Abort", I, null, Type.EmptyTypes, null);
                _sassTarget = sass.GetField("target", I);
                _sassTargetType = sass.GetNestedType("Target");
                _engageSass = sass.GetMethod("Engage", I);
                _posTargetExists = tgt.GetProperty("PositionTargetExists", I);
                _rvStatus = rv.GetField("status", I);
                _dkStatus = dk.GetField("status", I);
                _editVal = ed.GetProperty("Val", I);
                _available = _getMaster != null && _getModule != null && _enabled != null && _users != null && _usersAdd != null;
                if (!_available) Debug.LogWarning("[SSAAvionics] MechJeb bridge: required members missing");
            }
            catch (Exception ex)
            {
                _available = false;
                Debug.LogWarning("[SSAAvionics] MechJeb bridge unavailable: " + ex.Message);
            }
        }

        private object Core()
        {
            if (!Installed || _vessel == null) return null;
            try
            {
                if (_core == null || ((PartModule)_core).vessel != _vessel) _core = _getMaster.Invoke(null, new object[] { _vessel });
            }
            catch (Exception) { _core = null; }
            return _core;
        }

        private object Module(string name) => Core() is object c ? _getModule.Invoke(c, new object[] { name }) : null;
        private object Field(FieldInfo f) => Core() is object c && f != null ? f.GetValue(c) : null;
        private object Ascent() => Core() is object c && _ascentP != null ? _ascentP.GetValue(c, null) : null;
        private bool On(object module) => module != null && (bool)_enabled.GetValue(module, null);

        private object ProgramModule(int p)
        {
            switch (p)
            {
                case 0: return Ascent();
                case 1: return Field(_landingF);
                case 2: return Field(_nodeF);
                case 3: return Module("MechJebModuleRendezvousAutopilot");
                case 4: return Module("MechJebModuleDockingAutopilot");
                default: return Module("MechJebModuleSmartASS");
            }
        }

        private int SassTarget()
        {
            object s = Module("MechJebModuleSmartASS");
            if (s == null || _sassTarget == null) return 0;
            int t = Convert.ToInt32(_sassTarget.GetValue(s));
            return t != 0 && On(Field(_attitudeF)) ? t : 0;
        }

        /// <summary>2 Hz status poll (cheap reflection).</summary>
        internal void Poll()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextPoll) return;
            _nextPoll = now + 0.5f;
            try
            {
                Present = Core() != null;
                Engaged = false;
                Program = -1;
                Status = "";
                if (!Present) return;
                for (int p = 0; p < 5; p++)
                {
                    if (!On(ProgramModule(p))) continue;
                    Engaged = true;
                    Program = p;
                    break;
                }
                int t = SassTarget();
                ActiveAttitude = Math.Max(0, Array.IndexOf(AttitudeTargets, t));
                if (!Engaged && t != 0) { Engaged = true; Program = 5; }
                if (Program == 0) Status = _ascStatus?.GetValue(Ascent()) as string ?? "";
                else if (Program == 3) Status = _rvStatus?.GetValue(ProgramModule(3)) as string ?? "";
                else if (Program == 4) Status = _dkStatus?.GetValue(ProgramModule(4)) as string ?? "";
                else if (Program == 5) Status = SSAEfbRenderer.MjAttitudeName(ActiveAttitude);
                object settings = Field(_ascentSettingsF);
                if (settings != null && Program != 0)
                {
                    // show MechJeb's own ascent settings until the EFB changes them
                    if (_desiredAlt != null) AscentKm = Math.Round((double)_editVal.GetValue(_desiredAlt.GetValue(settings), null) / 1000.0);
                    if (_desiredInc != null) AscentInc = (double)_editVal.GetValue(_desiredInc.GetValue(settings), null);
                }
            }
            catch (Exception ex)
            {
                Present = false;
                Debug.LogWarning("[SSAAvionics] MechJeb poll failed: " + ex.Message);
                _nextPoll = now + 10f;
            }
        }

        internal string ShortName => Program >= 0 ? ProgramNames[Program] : "";

        // The post key must see a change of owner immediately. Never call StopAll
        // while checking it: that would interrupt a rendezvous or an ascent.
        internal bool NodeStatus(out bool running, out bool busy)
        {
            running = busy = false;
            if (Core() == null || _execOne == null || _abortNode == null) return false;
            try
            {
                object node = Field(_nodeF);
                if (node == null) return false;
                running = On(node);
                busy = !running && (On(Field(_attitudeF)) || (Engaged && Program != 2));
                return true;
            }
            catch (Exception) { return false; }
        }

        internal bool CommandNode(ManeuverNode expected, bool abort)
        {
            if (!NodeStatus(out bool running, out bool busy) || running != abort || busy) return false;
            try
            {
                object node = Field(_nodeF);
                if (abort) _abortNode.Invoke(node, null);
                else
                {
                    if (expected == null || NextNode != expected || On(Ascent()) || On(Field(_landingF)) ||
                        On(ProgramModule(3)) || On(ProgramModule(4))) return false;
                    _execOne.Invoke(node, new object[] { this });
                }
                _nextPoll = 0;
                return On(node) != abort;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] MJ NODE: " + ex.GetBaseException().Message);
                return false;
            }
        }

        /// <summary>Stops every MechJeb program (MCP priority / disengage). Returns true if something was running.</summary>
        internal bool StopAll()
        {
            if (Core() == null) return false;
            bool was = false;
            try
            {
                object asc = Ascent();
                if (On(asc)) { ((IList)_users.GetValue(asc)).Clear(); _enabled.SetValue(asc, false, null); was = true; }
                object land = Field(_landingF);
                if (On(land)) { _stopLanding?.Invoke(land, null); was = true; }
                object node = Field(_nodeF);
                if (On(node)) { _abortNode?.Invoke(node, null); was = true; }
                foreach (string n in new[] { "MechJebModuleRendezvousAutopilot", "MechJebModuleDockingAutopilot", "MechJebModuleAirplaneAutopilot",
                                             "MechJebModuleSpinupController" })
                {
                    object m = Module(n);
                    if (!On(m)) continue;
                    ((IList)_users.GetValue(m)).Clear();
                    _enabled.SetValue(m, false, null);
                    was = true;
                }
                if (SassTarget() != 0) { SetAttitude(0); was = true; }
            }
            catch (Exception ex) { Debug.LogWarning("[SSAAvionics] MechJeb stop failed: " + ex.Message); }
            _nextPoll = 0;
            if (was) { Engaged = false; Program = -1; ActiveAttitude = 0; }
            return was;
        }

        /// <summary>Starts program p. Returns null on success, else a short reason for the EFB toast.</summary>
        internal string Engage(int p)
        {
            if (Core() == null) return "MechJeb 不可用";
            try
            {
                StopAll();
                object owner = this;
                switch (p)
                {
                    case 0:
                    {
                        object settings = Field(_ascentSettingsF);
                        _editVal.SetValue(_desiredAlt.GetValue(settings), AscentKm * 1000.0, null);
                        _editVal.SetValue(_desiredInc.GetValue(settings), AscentInc, null);
                        object asc = Ascent();
                        _usersAdd.Invoke(_users.GetValue(asc), new[] { owner });
                        break;
                    }
                    case 1:
                    {
                        object land = Field(_landingF), tgt = Field(_targetF);
                        bool hasTarget = tgt != null && _posTargetExists != null && (bool)_posTargetExists.GetValue(tgt, null);
                        (hasTarget ? _landTarget : _landUntargeted).Invoke(land, new[] { owner });
                        break;
                    }
                    case 2:
                        if (_vessel.patchedConicSolver == null || _vessel.patchedConicSolver.maneuverNodes.Count == 0) return "没有机动节点";
                        _execOne.Invoke(Field(_nodeF), new[] { owner });
                        break;
                    case 3:
                    case 4:
                    {
                        if (FlightGlobals.fetch.VesselTarget == null) return "没有目标";
                        object m = ProgramModule(p);
                        _usersAdd.Invoke(_users.GetValue(m), new[] { owner });
                        break;
                    }
                    default:
                        SetAttitude(AttitudeIndex);
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] MechJeb engage " + p + " failed: " + ex);
                return "MechJeb 启动失败";
            }
            _nextPoll = 0;
            return null;
        }

        private void SetAttitude(int index)
        {
            object s = Module("MechJebModuleSmartASS");
            if (s == null || _sassTargetType == null) return;
            _sassTarget.SetValue(s, Enum.ToObject(_sassTargetType, AttitudeTargets[Mathf.Clamp(index, 0, AttitudeTargets.Length - 1)]));
            _engageSass.Invoke(s, new object[] { true });
        }

        internal ManeuverNode NextNode
        {
            get
            {
                var nodes = _vessel?.patchedConicSolver?.maneuverNodes;
                return nodes != null && nodes.Count > 0 ? nodes[0] : null;
            }
        }
        internal bool HasNode => NextNode != null;
    }
}
