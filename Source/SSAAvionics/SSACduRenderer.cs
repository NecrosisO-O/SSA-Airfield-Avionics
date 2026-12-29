using UnityEngine;

namespace SSAAvionics
{
    internal sealed class SSACduRenderer
    {
        internal const int Width = 1160, Height = 800, Columns = 24, Rows = 14;
        private readonly char[] _chars = new char[Columns];
        private readonly Color[] _colors = new Color[Columns];

        // The FMC also exposes these strings to MAS. Consume [#RRGGBBAA] without advancing a cell.
        private static bool TryColor(string s, int start, out Color color)
        {
            color = default;
            if (start + 11 > s.Length || s[start + 1] != '#' || s[start + 10] != ']') return false;
            uint rgba = 0;
            for (int i = start + 2; i < start + 10; i++)
            {
                char c = s[i];
                int d = c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 :
                    c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (d < 0) return false;
                rgba = rgba * 16 + (uint)d;
            }
            color = SSADisplayStyle.Rgb((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8));
            color.a = (byte)rgba / 255f;
            return true;
        }

        internal void DrawLine(SSAGlCanvas canvas, int row, string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            bool label = (row & 1) == 1 && row != Rows - 1;
            Color color = label ? SSADisplayStyle.Cyan : SSADisplayStyle.White;
            int count = 0;
            for (int i = 0; i < line.Length && count < Columns; i++)
            {
                if (line[i] == '[' && TryColor(line, i, out Color next))
                {
                    color = next;
                    i += 10;
                    continue;
                }
                _chars[count] = line[i];
                _colors[count++] = color;
            }
            const float margin = 16;
            canvas.Cells(margin, (row + .5f) * Height / Rows, (Width - 2 * margin) / Columns,
                _chars, _colors, count, label ? 34 : 48);
        }
    }
}
