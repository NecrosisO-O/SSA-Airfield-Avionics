using System;
using UnityEngine;

namespace SSAAvionics
{
    // Pixel coordinates run right and down. A clip changes the viewport and projection together.
    internal sealed class SSAGlCanvas : IDisposable
    {
        internal const int Width = 1280, Height = 800;
        private const int AtlasSize = 64;
        private const string Charset = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 +-.,:/%()[]<>°Δ↑↓→_&'!?=|";
        private readonly Font _font;
        private readonly Material _geometry, _text;
        private readonly Vector2[] _points = new Vector2[128];
        private readonly char[] _number = new char[64];
        private readonly CharacterInfo[] _glyphs = new CharacterInfo[128];
        private readonly bool[] _found = new bool[128];
        private RenderTexture _previous, _target;
        private Material _batch;
        private bool _dirty = true, _drawing;

        internal SSAGlCanvas(Font font, Shader textShader = null)
        {
            _font = font;
            _geometry = CreateGeometryMaterial();
            _text = font == null ? null : new Material(textShader ?? Shader.Find("GUI/Text Shader"))
                { hideFlags = HideFlags.HideAndDontSave, mainTexture = font.material.mainTexture };
            // MAS "MOARdV/TextMonitor" multiplies by _EmissiveFactor (MAS sets it per label); the default renders black text.
            if (_text != null && _text.HasProperty("_EmissiveFactor")) _text.SetFloat("_EmissiveFactor", 1f);
            if (_text != null && _text.HasProperty("_Color")) _text.SetColor("_Color", Color.white);
            Font.textureRebuilt += AtlasRebuilt;
        }

        /// <summary>One-line font / shader / glyph state for the KSP.log (diagnostics).</summary>
        internal string Describe()
        {
            if (_text == null) return "no text material";
            int found = 0;
            for (int i = 0; i < _found.Length; i++) if (_found[i]) found++;
            Glyph('A', out CharacterInfo a);
            var tex = _text.mainTexture;
            return "font=" + _font.name + (_font.dynamic ? " dynamic" : " static size " + _font.fontSize) + " shader=" + _text.shader.name +
                " atlas=" + (tex != null ? tex.width + "x" + tex.height : "null") + " glyphs=" + found +
                " A[adv=" + a.advance + " x=" + a.minX + ".." + a.maxX + " y=" + a.minY + ".." + a.maxY + " uv=" + a.uvTopLeft + "]" +
                (_text.HasProperty("_EmissiveFactor") ? " emissive=" + _text.GetFloat("_EmissiveFactor") : "");
        }

