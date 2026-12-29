using System;
using AvionicsSystems;
using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// EFB / MS-station touchscreen (S6). One instance per prop; MAS RPM_MODULE nodes call three render methods:
    ///   RenderEfb      full page SSA_Page_EFB (home + C#-drawn apps)
    ///   RenderEfbBar   1280 x 64 status bar over the MAS-native pages (mirrored DU pages, cameras, kOS, map)
    ///   RenderEfbCam   240 x 736 control column of the CAMERAS single view
    /// Touches arrive through ssa.EfbDown / EfbDrag / EfbUp (MAS COLLIDER_ADVANCED on the *_Touch box) and are resolved
    /// against the hit boxes the renderer registered while drawing (SSAEfbSystem).
    /// </summary>
    public sealed class SSAEfbDisplay : InternalModule
    {
        [KSPField] public int efbScreen;                  // 0 EFB_L, 1 EFB_R, 2 MSSTA_1, 3 MSSTA_2
        [KSPField] public string stationName = "SSA EFB";

        private sealed class Surface
        {
            internal SSAGlCanvas Canvas;
            internal RenderTexture Target;
            internal float Next;
            internal readonly SSAEfbHits Hits = new SSAEfbHits();
        }

        private readonly Surface _page = new Surface(), _bar = new Surface(), _cam = new Surface();
        private readonly SSAEfbRenderer _renderer = new SSAEfbRenderer();
        private bool _failed;

        private int Index => Mathf.Clamp(efbScreen, 0, SSAEfbScreen.Tablets - 1);

        public bool PageActive(bool active, int pageNumber)
        {
            if (active) _page.Next = _bar.Next = _cam.Next = 0;
            return true;
        }

        public bool RenderEfb(RenderTexture screen, float aspect) => Render(screen, _page, 0);
        public bool RenderEfbBar(RenderTexture screen, float aspect) => Render(screen, _bar, 1);
        public bool RenderEfbCam(RenderTexture screen, float aspect) => Render(screen, _cam, 2);

        private bool Render(RenderTexture screen, Surface s, int kind)
        {
            if (_failed || vessel == null) return false;
            var previous = RenderTexture.active;
            try
            {
                var state = SSAAvionicsBootstrap.GetOrCreateVesselState(vessel);
                if (state == null) return false;
                var efb = state.Efb;
                int idx = Index;
                efb.Register(idx, this, stationName);
                if (s.Target == null || s.Target.width != screen.width || s.Target.height != screen.height)
                {
                    if (s.Target != null) { s.Target.Release(); Destroy(s.Target); }
                    s.Target = new RenderTexture(screen.width, screen.height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                    s.Target.Create();
                    s.Next = 0;
                }
                if (s.Canvas == null)
                {
                    Font font = null;
                    if (MASLoader.fonts.TryGetValue("Liberation Sans", out var fonts) && fonts.Count > 0) font = fonts[0];
                    if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                    Shader textShader = Shader.Find("GUI/Text Shader");
                    if (textShader == null) MASLoader.shaders.TryGetValue("MOARdV/TextMonitor", out textShader);
                    s.Canvas = new SSAGlCanvas(font, textShader);
                    if (kind == 1) s.Canvas.SetPageSize(SSAEfbRenderer.W, SSAEfbRenderer.Bar);
                    else if (kind == 2) s.Canvas.SetPageSize(SSAEfbRenderer.W - SSAEfbRenderer.CamPanelX, SSAEfbRenderer.H - SSAEfbRenderer.Bar);
                    else s.Canvas.SetPageSize(SSAEfbRenderer.W, SSAEfbRenderer.H);
                }
                float now = Time.realtimeSinceStartup;
                var scr = efb.Screen(idx);
                if (now >= s.Next || efb.Dirty(idx))
                {
                    // 10 Hz is plenty for a tablet; a touch forces an immediate redraw
                    s.Next = now + 0.1f;
                    SSAEfbModel model = efb.Model(idx);
                    efb.Refresh(idx);
                    s.Canvas.Begin(s.Target, _renderer.Background(scr));
                    try
                    {
                        if (kind == 0)
                        {
                            s.Hits.Begin(0, 0, now);
                            _renderer.Draw(s.Canvas, model, scr, s.Hits, now, 0);
                        }
                        else if (kind == 1)
                        {
                            s.Hits.Begin(0, 0, now);
                            _renderer.DrawBar(s.Canvas, model, scr, s.Hits, efb.BarTitle(idx), 1);
                        }
                        else
                        {
                            s.Hits.Begin(SSAEfbRenderer.CamPanelX, SSAEfbRenderer.Bar, now);
                            _renderer.DrawCamPanel(s.Canvas, model, scr, s.Hits, 2);
                        }
                    }
                    finally { s.Canvas.End(); }
                    efb.Drawn(idx, kind);
                }
                Graphics.Blit(s.Target, screen);
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                Debug.LogError("[SSAAvionics] SSAEfbDisplay screen " + efbScreen + " renderer disabled: " + ex);
                return false;
            }
            finally { RenderTexture.active = previous; }
        }

        /// <summary>Hit test across the surfaces rendered within the last second (inactive MAS pages go stale).</summary>
        internal bool HitTest(float x, float y, out SSAEfbHit hit, out int index, out int surface)
        {
            float now = Time.realtimeSinceStartup;
            Surface[] order = { _cam, _bar, _page };
            int[] kinds = { 2, 1, 0 };
            for (int k = 0; k < order.Length; k++)
            {
                var s = order[k];
                if (now - s.Hits.Stamp > 1f) continue;
                int i = s.Hits.Find(x, y);
                if (i >= 0)
                {
                    hit = s.Hits.Items[i];
                    index = i;
                    surface = kinds[k];
                    return true;
                }
            }
            hit = default;
            index = -1;
            surface = -1;
            return false;
        }

        internal void ForceRedraw() => _page.Next = _bar.Next = _cam.Next = 0;

        private void OnDestroy()
        {
            _renderer.ReleaseChart();
            foreach (var s in new[] { _page, _bar, _cam })
            {
                s.Canvas?.Dispose();
                if (s.Target != null) { s.Target.Release(); Destroy(s.Target); }
            }
        }
    }
}
