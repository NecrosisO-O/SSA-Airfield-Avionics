using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAAural
    {
        // A destroyed flight computer won't receive another physics tick. Remember
        // the last active cockpit's mix before KSP detaches or destroys its part.
        static SSAAural emergencyOwner;
        static float emergencyGain;
        static int lastLiveFrame;
        static AudioSource tail;

        internal void RememberEmergencyMix(bool hornCut, bool breakupWarning)
        {
            if (_vessel == null || _vessel != FlightGlobals.ActiveVessel) return;
            // The structural loss and loss of bus power may occur on the same tick.
            if (!Enabled && breakupWarning && !hornCut) CrashTail(_vessel);
            emergencyOwner = this;
            emergencyGain = Enabled && !hornCut ? Level(1f) : 0f;
            lastLiveFrame = Time.frameCount;
        }

        static partial void OnEmergencyStop(Vessel v)
        {
            if (v == null || v.state == Vessel.State.DEAD) CrashTail(v);
        }

        internal static void CrashTail(Vessel v)
        {
            // Unity may already report a destroyed vessel as null. Compare the
            // managed references so that debris and other vessels cannot trigger it.
            if (ReferenceEquals(v, null) || !ReferenceEquals(v, emergencyOwner?._vessel)) return;
            emergencyOwner.StopAll();
            emergencyOwner.ReleaseRadio?.Invoke();
            if (emergencyGain <= 0 || !HighLogic.LoadedSceneIsFlight || FlightDriver.Pause ||
                Time.frameCount - lastLiveFrame > 12 || tail != null) return;
            Clip alarm = Find("structural_alarm");
            if (alarm == null || alarm.Audio == null) return;
            var host = new GameObject("SSA emergency sound");
            tail = host.AddComponent<AudioSource>();
            tail.playOnAwake = false;
            tail.spatialBlend = 0;
            tail.priority = 8;
            tail.bypassListenerEffects = true;
            tail.volume = Mathf.Clamp01(emergencyGain * alarm.Gain);
            emergencyGain = 0;
            tail.clip = alarm.Audio;
            tail.loop = false;
            tail.Play();
            host.AddComponent<SSAEmergencyEnd>().Source = tail;
            Debug.Log("[SSA aural] airframe emergency tail");
        }

        internal static void ResetEmergency()
        {
            emergencyOwner = null;
            emergencyGain = 0;
            if (tail != null)
            {
                tail.Stop();
                Object.Destroy(tail.gameObject);
                tail = null;
            }
        }
    }

    // This object belongs to the flight scene, never to a vessel. The audio
    // clock, unlike delayed Destroy(), runs at normal speed during time warp.
    internal sealed class SSAEmergencyEnd : MonoBehaviour
    {
        internal AudioSource Source;
        void Update()
        {
            if (Source == null || !Source.isPlaying || !HighLogic.LoadedSceneIsFlight || FlightDriver.Pause)
                Destroy(gameObject);
        }
    }
}