        internal static Material CreateGeometryMaterial()
        {
            var material = new Material(Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default"))
                { hideFlags = HideFlags.HideAndDontSave };
            if (material.HasProperty("_Cull")) material.SetInt("_Cull", 0);
            if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite", 0);
            if (material.HasProperty("_ZTest")) material.SetInt("_ZTest", 8);
            if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend", 5);
            if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend", 10);
            return material;
        }

        private void AtlasRebuilt(Font font)
        {
            if (font == _font) _dirty = true;
        }

        internal void Begin(RenderTexture target, Color background)
        {
            if (_dirty && _text != null)
            {
                if (_font.dynamic) _font.RequestCharactersInTexture(Charset, AtlasSize, FontStyle.Bold);
                _text.mainTexture = _font.material.mainTexture;
                for (int i = 0; i < _glyphs.Length; i++) _found[i] = ReadGlyph((char)i, out _glyphs[i]);
                _dirty = false;
            }
            _previous = RenderTexture.active;
            RenderTexture.active = _target = target;
            GL.PushMatrix();
            _drawing = true;
            ResetClip();
            GL.Clear(true, true, background);
        }

        internal void End()
        {
            if (!_drawing) return;
            Flush();
            ResetClip();
            GL.PopMatrix();
            RenderTexture.active = _previous;
            _drawing = false;
        }

        internal void DisposeMaterials()
        {
            Font.textureRebuilt -= AtlasRebuilt;
            Destroy(_geometry);
            Destroy(_text);
            if (_fallbackText != null) Destroy(_fallbackText);
        }

        public void Dispose()
        {
            End();
            DisposeMaterials();
        }

        internal static void Destroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        // Logical page size mapped onto the render target (DUs 1280 x 800; the HUD combiner page is 832 x 608).
        private int _pageWidth = Width, _pageHeight = Height;
        internal void SetPageSize(int width, int height)
        {
            _pageWidth = width;
            _pageHeight = height;
        }

        // Keep the local page's coordinate space (including all nested clips) under the sill header.
        internal int Header;
        internal void ResetClip() => Clip(0, 0, _pageWidth, _pageHeight);

        internal void Clip(float left, float top, float right, float bottom)
        {
            Flush();
            float sx = _target.width / (float)_pageWidth, sy = _target.height / (float)(_pageHeight+Header);
            GL.Viewport(new Rect(left * sx, (_pageHeight - bottom) * sy, (right - left) * sx, (bottom - top) * sy));
            GL.LoadPixelMatrix(left, right, bottom, top);
        }

        private void Flush()
        {
            if (_batch == null) return;
            GL.End();
            _batch = null;
        }

        private void Batch(Material material)
        {
            if (_batch == material) return;
            Flush();
            material.SetPass(0);
            GL.Begin(GL.QUADS);
            _batch = material;
        }

        internal static Vector2 P(float x, float y) => new Vector2(x, y);
        internal static Vector2 Polar(Vector2 center, float radius, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad;
            return center + P(Mathf.Cos(a), Mathf.Sin(a)) * radius;
        }

        internal static Vector2 Rotate(Vector2 point, Vector2 center, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad, sine = Mathf.Sin(a), cosine = Mathf.Cos(a);
            Vector2 d = point - center;
            return center + P(d.x * cosine - d.y * sine, d.x * sine + d.y * cosine);
        }

        private static void Vertex(Vector2 p) => GL.Vertex3(p.x, p.y, 0);

        private static void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            Vertex(a);
            Vertex(b);
            Vertex(c);
            Vertex(d);
        }

        // Also used by the ND's original geometry batch.
        internal static void EmitLine(Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 0.01f) return;
            Vector2 n = P(-d.y, d.x) * (width * 0.5f / length);
            GL.Color(color);
            Quad(a + n, b + n, b - n, a - n);
        }

        internal void Line(Vector2 a, Vector2 b, Color color, float width = 3)
        {
            Batch(_geometry);
            EmitLine(a, b, width, color);
        }

        internal void Line(float x0, float y0, float x1, float y1, Color color, float width = 3) =>
            Line(P(x0, y0), P(x1, y1), color, width);

        internal void Polyline(Vector2[] points, int count, Color color, float width = 3, bool closed = false)
        {
            for (int i = 1; i < count; i++) Line(points[i - 1], points[i], color, width);
            if (closed && count > 1) Line(points[count - 1], points[0], color, width);
        }

