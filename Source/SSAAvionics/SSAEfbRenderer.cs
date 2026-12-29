using System;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// EFB "tablet OS" renderer. Unity-only
    /// (no KSP types) so the DisplayPreview project can render it offline. Immediate-mode UI: everything touchable is
    /// registered in <see cref="SSAEfbHits"/> right where it is drawn, so drawing and hit-testing can never disagree.
    /// Page 1280 x 800 (EFB 144 x 90 mm = 8.9 px/mm, MS 160 x 100 mm = 8.0 px/mm): buttons >= 90 px, text >= 24 px.
    /// </summary>
    internal sealed partial class SSAEfbRenderer
    {
        internal const int W = 1280, H = 800, Bar = 64;
        internal const int CamPanelX = 1040;                     // CAMERAS single view: control column x (page)
        internal static readonly Rect MirrorRect = new Rect(52, Bar, 1176, 735);   // 16:10 area under the bar

        // palette (day); night / brightness scale it in Col()
        private static readonly Color BgD = SSADisplayStyle.Rgb(12, 15, 20), BarBg = SSADisplayStyle.Rgb(20, 25, 33),
            PanelD = SSADisplayStyle.Rgb(26, 32, 42), Panel2D = SSADisplayStyle.Rgb(36, 44, 58), Panel3D = SSADisplayStyle.Rgb(22, 27, 36),
            LineD = SSADisplayStyle.Rgb(60, 72, 92), TxtD = SSADisplayStyle.Rgb(235, 240, 248), DimD = SSADisplayStyle.Rgb(150, 162, 180),
            CyanD = SSADisplayStyle.Rgb(0, 210, 240), GrnD = SSADisplayStyle.Rgb(60, 220, 120), AmbD = SSADisplayStyle.Rgb(250, 190, 40),
            RedD = SSADisplayStyle.Rgb(240, 70, 60), MagD = SSADisplayStyle.Rgb(240, 110, 200), GreyD = SSADisplayStyle.Rgb(90, 98, 112),
            GrnBg = SSADisplayStyle.Rgb(18, 40, 30), RedBg = SSADisplayStyle.Rgb(70, 20, 20), Track = SSADisplayStyle.Rgb(40, 46, 58),
            Press = SSADisplayStyle.Rgb(52, 64, 84);

        private float _k = 1f;
        private Color Bg, BarC, Panel, Panel2, Panel3, Ln, Txt, Dim, Cyan, Grn, Amb, Red, Mag, Grey, GBg, RBg, Trk, Prs;
        private SSAEfbHits _hits;
        private SSAEfbScreen _s;
        private readonly Vector2[] _pts = new Vector2[24];

        private Color Col(Color c) => new Color(c.r * _k, c.g * _k, c.b * _k, c.a);

        private void Theme(SSAEfbScreen s)
        {
            _k = Mathf.Lerp(0.45f, 1f, (s.Brightness - 1) / 4f) * (s.Night ? 0.55f : 1f);
            Bg = Col(BgD); BarC = Col(BarBg); Panel = Col(PanelD); Panel2 = Col(Panel2D); Panel3 = Col(Panel3D); Ln = Col(LineD);
            Txt = Col(TxtD); Dim = Col(DimD); Cyan = Col(CyanD); Grn = Col(GrnD); Amb = Col(AmbD); Red = Col(RedD); Mag = Col(MagD);
            Grey = Col(GreyD); GBg = Col(GrnBg); RBg = Col(RedBg); Trk = Col(Track); Prs = Col(Press);
            if (s.Night) { Bg = Color.black; BarC = Col(BgD); }
        }

        internal Color Background(SSAEfbScreen s) { Theme(s); return Bg; }

        // ================================================================================================ entry points
        /// <summary>Full page (SSA_Page_EFB): home grid or one of the C#-drawn apps.</summary>
        internal void Draw(SSAGlCanvas c, SSAEfbModel m, SSAEfbScreen s, SSAEfbHits hits, float now, int surface = 0)
        {
            Begin(s, hits, surface);
            if(s.AirportTab!=2 || !m.Powered)ReleaseChart();
            c.Rect(0, 0, W, H, Bg);
            if (!m.Powered) return;
            switch (s.App)
            {
                case SSAEfbApp.Home:
                    if(s.AirportTab==1)Airport(c,m);
                    else if(s.AirportTab==2)ChartPage(c,m);
                    else if (s.PerfTab > 0) Performance(c, m); else Home(c, m);
                    break;
                case SSAEfbApp.Displays: Displays(c, m); break;
                case SSAEfbApp.Cameras: NoCameras(c, m); break;
                case SSAEfbApp.Crew: Crew(c, m); break;
                case SSAEfbApp.Alarms: Alarms(c, m); break;
                case SSAEfbApp.Science: Science(c, m); break;
                case SSAEfbApp.Resources: Resources(c, m); break;
                case SSAEfbApp.Autopilot: Autopilot(c, m); break;
                case SSAEfbApp.Orbit: Orbit(c, m); break;
                case SSAEfbApp.Log: Log(c, m); break;
                case SSAEfbApp.Settings: Settings(c, m); break;
                default: Missing(c, m, s.App); break;
            }
            Toast(c, s, now);
        }

        /// <summary>Status bar drawn over MAS-native pages (mirrored DU pages, cameras, kOS, map): 1280 x 64 surface.</summary>
        internal void DrawBar(SSAGlCanvas c, SSAEfbModel m, SSAEfbScreen s, SSAEfbHits hits, string title, int surface = 1)
        {
            Begin(s, hits, surface);
            c.Rect(0, 0, W, Bar, BarC);
            if (!m.Powered) return;
            switch (s.App)
            {
                case SSAEfbApp.Cameras:
                {
                    float x = 1110;
                    BarButton(c, x, s.CamGrid ? "SINGLE" : "2 × 2", s.CamGrid ? SSAEfbAction.CamSingle : SSAEfbAction.CamGrid, 0, 160);
                    if (s.CamGrid && m.Cameras.Count > 4)
                    {
                        x = 900;
                        BarButton(c, 900, "◄", SSAEfbAction.CamPagePrev, 0, 90);
                        BarButton(c, 1000, "►", SSAEfbAction.CamPageNext, 0, 90);
                    }
                    BarTitle(c, title, x);
                    break;
                }
                case SSAEfbApp.Kos:
                    // kOS Prop Monitor button ids (kOSMonitor defaults): 4 connect keyboard, 7 / 8 previous / next CPU, 9 CPU power
                    BarButton(c, 790, "CPU ◄", SSAEfbAction.KosKey, 7, 150);
                    BarButton(c, 950, "CPU ►", SSAEfbAction.KosKey, 8, 150);
                    BarButton(c, 1110, "KBRD", SSAEfbAction.KosKey, 4, 160);
                    BarTitle(c, title, 790);
                    break;
                case SSAEfbApp.Map:
                    // JSISCANsatRPM button ids set in the prop MODULE: 11 zoom out, 12 zoom in, 13 map mode, 14 colour
                    BarButton(c, 690, "ZOOM −", SSAEfbAction.KosKey, 11, 140);
                    BarButton(c, 840, "ZOOM +", SSAEfbAction.KosKey, 12, 140);
                    BarButton(c, 990, "MODE", SSAEfbAction.KosKey, 13, 130);
                    BarButton(c, 1130, "COLOR", SSAEfbAction.KosKey, 14, 140);
                    BarTitle(c, title, 690);
                    break;
                default:
                    StatusBar(c, m, title, true);
                    break;
            }
        }

        private void BarTitle(SSAGlCanvas c, string title, float right)
        {
            c.Line(0, Bar - 1, W, Bar - 1, Ln, 2);
            Button(c, 10, 8, 170, Bar - 8, "‹ HOME", SSAEfbAction.Home, 0, 26, Cyan);
            c.Text((180 + right) / 2, Bar / 2f, title, 28, Txt, 0, right - 200);
        }

        /// <summary>CAMERAS single view: control column right of the picture (240 x 736 surface at x 1040, y 64).</summary>
        internal void DrawCamPanel(SSAGlCanvas c, SSAEfbModel m, SSAEfbScreen s, SSAEfbHits hits, int surface = 2)
        {
            Begin(s, hits, surface);
            c.Rect(0, 0, W - CamPanelX, H - Bar, Bg);
            if (!m.Powered) return;
            string[] labels = { "◄ PREV", "NEXT ►", "ZOOM +", "ZOOM −" };
            var acts = new[] { SSAEfbAction.CamPrev, SSAEfbAction.CamNext, SSAEfbAction.CamZoomIn, SSAEfbAction.CamZoomOut };
            for (int j = 0; j < 4; j++)
            {
                float y = 20 + j * 136;
                Button(c, 5, y, 220, y + 116, labels[j], acts[j], 0, 30);
            }
            int n = m.Cameras.Count;
            c.Text(115, 600, n > 0 ? $"{Mathf.Clamp(s.CamIndex, 0, n - 1) + 1} / {n}" : "0 / 0", 30, Txt, 0);
        }

        // ================================================================================================ toolkit
        private int _surface;

        private void Begin(SSAEfbScreen s, SSAEfbHits hits, int surface)
        {
            _s = s;
            _hits = hits;
            _surface = surface;
            Theme(s);
        }

        private bool Pressed(int hit) => hit >= 0 && hit == _s.PressedHit && _surface == _s.PressedSurface;

        private void Button(SSAGlCanvas c, float x0, float y0, float x1, float y1, string label, SSAEfbAction a, int arg = 0,
            int size = 28, Color? text = null, Color? outline = null, bool enabled = true, Color? fill = null)
        {
            int hit = enabled ? _hits.Add(x0, y0, x1, y1, a, arg) : -1;
            c.RoundRect(x0, y0, x1, y1, 12, Pressed(hit) ? Prs : fill ?? Panel2);
            c.Box(x0, y0, x1, y1, outline ?? Ln, 12, 2);
            c.Text((x0 + x1) / 2, (y0 + y1) / 2, label, size, enabled ? text ?? Txt : Grey, 0, x1 - x0 - 12);
        }

        private void BarButton(SSAGlCanvas c, float x, string label, SSAEfbAction a, int arg, float w) =>
            Button(c, x, 8, x + w, Bar - 8, label, a, arg, 26, Cyan);

        private void Card(SSAGlCanvas c, float x0, float y0, float x1, float y1, Color? fill = null, Color? outline = null, float w = 2)
        {
            c.RoundRect(x0, y0, x1, y1, 14, fill ?? Panel);
            if (outline.HasValue) c.Box(x0, y0, x1, y1, outline.Value, 14, w);
        }

        private void Gauge(SSAGlCanvas c, float x, float y, float w, float h, float frac, Color col)
        {
            c.Rect(x, y, x + w, y + h, Trk);
            c.Rect(x, y, x + w * Mathf.Clamp01(frac), y + h, col);
        }

        private Color Tone(int tone) => tone == 1 ? Amb : tone == 2 ? Red : tone == 3 ? Grey : tone == 4 ? Cyan : Grn;

        private void StatusBar(SSAGlCanvas c, SSAEfbModel m, string title, bool clock)
        {
            c.Rect(0, 0, W, Bar, BarC);
            c.Line(0, Bar - 1, W, Bar - 1, Ln, 2);
            if (_s.App != SSAEfbApp.Home) Button(c, 10, 8, 170, Bar - 8, "‹ HOME", SSAEfbAction.Home, 0, 26, Cyan);
            c.Text(W / 2f, Bar / 2f, title, 30, Txt, 0, 640);
            if (!clock) return;
            c.Duration(W - 20, 19, m.Met, 22, Dim, 1, "MET ", true);
            c.Text(W - 20, 45, m.UtText, 22, Dim, 1);
        }

        private void Page(SSAGlCanvas c, SSAEfbModel m, string title) => StatusBar(c, m, title, true);

        /// <summary>Scrollable list frame: returns the first row to draw; registers the ▲ / ▼ keys and drag rows.</summary>
        private int List(SSAGlCanvas c, SSAEfbApp app, int count, int visible, float x, float y0, float y1)
        {
            int max = Math.Max(0, count - visible);
            int first = Mathf.Clamp(_s.Scroll[(int)app], 0, max);
            _s.Scroll[(int)app] = first;
            if (max == 0) return first;
            Button(c, x, y0, x + 90, y0 + 100, "", SSAEfbAction.ScrollUp, (int)app, 28, null, null, first > 0);
            Arrow(c, x + 45, y0 + 50, true, first > 0 ? Txt : Grey);
            Button(c, x, y1 - 100, x + 90, y1, "", SSAEfbAction.ScrollDown, (int)app, 28, null, null, first < max);
            Arrow(c, x + 45, y1 - 50, false, first < max ? Txt : Grey);
            float t0 = y0 + 116, t1 = y1 - 116;
            c.Rect(x + 41, t0, x + 49, t1, Trk);
            float a = t0 + (t1 - t0) * first / count, b = t0 + (t1 - t0) * Math.Min(count, first + visible) / count;
            c.Rect(x + 41, a, x + 49, b, Cyan);
            return first;
        }

        private void Arrow(SSAGlCanvas c, float cx, float cy, bool up, Color col)
        {
            float d = up ? -1 : 1;
            c.Triangle(new Vector2(cx - 20, cy - 10 * d), new Vector2(cx + 20, cy - 10 * d), new Vector2(cx, cy + 14 * d), col);
        }

        private void Toast(SSAGlCanvas c, SSAEfbScreen s, float now)
        {
            if (string.IsNullOrEmpty(s.Toast) || now > s.ToastUntil) return;
            float w = Math.Max(420, c.Measure(s.Toast, 28) + 80);
            float x0 = W / 2f - w / 2, y0 = H - 120;
            c.RoundRect(x0, y0, x0 + w, y0 + 80, 16, Panel2);
            c.Box(x0, y0, x0 + w, y0 + 80, Amb, 16, 3);
            c.Text(W / 2f, y0 + 40, s.Toast, 28, Txt, 0);
            _hits.Add(x0, y0, x0 + w, y0 + 80, SSAEfbAction.Dismiss);
        }

        // ================================================================================================ icons
        private void Icon(SSAGlCanvas c, SSAEfbApp app, float cx, float cy, Color col)
        {
            Vector2 C(float x, float y) => new Vector2(cx + x, cy + y);
            switch (app)
            {
                case SSAEfbApp.Displays:
                    c.Box(cx - 26, cy - 18, cx + 26, cy + 16, col, 0, 4);
                    c.Rect(cx - 16, cy - 9, cx + 16, cy + 7, col);
                    break;
                case SSAEfbApp.Cameras:
                    c.Box(cx - 28, cy - 16, cx + 28, cy + 20, col, 5, 4);
                    c.Circle(C(0, 2), 12, col, 4);
                    c.Rect(cx - 12, cy - 24, cx + 4, cy - 16, col);
                    break;
                case SSAEfbApp.Crew:
                    c.Circle(C(0, -16), 12, col, 4);
                    c.Arc(C(0, 21), 26, 180, 360, col, 4, 20);
                    break;
                case SSAEfbApp.Alarms:
                    c.Circle(C(0, 0), 24, col, 4);
                    c.Line(cx, cy, cx, cy - 15, col, 4);
                    c.Line(cx, cy, cx + 12, cy + 6, col, 4);
                    break;
                case SSAEfbApp.Science:
                    _pts[0] = C(-8, -26); _pts[1] = C(8, -26); _pts[2] = C(8, -8); _pts[3] = C(26, 24); _pts[4] = C(-26, 24); _pts[5] = C(-8, -8);
                    c.Polyline(_pts, 6, col, 4, true);
                    _pts[0] = C(-18, 10); _pts[1] = C(18, 10); _pts[2] = C(24, 22); _pts[3] = C(-24, 22);
                    c.Polygon(_pts, 4, col);
                    break;
                case SSAEfbApp.Resources:
                    for (int i = 0; i < 3; i++)
                    {
                        float h = i == 0 ? 30 : i == 1 ? 44 : 20;
                        c.Rect(cx - 26 + i * 19, cy + 22 - h, cx - 12 + i * 19, cy + 22, col);
                    }
                    break;
                case SSAEfbApp.Autopilot:
                    c.Text(cx, cy, "MJ", 34, col, 0);
                    break;
                case SSAEfbApp.Orbit:
                    Ellipse(c, C(0, 0), 30, 16, col, 4);
                    c.Sector(C(0, 0), 9, 0, 360, col, 16);
                    c.Sector(C(24, -14), 6, 0, 360, col, 12);
                    break;
                case SSAEfbApp.Log:
                    for (int i = 0; i < 4; i++) c.Line(cx - 22, cy - 18 + i * 12, cx + 22 - (i == 3 ? 12 : 0), cy - 18 + i * 12, col, 4);
                    break;
                case SSAEfbApp.Kos:
                    c.Text(cx, cy, ">_", 34, col, 0);
                    break;
                case SSAEfbApp.Map:
                    c.Circle(C(0, 0), 22, col, 4);
                    c.Line(cx - 32, cy, cx - 12, cy, col, 4); c.Line(cx + 12, cy, cx + 32, cy, col, 4);
                    c.Line(cx, cy - 32, cx, cy - 12, col, 4); c.Line(cx, cy + 12, cx, cy + 32, col, 4);
                    break;
                case SSAEfbApp.Settings:
                    for (int i = 0; i < 16; i++) _pts[i] = SSAGlCanvas.Polar(C(0, 0), i % 2 == 0 ? 28 : 20, i * 22.5f);
                    c.Polyline(_pts, 16, col, 4, true);
                    c.Circle(C(0, 0), 8, col, 4);
                    break;
            }
        }

        private void Ellipse(SSAGlCanvas c, Vector2 center, float rx, float ry, Color col, float width)
        {
            for (int i = 0; i < 24; i++)
            {
                float a = i * 15 * Mathf.Deg2Rad;
                _pts[i] = center + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
            }
            c.Polyline(_pts, 24, col, width, true);
        }

        private static Color AppColor(SSAEfbApp app, SSAEfbRenderer r)
        {
            switch (app)
            {
                case SSAEfbApp.Crew: case SSAEfbApp.Resources: case SSAEfbApp.Kos: case SSAEfbApp.Map: return r.Grn;
                case SSAEfbApp.Alarms: return r.Amb;
                case SSAEfbApp.Science: return r.Mag;
                case SSAEfbApp.Log: case SSAEfbApp.Settings: return r.Dim;
                default: return r.Cyan;
            }
        }

        // ================================================================================================ HOME
        private void Home(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, m.StationName);
            BarButton(c,10,"PERF",SSAEfbAction.PerfTab,1,122);
            BarButton(c,143,"AMM",SSAEfbAction.Amm,0,116);
            BarButton(c,270,"CHARTS",SSAEfbAction.Chart,0,151);
            for (int i = 0; i < 12; i++)
            {
                var app = (SSAEfbApp)i;
                float x = 40 + (i % 4) * 305, y = Bar + 28 + (i / 4) * 232, w = 280, h = 190;
                bool ok = m.AppAvailable[i];
                int hit = _hits.Add(x, y, x + w, y + h, SSAEfbAction.OpenApp, i);
                c.RoundRect(x, y, x + w, y + h, 18, Pressed(hit) ? Prs : ok ? Panel : Panel3);
                c.Box(x, y, x + w, y + h, Ln, 18, 2);
                Color col = ok ? AppColor(app, this) : Grey;
                Vector2 ic = new Vector2(x + w / 2, y + 68);
                c.Circle(ic, 46, col, 5);
                Icon(c, app, ic.x, ic.y, col);
                c.Text(x + w / 2, y + 148, SSAEfbModel.AppNames[i], 28, ok ? Txt : Grey, 0);
                string note = ok ? m.AppNote[i] : "未安装";
                if (!string.IsNullOrEmpty(note)) c.Text(x + w / 2, y + 176, note, 20, ok ? Dim : Amb, 0, w - 20);
            }
        }

        // ================================================================================================ DISPLAYS
        private void Displays(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "DISPLAYS");
            for (int i = 0; i < SSAEfbModel.MirrorNames.Length; i++)
            {
                Rect r = MirrorTile(i);
                float x = r.x, y = r.y;
                int hit = _hits.Add(x, y, r.xMax, r.yMax, SSAEfbAction.Mirror, i);
                c.RoundRect(x, y, r.xMax, r.yMax, 16, Pressed(hit) ? Prs : Panel);
                c.Box(x, y, r.xMax, r.yMax, Ln, 16, 2);
                c.Rect(x + 14, y + 14, r.xMax - 14, y + 234, Bg);
                PageGlyph(c, i, r.center.x, y + 124);
                c.Text(r.center.x, y + 278, SSAEfbModel.MirrorNames[i], 34, Txt, 0);
            }
        }

        internal static Rect MirrorTile(int i)
        {
            int cols = i < 3 ? 3 : 4;
            float pitch = (W - 60f) / cols;
            return new Rect(40 + (i < 3 ? i : i - 3) * pitch, Bar + (i < 3 ? 30 : 380), pitch - 20, 320);
        }

        /// <summary>Schematic thumbnail of each mirrored page (the live page itself is a separate render).</summary>
        private void PageGlyph(SSAGlCanvas c, int i, float cx, float cy)
        {
            switch (i)
            {
                case 0:   // PFD: attitude square + tapes
                    c.Rect(cx - 60, cy - 70, cx + 60, cy, Col(SSADisplayStyle.Rgb(30, 110, 200)));
                    c.Rect(cx - 60, cy, cx + 60, cy + 70, Col(SSADisplayStyle.Rgb(120, 80, 40)));
                    c.Line(cx - 30, cy, cx + 30, cy, Amb, 6);
                    c.Box(cx - 140, cy - 80, cx - 90, cy + 80, Dim, 0, 3);
                    c.Box(cx + 90, cy - 80, cx + 140, cy + 80, Dim, 0, 3);
                    break;
                case 1:   // ND: compass arc + track line
                    c.Arc(new Vector2(cx, cy + 80), 130, 210, 330, Txt, 3, 24);
                    c.Line(cx, cy + 80, cx, cy - 50, Mag, 4);
                    c.Triangle(new Vector2(cx - 14, cy + 90), new Vector2(cx + 14, cy + 90), new Vector2(cx, cy + 60), Txt);
                    break;
                case 2:   // EICAS: two dials + CAS lines
                    c.Arc(new Vector2(cx - 90, cy - 20), 46, 150, 390, Txt, 4, 24);
                    c.Arc(new Vector2(cx + 10, cy - 20), 46, 150, 390, Txt, 4, 24);
                    for (int k = 0; k < 4; k++) c.Line(cx + 80, cy - 60 + k * 26, cx + 150, cy - 60 + k * 26, k == 0 ? Amb : Grn, 6);
                    break;
                case 3:   // ORB
                    Ellipse(c, new Vector2(cx, cy), 110, 60, Cyan, 3);
                    c.Sector(new Vector2(cx, cy), 22, 0, 360, Col(SSADisplayStyle.Rgb(40, 90, 160)), 16);
                    break;
                case 4:   // DOCK
                    c.Line(cx - 90, cy, cx + 90, cy, Grn, 3);
                    c.Line(cx, cy - 90, cx, cy + 90, Grn, 3);
                    c.Circle(new Vector2(cx + 24, cy - 18), 26, Amb, 4);
                    break;
                case 6:   // LIFE: consumables
                    for (int k = 0; k < 3; k++)
                    {
                        float x = cx - 68 + k * 68;
                        c.Box(x - 23, cy - 62, x + 23, cy + 72, Dim, 7, 3);
                        c.RoundRect(x - 16, cy - 34 + k * 28, x + 16, cy + 65, 3, k == 2 ? Amb : Cyan);
                        c.Rect(x - 10, cy - 73, x + 10, cy - 65, Dim);
                    }
                    break;
                case 5:  // SYS
                    for (int k = 0; k < 5; k++)
                    {
                        c.Line(cx - 120, cy - 70 + k * 34, cx + 30, cy - 70 + k * 34, Txt, 5);
                        c.Line(cx + 60, cy - 70 + k * 34, cx + 120, cy - 70 + k * 34, k == 2 ? Amb : Grn, 5);
                    }
                    break;
            }
        }

        // ================================================================================================ CAMERAS (no camera)
        private void NoCameras(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "CAMERAS");
            Card(c, 240, 220, W - 240, 620, Panel, Ln);
            Icon(c, SSAEfbApp.Cameras, W / 2f, 330, Grey);
            c.Text(W / 2f, 440, "未检测到摄像头", 40, Amb, 0);
            c.Text(W / 2f, 510, "No camera on this vessel (Hullcam VDS / MAS camera parts)", 26, Dim, 0);
        }

        // ================================================================================================ CREW
        private void Crew(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "CREW & LIFE SUPPORT");
            Card(c, 30, Bar + 24, 620, H - 30);
            c.Text(54, Bar + 56, $"CREW  {m.Crew.Count} / {m.CrewCapacity}", 26, Dim, -1);
            int first = List(c, SSAEfbApp.Crew, m.Crew.Count, 4, 515, Bar + 90, H - 50);
            for (int i = first; i < Math.Min(m.Crew.Count, first + 4); i++)
            {
                var r = m.Crew[i];
                float y = Bar + 100 + (i - first) * 150;
                c.Sector(new Vector2(94, y + 40), 40, 0, 360, Panel2, 24);
                c.Circle(new Vector2(94, y + 40), 40, Ln, 2);
                c.Text(94, y + 40, string.IsNullOrEmpty(r.Name) ? "?" : r.Name.Substring(0, 1), 36, Cyan, 0);
                c.Text(156, y + 22, r.Name, 30, Txt, -1, 350);
                c.Text(156, y + 62, $"{r.Trait}  Lv {r.Level}", 24, Dim, -1, 350);
                c.Text(156, y + 96, r.Seat, 24, Dim, -1, 350);
            }
            Card(c, 650, Bar + 24, W - 30, H - 30);
            if (!m.LifeSupportInstalled)
            {
                c.Text(674, Bar + 56, "LIFE SUPPORT", 26, Dim, -1);
                c.Text(965, 420, "未安装 TAC-LS", 36, Amb, 0);
                c.Text(965, 476, "TAC Life Support not installed", 24, Dim, 0);
                return;
            }
            c.Text(674, Bar + 56, "LIFE SUPPORT  (TAC-LS)", 26, Dim, -1);
            for (int i = 0; i < Math.Min(m.LifeSupport.Count, 5); i++)
            {
                var g = m.LifeSupport[i];
                float y = Bar + 110 + i * 112;
                c.Text(674, y + 14, g.Name, 28, Txt, -1);
                c.Text(W - 54, y + 14, g.Right, 28, Tone(g.Tone), 1);
                Gauge(c, 674, y + 44, W - 54 - 674, 22, g.Fraction, Tone(g.Tone));
                if (!string.IsNullOrEmpty(g.Detail)) c.Text(W - 54, y + 84, g.Detail, 22, Dim, 1);
            }
        }

        // ================================================================================================ ALARMS
        private static readonly string[] AlarmAdd = { "AT APOAPSIS", "AT PERIAPSIS", "AT NODE  −60 s", "SOI CHANGE", "+10 MIN" };

        private void Alarms(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "ALARMS  (KSP alarm clock)");
            if (m.Alarms.Count == 0)
            {
                Card(c, 30, Bar + 24, 840, Bar + 124);
                c.Text(450, Bar + 74, "No alarm set", 30, Grey, 0);
            }
            int first = List(c, SSAEfbApp.Alarms, m.Alarms.Count, 5, 750, Bar + 24, H - 30);
            float right = m.Alarms.Count > 5 ? 735 : 840;
            for (int i = first; i < Math.Min(m.Alarms.Count, first + 5); i++)
            {
                var a = m.Alarms[i];
                float y = Bar + 24 + (i - first) * 140;
                Card(c, 30, y, right, y + 124);
                c.Text(56, y + 34, a.Title, 30, Txt, -1, right - 300);
                if (!string.IsNullOrEmpty(a.Note)) c.Text(56, y + 84, a.Note, 22, Dim, -1, right - 300);
                Color tc = a.TimeTo < 60 ? Amb : a.TimeTo < 600 ? Cyan : Txt;
                c.Text(right - 130, y + 62, TimeTo(a.TimeTo), 30, tc, 1);
                Button(c, right - 110, y + 22, right - 16, y + 102, "X", SSAEfbAction.AlarmDelete, i, 30, Red);
            }
            c.Text(870, Bar + 40, "ADD ALARM", 26, Dim, -1);
            for (int j = 0; j < 5; j++)
            {
                float y = Bar + 76 + j * 128;
                Button(c, 870, y, W - 30, y + 108, AlarmAdd[j], SSAEfbAction.AlarmAdd, j, 28, null, null, m.AlarmAddable[j]);
            }
        }

        internal static string TimeTo(double s)
        {
            if (double.IsNaN(s) || double.IsInfinity(s)) return "---";
            string sign = s < 0 ? "T+ " : "T− ";
            s = Math.Abs(s);
            double day = 21600;   // Kerbin day (6 h)
            if (s >= day) return sign + $"{Math.Floor(s / day):0} d {Math.Floor(s % day / 3600):0} h";
            if (s >= 3600) return sign + $"{Math.Floor(s / 3600):0}:{Math.Floor(s % 3600 / 60):00}:{Math.Floor(s % 60):00}";
            return sign + $"{Math.Floor(s / 60):0}:{Math.Floor(s % 60):00}";
        }

        internal static string Span(double s)
        {
            if (double.IsNaN(s) || double.IsInfinity(s) || s < 0) return "—";
            double day = 21600;
            if (s >= 400 * day) return "> 1 y";
            if (s >= day) return $"{Math.Floor(s / day):0} d {Math.Floor(s % day / 3600):0} h";
            if (s >= 3600) return $"{Math.Floor(s / 3600):0} h {Math.Floor(s % 3600 / 60):0} m";
            return $"{Math.Floor(s / 60):0} m {Math.Floor(s % 60):00} s";
        }

        // ================================================================================================ SCIENCE
        private void Science(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "SCIENCE · " + m.Situation);
            if (m.SciResult != null) { SciResult(c, m.SciResult); return; }
            float[] xs = { 56, 560, 840, 960 };
            c.Text(xs[0], Bar + 30, "EXPERIMENT", 22, Dim, -1);
            c.Text(xs[1], Bar + 30, "STATUS", 22, Dim, -1);
            c.Text(xs[2], Bar + 30, "HERE", 22, Dim, -1);
            if (m.Science.Count == 0) { c.Text(W / 2f, 400, "No experiment on this vessel", 30, Grey, 0); return; }
            int first = List(c, SSAEfbApp.Science, m.Science.Count, 6, 1170, Bar + 60, H - 20);
            for (int i = first; i < Math.Min(m.Science.Count, first + 6); i++)
            {
                var r = m.Science[i];
                float y = Bar + 60 + (i - first) * 104;
                c.RoundRect(30, y, 1150, y + 90, 10, (i & 1) == 0 ? Panel : Panel3);
                c.Text(xs[0], y + 30, r.Title, 30, Txt, -1, 480);
                c.Text(xs[0], y + 66, r.Part, 20, Dim, -1, 480);
                string st; Color sc; string act; SSAEfbAction a;
                switch (r.Status)
                {
                    case SSAEfbSciStatus.HasData: st = $"DATA {r.DataValue:0.0}"; sc = Cyan; act = "RESULT"; a = SSAEfbAction.SciOpen; break;
                    case SSAEfbSciStatus.NeedsReset: st = "NEEDS RESET"; sc = Amb; act = "RESET"; a = SSAEfbAction.SciReset; break;
                    case SSAEfbSciStatus.Inoperable: st = "INOPERABLE"; sc = Red; act = "—"; a = SSAEfbAction.None; break;
                    case SSAEfbSciStatus.Unavailable: st = "NOT HERE"; sc = Grey; act = "RUN"; a = SSAEfbAction.None; break;
                    default: st = "READY"; sc = r.ValueHere > 0.05f ? Grn : Grey; act = "RUN"; a = SSAEfbAction.SciRun; break;
                }
                c.Text(xs[1], y + 45, st, 26, sc, -1, 270);
                bool fresh = r.Status == SSAEfbSciStatus.Ready || r.Status == SSAEfbSciStatus.Unavailable;
                c.Text(xs[2], y + 45, fresh ? $"{r.ValueHere:0.0}" : "—", 28, fresh && r.ValueHere > 0.05f ? Txt : Grey, -1);
                Button(c, xs[3], y + 10, 1130, y + 80, act, a, i, 26, null, a == SSAEfbAction.SciRun ? Ln : sc, a != SSAEfbAction.None);
            }
        }

        private void SciResult(SSAGlCanvas c, SSAEfbSciResult r)
        {
            Card(c, 30, Bar + 24, W - 30, H - 30, Panel, Ln);
            c.Text(60, Bar + 64, r.Experiment, 30, Mag, -1, 900);
            c.Text(60, Bar + 110, r.Title, 26, Txt, -1, 1150);
            WrapText(c, r.Text, 60, Bar + 170, W - 120, 26, Dim, 7);
            c.Text(60, H - 190, $"DATA {r.DataMits:0.#} Mits     RECOVER {r.Recover:0.0}     TRANSMIT {r.Transmit:0.0}", 26, Txt, -1);
            float y = H - 140;
            Button(c, 60, y, 330, y + 90, "KEEP", SSAEfbAction.SciKeep, 0, 28, Grn, null, r.CanKeep);
            Button(c, 350, y, 620, y + 90, "TRANSMIT", SSAEfbAction.SciTransmit, 0, 28, Cyan, null, r.CanTransmit);
            Button(c, 640, y, 910, y + 90, "DISCARD", SSAEfbAction.SciDiscard, 0, 28, Red);
            Button(c, 930, y, W - 60, y + 90, "CLOSE", SSAEfbAction.SciClose, 0, 28);
        }

        private void WrapText(SSAGlCanvas c, string text, float x, float y, float width, int size, Color col, int maxLines)
        {
            if (string.IsNullOrEmpty(text)) return;
            int line = 0, start = 0;
            while (start < text.Length && line < maxLines)
            {
                int end = start, lastSpace = -1;
                while (end < text.Length && c.Measure(text.Substring(start, end - start + 1), size) <= width)
                {
                    if (text[end] == ' ') lastSpace = end;
                    end++;
                }
                if (end < text.Length && lastSpace > start) end = lastSpace + 1;
                if (end == start) end = start + 1;
                c.Text(x, y + line * (size + 12), text.Substring(start, end - start).Trim(), size, col, -1);
                start = end;
                line++;
            }
        }

        // ================================================================================================ RESOURCES
        private void Resources(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "RESOURCES");
            if (m.Resources.Count == 0) { c.Text(W / 2f, 400, "No resource on board", 30, Grey, 0); return; }
            int first = List(c, SSAEfbApp.Resources, m.Resources.Count, 6, 1170, Bar + 24, H - 30);
            float right = m.Resources.Count > 6 ? 1150 : W - 30;
            for (int i = first; i < Math.Min(m.Resources.Count, first + 6); i++)
            {
                var g = m.Resources[i];
                float y = Bar + 24 + (i - first) * 116;
                Card(c, 30, y, right, y + 102);
                Color tc = g.Tone == 3 ? Grey : Txt;
                c.Text(56, y + 30, g.Name, 30, tc, -1, 520);
                c.Text(right - 26, y + 30, g.Right, 28, tc, 1);
                Gauge(c, 56, y + 66, 760, 18, g.Fraction, Tone(g.Tone));
                c.Text(right - 26, y + 74, g.Detail, 24, g.Tone == 3 ? Grey : Tone(g.Tone), 1, right - 860);
            }
        }

        // ================================================================================================ AUTOPILOT
        private static readonly string[] MjAttitudes = { "OFF", "KILL ROT", "PROGRADE", "RETROGRADE", "NORMAL", "ANTI-NORMAL", "RADIAL +", "RADIAL −", "TARGET +", "TARGET −", "NODE" };
        internal static int MjAttitudeCount => MjAttitudes.Length;
        internal static string MjAttitudeName(int i) => MjAttitudes[Mathf.Clamp(i, 0, MjAttitudes.Length - 1)];

        private void Afds(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "AUTOPILOT  /  AFDS");
            BarButton(c, 190, "ENTRY  ›", SSAEfbAction.AfdsTab, 2, 156);
            c.Text(32, 112, m.AfStatus, 38, (m.Cmd && m.AfStatus != "CMD ARM") || m.Entry.Active ? Grn : Txt, -1, 200);
            c.Text(242, 113, m.AfLast, 24, m.Entry.Conflict ? Amb : m.Entry.Unexpected ? Red : Dim, -1, 545);
            Button(c, 806, 78, 990, 146, "FDR MARK", SSAEfbAction.LogMark, 0, 25, Amb);
            Button(c, 1010, 78, 1250, 146, "MechJeb  ›", SSAEfbAction.AfdsTab, 1, 27, Cyan, null, m.MjPresent);
            void Channel(float x, string title, bool auto, string mode, string target, string value, string detail)
            {
                Card(c, x, 165, x+392, 354, Panel, auto ? Grn : Ln);
                c.Text(x+20, 198, title, 22, Dim, -1);
                c.Text(x+372, 198, detail, detail.Length > 20 ? 18 : 20, Cyan, 1, 235);
                c.Text(x+20, 240, mode, 37, auto ? Grn : Txt, -1, 350);
                c.Text(x+20, 288, target, 24, Cyan, -1, 350);
                c.Text(x+20, 326, value, value.Length > 24 ? 20 : 23, Txt, -1, 354);
            }
            Channel(30, "LATERAL", m.RollAuto, m.AfRoll, m.RollTarget, m.RollNow, m.AfTurn);
            Channel(444, "VERTICAL", m.PitchAuto, m.AfPitch, m.PitchTarget, m.PitchNow, m.AfBrake);
            Channel(858, "THRUST", m.PowerAuto, m.AfPower, m.PowerTarget, m.PowerNow, m.AfSpool);

            Card(c, 30, 378, 820, 665, Panel3, Ln);
            bool external = m.Entry.Active || m.Entry.Owner == "SAS" || m.Entry.Owner == "MJ";
            c.Text(54, 413, m.Entry.Conflict ? "FLT CONTROL" : external ? "ATTITUDE" :
                m.LandingTitle ?? "VERTICAL PROFILE", 24, Dim, -1);
            if (m.Entry.Conflict)
            {
                c.Text(54, 490, "CTL CONFLICT", 36, Amb);
                c.Text(54, 551, m.Entry.ConflictDetail, 28, Txt, -1, 734);
                c.Text(54, 611, "CONTROL NOW   " + m.AfStatus, 26, Cyan);
            }
            else if (external)
            {
                var e = m.Entry;
                c.Text(54, 485, e.Active ? "ENTRY ATTITUDE" : e.Attitude, 36, Grn, -1, 721);
                c.Number(54, 550, e.Alpha, 27, Txt, -1, 1, prefix: "AOA  ", suffix: "°");
                c.Number(320, 550, e.Beta, 27, Txt, -1, 1, prefix: "SLIP  ", suffix: "°", sign: true);
                c.Text(54, 612, e.Master ? "RCS ON" : "RCS OFF", 24, Dim);
                c.Text(320, 612, e.WheelFault ? "RW FAULT" : e.WheelHigh ? "RW HIGH" : "RW DEMAND",
                    24, e.WheelFault ? Amb : Dim);
                c.Number(795, 612, e.WheelDemand * 100, 26, Txt, suffix: "%");
            }
            else if (m.LandingTitle != null)
            {
                c.Text(54,487,m.LandingTrack,30,Txt,-1,735);
                c.Text(54,549,m.LandingHeight,27,Cyan,-1,735);
                c.Text(54,611,m.LandingRate,25,Dim,-1,735);
            }
            else if (m.HasPath)
            {
                c.Text(795,413, m.AfFix + $"   {m.AfDistance:0.0} km", 25, Mag, 1, 440);
                float hi = Mathf.Max(Mathf.Max(m.AfAltitude, m.AfPath), m.AfHeight);
                float lo = Mathf.Min(Mathf.Min(m.AfAltitude, m.AfPath), m.AfHeight);
                float pad = Mathf.Max(100, (hi-lo)*.15f);
                float Y(float h) => Mathf.Lerp(577, 452, (h-lo+pad)/(hi-lo+2*pad));
                float end = Y(m.AfHeight), start = Y(m.AfPath);
                float td = 78 + 685 * Mathf.Clamp01(m.AfTod / Mathf.Max(.01f, m.AfDistance));
                if (m.AfHeight > m.AfAltitude && m.AfPath >= m.AfHeight) { start = Y(m.AfAltitude); td = 78; }
                for (int k=0; k<4; k++) c.Line(72, 455+40*k, 770, 455+40*k, Ln);
                if (m.AfMcp >= lo-pad && m.AfMcp <= hi+pad)
                    for(int x=78;x<760;x+=26) c.Line(x,Y(m.AfMcp),x+14,Y(m.AfMcp),Cyan,2);
                if(td > 79) c.Line(78,start,td,start,Mag,4);
                if(td < 762) c.Line(td,start,763,end,Mag,4);
                c.Box(756,end-7,770,end+7,Mag,2,3);
                float y = Y(m.AfAltitude);
                c.Line(59,y,97,y,Txt,5);
                c.Line(59,y,51,y-11,Txt,4);
                c.Line(72,y,59,y+12,Txt,4);
                c.Text(54, 620, $"NOW  {m.AfAltitude:0} m", 24, Txt,-1,235);
                string descent = float.IsInfinity(m.AfTod) ? "T/D  —" : m.AfTod <= 0 ? "T/D  PASSED" : $"T/D  {m.AfTod:0.0} km";
                c.Text(428,620,descent,24,Cyan,0,252);
                c.Text(795,620,$"FIX  {m.AfHeight:0} m",24,Mag,1,228);
            }
            else
            {
                c.Text(54, 493, m.Vnav ? m.AfReason : "VNAV OFF", 34, m.Vnav ? Amb : Txt, -1, 720);
                c.Text(54, 552, $"ALT  {m.AfAltitude:0} m     /     MCP  {m.AfMcp:0} m", 27, Cyan,-1);
                c.Text(54, 608, m.App ? "APP SELECTED" : "ACT ROUTE   /   " + (m.Lnav ? "LNAV SELECTED" : "LNAV OFF"), 24, Dim,-1,710);
            }
            Card(c,842,378,1250,665,Panel,m.AfAlert ? Amb : Ln);
            c.Text(865,413,"STATUS / NEXT ACTION",23,Dim,-1,362);
            c.Text(865,466,m.AfReason,30,m.AfAlert ? Amb : Grn,-1,362);
            c.Text(865,510,m.AfNext,24,Txt,-1,362);
            c.Line(865,543,1224,543,Ln,2);
            if (!string.IsNullOrEmpty(m.TurnLimit))
            {
                c.Text(865,573,m.TurnLimit,24,m.SlowForTurn ? Amb : Cyan,-1,355);
                c.Text(865,611,m.TurnIas,23,Txt,-1,355);
                if (m.HasPath)
                    c.Text(865,643,m.AfExtra > .2f ? $"ADD   {m.AfExtra:0.0} km" :
                        $"PATH   {m.AfError:+0;-0;0} m",20,m.AfExtra > .2f ? Amb : Dim,-1,355);
            }
            else if(m.HasPath)
            {
                c.Text(865,578,$"PATH   {m.AfError:+0;-0;0} m",25,Txt,-1,355);
                string estimate = m.AfExtra > .2f ? $"ADD   {m.AfExtra:0.0} km" : $"EST FIX   {m.AfPrediction:0} m";
                c.Text(865,624,estimate,25,m.AfExtra > .2f ? Amb : Dim,-1,355);
            }
            else c.Text(865,597,m.AirAvailable ? "ATMOSPHERIC" : m.AfStatus,24,Dim,-1,352);

            void Key(int k, string label, SSAEfbAction action, bool on, bool enabled)
            {
                float x = 30 + k*206;
                bool prompt = enabled && action == SSAEfbAction.AfdsResume;
                Button(c,x,692,x+190,777,label,action,0,27,prompt ? Amb : on ? Grn : Txt,prompt ? Amb : on ? Grn : Ln,enabled,on ? GBg : Panel2);
            }
            Key(0,"LNAV",SSAEfbAction.AfdsLnav,m.Lnav,m.AirAvailable);
            Key(1,"VNAV",SSAEfbAction.AfdsVnav,m.Vnav,m.AirAvailable);
            Key(2,"RESUME",SSAEfbAction.AfdsResume,false,m.Resume && m.AirAvailable);
            Key(3,"APP",SSAEfbAction.AfdsApp,m.App,m.AirAvailable);
            Key(4,"CMD",SSAEfbAction.AfdsCmd,m.Cmd,m.AirAvailable);
            Button(c,1060,692,1250,777,"AP DISC",SSAEfbAction.AfdsDisconnect,0,27,Txt,Red,m.McpLock || m.Cmd || m.Entry.Active,RBg);
        }

        private void Entry(SSAGlCanvas c, SSAEfbModel m)
        {
            var e = m.Entry;
            Page(c, m, "AUTOPILOT  /  ENTRY");
            BarButton(c, 848, "DEORBIT", SSAEfbAction.ReturnPage, 1, 150);
            BarButton(c, 190, "‹ AFDS", SSAEfbAction.AfdsTab, 0, 156);
            string state = e.Conflict ? "CTL CONFLICT" : e.Unexpected ? "AP DISC" : e.Limited ? "CTL LIMIT" :
                e.Inhibited ? "RCS INHIB" : e.Active ? "ENGAGED" : "STANDBY";
            string note = e.Conflict ? e.ConflictDetail : e.Unexpected ? e.Notice :
                e.Limited ? "CHECK ATTITUDE / CONTROL MARGIN" : e.Inhibited ? "CHECK MASTER / AXES / PROPELLANT" :
                !string.IsNullOrEmpty(e.Notice) ? e.Notice : e.Active ? "ATTITUDE HOLD" : "CONTROL   " + e.Owner;
            Color status = e.Conflict ? Amb : e.Unexpected ? Red :
                e.Limited || e.Inhibited ? Amb : e.Active ? Grn : Txt;
            c.Text(30, 113, state, 29, status, -1, 232);
            bool stow = m.StowNote!=null && !e.Conflict && !e.Unexpected && !e.Limited && !e.Inhibited;
            c.Text(277, 113, stow?m.StowNote:note, 23, stow?Amb:Dim, -1, 526);
            Button(c, 825, 79, 1021, 149, "ENG", SSAEfbAction.EntryKey, 1, 28, Grn, e.Active ? Grn : Ln,
                !e.Active, e.Active ? GBg : Panel2);
            Button(c, 1040, 79, 1250, 149, "DISC", SSAEfbAction.EntryKey, 2, 28, Txt, Red, e.Active, RBg);

            void Selector(float x, bool bank)
            {
                double target = bank ? e.TargetBank : e.TargetAoa;
                double actual = bank ? e.Bank : e.Alpha;
                Card(c, x, 166, x + 600, 368, Panel, Ln);
                c.Text(x + 20, 196, bank ? "BANK SEL" : "AOA SEL", 23, Dim);
                c.Number(x + 20, 239, Math.Abs(target), 42, Cyan, -1, bank ? 0 : 1,
                    prefix: bank && target != 0 ? target < 0 ? "L " : "R " : target < 0 ? "-" : "", suffix: "°");
                c.Number(x + 579, 202, actual, 27, Txt, 1, 1, prefix: "ACT  ", suffix: "°", sign: bank);
                if (bank && e.RollMode != 2)
                    c.Text(x + 579, 244, e.RollMode == 0 ? "MANUAL ROLL" : "LEVEL   0°", 22, Dim, 1);
                else c.Number(x + 579, 244, target - actual, 24, e.Limited ? Amb : Dim, 1, 1,
                    prefix: "ERROR  ", suffix: "°", sign: true);
                void Key(int i, string label, int arg) =>
                    Button(c, x + 16 + i*116, 277, x + 120 + i*116, 351, label, SSAEfbAction.EntryKey,
                        arg, 25, i == 2 ? Cyan : Txt);
                Key(0, bank ? "L 5" : "−5", bank ? 16 : 14);
                Key(1, bank ? "L 1" : "−0.5", bank ? 6 : 3);
                Key(2, bank ? "ZERO" : "SYNC", bank ? 8 : 5);
                Key(3, bank ? "R 1" : "+0.5", bank ? 7 : 4);
                Key(4, bank ? "R 5" : "+5", bank ? 17 : 15);
            }
            Selector(30, false);
            Selector(650, true);
            void Modes(float x, bool roll)
            {
                int selected = roll ? e.RollMode : e.RcsMode;
                c.Text(x + 4, 423, roll ? "ROLL" : "RCS ASSIST", 23, Dim);
                for (int i = 0; i < 3; i++)
                {
                    bool on = i == selected;
                    float left = x + 168 + i * 148;
                    string label = roll ? i == 0 ? "MAN" : i == 1 ? "LVL" : "BANK" :
                        i == 0 ? "OFF" : i == 1 ? "AUTO" : "ON";
                    Button(c, left, 386, left + 136, 460, label, roll ? SSAEfbAction.EntryRoll : SSAEfbAction.EntryRcs,
                        i, 25, on ? Cyan : Txt, on ? Cyan : Ln);
                }
            }
            Modes(30, false);
            Modes(650, true);

            // "Free" is unused command travel. RCS gain is permission per axis,
            // distinct from delivered thrust reported by the actual jet annunciator.
            Card(c, 30, 483, 791, 777, Panel3, Ln);
            c.Text(52, 516, "AXIS", 21, Dim);
            c.Text(318, 516, "COMMAND", 21, Dim, 0);
            c.Text(585, 516, "FREE", 21, Dim, 1);
            c.Text(765, 516, "RCS GAIN", 21, Dim, 1);
            void Axis(float y, string label, double cmd, double gain)
            {
                c.Text(52, y, label, 24, Txt);
                if (!e.Active)
                {
                    c.Text(318, y, "—", 23, Grey, 0);
                    c.Text(585, y, "—", 23, Grey, 1);
                    c.Text(765, y, "—", 23, Grey, 1);
                    return;
                }
                float k = Mathf.Clamp((float)cmd, -1f, 1f);
                Color ink = e.Limited && Mathf.Abs(k) > .9f ? Amb : Grn;
                c.Rect(168, y - 6, 374, y + 6, Trk);
                c.Rect(271 + Mathf.Min(0, k) * 103, y - 6, 271 + Mathf.Max(0, k) * 103, y + 6, ink);
                c.Line(271, y - 12, 271, y + 12, Dim, 2);
                c.Number(478, y, k * 100, 24, ink, sign: true, suffix: "%");
                c.Number(585, y, (1 - Mathf.Abs(k)) * 100, 24, Txt, suffix: "%");
                c.Number(765, y, gain * 100, 24, gain > 0 ? Cyan : Grey, suffix: "%");
            }
            Axis(571, "PITCH", e.Pitch, e.JetPitch);
            Axis(622, "ROLL", e.Roll, e.JetRoll);
            Axis(673, "YAW", e.Yaw, e.JetYaw);
            c.Line(52, 706, 765, 706, Ln, 2);
            c.Number(52, 742, e.Beta, 23, Txt, -1, 1, prefix: "SLIP  ", suffix: "°", sign: true);
            c.Number(765, 742, e.DynamicPressure, 23, Txt, 1, 2, prefix: "Q  ", suffix: " kPa");

            Card(c, 810, 483, 1250, 777, Panel, e.Inhibited || e.WheelFault ? Amb : Ln);
            c.Text(832, 516, e.Master ? "RCS ON" : "RCS OFF", 24, Txt);
            c.Text(1226, 516, e.Inhibited ? "INHIB" : e.Jets ? "JET ACT" : e.Active ? "IDLE" : "—",
                24, e.Inhibited ? Amb : e.Jets ? Grn : Dim, 1);
            c.Text(832, 574, "MONO", 23, Dim);
            if (e.Mono >= 0) c.Number(1226, 574, e.Mono * 100, 26, Txt, decimals: 1, suffix: "%");
            else c.Text(1226, 574, "—", 25, Grey, 1);
            Gauge(c, 832, 601, 394, 12, (float)e.Mono, Cyan);
            c.Text(832, 662, e.WheelFault ? "RW FAULT" : e.WheelHigh ? "RW HIGH" : "RW DEMAND", 23, e.WheelFault ? Amb : Dim);
            c.Number(1226, 662, e.WheelDemand * 100, 26, Txt, suffix: "%");
            Gauge(c, 832, 689, 394, 12, (float)e.WheelDemand, e.WheelFault ? Amb : Grn);
            c.Text(832, 741, "FREE = UNUSED STICK TRAVEL", 21, Dim, -1, 395);
        }

        private void Autopilot(SSAGlCanvas c, SSAEfbModel m)
        {
            if (_s.EntryPage) { Entry(c, m); return; }
            if (!_s.MjPage || !m.MjPresent) { Afds(c, m); return; }
            Page(c, m, "AUTOPILOT · MechJeb");
            BarButton(c, 190, "‹ AFDS", SSAEfbAction.AfdsTab, 0, 156);
            Color bc = m.MjEngaged ? Grn : m.McpLock ? Amb : Ln;
            Card(c, 30, Bar + 24, W - 30, Bar + 120, m.MjEngaged ? GBg : Panel, bc);
            string status = m.Entry.Conflict ? "CTL CONFLICT    " + m.Entry.ConflictDetail :
                m.McpLock ? "MCP 自动驾驶接通中 — MechJeb 已锁定   (MCP AP engaged: MechJeb locked)"
                : m.MjEngaged ? "MJ ENGAGED · " + m.MjStatus : "MJ OFF";
            c.Text(56, Bar + 72, status, 28, m.Entry.Conflict || m.McpLock ? Amb : m.MjEngaged ? Grn : Dim, -1, m.MjEngaged ? 960 : 1160);
            if (m.MjEngaged)
                Button(c, 1040, Bar + 38, W - 46, Bar + 106, "DISENGAGE", SSAEfbAction.MjDisengage, 0, 26, Txt, Red, true, RBg);
            for (int i = 0; i < 6; i++)
            {
                var t = m.MjTiles[i];
                float x = 30 + (i % 3) * 410, y = Bar + 150 + (i / 3) * 290;
                Card(c, x, y, x + 390, y + 270, Panel, t.Active ? Grn : Ln, t.Active ? 3 : 2);
                c.Text(x + 195, y + 50, t.Name, 34, t.Active ? Grn : t.Available ? Txt : Grey, 0);
                c.Text(x + 195, y + 104, t.Detail, 26, t.Available ? Dim : Grey, 0, 370);
                bool enabled = t.Available && !m.McpLock;
                if (i == 0 && !t.Active)
                {
                    Button(c, x + 20, y + 132, x + 120, y + 172, "− km", SSAEfbAction.MjParam, 0, 22, null, null, enabled);
                    Button(c, x + 270, y + 132, x + 370, y + 172, "+ km", SSAEfbAction.MjParam, 1, 22, null, null, enabled);
                }
                if (i == 5)
                {
                    Button(c, x + 20, y + 182, x + 120, y + 246, "◄", SSAEfbAction.MjAttitude, -1, 28, null, null, enabled);
                    Button(c, x + 270, y + 182, x + 370, y + 246, "►", SSAEfbAction.MjAttitude, 1, 28, null, null, enabled);
                    Button(c, x + 135, y + 182, x + 255, y + 246, "SET", SSAEfbAction.MjAttitude, 0, 26, t.Active ? Grn : Txt, null, enabled);
                    continue;
                }
                Button(c, x + 60, y + 182, x + 330, y + 246, t.Active ? "ACTIVE" : "ENGAGE", SSAEfbAction.MjEngage, i, 26,
                    t.Active ? Grn : Txt, null, enabled && !t.Active);
            }
        }

        // ================================================================================================ ORBIT
        private void Orbit(SSAGlCanvas c, SSAEfbModel m)
        {
            if (_s.ReturnTab==5) { Maneuver(c,m);return; }
            if (_s.ReturnTab > 0) { ReturnPage(c,m); return; }
            Page(c, m, "ORBIT · " + m.Body);
            BarButton(c, 844, "MANEUVER ›", SSAEfbAction.Maneuver, 50, 192);
            BarButton(c, 190, "DEORBIT  ›", SSAEfbAction.ReturnPage, 1, 184);
            Card(c, 30, Bar + 24, 620, H - 30);
            for (int i = 0; i < Math.Min(m.Orbit.Count, 6); i++)
            {
                var l = m.Orbit[i];
                float y = Bar + 60 + i * 104;
                c.Text(56, y, l.Label, 24, Dim, -1);
                c.Text(56, y + 40, l.Value, 34, Txt, -1, 380);
                if (!string.IsNullOrEmpty(l.Note)) c.Text(596, y + 44, l.Note, 26, Dim, 1);
            }
            Card(c, 650, Bar + 24, W - 30, H - 30);
            Button(c, 1080, Bar + 34, W - 40, Bar + 114, "TARGET ►", SSAEfbAction.OrbitTarget, 1, 24, Cyan);
            if (m.TransferTarget == null)
            {
                c.Text(674, Bar + 74, "TRANSFER", 26, Dim, -1);
                c.Text(965, 400, "No target body", 30, Grey, 0);
                c.Text(965, 450, "Tap TARGET to pick a moon / planet", 24, Dim, 0);
                return;
            }
            c.Text(674, Bar + 74, "TRANSFER  →  " + m.TransferTarget, 26, Dim, -1, 400);
            Vector2 ctr = new Vector2(940, 450);
            float rOut = 170, rIn = Mathf.Clamp(rOut / Mathf.Max(1.1f, m.TargetOrbitRatio), 40, 120);
            c.Sector(ctr, Math.Min(36, rIn - 8), 0, 360, Col(SSADisplayStyle.Rgb(40, 90, 160)), 24);
            c.Circle(ctr, rOut, Ln, 2);
            c.Circle(ctr, rIn, Grn, 3);
            // vessel at 0 deg (right), target ahead by the current phase angle (counter-clockwise on screen = negative)
            float now = -m.PhaseNow, need = -m.PhaseNeed;
            c.Line(ctr, SSAGlCanvas.Polar(ctr, rIn, 0), Cyan, 2);
            c.Line(ctr, SSAGlCanvas.Polar(ctr, rOut, now), Cyan, 2);
            c.Arc(ctr, rIn * 0.6f + rOut * 0.4f, Math.Min(0, now), Math.Max(0, now), Cyan, 4, 24);
            c.Line(ctr, SSAGlCanvas.Polar(ctr, rOut, need), Amb, 2);
            c.Sector(SSAGlCanvas.Polar(ctr, rIn, 0), 9, 0, 360, Grn, 12);
            c.Sector(SSAGlCanvas.Polar(ctr, rOut, now), 14, 0, 360, Col(SSADisplayStyle.Rgb(170, 170, 170)), 16);
            c.Text(SSAGlCanvas.Polar(ctr, rOut + 34, now).x, SSAGlCanvas.Polar(ctr, rOut + 34, now).y, $"{m.PhaseNow:0.0}°", 24, Cyan, 0);
            c.Text(674, H - 170, $"PHASE ANGLE   now {m.PhaseNow:0.0}°   need {m.PhaseNeed:0.0}°", 26, Txt, -1);
            c.Text(674, H - 126, "WINDOW IN   " + TimeTo(m.WindowIn), 26, Cyan, -1);
            c.Text(674, H - 82, $"TRANSFER Δv   ≈ {m.TransferDv:0} m/s   " + m.TransferNote, 26, Txt, -1, 560);
        }

        // ================================================================================================ LOG
        private void Log(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "FLIGHT LOG");
            if (m.Log.Count == 0) c.Text(560, 400, "No event logged yet", 30, Grey, 0);
            int first = List(c, SSAEfbApp.Log, m.Log.Count, 7, 1170, Bar + 24, H - 30);
            for (int i = first; i < Math.Min(m.Log.Count, first + 7); i++)
            {
                var r = m.Log[i];
                float y = Bar + 24 + (i - first) * 100;
                c.RoundRect(30, y, 880, y + 88, 10, (i & 1) == 0 ? Panel : Panel3);
                c.Duration(230, y + 44, r.Met, 26, r.Mark ? Amb : Cyan, 1, null, true);
                c.Text(260, y + 44, r.Text, 28, Txt, -1, 600);
            }
            Button(c, 910, Bar + 24, 1150, Bar + 144, "MARK", SSAEfbAction.LogMark, 0, 32, Amb);
            c.Text(1030, Bar + 170, "log + FDR marker", 22, Dim, 0);
        }

        // ================================================================================================ SETTINGS
        private void Settings(SSAGlCanvas c, SSAEfbModel m)
        {
            Page(c, m, "SETTINGS");
            // five 120 px rows: BRIGHTNESS, THEME, START APP (this screen) + AURAL VOLUME, AP/PE CALLOUTS (whole aircraft)
            float Row(int k) => Bar + 14 + k * 130;
            float y = Row(0);
            Card(c, 30, y, W - 30, y + 120);
            c.Text(60, y + 60, "BRIGHTNESS", 30, Txt, -1);
            Button(c, 420, y + 14, 540, y + 106, "−", SSAEfbAction.Brightness, -1, 40, null, null, _s.Brightness > 1);
            for (int i = 1; i <= 5; i++)
                c.RoundRect(570 + (i - 1) * 90, y + 40, 640 + (i - 1) * 90, y + 80, 8, i <= _s.Brightness ? Cyan : Trk);
            Button(c, 1030, y + 14, 1150, y + 106, "+", SSAEfbAction.Brightness, 1, 40, null, null, _s.Brightness < 5);

            y = Row(1);
            Card(c, 30, y, W - 30, y + 120);
            c.Text(60, y + 60, "THEME", 30, Txt, -1);
            Button(c, 420, y + 14, 760, y + 106, "DAY", SSAEfbAction.Night, 0, 30, !_s.Night ? Cyan : Txt, !_s.Night ? Cyan : (Color?)null);
            Button(c, 790, y + 14, 1150, y + 106, "NIGHT", SSAEfbAction.Night, 1, 30, _s.Night ? Cyan : Txt, _s.Night ? Cyan : (Color?)null);

            y = Row(2);
            Card(c, 30, y, W - 30, y + 120);
            c.Text(60, y + 60, "START APP", 30, Txt, -1);
            Button(c, 420, y + 14, 540, y + 106, "◄", SSAEfbAction.DefaultApp, -1, 34);
            string def = _s.DefaultApp == SSAEfbApp.Home ? "HOME" : SSAEfbModel.AppNames[(int)_s.DefaultApp];
            c.Text(785, y + 60, def, 32, Cyan, 0);
            Button(c, 1030, y + 14, 1150, y + 106, "►", SSAEfbAction.DefaultApp, 1, 34);

            y = Row(3);
            Card(c, 30, y, W - 30, y + 120);
            c.Text(60, y + 44, "AURAL VOLUME", 30, Txt, -1);
            c.Text(60, y + 84, "语音告警音量", 22, Dim, -1);
            Button(c, 420, y + 14, 540, y + 106, "−", SSAEfbAction.AuralVol, -1, 40, null, null, m.AuralVol > 1);
            for (int i = 1; i <= 5; i++)
                c.RoundRect(570 + (i - 1) * 90, y + 40, 640 + (i - 1) * 90, y + 80, 8, i <= m.AuralVol ? Cyan : Trk);
            Button(c, 1030, y + 14, 1150, y + 106, "+", SSAEfbAction.AuralVol, 1, 40, null, null, m.AuralVol < 5);

            y = Row(4);
            Card(c, 30, y, W - 30, y + 120);
            c.Text(60, y + 44, "AP / PE CALLOUTS", 30, Txt, -1);
            c.Text(60, y + 84, "远地点 / 近地点语音", 22, Dim, -1);
            Button(c, 420, y + 14, 760, y + 106, "OFF", SSAEfbAction.AuralApPe, 0, 30, !m.AuralApPe ? Cyan : Txt, !m.AuralApPe ? Cyan : (Color?)null);
            Button(c, 790, y + 14, 1150, y + 106, "ON", SSAEfbAction.AuralApPe, 1, 30, m.AuralApPe ? Cyan : Txt, m.AuralApPe ? Cyan : (Color?)null);
            c.Text(60, H - 32, m.StationName + "   ·   SSA EFB OS 1.0", 22, Dim, -1);
        }

        // ================================================================================================ not installed
        private void Missing(SSAGlCanvas c, SSAEfbModel m, SSAEfbApp app)
        {
            int i = (int)app;
            Page(c, m, SSAEfbModel.AppNames[i]);
            string mod = m.AppMissing[i] ?? SSAEfbModel.AppNames[i];
            NotInstalledCard(c, app, mod, mod + " not installed – this app is unavailable");
        }

        private void NotInstalledCard(SSAGlCanvas c, SSAEfbApp app, string mod, string english)
        {
            Card(c, 240, 220, W - 240, 620, Panel, Ln);
            c.Circle(new Vector2(W / 2f, 330), 46, Grey, 5);
            Icon(c, app, W / 2f, 330, Grey);
            c.Text(W / 2f, 440, "未安装 " + mod, 40, Amb, 0);
            c.Text(W / 2f, 510, english, 26, Dim, 0, W - 520);
        }
    }
}
