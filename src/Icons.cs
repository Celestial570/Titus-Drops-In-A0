using System.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Portraits rendered from the SM2 models; skill icons drawn in code.</summary>
    public static class Icons
    {
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

        public static Texture2D Portrait(Color tint) => Draw(tint, 256, true);

        /// <summary>Renders an SM2 model head-and-shoulders into a texture (null if the render came out blank).</summary>
        public static Texture2D Render(GameObject template, float focusHeight, float distance, Color bg)
        {
            GameObject inst = null, camGo = null, lightGo = null; RenderTexture rt = null;
            try
            {
                const int layer = 31, size = 256;
                inst = UnityEngine.Object.Instantiate(template);
                inst.SetActive(true);
                inst.transform.position = new Vector3(0, -8000, 0);
                inst.transform.rotation = Quaternion.Euler(0, 160, 0);
                foreach (var t in inst.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                camGo = new GameObject("TitusPortraitCam");
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false; cam.cullingMask = 1 << layer; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = bg;
                cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 100f;
                Vector3 focus = inst.transform.position + Vector3.up * focusHeight;
                cam.transform.position = focus + new Vector3(0, 0.15f, -distance);
                cam.transform.LookAt(focus);
                lightGo = new GameObject("TitusPortraitLight");
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional; light.intensity = 1.4f; light.cullingMask = 1 << layer;
                light.transform.rotation = Quaternion.Euler(30, -25, 0);
                rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
                RenderTexture.active = prev;
                var px = tex.GetPixels32(); int differ = 0;
                for (int i = 0; i < px.Length; i += 17) if (Math.Abs(px[i].r - px[0].r) + Math.Abs(px[i].g - px[0].g) + Math.Abs(px[i].b - px[0].b) > 24) differ++;
                if (differ < 40) { UnityEngine.Object.Destroy(tex); return null; }
                return tex;
            }
            catch (Exception e) { Plugin.Log.LogWarning("portrait render: " + e.Message); return null; }
            finally
            {
                if (rt) RenderTexture.ReleaseTemporary(rt);
                if (inst) UnityEngine.Object.Destroy(inst);
                if (camGo) UnityEngine.Object.Destroy(camGo);
                if (lightGo) UnityEngine.Object.Destroy(lightGo);
            }
        }

        public static Sprite Skill(Vector3 rgb)
        {
            string key = rgb.ToString("F2");
            if (sprites.TryGetValue(key, out var s)) return s;
            var tex = Draw(new Color(rgb.x, rgb.y, rgb.z), 128, false);
            s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            sprites[key] = s;
            return s;
        }

        /// <summary>An emblem's pixels (top row first) from the player's own games: a Space Marine 2 UI texture, or a Dawn of War II .dds.</summary>
        static Color32[] Art(string path, out int w, out int h) =>
            path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? Dow2Unit.UiPixels(path, out w, out h) : Pct.UiPixels(path, out w, out h);

        /// <summary>A faction's emblem on a tile (an enemy's or a machine's portrait); a plain tile when the art can't be read.</summary>
        public static Texture2D EmblemTile(string art, Color c, float fill)
        {
            if (string.IsNullOrEmpty(art) || art == "none") return null;
            string key = "tile " + art + c;
            if (sprites.TryGetValue(key, out var s) && s) return s.texture;
            try
            {
                var tex = Emblem(c, Art(art, out int w, out int h), w, h, 0f, fill);
                tex.name = "TitusTile " + art.Substring(art.LastIndexOf('/') + 1);
                sprites[key] = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                Made.Add(("tile " + art.Substring(art.LastIndexOf('/') + 1), tex));
                return tex;
            }
            catch (Exception e) { Plugin.Log.LogWarning("emblem " + art + ": " + e.Message); return null; }
        }

        const string DreadnoughtArt = "textures/ui/research_center/itm_dreadnought";
        /// <summary>An enemy's portrait: the emblem of its (first) faction's artifact on its own colour.</summary>
        public static Texture2D FactionPortrait(EnemiesRow row, Color c)
        {
            string f = row.Faction.Split(',')[0].Trim();
            // the Dreadnoughts: Space Marine 2's own picture of theirs, the Venerable's on his gold
            if (f == "imperium")
                return (row.Id == "DREADNOUGHT" ? Allies.Portrait(DreadnoughtArt, row.Id, row.Name) : EmblemTile(DreadnoughtArt, c, 0.92f)) ?? Portrait(c);
            var a = Sheets.Artifacts.FirstOrDefault(x => x.Controls == f);
            return (a != null ? EmblemTile(a.Emblem, c, 0.8f) : null) ?? Portrait(c);
        }

        /// <summary>
        /// Artifact icon: its faction's own emblem in bone on a round tile of its colour; greyed when deselected. Claw slashes when the
        /// emblem can't be read (Dawn of War II not installed).
        /// </summary>
        public static Sprite Artifact(ArtifactsRow row, bool selected)
        {
            const int size = 128;
            var c = new Color(row.Color.x, row.Color.y, row.Color.z);
            Color32[] art = null; int aw = 0, ah = 0;
            if (row.Emblem != "none")
                try { art = Art(row.Emblem, out aw, out ah); }
                catch (Exception e) { Plugin.Log.LogWarning("artifact emblem " + row.Emblem + ": " + e.Message); }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            Color bone = new Color(0.93f, 0.88f, 0.76f);
            float k = art != null ? Mathf.Max(aw, ah) / (2f * 0.62f) : 1f;   // emblem pixels per tile unit (it spans 62% of the disc)
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2 - 1, v = (y + 0.5f) / size * 2 - 1;
                    float r = Mathf.Sqrt(u * u + v * v);
                    Color col = r > 0.92f ? new Color(0, 0, 0, 0) : Color.Lerp(c * 0.85f, c * 0.3f, Mathf.Clamp01(r));
                    if (r <= 0.92f) col.a = 1f;
                    if (r > 0.84f && r <= 0.92f) col = bone * 0.9f;
                    if (r < 0.84f && art != null)
                    {
                        // averaged over this tile pixel's share of the emblem
                        float cx = u * k + aw * 0.5f, cy = ah * 0.5f - v * k, half = k / size;
                        float sum = 0f; int n = 0;
                        for (int sy = Mathf.FloorToInt(cy - half); sy <= Mathf.FloorToInt(cy + half); sy++)
                            for (int sx = Mathf.FloorToInt(cx - half); sx <= Mathf.FloorToInt(cx + half); sx++)
                            { n++; if (sx >= 0 && sy >= 0 && sx < aw && sy < ah) sum += art[sy * aw + sx].a / 255f; }
                        if (n > 0) { float al = col.a; col = Color.Lerp(col, bone, sum / n); col.a = al; }
                    }
                    else if (r < 0.84f)
                        for (int i = -1; i <= 1; i++)
                        {
                            // three diagonal claw marks, thick in the middle and tapering to points
                            float w = 0.075f * Mathf.Clamp01(1f - Mathf.Abs(v) / 0.72f);
                            if (Mathf.Abs(u - v * 0.55f - i * 0.34f) < w) col = bone;
                        }
                    if (!selected && col.a > 0f) { float g = col.grayscale * 0.55f; col = new Color(g, g, g, 1f); }
                    px[y * size + x] = col;
                }
            tex.SetPixels32(px); tex.Apply();
            if (selected) Made.Add(("artifact " + row.Id, tex));
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        public static Sprite SkinIcon(Color c, string insignia)
        {
            Texture2D tex = null;
            if (!string.IsNullOrEmpty(insignia) && insignia != "none")
            {
                try { var px = Pct.UiPixels(insignia, out int w, out int h); tex = Emblem(c, px, w, h, 0f, 0.74f); insigniaMade.Add(insignia); }
                catch (Exception e) { Plugin.Log.LogWarning("skin insignia " + insignia + ": " + e.Message); }
            }
            if (!tex) tex = Draw(c, 128, true);
            string label = "skin " + (insignia ?? "none").Substring((insignia ?? "none").LastIndexOf('/') + 1);
            if (!Made.Any(m => m.name == label)) Made.Add((label, tex));   // each skin's icon is made for the survivor and its lobby display
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        /// <summary>Test mode: how many skill logos and skin insignia came from SM2 art, and every icon made (saved for a look).</summary>
        public static int Logos;
        static readonly HashSet<string> insigniaMade = new HashSet<string>();
        /// <summary>Test mode: distinct legion insignia drawn on skin icons.</summary>
        public static int Insignias => insigniaMade.Count;
        public static readonly List<(string name, Texture2D tex)> Made = new List<(string, Texture2D)>();

        /// <summary>A skill's logo: its SM2 UI art (weapon silhouette, ability or challenge icon) on a tile of the skill's colour.</summary>
        public static Sprite SkillLogo(SkillsRow row)
        {
            if (sprites.TryGetValue("logo " + row.Id, out var s)) return s;
            Texture2D tex = null;
            if (!string.IsNullOrEmpty(row.IconArt) && row.IconArt != "none")
            {
                try { var px = Pct.UiPixels(row.IconArt, out int w, out int h); tex = Emblem(new Color(row.Icon.x, row.Icon.y, row.Icon.z), px, w, h, row.IconTilt, 0.8f); Logos++; }
                catch (Exception e) { Plugin.Log.LogWarning("skill logo " + row.Id + ": " + e.Message); }
            }
            if (!tex) return Skill(row.Icon);
            Made.Add(("skill " + row.Id, tex));
            s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            sprites["logo " + row.Id] = s;
            return s;
        }

        /// <summary>
        /// The emblem (pixels top row first) laid on a heraldic tile: the tile's colour darkening to the edge, a gold border, a soft
        /// shadow under the emblem. tilt = degrees the emblem is turned (long weapons lie diagonally); fill = share of the tile it spans.
        /// </summary>
        internal static Texture2D Emblem(Color c, Color32[] src, int sw, int sh, float tilt, float fill)
        {
            const int size = 128;
            var bg = Draw(c, size, false);
            var px = bg.GetPixels32();
            UnityEngine.Object.Destroy(bg);
            float a = tilt * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            // the emblem's size in tile units (-1..1): its turned box spans 2 * fill
            float ew = sw, eh = sh, bw = Mathf.Abs(ew * ca) + Mathf.Abs(eh * sa), bh = Mathf.Abs(ew * sa) + Mathf.Abs(eh * ca);
            float k = 2f * fill / Mathf.Max(bw, bh); ew *= k; eh *= k;
            Color Sample(float u, float v)
            {
                // turn back into the emblem's own frame
                float ru = u * ca + v * sa, rv = -u * sa + v * ca;
                float fx = (ru / ew + 0.5f) * sw - 0.5f, fy = (0.5f - rv / eh) * sh - 0.5f;   // source rows run top first
                if (fx < -1 || fy < -1 || fx > sw || fy > sh) return Color.clear;
                int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy); float tx = fx - x0, ty = fy - y0;
                Color P(int x, int y) => x < 0 || y < 0 || x >= sw || y >= sh ? Color.clear : (Color)src[y * sw + x];
                return Color.Lerp(Color.Lerp(P(x0, y0), P(x0 + 1, y0), tx), Color.Lerp(P(x0, y0 + 1), P(x0 + 1, y0 + 1), tx), ty);
            }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2 - 1, v = (y + 0.5f) / size * 2 - 1;
                    Color col = px[y * size + x];
                    float shadow = Sample(u - 0.035f, v + 0.035f).a;
                    col = Color.Lerp(col, new Color(0, 0, 0, 1), shadow * 0.55f);
                    var e = Sample(u, v);
                    col = Color.Lerp(col, new Color(e.r, e.g, e.b, 1f), e.a);
                    col.a = 1f;
                    px[y * size + x] = col;
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TitusLogo" };
            tex.SetPixels32(px); tex.Apply();
            return tex;
        }

        /// <summary>A plain heraldic tile: the colour, darker toward the edge, with an inner border.</summary>
        static Texture2D Draw(Color c, int size, bool aquila)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2 - 1, v = (y + 0.5f) / size * 2 - 1;
                    float r = Mathf.Sqrt(u * u + v * v);
                    Color col = Color.Lerp(c * 1.25f, c * 0.45f, Mathf.Clamp01(r * 0.8f));
                    float edge = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v));
                    if (edge > 0.86f && edge < 0.92f) col = Color.Lerp(col, new Color(0.95f, 0.85f, 0.55f), 0.8f);
                    if (aquila)
                    {
                        // a stylised two-winged mark: wings from the centre, head on top
                        float wing = Mathf.Abs(u) < 0.75f && v > -0.15f && v < 0.15f + Mathf.Abs(u) * 0.35f && v > Mathf.Abs(u) * 0.25f - 0.12f ? 1 : 0;
                        float head = (u * u + (v - 0.35f) * (v - 0.35f)) < 0.02f ? 1 : 0;
                        if (wing + head > 0) col = Color.Lerp(col, new Color(0.95f, 0.85f, 0.55f), 0.85f);
                    }
                    col.a = 1f;
                    px[y * size + x] = col;
                }
            tex.SetPixels32(px); tex.Apply();
            return tex;
        }
    }
}
