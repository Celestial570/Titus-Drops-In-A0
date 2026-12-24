using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The chapter skins: SM2 armour sets assembled from the player's Space Marine 2 armour-customisation models, wearing
    /// the Mark VII helmet, painted through SM2's own colour masks (_cc: red = primary, blue = secondary).
    /// </summary>
    public static class Skins
    {
        public sealed class Built { public SkinsRow Row; public GameObject Template; public Sm2Model.Stats Stats = new Sm2Model.Stats(); public int Painted, Decals; public float HelmetOnHead, ShinsOnLegs; }
        public static readonly List<Built> All = new List<Built>();
        public static string Error;
        /// <summary>Titus's own skins (his Loadout's skin row, in order after the Ultramarines).</summary>
        public static readonly SkinsRow[] Titus = Sheets.Skins.Where(r => r.ForTitus).ToArray();

        // nodes the visual needs on every skin even where no mesh is skinned to them (weapon sockets, gun pose)
        static readonly HashSet<string> KeepNodes = new HashSet<string> { "GUN_R", "GUN_L", "GUN_ANIM", "Gun_pose", "Right_hand_hold", "Left_hand_hold" };
        // SM2's decal placeholders: left/right pauldron get the chapter icon, knee decals are left off
        static readonly HashSet<string> PauldronDecal = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ch_lpd", "ch_rpd" };
        static readonly HashSet<string> OtherDecal = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ch_lgd", "ch_rgd" };

        static HashSet<string> List(string s) => new HashSet<string>((s ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.Ordinal);

        public static void Build()
        {
            foreach (var row in Titus)
            {
                var b = new Built { Row = row };
                var t0 = DateTime.Now;
                int max = (int)row.TextureMax;
                var mats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
                Material For(string tex)
                {
                    if (mats.TryGetValue(tex, out var m)) return m;
                    m = MaterialFor(row, tex, max, b);
                    mats[tex] = m;
                    return m;
                }
                int lod = Sm2Model.Detail(Sheets.Survivor[0].Lod);
                var body = Sm2Model.Build(row.Model, "*", "", max, b.Stats, out var nodes, true, List(row.Roots), For, KeepNodes, lod: lod, groupOf: TitusArmour.BaseGroups);
                var helm = Sm2Model.Build(row.HelmetModel, "*", "glass", max, b.Stats, out _, true, List(row.HelmetRoots), For, KeepNodes, lod: lod, groupOf: TitusArmour.BaseGroups);
                var helmRenderers = helm.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var bodyRenderers = body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Sm2Model.Graft(body, nodes, helm);
                // the armour follows the skeleton: helmet vertices ride the head, shin and boot vertices the legs
                nodes.TryGetValue("HEAD", out var head);
                nodes.TryGetValue("LEG1L", out var legL); nodes.TryGetValue("LEG1R", out var legR);
                b.HelmetOnHead = BoundTo(helmRenderers, body.transform, _ => true, t => head && t.IsChildOf(head));
                b.ShinsOnLegs = BoundTo(bodyRenderers, body.transform, p => p.y < 0.6f, t => (legL && t.IsChildOf(legL)) || (legR && t.IsChildOf(legR)));
                body.name = "SM2Skin_" + row.Id;
                body.transform.SetParent(Prefabs.Holder, false);
                b.Template = body;
                All.Add(b);
                Plugin.Log.LogInfo($"skin {row.Name} built from Space Marine 2 in {(DateTime.Now - t0).TotalSeconds:0.0}s: {b.Stats.Meshes} meshes, {b.Stats.Triangles} triangles, {b.Painted} textures painted, {b.Decals} chapter decals, helmet on head {b.HelmetOnHead:P0}, shins on legs {b.ShinsOnLegs:P0}" +
                    (b.Stats.Missing.Count > 0 ? "; missing: " + string.Join(", ", b.Stats.Missing.Take(4)) : ""));
            }
        }

        /// <summary>Share of the chosen vertices (model space, SM2 metres) whose strongest bone passes the test.</summary>
        static float BoundTo(SkinnedMeshRenderer[] smrs, Transform root, Func<Vector3, bool> pick, Func<Transform, bool> ok)
        {
            int n = 0, good = 0;
            foreach (var r in smrs)
            {
                var m = r.sharedMesh; if (!m) continue;
                var v = m.vertices; var w = m.boneWeights; var bones = r.bones;
                for (int i = 0; i < v.Length && i < w.Length; i++)
                {
                    if (!pick(v[i])) continue;
                    var bw = w[i];
                    int bi = bw.boneIndex0; float best = bw.weight0;
                    if (bw.weight1 > best) { best = bw.weight1; bi = bw.boneIndex1; }
                    if (bw.weight2 > best) { best = bw.weight2; bi = bw.boneIndex2; }
                    if (bw.weight3 > best) { bi = bw.boneIndex3; }
                    n++;
                    if (bi >= 0 && bi < bones.Length && bones[bi] && ok(bones[bi])) good++;
                }
            }
            return n > 0 ? (float)good / n : 0f;
        }

        static Material MaterialFor(SkinsRow row, string tex, int max, Built b)
        {
            if (OtherDecal.Contains(tex)) return null;
            if (PauldronDecal.Contains(tex))
            {
                if (row.Decal == "none" || !Pct.Exists(row.Decal)) return null;
                var m = Sm2Model.MakeMaterial(row.Id + "_decal", Pct.Load(row.Decal, max, false));
                if (!m.HasProperty("_EnableCutout")) { Plugin.Log.LogWarning("character shader has no cutout: chapter decals left off"); return null; }
                m.SetFloat("_EnableCutout", 1f);
                m.EnableKeyword("CUTOUT");
                m.color = Rgb(row.DecalTint);
                b.Decals++;
                return m;
            }
            if (!Pct.Exists(tex)) { b.Stats.Missing.Add(tex); return Sm2Model.DefaultMaterial(tex, max, b.Stats); }
            if (!Pct.Exists(tex + "_cc")) return Sm2Model.DefaultMaterial(tex, max, b.Stats);
            try
            {
                var painted = Paint(Pct.Load(tex, max, false), Pct.Load(tex + "_cc", max, true), Rgb(row.Primary), Rgb(row.Secondary));
                b.Painted++; b.Stats.Textures++;
                return Sm2Model.MakeMaterial(row.Id + "_" + tex, painted);
            }
            catch (Exception e) { b.Stats.Missing.Add(tex + ": " + e.Message); return Sm2Model.DefaultMaterial(tex, max, b.Stats); }
        }

        static Color Rgb(Vector3 v) => new Color(v.x / 255f, v.y / 255f, v.z / 255f, 1f);

        /// <summary>
        /// The texture's grey paint takes the chapter colours where the mask says: primary by its red, secondary by its blue,
        /// keeping the scratches and shading of the original (its brightness scales the new colour).
        /// </summary>
        public static Texture2D Paint(Texture2D diffuse, Texture2D mask, Color primary, Color secondary)
        {
            int w = diffuse.width, h = diffuse.height;
            var d = Readback(diffuse, w, h, false);
            var c = Readback(mask, w, h, true);
            var outPx = new Color32[d.Length];
            float pr = primary.r, pg = primary.g, pb = primary.b, sr = secondary.r, sg = secondary.g, sb = secondary.b;
            for (int i = 0; i < d.Length; i++)
            {
                float r = d[i].r / 255f, g = d[i].g / 255f, bl = d[i].b / 255f;
                float mr = c[i].r / 255f, mb = c[i].b / 255f;
                float wgt = Mathf.Min(1f, mr + mb);
                float lum = Mathf.Clamp((0.3f * r + 0.59f * g + 0.11f * bl) / 0.42f, 0f, 1.6f);
                float orr = r * (1 - wgt) + lum * (pr * mr + sr * mb);
                float og = g * (1 - wgt) + lum * (pg * mr + sg * mb);
                float ob = bl * (1 - wgt) + lum * (pb * mr + sb * mb);
                outPx[i] = new Color32((byte)(Mathf.Clamp01(orr) * 255f), (byte)(Mathf.Clamp01(og) * 255f), (byte)(Mathf.Clamp01(ob) * 255f), 255);
            }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = diffuse.name + "_painted", wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            t.SetPixels32(outPx);
            t.Apply(true);
            t.Compress(true);
            t.Apply(false, true);
            return t;
        }

        static bool? flips;
        /// <summary>CPU copy of a (block-compressed) texture: drawn into a render target, read back.</summary>
        internal static Color32[] Readback(Texture src, int w, int h, bool linear)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32(); UnityEngine.Object.Destroy(t);
            if (Flips()) Flip(px, w, h);
            return px;
        }

        /// <summary>Whether a blit + read back turns the picture upside down on this graphics API (checked once).</summary>
        internal static bool Flips()
        {
            if (flips.HasValue) return flips.Value;
            flips = false;
            var probe = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = i < 8 ? new Color32(255, 0, 0, 255) : new Color32(0, 0, 255, 255); // bottom rows red
            probe.SetPixels32(px); probe.Apply(false);
            var rt = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(probe, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            t.ReadPixels(new Rect(0, 0, 4, 4), 0, 0); t.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var back = t.GetPixels32();
            flips = back[0].b > back[0].r;
            UnityEngine.Object.Destroy(t); UnityEngine.Object.Destroy(probe);
            Plugin.Log.LogInfo("texture read back " + (flips.Value ? "flips rows (corrected)" : "keeps rows"));
            return flips.Value;
        }

        static void Flip(Color32[] px, int w, int h)
        {
            var tmp = new Color32[w];
            for (int y = 0; y < h / 2; y++)
            {
                Array.Copy(px, y * w, tmp, 0, w);
                Array.Copy(px, (h - 1 - y) * w, px, y * w, w);
                Array.Copy(tmp, 0, px, (h - 1 - y) * w, w);
            }
        }
    }
}