        internal void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            Batch(_geometry);
            GL.Color(color);
            Quad(a, b, c, c);
        }

        internal void Polygon(Vector2[] points, int count, Color color)
        {
            Batch(_geometry);
            GL.Color(color);
            for (int i = 2; i < count; i++) Quad(points[0], points[i - 1], points[i], points[i]);
        }

        internal void Rect(float x0, float y0, float x1, float y1, Color color)
        {
            Batch(_geometry);
            GL.Color(color);
            Quad(P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1));
        }

        private int RoundedPoints(float x0, float y0, float x1, float y1, float radius)
        {
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                Vector2 center = P(i == 0 || i == 3 ? x1 - radius : x0 + radius, i < 2 ? y1 - radius : y0 + radius);
                for (int j = 0; j <= 8; j++) _points[count++] = Polar(center, radius, i * 90 + j * 11.25f);
            }
            return count;
        }

        internal void RoundRect(float x0, float y0, float x1, float y1, float radius, Color color) =>
            Polygon(_points, RoundedPoints(x0, y0, x1, y1, radius), color);

        internal void Box(float x0, float y0, float x1, float y1, Color color, float radius = 0, float width = 3)
        {
            if (radius > 0)
            {
                Polyline(_points, RoundedPoints(x0, y0, x1, y1, radius), color, width, true);
                return;
            }
            Line(x0, y0, x1, y0, color, width);
            Line(x1, y0, x1, y1, color, width);
            Line(x1, y1, x0, y1, color, width);
            Line(x0, y1, x0, y0, color, width);
        }

        internal void MaskCorners(float x0, float y0, float x1, float y1, float radius, Color background)
        {
            RoundedPoints(x0, y0, x1, y1, radius);
            for (int i = 0; i < 4; i++)
            {
                Vector2 corner = P(i == 0 || i == 3 ? x1 : x0, i < 2 ? y1 : y0);
                for (int j = 1; j <= 8; j++) Triangle(corner, _points[i * 9 + j - 1], _points[i * 9 + j], background);
            }
        }

        internal void Arc(Vector2 center, float radius, float from, float to, Color color, float width = 3, int segments = 32)
        {
            Vector2 prev = Polar(center, radius, from);
            for (int i = 1; i <= segments; i++)
            {
                Vector2 next = Polar(center, radius, Mathf.Lerp(from, to, (float)i / segments));
                Line(prev, next, color, width);
                prev = next;
            }
        }

        internal void Circle(Vector2 center, float radius, Color color, float width = 3) =>
            Arc(center, radius - width * 0.35f, 0, 360, color, width, radius < 20 ? 20 : 64);

        internal void Sector(Vector2 center, float radius, float from, float to, Color color, int segments = 40)
        {
            for (int i = 0; i <= segments; i++) _points[i] = Polar(center, radius, Mathf.Lerp(from, to, (float)i / segments));
            for (int i = 1; i <= segments; i++) Triangle(center, _points[i - 1], _points[i], color);
        }

        private bool ReadGlyph(char ch, out CharacterInfo glyph) => _font.dynamic
            ? _font.GetCharacterInfo(ch, out glyph, AtlasSize, FontStyle.Bold)
            : _font.GetCharacterInfo(ch, out glyph);

        private bool Glyph(char ch, out CharacterInfo glyph)
        {
            if (ch >= _found.Length) return ReadGlyph(ch, out glyph) || Glyph('?', out glyph);
            glyph = _glyphs[ch];
            return _found[ch];
        }

        // ---- fallback font for characters the main font lacks (Chinese vessel / part names) ----
        private static readonly string[] FallbackFonts = { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" };
        private Font _fallback;
        private Material _fallbackText;
        private bool _fallbackTried;

        private bool MainGlyph(char ch, out CharacterInfo glyph) =>
            ch < _found.Length ? Glyph(ch, out glyph) : ReadGlyph(ch, out glyph);

        /// <summary>Glyph from the main font, else the fallback font (fallback = true), else '?'.</summary>
        private bool AnyGlyph(char ch, out CharacterInfo glyph, out bool fallback)
        {
            fallback = false;
            if (MainGlyph(ch, out glyph)) return true;
            if (_fallback != null && _fallback.GetCharacterInfo(ch, out glyph, AtlasSize, FontStyle.Bold)) { fallback = true; return true; }
            return Glyph('?', out glyph);
        }

        /// <summary>Puts the characters the main font lacks into the fallback atlas (allocates only for such text).</summary>
        private void PrepareFallback(string text, char[] chars, int start, int end)
        {
            bool needed = false;
            for (int i = start; i < end && !needed; i++)
                if (!MainGlyph(text == null ? chars[i] : text[i], out _)) needed = true;
            if (!needed) return;
            if (!_fallbackTried)
            {
                _fallbackTried = true;
                try { _fallback = Font.CreateDynamicFontFromOSFont(FallbackFonts, AtlasSize); }
                catch (Exception) { _fallback = null; }
                if (_fallback != null)
                {
                    _fallbackText = new Material(_text) { hideFlags = HideFlags.HideAndDontSave };
                }
            }
            if (_fallback == null) return;
            _fallback.RequestCharactersInTexture(text != null ? text.Substring(start, end - start) : new string(chars, start, end - start), AtlasSize, FontStyle.Bold);
            _fallbackText.mainTexture = _fallback.material.mainTexture;
        }

        internal static void EmitGlyph(CharacterInfo glyph, float x, float baseline, float scale)
        {
            float x0 = x + glyph.minX * scale, x1 = x + glyph.maxX * scale;
            float y0 = baseline - glyph.maxY * scale, y1 = baseline - glyph.minY * scale;
            GL.TexCoord(glyph.uvTopLeft); GL.Vertex3(x0, y0, 0);
            GL.TexCoord(glyph.uvTopRight); GL.Vertex3(x1, y0, 0);
            GL.TexCoord(glyph.uvBottomRight); GL.Vertex3(x1, y1, 0);
            GL.TexCoord(glyph.uvBottomLeft); GL.Vertex3(x0, y1, 0);
        }

        internal void Text(float x, float y, string text, int size, Color color, int anchor = -1, float maxWidth = float.PositiveInfinity)
        {
            if (!string.IsNullOrEmpty(text)) DrawText(x, y, text, 0, text.Length, size, color, anchor, maxWidth);
        }

        internal void Number(float x, float y, double value, int size, Color color, int anchor = 1,
            int decimals = 0, int digits = 1, string prefix = null, string suffix = null, bool sign = false)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            int length = Append(0, prefix);
            if (value < 0 || sign) _number[length++] = value < 0 ? '-' : '+';
            int scale = decimals == 2 ? 100 : decimals == 1 ? 10 : 1;
            long number = (long)Math.Round(Math.Min(999999999999d, Math.Abs(value)) * scale);
            length = Digits(length, number / scale, digits);
            if (decimals > 0)
            {
                _number[length++] = '.';
                length = Digits(length, number % scale, decimals);
            }
            length = Append(length, suffix);
            DrawText(x, y, null, 0, length, size, color, anchor, float.PositiveInfinity);
        }

        internal void Duration(float x, float y, double seconds, int size, Color color, int anchor = 1,
            string prefix = null, bool hours = false, bool sign = false, string suffix = null)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return;
            long elapsed = (long)Math.Min(999999999d, Math.Abs(seconds));
            int length = Append(0, prefix);
            if (seconds < 0 || sign) _number[length++] = seconds < 0 ? '-' : '+';
            if (hours)
            {
                length = Digits(length, elapsed / 3600, 1);
                _number[length++] = ':';
            }
            length = Digits(length, hours ? elapsed / 60 % 60 : elapsed / 60, hours || sign ? 2 : 1);
            _number[length++] = ':';
            length = Digits(length, elapsed % 60, 2);
            length = Append(length, suffix);
            DrawText(x, y, null, 0, length, size, color, anchor, float.PositiveInfinity);
        }

        private int Append(int start, string text)
        {
            if (text == null) return start;
            text.CopyTo(0, _number, start, text.Length);
            return start + text.Length;
        }

        private int Digits(int start, long value, int minDigits)
        {
            int end = start;
            do
            {
                _number[end++] = (char)('0' + value % 10);
                value /= 10;
            } while (value > 0 || end - start < minDigits);
            Array.Reverse(_number, start, end - start);
            return end;
        }

        private void DrawText(float x, float y, string text, int start, int length, int size, Color color, int anchor, float maxWidth) =>
            DrawText(x, y, text, _number, start, length, size, color, anchor, maxWidth);

        /// <summary>Draws characters from a caller-owned buffer (no allocation).</summary>
        internal void Chars(float x, float y, char[] chars, int length, int size, Color color, int anchor = -1)
        {
            if (length > 0) DrawText(x, y, null, chars, 0, Math.Min(length, chars.Length), size, color, anchor, float.PositiveInfinity);
        }

        // CDU columns stay aligned with the line select keys even with a proportional or fallback font.
        internal void Cells(float left, float y, float pitch, char[] chars, Color[] colors, int count, int size)
        {
            if (_text == null || count == 0) return;
            PrepareFallback(null, chars, 0, count);
            float scale = (float)size / (_font.dynamic ? AtlasSize : Math.Max(1, _font.fontSize));
            for (int i = 0; i < count; i++)
            {
                if (chars[i] == ' ' || !AnyGlyph(chars[i], out CharacterInfo g, out bool fb)) continue;
                float k = Mathf.Min(fb ? (float)size / AtlasSize : scale, (pitch - 2) / Math.Max(1, g.maxX - g.minX));
                float x = left + (i + .5f) * pitch - (g.minX + g.maxX) * k * .5f;
                Batch(fb ? _fallbackText : _text);
                GL.Color(colors[i]);
                EmitGlyph(g, x, y + size * .355f, k);
            }
        }

        /// <summary>Advance width of a string / char buffer in page pixels.</summary>
        internal float Measure(string text, int size) => text == null ? 0 : Measure(text, null, text.Length, size);
        internal float Measure(char[] chars, int length, int size) => Measure(null, chars, Math.Min(length, chars.Length), size);

        private float Measure(string text, char[] chars, int length, int size)
        {
            if (_text == null) return 0;
            PrepareFallback(text, chars, 0, length);
            float scale = (float)size / (_font.dynamic ? AtlasSize : Math.Max(1, _font.fontSize)), fbScale = (float)size / AtlasSize, width = 0;
            for (int i = 0; i < length; i++)
                if (AnyGlyph(text == null ? chars[i] : text[i], out CharacterInfo glyph, out bool fb)) width += glyph.advance * (fb ? fbScale : scale);
            return width;
        }

        private void DrawText(float x, float y, string text, char[] chars, int start, int length, int size, Color color, int anchor, float maxWidth)
        {
            if (_text == null) return;
            float scale = (float)size / (_font.dynamic ? AtlasSize : Math.Max(1, _font.fontSize)), fbScale = (float)size / AtlasSize;
            float width = 0;
            int end = start + length;
            PrepareFallback(text, chars, start, end);
            for (int i = start; i < end; i++)
            {
                if (!AnyGlyph(text == null ? chars[i] : text[i], out CharacterInfo glyph, out bool fb)) continue;
                float advance = glyph.advance * (fb ? fbScale : scale);
                if (width + advance > maxWidth) { end = i; break; }
                width += advance;
            }
            x -= width * ((anchor + 1) * 0.5f);
            float baseline = y + size * 0.355f;
            for (int i = start; i < end; i++)
            {
                if (!AnyGlyph(text == null ? chars[i] : text[i], out CharacterInfo glyph, out bool fb)) continue;
                Batch(fb ? _fallbackText : _text);
                GL.Color(color);
                EmitGlyph(glyph, x, baseline, fb ? fbScale : scale);
                x += glyph.advance * (fb ? fbScale : scale);
            }
        }
    }

    internal static class SSADisplayStyle
    {
        internal static Color Rgb(byte r, byte g, byte b)
        {
            Color color = new Color32(r, g, b, 255);
            return QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
        }

        internal static readonly Color White = Rgb(240, 244, 248), Grey = Rgb(150, 158, 170), Dim = Rgb(96, 104, 118),
            Magenta = Rgb(255, 72, 255), Green = Rgb(64, 236, 96), Cyan = Rgb(40, 220, 255),
            Amber = Rgb(255, 184, 0), Red = Rgb(255, 52, 52), Black = Color.black, Background = Rgb(6, 8, 12),
            Tape = Rgb(44, 48, 58), Separator = Rgb(48, 54, 66), Key = Rgb(160, 204, 236);

        internal static void KeyStrip(SSAGlCanvas canvas) => canvas.Line(16, 760, 1264, 760, Separator);

        // One symbol for the PFD and ND. Its bearing is absolute, the compass reference may be
        // heading, track or north. A tangential arrow means the selection is beyond the arc.
        internal static void HeadingBug(SSAGlCanvas c, Vector2 center, float radius, float up, float selected,
            float span, bool guide = false)
        {
            if (float.IsNaN(selected)) return;
            // Match the AFDS turn direction for the ambiguous 180 degree case.
            float delta = Mathf.Repeat(selected - up + 180f, 360f) - 180f;
            float angle = Mathf.Clamp(delta, -span, span) - 90;
            Vector2 radial = SSAGlCanvas.Polar(Vector2.zero, 1, angle);
            Vector2 tangent = new Vector2(-radial.y, radial.x);
            Vector2 p = center + radial * (radius + 2);
            if (Mathf.Abs(delta) > span)
            {
                Vector2 dir = tangent * Mathf.Sign(delta);
                Vector2 tail = p + radial * 10 - dir * 12;
                Vector2 tip = tail + dir * 27;
                c.Line(tail, tip, Magenta, 4);
                c.Line(tip, tip - dir * 10 + radial * 9, Magenta, 4);
                c.Line(tip, tip - dir * 10 - radial * 9, Magenta, 4);
                return;
            }
            float half = radius < 280 ? 15 : 21;
            float height = radius < 280 ? 11 : 16;
            Vector2 left = p - tangent * half, right = p + tangent * half;
            Vector2 outer = p + radial * height;
            c.Line(left, right, Magenta, 4);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 offset = tangent * (side * half);
                Vector2 notch = outer + offset * .42f;
                c.Line(p + offset, outer + offset, Magenta, 4);
                c.Line(outer + offset, notch, Magenta, 4);
                c.Line(notch, p + radial * 3, Magenta, 4);
            }
            if (guide)
                for (float d = 68; d < radius - 50; d += 28)
                    c.Line(center + radial * d, center + radial * (d + 14), Magenta, 3);
        }

        internal static void Softkey(SSAGlCanvas canvas, int index, string text) =>
            canvas.Text(SSAGlCanvas.Width * (index + 0.5f) / 6, 780, text, 22, Key, 0);

        internal static void Gear(SSAGlCanvas c, float cx, float top, float dx, float dy, float halfWidth, float height, int size, SSAGearState state)
        {
            for (int i = 0; i < 3; i++)
            {
                float x = cx + (i == 0 ? 0 : i == 1 ? -dx : dx), y = top + (i == 0 ? 0 : dy);
                int bit = 1 << i;
                bool down = (state.Down & bit) != 0;
                bool present = (state.Present & bit) != 0;
                bool moving = (state.Moving & bit) != 0;
                Color color = down ? Green : moving ? Amber : Grey;
                c.Box(x - halfWidth, y, x + halfWidth, y + height, color);
                c.Text(x, y + height / 2, down ? "DN" : moving ? "TR" : present ? "UP" : null, size, color == Grey ? White : color, 0);
            }
        }

        internal static void Flaps(SSAGlCanvas c, float x0, float x1, float y, int level)
        {
            c.Line(x0, y, x1, y, Grey);
            for (int i = 0; i < 4; i++)
            {
                float x = Mathf.Lerp(x0, x1, i / 3f);
                c.Line(x, y - 8, x, y + 8, Grey);
            }
            if (level < 0) return;
            float mark = Mathf.Lerp(x0, x1, level / 3f);
            c.Triangle(SSAGlCanvas.P(mark, y - 2), SSAGlCanvas.P(mark - 11, y - 20), SSAGlCanvas.P(mark + 11, y - 20), Green);
        }
    }

    internal struct SSAGearState
    {
        internal int Present, Down, Moving;
    }
}

