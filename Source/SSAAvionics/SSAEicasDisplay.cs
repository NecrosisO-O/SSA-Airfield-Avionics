using UnityEngine;

namespace SSAAvionics
{
    public sealed class SSAEicasDisplay : SSADisplayModule
    {
        private readonly SSAEicasRenderer _renderer = new SSAEicasRenderer();

        public bool RenderEicas(RenderTexture screen, float aspect) => RenderPage(screen);

        internal override void Draw(SSAGlCanvas canvas)
        {
            SSAEicasModel model = State.DisplayEngines.Read(State);
            _renderer.Draw(canvas, in model);
        }
    }
}

