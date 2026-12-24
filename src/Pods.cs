using System;
using System.Collections;
using RoR2;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// An SM2 drop pod bringing an ally down on a spot: it falls from high up, slams in with the pod's own sounds and a ground
    /// burst, its doors fall open and whoever rides it steps out (the callback, on the host), then it sinks away. The pod is a
    /// networked object (AllyPod) that plays its own fall, so every player sees and hears it.
    /// </summary>
    public static class Pods
    {
        public static int Landed;
        /// <summary>SM2's pod model (built with the Dreadnoughts), and the networked pod that carries it.</summary>
        public static GameObject Template, Prefab;

        /// <summary>The pod whose callback is running right now (null outside it, or when no pod model could be built).</summary>
        public static GameObject LastPod;

        public static void Build(RoR2.ContentManagement.ContentPack pack)
        {
            var stats = new Sm2Model.Stats();
            try
            {
                var row = Sheets.Droppod[0];
                Template = DropPod.BuildProp(row.Model, (int)row.TextureMax, stats, "AllyPodModel");
                Template.transform.SetParent(Prefabs.Holder, false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("ally pod model: " + e.Message); }
            Prefab = Prefabs.Networked("SM2AllyPod");
            Prefab.AddComponent<AllyPod>();
            Cue.Prefab = Prefabs.Networked("SM2SoundCue");
            Cue.Prefab.AddComponent<Cue>();
            pack.networkedObjectPrefabs.Add(new[] { Prefab, Cue.Prefab });
        }

        /// <summary>
        /// Where a rider steps off the pod at landed: just past the tip of the open door (ramp) that points most toward `toward`,
        /// on the ground, so a large rider is not standing inside the hull. Falls back to `fallback` metres out without a pod.
        /// </summary>
        public static Vector3 Exit(GameObject pod, Vector3 landed, Vector3 toward, float margin, float fallback = 4f)
        {
            Vector3 want = toward - landed; want.y = 0f;
            want = want.sqrMagnitude > 0.01f ? want.normalized : Vector3.forward;
            Vector3 dir = want; float reach = fallback - margin;
            if (pod)
            {
                string prefix = Sheets.Droppod[0].DoorPrefix; Vector3 c = pod.transform.position; float best = -2f;
                foreach (var t in pod.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    Vector3 o = t.position - c; o.y = 0f;
                    if (o.sqrMagnitude < 1e-6f) continue;
                    o.Normalize();
                    float d = Vector3.Dot(o, want);
                    if (d <= best) continue;
                    float r = 0f; bool any = false;
                    foreach (var rd in t.GetComponentsInChildren<Renderer>(true))
                    {
                        var b = rd.bounds; any = true;
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 corner = b.center + new Vector3((i & 1) == 0 ? -b.extents.x : b.extents.x, 0f, (i & 2) == 0 ? -b.extents.z : b.extents.z);
                            r = Mathf.Max(r, Vector3.Dot(corner - c, o));
                        }
                    }
                    if (!any) continue;
                    best = d; dir = o; reach = r;
                }
            }
            Vector3 p = landed + dir * (reach + margin);
            if (Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out var hit, 20f, LayerIndex.world.mask)) p = hit.point;
            return p;
        }

        /// <summary>(host) Lands a pod at p (snapped to the ground) and calls out(p) once its doors are open.</summary>
        public static IEnumerator Land(Vector3 p, float size, Action<Vector3> out_)
        {
            if (!NetworkServer.active || !Prefab) yield break;
            if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out var hit, 80f, LayerIndex.world.mask)) p = hit.point;
            var go = UnityEngine.Object.Instantiate(Prefab, p, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
            var pod = go.GetComponent<AllyPod>();
            pod.Size = size;
            NetworkServer.Spawn(go);
            pod.Begin();
            while (pod && !pod.Opened) yield return null;
            if (!pod) yield break;   // (the stage ended under it)
            Landed++;
            LastPod = pod.Model;
            try { out_?.Invoke(p); }
            catch (Exception e) { Plugin.Log.LogError("drop pod: " + e); }
            finally { LastPod = null; }
        }
    }

    /// <summary>One ally's drop pod, on every machine: it falls onto its own position, lands, opens its doors and sinks away.</summary>
    public sealed class AllyPod : NetworkBehaviour
    {
        const float Fall = 1.4f, Height = 90f, Sink = 7f;
        public float Size = 1f;
        public GameObject Model;
        public bool Opened { get; private set; }
        bool begun;
        static GameObject slam; static bool slamLoaded;

        public override bool OnSerialize(NetworkWriter writer, bool initialState) { if (initialState) writer.Write(Size); return initialState; }
        public override void OnDeserialize(NetworkReader reader, bool initialState) { if (initialState) Size = reader.ReadSingle(); }
        public override void OnStartClient() => Begin();

        public void Begin() { if (begun) return; begun = true; StartCoroutine(Run()); }

        IEnumerator Run()
        {
            Vector3 p = transform.position;
            Sounds.Play("DROPPOD_APPROACH", p, null, 1f, true);
            if (Pods.Template)
            {
                Model = Instantiate(Pods.Template, transform);
                Model.transform.localRotation = Quaternion.identity;
                Model.transform.localScale = Vector3.one * (Sheets.Survivor[0].Height / 2.62f) * Size;
            }
            for (float t = 0f; t < Fall; t += Time.deltaTime)
            {
                float k = t / Fall;
                if (Model) Model.transform.position = p + Vector3.up * Height * (1f - k * k);
                yield return null;
            }
            if (Model) Model.transform.position = p;
            Sounds.Play("DROPPOD_LAND", p, null, 1f, true);
            if (!slamLoaded)
            {
                slamLoaded = true;
                try { slam = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab").WaitForCompletion(); } catch { }
            }
            if (slam) EffectManager.SpawnEffect(slam, new EffectData { origin = p, scale = 6f }, false);
            var doors = Model ? Model.AddComponent<PodDoors>() : null;
            yield return new WaitForSeconds(0.5f);
            if (doors) doors.Open();
            yield return new WaitForSeconds(0.35f);
            Opened = true;
            if (doors) doors.SinkAfter(Sink);
            yield return new WaitForSeconds(Sink + 5f);
            if (NetworkServer.active) NetworkServer.Destroy(gameObject);
        }
    }

    /// <summary>An ally pod on the ground: its doors fall open (hinged at their base, as Titus's pod's do), and once its rider has
    /// stepped out it sinks into the ground and is gone.</summary>
    public sealed class PodDoors : MonoBehaviour
    {
        readonly System.Collections.Generic.List<(Transform t, Quaternion rest, Vector3 axis)> doors = new System.Collections.Generic.List<(Transform, Quaternion, Vector3)>();
        float openAt = -1f, sinkAt = -1f;

        void Awake()
        {
            var row = Sheets.Droppod[0];
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith(row.DoorPrefix, StringComparison.Ordinal) || !t.parent) continue;
                var outward = Vector3.ProjectOnPlane(t.position - transform.position, Vector3.up);
                if (outward.sqrMagnitude < 1e-6f) continue;
                doors.Add((t, t.localRotation, Quaternion.Inverse(t.parent.rotation) * Vector3.Cross(Vector3.up, outward.normalized)));
            }
        }

        public void Open() { openAt = Time.time; }
        public void SinkAfter(float seconds) { sinkAt = Time.time + seconds; }

        void Update()
        {
            var row = Sheets.Droppod[0];
            if (openAt >= 0f)
            {
                float k = Mathf.Clamp01((Time.time - openAt) / Mathf.Max(0.05f, row.DoorOpenSeconds)); k = k * k * (3f - 2f * k);
                foreach (var (t, rest, axis) in doors) if (t) t.localRotation = Quaternion.AngleAxis(row.DoorOpenDegrees * k, axis) * rest;
            }
            if (sinkAt >= 0f && Time.time > sinkAt)
            {
                transform.position += Vector3.down * 2.5f * Time.deltaTime;
                if (Time.time > sinkAt + 4f) Destroy(gameObject);
            }
        }
    }

    /// <summary>One of the mod's sounds at a place, heard by every player: the host spawns it, each machine plays it once.
    /// (Sounds.Play alone is heard only on the machine that calls it.)</summary>
    public sealed class Cue : NetworkBehaviour
    {
        public static GameObject Prefab;
        public string Sound = ""; public float Volume = 1f;
        bool played;

        public static void Play(string sound, Vector3 at, float volume = 1f)
        {
            if (!NetworkServer.active || !Prefab) return;
            var go = Instantiate(Prefab, at, Quaternion.identity);
            var c = go.GetComponent<Cue>(); c.Sound = sound; c.Volume = volume;
            NetworkServer.Spawn(go);
            c.Now();
        }

        public override bool OnSerialize(NetworkWriter writer, bool initialState) { if (initialState) { writer.Write(Sound); writer.Write(Volume); } return initialState; }
        public override void OnDeserialize(NetworkReader reader, bool initialState) { if (initialState) { Sound = reader.ReadString(); Volume = reader.ReadSingle(); } }
        public override void OnStartClient() => Now();
        void Now() { if (played) return; played = true; Sounds.Play(Sound, transform.position, null, Volume, true); if (NetworkServer.active) Invoke(nameof(Gone), 2f); }
        void Gone() { if (NetworkServer.active) NetworkServer.Destroy(gameObject); }
    }
}
