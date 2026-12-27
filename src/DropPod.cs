using System;
using System.Collections.Generic;
using System.Linq;
using RoR2;
using RoR2.ContentManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace TitusDropsIn
{
    /// <summary>
    /// Titus's drop pod: Space Marine 2's Imperial drop pod (read from the player's install) on a copy of Risk of Rain 2's
    /// survivor pod. The game's pod still flies, lands and lets Titus out; its model is hidden and the SM2 pod rides its hull.
    /// When the game's pod releases its passenger, the five SM2 doors fall open.
    /// </summary>
    public static class DropPod
    {
        public static GameObject Prefab, Template;
        public static string Error, Anchor = "none";
        public static readonly Sm2Model.Stats Stats = new Sm2Model.Stats();
        public static int Doors;

        // test mode: what the last pod did
        public static int Spawned, Landed, Opened;
        public static float LastDoorAngle, StartHeight, LandedHeight;   // SM2 pod base above the game pod's landing point
        public static string LastStates = "";

        /// <summary>The SM2 pod as plain (unskinned) meshes, each hung on its own object so doors can turn on their hinges.</summary>
        static GameObject BuildModel(DroppodRow row)
        {
            var root = BuildProp(row.Model, (int)row.TextureMax, Stats, "SM2DropPod");
            Doors = root.GetComponentsInChildren<Transform>(true).Count(x => x.name.StartsWith(row.DoorPrefix, StringComparison.Ordinal));
            return root;
        }

        /// <summary>
        /// Any static SM2 prop (the pod, the Teleport Homer, a banner) as plain meshes, each hung on its own object with SM2's own
        /// hierarchy; collision and shadow proxies (untextured), lower LODs and cloth-simulation proxies (_SIM) left out.
        /// </summary>
        public static GameObject BuildProp(string modelName, int max, Sm2Model.Stats stats, string name)
        {
            // "name#15,16": only those objects of the model (a grenade's file also holds its pin, its lever and every distance's copy)
            HashSet<int> only = null; int hash = modelName.IndexOf('#');
            if (hash > 0) { only = new HashSet<int>(modelName.Substring(hash + 1).Split(',').Select(int.Parse)); modelName = modelName.Substring(0, hash); }
            var t = Tpl.Load(modelName);
            var root = new GameObject(name);
            var tf = new Transform[t.Objects.Length];
            Transform Make(int i)
            {
                if (tf[i]) return tf[i];
                var o = t.Objects[i];
                var parent = o.Parent >= 0 && o.Parent < t.Objects.Length ? Make(o.Parent) : root.transform;
                var go = new GameObject(string.IsNullOrEmpty(o.Name) ? "obj" + i : o.Name);
                go.transform.SetParent(parent, false);
                if (t.MatLocal != null && i < t.MatLocal.Length) Sm2Model.SetLocal(go.transform, t.MatLocal[i]);
                return tf[i] = go.transform;
            }
            for (int i = 0; i < t.Objects.Length; i++) Make(i);
            var owners = new HashSet<int>(t.Splits.Where(s => !string.IsNullOrEmpty(s.Texture)).Select(s => s.Owner));
            foreach (var s in t.Splits)
            {
                if (s.Owner < 0 || s.Owner >= t.Objects.Length || string.IsNullOrEmpty(s.Texture)) continue;  // collision and shadow proxies
                if (only != null && !only.Contains(s.Owner)) continue;
                if (owners.Contains(t.Objects[s.Owner].Parent)) continue;                                     // lower LODs hang under LOD0
                if ((t.Objects[s.Owner].Name ?? "").IndexOf("_SIM", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // cloth simulation proxy
                t.Decode(s, out var pos, out var uv, out var tris, out _, out _);
                var node = tf[s.Owner];
                var v = new List<Vector3>(s.NV); var u = new List<Vector2>(s.NV); var tri = new List<int>(tris.Length);
                for (int k = 0; k < s.NV; k++)
                {
                    // rigid parts decode to model space; the mesh lives in its own object's space
                    v.Add(node.InverseTransformPoint(new Vector3(-pos[k * 3], pos[k * 3 + 1], pos[k * 3 + 2])));
                    u.Add(new Vector2(uv[k * 2], uv[k * 2 + 1]));
                }
                for (int k = 0; k + 2 < tris.Length; k += 3)
                {
                    int a = tris[k], b = tris[k + 1], c = tris[k + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= s.NV || b >= s.NV || c >= s.NV) continue;
                    tri.Add(a); tri.Add(c); tri.Add(b);   // mirrored on x: flip winding
                }
                var mesh = new Mesh { name = modelName + "_" + s.Owner, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(v); mesh.SetUVs(0, u); mesh.SetTriangles(tri, 0);
                mesh.SetNormals(Sm2Model.WeldedNormals(v, tri));
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                var go = new GameObject("mesh_" + s.Texture);
                go.transform.SetParent(node, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = Sm2Model.DetailMaterial(s.Texture, max, 512, stats);
                mr.shadowCastingMode = ShadowCastingMode.On;
                stats.Meshes++; stats.Triangles += tri.Count / 3;
            }
            return root;
        }

        public static void Build(CharacterBody body, ContentPack pack)
        {
            var row = Sheets.Droppod[0];
            var src = body.preferredPodPrefab;
            if (!src) { Error = "the body has no survivor pod to copy"; return; }
            var t0 = DateTime.Now;
            Template = BuildModel(row);
            Template.transform.SetParent(Prefabs.Holder, false);

            Prefab = Prefabs.Clone(src, "TitusDropPod", true);
            var seat = Prefab.GetComponent<VehicleSeat>();
            if (seat) seat.exitVehicleContextString = Tokens.Add("TITUS_DROP_POD_EXIT", "Leave the Drop Pod");
            var ml = Prefab.GetComponent<ModelLocator>();
            var model = ml && ml.modelTransform ? ml.modelTransform : Prefab.transform;

            // the game's hull: the renderer with the most geometry (decals and effects are boxes and quads). Skinned, it rides
            // the bone most of its vertices follow; else its own object
            Renderer hull = null; int best = 0; Bounds hullBounds = default;
            foreach (var r in Prefab.GetComponentsInChildren<Renderer>(true))
            {
                var mesh = MeshOf(r);
                string mat = r.sharedMaterial ? r.sharedMaterial.name + " " + (r.sharedMaterial.shader ? r.sharedMaterial.shader.name : "") : "";
                BoundsIn(r, Prefab.transform, out var b);
                Plugin.Log.LogInfo($"pod renderer: {r.GetType().Name} {Path(r.transform, Prefab.transform)} verts {(mesh ? mesh.vertexCount : 0)} size {b.size} at {b.center} mat {mat}");
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || !mesh) continue;
                string id = (r.name + " " + mat).ToLowerInvariant();
                if (new[] { "decal", "fx", "glow", "flare", "fire", "smoke", "shadow", "trail", "beam", "distort" }.Any(id.Contains)) continue;
                if (mesh.vertexCount > best) { best = mesh.vertexCount; hull = r; hullBounds = b; }
            }
            foreach (var a in Prefab.GetComponentsInChildren<Animator>(true)) Plugin.Log.LogInfo($"pod animator on {Path(a.transform, Prefab.transform)}");
            foreach (var c in Prefab.GetComponentsInChildren<ChildLocator>(true))
                {
                    var pairs = typeof(ChildLocator).GetField("transformPairs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(c) as ChildLocator.NameTransformPair[];
                    Plugin.Log.LogInfo($"pod child locator on {Path(c.transform, Prefab.transform)}: " + string.Join(", ", (pairs ?? new ChildLocator.NameTransformPair[0]).Select(x => x.name + "=" + (x.transform ? x.transform.name : "-"))));
                }
            if (!hull) { Error = "the survivor pod has no hull renderer"; return; }
            Transform anchor = hull.transform;
            if (hull is SkinnedMeshRenderer smr && smr.sharedMesh && smr.bones.Length > 0)
            {
                var count = new float[smr.bones.Length];
                foreach (var w in smr.sharedMesh.boneWeights) if (w.boneIndex0 >= 0 && w.boneIndex0 < count.Length) count[w.boneIndex0] += w.weight0;
                int bi = Array.IndexOf(count, count.Max());
                if (smr.bones[bi]) anchor = smr.bones[bi];
            }
            Anchor = $"{hull.name} on {anchor.name}, game pod {hullBounds.size.y:0.00} m tall";

            // the game's pod is not drawn (its fire trail, dust and lights stay)
            Hide(Prefab.transform, null);

            // the SM2 pod stands on the hull's base, upright, sized to Titus
            var pod = UnityEngine.Object.Instantiate(Template, anchor);
            pod.name = "SM2DropPod";
            var podBounds = LocalBounds(pod);
            float height = Sheets.Survivor[0].Height * row.HeightToTitus;
            float s = height / Mathf.Max(0.01f, podBounds.size.y);
            var basePoint = Prefab.transform.TransformPoint(new Vector3(hullBounds.center.x, hullBounds.min.y, hullBounds.center.z));
            pod.transform.rotation = Prefab.transform.rotation;
            var ls = anchor.lossyScale;
            pod.transform.localScale = new Vector3(s / ls.x, s / ls.y, s / ls.z);
            pod.transform.position = basePoint - pod.transform.rotation * Vector3.up * (podBounds.min.y * s);
            pod.AddComponent<DropPodDoors>();

            body.preferredPodPrefab = Prefab;
            pack.networkedObjectPrefabs.Add(new[] { Prefab });
            Plugin.Log.LogInfo($"drop pod built from Space Marine 2 in {(DateTime.Now - t0).TotalSeconds:0.0}s: {Stats.Meshes} meshes, {Stats.Triangles} triangles, {Doors} doors, {height:0.0} m tall; {Anchor}" +
                (Stats.Missing.Count > 0 ? "; missing: " + string.Join(", ", Stats.Missing.Take(4)) : ""));
        }

        static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
        static string Path(Transform t, Transform root) { var p = t.name; while (t.parent && t != root) { t = t.parent; p = t.name + "/" + p; } return p; }

        /// <summary>Switches off the game pod's own parts (hull, door, panel: its escape-pod material); its fire, exhaust,
        /// scorch decal and impact rocks stay.</summary>
        public static void Hide(Transform root, Transform keep)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (keep && r.transform.IsChildOf(keep)) continue;
                var m = r.sharedMaterial;
                if (!m || m.name.IndexOf("EscapePod", StringComparison.OrdinalIgnoreCase) < 0) continue;
                r.enabled = false; r.forceRenderingOff = true;
            }
        }

        /// <summary>A renderer's mesh bounds in another object's space (works on prefabs, where Renderer.bounds is empty).</summary>
        static bool BoundsIn(Renderer r, Transform space, out Bounds b)
        {
            b = default;
            Mesh m = MeshOf(r);
            if (!m) return false;
            var mb = m.bounds; bool first = true;
            for (int i = 0; i < 8; i++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = space.InverseTransformPoint(r.transform.TransformPoint(c));
                if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p);
            }
            return true;
        }

        static Bounds LocalBounds(GameObject go)
        {
            bool first = true; Bounds all = default;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                if (BoundsIn(r, go.transform, out var b)) { if (first) { all = b; first = false; } else all.Encapsulate(b); }
            return all;
        }
    }

    /// <summary>On the SM2 pod: follows the game pod's states; plays SM2's approach and landing sounds; opens the doors on release.</summary>
    public sealed class DropPodDoors : MonoBehaviour
    {
        static DroppodRow Row => Sheets.Droppod[0];   // (a plain class field would not survive Instantiate)
        EntityStateMachine esm;
        Transform podRoot;
        readonly List<(Transform door, Quaternion rest, Vector3 axis)> doors = new List<(Transform, Quaternion, Vector3)>();
        string lastState = "";
        bool landed, opening;
        float openAt;

        public static DropPodDoors Current;
        public string State => lastState;

        void Start()
        {
            Current = this;
            var sm = GetComponentInParent<SurvivorPodController>();
            podRoot = sm ? sm.transform : transform.root;
            esm = sm ? sm.GetComponent<EntityStateMachine>() : null;
            if (!esm) esm = podRoot.GetComponents<EntityStateMachine>().FirstOrDefault();
            // each door hinges at its base: it falls outward, away from the pod's centre
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith(Row.DoorPrefix, StringComparison.Ordinal) || !t.parent) continue;
                var outward = Vector3.ProjectOnPlane(t.position - transform.position, transform.up);
                if (outward.sqrMagnitude < 1e-6f) continue;
                // turning up toward outward: the door's top falls away from the pod
                var axisWorld = Vector3.Cross(transform.up, outward.normalized);
                doors.Add((t, t.localRotation, Quaternion.Inverse(t.parent.rotation) * axisWorld));
            }
            DropPod.Spawned++; DropPod.LastDoorAngle = 0f; DropPod.LastStates = ""; DropPod.StartHeight = transform.position.y - podRoot.position.y;
            Sounds.Play(Row.ApproachSound, null, transform);
            jets = WarFx.Stream("POD_JET", transform, 12f, () => Vector3.down);
        }

        WarFxStream jets;
        /// <summary>The retros cut and the ground flies: seen on every machine, each running this pod itself.</summary>
        void Struck()
        {
            if (jets) jets.Stop();
            WarFx.Spawn("POD_LAND", podRoot.position, 6f);
        }

        void Update()
        {
            string st = esm && esm.state != null ? esm.state.GetType().Name : "";
            if (st != lastState)
            {
                lastState = st;
                if (DropPod.LastStates.Length < 200) DropPod.LastStates += (DropPod.LastStates.Length > 0 ? ">" : "") + st;
                if (!landed && st.IndexOf("Landed", StringComparison.Ordinal) >= 0) { landed = true; DropPod.Landed++; Struck(); Sounds.Play(Row.LandSound, transform.position); DropPod.LandedHeight = transform.position.y - podRoot.position.y; }
                if (!opening && st.IndexOf("Release", StringComparison.Ordinal) >= 0 && st.IndexOf("Pre", StringComparison.Ordinal) < 0)
                {
                    opening = true; openAt = Time.time; DropPod.Opened++;
                    if (!landed) { landed = true; DropPod.Landed++; Struck(); }
                }
            }
            float k = opening ? Mathf.Clamp01((Time.time - openAt) / Mathf.Max(0.05f, Row.DoorOpenSeconds)) : 0f;
            k = k * k * (3f - 2f * k);   // ease
            float angle = Row.DoorOpenDegrees * k;
            foreach (var (door, rest, axis) in doors)
                if (door) door.localRotation = Quaternion.AngleAxis(angle, axis) * rest;
            if (opening) DropPod.LastDoorAngle = angle;
        }

        // the game pod may switch its own model parts back on (door release): keep them hidden
        void LateUpdate() { if (podRoot && (!opening || Time.time - openAt < 8f)) DropPod.Hide(podRoot, transform); }
    }
}
