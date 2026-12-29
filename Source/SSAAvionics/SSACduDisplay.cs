using UnityEngine;

namespace SSAAvionics
{
    public sealed class SSACduDisplay : SSADisplayModule
    {
        private readonly SSACduRenderer _renderer = new SSACduRenderer();
        protected override int PageWidth => SSACduRenderer.Width;
        protected override int PageHeight => SSACduRenderer.Height;
        public bool RenderCdu(RenderTexture screen, float aspect) => RenderPage(screen);

        internal override void Draw(SSAGlCanvas canvas)
        {
            for (int row = 0; row < SSACduRenderer.Rows; row++)
                _renderer.DrawLine(canvas, row, State.Fmc.Line(row));
        }
    }
}
