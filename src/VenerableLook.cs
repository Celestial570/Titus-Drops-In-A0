using System;
using System.Collections.Generic;
using System.Linq;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The Venerable Dreadnought's look, on SM2's own Dreadnought model (so every SM2 Dreadnought clip still fits):
    /// - its paint aged and honoured: the Ultramarines blue deepened, the gold of its trim enriched, its bare steel warmed to
    ///   bronze (a hull kept for centuries by the Chapter's Techmarines: old, but cared for);
    /// - SM2's own honours hung on its sarcophagus, riding its torso: purity seals (eagle and skull) lying on its front plate, an
    ///   Imperial aquila crest standing on its top, and the banner of Ultramar raised behind it as its battle honour.
    /// It is built bulkier by its enemies-sheet row (scale 0.9 against the Dreadnought's 0.82).
    /// </summary>
    public static class VenerableLook
    {
        public static int Repainted, Props;

        public static void Apply(GameObject bodyPrefab, Sm2Model.Stats stats)
        {
            var model = bodyPrefab.GetComponent<ModelLocator>()?.modelTransform;
            if (!model) return;
            var cm = model.GetComponent<CharacterModel>();
            try { Repaint(model, cm); } catch (Exception e) { Plugin.Log.LogWarning("Venerable paint: " + e.Message); }
            try { Honours(model, cm, stats); } catch (Exception e) { Plugin.Log.LogWarning("Venerable honours: " + e.Message); }
            Plugin.Log.LogInfo($"Venerable Dreadnought look: {Repainted} textures aged and gilded, {Props} honours hung");
        }

        // ------------------------------------------------------------------ paint
        static void Repaint(Transform model, CharacterModel cm)
        {
            var made = new Dictionary<Material, Material>();
            Material Swap(Material m)
            {
                if (!m) return m;
                if (made.TryGetValue(m, out var n)) return n;
                made[m] = n = Gild(m);
                return n;
            }
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = Swap(mats[i]);
                r.sharedMaterials = mats;
            }
            if (cm && cm.baseRendererInfos != null)
            {
                var infos = cm.baseRendererInfos;
                for (int i = 0; i < infos.Length; i++) infos[i].defaultMaterial = Swap(infos[i].defaultMaterial);
                cm.baseRendererInfos = infos;
            }
        }

        /// <summary>
        /// Blue (Ultramarines paint): deepened and a touch greyed with age. Gold (warm, saturated): richer and brighter. Bare steel
        /// (grey, mid to bright): a third of the way to bronze. The paint's own shading and wear stay in every case.
        /// </summary>
        static Material Gild(Material orig)
        {
            var tex = orig.mainTexture as Texture2D;
            if (!tex) return orig;
            int w = tex.width, h = tex.height;
            var px = Skins.Readback(tex, w, h, false);
            int changed = 0;
            for (int i = 0; i < px.Length; i++)
            {
                float r = px[i].r / 255f, g = px[i].g / 255f, b = px[i].b / 255f;
                float mx = Mathf.Max(r, Mathf.Max(g, b)), mn = Mathf.Min(r, Mathf.Min(g, b)), sat = mx > 1e-3f ? (mx - mn) / mx : 0f, lum = 0.299f * r + 0.587f * g + 0.114f * b;
                float nr = r, ng = g, nb = b;
                float blue = b > 0.001f ? (b - Mathf.Max(r, g)) / b : 0f;
                float warm = r > 0.001f ? (r - b) / r : 0f;
                if (blue > 0.12f && b > 0.06f)
                {
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.3f, blue));
                    float dr = r * 0.78f, dg = g * 0.8f, db = b * 0.84f, grey = (dr + dg + db) / 3f;
                    nr = Mathf.Lerp(r, Mathf.Lerp(dr, grey, 0.12f), k); ng = Mathf.Lerp(g, Mathf.Lerp(dg, grey, 0.12f), k); nb = Mathf.Lerp(b, Mathf.Lerp(db, grey, 0.12f), k);
                }
                else if (warm > 0.3f && r > 0.25f && r >= g && g > b)
                {
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.55f, warm));
                    float v = Mathf.Min(1.25f, lum * 1.35f);
                    nr = Mathf.Lerp(r, 1.0f * v, k); ng = Mathf.Lerp(g, 0.8f * v, k); nb = Mathf.Lerp(b, 0.36f * v, k);
                }
                else if (sat < 0.12f && lum > 0.28f && lum < 0.9f)
                {
                    float k = 0.33f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.45f, lum));
                    float v = lum * 1.25f;
                    nr = Mathf.Lerp(r, 0.74f * v, k); ng = Mathf.Lerp(g, 0.52f * v, k); nb = Mathf.Lerp(b, 0.3f * v, k);
                }
                else continue;
                px[i] = new Color32((byte)(Mathf.Clamp01(nr) * 255f), (byte)(Mathf.Clamp01(ng) * 255f), (byte)(Mathf.Clamp01(nb) * 255f), px[i].a);
                changed++;
            }
            if (changed < px.Length / 100) return orig;   // nothing of the hull's paint in it (a decal, a glow map)
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = tex.name + "_venerable", wrapMode = tex.wrapMode, anisoLevel = 4 };
            t.SetPixels32(px); t.Apply(true); t.Compress(true); t.Apply(false, true);
            Repainted++;
            return new Material(orig) { name = orig.name + "_venerable", mainTexture = t };
        }

        // ------------------------------------------------------------------ honours
        static void Honours(Transform model, CharacterModel cm, Sm2Model.Stats stats)
        {
            var torso = TitusVisual.FindDeep(model, "BACKup") ?? TitusVisual.FindDeep(model, "BACKmiddle");
            if (!torso) { Plugin.Log.LogWarning("Venerable honours: no torso bone"); return; }
            // the hull itself, as the triangles that follow the torso: its back and top, and its front plate at any point (Front)
            Vector3 c = model.InverseTransformPoint(torso.position);
            float back = c.z - 0.6f, top = c.y + 0.4f, scale = Mathf.Max(0.1f, model.lossyScale.y);
            float m = 1f / scale;   // metres in the model's space
            var hull = new List<Vector3>();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; if (!mesh) continue;
                var bones = smr.bones; var binds = mesh.bindposes; var bw = mesh.boneWeights; var vs = mesh.vertices;
                if (bw.Length != vs.Length || binds.Length != bones.Length) continue;
                var toModel = new Matrix4x4[bones.Length]; var rides = new bool[bones.Length];
                for (int i = 0; i < bones.Length; i++) { if (!bones[i]) continue; toModel[i] = model.worldToLocalMatrix * bones[i].localToWorldMatrix * binds[i]; rides[i] = bones[i] == torso; }
                var tris = mesh.triangles;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    if (!rides[bw[tris[t]].boneIndex0] || !rides[bw[tris[t + 1]].boneIndex0] || !rides[bw[tris[t + 2]].boneIndex0]) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = tris[t + k]; var v = toModel[bw[vi].boneIndex0].MultiplyPoint3x4(vs[vi]); hull.Add(v);
                        if (Mathf.Abs(v.x - c.x) > 0.45f * m || Mathf.Abs(v.y - c.y) > 0.6f * m) continue;
                        back = Mathf.Min(back, v.z); top = Mathf.Max(top, v.y);
                    }
                }
            }
            // the hull's outermost point on the line through p along axis (2: from the front; 1: from above); NaN where there is none
            float Outer(float u, float v, int axis)
            {
                float best = float.NaN; int o = axis == 2 ? 1 : 2;
                for (int i = 0; i + 2 < hull.Count; i += 3)
                {
                    Vector3 A = hull[i], B = hull[i + 1], C = hull[i + 2];
                    float d = (B[o] - C[o]) * (A.x - C.x) + (C.x - B.x) * (A[o] - C[o]); if (Mathf.Abs(d) < 1e-9f) continue;
                    float wa = ((B[o] - C[o]) * (u - C.x) + (C.x - B.x) * (v - C[o])) / d, wb = ((C[o] - A[o]) * (u - C.x) + (A.x - C.x) * (v - C[o])) / d, wc = 1f - wa - wb;
                    if (wa < 0f || wb < 0f || wc < 0f) continue;
                    float at = wa * A[axis] + wb * B[axis] + wc * C[axis];
                    if (float.IsNaN(best) || at > best) best = at;
                }
                return best;
            }
            var added = new List<Renderer>();
            void Hang(string tpl, Vector3 local, float size, bool byHeight, float yaw, string name, float pitch = 0f)
            {
                try
                {
                    var go = DropPod.BuildProp(tpl, 512, stats, name);
                    var rs = go.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) { UnityEngine.Object.DestroyImmediate(go); return; }
                    // its size from the meshes themselves (a prefab's renderer bounds can be empty while inactive)
                    bool any = false; var b = new Bounds();
                    foreach (var r in rs)
                    {
                        Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                        if (!mesh) continue;
                        var mb = mesh.bounds; var toGo = go.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                        for (int k = 0; k < 8; k++)
                        {
                            var p = toGo.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                            if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                        }
                    }
                    if (!any) { UnityEngine.Object.DestroyImmediate(go); return; }
                    float have = byHeight ? b.size.y : Mathf.Max(b.size.x, b.size.z);
                    float s = have > 1e-4f ? size / have : 1f;
                    go.transform.SetParent(model, false);
                    go.transform.localRotation = Quaternion.Euler(pitch, yaw, 0f);
                    go.transform.localScale = Vector3.one * (s / scale);
                    // placed by its bounds' centre (props are not modelled about their middle)
                    go.transform.localPosition = local - go.transform.localRotation * (b.center * (s / scale));
                    go.transform.SetParent(torso, true);   // rides the torso: it turns, bows and rocks with it
                    added.AddRange(rs); Props++;
                }
                catch (Exception e) { Plugin.Log.LogWarning("Venerable honour " + tpl + ": " + e.Message); }
            }
            // a seal lies on the front plate and leans with it: its line from top to bottom rests on the plate's outermost points
            void Seal(string tpl, float x, float y, float size, string name)
            {
                float h = size * m, z0 = Outer(x, y + h / 2, 2), z1 = Outer(x, y - h / 2, 2);
                if (float.IsNaN(z0) && float.IsNaN(z1)) { Plugin.Log.LogWarning("Venerable honours: no hull under " + name); return; }
                if (float.IsNaN(z0)) z0 = z1; if (float.IsNaN(z1)) z1 = z0;
                float lift = 0f;
                for (int i = 1; i < 8; i++) { float f = i / 8f, z = Outer(x, y + h / 2 - h * f, 2); if (!float.IsNaN(z)) lift = Mathf.Max(lift, z - Mathf.Lerp(z0, z1, f)); }
                Hang(tpl, new Vector3(x, y, (z0 + z1) / 2 + lift + 0.02f * m), size, true, 0f, name, Mathf.Atan2(z0 - z1, h) * Mathf.Rad2Deg);
            }
            Seal("wpn_purity_seal_eagle_01", c.x - 0.28f * m, c.y - 0.05f * m, 0.55f, "VenSealEagle");
            Seal("wpn_purity_seal_skull_01", c.x + 0.28f * m, c.y - 0.12f * m, 0.5f, "VenSealSkull");
            // the crest stands on the hull's top, just ahead of the banner (0.95 m wide: about 0.5 m high)
            float ridge = Outer(c.x, c.z, 1);
            if (!float.IsNaN(ridge)) Hang("refrt_imp_aquila_01", new Vector3(c.x, ridge + 0.22f * m, c.z), 0.95f, false, 0f, "VenAquila");
            Hang("banner_ultramar", new Vector3(c.x, top + 0.9f * m, back - 0.15f * m), 2.6f, true, 180f, "VenBanner");
            Plugin.Log.LogInfo($"Venerable honours: torso {c}, hull {hull.Count / 3} triangles, top {top:0.00}, back {back:0.00}, ridge {ridge:0.00}, scale {scale:0.00}");
            if (cm && added.Count > 0)
            {
                var infos = (cm.baseRendererInfos ?? new CharacterModel.RendererInfo[0]).ToList();
                foreach (var r in added) infos.Add(new CharacterModel.RendererInfo { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, ignoreOverlays = true });
                cm.baseRendererInfos = infos.ToArray();
            }
        }
    }
}
