using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Turns the Ultramarines blue of a texture into another chapter's colour (Customize Titus: his own pieces on a chapter skin).</summary>
    public static class SquadPaint
    {
        /// <summary>
        /// The armour's blue (the Ultramarines paint: blue well above red and green) takes the chapter colour at the paint's own
        /// brightness, so its scratches and shading stay; gold, steel, cloth and skin are left as they are.
        /// </summary>
        internal static (Material, float, Color) Repaint(Material orig, Color primary, float refV)
        {
            var tex = orig.mainTexture as Texture2D;
            if (!tex) return (orig, 0f, Color.black);
            int w = tex.width, h = tex.height;
            var px = Skins.Readback(tex, w, h, false);
            var outPx = new Color32[px.Length];
            int hit = 0; float mr = 0, mg = 0, mb = 0;
            for (int i = 0; i < px.Length; i++)
            {
                float r = px[i].r / 255f, g = px[i].g / 255f, b = px[i].b / 255f;
                float blue = b > 0.001f ? (b - Mathf.Max(r, g)) / b : 0f;
                float wgt = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.26f, blue)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.14f, b));
                if (wgt <= 0.001f) { outPx[i] = px[i]; continue; }
                float k = Mathf.Clamp(b / refV, 0f, 1.6f);
                float nr = primary.r * k, ng = primary.g * k, nb = primary.b * k;
                float orr = r + (nr - r) * wgt, og = g + (ng - g) * wgt, ob = b + (nb - b) * wgt;
                outPx[i] = new Color32((byte)(Mathf.Clamp01(orr) * 255f), (byte)(Mathf.Clamp01(og) * 255f), (byte)(Mathf.Clamp01(ob) * 255f), px[i].a);
                if (wgt > 0.5f) { hit++; mr += orr; mg += og; mb += ob; }
            }
            float sh = (float)hit / Mathf.Max(1, px.Length);
            if (sh < 0.01f) return (orig, sh, Color.black);   // nothing blue worth repainting: keep the original
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = tex.name + "_chapter", wrapMode = tex.wrapMode, anisoLevel = 4 };
            t.SetPixels32(outPx);
            t.Apply(true);
            t.Compress(true);
            t.Apply(false, true);
            var m = new Material(orig) { name = orig.name + "_chapter", mainTexture = t };
            return (m, sh, new Color(mr / hit, mg / hit, mb / hit));
        }
    }
}
