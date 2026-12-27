using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace TitusDropsIn
{
    /// <summary>Builds a Unity skinned model from a Space Marine 2 .tpl read from the player's install.</summary>
    public static class Sm2Model
    {
        public sealed class Stats { public int Meshes, Triangles, Textures, Normals, Glows, Shared; public List<string> Missing = new List<string>(); }
        public static Material Template;
        static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

        static bool IsLodOrHelper(string n) => IsHelper(n) || LodRx.IsMatch(n);
        static bool IsHelper(string n) =>
            n.Length == 0 || n.EndsWith("_cdt", StringComparison.OrdinalIgnoreCase) || n.IndexOf("_SIM", StringComparison.OrdinalIgnoreCase) >= 0;
        // SM2 keeps each part at up to six detail levels: "part" (LOD0), "part_LOD1" .. "part_LOD5", each about half the triangles of
        // the one before; some weapons name them "part_LOD1_$p0" or "part_lod1"
        static readonly System.Text.RegularExpressions.Regex LodRx = new System.Text.RegularExpressions.Regex(@"^(.*)_LOD(\d)(_\$p\d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static (string part, int level) LodOf(string n)
        {
            var m = LodRx.Match(n);
            return m.Success ? (m.Groups[1].Value + m.Groups[3].Value, m.Groups[2].Value[0] - '0') : (n, 0);
        }

        /// <summary>The detail level a sheet asks for, moved by the player's "Model detail" setting (High = SM2's full models).</summary>
        public static int Detail(float sheetLod)
        {
            var d = Plugin.CfgDetail != null ? Plugin.CfgDetail.Value : DetailSetting.Balanced;
            int lod = d == DetailSetting.High ? 0 : (int)sheetLod + (d == DetailSetting.Fast ? 1 : 0);
            return Mathf.Clamp(lod, 0, 5);
        }
        public enum DetailSetting { High, Balanced, Fast }

        /// <summary>
        /// include/exclude: comma lists of substrings matched against the owning object's name (case-insensitive);
        /// include "*" takes every LOD0 render object. textureMax caps texture size.
        /// </summary>
        /// <param name="roots">when set, only render objects below one of these named objects (an SM2 armour preset's mesh
        /// groups); the node tree is then limited to bones, the bones used and <paramref name="keepNodes"/>.</param>
        /// <param name="materialFor">when set, the material for a texture name; null drops those parts.</param>
        /// <param name="groupOf">when set, names a group for an object (null: ask its parent); meshes are then made per group and
        /// texture, named "mesh_&lt;texture&gt;@&lt;group&gt;", so one group can be shown or hidden alone (Titus's armour slots).</param>
        public static GameObject Build(string tplName, string include, string exclude, int textureMax, Stats stats, out Dictionary<string, Transform> nodes, bool character = true,
            HashSet<string> roots = null, Func<string, Material> materialFor = null, HashSet<string> keepNodes = null, bool tangents = true, int lod = 0,
            Func<string, string> groupOf = null)
        {
            var t = Tpl.Load(tplName);
            var root = new GameObject("SM2_" + tplName);
            var nodeMap = new Dictionary<string, Transform>(StringComparer.Ordinal);
            nodes = nodeMap;
            var tf = new Transform[t.Objects.Length];
            var top = root.transform;

            // under one of the roots? (memoised walk up the object tree)
            var under = new Dictionary<int, bool>();
            bool Under(int i)
            {
                if (roots == null) return true;
                var path = new List<int>(); bool r = false;
                for (int j = i, n = 0; j >= 0 && j < t.Objects.Length && n < 128; j = t.Objects[j].Parent, n++)
                {
                    if (under.TryGetValue(j, out r)) break;
                    path.Add(j);
                    if (roots.Contains(t.Objects[j].Name)) { r = true; break; }
                }
                foreach (int p in path) under[p] = r;
                return r;
            }
            // the group a render object belongs to: the first object up its tree that groupOf names (memoised)
            var grp = new Dictionary<int, string>();
            // a mesh SM2 left unnamed takes the name of the plain node it hangs from (the power sword's whole blade and hilt: unnamed
            // counted as a helper, so only its glow shells were drawn)
            string NameOf(int i)
            {
                var n = t.Objects[i].Name; int p = t.Objects[i].Parent;
                return string.IsNullOrEmpty(n) && p >= 0 && p < t.Objects.Length && !OwnsGeometry(t, p) ? t.Objects[p].Name ?? "" : n ?? "";
            }
            string GroupOf(int i)
            {
                if (groupOf == null) return null;
                var path = new List<int>(); string g = null;
                for (int j = i, n = 0; j >= 0 && j < t.Objects.Length && n < 128; j = t.Objects[j].Parent, n++)
                {
                    if (grp.TryGetValue(j, out g)) break;
                    path.Add(j);
                    var nm = t.Objects[j].Name;
                    if (!string.IsNullOrEmpty(nm) && (g = groupOf(LodOf(nm).Item1)) != null) break;
                }
                foreach (int p in path) grp[p] = g;
                return g;
            }
            var matCache = new Dictionary<string, Material>();
            Material Mat(string tex)
            {
                if (materialFor == null) return GetMaterial(tex, textureMax, stats, -1);
                if (!matCache.TryGetValue(tex, out var m)) matCache[tex] = m = materialFor(tex);
                return m;
            }

            // --- which detail level of each part: the one asked for, else the nearest finer one the part has
            var chosen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in t.Splits)
            {
                if (s.Owner < 0 || s.Owner >= t.Objects.Length || string.IsNullOrEmpty(s.Texture) || Placeholder(s.Texture)) continue;
                var (part, level) = LodOf(NameOf(s.Owner));
                if (level > lod || IsHelper(part)) continue;
                if (!chosen.TryGetValue(part, out int have) || level > have) chosen[part] = level;
            }
            // the part a split draws (its LOD0 name), if this build draws it
            string Take(TplSplit s)
            {
                if (s.Owner < 0 || s.Owner >= t.Objects.Length || Placeholder(s.Texture)) return null;
                var (part, level) = LodOf(NameOf(s.Owner));
                if (IsHelper(part) || IsHelper(NameOf(s.Owner)) || !chosen.TryGetValue(part, out int want) || want != level) return null;
                return part;
            }

            // --- node tree (bones + locators), at bind pose
            // vertex bone bytes index the whole object list (twist joints, jaw, eyes...), not only the skin's first NBones
            var inc0 = Split(include); var exc0 = Split(exclude);
            var used = new HashSet<int>();
            int maxUsed = t.NBones - 1;
            foreach (var s in t.Splits)
            {
                string owner = Take(s);
                if (owner == null || string.IsNullOrEmpty(s.Texture)) continue;
                if (!(inc0.Contains("*") || inc0.Any(x => owner.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0))) continue;
                if (exc0.Any(x => owner.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                if (!Under(s.Owner)) continue;
                foreach (int b in t.BoneRefs(s)) { used.Add(b); if (b > maxUsed) maxUsed = b; }
            }
            bool Wanted(int i) => roots != null
                ? i < t.NBones || used.Contains(i) || (keepNodes != null && keepNodes.Contains(t.Objects[i].Name))
                : i < t.NBones || used.Contains(i) || !IsLodOrHelper(t.Objects[i].Name) && !OwnsGeometry(t, i);
            // a plain node between two bones is kept as well: without it the lower bone hung from the model's root and stood still while
            // the body moved (the assault pack's thrusters, at Titus's feet and in the sky)
            var between = new HashSet<int>();
            for (int i = 0; i < t.Objects.Length; i++)
            {
                if (!Wanted(i)) continue;
                var gap = new List<int>(); int j = t.Objects[i].Parent;
                while (j >= 0 && j < t.Objects.Length && gap.Count < 128 && !Wanted(j)) { gap.Add(j); j = t.Objects[j].Parent; }
                if (gap.Count > 0 && gap.Count < 128 && j >= 0 && j < t.Objects.Length) between.UnionWith(gap);
            }
            bool IsNode(int i) => between.Contains(i) || Wanted(i);
            Transform Make(int i)
            {
                if (tf[i]) return tf[i];
                var o = t.Objects[i];
                Transform parent = top;
                if (o.Parent >= 0 && o.Parent < t.Objects.Length && IsNode(o.Parent)) parent = Make(o.Parent);
                var go = new GameObject(string.IsNullOrEmpty(o.Name) ? "obj" + i : o.Name);
                go.transform.SetParent(parent, false);
                if (t.MatLocal != null && i < t.MatLocal.Length) SetLocal(go.transform, t.MatLocal[i]);
                tf[i] = go.transform;
                if (!string.IsNullOrEmpty(o.Name) && !nodeMap.ContainsKey(o.Name)) nodeMap[o.Name] = go.transform;
                return go.transform;
            }
            for (int i = 0; i < t.Objects.Length; i++) if (IsNode(i)) Make(i);

            int nb = Math.Min(t.Objects.Length, maxUsed + 1);
            var bones = new Transform[nb];
            for (int i = 0; i < nb; i++) bones[i] = tf[i] ? tf[i] : top;
            var bindposes = bones.Select(b => b.worldToLocalMatrix * root.transform.localToWorldMatrix).ToArray();

            // --- geometry: LOD0 render objects chosen by name, one sub-mesh per texture
            var inc = Split(include); var exc = Split(exclude);
            var groups = new Dictionary<string, (List<Vector3> v, List<Vector2> uv, List<BoneWeight> w, List<int> tri)>();
            var groupTex = new Dictionary<string, string>();
            foreach (var s in t.Splits)
            {
                string owner = Take(s);
                if (owner == null) continue;
                if (!(inc.Contains("*") || inc.Any(x => owner.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0))) continue;
                if (exc.Any(x => owner.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                string tex = s.Texture;
                if (string.IsNullOrEmpty(tex)) continue;
                if (!Under(s.Owner) || Mat(tex) == null) continue;
                t.Decode(s, out var pos, out var uv, out var tris, out var w3, out var bi);
                string gname = GroupOf(s.Owner);
                string key = gname == null ? tex : tex + "@" + gname;
                if (!groups.TryGetValue(key, out var g)) { groups[key] = g = (new List<Vector3>(), new List<Vector2>(), new List<BoneWeight>(), new List<int>()); groupTex[key] = tex; }
                int baseV = g.v.Count;
                int rigid = RigidBone(t, s.Owner);
                for (int k = 0; k < s.NV; k++)
                {
                    g.v.Add(new Vector3(-pos[k * 3], pos[k * 3 + 1], pos[k * 3 + 2]));
                    // raw D3D texture data keeps its row order in Unity, so D3D UVs are used unflipped
                    g.uv.Add(new Vector2(uv[k * 2], uv[k * 2 + 1]));
                    if (w3 != null)
                    {
                        float a = w3[k * 3] / 255f, b = w3[k * 3 + 1] / 255f, c = w3[k * 3 + 2] / 255f, d = Mathf.Max(0f, 1f - a - b - c);
                        int Clamp(int x) => x < nb ? x : 0;
                        g.w.Add(new BoneWeight
                        {
                            boneIndex0 = Clamp(bi[k * 4]), weight0 = a, boneIndex1 = Clamp(bi[k * 4 + 1]), weight1 = b,
                            boneIndex2 = Clamp(bi[k * 4 + 2]), weight2 = c, boneIndex3 = Clamp(bi[k * 4 + 3]), weight3 = d
                        });
                    }
                    else g.w.Add(new BoneWeight { boneIndex0 = rigid, weight0 = 1f });
                }
                // mirrored on x: flip winding
                for (int k = 0; k + 2 < tris.Length; k += 3)
                {
                    int a = tris[k], b = tris[k + 1], c = tris[k + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= s.NV || b >= s.NV || c >= s.NV) continue;
                    g.tri.Add(baseV + a); g.tri.Add(baseV + c); g.tri.Add(baseV + b);
                }
            }

            foreach (var kv in groups)
            {
                var g = kv.Value;
                var mesh = new Mesh { name = tplName + "_" + kv.Key, indexFormat = g.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(g.v);
                mesh.SetUVs(0, g.uv);
                mesh.SetTriangles(g.tri, 0);
                mesh.SetNormals(WeldedNormals(g.v, g.tri));
                // each mesh lists only the bones its vertices use (a marine rig has up to 656: every renderer worked out all of
                // them every frame)
                var weights = g.w.ToArray();
                var map = new Dictionary<int, int>(); var myBones = new List<Transform>(); var myBind = new List<Matrix4x4>();
                int Use(int b, float w)
                {
                    if (bones.Length == 0) return 0;   // a model with no skeleton at all (the power fist): drawn as it is
                    if (b < 0 || b >= bones.Length) b = 0;
                    if (w <= 0f && b != 0) return 0;
                    if (!map.TryGetValue(b, out int k)) { k = map[b] = myBones.Count; myBones.Add(bones[b]); myBind.Add(bindposes[b]); }
                    return k;
                }
                for (int k = 0; k < weights.Length; k++)
                {
                    var w = weights[k];
                    w.boneIndex0 = Use(w.boneIndex0, w.weight0); w.boneIndex1 = Use(w.boneIndex1, w.weight1);
                    w.boneIndex2 = Use(w.boneIndex2, w.weight2); w.boneIndex3 = Use(w.boneIndex3, w.weight3);
                    weights[k] = w;
                }
                if (myBones.Count == 0 && bones.Length > 0) { myBones.Add(bones[0]); myBind.Add(bindposes[0]); }
                mesh.boneWeights = weights;
                mesh.bindposes = myBind.ToArray();
                if (tangents) mesh.RecalculateTangents();   // for the normal maps
                mesh.RecalculateBounds();
                var go = new GameObject("mesh_" + kv.Key);
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = myBones.ToArray();
                smr.rootBone = bones.Length > 0 ? bones[0] : root.transform;
                // skinned only while a camera (or a shadow) can see it: its box is the bind pose's, in the root bone's space, grown
                // by half its size each way for reaching arms, lunges and swings (it was skinned every frame, off screen or not)
                var rb = bones.Length > 0 ? bindposes[0] : Matrix4x4.identity;
                var mb = mesh.bounds; var lb = new Bounds(rb.MultiplyPoint3x4(mb.center), Vector3.zero);
                for (int c = 0; c < 8; c++)
                    lb.Encapsulate(rb.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1))));
                float grow = Mathf.Max(lb.size.x, lb.size.y, lb.size.z) * 0.5f + 0.5f;
                lb.Expand(grow * 2f);
                smr.localBounds = lb;
                smr.updateWhenOffscreen = false;
                smr.sharedMaterial = Mat(groupTex[kv.Key]);
                stats.Meshes++; stats.Triangles += g.tri.Count / 3;
            }
            // With x mirrored, SM2 models already face Risk of Rain 2's +z (checked in game: run view and character select).
            // Any turn must go on a parent ABOVE this root, never between root and skeleton (that shears the skin).
            return root;
        }

        /// <summary>
        /// Moves the meshes of <paramref name="part"/> (built from another SM2 model on the same intercessor rig) onto
        /// <paramref name="root"/>'s skeleton: bones are matched by name, bones the body lacks are adopted under their nearest
        /// matching ancestor. The part keeps its own bind poses, so it sits on the body's bones as it sat on its own.
        /// </summary>
        public static void Graft(GameObject root, Dictionary<string, Transform> nodes, GameObject part)
        {
            var smrs = part.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            float Ratio(float x, float y) => Mathf.Abs(y) > 1e-6f ? x / y : 1f;
            Transform Map(Transform b)
            {
                if (!b) return null;
                if (nodes.TryGetValue(b.name, out var p) && !p.IsChildOf(part.transform)) return p;
                var a = b.parent;
                while (a && a != part.transform && !(nodes.TryGetValue(a.name, out var q) && !q.IsChildOf(part.transform))) a = a.parent;
                // hung where it sits on that bone in the part's own rest pose: the body may be mid-stride by now (keeping the world
                // position left a jump pack's thrusters at his feet and in the sky)
                var from = a && a != part.transform ? a : part.transform;
                var host = a && a != part.transform ? nodes[a.name] : root.transform;
                Vector3 at = from.InverseTransformPoint(b.position), fs = from.lossyScale, bs = b.lossyScale;
                var turn = Quaternion.Inverse(from.rotation) * b.rotation;
                b.SetParent(host, false);
                b.localPosition = at; b.localRotation = turn;
                b.localScale = new Vector3(Ratio(bs.x, fs.x), Ratio(bs.y, fs.y), Ratio(bs.z, fs.z));
                nodes[b.name] = b;
                return b;
            }
            foreach (var smr in smrs)
            {
                var bones = smr.bones;
                for (int i = 0; i < bones.Length; i++) bones[i] = Map(bones[i]);
                smr.bones = bones;
                smr.rootBone = Map(smr.rootBone);
                smr.transform.SetParent(root.transform, true);
            }
            UnityEngine.Object.DestroyImmediate(part);
        }

        /// <summary>The template's own textures, taken out of each new material. Its print, fresnel and flow ramps stay: they are the game's spawn
        /// look (without the print ramp a weapon or a whole Dawn of War II unit was solid white while it rose out of the ground).</summary>
        static readonly string[] cleared = { "_NormalTex", "_EmTex", "_SplatmapTex" };

        /// <summary>A material on Risk of Rain 2's lit character shader showing an SM2 texture (or one made from it).</summary>
        public static Material MakeMaterial(string name, Texture tex)
        {
            var m = new Material(Template) { name = "SM2_" + name };
            m.mainTexture = tex;
            Finish(m, name);
            return m;
        }

        /// <summary>The game's body shader set for a painted texture. Space Marine 2's armour colours are painted for a brighter, physically lit
        /// world: under this game's light the Ultramarines' blue and the Dreadnoughts went nearly black, so its power armour and machines are
        /// lifted, with a harder shine on the plate. (Dawn of War II's textures are painted bright already, and creatures keep their own.)</summary>
        static void Finish(Material m, string name)
        {
            bool plate = plated.IsMatch(name ?? "");
            float lift = plate ? 1.32f : (name ?? "").StartsWith("ch_", StringComparison.OrdinalIgnoreCase) ? 1.12f : 1f;
            // (a little warmer than it is bright: under this game's blue stage light the plain lift left Ultramarines a pure electric blue)
            m.color = plate ? new Color(lift * 1.1f, lift * 1.05f, lift * 0.8f, 1f) : new Color(lift, lift, lift, 1f);
            bool walker = (name ?? "").IndexOf("dreadnought", StringComparison.OrdinalIgnoreCase) >= 0;
            // (a drop pod and a Thunderhawk wear that same paint, and are bright enough already)
            if ((name ?? "").StartsWith("vhl_", StringComparison.OrdinalIgnoreCase)) 
            {
                // (a Dreadnought's blue is a little greener than a Space Marine's, a pod's and a Thunderhawk's too: each is brought to Titus's)
                plate = true; m.color = walker ? new Color(1.4f, 1.26f, 1.07f, 1f) : new Color(1.34f, 1.24f, 0.98f, 1f);
            }
            foreach (var p in cleared)
                if (m.HasProperty(p)) m.SetTexture(p, null);
            if (m.HasProperty("_EmPower")) m.SetFloat("_EmPower", 0f);
            if (m.HasProperty("_EmColor")) m.SetColor("_EmColor", Color.black);
            if (m.HasProperty("_NormalStrength")) m.SetFloat("_NormalStrength", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", plate ? 0.5f : 0.35f);
            if (m.HasProperty("_SpecularStrength")) m.SetFloat("_SpecularStrength", plate ? 0.42f : 0.25f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            // (a Dreadnought is all rivets and edges: with a full share it was one neon outline on a dark stage)
            EdgeLight.On(m, walker ? 0.5f : plate ? 1f : 0.4f);
        }
        static readonly System.Text.RegularExpressions.Regex plated = new System.Text.RegularExpressions.Regex("(titus|cato|gadriel|victrix_guard|calgar|dreadnought|powerfist|ch_(soldier|raider|berserk|sniper|support|tank|engineer))_(?!head|hair|eye|cloak|tabard|cloth|undersuit|body_(head|legs|torso))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// A material with Space Marine 2's own detail: its normal map (two-channel, read as stored: rows and uvs are both
        /// Direct3D's) and, where the game has a coloured glow map (eyes, spore sacs), that as emission. The grey "_em" maps are
        /// occlusion, not light, and stay out.
        /// </summary>
        public static Material DetailMaterial(string tex, int textureMax, int normalMax, Stats stats)
        {
            string key = tex + "|" + textureMax + "|detail" + normalMax;
            if (materials.TryGetValue(key, out var m)) { stats.Shared++; return m; }
            m = new Material(GetMaterial(tex, textureMax, stats, normalMax)) { name = "SM2_" + tex };
            if (Pct.Exists(tex + "_em") && Pct.Format(tex + "_em") >= 51 && m.HasProperty("_EmTex"))
                try
                {
                    m.SetTexture("_EmTex", Pct.Load(tex + "_em", normalMax, false));
                    m.SetColor("_EmColor", Color.white); m.SetFloat("_EmPower", 1.5f);
                    stats.Glows++;
                }
                catch (Exception e) { stats.Missing.Add(tex + "_em: " + e.Message); }
            materials[key] = m;
            return m;
        }

        public static Material DefaultMaterial(string tex, int textureMax, Stats stats) => GetMaterial(tex, textureMax, stats, -1);

        /// <summary>
        /// Space Marine 2's relief for a material made from one of its textures: seams, rivets, scratches and cloth weave, two-channel, read as
        /// stored. size -1: full for Titus and what he carries (always before the camera), half for everything else.
        /// </summary>
        public static void Relief(Material m, string tex, int textureMax, int size, Stats stats)
        {
            if (size == 0 || !m.HasProperty("_NormalTex") || !Pct.Exists(tex + "_nm")) return;
            if (size < 0) size = near.IsMatch(tex) ? textureMax : Math.Min(512, textureMax);
            try
            {
                m.SetTexture("_NormalTex", Pct.Load(tex + "_nm", size, true));
                if (m.HasProperty("_NormalStrength")) m.SetFloat("_NormalStrength", 1f);
                if (stats != null) stats.Normals++;
            }
            catch (Exception e) { stats?.Missing.Add(tex + "_nm: " + e.Message); }
        }
        static readonly System.Text.RegularExpressions.Regex near = new System.Text.RegularExpressions.Regex("^(ch_titus|ch_soldier|ch_support_common|ch_tank_common|wpn_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>SM2's flat stand-in textures: cloth-simulation meshes (sc_grey_*) and effect shells its own shaders colour (white_simple_*).
        /// Drawn as they are, they lay white over the Lord of Change's feathers and hid the power sword.</summary>
        static bool Placeholder(string tex) => tex != null && (tex.StartsWith("sc_grey_", StringComparison.OrdinalIgnoreCase)
            || tex.StartsWith("shp_sc_grey_", StringComparison.OrdinalIgnoreCase) || tex.StartsWith("white_simple_", StringComparison.OrdinalIgnoreCase));

        static bool OwnsGeometry(Tpl t, int i)
        {
            foreach (var s in t.Splits) if (s.Owner == i) return true;
            return false;
        }

        static int RigidBone(Tpl t, int obj)
        {
            for (int i = obj, n = 0; i >= 0 && i < t.Objects.Length && n < 64; i = t.Objects[i].Parent, n++)
                if (i < t.NBones) return i;
            return 0;
        }

        static HashSet<string> Split(string s) =>
            new HashSet<string>((s ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0 && x != "none"), StringComparer.OrdinalIgnoreCase);

        /// <summary>Row-vector D3D local matrix (SM2, right-handed) -> Unity local transform (x mirrored).</summary>
        public static void SetLocal(Transform t, float[] m)
        {
            t.localPosition = new Vector3(-m[12], m[13], m[14]);
            var fwd = new Vector3(-m[8], m[9], m[10]);
            var up = new Vector3(-m[4], m[5], m[6]);
            if (fwd.sqrMagnitude > 1e-8f && up.sqrMagnitude > 1e-8f) t.localRotation = Quaternion.LookRotation(fwd, up);
        }

        public static List<Vector3> WeldedNormals(List<Vector3> v, List<int> tri)
        {
            var key = new Dictionary<Vector3, int>();
            var id = new int[v.Count];
            for (int i = 0; i < v.Count; i++)
            {
                var q = new Vector3(Mathf.Round(v[i].x * 2000f), Mathf.Round(v[i].y * 2000f), Mathf.Round(v[i].z * 2000f));
                if (!key.TryGetValue(q, out int k)) { k = key.Count; key[q] = k; }
                id[i] = k;
            }
            var acc = new Vector3[key.Count];
            for (int i = 0; i + 2 < tri.Count; i += 3)
            {
                int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                var n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                acc[id[a]] += n; acc[id[b]] += n; acc[id[c]] += n;
            }
            var res = new List<Vector3>(v.Count);
            for (int i = 0; i < v.Count; i++) res.Add(acc[id[i]].sqrMagnitude > 0 ? acc[id[i]].normalized : Vector3.up);
            return res;
        }

        static Material GetMaterial(string tex, int textureMax, Stats stats, int normalMax)
        {
            string key = tex + "|" + textureMax + "|" + normalMax;
            if (materials.TryGetValue(key, out var m)) return m;
            m = new Material(Template) { name = "SM2_" + tex };
            try
            {
                m.mainTexture = Pct.Load(tex, textureMax, false);
                stats.Textures++;
            }
            catch (Exception e) { stats.Missing.Add(tex + ": " + e.Message); }
            Finish(m, tex);
            Relief(m, tex, textureMax, normalMax, stats);
            materials[key] = m;
            return m;
        }
    }
}
