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
    /// The mod's own battlefield effects (effects sheet): muzzle flashes, tracers, bolt blasts, plasma, las beams, slams, power fields,
    /// warp power, blood and sparks, drawn with Space Marine 2's own effect textures. One effect is several rows of the sheet, one for each
    /// layer (flash, flame, smoke, sparks, light, a shake of the camera).
    ///
    /// Each is an ordinary effect of the game's catalog, so bullets, blasts and network messages use it as they would any other.
    /// </summary>
    public static class WarFx
    {
        public sealed class Layer { public EffectsRow Row; public Projectiles.Tex Tex; public Color C; public Material Mat; public bool Lit; }

        static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Layer[]> layers = new Dictionary<string, Layer[]>();
        /// <summary>The self-check: how often each was drawn.</summary>
        public static readonly Dictionary<string, int> Shown = new Dictionary<string, int>();
        public static IEnumerable<string> All => layers.Keys;

        /// <summary>An effect's prefab (null: no such effect).</summary>
        public static GameObject Get(string id) => id != null && prefabs.TryGetValue(id, out var g) ? g : null;
        /// <summary>An effect's prefab before the effects are built, for what is built earlier and refers to one.</summary>
        internal static GameObject Prefab(string id)
        {
            if (prefabs.TryGetValue(id, out var g)) return g;
            g = Projectiles.FxPrefab("WF_" + id);
            g.AddComponent<WarFxPlayer>().Id = id;
            return prefabs[id] = g;
        }
        internal static Layer[] LayersOf(string id) => layers.TryGetValue(id, out var l) ? l : Array.Empty<Layer>();

        public static void Build(ContentPack pack)
        {
            // (every effect is registered, also one whose textures fail: the game numbers effects, and every player must have the same numbers)
            foreach (var fx in Sheets.Effects.Select(r => r.Fx).Distinct())
            {
                pack.effectDefs.Add(new[] { new EffectDef(Prefab(fx)) });
                var list = new List<Layer>();
                foreach (var r in Sheets.Effects.Where(r => r.Fx == fx))
                {
                    try
                    {
                        var l = new Layer { Row = r, C = new Color(r.Color.x, r.Color.y, r.Color.z, 1f).linear };
                        if (r.Texture != "none")
                        {
                            l.Tex = Projectiles.Texture(r.Texture);
                            if (l.Tex == null) throw new Exception("no texture " + r.Texture);
                            l.Lit = r.Blend == "smoke";
                            if (r.Blend == "glow") l.Mat = l.Tex.Glow(r.Bright);
                            else { l.Mat = l.Tex.Plain; l.C.r *= r.Bright; l.C.g *= r.Bright; l.C.b *= r.Bright; }
                            l.C.a = r.Alpha;
                        }
                        list.Add(l);
                    }
                    catch (Exception e) { Projectiles.Missing.Add(r.Id + ": " + e.Message); Plugin.Log.LogWarning($"effect layer {r.Id} left out: {e.Message}"); }
                }
                layers[fx] = list.ToArray();
            }
            // a slam of a set size, for the game's own states, which know nothing of sizes
            foreach (var (id, of, size) in new[] { ("SLAM_WARRIOR", "GROUND_SLAM", 3.5f), ("SLAM_CHAMPION", "GROUND_SLAM", 7f) })
            {
                var go = Projectiles.FxPrefab("WF_" + id);
                var p = go.AddComponent<WarFxPlayer>(); p.Id = of; p.Size = size;
                pack.effectDefs.Add(new[] { new EffectDef(go) });
                prefabs[id] = go;
            }
            Plugin.Log.LogInfo($"effects: {layers.Count} built, {layers.Values.Sum(l => l.Length)} layers");
        }

        // ------------------------------------------------------------------ showing one
        /// <summary>Here, now. transmit: from the one machine that decides it, for everyone; otherwise on this machine only.</summary>
        public static void Spawn(string id, Vector3 at, float scale = 1f, Vector3 normal = default(Vector3), bool transmit = false)
        {
            var fx = Get(id);
            if (!fx) return;
            EffectManager.SpawnEffect(fx, new EffectData { origin = at, scale = scale, rotation = normal.sqrMagnitude > 1e-4f ? Util.QuaternionSafeLookRotation(normal) : Quaternion.LookRotation(Vector3.up) }, transmit);
        }

        /// <summary>A weapon's flash at a named point of its bearer's model, on this machine (the firing states run on every machine).</summary>
        public static void Muzzle(string id, GameObject bearer, string point, float scale = 1f)
        {
            var fx = Get(id);
            var ml = bearer ? bearer.GetComponent<ModelLocator>() : null;
            var cl = ml && ml.modelTransform ? ml.modelTransform.GetComponent<ChildLocator>() : null;
            if (!fx || !cl) return;
            int i = cl.FindChildIndex(point); var t = cl.FindChild(i);
            if (!t) return;
            var d = new EffectData { origin = t.position, scale = scale };
            d.SetChildLocatorTransformReference(bearer, i);
            EffectManager.SpawnEffect(fx, d, false);
        }

        /// <summary>A blow that lands on a body: blood from flesh, dust and sparks from armour and machines, and the field's lightning if the weapon has one.</summary>
        public static void Blow(CharacterBody victim, Vector3 at, Vector3 along, string weapon, bool transmit, float size = 1f)
        {
            Spawn(Bleeds(victim) ? "GORE_HIT" : "ARMOUR_HIT", at, (weapon == "chain" ? 1.35f : 1f) * size, -along, transmit);
            if (weapon == "power") Spawn("POWER_HIT", at, size, -along, transmit);
            else if (weapon == "chain") Spawn("CHAIN_HIT", at, size, -along, transmit);
        }

        static readonly HashSet<string> bloodless = new HashSet<string>
        {
            // the Rubric Marines are dust sealed in armour; machines and wraithbone have no blood
            "RUBRIC_MARINE", "SCARAB_TERMINATOR", "TERMINATOR", "HELBRUTE", "ORK_DEFF_DREAD", "ELD_WRAITHGUARD", "ELD_WRAITHLORD", "ELD_AVATAR", "CSM_DREADNOUGHT",
        };
        /// <summary>By sheet row: flesh, or something with no blood in it (and the Imperium's own armour).</summary>
        public static bool Flesh(string id) => !bloodless.Contains(id) && id != "DREADNOUGHT" && id != "VENERABLE_DREADNOUGHT" && id != "CALGAR";
        public static bool Bleeds(CharacterBody b)
        {
            if (!b) return false;
            var kind = Tyranids.Of(b.bodyIndex);
            if (kind != null) return !bloodless.Contains(kind.Row.Id);
            return (b.bodyFlags & CharacterBody.BodyFlags.Mechanical) == 0 && b.teamComponent && b.teamComponent.teamIndex != TeamIndex.Player;
        }

        /// <summary>An effect that burns on for a while from a point of a model (a jump pack's jets, a flamer): stops with the returned object.</summary>
        public static WarFxStream Stream(string id, Transform from, float seconds, Func<Vector3> along, float scale = 1f)
        {
            if (!from || LayersOf(id).Length == 0) return null;
            var s = new GameObject("WF_Stream_" + id).AddComponent<WarFxStream>();
            s.Id = id; s.From = from; s.Along = along; s.Scale = scale; s.Until = Time.time + seconds;
            return s;
        }

        // ------------------------------------------------------------------ the light of the place: smoke and dust are lit by it
        static int ambientFrame = -1; static Color ambient = Color.white;
        public static Color Ambient
        {
            get
            {
                if (ambientFrame >= 0 && Time.frameCount - ambientFrame < 60 && Time.frameCount >= ambientFrame) return ambient;
                ambientFrame = Time.frameCount;
                Color c = RenderSettings.ambientMode == AmbientMode.Trilight ? (RenderSettings.ambientSkyColor * 0.5f + RenderSettings.ambientEquatorColor * 0.35f + RenderSettings.ambientGroundColor * 0.15f) : RenderSettings.ambientLight;
                c = c.linear * Mathf.Max(0.5f, RenderSettings.ambientIntensity);
                var sun = RenderSettings.sun;
                if (sun && sun.isActiveAndEnabled) c += sun.color.linear * sun.intensity * 0.35f;
                float m = Mathf.Max(c.r, c.g, c.b);
                if (m > 1f) c *= 1f / m; else if (m < 0.3f) c = m < 1e-3f ? new Color(0.3f, 0.3f, 0.3f) : c * (0.3f / m);
                // (its brightness more than its colour: a desert's yellow-green sky light turned every cloud of dust olive on orange sand)
                m = Mathf.Max(c.r, c.g, c.b); c = Color.Lerp(c, new Color(m, m, m), 0.6f);
                c.a = 1f;
                return ambient = c;
            }
        }

        /// <summary>A tint from the ground under a point: its hue, not its darkness, and only half of that (null: no ground there).</summary>
        internal static Color? Ground(Vector3 at)
        {
            if (!Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 12f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) return null;
            var s = SurfaceDefProvider.GetObjectSurfaceDef(hit.collider, hit.point);
            if (!s) return null;
            var c = s.approximateColor.linear; float m = Mathf.Max(c.r, c.g, c.b);
            if (m < 0.01f) return null;
            return Color.Lerp(Color.white, new Color(c.r / m, c.g / m, c.b / m, 1f), 0.5f);
        }

        static int floorFrame = -1; static Vector3 floorAt; static Vector4 floor;
        /// <summary>The ground under a point as a plane (zero: none within 5 m), once for all the layers of one effect.</summary>
        static Vector4 Floor(Vector3 at)
        {
            if (floorFrame == Time.frameCount && (at - floorAt).sqrMagnitude < 0.01f) return floor;
            floorFrame = Time.frameCount; floorAt = at;
            return floor = Physics.Raycast(at + Vector3.up * 0.7f, Vector3.down, out var hit, 5.7f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)
                ? new Vector4(hit.normal.x, hit.normal.y, hit.normal.z, -Vector3.Dot(hit.normal, hit.point)) : Vector4.zero;
        }

        // ------------------------------------------------------------------ layers into pieces
        static Vector3 Cone(Vector3 axis, float spread) => spread <= 0f ? axis : (axis + UnityEngine.Random.insideUnitSphere * spread).normalized;

        /// <summary>One layer's pieces from a point: n of them (its count, unless a stream asks for fewer).</summary>
        internal static void Emit(Layer l, Vector3 at, Vector3 axis, float scale, Transform follow, Vector3 lineFrom, int n, Color? tint = null)
        {
            var r = l.Row; float s = r.Scaled ? scale : 1f;
            if (r.Shape == "light") { WarLight.Flash(at + axis * (r.Offset * s), l.C, r.Size0 * s, r.Bright, r.Life, follow); return; }
            if (r.Shape == "shake") { Footwork.Shake(at, r.Size0, r.Size1 * Mathf.Max(0.5f, s), r.Life); return; }
            if (l.Mat == null) return;
            var puffs = Puffs.Make(l.Tex, l.Mat, l.Lit);
            Vector4 floor = l.Lit && r.Shape == "puff" && r.Length <= 0f && Mathf.Max(r.Size0, r.Size1) * s > 0.6f ? Floor(at) : Vector4.zero;
            Color colour = l.C; if (tint.HasValue) { colour *= tint.Value; colour.a = l.C.a; }
            for (int i = 0; i < n; i++)
            {
                float vary = n > 1 ? UnityEngine.Random.Range(0.75f, 1.25f) : 1f;
                var p = new Puffs.P
                {
                    Floor = floor, C = colour, Life = r.Life * vary, S0 = r.Size0 * s * vary, S1 = r.Size1 * s * vary, Drag = r.Drag, Fall = r.Fall,
                    Delay = r.Delay + (r.Jitter > 0f ? UnityEngine.Random.value * r.Jitter : 0f), Rot = UnityEngine.Random.value * 6.28f,
                };
                Vector3 d = Cone(axis, r.Spread);
                switch (r.Shape)
                {
                    case "puff":
                        p.At = at + axis * (r.Offset * s) + (n > 1 || r.Scatter > 0f ? UnityEngine.Random.insideUnitSphere * r.Scatter * s : Vector3.zero);
                        p.V = d * (r.Speed * (r.Scaled ? Mathf.Sqrt(s) : 1f) * UnityEngine.Random.Range(0.5f, 1f)) + Vector3.up * r.Rise;
                        p.Streak = r.Length;
                        break;
                    case "plume":   // stands on its foot, along the axis (a tongue of flame, dust thrown up)
                    {
                        Vector3 side = UnityEngine.Random.insideUnitSphere; side -= axis * Vector3.Dot(side, axis);
                        p.Shape = Puffs.Shape.Plume; p.Length = r.Length;
                        p.At = at + axis * (r.Offset * s) + (r.Scatter > 0f ? side.normalized * (r.Scatter * s * UnityEngine.Random.Range(0.6f, 1f)) : Vector3.zero);
                        p.Axis = r.Spread > 0f ? (axis + side.normalized * r.Spread * UnityEngine.Random.Range(0.4f, 1f)).normalized : axis;
                        p.V = d * r.Speed + Vector3.up * r.Rise; p.Rot = 0f;
                        break;
                    }
                    case "ring":    // lies flat across the axis
                        p.Shape = Puffs.Shape.Ring; p.At = at + axis * (0.12f + r.Offset * s); p.Axis = axis;
                        break;
                    case "shell":   // a spent case, thrown out to the weapon's right
                    {
                        Vector3 right = Vector3.Cross(Vector3.up, axis).normalized;
                        p.Shape = Puffs.Shape.Shell; p.Length = r.Length * s;
                        p.At = at + axis * (r.Offset * s); p.Axis = UnityEngine.Random.onUnitSphere;
                        p.V = right * (r.Speed * UnityEngine.Random.Range(0.8f, 1.2f)) + Vector3.up * (r.Rise * UnityEngine.Random.Range(0.8f, 1.2f)) - axis * 0.4f;
                        break;
                    }
                    default:        // from the muzzle to where the shot struck: bullet, ball, wake, beam, arc
                    {
                        Vector3 v = at - lineFrom; float dist = v.magnitude; if (dist < 0.05f) return;
                        p.At = lineFrom; p.Axis = v / dist; p.Dist = dist; p.Speed = r.Speed; p.Length = r.Length; p.Rot = 0f;
                        p.Shape = r.Shape == "bullet" ? Puffs.Shape.Bullet : r.Shape == "ball" ? Puffs.Shape.Ball : r.Shape == "arc" ? Puffs.Shape.Arc : Puffs.Shape.Wake;
                        if (r.Shape == "bullet") p.Life = (dist + r.Length) / Mathf.Max(20f, r.Speed);
                        else if (r.Shape == "ball") p.Life = dist / Mathf.Max(20f, r.Speed);
                        else if (r.Speed > 0f) p.Life = r.Life + dist / r.Speed;
                        break;
                    }
                }
                if (r.Follow && follow)
                {
                    var inv = Quaternion.Inverse(follow.rotation);
                    p.Follow = follow; p.At = inv * (p.At - follow.position); p.V = inv * p.V; p.Axis = inv * p.Axis;
                }
                puffs.Add(p);
            }
        }

        internal static void Count(string id) { Shown.TryGetValue(id, out int n); Shown[id] = n + 1; }
    }

    /// <summary>One effect as the game spawned it: turns the game's effect data into the sheet's layers, then goes.</summary>
    public sealed class WarFxPlayer : MonoBehaviour
    {
        public string Id; public float Size = 1f;
        // these stand on the ground or in the air as they are, whichever way their maker faces
        static readonly HashSet<string> upright = new HashSet<string> { "GROUND_SLAM", "DUST", "STEP_DUST", "TELEPORT", "WARP_RIFT", "FRAG_BLAST", "POD_LAND", "ERUPTION" };
        void Start()
        {
            var data = GetComponent<EffectComponent>().effectData;
            Vector3 at = transform.position, axis = transform.forward, from = at; float scale = 1f; Transform follow = null;
            if (data != null)
            {
                at = data.origin; scale = Mathf.Max(0.05f, data.scale); from = data.start;
                follow = data.ResolveChildLocatorTransformReference();
                if (follow)
                {
                    from = follow.position;
                    // the way the weapon points: its muzzle's own, or (a node set some other way round) where its bearer aims
                    var root = data.ResolveNetworkedObjectReference();
                    var bank = root ? root.GetComponent<InputBankTest>() : null;
                    axis = follow.forward;
                    if (bank && Vector3.Dot(axis, bank.aimDirection) < 0.8f) axis = bank.aimDirection;
                }
            }
            scale *= Size;
            if (upright.Contains(Id)) { axis = Vector3.up; follow = null; }
            WarFx.Count(Id);
            // dust is the colour of the ground it comes off
            Color? ground = null;
            if (Id == "GROUND_SLAM" || Id == "DUST" || Id == "STEP_DUST" || Id == "FRAG_BLAST" || Id == "POD_LAND" || Id == "ERUPTION" || Id == "GROUND_SHOT") ground = WarFx.Ground(at);
            foreach (var l in WarFx.LayersOf(Id)) WarFx.Emit(l, at, axis, scale, follow, from, Mathf.Max(1, (int)l.Row.Count), l.Lit ? ground : null);
            Destroy(gameObject);
        }
    }

    /// <summary>An effect that keeps coming from a point of a model until its time is up or it is stopped.</summary>
    public sealed class WarFxStream : MonoBehaviour
    {
        public string Id; public Transform From; public Func<Vector3> Along; public float Scale = 1f, Until;
        float[] owed;
        public void Stop() { if (this) Destroy(gameObject); }
        void LateUpdate()
        {
            var ls = WarFx.LayersOf(Id);
            if (!From || Time.time >= Until) { Destroy(gameObject); return; }
            if (owed == null) { owed = new float[ls.Length]; WarFx.Count(Id); for (int i = 0; i < ls.Length; i++) owed[i] = 1f; }
            Vector3 at = From.position, axis = Along != null ? Along().normalized : From.forward;
            for (int i = 0; i < ls.Length; i++)
            {
                owed[i] += ls[i].Row.Count * Time.deltaTime;   // (a stream's count is pieces a second)
                int n = Mathf.Min(8, (int)owed[i]); if (n < 1) continue;
                owed[i] = Mathf.Min(1f, owed[i] - n);
                WarFx.Emit(ls[i], at, axis, Scale, From, at, n);
            }
        }
    }

    /// <summary>A soft warm light on a character shown in the lobby, from beside the camera: under the lobby's own light dark armour is a silhouette.</summary>
    public sealed class KeyLight : MonoBehaviour
    {
        Light lamp;
        void Start()
        {
            lamp = new GameObject("KeyLight").AddComponent<Light>();
            lamp.transform.SetParent(transform, false);
            lamp.type = LightType.Spot; lamp.shadows = LightShadows.None; lamp.range = 9f; lamp.spotAngle = 38f; lamp.intensity = 2.2f; lamp.color = new Color(1f, 0.93f, 0.82f);
        }
        void LateUpdate()
        {
            var cam = Camera.main; if (!cam || !lamp) return;
            Vector3 at = transform.position + Vector3.up * 1.3f, to = cam.transform.position - at; to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return;
            to.Normalize();
            lamp.transform.position = at + to * 3.6f + Vector3.Cross(Vector3.up, to) * 1.6f + Vector3.up * 1.5f;
            lamp.transform.rotation = Quaternion.LookRotation(at - lamp.transform.position);
        }
    }

    /// <summary>The light of a flash or a blast on what stands near it: a handful at a time, the oldest making way.</summary>
    public sealed class WarLight : MonoBehaviour
    {
        const int Most = 10;
        static readonly List<WarLight> pool = new List<WarLight>();
        Light lamp; float born, life, power; Transform follow; Vector3 off;

        public static void Flash(Vector3 at, Color c, float range, float bright, float life, Transform follow)
        {
            var cam = Camera.main;
            if (cam && (cam.transform.position - at).sqrMagnitude > 120f * 120f) return;
            pool.RemoveAll(x => !x);
            var l = pool.Find(x => !x.lamp.enabled);
            if (!l && pool.Count < Most)
            {
                l = new GameObject("WF_Light").AddComponent<WarLight>();
                l.lamp = l.gameObject.AddComponent<Light>(); l.lamp.type = LightType.Point; l.lamp.shadows = LightShadows.None; l.lamp.renderMode = LightRenderMode.ForcePixel;
                pool.Add(l);
            }
            if (!l) { l = pool[0]; pool.RemoveAt(0); pool.Add(l); }
            l.follow = follow; l.off = follow ? Quaternion.Inverse(follow.rotation) * (at - follow.position) : at;
            l.transform.position = at; l.born = Time.time; l.life = Mathf.Max(0.02f, life); l.power = bright;
            l.lamp.color = c.gamma; l.lamp.range = range; l.lamp.intensity = bright; l.lamp.enabled = true;
        }
        void LateUpdate()
        {
            if (!lamp.enabled) return;
            float t = (Time.time - born) / life;
            if (t >= 1f) { lamp.enabled = false; follow = null; return; }
            if (follow) transform.position = follow.position + follow.rotation * off;
            lamp.intensity = power * (1f - t) * (1f - t * 0.5f);
        }
    }
}
