using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>EFB "tablet OS" apps. Order = home grid order.</summary>
    internal enum SSAEfbApp { Home = -1, Displays = 0, Cameras, Crew, Alarms, Science, Resources, Autopilot, Orbit, Log, Kos, Map, Settings }

    /// <summary>Touch actions registered by the renderer next to what it draws (immediate-mode UI).</summary>
    internal enum SSAEfbAction
    {
        None, Home, OpenApp, Mirror, Softkey,
        CamSelect, CamPrev, CamNext, CamGrid, CamSingle, CamZoomIn, CamZoomOut, CamPagePrev, CamPageNext,
        ScrollUp, ScrollDown,
        SciRun, SciOpen, SciTransmit, SciKeep, SciDiscard, SciReset, SciClose,
        AlarmDelete, AlarmAdd,
        MjEngage, MjDisengage, MjAttitude, MjParam,
        OrbitTarget, Maneuver,
        LogMark, LogClear,
        Brightness, Night, DefaultApp,
        KosKey, Dismiss,
        AuralVol, AuralApPe, AfdsTab, AfdsLnav, AfdsVnav, AfdsResume, AfdsApp, AfdsCmd, AfdsDisconnect,
        EntryKey, EntryRoll, EntryRcs, ReturnPage, ReturnEdit, PerfTab, PerfInput, PerfSend, Amm, Chart
    }

    /// <summary>Persisted per-screen state (EFB_L, EFB_R, MSSTA_1, MSSTA_2).</summary>
    internal sealed class SSAEfbScreen
    {
        internal const int Tablets = 4, Count = Tablets + 6;
        internal SSAEfbApp App = SSAEfbApp.Home;
        internal int Mirror = -1;               // DISPLAYS: -1 = selector, else index into SSAEfbModel.MirrorPages
        internal bool CamGrid;                  // CAMERAS: 2x2
        internal int CamIndex;                  // CAMERAS: selected camera (single view) / first of the grid page
        internal int Brightness = 4;            // 1..5
        internal bool Night;
        internal SSAEfbApp DefaultApp = SSAEfbApp.Home;
        internal int ScienceOpen = -1;          // SCIENCE: experiment whose result panel is open
        internal readonly int[] Scroll = new int[(int)SSAEfbApp.Settings + 1];   // first visible row per app

        // transient (not saved)
        internal bool MjPage, EntryPage;
        internal int ReturnTab, StationIndex;
        internal int AirportTab;
        internal readonly SSAMapView MapView = new SSAMapView {Fit=true,North=true};
        internal readonly SSAChartView Charts = new SSAChartView();
        internal int PerfTab, TakeoffFlap = 1, LandingFlap = 3, ManualVapp, PlanBrake = 4;
        internal string Toast;
        internal float ToastUntil;
        internal int PressedHit = -1, PressedSurface = -1;

        internal void Reset(SSAEfbApp app)
        {
            App = app;
            MjPage = EntryPage = false;
            ReturnTab = PerfTab = ManualVapp = AirportTab = 0;
            Mirror = -1;
            ScienceOpen = -1;
        }

        internal string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append((int)App).Append(',').Append(Mirror).Append(',').Append(CamGrid ? 1 : 0).Append(',').Append(CamIndex)
              .Append(',').Append(Brightness).Append(',').Append(Night ? 1 : 0).Append(',').Append((int)DefaultApp);
            return sb.Append(',').Append(Charts.Favorites).Append(',').Append(Charts.Recent).ToString();
        }

        internal void Deserialize(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            var v = s.Split(',');
            int I(int i, int def) => i < v.Length && int.TryParse(v[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : def;
            App = (SSAEfbApp)Mathf.Clamp(I(0, -1), -1, (int)SSAEfbApp.Settings);
            Mirror = Mathf.Clamp(I(1, -1), -1, SSAEfbModel.MirrorNames.Length - 1);
            CamGrid = I(2, 0) != 0;
            CamIndex = Math.Max(0, I(3, 0));
            Brightness = Mathf.Clamp(I(4, 4), 1, 5);
            Night = I(5, 0) != 0;
            DefaultApp = (SSAEfbApp)Mathf.Clamp(I(6, -1), -1, (int)SSAEfbApp.Settings);
            if(v.Length>8){Charts.Favorites=v[7];Charts.Recent=v[8];}
        }
    }

    internal struct SSAEfbHit
    {
        internal float X0, Y0, X1, Y1;
        internal SSAEfbAction Action;
        internal int Arg;
        internal bool Contains(float x, float y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    }

    /// <summary>Hit boxes of one rendered surface, in full-page coordinates (1280 x 800).</summary>
    internal sealed class SSAEfbHits
    {
        internal readonly List<SSAEfbHit> Items = new List<SSAEfbHit>(64);
        internal float OffsetX, OffsetY;
        internal float Stamp;                   // realtime of the last render (stale surfaces are ignored)

        internal void Begin(float offsetX, float offsetY, float now)
        {
            Items.Clear();
            OffsetX = offsetX;
            OffsetY = offsetY;
            Stamp = now;
        }

        internal int Add(float x0, float y0, float x1, float y1, SSAEfbAction action, int arg = 0)
        {
            Items.Add(new SSAEfbHit { X0 = x0 + OffsetX, Y0 = y0 + OffsetY, X1 = x1 + OffsetX, Y1 = y1 + OffsetY, Action = action, Arg = arg });
            return Items.Count - 1;
        }

        internal int Find(float x, float y)
        {
            for (int i = Items.Count - 1; i >= 0; i--)
                if (Items[i].Contains(x, y)) return i;
            return -1;
        }
    }

    // ---------------------------------------------------------------------------------------------------- data rows
    internal struct SSAEfbCrewRow { internal string Name, Trait, Seat; internal int Level; }

    internal struct SSAEfbGaugeRow
    {
        internal string Name, Detail, Right;
        internal float Fraction;
        internal int Tone;                      // 0 normal (green), 1 caution (amber), 2 warning (red), 3 inactive (grey), 4 info (cyan)
    }

    internal struct SSAEfbAlarmRow { internal string Title, Note; internal double TimeTo; internal uint Id; }

    internal enum SSAEfbSciStatus { Ready, HasData, NeedsReset, Inoperable, Unavailable }

    internal struct SSAEfbSciRow
    {
        internal string Title, Part;
        internal SSAEfbSciStatus Status;
        internal float ValueHere;               // science points for a fresh run in the current situation
        internal float DataValue;               // stored data: recovery value
    }

    internal sealed class SSAEfbSciResult
    {
        internal string Experiment, Title, Text;
        internal float Recover, Transmit, DataMits;
        internal bool CanTransmit, CanKeep;
    }

    internal struct SSAEfbOrbitLine { internal string Label, Value, Note; }

    internal struct SSAEfbLogRow { internal double Met; internal string Text; internal bool Mark; }

    internal struct SSAEfbMjTile { internal string Name, Detail; internal bool Active, Available; }

    internal struct SSAEfbEntry
    {
        internal bool Active, Limited, Conflict, Unexpected, Jets, Inhibited, Master, WheelHigh, WheelFault;
        internal int RollMode, RcsMode;
        internal string Owner, Attitude, Notice, ConflictDetail;
        internal double TargetAoa, TargetBank, Alpha, Bank, Beta, DynamicPressure;
        internal double Pitch, Roll, Yaw, JetPitch, JetRoll, JetYaw, WheelDemand, Mono;
    }

    /// <summary>Everything the EFB renderer draws, refreshed by SSAEfbDisplay from KSP (or by the offline mockups).</summary>
    internal sealed class SSAEfbModel
    {
        internal static readonly string[] AppNames =
            { "DISPLAYS", "CAMERAS", "CREW", "ALARMS", "SCIENCE", "RESOURCES", "AUTOPILOT", "ORBIT", "LOG", "kOS", "MAP", "SETTINGS" };
        internal static readonly string[] MirrorNames = { "PFD", "ND", "EICAS", "ORB", "DOCK", "SYS", "LIFE" };

        internal readonly SSAEfbPerf Perf = new SSAEfbPerf();
        internal readonly ManeuverView Maneuver = new ManeuverView();
        internal string StowNote;
        internal SSADeorbitModel Return = new SSADeorbitModel();
        internal SSAGroundMap Ground;
        internal string StationName = "SSA EFB";
        internal double Met, Ut;
        internal string UtText = "";
        internal bool Powered = true;
        // S5 aural settings (vessel-wide, shown on SETTINGS)
        internal int AuralVol = 4;
        internal bool AuralApPe;

        // availability (true = mod installed / feature usable)
        internal readonly bool[] AppAvailable = { true, true, true, true, true, true, true, true, true, true, true, true };
        internal readonly string[] AppMissing = new string[12];   // mod name shown as "未安装 <mod>" when unavailable
        internal readonly string[] AppNote = new string[12];      // small note under the icon ("6 cameras", "3 ready")

        // CAMERAS
        internal readonly List<string> Cameras = new List<string>();

        // CREW + LIFE SUPPORT
        internal readonly List<SSAEfbCrewRow> Crew = new List<SSAEfbCrewRow>();
        internal int CrewCapacity;
        internal bool LifeSupportInstalled;
        internal readonly List<SSAEfbGaugeRow> LifeSupport = new List<SSAEfbGaugeRow>();

        // ALARMS
        internal readonly List<SSAEfbAlarmRow> Alarms = new List<SSAEfbAlarmRow>();
        internal readonly bool[] AlarmAddable = new bool[5];     // AP, PE, NODE, SOI, +10 MIN

        // SCIENCE
        internal string Situation = "";
        internal readonly List<SSAEfbSciRow> Science = new List<SSAEfbSciRow>();
        internal SSAEfbSciResult SciResult;

        // RESOURCES
        internal readonly List<SSAEfbGaugeRow> Resources = new List<SSAEfbGaugeRow>();

        // AUTOPILOT (AFDS, ENTRY and MechJeb)
        internal SSAEfbEntry Entry;
        internal string LandingTitle, LandingTrack, LandingHeight, LandingRate;
        internal string AfStatus = "MAN", AfLast = "", AfFix = "", AfReason = "", AfNext = "";
        internal string AfTurn = "", AfBrake = "", AfSpool = "";
        internal string TurnLimit = "", TurnIas = "";
        internal bool SlowForTurn;
        internal string AfRoll = "MANUAL", AfPitch = "MANUAL", AfPower = "MANUAL";
        internal string RollTarget = "", PitchTarget = "", PowerTarget = "", RollNow = "", PitchNow = "", PowerNow = "";
        internal bool RollAuto, PitchAuto, PowerAuto, Cmd, Lnav, Vnav, App, Resume, HasPath, AfAlert, AirAvailable;
        internal float AfAltitude, AfHeight, AfPath, AfDistance, AfTod, AfMcp, AfError, AfExtra, AfPrediction;

        internal bool MjPresent;                 // MechJeb installed and on this vessel
        internal bool MjEngaged;
        internal string MjStatus = "";
        internal bool McpLock;                   // MCP autopilot engaged: MechJeb starts are locked (MCP has priority)
        internal readonly SSAEfbMjTile[] MjTiles = new SSAEfbMjTile[6];
        internal string MjAttitude = "OFF";

        // ORBIT
        internal string Body = "";
        internal readonly List<SSAEfbOrbitLine> Orbit = new List<SSAEfbOrbitLine>();
        internal string TransferTarget;          // null = no target body
        internal float PhaseNow, PhaseNeed;      // degrees
        internal double WindowIn;                // s
        internal float TransferDv;               // m/s
        internal float TargetOrbitRatio = 2.5f;  // target orbit radius / parking orbit radius (diagram)
        internal string TransferNote = "";

        // LOG
        internal readonly List<SSAEfbLogRow> Log = new List<SSAEfbLogRow>();
    }
}
