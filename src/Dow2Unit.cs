using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// A Dawn of War II unit built into Unity objects: the bone Transforms (named exactly like the game's bones, skeleton_root at
    /// the top) and its renderers. Dow2Animator (src/Dow2Animator.cs) drives the bones from the unit's Havok clips.
    /// Bones is rebuilt from BoneList on every copy (Unity does not copy dictionaries when a prefab is instantiated).
    /// </summary>
    public sealed class Dow2Rig : MonoBehaviour
    {
        /// <summary>Every bone by its DoW II name (case-insensitive).</summary>
        public Dictionary<string, Transform> Bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The base unit's .model path (its .hkanim lies beside it).</summary>
        public string ModelPath;
        /// <summary>The animation profile by name (Dow2Animator.Profiles), when the unit's wargear needs its own stance (null: by ModelPath).</summary>
        public string AnimProfile;
        public Renderer[] Renderers;
        // serialized copies: these survive Instantiate, the dictionary does not
        public Transform[] BoneList;
        /// <summary>Bind-pose standing height (top of the helmet) in DoW II metres, before any scaling from above the rig.</summary>
        public float Height;
        /// <summary>The ranged weapon's muzzle (DoW II marker_muzzle on its weapon bone), and the alternate weapon's.</summary>
        public Transform Muzzle, AltMuzzle, AltBarrel;
        /// <summary>The default ranged weapon's mesh objects and an alternate weapon's (hidden until shown).</summary>
        public GameObject[] MainWeapon, AltWeapon;

        void Awake() { EnsureBones(); }

        public void EnsureBones()
        {
            if (Bones == null) Bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            if (Bones.Count > 0 || BoneList == null) return;
            foreach (var b in BoneList) if (b && !Bones.ContainsKey(b.name)) Bones[b.name] = b;
        }

        /// <summary>Shows the alternate weapon (e.g. the assault cannon) in place of the default one, or back.</summary>
        public void ShowAlt(bool alt)
        {
            if (AltWeapon == null || AltWeapon.Length == 0) return;    // nothing to swap to: the weapon in hand stays (a cannon carried as the main gun)
            if (MainWeapon != null) foreach (var g in MainWeapon) if (g) g.SetActive(!alt);
            if (AltWeapon != null) foreach (var g in AltWeapon) if (g) g.SetActive(alt);
        }
    }

    /// <summary>
    /// DoW II units for the fork. The Terminator: art/race_marine/troops/terminator/terminator.model (skeleton) wearing the wargear
    /// its ebps names as default_wargear (simulation/attrib/ebps/campaign/npc/race_marine/troops/sm_terminator.rbf:
    /// sm_arm_terminator_armour, sm_wp1_storm_bolter, sm_wp2_powerfist_terminator; its art list adds terminator_head), plus the
    /// terminator assault cannon, hidden until shown. Materials use Risk of Rain 2's own lit shader (the SM2 template), with the
    /// Blood Ravens painted into the diffuse on the CPU from the _tem mask (R primary, G secondary, B trim).
    /// </summary>
    public static class Dow2Unit
    {
        public const string TerminatorModel = "art/race_marine/troops/terminator/terminator.model";
        public static readonly string[] TerminatorWargear =
        {
            "art/race_marine/troops_wargear/armour/terminator_armour_common/terminator_armour_common.model",
            "art/race_marine/troops_wargear/heads/terminator/terminator_head.model",
            "art/race_marine/troops_wargear/weapons_ranged/storm_bolter/storm_bolter.model",
            "art/race_marine/troops_wargear/weapons_melee/terminator_powerfist/terminator_powerfist.model",
        };
        public const string AssaultCannonModel = "art/race_marine/troops_wargear/weapons_ranged/assault_cannon_terminator/assault_cannon_terminator.model";

        /// <summary>A chapter's team colours (linear 0..1 RGB): primary, secondary, trim; and the chapter, craftworld or clan badge it wears in place of
        /// the one its model names (an archive path; null: the model's own; "none": no such badge). Rank and aspect badges stay the model's.</summary>
        public struct TeamColours { public Color Primary, Secondary, Trim; public string Badge; }
        /// <summary>Blood Ravens: dark red armour, bone secondary, silver trim.</summary>
        public static readonly TeamColours BloodRavens = new TeamColours
        {
            Primary = new Color(0.46f, 0.045f, 0.035f), Secondary = new Color(0.78f, 0.72f, 0.58f), Trim = new Color(0.74f, 0.74f, 0.76f),
        };

        public sealed class Report
        {
            public int Bones, Renderers, Submeshes, Vertices, Triangles, Materials, Tinted, Normals, Glows;
            public float Height, Top;
            public readonly List<string> Missing = new List<string>();
            public override string ToString() => $"{Bones} bones, {Renderers} renderers ({Submeshes} submeshes, {Vertices} vertices, {Triangles} triangles), {Materials} materials ({Tinted} team-coloured, {Normals} normal maps, {Glows} glowing), {Height:0.00} m to the helmet top ({Top:0.00} m to the exhausts)";
        }
        public static Report LastReport;

        /// <summary>
        /// Builds the Terminator under parent (its own scale 1: scale it from parent). The returned object carries a Dow2Rig; its
        /// children are the DoW II bones and the meshes. withCannon adds the assault cannon (hidden; Dow2Rig.ShowAlt shows it).
        /// </summary>
        public static GameObject BuildTerminator(Transform parent, int textureMax = 1024, bool withCannon = true, TeamColours? team = null) =>
            BuildTerminator(parent, textureMax, TerminatorWargear, TerminatorWargear[2], withCannon ? AssaultCannonModel : null, team, null);

        /// <summary>
        /// Clips move each bone against the parent their own (Havok) skeleton gives it, and a few units' models hang bones elsewhere: the
        /// Weirdboy's staff from the ground instead of his hand, the Great Unclean One's chest and the Wraithlord's head one bone too low.
        /// Each such bone is hung as its idle and run have it, in the bind pose, where nothing moves.
        /// </summary>
        static void HangAsClips(Dictionary<string, Transform> built, string unit, string animProfile)
        {
            using var lap = Lap.Of("DoW2 units");
            var prof = animProfile != null && Dow2Animator.Named.TryGetValue(animProfile, out var np) ? np : Dow2Animator.ProfileFor(unit);
            var bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in built) bones[kv.Key] = kv.Value;
            var moved = new List<string>();
            foreach (var key in new[] { prof?.Idle, prof?.Run })
            {
                var sk = key != null ? Dow2Havok.TryLoad(unit, key)?.Skeleton : null;
                if (sk == null) continue;
                for (int i = 0; i < sk.Bones.Length; i++)
                {
                    int p = sk.Parents[i];
                    if (p < 0 || !bones.TryGetValue(sk.Bones[i], out var b) || !bones.TryGetValue(sk.Bones[p], out var to) || b.parent == to || to.IsChildOf(b)) continue;
                    moved.Add(sk.Bones[i] + ": " + (b.parent ? b.parent.name : "-") + " > " + to.name);
                    b.SetParent(to, true);
                }
            }
            if (moved.Count > 0) Plugin.Log.LogInfo(Path.GetFileNameWithoutExtension(unit) + ": bones hung as its clips have them: " + string.Join(", ", moved));
        }

        /// <summary>
        /// A Terminator in any wargear: wargear = every .model worn (armour, head, weapons, accessories); mainWeapon = the ranged
        /// weapon whose muzzle shots leave from (null: none, a melee Terminator); altWeapon = a weapon hidden until ShowAlt
        /// (null: none). The meshes of every model are built onto the one Terminator skeleton.
        /// </summary>
        public static GameObject BuildTerminator(Transform parent, int textureMax, string[] wargearPaths, string mainWeapon, string altWeapon, TeamColours? team, string animProfile, string skeletonPath = null)
        {
            if (!Dow2Files.EnsureIndexed()) throw new Exception(Dow2Files.Error ?? "Dawn of War II was not found");
            skeletonPath = skeletonPath ?? TerminatorModel;
            var skeleton = Dow2Model.Load(skeletonPath);
            var wargear = new List<Dow2Model>();
            Dow2Model mainModel = null;
            foreach (var p in wargearPaths)
            {
                try { var m = Dow2Model.Load(p); wargear.Add(m); if (p == mainWeapon) mainModel = m; }
                catch (Exception e) { Plugin.Log.LogWarning("Terminator wargear " + p + ": " + e.Message); }
            }
            if (mainWeapon != null && mainModel == null) { try { mainModel = Dow2Model.Load(mainWeapon); wargear.Add(mainModel); } catch (Exception e) { Plugin.Log.LogWarning("main weapon: " + e.Message); } }
            Dow2Model cannon = null;
            if (altWeapon != null) { try { cannon = Dow2Model.Load(altWeapon); wargear.Add(cannon); } catch (Exception e) { Plugin.Log.LogWarning("alternate weapon: " + e.Message); } }

            var opt = new Dow2Model.BuildOptions { TextureMax = textureMax, Textures = false, Template = Sm2Model.Template };   // (Finish makes the materials)
            var built = Dow2Model.Build(skeleton, wargear, opt);
            var rep = new Report();
            rep.Missing.AddRange(built.Missing);
            HangAsClips(built.Bones, skeletonPath, animProfile);
            var root = built.Root;
            root.name = "DOW2_" + Path.GetFileNameWithoutExtension(skeletonPath);
            if (parent) root.transform.SetParent(parent, false);
            // DoW II's data is left-handed like Unity (feet toward +Z, the "bip01 l" bones at -X: the unit's left). Dow2Model and
            // Dow2Havok both mirror X on the way in; mirroring the rig root undoes it for bones, meshes and clips alike, so the
            // power fist is on his right hand as in DoW II. (Materials draw both faces, so the flipped winding does not matter.)
            root.transform.localScale = new Vector3(-1f, 1f, 1f);

            // --- materials: RoR2's lit shader, the team-coloured diffuse, the normal map
            var tc = team ?? BloodRavens;
            var swap = new Dictionary<Material, Material>();
            foreach (var bm in built.Materials)
            {
                if (bm.Unity == null) continue;
                var m = Finish(bm, textureMax, tc, rep);
                swap[bm.Unity] = m;
            }
            foreach (var r in built.Renderers)
                if (r.sharedMaterial != null && swap.TryGetValue(r.sharedMaterial, out var m)) r.sharedMaterial = m;
            foreach (var kv in swap) if (kv.Key != kv.Value) UnityEngine.Object.Destroy(kv.Key);
            rep.Materials = swap.Count;

            // --- the rig
            var rig = root.AddComponent<Dow2Rig>();
            rig.ModelPath = skeletonPath;
            rig.AnimProfile = animProfile;
            rig.Renderers = built.Renderers.ToArray();
            var list = new List<Transform>();
            foreach (var kv in built.Bones) { rig.Bones[kv.Key] = kv.Value; list.Add(kv.Value); }
            rig.BoneList = list.ToArray();

            // weapons: the storm bolter (default) and the assault cannon (alternate) as separate objects
            var main = new List<GameObject>(); var alt = new List<GameObject>();
            string bolterName = mainWeapon != null ? "mesh_" + Path.GetFileNameWithoutExtension(mainWeapon) + "_" : null;
            string cannonName = altWeapon != null ? "mesh_" + Path.GetFileNameWithoutExtension(altWeapon) + "_" : null;
            foreach (var r in built.Renderers)
            {
                if (bolterName != null && r.gameObject.name.StartsWith(bolterName, StringComparison.Ordinal)) main.Add(r.gameObject);
                else if (cannonName != null && r.gameObject.name.StartsWith(cannonName, StringComparison.Ordinal)) alt.Add(r.gameObject);
            }
            rig.MainWeapon = main.ToArray(); rig.AltWeapon = alt.ToArray();
            if (mainModel != null) rig.Muzzle = Marker(rig, mainModel, "marker_muzzle", "Dow2Muzzle");
            if (cannon != null) rig.AltMuzzle = Marker(rig, cannon, "marker_muzzle", "Dow2AltMuzzle");
            // the spinning barrels: the alternate cannon's, or a cannon carried as the main weapon
            if (cannon != null || (mainWeapon != null && mainWeapon.Contains("assault_cannon"))) rig.Bones.TryGetValue("bip01 l weapon_barrel", out rig.AltBarrel);
            if (rig.AltMuzzle == null) rig.AltMuzzle = rig.Muzzle;
            rig.ShowAlt(false);

            // --- what was made
            float top = 0f, head = 0f;
            string headName = skeletonPath == TerminatorModel ? "mesh_" + Path.GetFileNameWithoutExtension(TerminatorWargear[1]) + "_" : null;
            foreach (var r in built.Renderers)
            {
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                rep.Renderers++; rep.Submeshes += mesh.subMeshCount; rep.Vertices += mesh.vertexCount;
                if (main.Contains(r.gameObject) || alt.Contains(r.gameObject)) continue;   // weapons stay out of the height
                float t = BindTop(root.transform, r);
                top = Math.Max(top, t);
                if (headName != null ? r.gameObject.name.StartsWith(headName, StringComparison.Ordinal) : r.gameObject.name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0) head = Math.Max(head, t);
            }
            rep.Bones = rig.Bones.Count; rep.Triangles = built.Triangles;
            rep.Top = top;
            rep.Height = rig.Height = head > 0f ? head : top;   // standing height: the top of the helmet (the armour's exhausts reach higher)
            LastReport = rep;
            return root;
        }

        /// <summary>
        /// The highest point of a renderer as drawn at the bind pose, in rig-root space. A wargear piece's own bind skeleton can
        /// differ from the unit's (the head, the weapons), so the vertices are skinned to the unit's bones, not read raw.
        /// </summary>
        static float BindTop(Transform root, Renderer r)
        {
            float top = 0f;
            if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null && smr.bones != null)
            {
                var mesh = smr.sharedMesh; var v = mesh.vertices; var bw = mesh.boneWeights; var bp = mesh.bindposes;
                if (bw == null || bw.Length != v.Length) return mesh.bounds.max.y;
                var toRoot = root.worldToLocalMatrix;
                var k = new Matrix4x4[smr.bones.Length];
                for (int i = 0; i < k.Length; i++) k[i] = smr.bones[i] ? toRoot * smr.bones[i].localToWorldMatrix * bp[i] : Matrix4x4.identity;
                for (int i = 0; i < v.Length; i++)
                {
                    var w = bw[i];
                    float y = k[w.boneIndex0].MultiplyPoint3x4(v[i]).y * w.weight0;
                    if (w.weight1 > 0f) y += k[w.boneIndex1].MultiplyPoint3x4(v[i]).y * w.weight1;
                    if (w.weight2 > 0f) y += k[w.boneIndex2].MultiplyPoint3x4(v[i]).y * w.weight2;
                    if (w.weight3 > 0f) y += k[w.boneIndex3].MultiplyPoint3x4(v[i]).y * w.weight3;
                    if (y > top) top = y;
                }
                return top;
            }
            var mf = r.GetComponent<MeshFilter>();
            return mf && mf.sharedMesh ? mf.sharedMesh.bounds.max.y : 0f;
        }

        /// <summary>A marker of a wargear model as a node under its bone (or the rig root), placed at the marker.</summary>
        internal static Transform Marker(Dow2Rig rig, Dow2Model m, string name, string nodeName)
        {
            foreach (var mk in m.Markers)
            {
                if (mk.Name != name) continue;
                Transform bone = rig.transform;
                if (!string.IsNullOrEmpty(mk.Bone) && rig.Bones.TryGetValue(mk.Bone, out var bt)) bone = bt;
                var go = new GameObject(nodeName);
                go.transform.SetParent(bone, false);
                Dow2Model.SetLocal(go.transform, mk.Local);
                go.transform.localScale = Vector3.one;
                return go.transform;
            }
            return null;
        }

        // ------------------------------------------------------------------ materials
        static readonly Dictionary<string, Texture2D> tinted = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Texture2D> normals = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        /// <summary>RoR2's lit material for a DoW II material: diffuse with team colour, the normal map as an opaque RGB map.</summary>
        static Material Finish(Dow2Model.BuiltMaterial bm, int max, TeamColours tc, Report rep)
        {
            Texture2D dif = null;
            if (bm.Diffuse != null)
            {
                try
                {
                    bool team = bm.Team != null && !bm.Team.StartsWith("art/defaults/", StringComparison.Ordinal);
                    dif = TintedDiffuse(bm.Diffuse, team ? bm.Team : null, max, tc, BadgesOf(bm.Source));
                    if (team) rep.Tinted++;
                }
                catch (Exception e) { rep.Missing.Add(bm.Diffuse + ": " + e.Message); }
            }
            Material m;
            if (Sm2Model.Template != null) m = Sm2Model.MakeMaterial(Path.GetFileNameWithoutExtension(bm.Diffuse ?? "dow2"), dif);
            else { m = bm.Unity; if (dif != null) m.mainTexture = dif; }
            EdgeLight.On(m, 0.55f);
            m.name = "DOW2_" + Path.GetFileNameWithoutExtension(bm.Diffuse ?? bm.Source.Name);
            if (bm.Normal != null && !bm.Normal.StartsWith("art/defaults/", StringComparison.Ordinal))
            {
                try
                {
                    var n = NormalMap(bm.Normal, max);
                    if (n != null)
                    {
                        if (m.HasProperty("_NormalTex")) { m.SetTexture("_NormalTex", n); if (m.HasProperty("_NormalStrength")) m.SetFloat("_NormalStrength", 1f); rep.Normals++; }
                        else if (m.HasProperty("_BumpMap")) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); rep.Normals++; }
                    }
                }
                catch (Exception e) { rep.Missing.Add(bm.Normal + ": " + e.Message); }
            }
            try { Face(m, bm.Diffuse); } catch (Exception e) { rep.Missing.Add(bm.Diffuse + ": " + e.Message); }
            try { if (Glow(m, bm.Diffuse, bm.Emissive, max)) rep.Glows++; }
            catch (Exception e) { rep.Missing.Add(bm.Emissive + ": " + e.Message); }
            return m;
        }

        /// <summary>DoW II's faces are painted for its own bright camera light: lifted here until their skin shows (the darkest the most).</summary>
        public static void Face(Material m, string difPath)
        {
            if (difPath == null || difPath.IndexOf("/heads/", StringComparison.OrdinalIgnoreCase) < 0 || difPath.IndexOf("helm", StringComparison.OrdinalIgnoreCase) >= 0) return;
            var px = Decode(Dow2Files.Read(difPath), difPath, 64, out int w, out int h);
            // the middle of the picture is the face
            float sum = 0f; int n = 0;
            for (int y = h * 3 / 10; y < h * 7 / 10; y++) for (int x = w * 3 / 10; x < w * 7 / 10; x++) { var p = px[y * w + x]; sum += (0.3f * p.r + 0.59f * p.g + 0.11f * p.b) / 255f; n++; }
            float lift = n > 0 ? Mathf.Clamp(0.62f / Mathf.Max(0.05f, sum / n), 1.15f, 2f) : 1.15f;
            m.color = new Color(lift, lift, lift, 1f);
        }

        static readonly Dictionary<string, Texture2D> glows = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The light DoW II paints on a model: eye lenses, spirit stones, the Avatar's molten cracks, a hellblade's edge, plasma coils. Its
        /// _emi map is a grey mask of how strongly the painted colour shines, so the glow is the diffuse times the mask. (False: no glow.)
        /// </summary>
        public static bool Glow(Material m, string difPath, string emiPath, int max)
        {
            using var lap = Lap.Of("DoW2 glow");
            if (string.IsNullOrEmpty(emiPath) || string.IsNullOrEmpty(difPath) || emiPath.StartsWith("art/defaults/", StringComparison.Ordinal) || !m.HasProperty("_EmTex")) return false;
            if (!glows.TryGetValue(emiPath, out var t) || (t == null && !ReferenceEquals(t, null)))
            {
                var em = Decode(Dow2Files.Read(emiPath), emiPath, Math.Min(max, 512), out int w, out int h);
                var df = Decode(Dow2Files.Read(difPath), difPath, Math.Min(max, 512), out int dw, out int dh);
                float most = 0f;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        var e = em[y * w + x];
                        // (a few maps are a faint grey all over: that is not light)
                        float k = Mathf.Clamp01((Mathf.Max(e.r, e.g, e.b) / 255f - 0.1f) / 0.6f);
                        most = Mathf.Max(most, k);
                        var d = df[Math.Min(dh - 1, y * dh / h) * dw + Math.Min(dw - 1, x * dw / w)];
                        em[y * w + x] = new Color32((byte)(d.r * k), (byte)(d.g * k), (byte)(d.b * k), 255);
                    }
                t = most > 0.1f ? Upload(em, w, h, false, "DOW2_" + Path.GetFileNameWithoutExtension(emiPath)) : null;
                glows[emiPath] = t;
            }
            if (!t) return false;
            m.SetTexture("_EmTex", t); m.SetColor("_EmColor", Color.white); m.SetFloat("_EmPower", 2.2f);
            return true;
        }

        /// <summary>The diffuse decoded on the CPU, the team mask painted in, re-uploaded with mips (cached).</summary>
        public static Texture2D TintedDiffuse(string difPath, string temPath, int max, TeamColours tc, string badges = null)
        {
            using var lap = Lap.Of("DoW2 paint");
            string key = difPath + "|" + temPath + "|" + max + "|" + tc.Primary + tc.Secondary + tc.Trim + "|" + badges + "|" + tc.Badge;
            if (tinted.TryGetValue(key, out var t) && t) return t;
            var px = Decode(Dow2Files.Read(difPath), difPath, max, out int w, out int h);
            if (temPath != null)
            {
                var tem = Decode(Dow2Files.Read(temPath), temPath, max, out int tw, out int th);
                TeamTint(px, w, h, tem, tw, th, tc);
            }
            PaintBadges(px, w, h, badges, tc.Badge);
            t = Upload(px, w, h, false, "DOW2_" + Path.GetFileNameWithoutExtension(difPath) + (temPath != null ? "_team" : ""));
            tinted[key] = t;
            return t;
        }

        /// <summary>The _nrm as plain RGB with opaque alpha: Unity's normal unpacking multiplies x by alpha, and DoW II's DXT5
        /// normal maps carry something else there.</summary>
        public static Texture2D NormalMap(string path, int max)
        {
            using var lap = Lap.Of("DoW2 normals");
            string key = path + "|" + max;
            if (normals.TryGetValue(key, out var t) && t) return t;
            var px = Decode(Dow2Files.Read(path), path, max, out int w, out int h);
            for (int i = 0; i < px.Length; i++) px[i].a = 255;
            t = Upload(px, w, h, true, "DOW2_" + Path.GetFileNameWithoutExtension(path));
            normals[key] = t;
            return t;
        }

        /// <summary>
        /// Paints team colour into a diffuse (both top row first). The mask is sampled at the diffuse's resolution. Each channel's
        /// colour replaces the painted colour in proportion to the mask, keeping the paint's shading: each texel's luminance relative
        /// to the masked area's mean luminance scales the team colour (the masked paint is near-grey, saturation 0.02 on the
        /// armour), so the average masked texel shows the team colour as given and worn edges and shadows stay.
        /// </summary>
        public static void TeamTint(Color32[] dif, int w, int h, Color32[] tem, int tw, int th, TeamColours tc)
        {
            float pr = tc.Primary.r, pg = tc.Primary.g, pb = tc.Primary.b, sr = tc.Secondary.r, sg = tc.Secondary.g, sb = tc.Secondary.b;
            float rr = tc.Trim.r, rg = tc.Trim.g, rb = tc.Trim.b;
            double sumL = 0, sumW = 0;
            for (int y = 0; y < h; y++)
            {
                int ty = Math.Min(th - 1, y * th / h);
                for (int x = 0; x < w; x++)
                {
                    var m = tem[ty * tw + Math.Min(tw - 1, x * tw / w)];
                    float s = Math.Min(1f, (m.r + m.g + m.b) / 255f);
                    if (s <= 0.004f) continue;
                    var p = dif[y * w + x];
                    sumL += s * (0.299f * p.r + 0.587f * p.g + 0.114f * p.b) / 255f; sumW += s;
                }
            }
            float inv = sumW > 0 && sumL > 1e-3 ? (float)(sumW / sumL) : 2f;
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                int ty = Math.Min(th - 1, y * th / h);
                for (int x = 0; x < w; x++)
                {
                    int tx = Math.Min(tw - 1, x * tw / w);
                    var m = tem[ty * tw + tx];
                    float a = m.r / 255f, b = m.g / 255f, c = m.b / 255f;
                    if (a + b + c <= 0.004f) continue;
                    float s = a + b + c; if (s > 1f) { a /= s; b /= s; c /= s; s = 1f; }
                    var p = dif[y * w + x];
                    float lum = (0.299f * p.r + 0.587f * p.g + 0.114f * p.b) / 255f;
                    float k = Math.Min(2.2f, lum * inv);   // the masked area's average paint shows the team colour as given
                    float tr = (pr * a + sr * b + rr * c) * k, tg = (pg * a + sg * b + rg * c) * k, tb = (pb * a + sb * b + rb * c) * k;
                    float keep = 1f - s;
                    dif[y * w + x] = new Color32(B(p.r / 255f * keep + tr), B(p.g / 255f * keep + tg), B(p.b / 255f * keep + tb), p.a);
                }
            });
        }

        /// <summary>A material's badges as text (path;matrix;shift, two at most), so a prefab's component can carry them; null: none.</summary>
        public static string BadgesOf(Dow2Material m)
        {
            if (m == null) return null;
            var l = new List<string>();
            foreach (var n in new[] { "badge1", "badge2" })
            {
                string tex = m.Texture(n + "Tex");
                if (tex == null || tex.StartsWith("art/defaults/", StringComparison.Ordinal) || tex.EndsWith("/nobadge.dds", StringComparison.Ordinal)) continue;
                if (!m.Vars.TryGetValue(n + "MatrixRow1Row2", out var mx) || !m.Vars.TryGetValue(n + "Translate", out var tr) || mx.Floats == null || tr.Floats == null || mx.Floats.Length < 4 || tr.Floats.Length < 2) continue;
                if (Math.Abs(mx.Floats[0] * mx.Floats[3] - mx.Floats[1] * mx.Floats[2]) < 0.05f) continue;   // (placed nowhere)
                l.Add(tex + ";" + string.Join(";", mx.Floats.Take(4).Concat(tr.Floats.Take(2)).Select(f => f.ToString("R", CultureInfo.InvariantCulture))));
            }
            return l.Count == 0 ? null : string.Join("|", l);
        }

        /// <summary>The badge worn where the model names this one: its own chapter's, craftworld's or clan's (null: none there).</summary>
        static string Worn(string path, string own)
        {
            if (string.IsNullOrEmpty(own)) return path;
            string n = Path.GetFileNameWithoutExtension(path);
            // the company's number is the Blood Ravens' Fourth
            if (n.StartsWith("sm_rank_4thcompany", StringComparison.Ordinal)) return own.IndexOf("bloodravens", StringComparison.Ordinal) >= 0 ? path : null;
            bool chapter = n == "sons_of_horus" || n.StartsWith("chaos_", StringComparison.Ordinal) || (n.StartsWith("sm_", StringComparison.Ordinal) && !n.StartsWith("sm_rank", StringComparison.Ordinal))
                || (n.StartsWith("ork_", StringComparison.Ordinal) && !n.StartsWith("ork_glyphs", StringComparison.Ordinal)) || (n.StartsWith("eldar_", StringComparison.Ordinal) && !n.StartsWith("eldar_aspect", StringComparison.Ordinal));
            return !chapter ? path : own == "none" ? null : own;
        }

        /// <summary>
        /// Lays the badges on a painted diffuse as Dawn of War II's own shader does: a badge's coordinates are the skin's times the
        /// material's 2x2 matrix plus its shift, drawn once where they fall inside the badge, over the team colour.
        /// </summary>
        public static void PaintBadges(Color32[] px, int w, int h, string badges, string own)
        {
            if (string.IsNullOrEmpty(badges)) return;
            foreach (var one in badges.Split('|'))
            {
                var f = one.Split(';'); if (f.Length != 7) continue;
                string path = Worn(f[0], own);
                if (path == null || !Dow2Files.Exists(path)) continue;
                var v = f.Skip(1).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                var bp = Decode(Dow2Files.Read(path), path, 256, out int bw, out int bh);
                // the badge's four corners back on the skin: only those texels are walked
                float det = v[0] * v[3] - v[1] * v[2], u0 = 1f, u1 = 0f, v0 = 1f, v1 = 0f;
                for (int c = 0; c < 4; c++)
                {
                    float x = (c & 1) - v[4], y = (c >> 1) - v[5], u = (x * v[3] - y * v[2]) / det, t = (y * v[0] - x * v[1]) / det;
                    u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, t); v1 = Math.Max(v1, t);
                }
                int xa = Math.Max(0, (int)(u0 * w) - 1), xb = Math.Min(w - 1, (int)(u1 * w) + 1), ya = Math.Max(0, (int)(v0 * h) - 1), yb = Math.Min(h - 1, (int)(v1 * h) + 1);
                for (int y = ya; y <= yb; y++) for (int x = xa; x <= xb; x++)
                {
                    float u = (x + 0.5f) / w, t = (y + 0.5f) / h, bu = u * v[0] + t * v[2] + v[4], bv = u * v[1] + t * v[3] + v[5];
                    if (bu < 0f || bu >= 1f || bv < 0f || bv >= 1f) continue;
                    float sx = Mathf.Clamp(bu * bw - 0.5f, 0f, bw - 1.001f), sy = Mathf.Clamp(bv * bh - 0.5f, 0f, bh - 1.001f); int ix = (int)sx, iy = (int)sy; sx -= ix; sy -= iy;
                    float r = 0, g = 0, b = 0, a = 0;
                    for (int q = 0; q < 4; q++)
                    {
                        var s = bp[(iy + (q >> 1)) * bw + ix + (q & 1)]; float k = ((q & 1) == 0 ? 1f - sx : sx) * ((q >> 1) == 0 ? 1f - sy : sy) * s.a / 255f;
                        r += s.r * k; g += s.g * k; b += s.b * k; a += k;
                    }
                    if (a < 0.01f) continue;
                    // the armour's wear shows through the paint a little
                    var p = px[y * w + x]; float keep = 1f - a * 0.94f, over = 0.94f;
                    px[y * w + x] = new Color32(B((p.r * keep + r * over) / 255f), B((p.g * keep + g * over) / 255f), B((p.b * keep + b * over) / 255f), p.a);
                }
            }
        }

        static byte B(float v) => (byte)(v <= 0f ? 0 : v >= 1f ? 255 : (int)(v * 255f + 0.5f));

        static Texture2D Upload(Color32[] px, int w, int h, bool linear, string name)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, linear) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            t.SetPixels32(px);   // rows stay in DDS order, as Dow2Dds uploads them (the mesh UVs expect that)
            t.Apply(true, false);
            try { t.Compress(true); } catch { }
            t.Apply(false, true);
            return t;
        }

        /// <summary>
        /// A DDS (DXT1, DXT3, DXT5, or 32-bit uncompressed) decoded to RGBA, top row first, at the first mip no larger than maxSize.
        /// </summary>
        public static Color32[] Decode(byte[] d, string name, int maxSize, out int w, out int h)
        {
            var i = Dow2Dds.Probe(d, name);
            if (i.IsCube || i.IsVolume || i.IsDx10) throw new NotSupportedException(name + ": " + i);
            int skip = 0;
            while (skip < i.Mips - 1 && Math.Max(i.Width >> skip, i.Height >> skip) > maxSize) skip++;
            int o = i.DataOffset;
            for (int m = 0; m < skip; m++) o += Dow2Dds.MipBytes(i, m);
            w = Math.Max(1, i.Width >> skip); h = Math.Max(1, i.Height >> skip);
            if (o + Dow2Dds.MipBytes(i, skip) > d.Length) throw new InvalidDataException(name + ": truncated");
            var px = new Color32[w * h];
            if (i.FourCC == "DXT1" || i.FourCC == "DXT3" || i.FourCC == "DXT5")
            {
                int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4), step = i.FourCC == "DXT1" ? 8 : 16;
                int first = o, wide = w, tall = h;
                System.Threading.Tasks.Parallel.For(0, bh, () => (new Color32[4], new byte[16]), (by, _, own) =>
                {
                    var (col, alpha) = own;
                    for (int bx = 0, o = first + by * bw * step; bx < bw; bx++, o += step)
                    {
                        int c = i.FourCC == "DXT1" ? o : o + 8;
                        ushort c0 = BitConverter.ToUInt16(d, c), c1 = BitConverter.ToUInt16(d, c + 2);
                        col[0] = C565(c0); col[1] = C565(c1);
                        if (c0 > c1 || i.FourCC != "DXT1")
                        {
                            col[2] = Mix(col[0], col[1], 2, 1, 3); col[3] = Mix(col[0], col[1], 1, 2, 3);
                        }
                        else { col[2] = Mix(col[0], col[1], 1, 1, 2); col[3] = new Color32(0, 0, 0, 0); }
                        if (i.FourCC == "DXT5")
                        {
                            int a0 = d[o], a1 = d[o + 1];
                            ulong bits = 0; for (int k = 0; k < 6; k++) bits |= (ulong)d[o + 2 + k] << (8 * k);
                            for (int n = 0; n < 16; n++)
                            {
                                int code = (int)(bits >> (3 * n)) & 7, a;
                                if (code == 0) a = a0; else if (code == 1) a = a1;
                                else if (a0 > a1) a = ((8 - code) * a0 + (code - 1) * a1) / 7;
                                else if (code == 6) a = 0; else if (code == 7) a = 255;
                                else a = ((6 - code) * a0 + (code - 1) * a1) / 5;
                                alpha[n] = (byte)a;
                            }
                        }
                        else if (i.FourCC == "DXT3")
                            for (int n = 0; n < 16; n++) alpha[n] = (byte)(((d[o + n / 2] >> (4 * (n & 1))) & 15) * 17);
                        uint idx = BitConverter.ToUInt32(d, c + 4);
                        for (int py = 0; py < 4; py++)
                            for (int pxx = 0; pxx < 4; pxx++)
                            {
                                int x = bx * 4 + pxx, y = by * 4 + py, n = py * 4 + pxx;
                                if (x >= wide || y >= tall) continue;
                                var p = col[(int)(idx >> (2 * n)) & 3];
                                if (i.FourCC != "DXT1") p.a = alpha[n];
                                px[y * wide + x] = p;
                            }
                    }
                    return own;
                }, _ => { });
            }
            else if (i.FourCC == null && i.PixelBytes >= 3)
            {
                int pb = i.PixelBytes;
                int Sh(uint mask) { int s = 0; if (mask == 0) return -1; while (((mask >> s) & 1) == 0) s++; return s; }
                int rs = Sh(i.RMask), gs = Sh(i.GMask), bs = Sh(i.BMask), as_ = Sh(i.AMask);
                for (int n = 0; n < w * h; n++, o += pb)
                {
                    uint v = pb == 4 ? BitConverter.ToUInt32(d, o) : (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16);
                    px[n] = new Color32((byte)(rs < 0 ? 0 : v >> rs), (byte)(gs < 0 ? 0 : v >> gs), (byte)(bs < 0 ? 0 : v >> bs), (byte)(as_ < 0 ? 255 : v >> as_));
                }
            }
            else throw new NotSupportedException(name + ": " + i + " cannot be decoded on the CPU");
            return px;
        }

        static Color32 C565(ushort c)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            return new Color32((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)), 255);
        }

        static Color32 Mix(Color32 a, Color32 b, int wa, int wb, int div) =>
            new Color32((byte)((a.r * wa + b.r * wb) / div), (byte)((a.g * wa + b.g * wb) / div), (byte)((a.b * wa + b.b * wb) / div), 255);

        /// <summary>A DoW II UI picture (e.g. a wargear icon) as pixels, top row first, for the mod's emblem icons.</summary>
        public static Color32[] UiPixels(string path, out int w, out int h) => Decode(Dow2Files.Read(path), path, 4096, out w, out h);
    }
}
