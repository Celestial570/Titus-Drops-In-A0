using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using RoR2;
using RoR2.Projectile;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Makes a cloned monster's body match the Space Marine 2 model it shows: the boxes shots hit, the movement capsule, the melee
    /// reach, and the points attacks leave from. The base monster's own are laid out for its hidden model.
    /// </summary>
    public static class TyranidFit
    {
        public sealed class Info
        {
            public Vector3 Min, Max;          // the idle pose, Space Marine 2 metres
            public Vector3 MuzzleIdle;        // where shots leave from in the idle pose, Space Marine 2 metres
            public int HurtBoxes; public float Foot; public string Children = "";
        }

        public static Dictionary<string, Transform> Nodes(Transform root)
        {
            var nodes = new Dictionary<string, Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t != root && !nodes.ContainsKey(t.name)) nodes[t.name] = t;
            return nodes;
        }

        /// <summary>Puts the skeleton in a clip's pose; returns what it was, to put back.</summary>
        public static List<(Transform t, Vector3 p, Quaternion q)> Pose(Dictionary<string, Transform> nodes, string clip, float time)
        {
            var before = new List<(Transform, Vector3, Quaternion)>();
            var c = Clips.Get(clip);
            if (c == null) return before;
            c.FrameAt(time, false, out int f0, out int f1, out float a);
            for (int i = 0; i < c.Channels.Length; i++)
            {
                string n = c.Channels[i];
                if (n == "ROOT" || n == "Trajectory" || n == "CharacterWorldSpaceTM" || !nodes.TryGetValue(n, out var t)) continue;
                before.Add((t, t.localPosition, t.localRotation));
                Vector3 p = t.localPosition; Quaternion q = t.localRotation;
                c.SampleFast(i, f0, f1, a, ref p, ref q, out bool hp, out bool hq);
                if (hp) t.localPosition = p;
                if (hq) t.localRotation = q;
            }
            return before;
        }

        public static void Restore(List<(Transform t, Vector3 p, Quaternion q)> before)
        {
            foreach (var b in before) { b.t.localPosition = b.p; b.t.localRotation = b.q; }
        }

        /// <summary>Skinned vertices in the root's space (every <paramref name="step"/>th), with each one's main bone.</summary>
        public static IEnumerable<(Vector3 p, Transform bone)> Skinned(Transform root, int step, string meshName = null, bool drawnOnly = false)
        {
            var toRoot = root.worldToLocalMatrix;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (meshName != null && smr.name != meshName) continue;
                if (drawnOnly && !(smr.enabled && smr.gameObject.activeInHierarchy)) continue;
                // a weapon in its hands is not its body (its boxes and height are the creature's own)
                if (meshName == null && InWeapon(smr.transform, root)) continue;
                var mesh = smr.sharedMesh; if (!mesh) continue;
                var v = mesh.vertices; var w = mesh.boneWeights; var bind = mesh.bindposes; var bones = smr.bones;
                // a rigid part with no skeleton of its own (a sorcerer's staff): nothing to skin
                if (bones.Length == 0 || w.Length != v.Length || bind.Length < bones.Length) continue;
                var m = new Matrix4x4[bones.Length];
                for (int i = 0; i < m.Length; i++) m[i] = bones[i] ? toRoot * bones[i].localToWorldMatrix * bind[i] : Matrix4x4.zero;
                for (int i = 0; i < v.Length; i += step)
                {
                    var b = w[i];
                    if (b.boneIndex0 >= m.Length || b.boneIndex1 >= m.Length || b.boneIndex2 >= m.Length || b.boneIndex3 >= m.Length) continue;
                    Vector3 p = m[b.boneIndex0].MultiplyPoint3x4(v[i]) * b.weight0;
                    int best = b.boneIndex0; float bw = b.weight0;
                    if (b.weight1 > 0f) { p += m[b.boneIndex1].MultiplyPoint3x4(v[i]) * b.weight1; if (b.weight1 > bw) { bw = b.weight1; best = b.boneIndex1; } }
                    if (b.weight2 > 0f) { p += m[b.boneIndex2].MultiplyPoint3x4(v[i]) * b.weight2; if (b.weight2 > bw) { bw = b.weight2; best = b.boneIndex2; } }
                    if (b.weight3 > 0f) { p += m[b.boneIndex3].MultiplyPoint3x4(v[i]) * b.weight3; if (b.weight3 > bw) { bw = b.weight3; best = b.boneIndex3; } }
                    yield return (p, bones[best]);
                }
            }
        }

        static bool InWeapon(Transform t, Transform root)
        {
            for (; t && t != root; t = t.parent) if (t.name == "WeaponR" || t.name == "WeaponL") return true;
            return false;
        }

        static readonly Regex Thin = new Regex("whip|tentacle|tongue|cloth|sfx", RegexOptions.IgnoreCase);

        /// <summary>Everything that has to fit the model: called once per Tyranid on its body prefab, the skeleton in its bind pose.</summary>
        public static Info Apply(GameObject bodyGo, Transform model, Transform pivot, Transform inst, EnemiesRow row, TyranidVisual vis)
        {
            var info = new Info();
            var body = bodyGo.GetComponent<CharacterBody>();
            var nodes = Nodes(inst);
            float s = row.Scale;
            // the idle pose's size
            var before = Pose(nodes, row.IdleClip, 0.1f);
            Vector3 min = Vector3.one * 1e9f, max = Vector3.one * -1e9f;
            foreach (var (p, _) in Skinned(inst, 7)) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            info.Min = min; info.Max = max;
            Restore(before);

            Capsule(bodyGo, body, row, info);
            if (row.Flying)
            {
                // a flyer's body is its middle; its model stood on that point before, with nothing around it to hit
                float mid = (min.y + max.y) * 0.5f;
                inst.localPosition = new Vector3(0f, -mid * s / Mathf.Max(1e-4f, model.lossyScale.y), 0f);
            }
            MakeHurtBoxes(body, model, inst, nodes, row, info);
            MakeHitBoxes(model, pivot, row, (info.Max.y - info.Min.y) * row.Scale, (info.Max.x - info.Min.x) * row.Scale);
            Muzzles(body, model, pivot, inst, nodes, row, info, vis);
            return info;
        }

        // ---------------------------------------------------------------- movement capsule
        internal static void Capsule(GameObject go, CharacterBody body, EnemiesRow row, Info info)
        {
            var motor = go.GetComponent<KinematicCharacterController.KinematicCharacterMotor>();
            var cap = go.GetComponent<CapsuleCollider>();
            var ball = go.GetComponent<SphereCollider>();
            if (motor && cap)
            {
                float r = row.CapsuleRadius, h = Mathf.Max(row.CapsuleHeight, r * 2f);
                info.Foot = h * 0.5f;
                foreach (var (f, v) in new[] { ("CapsuleRadius", r), ("CapsuleHeight", h), ("CapsuleYOffset", 0f) })
                    AccessTools.Field(motor.GetType(), f)?.SetValue(motor, v);
                cap.radius = r; cap.height = h; cap.center = Vector3.zero;
            }
            else if (ball) { ball.radius = row.CapsuleRadius; ball.center = Vector3.zero; }
            else if (cap) { cap.radius = row.CapsuleRadius; cap.height = Mathf.Max(row.CapsuleHeight, row.CapsuleRadius * 2f); cap.center = Vector3.zero; }
            // the model follows its parent (ModelLocator): on the capsule's foot for a walker, in the middle for a flyer
            var mt = go.GetComponent<ModelLocator>().modelTransform;
            var at = mt.parent && mt.parent != go.transform ? mt.parent : mt;
            var pos = go.transform.position; pos.y -= info.Foot;
            at.position = pos;
            mt.position = pos;
        }

        // ---------------------------------------------------------------- what shots hit
        static void MakeHurtBoxes(CharacterBody body, Transform model, Transform inst, Dictionary<string, Transform> nodes, EnemiesRow row, Info info)
        {
            var group = model.GetComponent<HurtBoxGroup>();
            if (!group) group = model.gameObject.AddComponent<HurtBoxGroup>();
            SurfaceDef surface = null;
            foreach (var old in model.GetComponentsInChildren<HurtBox>(true))
            {
                var sp = old.GetComponent<SurfaceDefProvider>();
                if (sp && !surface) surface = sp.surfaceDef;
                var col = old.GetComponent<Collider>();
                var rb = old.GetComponent<Rigidbody>();
                UnityEngine.Object.DestroyImmediate(old);
                if (col) col.enabled = false;   // the hidden model's own shape: nothing to hit there any more
                if (rb) rb.detectCollisions = false;
            }
            // the model's vertices per bone
            var pts = new Dictionary<Transform, List<Vector3>>();
            foreach (var (p, bone) in Skinned(inst, 3))
            {
                if (Thin.IsMatch(bone.name)) continue;
                if (!pts.TryGetValue(bone, out var l)) pts[bone] = l = new List<Vector3>();
                l.Add(p);
            }
            float height = Mathf.Max(0.5f, info.Max.y - info.Min.y);
            float Size(List<Vector3> l) { Vector3 a = Vector3.one * 1e9f, b = -a; foreach (var p in l) { a = Vector3.Min(a, p); b = Vector3.Max(b, p); } return (b - a).magnitude; }
            void Merge(Transform t)
            {
                var l = pts[t]; pts.Remove(t);
                var q = t.parent;
                while (q && q != inst && !pts.ContainsKey(q)) q = q.parent;
                if (!q || q == inst)
                {
                    // no ancestor with a box: the nearest one
                    Vector3 c = Vector3.zero; foreach (var p in l) c += p; c /= Mathf.Max(1, l.Count);
                    q = pts.OrderBy(kv => (kv.Value[kv.Value.Count / 2] - c).sqrMagnitude).Select(kv => kv.Key).FirstOrDefault();
                }
                if (q) pts[q].AddRange(l);
            }
            foreach (var t in pts.Keys.ToArray()) if (pts.Count > 1 && pts.ContainsKey(t) && (pts[t].Count < 12 || Size(pts[t]) < height * 0.10f)) Merge(t);
            while (pts.Count > Mathf.Max(1, (int)row.HurtBoxes)) Merge(pts.OrderBy(kv => Size(kv.Value)).First().Key);

            var boxes = new List<(HurtBox box, Transform bone, float volume)>();
            foreach (var kv in pts)
            {
                var toBone = kv.Key.worldToLocalMatrix * inst.localToWorldMatrix;
                var xs = new List<float>(); var ys = new List<float>(); var zs = new List<float>();
                foreach (var p in kv.Value) { var q = toBone.MultiplyPoint3x4(p); xs.Add(q.x); ys.Add(q.y); zs.Add(q.z); }
                xs.Sort(); ys.Sort(); zs.Sort();
                float Lo(List<float> l) => l[(int)(l.Count * 0.03f)];
                float Hi(List<float> l) => l[Mathf.Min(l.Count - 1, (int)(l.Count * 0.97f))];
                var lo = new Vector3(Lo(xs), Lo(ys), Lo(zs)); var hi = new Vector3(Hi(xs), Hi(ys), Hi(zs));
                var size = Vector3.Max(hi - lo, Vector3.one * (0.22f / row.Scale));
                var go = new GameObject("HurtBox_" + kv.Key.name) { layer = LayerIndex.entityPrecise.intVal };
                go.transform.SetParent(kv.Key, false);
                go.transform.localPosition = (lo + hi) * 0.5f;
                // SM2 mirrors some bones with a negative scale, and a box collider under one is forced positive by Unity ("BoxCollider does
                // not support negative scale"): the box's own axes are flipped back (it is centred on itself, so it covers the same space)
                var ls = kv.Key.lossyScale;
                go.transform.localScale = new Vector3(ls.x < 0f ? -1f : 1f, ls.y < 0f ? -1f : 1f, ls.z < 0f ? -1f : 1f);
                go.AddComponent<BoxCollider>().size = size;
                go.AddComponent<Rigidbody>().isKinematic = true;
                if (surface) go.AddComponent<SurfaceDefProvider>().surfaceDef = surface;
                var hb = go.AddComponent<HurtBox>();
                hb.healthComponent = body.GetComponent<HealthComponent>();
                hb.damageModifier = HurtBox.DamageModifier.Normal;
                hb.hurtBoxGroup = group;
                boxes.Add((hb, kv.Key, size.x * size.y * size.z));
            }
            // the bullseye (aim assist, homing, the body's centre): the box on the chest, or the biggest
            nodes.TryGetValue(row.Chest, out var chest);
            var main = boxes.FirstOrDefault(b => b.bone == chest).box;
            if (!main && chest) main = boxes.Where(b => chest.IsChildOf(b.bone) || b.bone.IsChildOf(chest)).OrderByDescending(b => b.volume).Select(b => b.box).FirstOrDefault();
            if (!main) main = boxes.OrderByDescending(b => b.volume).First().box;
            main.isBullseye = true; main.isSniperTarget = true;
            group.hurtBoxes = boxes.OrderByDescending(b => b.box == main).Select(b => b.box).ToArray();
            for (short i = 0; i < group.hurtBoxes.Length; i++) group.hurtBoxes[i].indexInGroup = i;
            group.mainHurtBox = main;
            group.bullseyeCount = 1;
            group.ignoreDeactivateHurtboxes = new List<HurtBox>();
            info.HurtBoxes = boxes.Count;
        }

        // ---------------------------------------------------------------- what its melee hits
        /// <summary>Every melee hitbox group as one box in front of the model: its height and width (metres), out to the row's reach.</summary>
        static void MakeHitBoxes(Transform model, Transform pivot, EnemiesRow row, float height, float width)
        {
            float h = Mathf.Max(1.2f, height);
            float w = Mathf.Max(1.4f, Mathf.Min(width, row.Reach * 1.3f));
            Vector3 ls = model.lossyScale;
            foreach (var g in model.GetComponents<HitBoxGroup>())
            {
                var go = new GameObject("SM2HitBox_" + g.groupName);
                go.transform.SetParent(pivot, false);
                go.transform.localPosition = new Vector3(0f, h * 0.45f / ls.y, (row.Reach * 0.5f) / ls.z);
                go.transform.localScale = new Vector3(w / ls.x, h * 1.05f / ls.y, row.Reach / ls.z);
                g.hitBoxes = new[] { go.AddComponent<HitBox>() };
            }
        }

        // ---------------------------------------------------------------- a Dawn of War II unit
        /// <summary>
        /// The same fit for a DoW II unit (its sheet scale is its height in metres): melee hitboxes its own size and reach, the aim origin
        /// at its weapon, and the base monster's attack points (muzzles, hands, head, chest) on its own bones, which every wargear shares.
        /// Returns where its shots leave from. Without it shots left from the hidden monster's face and strikes hit where its claws were.
        /// </summary>
        internal static Transform ApplyDow2(CharacterBody body, Transform model, Transform pivot, Dow2Rig rig, EnemiesRow row, Info info)
        {
            Transform Bone(params string[] names) { foreach (var n in names) if (rig.Bones.TryGetValue(n, out var t) && t) return t; return null; }
            rig.EnsureBones();   // (a copy made under the inactive holder has not woken: its bone list was still empty, so hands, head and chest were pinned to fixed spots)
            var inst = rig.transform;
            Vector3 min = Vector3.one * 1e9f, max = -min;
            foreach (var (p, _) in Skinned(inst, 7)) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            info.Min = min; info.Max = max;
            float height = Mathf.Max(0.3f, row.Scale), k = height / Mathf.Max(0.1f, rig.Height);
            // (the bind pose holds the arms out: its width is the arm span, half of which is about the sweep of a swing)
            MakeHitBoxes(model, pivot, row, height, Mathf.Max((max.x - min.x) * k * 0.6f, row.CapsuleRadius * 2f));

            Transform head = Bone("bip01 head", "bip01 neck"), chest = Bone("bip01 spine3", "bip01 spine2", "bip01 spine1", "bip01 spine"),
                left = Bone("bip01 l hand", "bip01 l forearm"), right = Bone("bip01 r hand", "bip01 r forearm");
            Transform from = rig.Muzzle ? rig.Muzzle : right ? right : head;
            Transform Anchor(string name, Transform parent, Vector3 world)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.position = world; t.rotation = model.rotation;
                var ls = parent.lossyScale;
                t.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
                return t;
            }
            Vector3 up = Vector3.up * height, foot = pivot.position;
            var muzzle = from ? Anchor("Dow2AttackMuzzle", from, from.position) : Anchor("Dow2AttackMuzzle", pivot, foot + up * 0.65f + model.forward * row.CapsuleRadius);
            if (body.aimOriginTransform)
            {
                // the height of its weapon as it stands (never below its middle or above its head)
                float y = Mathf.Clamp(muzzle.position.y - foot.y, height * 0.55f, height * 0.9f) - info.Foot;
                body.aimOriginTransform.SetParent(body.transform, false);
                body.aimOriginTransform.localRotation = Quaternion.identity;
                body.aimOriginTransform.localPosition = new Vector3(0f, y, row.CapsuleRadius * 0.5f);
            }
            var loc = model.GetComponent<ChildLocator>();
            if (!loc) return muzzle;
            var pairs = (ChildLocator.NameTransformPair[])pairsField.GetValue(loc);
            var notes = new List<string>();
            for (int i = 0; i < pairs.Length; i++)
            {
                string n = pairs[i].name;
                if (!pairs[i].transform) continue;
                Transform to = null; string what = "kept";
                if (n == "BurrowCenter") { pairs[i].name = "NoBurrow"; continue; }   // (a Stone Titan climbs out of the ground among boulders; ours walk in)
                if (LeftHand.IsMatch(n)) { if (left) to = Anchor("Dow2_" + n, left, left.position); what = "left hand"; }
                else if (RightHand.IsMatch(n)) { if (right) to = Anchor("Dow2_" + n, right, right.position); what = "right hand"; }
                else if (n == "MuzzleLeft" || n == "MuzzleRight") { to = Anchor("Dow2_" + n, muzzle, muzzle.position + model.right * ((n == "MuzzleLeft" ? -0.12f : 0.12f) * height)); what = "muzzle"; }
                else if (MuzzleName.IsMatch(n)) { to = muzzle; what = "muzzle"; }
                else if (HeadName.IsMatch(n)) { to = head ? Anchor("Dow2_" + n, head, head.position) : Anchor("Dow2_" + n, pivot, foot + up * 0.9f); what = "head"; }
                else if (ChestName.IsMatch(n)) { to = chest ? Anchor("Dow2_" + n, chest, chest.position) : Anchor("Dow2_" + n, pivot, foot + up * 0.6f); what = "chest"; }
                else if (GroundName.IsMatch(n)) { to = Anchor("Dow2_" + n, pivot, foot + model.forward * (row.Reach * 0.55f) + Vector3.up * 0.3f); what = "ground in front"; }
                else if (n == "HealthBarOrigin") { to = Anchor("Dow2_" + n, pivot, foot + up + Vector3.up * 0.6f); what = "above"; }
                if (to) pairs[i].transform = to; else what = "kept";
                notes.Add(n + ">" + what);
            }
            pairsField.SetValue(loc, pairs);
            info.Children = string.Join(" ", notes);
            return muzzle;
        }

        // ---------------------------------------------------------------- where its attacks leave from
        static readonly FieldInfo pairsField = AccessTools.Field(typeof(ChildLocator), "transformPairs");
        static readonly Regex LeftHand = new Regex("^(HandL|HandLeft|LeftFist|FireVoidspikesL|SwipeLeft|MuzzleHandL|MotionTrailHandL)$");
        static readonly Regex RightHand = new Regex("^(HandR|HandRight|RightFist|FireVoidspikesR|SwipeRight|MuzzleHandR|MotionTrailHandR)$");
        static readonly Regex MuzzleName = new Regex("^(Muzzle.*|TrackingBombMuzzle|JellyMuzzle|MissileLaunchCenter|.*Muzzle)$");
        static readonly Regex HeadName = new Regex("^(Head|Mask|Eye|Mouth)$");
        static readonly Regex ChestName = new Regex("^(Chest|Center|HullCenter|NovaCenter|DeathCenter|DustCenter|Stomach|Pelvis)$");
        static readonly Regex GroundName = new Regex("^(SlamZone|ClapZone|GroundPoundCenter)$");

        static void Muzzles(CharacterBody body, Transform model, Transform pivot, Transform inst, Dictionary<string, Transform> nodes, EnemiesRow row, Info info, TyranidVisual vis)
        {
            float s = row.Scale;
            Transform Node(string n) => n != "none" && nodes.TryGetValue(n, out var t) ? t : null;
            Transform Anchor(string name, Transform parent, Vector3 world, float worldScale)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.position = world; t.rotation = model.rotation;
                var ls = parent.lossyScale;
                t.localScale = new Vector3(worldScale / ls.x, worldScale / ls.y, worldScale / ls.z);
                return t;
            }
            // the weapon's tip: its mesh's front end while it aims, on the bone that carries it
            Transform tip = null;
            if (row.MuzzleMesh != "none")
            {
                var before = Pose(nodes, row.MuzzleClip, row.MuzzleTime);
                var all = Skinned(inst, 1, "mesh_" + row.MuzzleMesh).ToList();
                if (all.Count > 0)
                {
                    float front = all.Max(x => x.p.z);
                    var end = all.Where(x => x.p.z > front - 0.06f).ToList();
                    Vector3 c = Vector3.zero; foreach (var x in end) c += x.p; c /= end.Count;
                    var bone = end.GroupBy(x => x.bone).OrderByDescending(g => g.Count()).First().Key;
                    var local = bone.InverseTransformPoint(inst.TransformPoint(c));
                    Restore(before);
                    tip = Anchor("SM2WeaponTip", bone, bone.TransformPoint(local), 1f);
                    tip.localPosition = local;
                }
                else Restore(before);
            }
            var muzzleNode = tip ? tip : Node(row.Muzzle) ?? inst;
            var muzzle = Anchor("SM2Muzzle", muzzleNode, muzzleNode.position, 1f);
            vis.Muzzle = muzzle; vis.WeaponTip = muzzleNode; vis.Pivot = pivot;

            // where it is in the idle pose: the aim origin (what the AI sees and aims from)
            var b2 = Pose(nodes, row.MuzzleClip != "none" ? row.MuzzleClip : row.IdleClip, row.MuzzleTime);
            info.MuzzleIdle = inst.InverseTransformPoint(muzzle.position);
            Restore(b2);
            if (body.aimOriginTransform)
            {
                Vector3 m = info.MuzzleIdle * s;
                float y = row.Flying ? m.y - (info.Min.y + info.Max.y) * 0.5f * s : m.y - info.Foot;
                // eyes no lower than its middle, however low the weapon hangs
                float tall = (info.Max.y - info.Min.y) * s;
                if (!row.Flying) y = Mathf.Max(y, tall * 0.55f - info.Foot);
                body.aimOriginTransform.SetParent(body.transform, false);
                body.aimOriginTransform.localRotation = Quaternion.identity;
                body.aimOriginTransform.localPosition = new Vector3(0f, y, Mathf.Clamp(m.z, 0f, row.CapsuleRadius));
            }

            var loc = model.GetComponent<ChildLocator>();
            if (!loc) return;
            var pairs = (ChildLocator.NameTransformPair[])pairsField.GetValue(loc);
            var notes = new List<string>();
            for (int i = 0; i < pairs.Length; i++)
            {
                string n = pairs[i].name; var old = pairs[i].transform;
                if (!old) continue;
                Transform to = null; string what = "kept";
                if (n == "BurrowCenter") { pairs[i].name = "NoBurrow"; continue; }   // (as below)
                Transform left = Node(row.HandL), right = Node(row.HandR), head = Node(row.Head), chest = Node(row.Chest);
                if (n.StartsWith("FireVoidspikes"))
                {
                    // the Hive Tyrant's spikes: its SM2 attack is a left-handed psychic arc from the venom cannon, so both of the base
                    // monster's throwing hands are the cannon (the right hand's spikes left the model 1.7 m out)
                    to = Anchor("SM2_" + n, muzzle, muzzle.position + model.right * ((n.EndsWith("L") ? -0.3f : 0.3f) * s), 1f); what = "muzzle";
                }
                else if (LeftHand.IsMatch(n) && left) { to = Anchor("SM2_" + n, left, left.position, 1f); what = row.HandL; }
                else if (RightHand.IsMatch(n) && right) { to = Anchor("SM2_" + n, right, right.position, 1f); what = row.HandR; }
                else if (n == "MuzzleLeft" || n == "MuzzleRight")
                {
                    // two barrels on the base monster: either side of the one muzzle
                    to = Anchor("SM2_" + n, muzzle, muzzle.position + model.right * ((n == "MuzzleLeft" ? -0.35f : 0.35f) * s), 1f); what = "muzzle";
                }
                else if (MuzzleName.IsMatch(n)) { to = muzzle; what = "muzzle"; }
                else if (HeadName.IsMatch(n) && head) { to = Anchor("SM2_" + n, head, head.position, 1f); what = row.Head; }
                else if (ChestName.IsMatch(n) && chest) { to = Anchor("SM2_" + n, chest, chest.position, 1f); what = row.Chest; }
                else if (GroundName.IsMatch(n)) { to = Anchor("SM2_" + n, pivot, pivot.position + model.forward * (row.Reach * 0.55f) + Vector3.up * 0.3f, 1f); what = "ground in front"; }
                else if (n == "HealthBarOrigin") { float up = row.Flying ? (info.Max.y - info.Min.y) * 0.5f : info.Max.y; to = Anchor("SM2_" + n, pivot, pivot.position + Vector3.up * (up * s + 0.6f), 1f); what = "above"; }
                if (to) pairs[i].transform = to;
                notes.Add(n + ">" + what);
            }
            pairsField.SetValue(loc, pairs);
            info.Children = string.Join(" ", notes);
        }
    }

    /// <summary>
    /// Projectiles many base monsters fire from their aim point (the hidden model's face) leave from the unit's own weapon instead,
    /// turned to meet the same target.
    /// </summary>
    [HarmonyPatch(typeof(ProjectileManager), nameof(ProjectileManager.FireProjectile), new[] { typeof(FireProjectileInfo) })]
    static class TyranidProjectilePatch
    {
        static void Prefix(ref FireProjectileInfo fireProjectileInfo)
        {
            try
            {
                var owner = fireProjectileInfo.owner;
                if (!owner || Projectiles.Launching) return;
                var body = owner.GetComponent<CharacterBody>();
                var kind = body ? Tyranids.Of(body.bodyIndex) : null;
                if (kind == null) return;
                // (a Stone Titan's fist rises from the ground only for a Stone Titan)
                if (Tyranids.Eruption && fireProjectileInfo.projectilePrefab == Tyranids.StoneFist) { fireProjectileInfo.projectilePrefab = Tyranids.Eruption; return; }
                if (!Projectiles.IsAttack(fireProjectileInfo.projectilePrefab)) return;
                Transform muzzle;
                var vis = TyranidVisual.Of(body);
                if (vis) muzzle = vis.Muzzle; else { var dv = Dow2EnemyVisual.Of(body); muzzle = dv ? dv.Muzzle : null; }
                if (muzzle) FromMuzzle(ref fireProjectileInfo, owner, body, muzzle);
                Projectiles.Swap(ref fireProjectileInfo, body, kind.Row.Id, muzzle);
            }
            catch (Exception e) { Plugin.Log.LogWarning("tyranid muzzle: " + e.Message); }
        }

        static void FromMuzzle(ref FireProjectileInfo fireProjectileInfo, GameObject owner, CharacterBody body, Transform muzzle)
        {
                Vector3 from = fireProjectileInfo.position;
                if ((from - body.aimOrigin).sqrMagnitude > 1f) return;
                Vector3 dir = fireProjectileInfo.rotation * Vector3.forward, to = muzzle.position;
                Vector3 target = from + dir * 80f;
                if (Util.CharacterRaycast(owner, new Ray(from, dir), out var hit, 200f, LayerIndex.world.mask | LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Ignore)) target = hit.point;
                // not through a wall between the body and the muzzle
                if (Physics.Linecast(from, to, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) return;
                Vector3 nd = target - to;
                fireProjectileInfo.position = to;
                if (nd.magnitude > 3f && Vector3.Dot(nd.normalized, dir) > 0.6f) fireProjectileInfo.rotation = Util.QuaternionSafeLookRotation(nd);
        }
    }
}
