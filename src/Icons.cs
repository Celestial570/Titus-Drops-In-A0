using System.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Portraits, from the games' own pictures or photographed from the models; skill icons and emblems.</summary>
    public static class Icons
    {
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

        public static Texture2D Portrait(Color tint) => Draw(tint, 256, true);

        /// <summary>
        /// A portrait photographed from a unit's own model as it stands (its rest pose), from the waist up and a little to one side: for those
        /// whose picture in Space Marine 2 is only a thumbnail. Null if nothing came out.
        /// </summary>
        public static Texture2D Photo(Transform model, string name, bool honoured)
        {
            const int layer = 31, size = 512;
            var made = new List<GameObject>(); RenderTexture rt = null; Texture2D shot = null;
            try
            {
                var set = new GameObject("TitusPortrait"); made.Add(set);
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
                    if (!mesh || !r.enabled) continue;
                    var go = new GameObject(r.name) { layer = layer };
                    go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation); go.transform.localScale = r.transform.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
                    go.transform.SetParent(set.transform, true);
                }
                set.transform.SetPositionAndRotation(new Vector3(0f, -8000f, 0f), Quaternion.Euler(0f, 155f, 0f));
                var all = set.GetComponentsInChildren<Renderer>(); if (all.Length == 0) return null;
                var box = all[0].bounds; foreach (var r in all) box.Encapsulate(r.bounds);
                Light Lamp(float pitch, float yaw, float power, Color c)
                {
                    var go = new GameObject("TitusPortraitLight"); made.Add(go);
                    var l = go.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = power; l.color = c; l.cullingMask = 1 << layer;
                    go.transform.rotation = Quaternion.Euler(pitch, yaw, 0f); return l;
                }
                Lamp(35f, -30f, 1.5f, new Color(1f, 0.95f, 0.86f)); Lamp(10f, 50f, 0.7f, new Color(0.7f, 0.8f, 1f));
                var camGo = new GameObject("TitusPortraitCam"); made.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false; cam.cullingMask = 1 << layer; cam.clearFlags = CameraClearFlags.SolidColor; cam.fieldOfView = 24f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 200f;
                float tall = box.size.y * 0.78f; var focus = new Vector3(box.center.x, box.max.y - tall * 0.5f, box.center.z);
                cam.transform.position = focus + new Vector3(0f, tall * 0.12f, -tall * 0.55f / Mathf.Tan(12f * Mathf.Deg2Rad) - box.extents.z);
                cam.transform.LookAt(focus);
                rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); cam.targetTexture = rt;
                shot = new Texture2D(size, size, TextureFormat.RGBA32, false);
                Color32[] On(Color bg)
                {
                    cam.backgroundColor = bg; cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt; shot.ReadPixels(new Rect(0, 0, size, size), 0, 0); RenderTexture.active = prev;
                    return shot.GetPixels32();
                }
                // on black and on white: where the two differ is background
                Color32[] dark = On(Color.black), pale = On(Color.white); var px = new Color32[size * size]; int drawn = 0;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    int i = y * size + x; var d = dark[i]; int a = 255 - Mathf.Clamp(pale[i].g - d.g, 0, 255); if (a > 128) drawn++;
                    byte Full(byte v) => (byte)Mathf.Min(255, v * 255 / Mathf.Max(1, a));
                    px[(size - 1 - y) * size + x] = new Color32(Full(d.r), Full(d.g), Full(d.b), (byte)a);
                }
                if (drawn < size * size / 50) { Plugin.Log.LogWarning($"portrait of {name}: nothing drawn"); return null; }
                return Framed(px, size, size, name, 0.86f, 1.2f, honoured);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"portrait of {name}: {e.Message}"); return null; }
            finally
            {
                if (rt) RenderTexture.ReleaseTemporary(rt);
                if (shot) UnityEngine.Object.Destroy(shot);
                foreach (var go in made) if (go) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// A character's picture as a portrait: cut to what is drawn in it (head and shoulders of a tall one), lit up, on a dark blue field
        /// with a brass frame. SM2's pictures are small, dark figures on nothing, lost at the size of a menu's buttons.
        /// </summary>
        /// <param name="src">pixels, top row first</param>
        /// <param name="honoured">on gold instead of blue (the Venerable Dreadnought, told from his brother at a glance)</param>
        public static Texture2D Framed(Color32[] src, int w, int h, string name, float zoom = 1f, float gamma = 0.72f, bool honoured = false)
        {
            const int size = 192, edge = 6;
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                if (src[y * w + x].a > 40) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            if (x1 <= x0 || y1 <= y0) { x0 = y0 = 0; x1 = w - 1; y1 = h - 1; }
            // a square from the top of the head down, as wide as the figure
            float side = Mathf.Min(Mathf.Max(x1 - x0 + 1, (y1 - y0 + 1) * 0.7f), Mathf.Max(x1 - x0 + 1, y1 - y0 + 1)) * 1.04f * zoom, cx = (x0 + x1) * 0.5f, top = y0 - side * 0.03f;
            Color At(float fx, float fy)
            {
                int ax = Mathf.FloorToInt(fx), ay = Mathf.FloorToInt(fy); float tx = fx - ax, ty = fy - ay; Color sum = Color.clear;
                for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++)
                {
                    int px = ax + i, py = ay + j; if (px < 0 || py < 0 || px >= w || py >= h) continue;
                    Color c = src[py * w + px]; float k = (i == 0 ? 1f - tx : tx) * (j == 0 ? 1f - ty : ty) * c.a;
                    sum.r += c.r * k; sum.g += c.g * k; sum.b += c.b * k; sum.a += k;
                }
                if (sum.a > 1e-4f) { sum.r /= sum.a; sum.g /= sum.a; sum.b /= sum.a; }
                return sum;
            }
            var outPx = new Color32[size * size]; float step = side / size;
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;   // v: 1 at the top
                float glow = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + (v - 0.15f) * (v - 0.15f)) * 0.85f);
                Color c = honoured ? Color.Lerp(new Color(0.09f, 0.05f, 0.02f), new Color(0.72f, 0.52f, 0.2f), glow * glow) : Color.Lerp(new Color(0.03f, 0.05f, 0.11f), new Color(0.24f, 0.36f, 0.62f), glow * glow);
                // (four samples where the picture is shrunk)
                Color a = Color.clear; float sx = cx - side * 0.5f + x * step, sy = top + (size - 1 - y) * step;
                for (int q = 0; q < 4; q++) { var p = At(sx + (q % 2 + 0.5f) * step * 0.5f, sy + (q / 2 + 0.5f) * step * 0.5f); a.r += p.r * p.a; a.g += p.g * p.a; a.b += p.b * p.a; a.a += p.a; }
                if (a.a > 1e-3f) { a.r /= a.a; a.g /= a.a; a.b /= a.a; a.a *= 0.25f; }
                Color lit = new Color(Mathf.Pow(a.r, gamma) * 1.06f, Mathf.Pow(a.g, gamma) * 1.06f, Mathf.Pow(a.b, gamma) * 1.06f);
                c = Color.Lerp(c, lit, a.a);
                int e = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));
                if (e < edge)
                {
                    float shade = (x < edge && x <= y ? 1.15f : y >= size - edge ? 1.25f : 0.8f) * (e == 0 || e == edge - 1 ? 0.45f : 1f);
                    c = new Color(0.72f * shade, 0.57f * shade, 0.27f * shade);
                }
                c.a = 1f; outPx[y * size + x] = c;
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name };
            tex.SetPixels32(outPx); tex.Apply(false, false);
            Made.Add(("portrait " + name, tex));
            return tex;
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
            using var lap = Lap.Of("portraits");
            string f = row.Faction.Split(',')[0].Trim();
            // the Dreadnoughts: Space Marine 2's own picture of theirs, until they are built and photographed (Dreadnought.Build)
            if (f == "imperium") return Allies.Portrait(DreadnoughtArt, row.Id, row.Name) ?? Portrait(c);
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
