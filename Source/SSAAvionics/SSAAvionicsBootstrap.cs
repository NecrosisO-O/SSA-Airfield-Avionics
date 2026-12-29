using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MoonSharp.Interpreter;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Installs the Harmony bridge into MASFlightComputer.Start() so that every MAS flight computer
    /// automatically exposes the native high-speed `ssa.*` proxy table before any MASMonitor or
    /// MASComponent compiles its variables or scripts.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class SSAAvionicsBootstrap : MonoBehaviour
    {
        private static bool _patched;
        private static readonly Dictionary<int, SSAVesselState> VesselStates = new Dictionary<int, SSAVesselState>();
        private static readonly Dictionary<int, SSAMasProxy> FcProxies = new Dictionary<int, SSAMasProxy>();

        private static FieldInfo _fiRegisteredTables;
        private static FieldInfo _fiScript;
        private static Type _tRegisteredTable;
        private static ConstructorInfo _ciRegisteredTable;
        private static bool _userDataRegistered;

        private void Awake()
        {
            if (_patched) return;
            _patched = true;
            DontDestroyOnLoad(gameObject);

            try
            {
                Type fcType = AccessTools.TypeByName("AvionicsSystems.MASFlightComputer");
                _tRegisteredTable = AccessTools.TypeByName("AvionicsSystems.MASRegisteredTable");
                if (fcType == null || _tRegisteredTable == null)
                {
                    Debug.LogError("[SSAAvionics] AvionicsSystems.MASFlightComputer not found; MAS proxy bridge inactive.");
                    return;
                }

                _fiRegisteredTables = AccessTools.Field(fcType, "registeredTables");
                _fiScript = AccessTools.Field(fcType, "script");
                _ciRegisteredTable = _tRegisteredTable.GetConstructor(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(object) },
                    null);

                if (_fiRegisteredTables == null || _fiScript == null || _ciRegisteredTable == null)
                {
                    Debug.LogError("[SSAAvionics] Failed to resolve MASFlightComputer internal fields.");
                    return;
                }

                var harmony = new Harmony("com.ssa.avionics.masbridge");
                MethodInfo startMethod = AccessTools.Method(fcType, "Start");
                MethodInfo fixedMethod = AccessTools.Method(fcType, "FixedUpdate");

                if (startMethod != null)
                {
                    harmony.Patch(
                        startMethod,
                        postfix: new HarmonyMethod(typeof(SSAAvionicsBootstrap), nameof(OnFlightComputerStartPostfix)));
                }
                if (fixedMethod != null)
                {
                    harmony.Patch(
                        fixedMethod,
                        postfix: new HarmonyMethod(typeof(SSAAvionicsBootstrap), nameof(OnFlightComputerFixedUpdatePostfix)));
                }
                harmony.Patch(AccessTools.Method(typeof(ActionGroupList), nameof(ActionGroupList.ToggleGroup)),
                    prefix: new HarmonyMethod(typeof(SSAAvionicsBootstrap), nameof(OnActionGroupToggle)));
                harmony.Patch(AccessTools.Method(typeof(ActionGroupList), nameof(ActionGroupList.SetGroup)),
                    prefix: new HarmonyMethod(typeof(SSAAvionicsBootstrap), nameof(OnActionGroupSet)));
                GameEvents.onGameSceneLoadRequested.Add(OnSceneChanging);
                GameEvents.onVesselChange.Add(OnVesselChanged);
                GameEvents.OnVesselRollout.Add(OnRollout);
                GameEvents.OnCameraChange.Add(OnCameraChanged);
                SSAStructure.Install();

                Debug.Log("[SSAAvionics] Harmony MASFlightComputer bridge installed cleanly.");
                SSAEntryController.Install(harmony);
                SSAIvaEye.Install(harmony);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void OnApplicationQuit()
        {
            SSAStructure.Reset();
            // Leaving flight through Application.Quit bypasses the scene-load event.
            // Close the writers while vessel state is still available.
            foreach (var state in VesselStates.Values)
            {
                state.Afds.CloseTrace();
                state.Ovh.CloseFdr();
            }
        }

        private void OnSceneChanging(GameScenes scene)
        {
            SSAWindowCut.Restore();
            SSAGlassView.Clear();
            SSACabinLight.Clear();
            SSAStructure.Reset();
            SSAAural.ResetEmergency();
            foreach (var state in VesselStates.Values) ReleaseSystems(state);
            VesselStates.Clear();
            FcProxies.Clear();
        }

        private static void ReleaseSystems(SSAVesselState state)
        {
            state.Entry.Release();
            state.Afds.EndFlight(state.Vessel);
            state.Autobrake.Release();
            state.Ovh.OnDestroy();
            state.Gpws.Aural.Destroy();
        }

        internal static bool UsesSuperGlass(Part part)
        {
            if (part == null || part.State == PartStates.DEAD) return false;
            if (part.internalModel != null) return part.internalModel.internalName == SSAGlassView.Internal;
            // Reviva knows the selection even before KSP creates the interior.
            return part.Modules != null && part.Modules.Contains("ModuleIVASwitch") &&
                (SSAOverhead.ReadField(part.Modules["ModuleIVASwitch"], "internalName") as string) == SSAGlassView.Internal;
        }

        private void FixedUpdate()
        {
            // A detached cockpit may never call the MAS hook on the old vessel again.
            // Check the last computer first and scan other cockpits only when it is gone.
            if (!HighLogic.LoadedSceneIsFlight) return;
            var v = FlightGlobals.ActiveVessel;
            if (v == null || !v.loaded || v.packed || !VesselStates.TryGetValue(v.GetInstanceID(), out var state)) return;
            var part = state.FcPart;
            if (ReferenceEquals(part, null) || (UsesSuperGlass(part) && part.vessel == v)) return;
            foreach (var other in v.parts)
                if (UsesSuperGlass(other) && other.vessel == v) return;

            VesselStates.Remove(v.GetInstanceID());
            SSAStructure.Reset();
            ReleaseSystems(state);
        }

        private void OnCameraChanged(CameraManager.CameraMode mode)
        {
            try { SSAWindowCut.Refresh(); }
            catch (Exception ex) { Debug.LogError("[SSAAvionics] Window view: " + ex); }
            RefreshCabinView();
        }

        /// <summary>New cabins get their glass and their ambient light.</summary>
        internal static void RefreshCabinView()
        {
            SSAIvaDepth.Attach();
            // Fit the optics before the light pass sees their stock placeholders (the edge starts as KSP/Specular).
            try { SSAGlassView.Refresh(); }
            catch (Exception ex) { SSAGlassView.Fail(ex); }
            try { SSACabinLight.Refresh(); }
            catch (Exception ex) { SSACabinLight.Fail(ex); }
        }

        private void LateUpdate()
        {
            try { SSACabinLight.Frame(); }
            catch (Exception ex) { SSACabinLight.Fail(ex); }
            try { SSAGlassView.Frame(); }
            catch (Exception ex) { SSAGlassView.Fail(ex); }
        }

        /// <summary>Electric power on the vessel's cockpit bus; true before the first scan.</summary>
        internal static bool Powered(Vessel vessel)
        {
            foreach (var state in VesselStates.Values)
                if (state.Vessel == vessel && state.Ovh != null) return state.Ovh.PoweredBus;
            return true;
        }

        /// <summary>Wanted ambient light 0..1 (FLOOD knob); its default before the first scan.</summary>
        internal static float AmbientLight(Vessel vessel)
        {
            foreach (var state in VesselStates.Values)
                if (state.Vessel == vessel && state.Ovh != null) return state.Ovh.AmbientLight;
            return 0.55f;
        }

        private void OnRollout(ShipConstruct ship)
        {
            try { SSAOverhead.Rollout(ship); }
            catch (Exception ex) { Debug.LogError("[SSAAvionics] Engine rollout: " + ex); }
        }

        private void OnVesselChanged(Vessel active)
        {
            SSAStructure.Switch(active);
            foreach (var state in VesselStates.Values)
                if (state.Vessel != active)
                {
                    state.Deck.ReleaseRadio();
                    state.Entry.Release();
                    state.Afds.EndFlight(state.Vessel);
                    state.Autobrake.Release();
                }
        }

        private static void OnActionGroupToggle(ActionGroupList __instance, KSPActionGroup group)
        {
            if (group == KSPActionGroup.Brakes && __instance.v != null &&
                VesselStates.TryGetValue(__instance.v.GetInstanceID(), out var state))
                state.Autobrake.ManualBrakes(false);
        }

        private static void OnActionGroupSet(ActionGroupList __instance, KSPActionGroup group)
        {
            if (group == KSPActionGroup.Brakes && __instance[group] && __instance.v != null &&
                VesselStates.TryGetValue(__instance.v.GetInstanceID(), out var state))
                state.Autobrake.ManualBrakes(true);
        }

        internal static SSAEntryController Controller(Vessel v) =>
            v != null && v == FlightGlobals.ActiveVessel && VesselStates.TryGetValue(v.GetInstanceID(), out var s)
            && s.Vessel == v ? s.Entry : null;

        internal static SSAVesselState GetOrCreateVesselState(Vessel vessel)
        {
            if (vessel == null) return null;
            int key = vessel.GetInstanceID();
            SSAVesselState state;
            if (!VesselStates.TryGetValue(key, out state) || state.Vessel != vessel)
            {
                state = new SSAVesselState(vessel);
                VesselStates[key] = state;
            }
            return state;
        }

        private static void OnFlightComputerStartPostfix(PartModule __instance)
        {
            try
            {
                if (__instance == null || __instance.vessel == null) return;
                EnsureUserDataRegistered();

                object tablesObj = _fiRegisteredTables.GetValue(__instance);
                var script = _fiScript.GetValue(__instance) as Script;
                if (tablesObj == null || script == null) return;

                var state = GetOrCreateVesselState(__instance.vessel);
                var proxy = new SSAMasProxy(__instance, state);
                FcProxies[__instance.GetInstanceID()] = proxy;

                // Register in MAS native compiled expression table (`ssa.*`) AND MoonSharp Lua global (`ssa`)
                object regTable = _ciRegisteredTable.Invoke(new object[] { proxy });
                var indexer = tablesObj.GetType().GetProperty("Item");
                if (indexer != null)
                {
                    indexer.SetValue(tablesObj, regTable, new object[] { "ssa" });
                }
                script.Globals["ssa"] = proxy;

                Debug.Log($"[SSAAvionics] Registered ssa.* proxy on {__instance.vessel.vesselName} ({__instance.part?.partInfo?.name}).");
            }
            catch (Exception ex)
            {
                Debug.LogError("[SSAAvionics] Error injecting ssa.* proxy into MASFlightComputer: " + ex);
            }
        }

        private static void OnFlightComputerFixedUpdatePostfix(PartModule __instance)
        {
            try
            {
                if (__instance == null || __instance.vessel == null) return;
                // Reviva also gives stock interiors a MAS computer. Keep the proxy
                // available for IVA switching, but only run systems from a SuperGlass deck.
                if (__instance.vessel != FlightGlobals.ActiveVessel || !UsesSuperGlass(__instance.part)) return;

                var state = GetOrCreateVesselState(__instance.vessel);
                // A flight computer can survive a change of vessel (docking or separation).
                // MAS keeps its proxy object, so rebind it to the state used by the displays.
                if (state != null && FcProxies.TryGetValue(__instance.GetInstanceID(), out var proxy))
                    proxy.Bind(state);
                SSAStructure.Step(state, __instance.part);
                state?.StepFixedUpdate(__instance);
            }
            catch (Exception ex)
            {
                // Throttle noisy physics-tick logs
                if ((Time.frameCount & 255) == 0)
                    Debug.LogError("[SSAAvionics] FixedUpdate error: " + ex.Message);
            }
        }

        private static void EnsureUserDataRegistered()
        {
            if (_userDataRegistered) return;
            _userDataRegistered = true;
            try
            {
                UserData.RegisterType<SSAMasProxy>();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] MoonSharp UserData.RegisterType warning: " + ex.Message);
            }
        }
    }
}
