using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using EntityStates;
using HarmonyLib;
using RoR2;
using RoR2.ContentManagement;
using RoR2.Skills;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Customize Titus: his armour in eight slots (sheets titusSlots / titusArmour), each piece swappable for one from Space Marine 2's
    /// armour-customisation models or a rigid Dawn of War II piece.
    ///  - His own model and the chapter skins are built with one mesh per slot and texture ("mesh_&lt;tex&gt;@&lt;slot&gt;"), so a slot hides alone.
    ///  - SM2 pieces share his skeleton: each is built from its model's object groups and grafted onto his bones by name (the way the chapter
    ///    skins put a helmet on a body), so it animates with him exactly as it does in SM2.
    ///  - DoW II pieces sit on a different (Biped) skeleton, so only one-bone pieces are used (heads, helmets, pauldrons, backpacks, halos): cut
    ///    by their strongest bone, fitted to the box of the piece they replace and bound rigidly to his matching bone.
    ///  - The choice of each slot is a hidden skill row on his body: the game's own Loadout networking takes it to every player and onto his
    ///    body in the run. It is mirrored in the config (section 08), which is the saved copy and is put back into the Loadout at start-up.
    ///  - Pieces take the chapter colours of the skin he wears (SM2 colour masks, DoW II team-colour masks).
    /// </summary>
    public static class TitusArmour
    {
        public sealed class Option
        {
            public string Id, Name, Note = "";
            public TitusArmourRow Row;          // null for the slot's default (his own piece)
            public GameObject Template;         // the built piece (inactive, under Prefabs.Holder); null for the default and "none" rows
            public SkillDef Def;
            public bool Default => Row == null;
            /// <summary>Whether this install has the piece. An option it lacks keeps its place in the list (the same on every machine, so a
            /// Loadout means the same piece to every player) but is skipped by the menu and worn as his own piece.</summary>
            public bool Available => Row == null || (Built && (Template || Row.Source == "none"));
            public bool KeepBase => Row != null && Row.KeepBase;
            public string Source => Row == null ? "Titus (SM2)" : Row.Source == "dow2" ? "Dawn of War II" : Row.Source == "sm2" ? "Space Marine 2" : "-";
        }
        public sealed class Slot
        {
            public TitusSlotsRow Row;
            public string Id => Row.Id;
            public readonly List<Option> Options = new List<Option>();
            public SkillFamily Family;
            internal AllyRegistry.Choice Cfg;
            public int Usable => Options.Count(o => o.Available);
            public Option Get(string id) => Options.FirstOrDefault(o => o.Id == id) ?? Options[0];
        }

        public static readonly List<Slot> Slots = new List<Slot>();
        public static string Error;
        /// <summary>The pieces were built ("Build armour pieces" on).</summary>
        public static bool Built;
        /// <summary>Options left out at load and why (also logged).</summary>
        public static readonly List<string> Dropped = new List<string>();
        public static Sm2Model.Stats Stats = new Sm2Model.Stats();
        static readonly FieldInfo famField = typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly TitusSlotsRow[] slotRows = Sheets.TitusSlots.Where(r => r.Enabled).OrderBy(r => r.Order).ToArray();
        static readonly string[][] slotMatch = slotRows.Select(r => r.Match.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray()).ToArray();
        public static bool Enabled => slotRows.Length > 0;

        /// <summary>The slot an SM2 object of Titus or a chapter skin belongs to (null: ask its parent; nothing: always shown).</summary>
        public static string SlotOfName(string name)
        {
            // the most specific pattern wins ("torso_r_greave" is a greave, "torso_l_gauntlet" stays with the torso); a tie goes to the earlier slot
            string best = null; int len = 0;
            for (int i = 0; i < slotRows.Length; i++)
                foreach (var m in slotMatch[i])
                    if (m.Length > len && name.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) { best = slotRows[i].Id; len = m.Length; }
            return best;
        }
        /// <summary>The groupOf for Sm2Model.Build of Titus's own model and the chapter skins.</summary>
        public static Func<string, string> BaseGroups => Enabled ? (Func<string, string>)SlotOfName : null;

        static HashSet<string> List(string s) => new HashSet<string>((s ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0 && x != "none"), StringComparer.Ordinal);

        // ------------------------------------------------------------------------------------------------ building the pieces
        /// <summary>
        /// Every enabled sheet row as an option, in sheet order, then builds the pieces (call after Titus's template and the skins are built).
        /// A piece that can't be built (its game or model missing) stays in the list unbuilt, with the reason logged.
        /// </summary>
        public static void BuildParts()
        {
            foreach (var r in slotRows)
            {
                var s = new Slot { Row = r };
                s.Options.Add(new Option { Id = "DEFAULT", Name = r.DefaultName, Note = "his own piece" });
                Slots.Add(s);
            }
            var rows = Sheets.TitusArmour.Where(r => r.Enabled && Slots.Any(s => s.Id == r.Slot)).OrderBy(r => r.Order).ToList();
            foreach (var r in rows)
                Slots.First(x => x.Id == r.Slot).Options.Add(new Option { Id = r.Id, Name = r.Name, Row = r, Note = r.Note == "none" ? "" : r.Note });
            var on = Plugin.Instance.Config.Bind(Section, "Build armour pieces", true,
                "Builds Titus's swappable armour pieces at start-up (reads each Space Marine 2 armour model once, about 3.4 GB, and adds some seconds to loading). Off: no Customize Titus menu. Needs a restart.");
            RiskOptions.Add(on, true);
            if (!on.Value) { Plugin.Log.LogInfo("Titus's armour pieces off in the settings"); return; }
            var t0 = DateTime.Now;
            var sv = Sheets.Survivor[0];
            int max = (int)sv.TextureMax, lod = Sm2Model.Detail(sv.Lod);
            var placeholder = Sm2Model.MakeMaterial("TitusArmourPlaceholder", Texture2D.whiteTexture);
            var built = new Dictionary<string, GameObject>();

            // --- Space Marine 2: one build per model (each model is read once), split into its pieces
            foreach (var g in rows.Where(r => r.Source == "sm2").GroupBy(r => r.Model))
            {
                var batch = g.ToList();
                try { BuildSm2Model(batch, max, lod, placeholder, built); }
                catch (Exception e) { foreach (var r in batch) Drop(r, "SM2 model " + r.Model + ": " + e.Message); }
                Content.Tidy(1100);
            }
            // --- Dawn of War II: rigid one-bone pieces
            var dow2 = rows.Where(r => r.Source == "dow2").ToList();
            if (dow2.Count > 0)
            {
                bool have = false;
                try { have = Dow2Files.EnsureIndexed(); } catch (Exception e) { Dow2Files.Error = e.Message; }
                if (!have) foreach (var r in dow2) Drop(r, "Dawn of War II not found (" + (Dow2Files.Error ?? "no install") + ")");
                else foreach (var r in dow2)
                    {
                        try { built[r.Id] = BuildDow2(r, built); }
                        catch (Exception e) { Drop(r, e.Message); }
                    }
            }
            foreach (var s in Slots)
                foreach (var o in s.Options)
                    if (o.Row != null && built.TryGetValue(o.Id, out var go) && go) o.Template = go;
            Built = true;
            Plugin.Log.LogInfo($"Titus's armour pieces built in {(DateTime.Now - t0).TotalSeconds:0.0}s: " + string.Join(", ", Slots.Select(s => $"{s.Row.Name} {s.Usable - 1}")) +
                $" ({Stats.Meshes} meshes, {Stats.Triangles} triangles)" + (Dropped.Count > 0 ? "; left out: " + string.Join("; ", Dropped) : ""));
        }

        static readonly Dictionary<string, Func<Vector3, Vector3>> dow2Maps = new Dictionary<string, Func<Vector3, Vector3>>();
        static void Drop(TitusArmourRow r, string why) { Dropped.Add(r.Id + " (" + why + ")"); }

        /// <summary>
        /// Every piece from one SM2 model in one build: meshes are made per object group ("mesh_&lt;tex&gt;@&lt;group&gt;"), then each piece is a
        /// copy keeping its own groups (a group may serve two pieces: a class's upper-arm plates are in its torso and in its arms).
        /// </summary>
        static void BuildSm2Model(List<TitusArmourRow> batch, int max, int lod, Material placeholder, Dictionary<string, GameObject> built)
        {
            var roots = new HashSet<string>(StringComparer.Ordinal);
            var exclude = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in batch) { roots.UnionWith(List(r.Roots)); roots.UnionWith(List(r.YieldRoots)); exclude.UnionWith(List(r.Exclude)); }
            var pack = Sm2Model.Build(batch[0].Model, "*", string.Join(",", exclude), max, Stats, out _, true, roots,
                _ => placeholder, null, lod: lod, groupOf: n => roots.Contains(n) ? n : null);
            try
            {
                foreach (var r in batch)
                {
                    var mine = List(r.Roots); var yields = List(r.YieldRoots);
                    var inst = UnityEngine.Object.Instantiate(pack, Prefabs.Holder, false);
                    inst.name = "TitusPart_" + r.Id;
                    int kept = 0;
                    foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        ParseMesh(smr.gameObject.name, out var tex, out var grp);
                        if (grp == null || !(mine.Contains(grp) || yields.Contains(grp))) { UnityEngine.Object.DestroyImmediate(smr.gameObject); continue; }
                        var tag = smr.gameObject.AddComponent<TitusPart>();
                        tag.Option = r.Id; tag.Tex = tex; tag.Yield = yields.Contains(grp);
                        kept++;
                    }
                    if (kept == 0) { UnityEngine.Object.DestroyImmediate(inst); Drop(r, "none of its object groups are in " + r.Model); continue; }
                    inst.SetActive(false);
                    built[r.Id] = inst;
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(pack); }
        }

        /// <summary>"mesh_&lt;tex&gt;@&lt;group&gt;" -> tex, group (null when the mesh has no group).</summary>
        internal static void ParseMesh(string name, out string tex, out string grp)
        {
            string s = name.StartsWith("mesh_", StringComparison.Ordinal) ? name.Substring(5) : name;
            int at = s.LastIndexOf('@');
            tex = at >= 0 ? s.Substring(0, at) : s;
            grp = at >= 0 ? s.Substring(at + 1) : null;
        }

        static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { var f = Find(t.GetChild(i), name); if (f) return f; }
            return null;
        }

        /// <summary>The model-space box of a set of renderers' meshes (SM2 meshes are in their model's space at bind).</summary>
        static List<Vector3> Points(IEnumerable<SkinnedMeshRenderer> smrs)
        {
            var pts = new List<Vector3>();
            foreach (var r in smrs) if (r && r.sharedMesh) pts.AddRange(r.sharedMesh.vertices);
            return pts;
        }
        static Vector3 Mean(List<Vector3> pts) { var c = Vector3.zero; foreach (var v in pts) c += v; return pts.Count > 0 ? c / pts.Count : c; }

        /// <summary>
        /// The angle in the x-y plane of a dome's outward normal: the axis along which its points spread least (smallest eigenvector of their
        /// covariance, by power iteration on trace·I − C), signed to point outward and up.
        /// </summary>
        static float DomeAngle(List<Vector3> pts)
        {
            var c = Mean(pts);
            double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var p in pts) { var d = p - c; xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z; }
            double tr = xx + yy + zz;
            double a = tr - xx, b = -xy, e = -xz, f = tr - yy, g = -yz, h = tr - zz;   // M = tr·I − C (symmetric)
            double nx = 0.3, ny = 0.5, nz = 0.8;
            for (int i = 0; i < 64; i++)
            {
                double mx = a * nx + b * ny + e * nz, my = b * nx + f * ny + g * nz, mz = e * nx + g * ny + h * nz;
                double len = Math.Sqrt(mx * mx + my * my + mz * mz); if (len < 1e-12) break;
                nx = mx / len; ny = my / len; nz = mz / len;
            }
            if (nx * Math.Sign(c.x) + ny < 0) { nx = -nx; ny = -ny; }
            return (float)Math.Atan2(ny, nx);
        }

        static Vector3 Flip(Vector3 v) => new Vector3(-v.x, v.y, v.z);
        static Bounds? Box(IEnumerable<Vector3> points)
        {
            // the 1st to 99th percentile on each axis: a few hanging seals or strips do not stretch the box of the piece itself
            var xs = new List<float>(); var ys = new List<float>(); var zs = new List<float>();
            foreach (var v in points) { xs.Add(v.x); ys.Add(v.y); zs.Add(v.z); }
            if (xs.Count == 0) return null;
            xs.Sort(); ys.Sort(); zs.Sort();
            int lo = (int)(xs.Count * 0.01f), hi = Math.Max(lo, (int)(xs.Count * 0.99f) - 1);
            var min = new Vector3(xs[lo], ys[lo], zs[lo]); var max = new Vector3(xs[hi], ys[hi], zs[hi]);
            var b = new Bounds((min + max) * 0.5f, max - min);
            return b;
        }

        /// <summary>
        /// A Dawn of War II piece: the triangles of a wargear model whose strongest bone is listed, fitted and bound to one SM2 bone.
        /// Dow2Model negates X on import, which leaves the mesh mirrored (Dow2Unit undoes it with a mirrored rig root); here the points are
        /// mirrored back as they are cut out, so a left pauldron is on the left and scars and emblems face the right way.
        /// </summary>
        static GameObject BuildDow2(TitusArmourRow r, Dictionary<string, GameObject> built)
        {
            var titus = Content.TitusTemplate ? Content.TitusTemplate.transform : null;
            if (!titus) throw new Exception("Titus's model is not built");
            var tgtBone = Find(titus, r.Bone);
            if (!tgtBone) throw new Exception("Titus has no bone " + r.Bone);
            if (!Dow2Files.Exists(r.Model)) throw new Exception("not in Dawn of War II: " + r.Model);
            var model = Dow2Model.Load(r.Model);
            var res = Dow2Model.Build(model, null, new Dow2Model.BuildOptions { Textures = false, Rigid = false, Template = Sm2Model.Template });
            var bones = List(r.Bones);
            var pieces = new List<(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tri, string dif, string team, string badges, string glow)>();
            Vector3? srcBone = null;
            try
            {
                foreach (var rend in res.Renderers)
                {
                    if (!(rend is SkinnedMeshRenderer smr) || !smr.sharedMesh) continue;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    var bw = smr.sharedMesh.boneWeights; var sb = smr.bones;
                    var bv = baked.vertices; var bn = baked.normals; var buv = smr.sharedMesh.uv; var tris = smr.sharedMesh.triangles;
                    var keep = new int[bv.Length];
                    for (int i = 0; i < bv.Length; i++)
                    {
                        int bi = i < bw.Length ? bw[i].boneIndex0 : -1;
                        var b = bi >= 0 && bi < sb.Length ? sb[bi] : null;
                        keep[i] = b && bones.Contains(b.name) ? 0 : -1;
                        if (keep[i] == 0 && srcBone == null) srcBone = Flip(res.Root.transform.InverseTransformPoint(b.position));
                    }
                    var p = (v: new List<Vector3>(), n: new List<Vector3>(), uv: new List<Vector2>(), tri: new List<int>(), dif: (string)null, team: (string)null, badges: (string)null, glow: (string)null);
                    for (int k = 0; k + 2 < tris.Length; k += 3)
                    {
                        int a = tris[k], b = tris[k + 1], c = tris[k + 2];
                        if (keep[a] < 0 || keep[b] < 0 || keep[c] < 0) continue;
                        foreach (int x in new[] { a, c, b })   // (mirrored back: the winding turns with it)
                        {
                            if (keep[x] == 0)
                            {
                                keep[x] = p.v.Count + 1;
                                p.v.Add(Flip(bv[x])); p.n.Add(x < bn.Length ? Flip(bn[x]) : Vector3.up); p.uv.Add(x < buv.Length ? buv[x] : Vector2.zero);
                            }
                            p.tri.Add(keep[x] - 1);
                        }
                    }
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (p.tri.Count == 0) continue;
                    var bm = res.Materials.FirstOrDefault(m => m.Unity == smr.sharedMaterial);
                    p.dif = bm?.Diffuse; p.team = bm?.Team; p.badges = Dow2Unit.BadgesOf(bm?.Source); p.glow = bm?.Emissive;
                    if (p.dif == null) continue;
                    pieces.Add(p);
                }
            }
            finally
            {
                foreach (var bm in res.Materials) if (bm.Unity) UnityEngine.Object.DestroyImmediate(bm.Unity);
                foreach (var rend in res.Renderers) if (rend is SkinnedMeshRenderer sr && sr.sharedMesh) UnityEngine.Object.DestroyImmediate(sr.sharedMesh);
                UnityEngine.Object.DestroyImmediate(res.Root);
            }
            if (pieces.Count == 0) throw new Exception("no triangles on " + r.Bones + " in " + r.Model);

            // --- fit (model space of Titus, Unity axes; the offline check in the README used the same steps)
            var restPos = titus.InverseTransformPoint(tgtBone.position);
            var restRot = Quaternion.Inverse(titus.rotation) * tgtBone.rotation;
            Func<Vector3, Vector3> Map;
            if (r.Fit == "follow")
            {
                // placed as in DoW II against another DoW II piece already fitted (a halo over its backpack)
                if (!dow2Maps.TryGetValue(r.FitTo, out Map)) throw new Exception("needs " + r.FitTo + ", which was not built");
            }
            else if (r.Fit == "bone")
            {
                if (srcBone == null) throw new Exception("no source bone");
                float sb = r.FitScale; var o = srcBone.Value;
                Map = v => restPos + (v - o) * sb + r.Offset;
            }
            else
            {
                List<Vector3> tgtPts = null;
                if (r.FitTo != "slot" && built.TryGetValue(r.FitTo, out var other) && other) tgtPts = Points(other.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                if (tgtPts == null || tgtPts.Count == 0)
                    tgtPts = Points(titus.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x => { ParseMesh(x.name, out _, out var gname); return gname == r.Slot; }));
                if (tgtPts.Count == 0) throw new Exception("Titus has no " + r.Slot + " to fit to");
                var tgt = Box(tgtPts).Value;
                var raw = pieces.SelectMany(p => p.v).ToList();
                var src0 = Box(raw).Value;
                if (Mathf.Abs(tgt.center.x) > 0.05f && Mathf.Abs(src0.center.x) > 0.05f && Mathf.Sign(tgt.center.x) != Mathf.Sign(src0.center.x))
                    throw new Exception("the piece is on the other side of the body from " + r.Slot);
                Func<Vector3, Vector3> pre = v => v;
                if (r.Fit == "pad")
                {
                    // DoW II's rest pose holds the arms at another angle than Titus's: turn the pauldron about the front axis so its
                    // dome faces the way his does (each dome's outward normal is its least-spread axis)
                    var cs = Mean(raw);
                    float roll = DomeAngle(tgtPts) - DomeAngle(raw);
                    var q = Quaternion.AngleAxis(roll * Mathf.Rad2Deg, Vector3.forward);
                    pre = v => cs + q * (v - cs);
                }
                var src = Box(raw.Select(pre)).Value;
                float sc;
                switch (r.Fit)
                {
                    case "box": case "pad": sc = (tgt.size.x / Mathf.Max(0.01f, src.size.x) + tgt.size.y / Mathf.Max(0.01f, src.size.y) + tgt.size.z / Mathf.Max(0.01f, src.size.z)) / 3f * r.FitScale; break;
                    default: sc = tgt.size.y / Mathf.Max(0.01f, src.size.y) * r.FitScale; break;
                }
                sc = Mathf.Clamp(sc, 0.4f, 2.5f);
                if (r.Fit == "back")
                    // the side against his back (largest z) where his own backpack's is
                    Map = v => { var u = pre(v); return new Vector3((u.x - src.center.x) * sc + tgt.center.x, (u.y - src.center.y) * sc + tgt.center.y, (u.z - src.max.z) * sc + tgt.max.z) + r.Offset; };
                else Map = v => (pre(v) - src.center) * sc + tgt.center + r.Offset;
            }
            dow2Maps[r.Id] = Map;

            // --- the piece: one renderer per DoW II material, every vertex on the one SM2 bone
            var root = new GameObject("TitusPart_" + r.Id);
            root.transform.SetParent(Prefabs.Holder, false);
            var boneGo = new GameObject(r.Bone).transform;
            boneGo.SetParent(root.transform, false);
            boneGo.localPosition = restPos; boneGo.localRotation = restRot;
            var bind = Matrix4x4.TRS(restPos, restRot, Vector3.one).inverse;
            foreach (var p in pieces)
            {
                var mesh = new Mesh { name = "TitusPart_" + r.Id };
                mesh.SetVertices(p.v.Select(Map).ToList());
                var zero = Map(Vector3.zero);
                mesh.SetNormals(p.n.Select(n => (Map(n) - zero).normalized).ToList());   // the model's own normals (Map is a turn, one scale and a shift)
                mesh.SetUVs(0, p.uv);
                var tri = p.tri.ToArray();
                mesh.SetTriangles(tri, 0);
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1f }, p.v.Count).ToArray();
                mesh.bindposes = new[] { bind };
                mesh.RecalculateBounds();
                var go = new GameObject("mesh_dow2@" + r.Id);
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh; smr.bones = new[] { boneGo }; smr.rootBone = boneGo;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.5f);
                smr.updateWhenOffscreen = false;
                smr.sharedMaterial = Sm2Model.Template;
                var tag = go.AddComponent<TitusPart>();
                tag.Option = r.Id; tag.Dow2Field = r.Dow2Field; tag.Dow2Diffuse = p.dif; tag.Dow2Team = p.team; tag.Dow2Badges = p.badges; tag.Dow2Glow = p.glow;
                Stats.Meshes++; Stats.Triangles += tri.Length / 3;
            }
            root.SetActive(false);
            return root;
        }

        // ------------------------------------------------------------------------------------------------ Loadout rows
        /// <summary>Each slot's hidden Loadout row on Titus (after his own rows, so saved Loadouts keep their picks).</summary>
        public static void BuildSkills(ContentPack pack, GameObject titusBody)
        {
            var sv = Sheets.Survivor[0];
            var icon = Icons.SkinIcon(new Color(sv.Color.x, sv.Color.y, sv.Color.z), sv.Insignia);
            foreach (var s in Slots)
            {
                if (s.Options.Count < 2) continue;
                foreach (var o in s.Options)
                {
                    var def = ScriptableObject.CreateInstance<SkillDef>();
                    def.skillName = "TITUS_CUSTOM_" + s.Id.ToUpperInvariant() + "_" + o.Id;
                    (def as ScriptableObject).name = def.skillName;
                    def.skillNameToken = Tokens.Add(def.skillName + "_NAME", o.Name);
                    def.skillDescriptionToken = Tokens.Add(def.skillName + "_DESC", $"{s.Row.Name}: {o.Name}.");
                    def.icon = icon;
                    def.activationStateMachineName = "Body";
                    def.activationState = new SerializableEntityStateType(typeof(Idle));
                    def.baseMaxStock = 1; def.rechargeStock = 1; def.requiredStock = 1; def.stockToConsume = 0; def.baseRechargeInterval = 0f;
                    def.isCombatSkill = false;
                    pack.skillDefs.Add(new[] { def });
                    o.Def = def;
                }
                var fam = ScriptableObject.CreateInstance<SkillFamily>();
                (fam as ScriptableObject).name = "TitusCustom" + s.Id + "Family";
                fam.variants = s.Options.Select(o => new SkillFamily.Variant { skillDef = o.Def, viewableNode = new ViewablesCatalog.Node("TITUS_CUSTOM_" + s.Id + "_" + o.Id, false, null) }).ToArray();
                pack.skillFamilies.Add(new[] { fam });
                s.Family = fam;
                var gs = titusBody.AddComponent<GenericSkill>();
                gs.skillName = "Custom" + s.Id;
                gs.loadoutTitleToken = Tokens.Add("TITUS_CUSTOM_ROW_" + s.Id, s.Row.Name);
                gs.hideInCharacterSelect = true; gs.hideInLoadoutSelect = true;
                famField.SetValue(gs, fam);
            }
        }

        /// <summary>The option a body wears in a slot (its Loadout pick).</summary>
        public static Option ChoiceOf(CharacterBody b, Slot s)
        {
            if (!b || !s.Family) return s.Options[0];
            foreach (var gs in b.GetComponents<GenericSkill>())
            {
                if (!gs || gs.skillFamily != s.Family) continue;
                var def = gs.skillDef ?? gs.baseSkill;
                return s.Options.FirstOrDefault(o => o.Def == def) ?? s.Options[0];
            }
            return s.Options[0];
        }

        static BodyIndex titusIndex = BodyIndex.None;
        static BodyIndex TitusIndex => titusIndex != BodyIndex.None ? titusIndex : (titusIndex = Content.BodyPrefab ? BodyCatalog.FindBodyIndex(Content.BodyPrefab) : BodyIndex.None);
        static int SkillSlot(Slot s)
        {
            var bi = TitusIndex;
            if (bi == BodyIndex.None || !s.Family) return -1;
            var slots = BodyCatalog.GetBodyPrefabSkillSlots(bi);
            for (int i = 0; i < slots.Length; i++) if (slots[i] && slots[i].skillFamily == s.Family) return i;
            return -1;
        }

        /// <summary>The variant of each slot in a NetworkUser's Loadout (lobby displays).</summary>
        internal static bool Read(NetworkUser nu, Dictionary<string, int> into)
        {
            if (!nu || !nu.networkLoadout || TitusIndex == BodyIndex.None) return false;
            var lo = Loadout.RequestInstance();
            try
            {
                nu.networkLoadout.CopyLoadout(lo);
                foreach (var s in Slots)
                {
                    int si = SkillSlot(s);
                    if (si < 0) continue;
                    into[s.Id] = (int)lo.bodyLoadoutManager.GetSkillVariant(TitusIndex, si);
                }
                return true;
            }
            finally { Loadout.ReturnInstance(lo); }
        }

        /// <summary>The variant of each slot in a Loadout (a master's).</summary>
        internal static bool Read(Loadout lo, Dictionary<string, int> into)
        {
            if (lo == null || TitusIndex == BodyIndex.None) return false;
            foreach (var s in Slots)
            {
                int si = SkillSlot(s);
                if (si >= 0) into[s.Id] = (int)lo.bodyLoadoutManager.GetSkillVariant(TitusIndex, si);
            }
            return true;
        }

        /// <summary>Puts a slot's choice into the local player's Loadout (saved with the profile and networked by the game).</summary>
        /// <summary>Counts the picks made on this machine: worn at once, without waiting for the next look at the Loadout.</summary>
        public static int Changes;
        public static void Push(Slot s, int index)
        {
            var prof = LocalUserManager.GetFirstLocalUser()?.userProfile;
            int si = SkillSlot(s);
            if (prof == null || si < 0) return;
            index = Mathf.Clamp(index, 0, s.Options.Count - 1);
            var lo = Loadout.RequestInstance();
            try
            {
                prof.CopyLoadout(lo);
                if (lo.bodyLoadoutManager.GetSkillVariant(TitusIndex, si) == (uint)index) return;
                lo.bodyLoadoutManager.SetSkillVariant(TitusIndex, si, (uint)index);
                prof.SetLoadout(lo); Changes++;
            }
            finally { Loadout.ReturnInstance(lo); }
        }

        /// <summary>A slot's choice from the menu: the config (the saved copy) and the Loadout.</summary>
        public static void Set(Slot s, int index)
        {
            index = Mathf.Clamp(index, 0, s.Options.Count - 1);
            s.Cfg?.Set(index);
            Push(s, index);
        }
        public static int Current(Slot s) => s.Cfg != null ? Mathf.Clamp(s.Cfg.Index, 0, s.Options.Count - 1) : 0;

        // ------------------------------------------------------------------------------------------------ settings
        public const string Section = "08 Titus Armour";
        static bool bound;
        /// <summary>One dropdown per slot in the settings (Risk of Options shows them on the mod's page); called once content is loaded.</summary>
        public static void Bind()
        {
            if (bound || !Built) return;   // (pieces off in the settings: no menu, and the saved choices stay as they are)
            bound = true;
            foreach (var s in Slots)
            {
                if (s.Options.Count < 2) continue;
                s.Cfg = AllyRegistry.Choice.Make(Section, s.Row.Name.Replace("/", "and"), s.Options.Select(o => o.Name).ToList(), 0,
                    $"Titus's {s.Row.Name.ToLowerInvariant()} (also set in Customize Titus at character select). Applies at once, in the lobby and in a run.");
            }
            Plugin.Instance.Config.SettingChanged += (_, e) =>
            {
                foreach (var s in Slots) if (s.Cfg != null && s.Cfg.Entry == e.ChangedSetting) Push(s, Current(s));
            };
            if (!Plugin.Instance.gameObject.GetComponent<TitusArmourMenu>()) Plugin.Instance.gameObject.AddComponent<TitusArmourMenu>();
        }

        /// <summary>The saved config put into the Loadout (once a profile is loaded, and again on entering a lobby).</summary>
        public static void PushAll() { foreach (var s in Slots) if (s.Cfg != null) Push(s, Current(s)); }

        // ------------------------------------------------------------------------------------------------ paint
        public struct Look { public string Id; public Color Primary, Secondary, DecalTint; public string Decal, Badge; public bool Own; }
        static Color Rgb(Vector3 v) => new Color(v.x / 255f, v.y / 255f, v.z / 255f, 1f);
        public static Look LookOf(string id)
        {
            var sk = Sheets.Skins.FirstOrDefault(r => r.Id == id);
            var sv = Sheets.Survivor[0];
            return sk == null
                ? new Look { Id = "DEFAULT", Primary = Rgb(sv.PaintPrimary), Secondary = Rgb(sv.PaintSecondary), Decal = sv.PaintDecal, DecalTint = Rgb(sv.PaintDecalTint), Badge = sv.PaintBadge, Own = true }
                : new Look { Id = sk.Id, Primary = Rgb(sk.Primary), Secondary = Rgb(sk.Secondary), Decal = sk.Decal, DecalTint = Rgb(sk.DecalTint), Badge = sk.Badge };
        }

        static readonly Dictionary<(string, string), Material> paints = new Dictionary<(string, string), Material>();
        static readonly HashSet<string> PauldronDecal = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ch_lpd", "ch_rpd" };
        static readonly HashSet<string> OtherDecal = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ch_lgd", "ch_rgd" };

        /// <summary>A piece's material in a look's colours (null: leave that mesh off). Made on first use and kept.</summary>
        public static Material Paint(TitusPart tag, Look look)
        {
            bool dow2 = !string.IsNullOrEmpty(tag.Dow2Diffuse);   // (a copied component holds "" where it had null)
            string key = dow2 ? "dow2|" + tag.Dow2Diffuse + "|" + tag.Dow2Badges + "|" + tag.Dow2Field : tag.Tex;
            if (paints.TryGetValue((key, look.Id), out var have)) return have;
            Material m = null;
            int max = (int)Sheets.Survivor[0].TextureMax;
            try
            {
                if (dow2)
                {
                    // (a backpack is all in the plate's colour, and is painted twice as bright as the armour its picture is shared with)
                    bool whole = tag.Dow2Field == "whole";
                    var plate = whole ? new Color(look.Primary.r * 0.42f, look.Primary.g * 0.42f, look.Primary.b * 0.42f) : look.Primary;
                    var tc = new Dow2Unit.TeamColours { Primary = plate, Trim = whole ? plate : look.Secondary, Badge = look.Badge,
                        Secondary = whole || tag.Dow2Field == "plate" ? plate : tag.Dow2Field == "sergeant" && look.Own ? new Color(0.46f, 0.07f, 0.055f) : look.Secondary };
                    Texture tex = !string.IsNullOrEmpty(tag.Dow2Team) || !string.IsNullOrEmpty(tag.Dow2Badges) ? (Texture)Dow2Unit.TintedDiffuse(tag.Dow2Diffuse, string.IsNullOrEmpty(tag.Dow2Team) ? null : tag.Dow2Team, 1024, tc, tag.Dow2Badges) : Dow2Dds.Load(tag.Dow2Diffuse, 1024, false);
                    m = Sm2Model.MakeMaterial("custom_" + System.IO.Path.GetFileNameWithoutExtension(tag.Dow2Diffuse) + "_" + look.Id, tex);
                    Dow2Unit.Face(m, tag.Dow2Diffuse);
                    Dow2Unit.Glow(m, tag.Dow2Diffuse, tag.Dow2Glow, 1024);
                }
                else if (OtherDecal.Contains(tag.Tex)) m = null;
                else if (PauldronDecal.Contains(tag.Tex))
                {
                    if (look.Decal != "none" && Pct.Exists(look.Decal))
                    {
                        m = Sm2Model.MakeMaterial("custom_decal_" + look.Id, Pct.Load(look.Decal, max, false));
                        if (m.HasProperty("_EnableCutout")) { m.SetFloat("_EnableCutout", 1f); m.EnableKeyword("CUTOUT"); m.color = look.DecalTint; }
                        else m = null;
                    }
                }
                else if (look.Own && Pct.Exists(tag.Tex) && Pct.Exists(tag.Tex + "_cc") && Skins.IsBlue(Pct.Load(tag.Tex, max, false), Pct.Load(tag.Tex + "_cc", max, true)))
                    m = Sm2Model.DefaultMaterial(tag.Tex, max, Stats);   // (SM2 keeps its parts in Ultramarines paint: nothing to paint over)
                else if (Pct.Exists(tag.Tex) && Pct.Exists(tag.Tex + "_cc"))
                {
                    m = Sm2Model.MakeMaterial("custom_" + tag.Tex + "_" + look.Id, Skins.Paint(Pct.Load(tag.Tex, max, false), Pct.Load(tag.Tex + "_cc", max, true), look.Primary, look.Secondary));
                    Sm2Model.Relief(m, tag.Tex, max, -1, Stats);
                }
                else
                {
                    // no colour mask (Titus's own pieces): his Ultramarines blue, turned to the chapter colour on a chapter skin
                    m = Sm2Model.DefaultMaterial(tag.Tex, max, Stats);
                    if (!look.Own && m) m = SquadPaint.Repaint(m, look.Primary, 0.48f).Item1;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Titus armour paint {key} ({look.Id}): {e.Message}"); m = null; }
            if (m && m.name.StartsWith("SM2_custom_")) EdgeLight.On(m, EdgeLight.For(look.Primary) * (tag.Dow2Field == "whole" ? 0.5f : 1f));
            paints[(key, look.Id)] = m;
            return m;
        }
    }

    /// <summary>Marks a mesh of a customisation piece: whose it is and what it is drawn with.</summary>
    public sealed class TitusPart : MonoBehaviour
    {
        public string Option, Tex, Dow2Diffuse, Dow2Team, Dow2Badges, Dow2Glow, Dow2Field;
        public bool Yield;
    }

    /// <summary>
    /// On each of Titus's looks (his own model and each chapter skin, in the run and in the lobby): wears the pieces his Loadout picks,
    /// hiding the slot's own meshes and grafting the chosen piece onto this look's skeleton the first time it is worn.
    /// </summary>
    public sealed class TitusArmourWear : MonoBehaviour
    {
        public string LookId = "DEFAULT";
        public bool IsDisplay;
        /// <summary>Test/menu: what this look wears now, slot -> option id.</summary>
        public readonly Dictionary<string, string> Worn = new Dictionary<string, string>();

        sealed class Inst { public readonly List<GameObject> Meshes = new List<GameObject>(); public readonly List<GameObject> Yielding = new List<GameObject>(); }
        Dictionary<string, List<GameObject>> own;
        Dictionary<string, Transform> nodes;
        readonly Dictionary<string, Inst> made = new Dictionary<string, Inst>();
        readonly HashSet<Renderer> partRenderers = new HashSet<Renderer>();
        readonly Dictionary<string, int> want = new Dictionary<string, int>();
        CharacterModel cm; CharacterModel.RendererInfo[] lastInfos; bool dirty;
        TitusArmour.Look look; bool lookSet;
        float nextRead, hurry; int seen;
        CharacterSelectSurvivorPreviewDisplayController previewCtl;
        RoR2.SurvivorMannequins.SurvivorMannequinSlotController slotCtl;

        void Init()
        {
            own = new Dictionary<string, List<GameObject>>();
            nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
            for (int i = 0; i < transform.childCount; i++)
            {
                var c = transform.GetChild(i);
                if (c.GetComponent<SkinnedMeshRenderer>())
                {
                    TitusArmour.ParseMesh(c.name, out _, out var slot);
                    if (slot != null && TitusArmour.Slots.Any(s => s.Id == slot)) { if (!own.TryGetValue(slot, out var l)) own[slot] = l = new List<GameObject>(); l.Add(c.gameObject); }
                }
            }
            // breadth first: the skeleton's own bones before anything nested in its weapon sockets
            var q = new Queue<Transform>();
            for (int i = 0; i < transform.childCount; i++) q.Enqueue(transform.GetChild(i));
            while (q.Count > 0)
            {
                var t = q.Dequeue();
                if (!t.GetComponent<Renderer>() && !nodes.ContainsKey(t.name)) nodes[t.name] = t;
                for (int i = 0; i < t.childCount; i++) q.Enqueue(t.GetChild(i));
            }
        }

        void LateUpdate()
        {
            if (TitusArmour.Slots.Count == 0) return;
            if (own == null) Init();
            if (!lookSet) { look = TitusArmour.LookOf(LookId); lookSet = true; }
            if (!cm) cm = GetComponentInParent<CharacterModel>();
            if (Time.unscaledTime >= nextRead || seen != TitusArmour.Changes)
            {
                if (seen != TitusArmour.Changes) { seen = TitusArmour.Changes; hurry = Time.unscaledTime + 1f; }   // (his player's Loadout may take a moment to come round)
                nextRead = Time.unscaledTime + (Time.unscaledTime < hurry ? 0.05f : IsDisplay ? 0.2f : 0.5f);
                Want();
                foreach (var s in TitusArmour.Slots)
                {
                    int i = want.TryGetValue(s.Id, out var v) ? Mathf.Clamp(v, 0, s.Options.Count - 1) : 0;
                    var o = s.Options[i].Available ? s.Options[i] : s.Options[0];
                    if (!Worn.TryGetValue(s.Id, out var was) || was != o.Id) Wear(s, o);
                }
            }
            if (cm && (dirty || cm.baseRendererInfos != lastInfos)) SyncModel();
        }

        /// <summary>The variant per slot: the body's Loadout in a run, the lobby slot's player's Loadout on a display.</summary>
        void Want()
        {
            want.Clear();
            var body = cm ? cm.body : null;
            if (body)
            {
                // a player's Titus: his player's networked Loadout (what every client has for every player, as the lobby does);
                // otherwise his master's Loadout, then the body's own rows
                var pcmc = body.master ? body.master.playerCharacterMasterController : null;
                if (pcmc && TitusArmour.Read(pcmc.networkUser, want)) return;
                if (body.master && TitusArmour.Read(body.master.loadout, want)) return;
                foreach (var s in TitusArmour.Slots) want[s.Id] = s.Options.IndexOf(TitusArmour.ChoiceOf(body, s));
                return;
            }
            if (!previewCtl) previewCtl = GetComponentInParent<CharacterSelectSurvivorPreviewDisplayController>();
            if (!slotCtl) slotCtl = GetComponentInParent<RoR2.SurvivorMannequins.SurvivorMannequinSlotController>();
            var nu = previewCtl && previewCtl.networkUser ? previewCtl.networkUser : slotCtl && slotCtl.networkUser ? slotCtl.networkUser : null;
            if (!nu) nu = LocalUserManager.GetFirstLocalUser()?.currentNetworkUser;
            if (!TitusArmour.Read(nu, want))
                // no player yet (the menu's own preview before a lobby exists): the saved choices
                foreach (var s in TitusArmour.Slots) want[s.Id] = TitusArmour.Current(s);
        }

        void Wear(TitusArmour.Slot s, TitusArmour.Option o)
        {
            if (Worn.TryGetValue(s.Id, out var was) && made.TryGetValue(was, out var old)) foreach (var g in old.Meshes) if (g) g.SetActive(false);
            bool hideOwn = !o.Default && !o.KeepBase;
            if (o.Template)
            {
                if (!made.TryGetValue(o.Id, out var inst)) made[o.Id] = inst = Make(o);
                foreach (var g in inst.Meshes) if (g) g.SetActive(true);
                // a piece with nothing it can draw never leaves the slot empty: his own piece stays on
                if (inst.Meshes.Count == 0) { hideOwn = false; Plugin.Log.LogWarning($"Titus armour: {o.Id} has nothing to draw on {LookId}; his own {s.Id} kept"); }
            }
            if (own.TryGetValue(s.Id, out var mine)) foreach (var g in mine) if (g) g.SetActive(!hideOwn);
            Worn[s.Id] = o.Id;
            // a torso's own upper-arm plates step aside for swapped arms
            foreach (var kv in Worn)
            {
                var ss = TitusArmour.Slots.First(x => x.Id == kv.Key);
                var oo = ss.Get(kv.Value);
                if (oo.Row == null || oo.Row.YieldTo == "none" || !made.TryGetValue(oo.Id, out var inst)) continue;
                // Titus's own upper arms are part of his torso; a chapter skin's are in its arms slot, so there they always give way
                bool other = !look.Own || (Worn.TryGetValue(oo.Row.YieldTo, out var w) && w != "DEFAULT");
                foreach (var g in inst.Yielding) if (g) g.SetActive(!other);
            }
            dirty = true;
        }

        Inst Make(TitusArmour.Option o)
        {
            var inst = new Inst();
            var part = Instantiate(o.Template, transform, false);
            part.transform.localPosition = Vector3.zero; part.transform.localRotation = Quaternion.identity; part.transform.localScale = Vector3.one;
            var smrs = part.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Sm2Model.Graft(gameObject, nodes, part);
            foreach (var r in smrs)
            {
                if (!r) continue;
                var tag = r.GetComponent<TitusPart>();
                var m = tag ? TitusArmour.Paint(tag, look) : null;
                if (!m) { r.gameObject.SetActive(false); continue; }
                r.sharedMaterial = m;
                r.gameObject.layer = gameObject.layer;
                inst.Meshes.Add(r.gameObject);
                if (tag.Yield) inst.Yielding.Add(r.gameObject);
                partRenderers.Add(r);
            }
            return inst;
        }

        /// <summary>The game's CharacterModel draws (and overlays) the pieces worn: they join its renderer list, the hidden ones leave it.</summary>
        void SyncModel()
        {
            var list = (cm.baseRendererInfos ?? Array.Empty<CharacterModel.RendererInfo>()).Where(i => !(i.renderer && partRenderers.Contains(i.renderer))).ToList();
            foreach (var r in partRenderers)
                if (r && r.gameObject.activeSelf)
                    list.Add(new CharacterModel.RendererInfo { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, ignoreOverlays = false });
            cm.baseRendererInfos = list.ToArray();
            lastInfos = cm.baseRendererInfos;
            dirty = false;
        }
    }

    /// <summary>
    /// The Customize Titus menu, at character select while Titus is picked: each slot steps through its pieces (with the game each comes
    /// from), the lobby model turns for a look from every side, and Reset puts a slot (or all) back to his own armour.
    /// This component watches the lobby; the window itself (<see cref="TitusArmourWindow"/>) is only enabled while Titus is picked there.
    /// </summary>
    public sealed class TitusArmourMenu : MonoBehaviour
    {
        float next; bool pushedOnce; RoR2.UI.CharacterSelectController lastLobby, csc;
        static readonly FieldInfo survivorField = AccessTools.Field(typeof(RoR2.UI.CharacterSelectController), "currentSurvivorDef");
        public TitusArmourWindow Window { get; private set; }

        void Awake() { Window = gameObject.AddComponent<TitusArmourWindow>(); Window.enabled = false; }

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.25f;
            // (the search only runs while a lobby is up: in a run there is nothing to find)
            if (!PreGameController.instance) csc = null;
            else if (!csc) csc = FindObjectOfType<RoR2.UI.CharacterSelectController>();
            // the saved choices into the Loadout: once a profile is there, and again whenever a lobby opens
            if ((!pushedOnce || (csc && csc != lastLobby)) && LocalUserManager.GetFirstLocalUser()?.userProfile != null) { TitusArmour.PushAll(); pushedOnce = true; lastLobby = csc; }
            bool titus = csc && csc.isActiveAndEnabled && survivorField != null && Content.Survivor && survivorField.GetValue(csc) as SurvivorDef == Content.Survivor;
            if (Window.enabled != titus) Window.enabled = titus;
        }
    }

    /// <summary>The Customize Titus button and window.</summary>
    public sealed class TitusArmourWindow : MonoBehaviour
    {
        public bool Open { get; private set; }
        Rect win = new Rect(0, 0, 610, 10); bool placed;
        float yaw; string note = "";
        GUIStyle mid, frame, button, arrow, text, small, title, track, thumb; Texture2D frameTex;
        RectTransform blocker;

        public void Show(bool on) { if (Open == on) return; Open = on; if (!on) Turn(0f); if (blocker && !on) blocker.gameObject.SetActive(false); }
        void OnDisable() => Show(false);
        void OnDestroy() { if (blocker) Destroy(blocker.root.gameObject); }

        void Turn(float y)
        {
            yaw = y;
            foreach (var tv in FindObjectsOfType<TitusVisual>())
                if (tv && tv.IsDisplay && tv.transform.parent) tv.transform.parent.localRotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>An unseen panel of the game's own UI under the window: clicks on the window stop there instead of also pressing what is beneath it.</summary>
        void Block(Rect px)
        {
            if (!blocker)
            {
                var c = new GameObject("CustomizeTitusBlocker", typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
                DontDestroyOnLoad(c);
                var canvas = c.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 30000;
                var go = new GameObject("Panel", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                go.transform.SetParent(c.transform, false);
                var img = go.GetComponent<UnityEngine.UI.Image>(); img.color = Color.clear; img.raycastTarget = true;
                blocker = (RectTransform)go.transform;
                blocker.anchorMin = blocker.anchorMax = blocker.pivot = new Vector2(0f, 1f);
            }
            if (!blocker.gameObject.activeSelf) blocker.gameObject.SetActive(true);
            blocker.anchoredPosition = new Vector2(px.x, -px.y); blocker.sizeDelta = px.size;
        }
        /// <summary>Test: whether a click in the middle of the window reaches the blocker first.</summary>
        internal string TopAtWindow()
        {
            if (!blocker) return "no blocker";
            var es = UnityEngine.EventSystems.EventSystem.current ?? FindObjectOfType<UnityEngine.EventSystems.EventSystem>();
            if (!es) return "no event system";
            var corners = new Vector3[4]; blocker.GetWorldCorners(corners);
            var hits = new List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(new UnityEngine.EventSystems.PointerEventData(es) { position = (corners[0] + corners[2]) * 0.5f }, hits);
            return hits.Count == 0 ? "nothing hit" : hits[0].gameObject == blocker.gameObject ? "blocked" : hits[0].gameObject.name;
        }

        void OnGUI()
        {
            float k = Mathf.Max(0.75f, Screen.height / 1080f);
            var keep = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float w = Screen.width / k, h = Screen.height / k;
            if (!Open)
            {
                // beside Ready (the panels left and right are full of the game's own buttons)
                Frame();
                var at = new Rect(w * 0.555f, h * 0.845f, 230f, 48f);
                bool own = Lettering.Usable, hit = GUI.Button(at, own ? "" : "CUSTOMIZE TITUS", button);
                if (own) Lettering.Draw(at, "CUSTOMIZE TITUS", 17, Parchment, TextAnchor.MiddleCenter);
                if (hit) Show(true);
            }
            else
            {
                // over the survivor's description text, clear of the character and the artifact toggles
                if (!placed) { win.x = Mathf.Max(20f, w * 0.06f); win.y = h * 0.39f; placed = true; }
                win = GUILayout.Window(0x7171A5, win, Draw, GUIContent.none, Frame());
                if (Open && Event.current.type == EventType.Repaint) Block(new Rect(win.x * k, win.y * k, win.width * k, win.height * k));
            }
            GUI.matrix = keep;
        }

        static Texture2D Plate(int n, int edge, Color top, Color bottom, Color metal, bool rivets)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                int e = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
                Color c = Color.Lerp(bottom, top, y / (n - 1f));
                if (e < edge)
                {
                    // a bevelled metal edge: lit from above, dark on its lines
                    float k = e == 0 || e == edge - 1 ? 0.35f : y > n / 2 && n - 1 - y == e ? 1.2f : y == e ? 0.6f : 0.85f;
                    c = new Color(metal.r * k, metal.g * k, metal.b * k, 1f);
                }
                else if (e == edge) c = Color.Lerp(c, Color.black, 0.45f);
                if (rivets)
                {
                    float rx = Mathf.Min(x, n - 1 - x) - (edge + 5f), ry = Mathf.Min(y, n - 1 - y) - (edge + 5f), r = Mathf.Sqrt(rx * rx + ry * ry);
                    if (r < 2.6f) { float k = 0.75f + 0.12f * (y > n / 2 ? ry * -1f : ry); c = new Color(metal.r * k, metal.g * k, metal.b * k, 1f); }
                }
                t.SetPixel(x, y, c);
            }
            t.Apply(); return t;
        }
        static readonly Color Brass = new Color(0.78f, 0.62f, 0.3f), Parchment = new Color(0.93f, 0.88f, 0.74f);
        static void All(GUIStyle s, Color c) { foreach (var st in new[] { s.normal, s.onNormal, s.focused, s.onFocused, s.active, s.onActive, s.hover, s.onHover }) st.textColor = c; }

        /// <summary>The menu's look: blue ceramite plates in brass, parchment lettering in the game's own typeface.</summary>
        /// <summary>A line of the window: in Space Marine 2's lettering where it can be drawn (Lettering), else in the plain one.</summary>
        static void Words(string t, GUIStyle st, params GUILayoutOption[] size)
        {
            if (!Lettering.Usable) { GUILayout.Label(t, st, size); return; }
            Write(GUILayoutUtility.GetRect(GUIContent.none, st, size), t, st, st.normal.textColor);
        }
        /// <summary>A line as wide as the window, as tall as it needs.</summary>
        static void Para(string t, GUIStyle st)
        {
            if (!Lettering.Usable) { GUILayout.Label(t, st); return; }
            var r = GUILayoutUtility.GetRect(GUIContent.none, st, GUILayout.ExpandWidth(true), GUILayout.Height(Lettering.Height(t, st.fontSize, 620f)));
            Lettering.Draw(r, t, st.fontSize, st.normal.textColor, st.alignment, true);
        }
        static bool Press(string t, GUIStyle st, bool held, params GUILayoutOption[] size)
        {
            string shown = Lettering.Usable ? "" : t;
            bool hit = held ? GUILayout.RepeatButton(shown, st, size) : GUILayout.Button(shown, st, size);
            if (shown.Length == 0) Write(GUILayoutUtility.GetLastRect(), t, st, st.normal.textColor);
            return hit;
        }
        /// <summary>A name over its small second line, or one line.</summary>
        static void Write(Rect r, string t, GUIStyle st, Color c)
        {
            int cut = t.IndexOf("\n<size=12>", StringComparison.Ordinal);
            if (cut < 0) { Lettering.Draw(r, t, st.fontSize, c, st.alignment); return; }
            float up = r.height * 0.58f;
            Lettering.Draw(new Rect(r.x, r.y, r.width, up), t.Substring(0, cut), st.fontSize, c, st.alignment);
            Lettering.Draw(new Rect(r.x, r.y + up, r.width, r.height - up), t.Substring(cut + 10).Replace("</size>", ""), 12, new Color(c.r, c.g, c.b, 0.7f), st.alignment);
        }

        GUIStyle Frame()
        {
            if (frame != null && frameTex) return frame;
            frameTex = Plate(64, 5, new Color(0.07f, 0.12f, 0.24f), new Color(0.03f, 0.05f, 0.1f), Brass, true);
            frame = new GUIStyle { border = new RectOffset(16, 16, 16, 16), padding = new RectOffset(20, 20, 14, 14) };
            foreach (var st in new[] { frame.normal, frame.onNormal, frame.focused, frame.onFocused, frame.active, frame.onActive, frame.hover, frame.onHover }) st.background = frameTex;
            Texture2D up = Plate(32, 3, new Color(0.13f, 0.24f, 0.5f), new Color(0.06f, 0.12f, 0.28f), Brass, false), over = Plate(32, 3, new Color(0.22f, 0.38f, 0.74f), new Color(0.11f, 0.2f, 0.44f), new Color(1f, 0.84f, 0.48f), false),
                down = Plate(32, 3, new Color(0.04f, 0.08f, 0.18f), new Color(0.08f, 0.15f, 0.32f), Brass, false);
            button = new GUIStyle { border = new RectOffset(6, 6, 6, 6), padding = new RectOffset(10, 10, 6, 6), margin = new RectOffset(3, 3, 3, 3), alignment = TextAnchor.MiddleCenter, fontSize = 17, richText = true };
            All(button, Parchment);
            button.normal.background = button.onNormal.background = button.focused.background = up; button.hover.background = button.onHover.background = over; button.active.background = button.onActive.background = down;
            arrow = new GUIStyle(button) { fontSize = 19, padding = new RectOffset(4, 4, 4, 4) };
            text = new GUIStyle { fontSize = 16, richText = true, wordWrap = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(3, 3, 3, 3) }; All(text, Brass);
            mid = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter }; All(mid, Parchment);
            small = new GUIStyle(text) { fontSize = 13, alignment = TextAnchor.MiddleCenter }; All(small, new Color(0.7f, 0.72f, 0.76f));
            title = new GUIStyle(mid) { fontSize = 24, padding = new RectOffset(0, 0, 2, 10) }; All(title, new Color(1f, 0.86f, 0.52f));
            track = new GUIStyle { border = new RectOffset(6, 6, 6, 6), fixedHeight = 14f, margin = new RectOffset(6, 6, 14, 6) }; track.normal.background = down;
            thumb = new GUIStyle { border = new RectOffset(6, 6, 6, 6), fixedHeight = 22f, fixedWidth = 14f, margin = new RectOffset(0, 0, 0, 0), overflow = new RectOffset(0, 0, 4, 4) };
            thumb.normal.background = up; thumb.hover.background = thumb.active.background = over;
            return frame;
        }

        /// <summary>The next piece this install has, stepping over the ones it lacks.</summary>
        static int Step(TitusArmour.Slot s, int from, int by)
        {
            int n = s.Options.Count, i = from;
            do i = (i + by + n) % n; while (!s.Options[i].Available && i != from);
            return i;
        }

        void Draw(int id)
        {
            Words("THE ARMOURY OF TITUS", title, GUILayout.Height(40f), GUILayout.ExpandWidth(true));
            foreach (var s in TitusArmour.Slots)
            {
                if (s.Usable < 2) continue;
                int cur = TitusArmour.Current(s);
                var o = s.Options[cur];
                GUILayout.BeginHorizontal();
                Words(s.Row.Name, text, GUILayout.Width(140f), GUILayout.Height(40f));
                if (Press("<", arrow, false, GUILayout.Width(36f), GUILayout.Height(36f))) Pick(s, Step(s, cur, -1));
                Words($"{o.Name}\n<size=12>{(o.Available ? s.Options.Take(cur + 1).Count(x => x.Available) + "/" + s.Usable : "not in this install: his own piece is worn")}</size>", mid, GUILayout.Width(310f), GUILayout.Height(40f));
                if (Press(">", arrow, false, GUILayout.Width(36f), GUILayout.Height(36f))) Pick(s, Step(s, cur, 1));
                if (Press("RESET", button, false, GUILayout.Width(74f), GUILayout.Height(36f))) Pick(s, 0);
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            Words("Turn", text, GUILayout.Width(52f), GUILayout.Height(36f));
            if (Press("<<", arrow, true, GUILayout.Width(44f), GUILayout.Height(36f))) Turn(Mathf.Repeat(yaw + 180f - 90f * Time.unscaledDeltaTime, 360f) - 180f);
            float y = GUILayout.HorizontalSlider(yaw, -180f, 180f, track, thumb, GUILayout.Width(340f));
            if (!Mathf.Approximately(y, yaw)) Turn(y);
            if (Press(">>", arrow, true, GUILayout.Width(44f), GUILayout.Height(36f))) Turn(Mathf.Repeat(yaw + 180f + 90f * Time.unscaledDeltaTime, 360f) - 180f);
            if (Press("FRONT", button, false, GUILayout.Width(74f), GUILayout.Height(36f))) Turn(0f);
            GUILayout.EndHorizontal();
            Para(note.Length > 0 ? note : " ", small);
            GUILayout.BeginHorizontal();
            if (Press("RESET ALL", button, false, GUILayout.Height(38f))) { foreach (var s in TitusArmour.Slots) if (s.Options.Count > 1) TitusArmour.Set(s, 0); note = "Back to his own armour."; }
            if (Press("CLOSE", button, false, GUILayout.Height(38f))) Show(false);
            GUILayout.EndHorizontal();
            Para("Your choices are saved, and other players see them. With a controller, choose the same pieces in the Loadout tab. Chapter colours come from the skin. Drag this window to move it.", small);
            GUI.DragWindow();
        }

        void Pick(TitusArmour.Slot s, int i)
        {
            TitusArmour.Set(s, i);
            var o = s.Options[i];
            note = $"{s.Row.Name}: {o.Name} — {o.Source}" + (o.Note.Length > 0 && !o.Default ? $". {o.Note}" : "");
        }
    }
}
