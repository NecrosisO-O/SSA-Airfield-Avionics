using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// One speech source per vessel. Warnings and advisories take turns at phrase boundaries. The critical
    /// horns have dedicated looping sources. Short attention tones share a queue, with RESUME last.
    /// Clips come from SSA_AURAL config nodes (Sounds/Aural/aural.cfg): id -> GameData sound url + gain + loop, so the
    /// placeholder voice can be replaced by dropping in new files without touching code. A missing clip is skipped
    /// (logged once). Only the active vessel is audible. A destroyed cockpit can leave a brief emergency tone.
    /// </summary>
    internal sealed partial class SSAAural
    {
        internal const int InterruptPriority = 4;
        private const float HoldTimeout = .3f, ClipGap = .06f;

        private sealed class Clip { internal AudioClip Audio; internal float Gain = 0.9f; internal bool Loop; }

        private sealed class Request
        {
            internal string Key, Group;
            internal int Priority;
            internal string[] Clips;
            internal float Interval, Gain = 1f, LastHeld, NextAt, Expires;
            internal bool Held, Logged, Cancelled, Reported, Live;
        }
        private struct Chime
        {
            internal string Id;
            internal float Expires;
        }

        private static Dictionary<string, Clip> _library;
        private static float _retryLibraryAt;
        private static readonly HashSet<string> MissingLogged = new HashSet<string>();
        // CAS and the panel query INOP before any sound is played. Null means the KSP
        // database is still loading. Zero means we checked and found no usable clips.
        internal static int? LibraryCount
        {
            get { EnsureLibrary(); return _library?.Count; }
        }
        /// <summary>Log every sequence start (also repeats of held alerts) - harness only.</summary>
        internal static bool LogRepeats;

        private readonly Vessel _vessel;
        private readonly Dictionary<string, Request> _held = new Dictionary<string, Request>();
        private readonly List<Request> _queue = new List<Request>();
        private readonly List<Chime> _chimes = new List<Chime>();
        private readonly List<AudioSource> _paused = new List<AudioSource>();
        private readonly Dictionary<string, AudioSource> _loops = new Dictionary<string, AudioSource>();
        private readonly HashSet<string> _loopWanted = new HashSet<string>();
        private readonly List<string> _scratch = new List<string>();
        private GameObject _go;
        private AudioSource _voice, _tone, _resume;
        private static AudioClip _resumeClip;
        private static bool _resumeFailed;
        private readonly SSAResumeChime _chime = new SSAResumeChime();
        internal bool ResumeAvailable;
        internal int ResumeTones => _chime.Count;
        private Request _current;
        private int _clipIndex;
        private float _nextClipAt;
        private string _toneId;
        private bool _breakup;

        // Keep the gain of an in-progress callout when either volume control moves.
        // Continuous horns get their individual gains in FixedTick.
        // GPWS / runway / systems. The fourth audio knob uses Chatterer's own voice slider.
        internal readonly int[] Channels = {5,5,5};
        int VoiceBus()
        {
            string key=_current?.Key??"";
            if(key.StartsWith("raas_")||key.StartsWith("rem")||key=="long_landing"||key=="stab")return 1;
            if(key.StartsWith("count")||key=="burn30"||key=="cutoff"||key=="entry"||key=="apoapsis"||key=="periapsis"||key=="structural_failure")return 2;
            return 0;
        }
        internal void ApplyMix()
        {
            if (_voice!=null) _voice.volume=Level(_voiceGain,VoiceBus());
            if (_tone!=null) _tone.volume=Level(_tone.isPlaying && VoiceActive ? .25f : 1f);
            if (_resume!=null) _resume.volume=Level(.32f);
        }
        private float _volume = .8f, _voiceGain;
        internal float Volume
        {
            get => _volume;
            set
            {
                if (_volume == value) return;
                _volume = value;
                ApplyMix();
            }
        }
        internal bool Enabled = true;
        /// <summary>Key of the voice sequence playing now (null when silent) - for the harness / FMA debug.</summary>
        internal string Playing => _current?.Key;
        internal bool VoiceActive => _current != null && Enabled && Active();
        internal Action<bool> MixRadio;
        internal Action ReleaseRadio;

        internal SSAAural(Vessel vessel) { _vessel = vessel; }
        static partial void OnEmergencyStop(Vessel v);

        // ------------------------------------------------------------------------------------------------ library
        private static void EnsureLibrary()
        {
            if (_library != null && (_library.Count > 0 || Time.realtimeSinceStartup < _retryLibraryAt)) return;
            var db = GameDatabase.Instance;
            if (db == null || !db.IsReady()) return;
            var library = new Dictionary<string, Clip>();
            try
            {
                foreach (ConfigNode root in db.GetConfigNodes("SSA_AURAL"))
                    foreach (ConfigNode n in root.GetNodes("CLIP"))
                    {
                        string id = n.GetValue("id"), file = n.GetValue("file");
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(file)) continue;
                        AudioClip audio = db.GetAudioClip(file);
                        if (audio == null)
                        {
                            if (_library == null) Debug.LogWarning("[SSA aural] missing sound file " + file + " for " + id);
                            continue;
                        }
                        var c = new Clip { Audio = audio };
                        float g; bool l;
                        if (float.TryParse(n.GetValue("gain"), NumberStyles.Float, CultureInfo.InvariantCulture, out g)) c.Gain = g;
                        if (bool.TryParse(n.GetValue("loop"), out l)) c.Loop = l;
                        library[id] = c;
                    }
            }
            catch (Exception ex)
            {
                library.Clear();
                if (_library == null) Debug.LogWarning("[SSA aural] library: " + ex.Message);
            }
            if (library.Count == 0) _retryLibraryAt = Time.realtimeSinceStartup + 5f;
            if (_library == null || library.Count > 0)
                Debug.Log("[SSA aural] library loaded: " + library.Count + " clips");
            _library = library;
        }

        private static Clip Find(string id)
        {
            EnsureLibrary();
            if (_library == null) return null;
            Clip c;
            if (_library.TryGetValue(id, out c)) return c;
            if (MissingLogged.Add(id)) Debug.LogWarning("[SSA aural] no clip '" + id + "' (skipped)");
            return null;
        }

        private void EnsureObjects()
        {
            if (_go != null) return;
            _go = new GameObject("SSAAural_" + (_vessel != null ? _vessel.persistentId.ToString() : "x"));
            _voice = NewSource(false);
            _tone = NewSource(false);
            _go.AddComponent<SSAAuralDriver>().Aural = this;
        }

        private AudioSource NewSource(bool loop)
        {
            var a = _go.AddComponent<AudioSource>();
            a.spatialBlend = 0f;          // 2D: heard in IVA, external and map view alike
            a.playOnAwake = false;
            a.loop = loop;
            a.priority = 8;
            a.bypassListenerEffects = true;
            a.dopplerLevel = 0f;
            return a;
        }

        private float Level(float gain,int bus=2) => Mathf.Clamp01(gain * Volume * GameSettings.VOICE_VOLUME * (Channels[bus]/5f));

        // ------------------------------------------------------------------------------------------------ API
        // M1 and M2 can demand the identical PULL UP at the same time. Keep the original
        // source key in telemetry, but share their repeat clock.
        private static string HoldGroup(string key) => key == "m1_pullup" || key == "m2_pullup" ? "pull_up" : key;
        internal void Hold(string key, int priority, float interval, params string[] clips) => Hold(key, priority, interval, 1f, clips);

        internal void Hold(string key, int priority, float interval, float gain, params string[] clips)
        {
            if (_breakup) return;
            float now = Time.time;
            string group = HoldGroup(key);
            if (!_held.TryGetValue(group, out var r))
            {
                r = new Request { Key = key, Group = group, Held = true, NextAt = now };
                _held[group] = r;
            }
            else if (now - r.LastHeld > HoldTimeout) { r.NextAt = now; r.Logged = false; }
            r.Priority = priority;
            r.Interval = interval;
            r.Gain = gain;
            r.Clips = clips;
            r.Reported = true;
            r.LastHeld = now;
        }

        internal void Release(string key)
        {
            string group = HoldGroup(key);
            if (_held.TryGetValue(group, out var r)) { r.Cancelled = true; _held.Remove(group); }
        }

        // Same quantity crossing several thresholds in one frame (or during another
        // warning) leaves only the latest relevant value in the waiting list.
        private static string Group(string key)
        {
            if (key.StartsWith("callout", StringComparison.Ordinal)) return "height";
            if (key.StartsWith("count", StringComparison.Ordinal) || key == "burn30") return "countdown";
            if (key.StartsWith("rem", StringComparison.Ordinal)) return "remaining";
            if (key == "app_minimums") return "minimums";
            if (key == "raas_app" || key == "raas_on") return "runway";
            return key;
        }

        private static float Lifetime(string group, string key)
        {
            switch (group)
            {
                case "countdown": return key == "burn30" ? 2f : .55f;
                case "height": return .8f;
                case "minimums": case "remaining": case "airspeed_low": case "cutoff": return 1.5f;
                case "structural_failure": return float.PositiveInfinity;
                default: return 4f;
            }
        }

        internal void Say(string key, int priority, params string[] clips)
        {
            if ((_breakup && key != "structural_failure") || _current?.Key == key) return;
            string group = Group(key);
            if (key == "minimums") Cancel("height");
            for (int i = _queue.Count - 1; i >= 0; --i)
            {
                if (_queue[i].Group != group) continue;
                if (_queue[i].Key == key) return;
                _queue.RemoveAt(i);
            }
            _queue.Add(new Request { Key = key, Group = group, Priority = priority, Clips = clips,
                Expires = Time.time + Lifetime(group, key) });
        }

        internal void Cancel(string group)
        {
            for (int i = _queue.Count - 1; i >= 0; --i)
                if (_queue[i].Group == group) _queue.RemoveAt(i);
            if (_current?.Group == group) _current.Cancelled = true;
        }

        internal void Breakup(bool lost)
        {
            if (lost && !_breakup)
            {
                _held.Clear();
                _queue.RemoveAll(r => r.Key != "structural_failure");
                _chimes.Clear();
                if (_tone != null) _tone.Stop();
                if (_resume != null) _resume.Stop();
                // An irreversible loss of the aircraft invalidates all flight guidance.
                if (_current != null && _current.Key != "structural_failure")
                {
                    _voice.Stop();
                    Finish(Time.time);
                }
            }
            _breakup = lost;
        }

        internal void Loop(string id, bool on) { if (on) _loopWanted.Add(id); }

        internal void Tone(string id)
        {
            if (!Enabled || !Active() || _breakup || (_toneId == id && _tone != null && _tone.isPlaying)) return;
            for (int i = 0; i < _chimes.Count; ++i) if (_chimes[i].Id == id) return;
            _chimes.Add(new Chime { Id = id, Expires = Time.time + 2f });
        }

        private void PlayChime()
        {
            while (_chimes.Count > 0)
            {
                var next = _chimes[0];
                if (next.Expires < Time.time) { _chimes.RemoveAt(0); continue; }
                if (_tone.isPlaying || _loopWanted.Count > 0 || _current != null || Best(Time.time) != null) return;
                _chimes.RemoveAt(0);
                Clip c = Find(next.Id);
                if (c == null) continue;
                _tone.volume = Level(1f);
                _toneId = next.Id;
                _tone.PlayOneShot(c.Audio, c.Gain);
                Debug.Log("[SSA aural] tone " + next.Id);
                return;
            }
        }

        private void ResumeTone(bool on)
        {
            if (!ResumeAvailable && _chime.Count == 0) return;
            float now = Time.time;
            bool quiet = on && _loopWanted.Count == 0 && _current == null &&
                !_tone.isPlaying && Best(now) == null && Level(.32f) > 0;
            if ((!ResumeAvailable || !quiet) && _resume != null && _resume.isPlaying) _resume.Stop();
            if (!_chime.Due(now, ResumeAvailable, quiet) || _resumeFailed) return;
            try
            {
                if (_resumeClip == null)
                {
                    var data = SSAResumeChime.Samples();
                    _resumeClip = AudioClip.Create("SSA VNAV RESUME", data.Length, 1, SSAResumeChime.SampleRate, false);
                    if (!_resumeClip.SetData(data, 0)) throw new InvalidOperationException("SetData failed");
                }
                if (_resume == null) _resume = NewSource(false);
                _resume.clip = _resumeClip;
                _resume.volume = Level(.32f);
                _resume.Play();
                _chime.Played(now);
                Debug.Log("[SSA aural] tone confirm_resume " + _chime.Count);
            }
            catch (Exception e)
            {
                _resumeFailed = true;
                Debug.LogWarning("[SSA aural] resume tone: " + e.Message);
            }
        }

        internal void StopAll()
        {
            _queue.Clear();
            _held.Clear();
            _chimes.Clear();
            _paused.Clear();
            _loopWanted.Clear();
            _current = null;
            _nextClipAt = 0;
            if (_resume != null) _resume.Stop();
            if (_tone != null) _tone.Stop();
            if (_voice != null) _voice.Stop();
            foreach (var a in _loops.Values) if (a != null) a.Stop();
        }

        internal void Destroy()
        {
            StopAll();
            if (_go != null) UnityEngine.Object.Destroy(_go);
            _go = null;
        }

        private bool Active() =>
            _vessel != null && FlightGlobals.ActiveVessel == _vessel && HighLogic.LoadedSceneIsFlight && !FlightDriver.Pause;

        private void Pause(AudioSource source)
        {
            if (source == null || !source.isPlaying) return;
            source.Pause();
            _paused.Add(source);
        }

        // Vessel loss can stop MAS FixedUpdate before KSP destroys the audio object.
        // Check this from the independent Unity driver as well as the flight loop.
        private bool Audible()
        {
            if (!Enabled || _vessel == null || _vessel != FlightGlobals.ActiveVessel || !HighLogic.LoadedSceneIsFlight)
            {
                if (!FlightDriver.Pause && HighLogic.LoadedSceneIsFlight &&
                    _loops.TryGetValue("structural_alarm", out var alarm) && alarm != null && alarm.isPlaying)
                    OnEmergencyStop(_vessel);
                StopAll();
                return false;
            }
            if (FlightDriver.Pause)
            {
                Pause(_voice);
                Pause(_tone);
                Pause(_resume);
                foreach (var a in _loops.Values) Pause(a);
                return false;
            }
            foreach (var source in _paused) if (source != null) source.UnPause();
            _paused.Clear();
            return true;
        }

        // Independent warning sources stay audible alongside voice. Make room for
        // consonants and attenuate competing horns if two warnings are active.
        private float LoopGain(string id)
        {
            bool secondary = _loopWanted.Contains("structural_alarm") ? id != "structural_alarm" :
                _loopWanted.Contains("fire_bell") ? id != "fire_bell" :
                _loopWanted.Contains("master_warning") && id != "master_warning";
            if (secondary) return VoiceActive ? .15f : .32f;
            return VoiceActive ? .46f : 1f;
        }

        /// <summary>GPWS reports all held alerts and horns before this physics step.</summary>
        internal void FixedTick()
        {
            EnsureObjects();
            if (!Audible()) { _loopWanted.Clear(); return; }
            foreach (var r in _held.Values)
            {
                r.Live = r.Reported;
                r.Reported = false;
            }
            foreach (string id in _loopWanted)
            {
                Clip c = Find(id);
                if (c == null) continue;
                if (!_loops.TryGetValue(id, out var a) || a == null)
                {
                    a = NewSource(true);
                    a.clip = c.Audio;
                    _loops[id] = a;
                }
                a.volume = Level(c.Gain * LoopGain(id));
                if (!a.isPlaying) { a.Play(); Debug.Log("[SSA aural] loop " + id + " on"); }
            }
            foreach (var kv in _loops)
                if (kv.Value != null && kv.Value.isPlaying && !_loopWanted.Contains(kv.Key)) kv.Value.Stop();
            PlayChime();
            ResumeTone(!_breakup);
            _loopWanted.Clear();
        }

        // Repeated warnings may hand over after each complete warning. Finish compound
        // calls such as TOO LOW + GEAR, runway designators and distances as one phrase.
        private bool AtBoundary()
        {
            if (_clipIndex == 0 || _clipIndex >= _current.Clips.Length) return true;
            if (_current.Clips[_clipIndex - 1] == "too_low" || _current.Group == "remaining") return false;
            if (_current.Group == "runway" && _clipIndex > 1) return false;
            return true;
        }

        /// <summary>Speech is serialized even at high time warp. Audio playback follows
        /// real time, whereas flight events and their expiry follow simulation time.</summary>
        internal void Update()
        {
            if (_voice == null) return;
            if (!Audible()) { if (_vessel == null) Destroy(); return; }
            float now = Time.time;
            for (int i = _queue.Count - 1; i >= 0; --i)
                if (now > _queue[i].Expires) _queue.RemoveAt(i);
            _scratch.Clear();
            foreach (var kv in _held) if (now - kv.Value.LastHeld > HoldTimeout) _scratch.Add(kv.Key);
            foreach (string k in _scratch) Release(k);

            if (_voice.isPlaying || Time.realtimeSinceStartup < _nextClipAt) return;
            if (_current != null)
            {
                var next = Best(now);
                bool yield = _current.Cancelled || (_current.Held && !_current.Live) ||
                    (next != null && next.Priority <= InterruptPriority && next.Priority < _current.Priority);
                if (_clipIndex >= _current.Clips.Length || (yield && AtBoundary())) Finish(now);
            }
            if (_current == null)
            {
                var best = Best(now);
                if (best == null) return;
                Start(best);
            }
            Clip c = Find(_current.Clips[_clipIndex++]);
            if (c == null) return;
            if (_resume != null && _resume.isPlaying) _resume.Stop();
            _voice.clip = c.Audio;
            _voiceGain = c.Gain * _current.Gain;
            ApplyMix();
            _voice.Play();
            _nextClipAt = Time.realtimeSinceStartup + c.Audio.length + ClipGap;
        }

        private Request Best(float now)
        {
            Request best = null;
            foreach (var r in _held.Values)
                if (r != _current && r.Live && now >= r.NextAt && (best == null || r.Priority < best.Priority)) best = r;
            foreach (var r in _queue)
                if (now <= r.Expires && (best == null || r.Priority < best.Priority)) best = r;
            return best;
        }

        private void Start(Request r)
        {
            _current = r;
            _clipIndex = 0;
            _queue.Remove(r);
            if (!r.Held || !r.Logged || LogRepeats)
            {
                Debug.Log("[SSA aural] say " + r.Key + " (" + string.Join("+", r.Clips) + ") p" + r.Priority);
                r.Logged = true;
            }
        }

        private void Finish(float now)
        {
            if (_current != null && _current.Held) _current.NextAt = now + _current.Interval;
            _current = null;
            _nextClipAt = 0;
            ApplyMix();
        }
    }

    /// <summary>Unity frame hook for <see cref="SSAAural"/> (voice sequencing needs per-frame timing).</summary>
    internal sealed class SSAAuralDriver : MonoBehaviour
    {
        internal SSAAural Aural;
        private void Update()
        {
            if (Aural == null) return;
            Aural.Update();
            Aural.MixRadio?.Invoke(Aural.VoiceActive && GameSettings.VOICE_VOLUME > 0);
        }
        private void OnDisable() => Aural?.ReleaseRadio?.Invoke();
    }
}
