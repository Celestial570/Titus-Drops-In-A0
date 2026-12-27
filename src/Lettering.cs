using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace TitusDropsIn
{
    /// <summary>
    /// Space Marine 2's own menu lettering for this mod's window. Unity's window text only takes fonts installed in Windows, so the letters
    /// are drawn here: each size's glyphs once into a sheet (from the font file in the player's install, in memory), then placed one by one.
    /// Where that fails, Usable is false and the window keeps the plain lettering.
    /// </summary>
    public static class Lettering
    {
        struct Glyph1 { public Rect Uv; public float W, H, X, Y, Step; }
        sealed class Sheet { public Texture2D Tex; public float Up, Line; public readonly Dictionary<char, Glyph1> Of = new Dictionary<char, Glyph1>(); }

        const string Inside = "ui/fonts/kairos_sans_wg1_bold.ttf";
        static readonly Dictionary<int, Sheet> sheets = new Dictionary<int, Sheet>();
        static readonly MethodInfo render = typeof(FontEngine).GetMethod("RenderGlyphToTexture", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(Glyph), typeof(int), typeof(GlyphRenderMode), typeof(Texture2D) }, null);
        static byte[] file; static bool failed;

        public static bool Usable => !failed && Of(16) != null;

        static Sheet Of(int px)
        {
            if (failed) return null;
            if (sheets.TryGetValue(px, out var s) && s.Tex) return s;
            try { return sheets[px] = Make(px); }
            catch (Exception e) { failed = true; Plugin.Log.LogWarning("the menu's lettering: " + e.Message); return null; }
        }

        static Sheet Make(int px)
        {
            if (render == null) throw new MissingMethodException("this Unity has no RenderGlyphToTexture");
            if (file == null) file = Sm2Files.Read(Inside);
            FontEngine.InitializeFontEngine();
            var err = FontEngine.LoadFontFace(file, px);
            if (err != FontEngineError.Success) throw new Exception("the font could not be opened: " + err);
            try
            {
                var face = FontEngine.GetFaceInfo();
                var s = new Sheet { Up = face.ascentLine, Line = Mathf.Max(face.lineHeight, px * 1.15f) };
                int side = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(100) * (px + 4)));
                var grey = new Texture2D(side, side, TextureFormat.Alpha8, false, true);
                var clear = grey.GetRawTextureData<byte>(); for (int i = 0; i < clear.Length; i++) clear[i] = 0;
                int x = 1, y = 1, row = 0;
                for (int c = 32; c < 0x2100; c++)
                {
                    if (c == 127) c = 0xA0;             // Latin letters, then the dashes, quotes and dots
                    if (c == 0x180) c = 0x2010;
                    if (c > 0x2026) break;
                    if (!FontEngine.TryGetGlyphWithUnicodeValue((uint)c, GlyphLoadFlags.LOAD_NO_BITMAP, out var g) || g == null) continue;
                    var m = g.metrics; int w = Mathf.CeilToInt(m.width), h = Mathf.CeilToInt(m.height);
                    var d = new Glyph1 { W = w, H = h, X = m.horizontalBearingX, Y = m.horizontalBearingY, Step = m.horizontalAdvance };
                    if (w > 0 && h > 0)
                    {
                        if (x + w + 1 > side) { x = 1; y += row + 2; row = 0; }
                        if (y + h + 1 > side) break;
                        g.glyphRect = new GlyphRect(x, y, w, h);
                        render.Invoke(null, new object[] { g, 0, GlyphRenderMode.SMOOTH, grey });
                        d.Uv = new Rect(x / (float)side, y / (float)side, w / (float)side, h / (float)side);
                        x += w + 2; row = Mathf.Max(row, h);
                    }
                    s.Of[(char)c] = d;
                }
                // white letters: the window tints them (an Alpha8 sheet would draw black)
                var a = grey.GetRawTextureData<byte>(); var px32 = new Color32[side * side]; int inked = 0;
                for (int i = 0; i < px32.Length; i++) { px32[i] = new Color32(255, 255, 255, a[i]); if (a[i] > 128) inked++; }
                UnityEngine.Object.DestroyImmediate(grey);
                if (inked < 100) throw new Exception("the letters came out empty");
                s.Tex = new Texture2D(side, side, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "TitusLettering" + px };
                s.Tex.SetPixels32(px32); s.Tex.Apply(false, true);
                return s;
            }
            finally { FontEngine.UnloadFontFace(); }
        }

        static float Width(Sheet s, string t) { float w = 0; foreach (char c in t) if (s.Of.TryGetValue(c, out var g)) w += g.Step; return w; }

        /// <summary>The text in lines no wider than width (in sheet pixels; 0: only where it breaks itself).</summary>
        static List<string> Lines(Sheet s, string t, float width)
        {
            var l = new List<string>();
            foreach (var part in t.Split('\n'))
            {
                if (width <= 0f || Width(s, part) <= width) { l.Add(part); continue; }
                string now = "";
                foreach (var word in part.Split(' '))
                {
                    string longer = now.Length == 0 ? word : now + " " + word;
                    if (now.Length > 0 && Width(s, longer) > width) { l.Add(now); now = word; } else now = longer;
                }
                l.Add(now);
            }
            return l;
        }

        static float Scale => Mathf.Max(0.01f, GUI.matrix.m00);

        /// <summary>The height a text needs at a width, in window units.</summary>
        public static float Height(string t, int size, float width)
        {
            float k = Scale; var s = Of(Mathf.Max(8, Mathf.RoundToInt(size * k)));
            return s == null ? 0f : Lines(s, t, width * k).Count * s.Line / k + 6f;
        }

        /// <summary>Draws a text in a box (window units), with a hard shadow under it so it reads on any plate.</summary>
        public static void Draw(Rect box, string t, int size, Color tint, TextAnchor at, bool wrap = false)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(t)) return;
            float k = Scale; var s = Of(Mathf.Max(8, Mathf.RoundToInt(size * k)));
            if (s == null) return;
            // (a name too long for its place is written a little smaller)
            for (int less = size - 1; !wrap && less >= 10 && Width(s, t) > box.width * k; less--) s = Of(Mathf.Max(8, Mathf.RoundToInt(less * k))) ?? s;
            var lines = Lines(s, t, wrap ? box.width * k : 0f);
            float total = lines.Count * s.Line, y = box.y * k + ((int)at < 3 ? 0f : (int)at < 6 ? (box.height * k - total) * 0.5f : box.height * k - total);
            var keep = GUI.color;
            foreach (var line in lines)
            {
                float w = Width(s, line), x = box.x * k + ((int)at % 3 == 0 ? 0f : (int)at % 3 == 1 ? (box.width * k - w) * 0.5f : box.width * k - w);
                float baseline = Mathf.Round(y + (s.Line - (s.Line - s.Up)) + (s.Line - s.Up) * 0.15f), pen = Mathf.Round(x);
                foreach (char c in line)
                {
                    if (!s.Of.TryGetValue(c, out var g)) continue;
                    if (g.W > 0)
                    {
                        var r = new Rect(Mathf.Round(pen + g.X) / k, (baseline - Mathf.Round(g.Y)) / k, g.W / k, g.H / k);
                        GUI.color = new Color(0f, 0f, 0f, 0.6f * tint.a);
                        GUI.DrawTextureWithTexCoords(new Rect(r.x + 1f / k, r.y + 1f / k, r.width, r.height), s.Tex, g.Uv);
                        GUI.color = tint;
                        GUI.DrawTextureWithTexCoords(r, s.Tex, g.Uv);
                    }
                    pen += g.Step;
                }
                y += s.Line;
            }
            GUI.color = keep;
        }
    }
}
