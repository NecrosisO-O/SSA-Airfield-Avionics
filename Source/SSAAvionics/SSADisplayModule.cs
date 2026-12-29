using System;
using System.Diagnostics;
using AvionicsSystems;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SSAAvionics
{
    public abstract class SSADisplayModule : InternalModule
    {
        private SSAGlCanvas _canvas;
        private RenderTexture _target;
        private bool _failed, _rendered;
        private float _fixedTime = float.NegativeInfinity, _logTime;
        private double _total, _worst;
        private int _samples;
        private bool _described;
        private int _lastHeading = -1;
        internal int SelectedHeading { get; private set; }
        private readonly Stopwatch _watch = new Stopwatch();
        internal SSAVesselState State { get; private set; }
        internal int Side => internalProp.transform.localPosition.x > 0 ? 0 : 1;

        public bool PageActive(bool active, int pageNumber)
        {
            if (active) _fixedTime = float.NegativeInfinity;
            return true;
        }

        internal bool RenderPage(RenderTexture screen)
        {
            if (_failed || vessel == null || vessel.mainBody == null) return false;
            var previous = RenderTexture.active;
            _watch.Restart();
            try
            {
                var current = SSAAvionicsBootstrap.GetOrCreateVesselState(vessel);
                if (State != current)
                {
                    State = current;
                    _lastHeading = -1;
                    _fixedTime = float.NegativeInfinity;
                }
                if (State == null) return false;
                if (_target == null || _target.width != screen.width || _target.height != screen.height)
                {
                    ReleaseTarget();
                    _target = new RenderTexture(screen.width, screen.height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                    _target.Create();
                    _fixedTime = float.NegativeInfinity;
                }
                if (_canvas == null)
                {
                    Font font = null;
                    if (MASLoader.fonts.TryGetValue("Liberation Sans", out var fonts) && fonts.Count > 0) font = fonts[0];
                    if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                    // Same text shader as the offline preview; MAS TextMonitor only as a fallback (needs _EmissiveFactor).
                    Shader textShader = Shader.Find("GUI/Text Shader");
                    if (textShader == null) MASLoader.shaders.TryGetValue("MOARdV/TextMonitor", out textShader);
                    _canvas = new SSAGlCanvas(font, textShader);
                    _canvas.SetPageSize(PageWidth, PageHeight);
                    _logTime = Time.realtimeSinceStartup + 10;
                }
                SelectedHeading = State.Afds.SelectedHeading;
                if (_fixedTime == Time.fixedTime && _rendered && _lastHeading == SelectedHeading)
                {
                    // MAS clears each destination before calling us, including a second view in this tick.
                    Graphics.Blit(_target, screen);
                    return true;
                }
                _fixedTime = Time.fixedTime;
                _canvas.Begin(_target, ClearColor);
                try { Draw(_canvas); }
                finally { _canvas.End(); }
                Graphics.Blit(_target, screen);
                if (_lastHeading != SelectedHeading && HeadingReference.HasValue)
                    Debug.Log($"[SSA HDG] {GetType().Name} side={Side} vessel={vessel.GetInstanceID()} selected={SelectedHeading:000} up={HeadingReference.Value:0.0}");
                _lastHeading = SelectedHeading;
                _rendered = true;
                Account();
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                Debug.LogError("[SSAAvionics] " + GetType().Name + " renderer disabled: " + ex);
                return false;
            }
            finally { RenderTexture.active = previous; }
        }

        internal void DrawSill(SSAGlCanvas c,SSAVesselState state)
        {
            State=state;SelectedHeading=state.Afds.SelectedHeading;
            Draw(c);
        }
        internal abstract void Draw(SSAGlCanvas canvas);
        internal float? HeadingReference { get; set; }

        /// <summary>Logical page size and clear colour (the HUD overrides: 832 x 608, transparent black).</summary>
        protected virtual int PageWidth => SSAGlCanvas.Width;
        protected virtual int PageHeight => SSAGlCanvas.Height;
        protected virtual Color ClearColor => SSADisplayStyle.Background;

        /// <summary>Per-render CPU time hook (ms), e.g. for the ND timing readout.</summary>
        protected virtual void Timed(double ms) { }

        private void Account()
        {
            _watch.Stop();
            double ms = _watch.Elapsed.TotalMilliseconds;
            Timed(ms);
            _total += ms;
            _worst = Math.Max(_worst, ms);
            _samples++;
            float now = Time.realtimeSinceStartup;
            if (now < _logTime) return;
            Debug.Log($"[SSAAvionics] {GetType().Name} side {Side} avg {_total / _samples:0.000} ms max {_worst:0.000} ms over {_samples} calls" +
                (_described ? "" : " | " + _canvas?.Describe()));
            _described = true;
            _logTime = now + 10;
            _total = _worst = 0;
            _samples = 0;
        }

        private void ReleaseTarget()
        {
            if (_target == null) return;
            _target.Release();
            Destroy(_target);
        }

        protected void OnDestroy()
        {
            _canvas?.Dispose();
            ReleaseTarget();
        }
    }
}

