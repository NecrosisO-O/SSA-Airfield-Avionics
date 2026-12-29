using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// Per-vessel EFB "tablet OS" (S6): the four touchscreens' persisted state, touch handling, app data (crew, alarms,
    /// science, resources, MechJeb, orbit, flight log) and the MAS page each screen must show. Rendering is done by
    /// SSAEfbDisplay / SSAEfbRenderer; this class never draws.
    /// </summary>
    public sealed partial class SSAEfbSystem
    {
        // MAS COLLIDER_ADVANCED gives the hit as fractions of the touch box (x, y from its min corner). The box is built
        // square to the glass with local +x = viewer's left and +y = up (CreateFrontQuad: u = 0 at +x), so page x = 1 - x.
        internal static bool FlipX = true, FlipY = true;
        internal static bool LogTouches = true;

        private static readonly int[] ScreenSide = { 0, 1, 1, 0, 0,0,0, 1,1,1 };             // EFB_L, EFB_R, MSSTA_1 (F/O side), MSSTA_2
        private static readonly string[] Names = { "EFB · CAPT", "EFB · F/O", "MS STATION 1", "MS STATION 2", "CAPT FWD","CAPT MID","CAPT AFT","F/O FWD","F/O MID","F/O AFT" };

        private readonly SSAVesselState _s;
        private readonly SSADeorbitSystem _return = new SSADeorbitSystem();
        private Vessel V => _s.Vessel;
        private readonly SSAEfbScreen[] _screens = new SSAEfbScreen[SSAEfbScreen.Count];
        private readonly SSAEfbModel[] _models = new SSAEfbModel[SSAEfbScreen.Count];
        private readonly SSAEfbDisplay[] _displays = new SSAEfbDisplay[SSAEfbScreen.Count];
        private readonly bool[] _dirty = new bool[SSAEfbScreen.Count];
        private readonly float[] _nextRefresh = new float[SSAEfbScreen.Count];
        private readonly float[] _downY = new float[SSAEfbScreen.Count], _downX = new float[SSAEfbScreen.Count];
        private readonly int[] _downScroll = new int[SSAEfbScreen.Count];
        private readonly bool[] _dragging = new bool[SSAEfbScreen.Count];
        private readonly int[] _softkey = new int[SSAEfbScreen.Count];
        private readonly float[] _zoom = new float[SSAEfbScreen.Count];
        private readonly SSAEfbHit[] _downHit = new SSAEfbHit[SSAEfbScreen.Count];
        private readonly int[] _downSurface = new int[SSAEfbScreen.Count];
        internal readonly SSAMechJeb MechJeb;
        private bool _loaded;

        internal SSAEfbSystem(SSAVesselState state)
        {
            _s = state;
            SSAChartView.Folder=System.IO.Path.Combine(KSPUtil.ApplicationRootPath,"GameData/SSAAvionics/PluginData/Charts");
            MechJeb = new SSAMechJeb(state.Vessel);
            for (int i = 0; i < SSAEfbScreen.Count; i++)
            {
                _screens[i] = new SSAEfbScreen();
                _models[i] = new SSAEfbModel { StationName = Names[i] };
                if (i >= 2 && i < SSAEfbScreen.Tablets) _screens[i].App = _screens[i].DefaultApp = SSAEfbApp.Science;
            }
        }

        internal SSAEfbScreen Screen(int i) { Load(); return _screens[i]; }
        internal SSAEfbModel Model(int i) => _models[i];
        internal bool Dirty(int i) => _dirty[i];
        internal void Drawn(int i, int kind) { if (kind == 0 || _screens[i].App != SSAEfbApp.Home) _dirty[i] = false; }

        internal void Register(int i, SSAEfbDisplay display, string stationName)
        {
            _displays[i] = display;
            if (!string.IsNullOrEmpty(stationName) && stationName != "SSA EFB") _models[i].StationName = stationName;
        }

        // ============================================================================================ persistence
        private SSAOverheadVesselModule Module()
        {
            if (V == null) return null;
            foreach (var vm in V.vesselModules)
                if (vm is SSAOverheadVesselModule m) return m;
            return null;
        }

        private void Load()
        {
            if (_loaded) return;
            _loaded = true;
            var m = Module();
            if (m == null) return;
            if (!string.IsNullOrEmpty(m.efbState))
            {
                var parts = m.efbState.Split('|');
                for (int i = 0; i < Math.Min(parts.Length, SSAEfbScreen.Tablets); i++) _screens[i].Deserialize(parts[i]);
            }
            LoadLog(m.efbLog);
            InitSills(m.sillState);
        }

        private void Save()
        {
            var m = Module();
            if (m == null) return;
            var sb = new StringBuilder();
            for (int i = 0; i < SSAEfbScreen.Tablets; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(_screens[i].Serialize());
            }
            m.efbState = sb.ToString();
            m.efbLog = SaveLog();
        }

        // ============================================================================================ MAS page per screen
        internal string PageName(int i)
        {
            var s = Screen(i);
            switch (s.App)
            {
                case SSAEfbApp.Displays:
                    if (s.Mirror < 0) break;
                    string page = SSAEfbModel.MirrorNames[Mathf.Clamp(s.Mirror, 0, SSAEfbModel.MirrorNames.Length - 1)];
                    bool sided = s.Mirror <= 1;
                    return "SSA_Page_EFB_" + page + (sided && ScreenSide[i] == 1 ? "_R" : "");
                case SSAEfbApp.Cameras:
                    if (CameraNames().Count == 0) break;
                    return (s.CamGrid ? "SSA_Page_EFB_CAM4_" : "SSA_Page_EFB_CAM_") + i;
                case SSAEfbApp.Kos:
                    if (KosAvailable) return "SSA_Page_EFB_KOS";
                    break;
                case SSAEfbApp.Map:
                    if (ScansatAvailable) return "SSA_Page_EFB_MAP";
                    break;
            }
            return "SSA_Page_EFB";
        }

        internal string BarTitle(int i)
        {
            var s = Screen(i);
            switch (s.App)
            {
                case SSAEfbApp.Displays: return "DISPLAYS · " + SSAEfbModel.MirrorNames[Mathf.Clamp(s.Mirror, 0, SSAEfbModel.MirrorNames.Length - 1)];
                case SSAEfbApp.Cameras:
                {
                    var cams = CameraNames();
                    int n = cams.Count;
                    if (n == 0) return "CAMERAS";
                    if (s.CamGrid)
                    {
                        int first = s.CamIndex / 4 * 4;
                        return $"CAMERAS  {first + 1}–{Math.Min(n, first + 4)} / {n}";
                    }
                    int k = Mathf.Clamp(s.CamIndex, 0, n - 1);
                    return $"{cams[k]}  ({k + 1}/{n})";
                }
                case SSAEfbApp.Kos: return "kOS TERMINAL";
                case SSAEfbApp.Map: return "SCANsat MAP";
            }
            return SSAEfbModel.AppNames[Math.Max(0, (int)s.App)];
        }

        // ============================================================================================ MAS cameras
        private static Type _masVcType;
        private static FieldInfo _masCams, _masCamName;
        private readonly List<string> _camNames = new List<string>();
        private float _camNext;

        /// <summary>MAS's own camera list (MASVesselComputer.moduleCamera), so index i here = fc.GetCameraName(i).</summary>
        internal List<string> CameraNames()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _camNext) return _camNames;
            _camNext = now + 1f;
            _camNames.Clear();
            try
            {
                if (_masVcType == null)
                {
                    _masVcType = AccessTools.TypeByName("AvionicsSystems.MASVesselComputer");
                    _masCams = _masVcType != null ? AccessTools.Field(_masVcType, "moduleCamera") : null;
                    _masCamName = AccessTools.Field(AccessTools.TypeByName("AvionicsSystems.MASCamera"), "cameraName");
                }
                if (_masCams == null || V == null) return _camNames;
                var vc = V.gameObject.GetComponent(_masVcType);
                if (vc == null) return _camNames;
                if (_masCams.GetValue(vc) is Array arr)
                    foreach (var cam in arr) _camNames.Add(_masCamName?.GetValue(cam) as string ?? "Camera");
            }
            catch (Exception ex) { Debug.LogWarning("[SSAAvionics] EFB camera list: " + ex.Message); }
            return _camNames;
        }

        /// <summary>Camera index shown in a slot (single view: slot 0; grid: slot 0..3), -1 = empty.</summary>
        internal int CameraInSlot(int i, int slot)
        {
            var s = Screen(i);
            int n = CameraNames().Count;
            if (n == 0) return -1;
            int k = s.CamGrid ? s.CamIndex / 4 * 4 + slot : (slot == 0 ? Mathf.Clamp(s.CamIndex, 0, n - 1) : -1);
            return k < n ? k : -1;
        }

        internal float TakeZoom(int i) { float z = _zoom[i]; _zoom[i] = 0; return z; }
        internal int TakeSoftkey(int i) { int k = _softkey[i]; _softkey[i] = 0; return k; }

        // ============================================================================================ optional mods
        private static int _kos = -1, _scansat = -1, _tac = -1;
        private static bool HasAssembly(ref int cache, params string[] names)
        {
            if (cache < 0)
            {
                cache = 0;
                foreach (var a in AssemblyLoader.loadedAssemblies)
                    if (Array.IndexOf(names, a.name) >= 0) { cache = 1; break; }
            }
            return cache == 1;
        }
        internal static bool KosAvailable => HasAssembly(ref _kos, "kOSPropMonitor") && HasAssembly(ref _kosCore, "kOS");
        private static int _kosCore = -1;
        internal static bool ScansatAvailable => HasAssembly(ref _scansat, "SCANsat");
        internal static bool TacAvailable => HasAssembly(ref _tac, "TacLifeSupport");

        /// <summary>Sends a button id to the kOS Prop Monitor / SCANsat RPM module living in the same prop.</summary>
        private void ModuleButton(int i, string className, int id)
        {
            var d = _displays[i];
            if (d == null || d.internalProp == null) return;
            foreach (var m in d.internalProp.internalModules)
            {
                if (m.GetType().Name != className) continue;
                var mi = m.GetType().GetMethod("ButtonProcessor", new[] { typeof(int) });
                try { mi?.Invoke(m, new object[] { id }); }
                catch (Exception ex) { Debug.LogWarning("[SSAAvionics] EFB " + className + " button: " + ex.Message); }
                return;
            }
        }

        // ============================================================================================ touch
        private void PagePoint(double nx, double ny, out float x, out float y)
        {
            x = (float)((FlipX ? 1 - nx : nx) * SSAEfbRenderer.W);
            y = (float)((FlipY ? 1 - ny : ny) * SSAEfbRenderer.H);
        }

        internal void Down(int i, double nx, double ny)
        {
            Load();
            PagePoint(nx, ny, out float x, out float y);
            if (LogTouches) Debug.Log($"[SSAAvionics] EFB {i} touch ({nx:0.000}, {ny:0.000}) -> page ({x:0}, {y:0}) app {_screens[i].App}");
            _downX[i] = x;
            _downY[i] = y;
            _dragging[i] = false;
            var s = _screens[i];
            s.MapView.DragBase=s.MapView.Free?s.MapView.Pan:Vector2.zero;
            s.Charts.DragBase=s.Charts.Pan;
            _downScroll[i] = s.App >= 0 ? s.Scroll[(int)s.App] : 0;
            s.PressedHit = -1;
            int index=i>=SSAEfbScreen.Tablets?_sillHits[i]?.Find(x,y)??-1:-1;
            if(index>=0)
            {
                _downHit[i]=_sillHits[i].Items[index];
                _downSurface[i]=s.PressedSurface=0;
                s.PressedHit=index;
            }
            else if (_displays[i] != null && _displays[i].HitTest(x, y, out var hit, out index, out int surface))
            {
                _downHit[i] = hit;
                _downSurface[i] = surface;
                s.PressedHit = index;
                s.PressedSurface = surface;
            }
            else _downHit[i] = default;
            Touch(i);
        }

        internal void Drag(int i, double nx, double ny)
        {
            PagePoint(nx, ny, out float x, out float y);
            var s = _screens[i];
            float dy = y - _downY[i];
            if(s.AirportTab!=0 && s.App==SSAEfbApp.Home)
            {
                var delta=new Vector2(x-_downX[i],dy);
                if(!_dragging[i] && delta.sqrMagnitude<100)return;
                if(_downY[i]<70 || _downY[i]>723 || _downHit[i].Action!=SSAEfbAction.None)return;
                _dragging[i]=true;s.PressedHit=-1;
                if(s.AirportTab==1 && _downX[i]<926 && !s.MapView.Fit && SampleAirport().Local)
                {
                    s.MapView.Free=true;
                    s.MapView.Pan=Vector2.ClampMagnitude(s.MapView.DragBase+delta,s.MapView.Scale*7000);
                }
                if(s.AirportTab==2 && !s.Charts.Catalog)s.Charts.Pan=s.Charts.DragBase+delta;
                Touch(i);
                return;
            }
            if (!_dragging[i] && Math.Abs(dy) > 24) _dragging[i] = true;
            if (!_dragging[i] || s.App < 0) return;
            s.PressedHit = -1;
            s.Scroll[(int)s.App] = Math.Max(0, _downScroll[i] - (int)Math.Round(dy / 100f));
            Touch(i);
        }

        /// <summary>Touch released: performs the action under the finger (if it is the one pressed), returns the MAS page.</summary>
        internal string Up(int i, double nx, double ny)
        {
            Load();
            var s = _screens[i];
            PagePoint(nx, ny, out float x, out float y);
            int pressed = s.PressedHit;
            s.PressedHit = -1;
            if (!_dragging[i] && pressed >= 0 && _downHit[i].Contains(x, y)) Act(i, _downHit[i]);
            else if (!_dragging[i] && pressed < 0 && s.App == SSAEfbApp.Displays && s.Mirror >= 0) MirrorSoftkey(i, x, y);
            else if (!_dragging[i] && pressed < 0 && s.App == SSAEfbApp.Cameras && s.CamGrid) CameraGridTap(i, x, y);
            _dragging[i] = false;
            Touch(i);
            return PageName(i);
        }

        private void Touch(int i)
        {
            _dirty[i] = true;
            _nextRefresh[i] = 0;
            _displays[i]?.ForceRedraw();
        }

        /// <summary>Mirrored DU page: the DU softkey legend row (page y >= 728 of the mirrored page) works as touch keys.</summary>
        private void MirrorSoftkey(int i, float x, float y)
        {
            Rect r = SSAEfbRenderer.MirrorRect;
            float px = (x - r.x) / r.width * 1280f, py = (y - r.y) / r.height * 800f;
            if (py < 728 || py > 800 || px < 0 || px > 1280) return;
            _softkey[i] = Mathf.Clamp((int)(px / (1280f / 6)) + 1, 1, 6);
        }

        private void CameraGridTap(int i, float x, float y)
        {
            if (y < SSAEfbRenderer.Bar) return;
            int slot = (x >= 640 ? 1 : 0) + (y >= 432 ? 2 : 0);
            int k = CameraInSlot(i, slot);
            if (k < 0) return;
            var s = _screens[i];
            s.CamIndex = k;
            s.CamGrid = false;
            Save();
        }

        private void ToastMsg(int i, string text)
        {
            _screens[i].Toast = text;
            _screens[i].ToastUntil = Time.realtimeSinceStartup + 4f;
        }

        // ============================================================================================ actions
        private void Act(int i, SSAEfbHit hit)
        {
            var s = _screens[i];
            var m = _models[i];
            int a = hit.Arg;
            try
            {
                switch (hit.Action)
                {
                    case SSAEfbAction.Home: _return.Cancel(i); s.Reset(SSAEfbApp.Home); m.SciResult = null; break;
                    case SSAEfbAction.OpenApp: s.Reset((SSAEfbApp)a); m.SciResult = null; break;
                    case SSAEfbAction.Amm: AirportKey(i,a); break;
                    case SSAEfbAction.Chart: ChartKey(i,a); break;
                    case SSAEfbAction.PerfTab:
                        if (s.App == SSAEfbApp.Home && _s.Ovh.PoweredBus && a >= 1 && a <= 2)
                        {
                            s.PerfTab = a;
                            if (a == 2) _planScreen = i;
                        }
                        break;
                    case SSAEfbAction.PerfInput:
                        if(_s.Ovh.Roll.Rollout)break;
                        if (s.App != SSAEfbApp.Home || s.PerfTab == 0 || !_s.Ovh.PoweredBus) break;
                        if (s.PerfTab == 2) _planScreen = i;
                        if (a >= 0 && a <= 3)
                        {
                            if (s.PerfTab == 1 && a <= 1) s.TakeoffFlap = a;
                            if (s.PerfTab == 2) s.LandingFlap = a;
                        }
                        else if (s.PerfTab == 2)
                        {
                            if (a >= 12 && a <= 15) s.PlanBrake = a-10;
                            else if (a == 20) s.ManualVapp = 0;
                            else if (a == 21 || a == 22 || a == 23 || a == 24)
                            {
                                int speed = s.ManualVapp > 0 ? s.ManualVapp : m.Perf.Vapp(s.LandingFlap);
                                if (speed == 0) speed = m.Perf.Stored > 0 ? m.Perf.Stored : 120;
                                s.ManualVapp = Math.Max(40, Math.Min(1200, speed + (a==21 ? -5 : a==22 ? -1 : a==23 ? 1 : 5)));
                            }
                        }
                        break;
                    case SSAEfbAction.PerfSend:
                        if (s.App != SSAEfbApp.Home || s.PerfTab != 2 || !_s.Ovh.PoweredBus) break;
                        _planScreen = i;
                        PerfData(m.Perf);
                        if (m.Perf.CanSend(s.LandingFlap, s.ManualVapp, a) && _s.Fmc.SetEfbVapp(a))
                            ToastMsg(i, "VAPP " + a + " SENT   /   MCP SPEED");
                        else ToastMsg(i, "RECHECK VAPP / FMC SPEED");
                        break;
                    case SSAEfbAction.Mirror: s.Mirror = a; break;
                    case SSAEfbAction.Softkey: _softkey[i] = a; break;
                    case SSAEfbAction.CamPrev: case SSAEfbAction.CamNext:
                    {
                        int n = Math.Max(1, CameraNames().Count);
                        s.CamIndex = (s.CamIndex + (hit.Action == SSAEfbAction.CamNext ? 1 : n - 1)) % n;
                        break;
                    }
                    case SSAEfbAction.CamPagePrev: case SSAEfbAction.CamPageNext:
                    {
                        int pages = Math.Max(1, (CameraNames().Count + 3) / 4);
                        int p = (s.CamIndex / 4 + (hit.Action == SSAEfbAction.CamPageNext ? 1 : pages - 1)) % pages;
                        s.CamIndex = p * 4;
                        break;
                    }
                    case SSAEfbAction.CamGrid: s.CamGrid = true; break;
                    case SSAEfbAction.CamSingle: s.CamGrid = false; break;
                    case SSAEfbAction.CamZoomIn: _zoom[i] = -5; break;
                    case SSAEfbAction.CamZoomOut: _zoom[i] = 5; break;
                    case SSAEfbAction.ScrollUp: s.Scroll[a] = Math.Max(0, s.Scroll[a] - 1); break;
                    case SSAEfbAction.ScrollDown: s.Scroll[a]++; break;
                    case SSAEfbAction.SciRun: ScienceRun(i, a); break;
                    case SSAEfbAction.SciOpen: s.ScienceOpen = a; break;
                    case SSAEfbAction.SciClose: s.ScienceOpen = -1; m.SciResult = null; break;
                    case SSAEfbAction.SciKeep: ScienceKeep(i); break;
                    case SSAEfbAction.SciTransmit: ScienceTransmit(i); break;
                    case SSAEfbAction.SciDiscard: ScienceDiscard(i); break;
                    case SSAEfbAction.SciReset: ScienceReset(i, a); break;
                    case SSAEfbAction.AlarmDelete: if (a < m.Alarms.Count) AlarmClockScenario.DeleteAlarm(m.Alarms[a].Id); break;
                    case SSAEfbAction.AlarmAdd: ToastMsg(i, AddAlarm(a) ? "闹钟已添加  ALARM SET" : "无法添加  CANNOT SET"); break;
                    case SSAEfbAction.ReturnPage:
                        if (!_s.Ovh.PoweredBus) break;
                        _return.Cancel(i);
                        s.Reset(a == 4 ? SSAEfbApp.Autopilot : SSAEfbApp.Orbit);
                        s.EntryPage = a == 4;
                        s.ReturnTab = a == 4 ? 0 : a;
                        break;
                    case SSAEfbAction.ReturnEdit:
                        if (!_s.Ovh.PoweredBus || s.App != SSAEfbApp.Orbit || s.ReturnTab != 1) break;
                        string response = _return.Edit(_s, i, a, m.Return);
                        if (response != null) ToastMsg(i, response);
                        break;
                    case SSAEfbAction.AfdsTab:
                        s.MjPage = a == 1;
                        s.EntryPage = a == 2;
                        break;
                    case SSAEfbAction.EntryKey:
                    case SSAEfbAction.EntryRoll:
                    case SSAEfbAction.EntryRcs:
                        if (s.App != SSAEfbApp.Autopilot || !s.EntryPage || !_s.Ovh.PoweredBus) break;
                        var entry = _s.Entry;
                        if (hit.Action == SSAEfbAction.EntryKey) entry.Command(a);
                        else
                        {
                            // Another station or the physical switch may have moved while pressed.
                            bool roll = hit.Action == SSAEfbAction.EntryRoll;
                            int delta = a - (roll ? entry.RollMode : entry.RcsMode);
                            int key = roll ? delta > 0 ? 11 : 12 : delta > 0 ? 9 : 10;
                            for (int step = 0; step < Math.Abs(delta); step++) entry.Command(key);
                        }
                        break;
                    case SSAEfbAction.AfdsLnav:
                    case SSAEfbAction.AfdsVnav:
                    case SSAEfbAction.AfdsApp:
                    case SSAEfbAction.AfdsCmd:
                        if (!_s.Ovh.PoweredBus || !AirAvailable)
                            ToastMsg(i, "AFDS UNAVAILABLE");
                        else if (hit.Action == SSAEfbAction.AfdsLnav) _s.Afds.PressLnav();
                        else if (hit.Action == SSAEfbAction.AfdsVnav) _s.Afds.PressVnav();
                        else if (hit.Action == SSAEfbAction.AfdsApp) _s.Afds.PressApp(_s.Runway);
                        else _s.Afds.PressCmdA(V);
                        break;
                    case SSAEfbAction.AfdsResume:
                        // The route or MCP can change between touch down and release.
                        if (!_s.Ovh.PoweredBus || !ResumeReady || !_s.Afds.ResumeVnav())
                            ToastMsg(i, "RESUME UNAVAILABLE");
                        else ToastMsg(i, "VNAV RESUMED");
                        break;
                    case SSAEfbAction.AfdsDisconnect:
                        if (!_s.Afds.ApDisengagedBar) _s.Afds.PressDisengageBar(V);
                        break;
                    case SSAEfbAction.MjEngage:
                    case SSAEfbAction.MjAttitude:
                        if (McpEngaged) { ToastMsg(i, "MCP 自动驾驶接通中  MCP AP ENGAGED"); break; }
                        if (hit.Action == SSAEfbAction.MjAttitude && a != 0)
                        {
                            MechJeb.AttitudeIndex = (MechJeb.AttitudeIndex + a + SSAEfbRenderer.MjAttitudeCount) % SSAEfbRenderer.MjAttitudeCount;
                            break;
                        }
                        string why = MechJeb.Engage(hit.Action == SSAEfbAction.MjAttitude ? 5 : a);
                        if (why != null) ToastMsg(i, why);
                        break;
                    case SSAEfbAction.MjDisengage: MechJeb.StopAll(); break;
                    case SSAEfbAction.MjParam:
                        MechJeb.AscentKm = Mathf.Clamp((float)(MechJeb.AscentKm + (a == 1 ? 5 : -5)), 10, 2000);
                        break;
                    case SSAEfbAction.Maneuver:
                        if(s.App!=SSAEfbApp.Orbit || !_s.Ovh.PoweredBus) break;
                        if(a==50){ _return.Cancel(i);s.ReturnTab=5;a=0; }
                        if(s.ReturnTab==5)planners[i].Key(_s,m.Maneuver,a);
                        break;
                    case SSAEfbAction.OrbitTarget: CycleTargetBody(); break;
                    case SSAEfbAction.LogMark:
                        TraceMark = ++_marks;
                        TraceMarkUt = Planetarium.GetUniversalTime();
                        AddLog($"MARK {TraceMark}   UT {TraceMarkUt:0.00}", true);
                        ToastMsg(i, $"MARK {TraceMark}   UT {TraceMarkUt:0.00}");
                        break;
                    case SSAEfbAction.Brightness: s.Brightness = Mathf.Clamp(s.Brightness + a, 1, 5); break;
                    case SSAEfbAction.Night: s.Night = a == 1; break;
                    case SSAEfbAction.DefaultApp:
                    {
                        int d = ((int)s.DefaultApp + 1 + a + 13) % 13 - 1;
                        s.DefaultApp = (SSAEfbApp)d;
                        break;
                    }
                    case SSAEfbAction.KosKey: ModuleButton(i, s.App == SSAEfbApp.Map ? "JSISCANsatRPM" : "kOSMonitor", a); break;
                    case SSAEfbAction.Dismiss: s.ToastUntil = 0; break;
                    case SSAEfbAction.AuralVol: _s.Gpws.SetAuralVol(a); m.AuralVol = _s.Gpws.AuralVol; break;
                    case SSAEfbAction.AuralApPe: _s.Gpws.SetApPe(a == 1); m.AuralApPe = _s.Gpws.ApPeCallouts; break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SSAAvionics] EFB action " + hit.Action + " failed: " + ex);
                ToastMsg(i, "操作失败  FAILED");
            }
            Save();
        }

        // ============================================================================================ fixed tick
        private float _nextTick;
        private bool _powered, _powerKnown;

        internal static bool ResumeRequested(SSAAfdsController af) =>
            af.CanResume && af.Vnav.Reason == "CONFIRM RESUME" && af.Vnav.CurrentRoute &&
            !af.OrbMode && af.Notice != "UNSTABLE  GO AROUND";

        private bool AirAvailable => _s.Entry.AaMaster && !_s.Entry.Active && !_s.Entry.MjActive &&
            !MechJeb.Engaged && !_s.Afds.OrbMode && !SSAAfdsController.IsVacuumDomain(V, _s.DynPressKpa);

        internal bool ResumeReady => ResumeRequested(_s.Afds) && AirAvailable;

        /// <summary>Refresh power state and sample flight log and resources.</summary>
        internal void FixedStep()
        {
            // This runs on every physics step, even when the AFDS page is closed.
            _s.Gpws.Aural.ResumeAvailable = ResumeReady;
            if(!V.Landed && (Airport.Target>=0 || NdMaps[0].Active || NdMaps[1].Active))
            {
                Airport.Clear();
                NdMaps[0].Active=NdMaps[1].Active=false;
            }
            Load();

            // power-up (avionics bus off -> on): every screen boots into its START APP (SETTINGS)
            bool powered = _s.Ovh.PoweredBus;
            if (_powerKnown && powered && !_powered)
                for (int i = 0; i < SSAEfbScreen.Tablets; i++) { _screens[i].Reset(_screens[i].DefaultApp); Touch(i); }
            SillPower(powered);
            _powered = powered;
            _powerKnown = true;
            float now = Time.realtimeSinceStartup;
            if (now < _nextTick) return;
            _nextTick = now + 1f;
            PollLog();
            SampleResources();
        }

        internal bool McpEngaged
        {
            get
            {
                var f = _s.Afds;
                return f.NeedAa || f.AutoThrust;
            }
        }

        // ============================================================================================ model refresh
        /// <summary>Refreshes screen i's model (4 Hz, immediately after a touch). Only the visible app's data is gathered.</summary>
        internal void Refresh(int i)
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextRefresh[i]) return;
            _nextRefresh[i] = now + 0.25f;
            var m = _models[i];
            var s = _screens[i];
            Vessel v = V;
            if (v == null) return;
            m.StowNote = _s.Ovh.ExternalNote;
            s.StationIndex = i;
            m.Powered = _s.Ovh.PoweredBus;
            m.AuralVol = _s.Gpws.AuralVol;
            m.AuralApPe = _s.Gpws.ApPeCallouts;
            m.Met = v.missionTime;
            m.Ut = Planetarium.GetUniversalTime();
            m.UtText = UtString(m.Ut);
            Availability(m);
            switch (s.App)
            {
                case SSAEfbApp.Home:
                    if(s.AirportTab!=0){m.Ground=SampleAirport();_nextRefresh[i]=now+.09f;}
                    else if(s.PerfTab>0)SamplePerf(m,s,i);else HomeNotes(m);
                    break;
                case SSAEfbApp.Cameras: m.Cameras.Clear(); m.Cameras.AddRange(CameraNames()); break;
                case SSAEfbApp.Crew: CrewData(m); break;
                case SSAEfbApp.Alarms: AlarmData(m); break;
                case SSAEfbApp.Science: ScienceData(m, s); break;
                case SSAEfbApp.Resources: ResourceData(m); break;
                case SSAEfbApp.Autopilot: MechJebData(m); break;
                case SSAEfbApp.Orbit:
                    if (s.ReturnTab==5) planners[i].Refresh(_s,m.Maneuver,m.Ut);
                    else if (s.ReturnTab > 0) m.Return = _return.Refresh(_s, i, m.Ut, s.ReturnTab);
                    else OrbitData(m);
                    break;
                case SSAEfbApp.Log: LogData(m); break;
            }
        }

        private static string UtString(double ut)
        {
            var f = KSPUtil.dateTimeFormatter;
            double year = f.Year, day = f.Day;
            long y = (long)(ut / year) + 1, d = (long)(ut % year / day) + 1;
            double sod = ut % day;
            return $"UT Y{y} D{d} {(int)(sod / 3600):00}:{(int)(sod % 3600 / 60):00}";
        }

        private void Availability(SSAEfbModel m)
        {
            m.AppAvailable[(int)SSAEfbApp.Autopilot] = true;
            m.AppAvailable[(int)SSAEfbApp.Kos] = KosAvailable;
            m.AppMissing[(int)SSAEfbApp.Kos] = "kOS / kPM";
            m.AppAvailable[(int)SSAEfbApp.Map] = ScansatAvailable;
            m.AppMissing[(int)SSAEfbApp.Map] = "SCANsat";
        }

        internal const string PerfHeader = ",perf_station,perf_ut,perf_runway,perf_flap,perf_brake,perf_vapp,perf_stop_m";
        internal string PerfRecord { get; private set; } = ",,,,,,,";
        int _planScreen = -1;

        private void SamplePerf(SSAEfbModel m, SSAEfbScreen s, int i)
        {
            var p = m.Perf;
            PerfData(p);
            // Capture the last landing plan actually viewed; keep it while other apps are open.
            if (s.PerfTab != 2 || _planScreen != i || p.Ground || p.Rollout) return;
            int speed = s.ManualVapp > 0 ? s.ManualVapp : p.Vapp(s.LandingFlap);
            double stop = p.Brakes ? p.End(s.PlanBrake,p.TouchIas(s.LandingFlap,speed)) : double.NaN;
            PerfRecord = string.Format(CultureInfo.InvariantCulture, ",{0},{1:F2},{2},{3},{4},{5},{6:F1}",
                i, m.Ut, p.Runway, s.LandingFlap, SSAEfbPerf.BrakeLabels[s.PlanBrake], speed, stop);
        }

        private void PerfData(SSAEfbPerf p)
        {
            var v = V;
            var o = _s.Ovh;
            p.C6 = SSADeorbitSystem.Match(v);
            p.Kerbin = v.mainBody != null && v.mainBody.bodyName == "Kerbin";
            p.Mass = v.GetTotalMass();
            var root = v.rootPart?.transform;
            p.Cg = root == null ? double.NaN : Vector3d.Dot(v.CoMD - (Vector3d)root.position, root.up);
            p.Twr = _s.CurrentTwr;
            p.ActualFlap = o.DisplayFlaps;
            p.Pitch = SSAAfdsController.GetVesselPitch(v);
            p.Bank = -SSAAfdsController.GetVesselRoll(v);
            p.Gs = v.horizontalSrfSpeed;
            p.Ias = _s.IasMs;
            p.Ground = v.Landed;
            p.Height = _s.RadarAltM;
            p.Engines = 0;
            for (int j=0;j<3;j++) if (o.EngineGroupIgnited(j)) p.Engines++;
            p.Left = o.DragLeft; p.Right = o.DragRight; p.Center = o.DragCenter;
            p.Asym = o.Roll.Asymmetric;
            p.Armed = o.TogglePos("Sw_SpoilerArm");
            p.Spoilers = _s.AirbrakesDeployed;
            p.Brakes = _s.Autobrake.Available;
            p.Engaged = _s.Autobrake.Engaged;
            p.Disarm = _s.Autobrake.Disarmed;
            p.ActualBrake = _s.Autobrake.Position;
            p.Managed = _s.Afds.Vnav.ManagedSpeed;
            p.Stored = _s.Afds.Vnav.VappIas;
            p.Rollout = o.Roll.Rollout;
            var r = _s.Runway;
            p.Runway = r.ActiveTuned ? r.ActiveRunway.ShortId : "NO NAV";
            p.OnDeck = false;
            p.Station = double.NaN;
            if (!p.Field) return;
            var path = SSAGlidePath.For(p.Runway, 3, v.mainBody.Radius);
            if (path == null) { p.Runway = "NO DATA"; return; }
            path.Project(v.latitude, v.longitude, v.altitude, out _, out double station, out double h, out double cross);
            p.HeadingError = Math.Abs(Mathf.DeltaAngle((float)SSAAfdsController.GetVesselHeading(v), (float)r.ActiveRunway.HeadingDeg));
            p.Station = station;
            p.OnDeck = Math.Abs(cross) <= SSAField.HalfWidth && h > -10 && h < 30 && SSAField.OnStrip(p.Runway,station);
            if (p.OnDeck) p.Height = h;
        }

        private void HomeNotes(SSAEfbModel m)
        {
            Vessel v = V;
            int cams = CameraNames().Count;
            m.AppNote[(int)SSAEfbApp.Cameras] = cams == 0 ? "no camera" : cams == 1 ? "1 camera" : $"{cams} cameras";
            m.AppNote[(int)SSAEfbApp.Crew] = $"{v.GetCrewCount()} / {v.GetCrewCapacity()}";
            int alarms = 0;
            if (AlarmClockScenario.Instance != null)
            {
                var list = AlarmClockScenario.Instance.alarms;
                for (int k = 0; k < list.Count; k++) if (list.At(k).vesselId == v.persistentId) alarms++;
            }
            m.AppNote[(int)SSAEfbApp.Alarms] = alarms == 0 ? null : $"{alarms} set";
            int ready = 0;
            foreach (var experiment in v.FindPartModulesImplementing<ModuleScienceExperiment>()) if (experiment.GetScienceCount() > 0) ready++;
            m.AppNote[(int)SSAEfbApp.Science] = ready == 0 ? null : $"{ready} with data";
            MechJeb.Poll();
            var e = _s.Entry;
            m.AppNote[(int)SSAEfbApp.Autopilot] = e.Conflict ? "CTL CONFLICT" : e.Unexpected ? "AP DISC" : e.Active ?
                e.Limited ? "CTL LIMIT" : e.Inhibited ? "RCS INHIB" : $"ENTRY  {e.TargetAoa:0.0}°" :
                e.MjActive || e.Owner == "SAS" ? e.Owner + " " + e.AttitudeMode :
                ResumeReady ? "CONFIRM RESUME" : _s.Afds.VnavSelected && _s.Afds.Vnav.Reason == "RESET MCP ALT" ?
                "RESET MCP ALT" : _s.Afds.Vnav.SlowForTurn ? "SLOW FOR TURN" : e.Owner;
            m.AppNote[(int)SSAEfbApp.Resources] = _s.Ovh.Electric.Alert ? _s.Ovh.Electric.Level ==
                SSAElectricLevel.Warning ? "LOW ELECTRIC BUS" : "ELEC DISCHARGE" : null;
            m.AppNote[(int)SSAEfbApp.Log] = _log.Count == 0 ? null : $"{_log.Count} events";
        }

        // ---------------------------------------------------------------------------------------- CREW + TAC-LS
        // TAC-LS default consumption per Kerbal per second (TacLifeSupport GlobalSettings)
        private static readonly string[] LsRes = { "Food", "Water", "Oxygen", "ElectricCharge" };
        private static readonly string[] LsNames = { "FOOD", "WATER", "OXYGEN", "ELEC" };
        private static readonly double[] LsRate = { 0.000016927083333, 0.000011188078704, 0.001713537562385, 0.014166666666667 };

        private void CrewData(SSAEfbModel m)
        {
            Vessel v = V;
            m.Crew.Clear();
            foreach (Part p in v.parts)
                foreach (ProtoCrewMember c in p.protoModuleCrew)
                {
                    string seat = c.seat != null && !string.IsNullOrEmpty(c.seat.displayseatName) ? Localizer.Format(c.seat.displayseatName)
                        : c.seatIdx >= 0 ? "seat " + (c.seatIdx + 1) : "";
                    m.Crew.Add(new SSAEfbCrewRow
                    {
                        Name = c.displayName, Trait = c.GetLocalizedTrait(), Level = c.experienceLevel,
                        Seat = Plain(p.partInfo.title) + (seat.Length > 0 ? " · " + seat : "")
                    });
                }
            m.CrewCapacity = v.GetCrewCapacity();
            m.LifeSupportInstalled = TacAvailable;
            m.LifeSupport.Clear();
            if (!m.LifeSupportInstalled) return;
            int crew = Math.Max(1, v.GetCrewCount());
            for (int k = 0; k < LsRes.Length; k++)
            {
                var def = PartResourceLibrary.Instance.GetDefinition(LsRes[k]);
                if (def == null) continue;
                v.GetConnectedResourceTotals(def.id, out double amt, out double max);
                double rate = Rate(LsRes[k]);
                double use = k < 3 ? Math.Max(rate, LsRate[k] * crew) : rate;
                double left = use > 1e-9 ? amt / use : double.PositiveInfinity;
                var g = new SSAEfbGaugeRow { Name = LsNames[k], Fraction = max > 0 ? (float)(amt / max) : 0 };
                if (max <= 0) { g.Right = "none"; g.Tone = 3; }
                else
                {
                    g.Right = double.IsInfinity(left) ? (rate < -1e-6 ? $"charging {-rate:0.0}/s" : "stable") : SSAEfbRenderer.Span(left);
                    g.Tone = left < 21600 ? 2 : left < 3 * 21600 ? 1 : 0;
                    g.Detail = $"{amt:0.#} / {max:0.#}";
                }
                m.LifeSupport.Add(g);
            }
        }

        // ---------------------------------------------------------------------------------------- RESOURCES
        private readonly Dictionary<string, double[]> _resRate = new Dictionary<string, double[]>();   // name -> amount, ut, rate

        private void SampleResources()
        {
            Vessel v = V;
            if (v == null || PartResourceLibrary.Instance == null) return;
            double ut = Planetarium.GetUniversalTime();
            foreach (var def in PartResourceLibrary.Instance.resourceDefinitions)
            {
                v.GetConnectedResourceTotals(def.id, out double amt, out double max);
                if (max <= 0) { _resRate.Remove(def.name); continue; }
                if (_resRate.TryGetValue(def.name, out var r))
                {
                    double dt = ut - r[1];
                    if (dt > 0.2)
                    {
                        double rate = (r[0] - amt) / dt;            // + = consuming
                        r[2] = Math.Abs(r[2]) < 1e-12 ? rate : 0.6 * r[2] + 0.4 * rate;
                        r[0] = amt;
                        r[1] = ut;
                    }
                }
                else _resRate[def.name] = new[] { amt, ut, 0.0 };
            }
        }

        private double Rate(string name) => _resRate.TryGetValue(name, out var r) ? r[2] : 0;

        private static readonly string[] ResOrder = { "LiquidFuel", "Oxidizer", "MonoPropellant", "ElectricCharge", "XenonGas", "IntakeAir", "SolidFuel", "Ore", "Ablator" };

        private void ResourceData(SSAEfbModel m)
        {
            Vessel v = V;
            m.Resources.Clear();
            var rows = new List<KeyValuePair<int, SSAEfbGaugeRow>>();
            foreach (var def in PartResourceLibrary.Instance.resourceDefinitions)
            {
                if (!def.isVisible) continue;
                // Isolated batteries can be absent from the connected resource subset.
                bool electric = def.name == "ElectricCharge";
                double amt, max;
                if (electric) { amt = _s.Ovh.EcAmount; max = _s.Ovh.EcMax; }
                else v.GetConnectedResourceTotals(def.id, out amt, out max);
                if (max <= 0) continue;
                double rate = Rate(def.name);
                float frac = (float)(amt / max);
                var g = new SSAEfbGaugeRow
                {
                    Name = Localizer.Format(def.displayName), Fraction = frac, Right = $"{Group(amt)} / {Group(max)}",
                    Tone = frac < 0.1f ? 2 : frac < 0.25f ? 1 : 0
                };
                if (electric)
                {
                    var e = _s.Ovh.Electric;
                    g.Name = e.Level == SSAElectricLevel.Warning ? "LOW ELECTRIC BUS" :
                        e.Alert ? "ELEC DISCHARGE" : "ELECTRIC CHARGE";
                    if (e.Alert) g.Name += "   " + _s.DisplayCas.ElectricAck(e.Level);
                    g.Right += $" EC   {100 * g.Fraction:0.0}%";
                    g.Tone = e.Level == SSAElectricLevel.Warning ? 2 : e.Alert ? 1 : 0;
                    g.Detail = e.Span <= 0 ? "SAMPLING" :
                        $"{e.EstimateNet:+0.00;-0.00;0.00} EC/s   {SSAEfbRenderer.Span(e.EmptySeconds)}";
                }
                else if (rate > 1e-4) g.Detail = $"−{Rate3(rate)}/s   {SSAEfbRenderer.Span(amt / rate)}";
                else if (rate < -1e-4) { g.Detail = $"+{Rate3(-rate)}/s"; g.Tone = Math.Min(g.Tone, 0); }
                else g.Detail = "—";
                int order = Array.IndexOf(ResOrder, def.name);
                rows.Add(new KeyValuePair<int, SSAEfbGaugeRow>(order < 0 ? 100 : order, g));
            }
            rows.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value.Name, b.Value.Name));
            foreach (var r in rows) m.Resources.Add(r.Value);
        }

        private static string Group(double x) => x >= 100 ? Math.Round(x).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ') : x.ToString("0.0", CultureInfo.InvariantCulture);
        private static string Rate3(double r) => r >= 10 ? r.ToString("0", CultureInfo.InvariantCulture) : r >= 1 ? r.ToString("0.0", CultureInfo.InvariantCulture) : r.ToString("0.00", CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------------------------------- ALARMS (stock)
        private void AlarmData(SSAEfbModel m)
        {
            Vessel v = V;
            m.Alarms.Clear();
            var sc = AlarmClockScenario.Instance;
            if (sc != null)
            {
                var list = sc.alarms;
                for (int k = 0; k < list.Count; k++)
                {
                    var a = list.At(k);
                    bool mine = a.vesselId == v.persistentId;
                    m.Alarms.Add(new SSAEfbAlarmRow
                    {
                        Id = a.Id, Title = a.title, TimeTo = a.ut - m.Ut,
                        Note = (a.TypeName ?? "") + (mine || string.IsNullOrEmpty(a.vesselName) ? "" : " · " + a.vesselName)
                    });
                }
            }
            var o = v.orbit;
            bool orbiting = !v.Landed && !v.Splashed && o != null;
            m.AlarmAddable[0] = orbiting && o.eccentricity < 1 && o.ApA > 0;
            m.AlarmAddable[1] = orbiting && o.PeA > -v.mainBody.Radius * 0.9;
            m.AlarmAddable[2] = v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0;
            m.AlarmAddable[3] = orbiting && (o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER || o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE);
            m.AlarmAddable[4] = sc != null;
        }

        private bool AddAlarm(int kind)
        {
            Vessel v = V;
            if (AlarmClockScenario.Instance == null || v == null) return false;
            const double margin = 60;
            switch (kind)
            {
                case 0: return AddNodeAlarm<AlarmTypeApoapsis>(v, margin);
                case 1: return AddNodeAlarm<AlarmTypePeriapsis>(v, margin);
                case 2:
                {
                    if (v.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return false;
                    var a = new AlarmTypeManeuver { vesselId = v.persistentId, vesselName = v.GetDisplayName(), marginEntry = margin, useBurnTimeMargin = true };
                    a.title = a.GetDefaultTitle();
                    a.Maneuver = v.patchedConicSolver.maneuverNodes[0];
                    return AlarmClockScenario.AddAlarm(a);
                }
                case 3: return AddNodeAlarm<AlarmTypeSOI>(v, margin);
                default:
                {
                    var a = new AlarmTypeRaw { title = "EFB +10 MIN", ut = Planetarium.GetUniversalTime() + 600, vesselId = v.persistentId, vesselName = v.GetDisplayName() };
                    return AlarmClockScenario.AddAlarm(a);
                }
            }
        }

        private static bool AddNodeAlarm<T>(Vessel v, double margin) where T : AlarmTypeFlightNodeBase, new()
        {
            var a = new T { vesselId = v.persistentId, vesselName = v.GetDisplayName(), marginEntry = margin };
            a.title = a.GetDefaultTitle();
            a.OnScenarioUpdate();
            if (!a.IsAlarmVesselTheAvailableVessel || !a.CanSetAlarm(KSP.UI.AlarmUIDisplayMode.Add) || a.ut <= Planetarium.GetUniversalTime()) return false;
            return AlarmClockScenario.AddAlarm(a);
        }

        // ---------------------------------------------------------------------------------------- SCIENCE
        private readonly List<ModuleScienceExperiment> _exps = new List<ModuleScienceExperiment>();
        private readonly Dictionary<string, string> _resultText = new Dictionary<string, string>();
        private static MethodInfo _gatherData;

        private void ScienceData(SSAEfbModel m, SSAEfbScreen s)
        {
            Vessel v = V;
            _exps.Clear();
            _exps.AddRange(v.FindPartModulesImplementing<ModuleScienceExperiment>());
            var sit = ScienceUtil.GetExperimentSituation(v);
            Biome(v, out string biome, out string disp);
            m.Situation = $"{v.mainBody.displayName.LocalizeRemoveGender()} {SituationName(sit)}" + (string.IsNullOrEmpty(disp) ? "" : " · " + disp);
            m.Science.Clear();
            float mult = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Parameters.Career.ScienceGainMultiplier : 1f;
            foreach (var e in _exps)
            {
                var exp = e.experiment;
                var row = new SSAEfbSciRow
                {
                    Title = exp != null ? exp.experimentTitle : Localizer.Format(e.experimentActionName),
                    Part = Plain(e.part.partInfo.title)
                };
                var data = e.GetData();
                if (e.Inoperable) row.Status = SSAEfbSciStatus.Inoperable;
                else if (data != null && data.Length > 0)
                {
                    row.Status = SSAEfbSciStatus.HasData;
                    var subj = ResearchAndDevelopment.GetSubjectByID(data[0].subjectID);
                    row.DataValue = subj != null ? ResearchAndDevelopment.GetScienceValue(data[0].dataAmount, data[0].scienceValueRatio, subj) * mult : 0;
                }
                else if (e.Deployed) row.Status = SSAEfbSciStatus.NeedsReset;
                else if (exp == null || !exp.IsAvailableWhile(sit, v.mainBody)) row.Status = SSAEfbSciStatus.Unavailable;
                else row.Status = SSAEfbSciStatus.Ready;
                if (exp != null && row.Status == SSAEfbSciStatus.Ready)
                {
                    bool biomeOn = exp.BiomeIsRelevantWhile(sit);
                    var tmp = new ScienceSubject(exp, sit, v.mainBody, biomeOn ? biome : "", biomeOn ? disp : "");
                    var subj = ResearchAndDevelopment.GetSubjectByID(tmp.id) ?? tmp;
                    row.ValueHere = ResearchAndDevelopment.GetScienceValue(exp.baseValue * exp.dataScale, e.scienceValueRatio, subj) * mult;
                }
                m.Science.Add(row);
            }
            m.SciResult = null;
            if (s.ScienceOpen >= 0 && s.ScienceOpen < _exps.Count)
            {
                var e = _exps[s.ScienceOpen];
                var data = e.GetData();
                if (data == null || data.Length == 0)
                {
                    if (!e.Deployed) s.ScienceOpen = -1;   // collecting: keep the panel request until the data arrives
                    return;
                }
                var d = data[0];
                var subj = ResearchAndDevelopment.GetSubjectByID(d.subjectID);
                if (!_resultText.TryGetValue(d.subjectID, out string text))
                    _resultText[d.subjectID] = text = ResearchAndDevelopment.GetResults(d.subjectID);
                var tx = ScienceUtil.GetBestTransmitter(v);
                m.SciResult = new SSAEfbSciResult
                {
                    Experiment = m.Science[s.ScienceOpen].Title, Title = d.title, Text = text, DataMits = d.dataAmount,
                    Recover = subj != null ? ResearchAndDevelopment.GetScienceValue(d.dataAmount, d.scienceValueRatio, subj) * mult : 0,
                    Transmit = subj != null ? ResearchAndDevelopment.GetScienceValue(d.dataAmount, d.scienceValueRatio, subj, d.baseTransmitValue) * mult : 0,
                    CanTransmit = tx != null && tx.CanTransmit(), CanKeep = StoreTarget(v, e) != null
                };
            }
        }

        private static void Biome(Vessel v, out string biome, out string disp)
        {
            var lv = v.EVALadderVessel;
            if (!string.IsNullOrEmpty(lv.landedAt))
            {
                biome = Vessel.GetLandedAtString(lv.landedAt);
                disp = Localizer.Format(lv.displaylandedAt);
            }
            else
            {
                biome = ScienceUtil.GetExperimentBiome(lv.mainBody, lv.latitude, lv.longitude);
                disp = ScienceUtil.GetBiomedisplayName(lv.mainBody, biome);
            }
            if (string.IsNullOrEmpty(disp)) disp = biome;
        }

        private static string SituationName(ExperimentSituations s)
        {
            switch (s)
            {
                case ExperimentSituations.SrfLanded: return "landed";
                case ExperimentSituations.SrfSplashed: return "splashed";
                case ExperimentSituations.FlyingLow: return "flying low";
                case ExperimentSituations.FlyingHigh: return "flying high";
                case ExperimentSituations.InSpaceLow: return "space low";
                default: return "space high";
            }
        }

        private ModuleScienceExperiment OpenExperiment(int i)
        {
            int k = _screens[i].ScienceOpen;
            return k >= 0 && k < _exps.Count ? _exps[k] : null;
        }

        /// <summary>Stock DeployExperiment checks, then gathers WITHOUT the stock results dialog (the EFB shows it).</summary>
        private void ScienceRun(int i, int k)
        {
            if (k < 0 || k >= _exps.Count) return;
            var e = _exps[k];
            if (e.experiment == null || e.Deployed || e.Inoperable) return;
            if (!e.availableShielded && e.part.ShieldedFromAirstream) { ToastMsg(i, "实验被遮挡  SHIELDED"); return; }
            string msg = "";
            if (!ScienceUtil.RequiredUsageInternalAvailable(V, e.part, (ExperimentUsageReqs)e.usageReqMaskInternal, e.experiment, ref msg))
            {
                ToastMsg(i, string.IsNullOrEmpty(msg) ? "条件不满足" : msg);
                return;
            }
            if (e.useCooldown && e.cooldownToGo > 0) { ToastMsg(i, "冷却中  COOLDOWN"); return; }
            if (_gatherData == null) _gatherData = typeof(ModuleScienceExperiment).GetMethod("gatherData", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(bool) }, null);
            if (_gatherData != null)
            {
                e.Events["DeployExperiment"].active = false;
                e.StartCoroutine((IEnumerator)_gatherData.Invoke(e, new object[] { false }));
            }
            else e.DeployExperiment();
            _screens[i].ScienceOpen = k;
        }

        private static ModuleScienceContainer StoreTarget(Vessel v, ModuleScienceExperiment e)
        {
            foreach (var c in v.FindPartModulesImplementing<ModuleScienceContainer>())
                if (c.part != e.part && (c.capacity == 0 || c.GetScienceCount() < c.capacity)) return c;
            return null;
        }

        private void ScienceKeep(int i)
        {
            var e = OpenExperiment(i);
            if (e == null) return;
            var c = StoreTarget(V, e);
            if (c != null && c.StoreData(new List<IScienceDataContainer> { e }, false)) ToastMsg(i, "已存入  STORED · " + Plain(c.part.partInfo.title));
            _screens[i].ScienceOpen = -1;
        }

        private void ScienceTransmit(int i)
        {
            var e = OpenExperiment(i);
            var tx = ScienceUtil.GetBestTransmitter(V);
            if (e == null || tx == null) return;
            var data = e.GetData();
            if (data == null || data.Length == 0) return;
            var d = data[0];
            var subj = ResearchAndDevelopment.GetSubjectByID(d.subjectID);
            float full = subj != null ? ResearchAndDevelopment.GetScienceValue(d.dataAmount, d.scienceValueRatio, subj) : 0;
            float baseX = subj != null ? ResearchAndDevelopment.GetScienceValue(d.dataAmount, d.scienceValueRatio, subj, d.baseTransmitValue) : 0;
            float bonus = 1f;
            var conn = V.connection;
            if (CommNet.CommNetScenario.CommNetEnabled && conn != null && conn.Comm != null && conn.Comm.scienceCurve != null && conn.ControlPath != null)
                bonus += (float)conn.Comm.scienceCurve.Evaluate((float)conn.ControlPath.signalStrength);
            if (baseX * bonus > full && baseX > 0) bonus = full / baseX;
            d.transmitBonus = full > 0 ? bonus : 0;
            tx.TransmitData(new List<ScienceData> { d });
            e.DumpData(d);
            _screens[i].ScienceOpen = -1;
            ToastMsg(i, "正在传送  TRANSMITTING");
        }

        private void ScienceDiscard(int i)
        {
            var e = OpenExperiment(i);
            var data = e?.GetData();
            if (data != null && data.Length > 0) e.DumpData(data[0]);
            _screens[i].ScienceOpen = -1;
        }

        private void ScienceReset(int i, int k)
        {
            if (k < 0 || k >= _exps.Count) return;
            var e = _exps[k];
            if (!e.resettable || e.Inoperable) { ToastMsg(i, "无法复位  NOT RESETTABLE"); return; }
            e.ResetExperiment();
        }

        // ---------------------------------------------------------------------------------------- AUTOPILOT (MechJeb)
        private void AfdsData(SSAEfbModel m)
        {
            var af = _s.Afds;
            var n = af.Vnav;
            var v = V;
            var e = _s.Entry;
            m.Entry = new SSAEfbEntry
            {
                Active = e.Active, Owner = e.Owner, Attitude = e.AttitudeMode, Conflict = e.Conflict,
                ConflictDetail = e.ConflictDetail, Limited = e.Limited, Unexpected = e.Unexpected, Notice = e.Notice,
                Inhibited = e.Inhibited, Jets = e.JetsActive, Master = e.RcsOn, Mono = e.MonoFraction,
                RollMode = e.RollMode, RcsMode = e.RcsMode, TargetAoa = e.TargetAoa, TargetBank = e.TargetBank,
                Alpha = e.Alpha, Beta = e.Beta, Bank = e.Bank, DynamicPressure = _s.DynPressKpa,
                Pitch = e.Pitch, Roll = e.Roll, Yaw = e.Yaw, JetPitch = e.JetPitch, JetRoll = e.JetRoll,
                JetYaw = e.JetYaw, WheelDemand = e.WheelDemand, WheelHigh = e.WheelHigh, WheelFault = e.WheelFault
            };
            bool sas = m.Entry.Owner == "SAS";
            m.AirAvailable = AirAvailable;
            m.AfStatus = m.Entry.Owner;
            var route = _s.Fmc;
            string hand = e.FbwActive ? "FBW" : "MAN";
            string intervention = (af.SpeedIntervention ? "SPD INTV  " : "") +
                (af.AltitudeIntervention ? "ALT INTV " + n.BypassedFix : "");
            m.AfLast = $"HAND  {hand}    /    {(intervention.Length>0 ? intervention : af.LastEvent)}";
            m.AfTurn = route.ArrivalActive ? route.ArrivalName + (route.ArrivalTurning ? " / JOIN" : " / FINAL") :
                af.RollMode == AfdsRollMode.Lnav && route.RadiusKm > 0 ?
                $"{route.JoinMode}   R {route.RadiusKm:0.0} km" : "";
            m.AfBrake = af.DecelDistance > 0 && n.CurrentRoute ? $"DECEL  {af.DecelDistance*.001:0.0} km" : "";
            m.AfSpool = af.SpoolSeconds > 0 ? $"SPOOL  {af.SpoolSeconds:0.0} s" : "DIRECT";
            m.Cmd = af.CmdA;
            m.RollAuto = af.CwsOn || (af.CmdA && af.RollSelected);
            m.PitchAuto = af.CwsOn || (af.CmdA && af.PitchSelected);
            m.PowerAuto = af.AutoThrust;
            m.Lnav = af.RollMode == AfdsRollMode.Lnav;
            m.Vnav = af.VnavSelected;
            m.App = af.AppArmed;
            m.Resume = ResumeReady;
            string manual = e.MjActive ? "MECHJEB" : sas ? "SAS" : hand == "FBW" ? "FBW" : "MANUAL";
            m.AfRoll = m.RollAuto ? af.GetFmaRollLabel() : manual;
            m.AfPitch = m.PitchAuto ? af.GetFmaPitchLabel() : manual;
            bool mjPower = (m.MjEngaged && MechJeb.Program >= 0 && MechJeb.Program < 4) ||
                e.MjActive && (m.Entry.Attitude == "NODE ALIGN" || m.Entry.Attitude == "NODE LEAD" || m.Entry.Attitude == "NODE BURN");
            m.PowerAuto |= mjPower;
            m.AfPower = mjPower ? "MECHJEB" : af.AutoThrust ? af.GetFmaAtLabel() : af.AtArm ? "A/T ARM" : "MANUAL";
            string bank = af.BankIndex == 0 ? "AUTO " + af.BankLimitDeg + "°" : af.BankWindow + (af.BankIndex < 6 ? "°" : "");
            m.RollTarget = af.CwsOn ? $"HOLD {af.CwsBank:+0;-0;0}°" : $"BANK {bank}   /   {af.CommandedCourseDeg:000}°";
            m.RollNow = $"HDG {SSAAfdsController.GetVesselHeading(v):000}°    ROLL {-SSAAfdsController.GetVesselRoll(v):+0.0;-0.0;0}°";
            m.PitchTarget = af.VsPreset ? $"MCP {af.AltTargetM:0} m   /   SEL {af.VsTargetMs:+0;-0;0}" :
                af.CwsOn ? $"HOLD {af.CwsPitch:+0;-0;0}°" : $"MCP {af.AltTargetM:0} m   /   VS {af.CommandVs:+0;-0;0}";
            m.PitchNow = $"ALT {v.altitude:0} m    VS {v.verticalSpeed:+0;-0;0}";
            m.PowerTarget = af.FmcSpeed ? $"FMC IAS {af.SpeedCommand:0} m/s" :
                af.MachMode ? $"MCP M {af.MachTarget:0.00}" : $"MCP IAS {af.IasTargetMs:0} m/s";
            m.PowerNow = n.TurnGs > 0 && !af.OnGlide ?
                $"IAS {_s.IasMs:0}  GS {v.horizontalSrfSpeed:0}  THR {v.ctrlState.mainThrottle * 100:0}%" :
                $"IAS {_s.IasMs:0}  THR {v.ctrlState.mainThrottle * 100:0}%  ENG {af.ActualLever * 100:0}%";
            m.HasPath = m.AirAvailable && m.Vnav && n.Valid;
            m.TurnLimit = m.AirAvailable && !af.OnGlide && n.TurnGs > 0 ?
                $"MAX TURN GS  {n.TurnGs:0} m/s" : "";
            m.TurnIas = n.TurnIas > 0 ? $"EST IAS  {n.TurnIas:0} m/s" : "IAS UNAVAILABLE";
            m.SlowForTurn = n.SlowForTurn;
            m.AfReason = !m.AirAvailable ? e.Active ? "ENTRY ACTIVE" : m.MjEngaged || e.MjActive ? "MECHJEB ACTIVE" :
                !e.AaMaster ? "AA ISOLATED" : "ORBITAL DOMAIN" :
                af.Notice == "UNSTABLE  GO AROUND" ? "UNSTABLE" :
                m.Resume ? "CONFIRM RESUME" :
                m.Vnav && n.Reason == "RESET MCP ALT" ? n.Reason :
                m.Vnav && n.Reason == "CONFIRM RESUME" ? "CHECK VNAV" :
                m.Vnav && n.Reason == "LOW ENERGY" ? n.Reason :
                m.TurnLimit.Length > 0 && n.TurnIas > 0 && n.TurnIas < n.VappIas ? "TURN BELOW VAPP" :
                m.SlowForTurn ? "SLOW FOR TURN" :
                !af.AtmosphereAutopilotAvailable ? "AA UNAVAILABLE" :
                m.Vnav ? n.Reason : af.OnGlide ? "G/S CAPTURED" :
                af.AppArmed ? (af.RollArm != null ? "WAIT FOR LOC" : "WAIT FOR G/S") :
                af.CwsOn ? "ATTITUDE HOLD" : af.NeedAa ? m.Lnav ? "TRACK ROUTE" : af.GetFmaStatusLabel() :
                af.CmdA ? "SELECT A MODE" : "MANUAL FLIGHT";
            m.AfAlert = m.AfReason == "SLOW FOR TURN" || m.AfReason == "RESET MCP ALT" || m.AfReason == "TURN SPACE" || m.Resume ||
                m.AfReason == "UNSTABLE" || m.AfReason == "MCP LIMIT" || m.AfReason == "CHECK VNAV" || m.AfReason == "TURN BELOW VAPP" ||
                m.AfReason == "HIGH ON PATH" || m.AfReason == "UNABLE PATH" || m.AfReason == "LOW ENERGY" ||
                m.AfReason == "DRAG REQUIRED" || m.AfReason == "AA UNAVAILABLE" || (m.Vnav && !n.Valid);
            m.AfNext = NextAction(m, af);
            m.AfMcp = (float)af.AltTargetM;
            m.AfAltitude = (float)v.altitude;
            m.LandingTitle = null;
            var ils = _s.Runway;
            if (af.OnGlide && ils.Profile != null && m.AirAvailable)
            {
                var flare = af.Landing;
                m.PitchTarget = $"FPA CMD  {flare.Command:+0.0;-0.0;0}\u00b0";
                m.LandingTitle = ils.ActiveRunway.ShortId + (flare.Active ? "   FLARE" : "   G/S 3.0\u00b0");
                m.LandingTrack = $"PATH  {ils.PathError:+0.0;-0.0;0} m     XTK  {ils.CrossTrackKm*1000:+0.0;-0.0;0} m";
                m.LandingHeight = $"GEAR HT  {ils.WheelsHeight:0.0} m    {(ils.GroundMeasured ? "CAL" : "EST")}    /    SINK  {ils.DeckSink:0.0} m/s";
                m.LandingRate = $"GS  {v.horizontalSrfSpeed:0} m/s      {(ils.Station < 0 ? "TO THR" : "PAST THR")}  {Math.Abs(ils.Station):0} m";
                m.AfReason = flare.Advisory ?? (flare.Active ? "FLARE" : "G/S CAPTURED");
                m.AfAlert = flare.Advisory != null;
                m.AfNext = flare.Advisory == "CHECK HEIGHT" ? "TAKE CONTROL" :
                    !af.CmdA ? "F/D ONLY" : af.AtMode == AfdsAtMode.Retard ? "RETARD" :
                    !af.AutoThrust ? "MANUAL THRUST" : $"FLARE EST  {flare.Trigger:0} m";
            }
            if (e.Active || e.MjActive || sas)
            {
                m.AfReason = e.Active ? e.Limited ? "CTL LIMIT" : e.Inhibited ? "RCS INHIB" : "ENTRY ACTIVE" :
                    e.MjActive ? "MECHJEB ACTIVE" : "SAS ACTIVE";
                m.AfAlert = e.Active && (e.Limited || e.Inhibited);
                m.RollAuto = !e.Active || e.RollMode != 0;
                m.PitchAuto = true;
                m.AfRoll = e.Active ? _s.DisplayFlight.RollLabel : m.Entry.Owner;
                m.AfPitch = e.Active ? _s.DisplayFlight.PitchLabel : m.Entry.Owner;
                m.AfTurn = m.AfBrake = m.TurnLimit = "";
                m.HasPath = false;
                if (!af.AutoThrust)
                {
                    m.AfSpool = "";
                    m.PowerTarget = mjPower ? m.Entry.Attitude : "PILOT THROTTLE";
                    m.PowerNow = $"THR {v.ctrlState.mainThrottle * 100:0}%";
                }
                m.RollTarget = e.Active ? $"BANK {e.Bank:+0.0;-0.0;0}°" : m.Entry.Attitude;
                m.PitchTarget = e.Active ? $"AOA {e.Alpha:0.0}°    SLIP {e.Beta:+0.0;-0.0;0}°" : m.Entry.Attitude;
                m.AfNext = e.Active ? "OPEN ENTRY" : m.Entry.Attitude;
                m.AfLast = e.Active ? e.Limited ? "CTL LIMIT" : e.Inhibited ? "RCS INHIB" : "ENTRY ATTITUDE" : m.Entry.Attitude;
            }
            if (e.Conflict || e.Unexpected)
            {
                m.AfLast = e.Conflict ? e.ConflictDetail : e.Notice;
                m.AfReason = e.Conflict ? "CTL CONFLICT" : "AP DISC";
                m.AfAlert = true;
                m.AfNext = "CHECK CONTROL SOURCE";
            }
            if (!m.HasPath) return;
            m.AfFix = n.Plan.Fix;
            m.AfHeight = (float)n.Plan.Height;
            m.AfDistance = (float)(n.Plan.Distance * .001);
            m.AfPath = (float)n.Path;
            m.AfError = (float)n.Error;
            m.AfExtra = (float)(n.Extra * .001);
            m.AfTod = (float)route.DescentKm;
            m.AfPrediction = (float)n.Predicted;
        }

        internal static string NextAction(SSAEfbModel m, SSAAfdsController af)
        {
            var n = af.Vnav;
            switch (m.AfReason)
            {
                case "UNSTABLE": return "GO AROUND";
                case "CONFIRM RESUME": return "CHECK PATH / PRESS RESUME";
                case "RESET MCP ALT": case "MCP LIMIT": return "SET CLEARED ALTITUDE";
                case "CHECK VNAV": case "NO ACT ROUTE": case "NO VERTICAL PATH": return "CHECK ACT ROUTE";
                case "TURN BELOW VAPP": return "CHECK VAPP / EXTEND";
                case "SLOW FOR TURN": return af.FmcSpeed ? "MONITOR DECELERATION" :
                    n.TurnIas > 0 ? "CHECK IAS / SLOW DOWN" : "CHECK GROUND SPEED";
                case "TURN SPACE": case "HIGH ON PATH": case "UNABLE PATH":
                    return n.Plan.Conflict != null ? "CHECK " + n.Plan.Conflict : "CHECK ROUTE / EXTEND";
                case "LOW ENERGY": return "CHECK SPEED / THRUST";
                case "DRAG REQUIRED": return "CHECK SPEEDBRAKE";
                case "ARM APP": return m.App ? (af.RollArm != null ? "WAIT FOR LOC" : "WAIT FOR G/S") : "VERIFY ILS / ARM APP";
                case "AA UNAVAILABLE": return "FLY MANUALLY";
            }
            if (af.RollArm != null) return "MONITOR LOC CAPTURE";
            if (af.PitchArm != null) return af.PitchArm + " ARMED";
            if (m.HasPath) return n.ToDescent <= 0 ? "TO " + n.Plan.Fix : "MONITOR T/D";
            return af.CmdA && !m.PitchAuto ? "PILOT CONTROLS PITCH" : af.LastEvent;
        }

        private void MechJebData(SSAEfbModel m)
        {
            Vessel v = V;
            var mj = MechJeb;
            mj.Poll();
            m.MjPresent = SSAMechJeb.Installed && mj.Present;
            m.MjEngaged = mj.Engaged;
            m.McpLock = McpEngaged;
            AfdsData(m);
            if (!m.MjPresent) return;
            m.MjStatus = mj.ShortName + (string.IsNullOrEmpty(mj.Status) ? "" : " · " + mj.Status);
            bool node = mj.HasNode;
            var tgt = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            bool tgtVessel = tgt is Vessel, tgtPort = tgt is ModuleDockingNode;
            m.MjTiles[0] = new SSAEfbMjTile { Name = "ASCENT", Detail = $"{mj.AscentKm:0} km  {mj.AscentInc:0.0}°", Available = v.Landed || v.situation == Vessel.Situations.PRELAUNCH || v.situation == Vessel.Situations.FLYING };
            m.MjTiles[1] = new SSAEfbMjTile { Name = "LAND", Detail = v.Landed ? "landed" : "target or untargeted", Available = !v.Landed && !v.Splashed };
            m.MjTiles[2] = new SSAEfbMjTile { Name = "EXECUTE NODE", Detail = node ? $"Δv {v.patchedConicSolver.maneuverNodes[0].DeltaV.magnitude:0} m/s" : "no node", Available = node };
            m.MjTiles[3] = new SSAEfbMjTile { Name = "RENDEZVOUS", Detail = tgtVessel || tgtPort ? tgt.GetName() : "no target", Available = (tgtVessel || tgtPort) && !v.Landed };
            m.MjTiles[4] = new SSAEfbMjTile { Name = "DOCKING", Detail = tgtPort ? tgt.GetName() : "target a docking port", Available = tgtPort };
            m.MjTiles[5] = new SSAEfbMjTile { Name = "ATTITUDE", Detail = SSAEfbRenderer.MjAttitudeName(mj.AttitudeIndex), Available = true };
            for (int k = 0; k < 6; k++) m.MjTiles[k].Active = mj.Engaged && mj.Program == k;
        }

        // ---------------------------------------------------------------------------------------- ORBIT
        private CelestialBody _targetBody;

        private void CycleTargetBody()
        {
            var list = TransferCandidates();
            if (list.Count == 0) { _targetBody = null; return; }
            int k = _targetBody == null ? -1 : list.IndexOf(_targetBody);
            _targetBody = k + 1 < list.Count ? list[k + 1] : null;
        }

        private List<CelestialBody> TransferCandidates()
        {
            var body = V.mainBody;
            var list = new List<CelestialBody>(body.orbitingBodies);
            if (body.referenceBody != null && body.referenceBody != body)
                foreach (var b in body.referenceBody.orbitingBodies) if (b != body) list.Add(b);
            return list;
        }

        private void OrbitData(SSAEfbModel m)
        {
            Vessel v = V;
            var o = v.orbit;
            m.Body = v.mainBody.displayName.LocalizeRemoveGender();
            m.Orbit.Clear();
            bool flying = !v.Landed && !v.Splashed;
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "APOAPSIS", Value = o.eccentricity < 1 ? Km(o.ApA) : "escape", Note = flying && o.eccentricity < 1 ? SSAEfbRenderer.TimeTo(o.timeToAp) : "" });
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "PERIAPSIS", Value = Km(o.PeA), Note = flying ? SSAEfbRenderer.TimeTo(o.timeToPe) : "" });
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "INCLINATION", Value = $"{o.inclination:0.00}°" });
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "ECCENTRICITY", Value = o.eccentricity.ToString("0.0000", CultureInfo.InvariantCulture) });
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "PERIOD", Value = o.eccentricity < 1 ? SSAEfbRenderer.Span(o.period) : "—" });
            string soi = "—", soiNote = "";
            if (flying && (o.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER || o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE) && o.nextPatch != null)
            {
                soi = (o.patchEndTransition == Orbit.PatchTransitionType.ESCAPE ? "ESCAPE → " : "→ ") + o.nextPatch.referenceBody.displayName.LocalizeRemoveGender();
                soiNote = SSAEfbRenderer.TimeTo(o.EndUT - m.Ut);
            }
            m.Orbit.Add(new SSAEfbOrbitLine { Label = "NEXT SOI", Value = soi, Note = soiNote });

            // transfer to a moon of this body or a sibling planet (simple Hohmann)
            if (_targetBody == null && FlightGlobals.fetch.VesselTarget is CelestialBody tb && TransferCandidates().Contains(tb)) _targetBody = tb;
            m.TransferTarget = null;
            var t = _targetBody;
            if (t == null || !TransferCandidates().Contains(t)) return;
            m.TransferTarget = t.displayName.LocalizeRemoveGender();
            bool moon = t.referenceBody == v.mainBody;
            CelestialBody central = moon ? v.mainBody : v.mainBody.referenceBody;
            Orbit from = moon ? o : v.mainBody.orbit;
            double mu = central.gravParameter, r1 = moon ? (flying ? o.semiMajorAxis : v.mainBody.Radius) : from.semiMajorAxis, r2 = t.orbit.semiMajorAxis;
            if (r1 <= 0) return;
            double at = (r1 + r2) / 2, tof = Math.PI * Math.Sqrt(at * at * at / mu);
            double n1 = Math.Sqrt(mu / (r1 * r1 * r1)) * Mathf.Rad2Deg, n2 = Math.Sqrt(mu / (r2 * r2 * r2)) * Mathf.Rad2Deg;
            double need = Repeat(180 - n2 * tof);
            Vector3d p1 = moon ? o.pos : from.pos, p2 = t.orbit.pos, h = (moon ? o.h : from.h).normalized;
            double now = Repeat(Math.Atan2(Vector3d.Dot(h, Vector3d.Cross(p1, p2)), Vector3d.Dot(p1, p2)) * Mathf.Rad2Deg);
            double rel = n1 - n2;   // deg/s the phase angle shrinks by
            double wait = Math.Abs(rel) > 1e-12 ? Repeat(rel > 0 ? now - need : need - now) / Math.Abs(rel) : double.NaN;
            double vInf = Math.Abs(Math.Sqrt(mu / r1) * (Math.Sqrt(2 * r2 / (r1 + r2)) - 1));
            m.PhaseNow = (float)now;
            m.PhaseNeed = (float)need;
            m.WindowIn = wait;
            m.TargetOrbitRatio = (float)(r2 / r1);
            if (moon) { m.TransferDv = (float)vInf; m.TransferNote = "(Hohmann)"; }
            else
            {
                double mup = v.mainBody.gravParameter, rp = flying ? o.semiMajorAxis : v.mainBody.Radius + Math.Max(v.mainBody.atmosphereDepth, 10000) + 10000;
                m.TransferDv = (float)(Math.Sqrt(vInf * vInf + 2 * mup / rp) - Math.Sqrt(mup / rp));
                m.TransferNote = "(ejection)";
            }
        }

        /// <summary>Part titles can carry Unity rich-text tags (e.g. "<color=#6495ED>ODFC</color>" from part-info mods).</summary>
        private static string Plain(string s) => string.IsNullOrEmpty(s) ? "" : System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "").Trim();

        private static double Repeat(double deg) => ((deg % 360) + 360) % 360;
        private static string Km(double m) => Math.Abs(m) >= 1e6 ? $"{m / 1000:#,0} km".Replace(',', ' ') : $"{m / 1000:0.0} km";

        // ---------------------------------------------------------------------------------------- LOG
        private readonly List<SSAEfbLogRow> _log = new List<SSAEfbLogRow>();
        private bool _logInit;
        private Vessel.Situations _lastSit;
        private CelestialBody _lastBody;
        private int _lastStage, _lastDocked, _marks;
        internal int TraceMark { get; private set; }
        internal double TraceMarkUt { get; private set; } = double.NaN;

        private void PollLog()
        {
            Vessel v = V;
            int docked = 0;
            foreach (var dn in v.FindPartModulesImplementing<ModuleDockingNode>())
                if (dn.state != null && dn.state.StartsWith("Docked")) docked++;
            if (!_logInit)
            {
                _logInit = true;
                _lastSit = v.situation; _lastBody = v.mainBody; _lastStage = v.currentStage; _lastDocked = docked;
                return;
            }
            if (v.situation != _lastSit)
            {
                var from = _lastSit;
                _lastSit = v.situation;
                string body = v.mainBody.displayName.LocalizeRemoveGender();
                switch (v.situation)
                {
                    case Vessel.Situations.FLYING:
                    case Vessel.Situations.SUB_ORBITAL:
                        if (from == Vessel.Situations.PRELAUNCH || from == Vessel.Situations.LANDED || from == Vessel.Situations.SPLASHED)
                            AddLog(from == Vessel.Situations.PRELAUNCH ? "LIFTOFF" : "TAKEOFF · " + body);
                        break;
                    case Vessel.Situations.ORBITING: AddLog($"ORBIT · {body}  {v.orbit.ApA / 1000:0} × {v.orbit.PeA / 1000:0} km"); break;
                    case Vessel.Situations.LANDED: AddLog("LANDED · " + body); break;
                    case Vessel.Situations.SPLASHED: AddLog("SPLASHDOWN · " + body); break;
                    case Vessel.Situations.ESCAPING: AddLog("ESCAPE TRAJECTORY · " + body); break;
                }
            }
            if (v.mainBody != _lastBody)
            {
                _lastBody = v.mainBody;
                AddLog("SOI → " + v.mainBody.displayName.LocalizeRemoveGender());
            }
            if (v.currentStage < _lastStage) AddLog("STAGE " + v.currentStage);
            _lastStage = v.currentStage;
            if (docked != _lastDocked) AddLog(docked > _lastDocked ? "DOCKED" : "UNDOCKED");
            _lastDocked = docked;
        }

        private void AddLog(string text, bool mark = false)
        {
            _log.Insert(0, new SSAEfbLogRow { Met = V.missionTime, Text = text, Mark = mark });
            if (_log.Count > 60) _log.RemoveAt(_log.Count - 1);
            Save();
            for (int i = 0; i < SSAEfbScreen.Count; i++) if (_screens[i].App == SSAEfbApp.Log) Touch(i);
        }

        private void LogData(SSAEfbModel m)
        {
            m.Log.Clear();
            m.Log.AddRange(_log);
        }

        private string SaveLog()
        {
            var sb = new StringBuilder();
            foreach (var r in _log)
            {
                if (sb.Length > 0) sb.Append('~');
                sb.Append(r.Met.ToString("0", CultureInfo.InvariantCulture)).Append('^').Append(r.Mark ? 1 : 0).Append('^')
                  .Append(r.Text.Replace("~", "-").Replace("^", "-").Replace("=", "-").Replace("{", "(").Replace("}", ")"));
            }
            return sb.ToString();
        }

        private void LoadLog(string s)
        {
            _log.Clear();
            if (string.IsNullOrEmpty(s)) return;
            foreach (var e in s.Split('~'))
            {
                var f = e.Split('^');
                if (f.Length < 3 || !double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double met)) continue;
                _log.Add(new SSAEfbLogRow { Met = met, Mark = f[1] == "1", Text = f[2] });
                if (f[1] == "1") _marks++;
            }
        }
    }
}
