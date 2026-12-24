using System;
using System.Collections;
using System.Collections.Generic;
using Path = System.IO.Path;
using System.Linq;
using System.Reflection;
using EntityStates;
using HarmonyLib;
using RoR2;
using RoR2.ContentManagement;
using RoR2.Projectile;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering;

namespace TitusDropsIn
{
    /// <summary>
    /// What each enemy shoots (projectiles sheet): the round its own weapon fires in Space Marine 2 or Dawn of War II, drawn with that
    /// game's textures and models and heard with its sounds, in place of the fireball, laser or spike of the Risk of Rain 2 monster
    /// underneath. A row names an enemy and one of its attacks; the attack keeps its timing, damage and cooldown.
    ///
    /// Shots are networked projectiles spawned by the host; everything seen and heard (round, trail, muzzle flash, report) hangs on the
    /// projectile's ghost, which every machine makes for itself, and hits are effects the host sends to everyone.
    /// </summary>
    public static class Projectiles
    {
        /// <summary>A texture out of either game, with its sheet of frames: "sm2:name" or "dow2:path", then "@CxR" (columns x rows of
        /// frames), ":n" (one frame) or ":anim" (played through), and "|v" where the picture runs up the texture instead of along it.</summary>
        public sealed class Tex
        {
            public Texture2D T; public int Cols = 1, Rows = 1, Cell; public bool Anim, AlongV;
            readonly Dictionary<float, Material> glow = new Dictionary<float, Material>(); Material plain;

            /// <summary>Light: added to what is behind it. (Unity's sprite shader multiplies colour by alpha and lets alpha hide what is
            /// behind: a huge colour with a tiny alpha hides nothing and only adds.)</summary>
            public Material Glow(float bright)
            {
                if (glow.TryGetValue(bright, out var m) && m) return m;
                const float K = 64f;
                float c = K * Mathf.Max(0.05f, bright);
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) c = Mathf.LinearToGammaSpace(c);   // (a material's colour is taken as gamma)
                m = new Material(Shader) { name = "PF_glow_" + (T ? T.name : "white"), mainTexture = T, color = new Color(c, c, c, 1f / K) };
                return glow[bright] = m;
            }
            /// <summary>Smoke and matter: laid over what is behind it.</summary>
            public Material Plain => plain ? plain : plain = new Material(Shader) { name = "PF_plain_" + T.name, mainTexture = T, color = Color.white };

            public int Frames => Cols * Rows;
            public Rect Frame(int i)
            {
                i = Mathf.Clamp(i, 0, Frames - 1);
                return new Rect(i % Cols / (float)Cols, i / Cols / (float)Rows, 1f / Cols, 1f / Rows);
            }
            static Shader shader;
            static Shader Shader => shader ? shader : shader = UnityEngine.Shader.Find("Sprites/Default");
        }

        public sealed class Look
        {
            public ProjectilesRow Row;
            public Tex Core, Glow, Trail, Smoke, Flash, Hit;
            public GameObject Shot, Ghost, HitFx, ChargeFx, Line, Stream;
            public float DamageScale = 1f;
            public Color CoreC, GlowC, TrailC, SmokeC, HitC;
            public string Note = "";
            // test mode and the fork check
            public int Fired, Seen, Hits;
        }

        static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>();
        static readonly Dictionary<string, Tex> textures = new Dictionary<string, Tex>();
        static readonly Dictionary<GameObject, string> attackOf = new Dictionary<GameObject, string>();
        static readonly HashSet<GameObject> ours = new HashSet<GameObject>();
        public static readonly List<string> Missing = new List<string>();
        public static IEnumerable<Look> All => looks.Values;
        public static string Error;
        /// <summary>An effect with nothing in it: for states that must be given one. Blank stays until its state removes it; Nothing goes by itself.</summary>
        public static GameObject Blank, Nothing;
        static readonly Tex White = new Tex();

        public static string Key(string enemy, string attack) => enemy + "|" + attack;
        public static Look Of(string enemy, string attack) => looks.TryGetValue(Key(enemy, attack), out var l) ? l : null;
        public static Look Get(string key) => key != null && looks.TryGetValue(key, out var l) ? l : null;
        public static Look Of(CharacterBody body, string attack)
        {
            var kind = body ? Tyranids.Of(body.bodyIndex) : null;
            return kind == null ? null : Of(kind.Row.Id, attack);
        }

        // ------------------------------------------------------------------ building
        const string Fireball = "RoR2/Base/Lemurian/Fireball.prefab", BigFireball = "RoR2/Base/LemurianBruiser/LemurianBigFireball.prefab",
            WispCannon = "RoR2/Base/GreaterWisp/WispCannon.prefab", Voidspike = "RoR2/Base/ImpBoss/ImpVoidspikeProjectile.prefab",
            VagrantCannon = "RoR2/Base/Vagrant/VagrantCannon.prefab", TrackingBomb = "RoR2/Base/Vagrant/VagrantTrackingBomb.prefab", Sunder = "RoR2/Base/BeetleGuard/Sunder.prefab";
        static GameObject Load(string address) => Addressables.LoadAssetAsync<GameObject>(address).WaitForCompletion();

        public static void Build(ContentPack pack)
        {
            var t0 = DateTime.Now;
            attackOf[Load(VagrantCannon)] = "barrage"; attackOf[Load(TrackingBomb)] = "bomb"; attackOf[Load(Sunder)] = "wave";
            Blank = FxPrefab("PF_Blank"); Nothing = FxPrefab("PF_Nothing"); Nothing.AddComponent<Vanish>();
            pack.effectDefs.Add(new[] { new EffectDef(Blank), new EffectDef(Nothing) });
            int built = 0;
            foreach (var row in Sheets.Projectiles)
            {
                var kind = Tyranids.Of(row.Enemy);
                if (kind == null) continue;   // its game is not installed, or the unit could not be built
                try { BuildRow(pack, row, kind); built++; }
                catch (Exception e) { looks.Remove(Key(row.Enemy, row.Attack)); Missing.Add(row.Id + ": " + e.Message); Plugin.Log.LogError($"projectile {row.Id} could not be built, {row.Enemy} keeps its base monster's: {e}"); }
            }
            Plugin.Log.LogInfo($"projectiles: {built} of {Sheets.Projectiles.Length} rows built in {(DateTime.Now - t0).TotalSeconds:0.0}s, {textures.Count} textures" + (Missing.Count > 0 ? "; missing: " + string.Join(", ", Missing.Take(8)) : ""));
        }

        static Color Tint(Vector3 v) => new Color(v.x, v.y, v.z, 1f).linear;

        static void BuildRow(ContentPack pack, ProjectilesRow row, Tyranids.Built kind)
        {
            string key = Key(row.Enemy, row.Attack);
            var l = new Look
            {
                Row = row, Core = Texture(row.Core), Glow = Texture(row.Glow), Trail = Texture(row.Trail), Smoke = Texture(row.Smoke), Flash = Texture(row.Flash), Hit = Texture(row.Hit),
                CoreC = Tint(row.CoreColor), GlowC = Tint(row.GlowColor), TrailC = Tint(row.TrailColor), SmokeC = Tint(row.SmokeColor), HitC = Tint(row.HitColor),
            };
            looks[key] = l;
            string name = "PF_" + row.Id;

            l.HitFx = FxPrefab(name + "_Hit"); l.HitFx.AddComponent<HitFx>().Key = key;
            pack.effectDefs.Add(new[] { new EffectDef(l.HitFx) });
            l.ChargeFx = FxPrefab(name + "_Charge"); l.ChargeFx.AddComponent<ChargeFx>().Key = key;

            // the line a Golem or a Titan aims with before it fires: the player's warning, in the shot's colour
            l.Line = FxPrefab(name + "_Aim");
            var lr = l.Line.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.positionCount = 2; lr.sharedMaterial = White.Glow(1.5f); lr.shadowCastingMode = ShadowCastingMode.Off; lr.receiveShadows = false;
            lr.startColor = lr.endColor = new Color(l.GlowC.r, l.GlowC.g, l.GlowC.b, 0.7f); lr.startWidth = lr.endWidth = 0f;

            if (row.Kind == "jet" || row.Kind == "beam")
            {
                l.Stream = FxPrefab(name + "_Stream");
                var end = new GameObject("LaserEnd").transform; end.SetParent(l.Stream.transform, false);
                var loc = l.Stream.AddComponent<ChildLocator>();
                AccessTools.Field(typeof(ChildLocator), "transformPairs").SetValue(loc, new[] { new ChildLocator.NameTransformPair { name = "LaserEnd", transform = end } });
                var s = l.Stream.AddComponent<StreamFx>(); s.Key = key; s.End = end;
            }
            if (row.Base != "none")
            {
                BuildGhost(l, key, name);
                BuildShot(l, name, kind);
                pack.projectilePrefabs.Add(new[] { l.Shot });
                // (a shot that can itself be shot down has a body of its own)
                if (l.Shot.GetComponent<CharacterBody>()) pack.bodyPrefabs.Add(new[] { l.Shot });
                ours.Add(l.Shot);
            }
        }

        static GameObject FxPrefab(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Prefabs.Holder, false);
            go.AddComponent<EffectComponent>();
            var v = go.AddComponent<VFXAttributes>();
            v.DoNotPool = true; v.vfxPriority = VFXAttributes.VFXPriority.Always; v.vfxIntensity = VFXAttributes.VFXIntensity.Low;
            go.AddComponent<ScaleParticleSystemDuration>().particleSystems = Array.Empty<ParticleSystem>();   // (the game's states tell a charge how long it lasts through this)
            return go;
        }

        static void BuildGhost(Look l, string key, string name)
        {
            var row = l.Row;
            l.Ghost = new GameObject(name + "_Ghost");
            l.Ghost.transform.SetParent(Prefabs.Holder, false);
            l.Ghost.AddComponent<ProjectileGhostController>();
            l.Ghost.AddComponent<VFXAttributes>().DoNotPool = true;
            var g = l.Ghost.AddComponent<ShotGhost>(); g.Key = key;
            if (row.Model == "none") return;
            try
            {
                var parts = row.Model.Split(new[] { ':' }, 2);
                var m = parts[0] == "dow2" ? Dow2Prop(parts[1]) : DropPod.BuildProp(parts[1], 512, new Sm2Model.Stats(), parts[1]);
                var hold = new GameObject("Model").transform; hold.SetParent(l.Ghost.transform, false);
                m.transform.SetParent(hold, false);
                m.transform.localPosition = Vector3.zero;
                m.transform.localRotation = Quaternion.FromToRotation(Axis(row.ModelAxis), Vector3.forward) * m.transform.localRotation;
                m.transform.localScale = Vector3.one * row.ModelScale;
                int drawn = 0;
                foreach (var r in m.GetComponentsInChildren<Renderer>(true))
                {
                    drawn++;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    if (row.ModelGlow <= 0f) continue;
                    var mat = new Material(r.sharedMaterial);
                    if (mat.HasProperty("_EmTex") && mat.HasProperty("_EmPower")) { mat.SetTexture("_EmTex", mat.mainTexture); mat.SetColor("_EmColor", new Color(row.CoreColor.x, row.CoreColor.y, row.CoreColor.z)); mat.SetFloat("_EmPower", row.ModelGlow); }
                    r.sharedMaterial = mat;
                }
                if (drawn == 0) throw new Exception("the model draws nothing");
                g.Model = hold;
            }
            catch (Exception e) { Missing.Add(row.Id + " model: " + e.Message); }
        }

        static Vector3 Axis(string a) => a == "y" ? Vector3.up : a == "-y" ? Vector3.down : a == "-z" ? Vector3.back : a == "x" ? Vector3.right : a == "-x" ? Vector3.left : Vector3.forward;

        static GameObject Dow2Prop(string path)
        {
            var b = Dow2Model.Build(Dow2Model.Load(path), null, new Dow2Model.BuildOptions { TextureMax = 512, Template = Sm2Model.Template, Textures = false });
            foreach (var bm in b.Materials)
            {
                if (bm.Diffuse == null) continue;
                var m = Sm2Model.MakeMaterial(Path.GetFileNameWithoutExtension(bm.Diffuse), Dow2Dds.Load(bm.Diffuse, 512));
                foreach (var r in b.Renderers) if (r.sharedMaterial == bm.Unity) r.sharedMaterial = m;
            }
            return b.Root;
        }

        static readonly FieldInfo flightLoop = AccessTools.Field(typeof(ProjectileController), "flightSoundLoop");

        static void BuildShot(Look l, string name, Tyranids.Built kind)
        {
            var row = l.Row;
            // the projectile the base monster would fire: what it does to its target is what the new one does
            string baseBody = kind.Row.CloneBody;
            string stock = row.Attack == "bomb" ? TrackingBomb : row.Attack == "barrage" ? VagrantCannon : row.Attack == "wave" ? Sunder
                : baseBody.Contains("/GreaterWisp/") ? WispCannon : baseBody.Contains("/ImpBoss/") ? Voidspike : baseBody.Contains("LemurianBruiser") ? BigFireball : Fireball;
            bool own = row.Base == "stock";
            var src = Load(own ? stock : row.Base == "blast" ? BigFireball : Fireball);
            var go = l.Shot = Prefabs.Clone(src, name + "_Shot", true);
            var pc = go.GetComponent<ProjectileController>();
            pc.ghostPrefabAddress = new AssetReferenceT<GameObject>("");
#pragma warning disable CS0618
            pc.ghostPrefab = l.Ghost;
#pragma warning restore CS0618
            pc.startSound = ""; flightLoop?.SetValue(pc, null);
            pc.allowPrediction = false;   // fired by the host for everyone: each machine draws the host's round

            var simple = go.GetComponent<ProjectileSimple>();
            var boom = go.GetComponent<ProjectileImpactExplosion>();
            var single = go.GetComponent<ProjectileSingleTargetImpact>();
            var notes = new List<string>();
            if (own)
            {
                // every effect it carries (burst, pops, fizzle) becomes the row's own
                foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (!c || c is ProjectileController) continue;
                    foreach (var f in c.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (f.FieldType != typeof(GameObject) || !(f.GetValue(c) is GameObject g) || !g || g.transform.IsChildOf(go.transform)) continue;
                        if (g.GetComponent<EffectComponent>()) { f.SetValue(c, l.HitFx); notes.Add(c.GetType().Name + "." + f.Name); }
                    }
                }
                if (simple) { simple.lifetime = Mathf.Clamp(simple.lifetime, 0.5f, 12f); if (row.Speed > 0f) simple.desiredForwardSpeed = row.Speed; }
                if (boom) { boom.lifetime = Mathf.Clamp(boom.lifetime, 0.5f, 12f); Quiet(boom); if (row.Blast > 0f) boom.blastRadius = row.Blast; }
            }
            else
            {
                float life = row.Lifetime > 0f ? row.Lifetime : Mathf.Clamp(260f / Mathf.Max(10f, row.Speed), 1.5f, 8f);
                if (simple)
                {
                    simple.lifetime = life; simple.desiredForwardSpeed = row.Speed; simple.lifetimeExpiredEffect = null;
                    simple.enableVelocityOverLifetime = false; simple.oscillate = false; simple.updateAfterFiring = false;
                }
                if (boom)
                {
                    boom.lifetime = life; boom.lifetimeRandomOffset = 0f; Quiet(boom);
                    boom.blastRadius = Mathf.Max(0.5f, row.Blast); boom.blastDamageCoefficient = 1f; boom.blastProcCoefficient = 1f;
                    boom.falloffModel = row.Blast > 2f ? BlastAttack.FalloffModel.SweetSpot : BlastAttack.FalloffModel.None;
                    boom.explosionEffect = l.HitFx; boom.impactEffect = l.HitFx; boom.expiredEffect = null; boom.blastImpactEffect = null;
                    boom.destroyOnEnemy = true; boom.destroyOnWorld = true; boom.impactOnWorld = true; boom.timerAfterImpact = false; boom.destroyOnDistance = false;
                    boom.fireChildren = false; boom.applyDot = false; boom.preserveExplosionOrientation = false;
                }
                if (single)
                {
                    single.impactEffect = boom ? null : l.HitFx; single.destroyOnWorld = true; single.destroyWhenNotAlive = true; single.hitSound = null; single.enemyHitSound = null;
#pragma warning disable CS0618
                    single.hitSoundString = ""; single.enemyHitSoundString = "";
#pragma warning restore CS0618
                }
                if (!boom && !single) throw new Exception("the projectile it is built on deals no damage of its own");
                var pd = go.GetComponent<ProjectileDamage>();
                if (pd) pd.damageType = DamageType.Generic;   // a bolt round does not set fire as a fireball does
                pc.procCoefficient = 1f / Mathf.Max(1f, row.Burst);
                var rb = go.GetComponent<Rigidbody>();
                if (rb) { rb.useGravity = false; if (!rb.isKinematic) rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; }   // (fast rounds do not skip through walls)
                go.transform.localScale = Vector3.one;
                if (row.HitRadius > 0f)
                    foreach (var c in go.GetComponents<Collider>())
                    {
                        if (c is SphereCollider sp) { sp.radius = row.HitRadius; sp.center = Vector3.zero; }
                        else if (c is CapsuleCollider cp) { cp.radius = row.HitRadius; cp.height = row.HitRadius * 2f; cp.center = Vector3.zero; }
                        else if (c is BoxCollider bx) { bx.size = Vector3.one * row.HitRadius * 2f; bx.center = Vector3.zero; }
                    }
                // the base monster's round puts only part of its damage in its burst: the same total here
                if (row.Attack == "main" && !baseBody.Contains("/Golem/"))
                {
                    var sb = Load(stock).GetComponent<ProjectileImpactExplosion>();
                    if (sb && sb.blastDamageCoefficient > 0.01f) l.DamageScale = sb.blastDamageCoefficient;
                }
            }
            l.Note = $"{(own ? "own" : row.Base)} [{string.Join(" ", go.GetComponents<MonoBehaviour>().Where(c => c).Select(c => c.GetType().Name.Replace("Projectile", "")))}] x{l.DamageScale:0.##}" + (notes.Count > 0 ? " effects " + string.Join(" ", notes) : "");
            Plugin.Log.LogInfo($"projectile {row.Id}: {row.Weapon}, {l.Note}");
        }

        static void Quiet(ProjectileImpactExplosion b)
        {
            b.lifetimeExpiredSound = null;
#pragma warning disable CS0618
            b.explosionSoundString = ""; b.lifetimeExpiredSoundString = "";
#pragma warning restore CS0618
        }

        static Tex Texture(string spec)
        {
            if (string.IsNullOrEmpty(spec) || spec == "none") return null;
            if (textures.TryGetValue(spec, out var t)) return t;
            t = new Tex();
            string s = spec;
            if (s.EndsWith("|v", StringComparison.Ordinal)) { t.AlongV = true; s = s.Substring(0, s.Length - 2); }
            int at = s.IndexOf('@');
            if (at > 0)
            {
                var f = s.Substring(at + 1).Split(':'); s = s.Substring(0, at);
                var cr = f[0].Split('x'); t.Cols = int.Parse(cr[0]); t.Rows = int.Parse(cr[1]);
                if (f.Length > 1) { if (f[1] == "anim") t.Anim = true; else t.Cell = int.Parse(f[1]); }
                else t.Cell = -1;   // any one of them
            }
            try
            {
                var p = s.Split(new[] { ':' }, 2);
                t.T = p[0] == "dow2" ? Dow2Dds.Load("art/fx/textures/" + p[1] + ".dds", 512) : Pct.Load(p[1], t.Frames > 1 ? 2048 : 512, false);
            }
            catch (Exception e) { Missing.Add(s + ": " + e.Message); t = null; }
            return textures[spec] = t;
        }

        // ------------------------------------------------------------------ firing
        static bool relaunch;
        /// <summary>A round of ours goes out as it is: from the muzzle it was given.</summary>
        public static bool Launching => relaunch;

        /// <summary>The base monster fires: its projectile becomes the row's (the start is already the weapon's muzzle).</summary>
        public static void Swap(ref FireProjectileInfo info, CharacterBody body, string enemy, Transform muzzle)
        {
            if (!info.projectilePrefab || ours.Contains(info.projectilePrefab)) return;
            if (!attackOf.TryGetValue(info.projectilePrefab, out var attack)) attack = "main";
            var l = Of(enemy, attack);
            if (l == null || !l.Shot) return;
            Arm(ref info, l);
            l.Fired++;
            if (l.Row.Burst > 1f) Plugin.Instance.StartCoroutine(Burst(l, info, body, muzzle));
        }

        static void Arm(ref FireProjectileInfo info, Look l)
        {
            int n = Mathf.Max(1, (int)l.Row.Burst);
            info.projectilePrefab = l.Shot;
            info.damage *= l.DamageScale / n; info.force /= n;
            // (the prefab flies at the row's speed on every machine; a speed given only here would be the host's alone)
            if (l.Row.Speed > 0f) info.speedOverride = l.Row.Speed; else info.useSpeedOverride = false;
        }

        static IEnumerator Burst(Look l, FireProjectileInfo info, CharacterBody body, Transform muzzle)
        {
            int n = (int)l.Row.Burst;
            for (int i = 1; i < n; i++)
            {
                yield return new WaitForSeconds(l.Row.Interval);
                if (!body || !body.healthComponent || !body.healthComponent.alive) yield break;
                if (muzzle && !Physics.Linecast(body.corePosition, muzzle.position, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) info.position = muzzle.position;
                info.rotation = Util.QuaternionSafeLookRotation(Spread(Aim(body, info.position), l.Row.Spread));
                info.crit = Util.CheckRoll(body.crit, body.master);
                Send(info, l);
            }
        }

        static void Send(FireProjectileInfo info, Look l)
        {
            relaunch = true;
            try { ProjectileManager.instance.FireProjectile(info); l.Fired++; }
            catch (Exception e) { Plugin.Log.LogWarning($"projectile {l.Row.Id}: {e.Message}"); }
            finally { relaunch = false; }
        }

        /// <summary>One shot of a row from a point: for the base monsters whose attack was a ray rather than a projectile.</summary>
        public static void Fire(Look l, CharacterBody body, Transform muzzle, Vector3 from, Vector3 dir, float damage, float force)
        {
            var info = new FireProjectileInfo
            {
                projectilePrefab = l.Shot, position = from, rotation = Util.QuaternionSafeLookRotation(Spread(dir, l.Row.Spread)), owner = body.gameObject,
                damage = damage, force = force, crit = Util.CheckRoll(body.crit, body.master), damageColorIndex = DamageColorIndex.Default,
            };
            Arm(ref info, l);
            Send(info, l);
            if (l.Row.Burst > 1f) Plugin.Instance.StartCoroutine(Burst(l, info, body, muzzle));
        }

        /// <summary>From a point towards what the body aims at.</summary>
        public static Vector3 Aim(CharacterBody body, Vector3 from)
        {
            var ray = body.inputBank ? new Ray(body.inputBank.aimOrigin, body.inputBank.aimDirection) : new Ray(body.corePosition, body.transform.forward);
            Vector3 at = Util.CharacterRaycast(body.gameObject, ray, out var hit, 200f, LayerIndex.world.mask | LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Ignore) ? hit.point : ray.GetPoint(100f);
            Vector3 d = at - from;
            return d.magnitude > 1.5f && Vector3.Dot(d.normalized, ray.direction) > 0.3f ? d.normalized : ray.direction;
        }

        static Vector3 Spread(Vector3 dir, float deg) => deg <= 0f ? dir : Util.ApplySpread(dir, 0f, deg, 1f, 1f);

        public static Transform Muzzle(CharacterBody body)
        {
            var vis = TyranidVisual.Of(body);
            if (vis) return vis.Muzzle;
            var dv = Dow2EnemyVisual.Of(body);
            return dv ? dv.Muzzle : null;
        }

        // the camera everything flat turns to
        static int camFrame = -1; static Vector3 cam;
        public static Vector3 Eye
        {
            get
            {
                if (camFrame != Time.frameCount) { camFrame = Time.frameCount; var c = Camera.main; if (c) cam = c.transform.position; }
                return cam;
            }
        }
    }

    // ====================================================================== drawing
    /// <summary>A mesh made anew each frame in world space: flat pieces turned to the camera, of one material.</summary>
    sealed class FxMesh
    {
        readonly GameObject go; readonly Mesh mesh;
        readonly List<Vector3> v = new List<Vector3>(); readonly List<Vector2> uv = new List<Vector2>(); readonly List<Color> col = new List<Color>(); readonly List<int> tri = new List<int>();

        public FxMesh(Material m)
        {
            go = new GameObject("PF_Fx");
            mesh = new Mesh { name = "PF_Fx" }; mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        public void Begin() { v.Clear(); uv.Clear(); col.Clear(); tri.Clear(); }
        public void End()
        {
            if (!mesh) return;
            mesh.Clear();
            if (v.Count == 0) return;
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetColors(col); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
        }
        public void Destroy() { if (mesh) UnityEngine.Object.Destroy(mesh); if (go) UnityEngine.Object.Destroy(go); }

        void Corner(Vector3 p, float u, float w, Color c) { v.Add(p); uv.Add(new Vector2(u, w)); col.Add(c); }
        void Face(int i) { tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3); }

        /// <summary>A square facing the camera.</summary>
        public void Billboard(Vector3 p, float size, float rot, Rect f, Color c)
        {
            Vector3 z = Projectiles.Eye - p; if (z.sqrMagnitude < 1e-4f) return;
            z.Normalize();
            Vector3 x = Vector3.Cross(Vector3.up, z); if (x.sqrMagnitude < 1e-5f) x = Vector3.right; x.Normalize();
            Vector3 y = Vector3.Cross(z, x);
            if (rot != 0f) { float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot); var x2 = x * cs + y * sn; y = y * cs - x * sn; x = x2; }
            x *= size * 0.5f; y *= size * 0.5f;
            int i = v.Count;
            Corner(p - x - y, f.xMin, f.yMax, c); Corner(p - x + y, f.xMin, f.yMin, c); Corner(p + x + y, f.xMax, f.yMin, c); Corner(p + x - y, f.xMax, f.yMax, c);
            Face(i);
        }

        /// <summary>A long piece lying along its flight, its head (the texture's right end) at the front, rolled to face the camera.</summary>
        public void Streak(Vector3 head, Vector3 dir, float length, float width, Rect f, bool alongV, Color c)
        {
            Vector3 tail = head - dir * length;
            Vector3 side = Vector3.Cross(dir, Projectiles.Eye - (head + tail) * 0.5f);
            if (side.sqrMagnitude < 1e-6f) return;
            side = side.normalized * (width * 0.5f);
            int i = v.Count;
            if (alongV) { Corner(tail - side, f.xMin, f.yMax, c); Corner(head - side, f.xMin, f.yMin, c); Corner(head + side, f.xMax, f.yMin, c); Corner(tail + side, f.xMax, f.yMax, c); }
            else { Corner(tail - side, f.xMin, f.yMax, c); Corner(head - side, f.xMax, f.yMax, c); Corner(head + side, f.xMax, f.yMin, c); Corner(tail + side, f.xMin, f.yMin, c); }
            Face(i);
        }

        /// <summary>A ribbon through points (newest last): width and strength from its tail (0) to its head (1).</summary>
        public void Ribbon(List<Vector3> p, List<float> at, float width, float tailWidth, float perMetre, float slide, Projectiles.Tex t, Color c)
        {
            if (p.Count < 2) return;
            int cell = t.Cell < 0 ? 0 : t.Cell; var f = t.Frame(cell);
            float run = slide; int first = v.Count;
            for (int i = 0; i < p.Count; i++)
            {
                Vector3 d = p[Mathf.Min(i + 1, p.Count - 1)] - p[Mathf.Max(i - 1, 0)];
                Vector3 side = Vector3.Cross(d, Projectiles.Eye - p[i]);
                side = side.sqrMagnitude < 1e-8f ? Vector3.zero : side.normalized * (Mathf.Lerp(tailWidth, width, at[i]) * 0.5f);
                if (i > 0) run += (p[i] - p[i - 1]).magnitude * perMetre;
                var k = c; k.a *= at[i];
                if (t.AlongV) { Corner(p[i] - side, f.xMin, run, k); Corner(p[i] + side, f.xMax, run, k); }
                else { Corner(p[i] - side, run, f.yMin, k); Corner(p[i] + side, run, f.yMax, k); }
                if (i == 0) continue;
                int b = first + i * 2;
                tri.Add(b - 2); tri.Add(b); tri.Add(b - 1); tri.Add(b - 1); tri.Add(b); tri.Add(b + 1);
            }
        }
    }

    /// <summary>The trail a round leaves: it outlives the round and fades where it hangs.</summary>
    sealed class ShotTrail : MonoBehaviour
    {
        struct P { public Vector3 At; public float T; }
        readonly List<P> path = new List<P>(); readonly List<Vector3> pts = new List<Vector3>(); readonly List<float> str = new List<float>();
        FxMesh glow, smoke; Projectiles.Look look; float keep; bool released;

        public static ShotTrail Make(Projectiles.Look l)
        {
            if (l.Trail == null && l.Smoke == null) return null;
            var t = new GameObject("PF_Trail").AddComponent<ShotTrail>();
            t.look = l;
            if (l.Trail != null) t.glow = new FxMesh(l.Trail.Glow(l.Row.Bright));
            if (l.Smoke != null) t.smoke = new FxMesh(l.Smoke.Plain);
            t.keep = Mathf.Max(l.Trail != null ? l.Row.TrailTime : 0f, l.Smoke != null ? l.Row.SmokeTime : 0f);
            return t;
        }
        public void Push(Vector3 p)
        {
            if (path.Count > 1 && (path[path.Count - 2].At - p).sqrMagnitude < 0.09f) path[path.Count - 1] = new P { At = p, T = Time.time };
            else path.Add(new P { At = p, T = Time.time });
        }
        public void Release() { released = true; }

        void LateUpdate()
        {
            path.RemoveAll(x => Time.time - x.T > keep);
            if (released && path.Count < 2) { Destroy(gameObject); return; }
            Draw(glow, look.Trail, look.Row.TrailTime, look.Row.TrailWidth, look.Row.TrailWidth * 0.3f, look.TrailC, 0.25f);
            Draw(smoke, look.Smoke, look.Row.SmokeTime, look.Row.SmokeWidth * 0.5f, look.Row.SmokeWidth * 1.6f, look.SmokeC, 0.18f);   // (smoke spreads as it ages)
        }
        void Draw(FxMesh m, Projectiles.Tex t, float time, float width, float tail, Color c, float perMetre)
        {
            if (m == null) return;
            pts.Clear(); str.Clear();
            foreach (var x in path) { float a = 1f - (Time.time - x.T) / Mathf.Max(0.01f, time); if (a <= 0f) continue; pts.Add(x.At); str.Add(a); }
            m.Begin();
            if (m == smoke) c.a = 0.55f;
            m.Ribbon(pts, str, width, tail, perMetre, 0f, t, c);
            m.End();
        }
        void OnDestroy() { glow?.Destroy(); smoke?.Destroy(); }
    }

    /// <summary>Short-lived flat pieces: a muzzle's flash, a burst, sparks, flame. Goes when the last is gone.</summary>
    sealed class Puffs : MonoBehaviour
    {
        public struct P { public Vector3 At, V; public float Born, Life, S0, S1, Rot, Drag, Fall, Streak; public Color C; public int Cell; }
        readonly List<P> live = new List<P>(); FxMesh mesh; Projectiles.Tex tex;
        public bool Hold;

        public static Puffs Make(Projectiles.Tex t, Material m)
        {
            var p = new GameObject("PF_Puffs").AddComponent<Puffs>();
            p.tex = t; p.mesh = new FxMesh(m);
            return p;
        }
        public void Add(P p)
        {
            p.Born = Time.time;
            if (!tex.Anim) p.Cell = tex.Cell < 0 ? UnityEngine.Random.Range(0, tex.Frames) : tex.Cell;
            live.Add(p);
        }
        void LateUpdate()
        {
            float dt = Time.deltaTime;
            mesh.Begin();
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var p = live[i]; float t = (Time.time - p.Born) / Mathf.Max(0.01f, p.Life);
                if (t >= 1f) { live.RemoveAt(i); continue; }
                p.V *= Mathf.Exp(-p.Drag * dt); p.V.y -= p.Fall * dt; p.At += p.V * dt; live[i] = p;
                var f = tex.Frame(tex.Anim ? (int)(t * tex.Frames) : p.Cell);
                var c = p.C; c.a *= tex.Anim ? Mathf.Clamp01((1f - t) * 4f) : 1f - t * t;
                float s = Mathf.Lerp(p.S0, p.S1, 1f - (1f - t) * (1f - t));
                if (p.Streak > 0f) { float v = p.V.magnitude; if (v > 0.01f) mesh.Streak(p.At, p.V / v, s * p.Streak, s, f, tex.AlongV, c); }
                else mesh.Billboard(p.At, s, p.Rot, f, c);
            }
            mesh.End();
            if (live.Count == 0 && !Hold) Destroy(gameObject);
        }
        void OnDestroy() { mesh?.Destroy(); }
    }

    /// <summary>What is seen of a round on each machine: its body, glow and trail, and as it appears the weapon's flash and report.</summary>
    public sealed class ShotGhost : MonoBehaviour
    {
        public string Key; public Transform Model;
        Projectiles.Look look; ShotTrail trail; FxMesh core, glow; Puffs wave;
        Vector3 prev, cur, dir; float spin, nextPuff, born; int cell; bool gone;
        readonly List<Voice> flight = new List<Voice>();

        void Awake()
        {
            look = Projectiles.Get(Key);
            if (look == null) return;
            var r = look.Row; look.Seen++;
            prev = cur = transform.position; dir = transform.forward; born = Time.time;
            if (look.Core != null) { core = new FxMesh(look.Core.Glow(r.Bright)); cell = look.Core.Cell < 0 ? UnityEngine.Random.Range(0, look.Core.Frames) : look.Core.Cell; }
            if (look.Glow != null && r.GlowSize > 0f) glow = new FxMesh(look.Glow.Glow(r.Bright));
            trail = ShotTrail.Make(look);
            trail?.Push(cur);
            if (look.Flash != null && r.FlashSize > 0f)
            {
                var p = Puffs.Make(look.Flash, look.Flash.Glow(r.Bright));
                p.Add(new Puffs.P { At = cur + dir * (r.FlashSize * 0.2f), Life = 0.09f, S0 = r.FlashSize * 0.6f, S1 = r.FlashSize, Rot = UnityEngine.Random.value * 6.28f, C = look.CoreC });
            }
            Sounds.Play(r.FireSound, cur, null, 1f, true);
            Sounds.Play(r.FlightSound, null, transform, 1f, true, flight);
            var gc = GetComponent<ProjectileGhostController>();
            if (gc) { if (gc.ParentProjectileDestroyedEvent == null) gc.ParentProjectileDestroyedEvent = new UnityEngine.Events.UnityEvent(); gc.ParentProjectileDestroyedEvent.AddListener(End); }
        }

        void LateUpdate()
        {
            if (look == null) return;
            var r = look.Row;
            // the round moves in physics steps: it is drawn between the last two, so it glides
            if (transform.position != cur) { prev = cur; cur = transform.position; Vector3 d = cur - prev; if (d.sqrMagnitude > 1e-4f) dir = d.normalized; else dir = transform.forward; }
            Vector3 p = Vector3.Lerp(prev, cur, Mathf.Clamp01((Time.time - Time.fixedTime) / Mathf.Max(0.001f, Time.fixedDeltaTime)));
            if (Model)
            {
                spin += r.Spin * Time.deltaTime;
                Model.SetPositionAndRotation(p, Util.QuaternionSafeLookRotation(dir) * Quaternion.AngleAxis(spin, Vector3.forward));
            }
            trail?.Push(p);
            if (core != null)
            {
                core.Begin();
                // it leaves the muzzle: never longer than it has flown
                float len = Mathf.Min(r.CoreLength, 0.3f + (Time.time - born) * Mathf.Max(20f, r.Speed));
                int c = look.Core.Anim ? (int)((Time.time - born) * 24f) % look.Core.Frames : cell;
                if (r.CoreLength > 0f) core.Streak(p + dir * (len * 0.25f), dir, len, r.CoreWidth, look.Core.Frame(c), look.Core.AlongV, look.CoreC);
                else core.Billboard(p, r.CoreWidth * (1f + 0.12f * Mathf.Sin(Time.time * 31f)), Time.time * 4f, look.Core.Frame(c), look.CoreC);
                core.End();
            }
            if (glow != null) { glow.Begin(); glow.Billboard(p, r.GlowSize * (0.92f + 0.08f * Mathf.Sin(Time.time * 47f)), 0f, look.Glow.Frame(Mathf.Max(0, look.Glow.Cell)), look.GlowC); glow.End(); }
            if (r.Kind == "wave" && look.Hit != null && Time.time >= nextPuff)
            {
                // the ground bursts along its run
                nextPuff = Time.time + 0.045f;
                if (!wave) { wave = Puffs.Make(look.Hit, look.Hit.Glow(r.Bright)); wave.Hold = true; }
                Vector3 off = Vector3.Cross(Vector3.up, dir) * UnityEngine.Random.Range(-0.8f, 0.8f);
                wave.Add(new Puffs.P { At = p + off, V = Vector3.up * UnityEngine.Random.Range(2f, 5f), Life = r.HitTime, S0 = r.HitSize * 0.35f, S1 = r.HitSize, Rot = UnityEngine.Random.value * 6.28f, Fall = 6f, C = look.HitC });
            }
        }

        void End()
        {
            if (gone) return; gone = true;
            trail?.Release(); trail = null;
            foreach (var v in flight) v.Stop(0.08f);
            flight.Clear();
            if (wave) { wave.Hold = false; wave = null; }
        }
        void OnDestroy() { End(); core?.Destroy(); glow?.Destroy(); }
    }

    /// <summary>A round's end: its burst, sparks and sound, where the host says it struck.</summary>
    public sealed class HitFx : MonoBehaviour
    {
        public string Key;
        static readonly Dictionary<string, float> heard = new Dictionary<string, float>();

        void Start()
        {
            Destroy(gameObject, 0.5f);
            var l = Projectiles.Get(Key);
            if (l == null) return;
            var r = l.Row; l.Hits++;
            Vector3 at = transform.position, n = transform.forward;
            if (l.Hit != null)
            {
                var p = Puffs.Make(l.Hit, l.Hit.Glow(r.Bright));
                p.Add(new Puffs.P { At = at, Life = r.HitTime, S0 = r.HitSize * 0.45f, S1 = r.HitSize, Rot = UnityEngine.Random.value * 6.28f, C = l.HitC });
                if (r.HitSize > 3f) for (int i = 0; i < 4; i++)
                    p.Add(new Puffs.P { At = at + UnityEngine.Random.insideUnitSphere * r.HitSize * 0.22f, V = UnityEngine.Random.onUnitSphere * 2f, Life = r.HitTime * UnityEngine.Random.Range(0.7f, 1.3f), S0 = r.HitSize * 0.2f, S1 = r.HitSize * 0.6f, Rot = UnityEngine.Random.value * 6.28f, C = l.HitC });
            }
            if (l.Glow != null)
            {
                var g = Puffs.Make(l.Glow, l.Glow.Glow(r.Bright));
                g.Add(new Puffs.P { At = at + n * 0.1f, Life = 0.12f, S0 = r.HitSize * 1.4f, S1 = r.HitSize * 0.8f, C = l.GlowC });
                for (int i = 0; i < (int)r.Sparks; i++)
                    g.Add(new Puffs.P { At = at, V = (n + UnityEngine.Random.insideUnitSphere * 1.1f).normalized * UnityEngine.Random.Range(5f, 13f), Life = UnityEngine.Random.Range(0.18f, 0.4f), S0 = 0.09f, S1 = 0.03f, Streak = 6f, Drag = 2f, Fall = 14f, C = l.GlowC });
            }
            // (a spray's ticks land many times a second: one sound for several)
            if (heard.TryGetValue(Key, out float t) && Time.time - t < 0.07f && Time.time >= t) return;
            heard[Key] = Time.time;
            Sounds.Play(r.HitSound, at, null, 1f, true);
        }
    }

    /// <summary>Power or heat gathering at the muzzle while the base monster charges its attack; the state that made it takes it away.</summary>
    public sealed class ChargeFx : MonoBehaviour
    {
        public string Key; Projectiles.Look look; FxMesh glow; float t0; ScaleParticleSystemDuration length;
        void Start()
        {
            look = Projectiles.Get(Key); t0 = Time.time; length = GetComponent<ScaleParticleSystemDuration>();
            if (look != null && look.Glow != null && look.Row.ChargeSize > 0f) glow = new FxMesh(look.Glow.Glow(look.Row.Bright));
        }
        void LateUpdate()
        {
            if (glow == null) return;
            float k = Mathf.Clamp01((Time.time - t0) / Mathf.Max(0.1f, length ? length.newDuration : 1f)), s = look.Row.ChargeSize * (0.15f + 0.85f * k * k) * (0.9f + 0.1f * Mathf.Sin(Time.time * 40f));
            glow.Begin();
            var f = look.Glow.Frame(Mathf.Max(0, look.Glow.Cell));
            glow.Billboard(transform.position, s, 0f, f, look.GlowC);
            // motes drawn in
            for (int i = 0; i < 5; i++)
            {
                float p = Mathf.Repeat(Time.time * 1.6f + i * 0.2f, 1f); var c = look.GlowC; c.a = p;
                Vector3 o = Quaternion.Euler(i * 137f, i * 71f + Mathf.Floor(Time.time * 1.6f + i * 0.2f) * 53f, 0f) * Vector3.forward;
                glow.Billboard(transform.position + o * look.Row.ChargeSize * 0.7f * (1f - p), look.Row.ChargeSize * 0.14f, 0f, f, c);
            }
            glow.End();
        }
        void OnDestroy() { glow?.Destroy(); }
    }

    /// <summary>An attack held on: a jet of flame or filth, or a ray, from the muzzle to where the attack reaches.</summary>
    public sealed class StreamFx : MonoBehaviour
    {
        public string Key; public Transform End;
        Projectiles.Look look; Puffs jet; FxMesh ray, glow; float next, nextSound;
        readonly List<Vector3> pts = new List<Vector3>(); readonly List<float> str = new List<float>();
        void Start()
        {
            look = Projectiles.Get(Key);
            if (look == null) return;
            var r = look.Row;
            if (r.Kind == "jet" && look.Core != null) { jet = Puffs.Make(look.Core, look.Core.Glow(r.Bright)); jet.Hold = true; }
            if (r.Kind == "beam" && look.Core != null) ray = new FxMesh(look.Core.Glow(r.Bright));
            if (look.Glow != null) glow = new FxMesh(look.Glow.Glow(r.Bright));
        }
        void LateUpdate()
        {
            if (look == null) return;
            var r = look.Row;
            Vector3 from = transform.position, d = transform.forward; float reach = r.CoreLength;
            bool aimed = End && End.localPosition.sqrMagnitude > 0.01f;   // a Titan's attack says where it lands; a breath only points
            if (aimed) { Vector3 v = End.position - from; reach = Mathf.Max(0.5f, v.magnitude); d = v / reach; }
            if (Time.time >= nextSound) { float s = Sounds.Play(r.FireSound, null, transform, 1f, true); nextSound = Time.time + Mathf.Clamp(s * 0.85f, 0.25f, 6f); }
            if (jet && Time.time >= next)
            {
                next = Time.time + 0.03f;
                float speed = Mathf.Max(18f, r.Speed), life = Mathf.Clamp(reach / speed, 0.12f, 1.2f);
                Vector3 v = (d + UnityEngine.Random.insideUnitSphere * 0.07f) * speed;
                jet.Add(new Puffs.P { At = from + d * 0.2f, V = v, Life = life, S0 = r.CoreWidth * 0.18f, S1 = r.CoreWidth * UnityEngine.Random.Range(0.8f, 1.2f), Rot = UnityEngine.Random.value * 6.28f, C = look.CoreC, Fall = r.Spin });
            }
            if (ray != null)
            {
                ray.Begin();
                for (int k = 0; k < 2; k++)
                {
                    pts.Clear(); str.Clear();
                    Vector3 side = Vector3.Cross(d, Vector3.up).normalized, up = Vector3.Cross(side, d);
                    int n = 14;
                    for (int i = 0; i <= n; i++)
                    {
                        float x = i / (float)n, w = Mathf.Sin(x * Mathf.PI) * (k == 0 ? 0.05f : 0.35f) * r.CoreWidth;
                        pts.Add(from + d * (reach * x) + (side * Mathf.Sin(x * 9f + Time.time * 23f) + up * Mathf.Cos(x * 7f - Time.time * 19f)) * w); str.Add(1f);
                    }
                    ray.Ribbon(pts, str, r.CoreWidth * (k == 0 ? 1f : 0.45f), r.CoreWidth * (k == 0 ? 1f : 0.45f), 0.12f, -Time.time * (k == 0 ? 3f : 5f), look.Core, k == 0 ? look.CoreC : look.GlowC);
                }
                ray.End();
            }
            if (glow != null)
            {
                glow.Begin(); var f = look.Glow.Frame(Mathf.Max(0, look.Glow.Cell));
                float s = r.GlowSize * (0.85f + 0.15f * Mathf.Sin(Time.time * 53f));
                glow.Billboard(from, s, 0f, f, look.GlowC);
                if (aimed) glow.Billboard(from + d * (reach - 0.15f), s * 1.3f, 0f, f, look.GlowC);
                glow.End();
            }
        }
        void OnDestroy() { if (jet) jet.Hold = false; ray?.Destroy(); glow?.Destroy(); }
    }

    public sealed class Vanish : MonoBehaviour { void Start() { Destroy(gameObject, 0.1f); } }

    // ====================================================================== the base monsters' states
    /// <summary>
    /// While one of our enemies runs its base monster's attack, that monster's own muzzle flash, charge glow, aiming laser, breath and
    /// voice are swapped for the row's: the state reads them from fields the whole game shares, so they are changed only for the
    /// length of the call and put back after it, and the real Lemurians and Golems keep theirs.
    /// </summary>
    [HarmonyPatch]
    static class StockEffectsPatch
    {
        enum As { Charge, Line, Stream, Hit, Blank, Nothing, None, Quiet }
        static readonly Dictionary<string, (string attack, (string field, As with)[] fields)> map = new Dictionary<string, (string, (string, As)[])>
        {
            ["EntityStates.LemurianMonster.ChargeFireball.OnEnter"] = ("main", new[] { ("chargeVfxPrefab", As.Charge), ("attackString", As.Quiet) }),
            ["EntityStates.LemurianMonster.FireFireball.OnEnter"] = ("main", new[] { ("effectPrefab", As.None), ("attackString", As.Quiet) }),
            ["EntityStates.LemurianBruiserMonster.ChargeMegaFireball.OnEnter"] = ("main", new[] { ("chargeEffectPrefab", As.Charge), ("attackString", As.Quiet) }),
            ["EntityStates.LemurianBruiserMonster.FireMegaFireball.OnEnter"] = ("main", new[] { ("attackString", As.Quiet) }),
            ["EntityStates.LemurianBruiserMonster.FireMegaFireball.FixedUpdate"] = ("main", new[] { ("muzzleflashEffectPrefab", As.None) }),
            ["EntityStates.LemurianBruiserMonster.Flamebreath.FixedUpdate"] = ("flame", new[] { ("flamethrowerEffectPrefab", As.Stream), ("impactEffectPrefab", As.Hit), ("startAttackSoundString", As.Quiet) }),
            ["EntityStates.LemurianBruiserMonster.Flamebreath.OnExit"] = ("flame", new[] { ("endAttackSoundString", As.Quiet) }),
            ["EntityStates.GolemMonster.ChargeLaser.OnEnter"] = ("main", new[] { ("effectPrefab", As.Charge), ("laserPrefab", As.Line), ("attackSoundString", As.Quiet) }),
            ["EntityStates.TitanMonster.ChargeMegaLaser.OnEnter"] = ("laser", new[] { ("effectPrefab", As.Charge), ("laserPrefab", As.Line), ("chargeAttackSoundString", As.Quiet) }),
            ["EntityStates.TitanMonster.FireMegaLaser.OnEnter"] = ("laser", new[] { ("effectPrefab", As.None), ("hitEffectPrefab", As.Hit), ("laserPrefab", As.Stream), ("playAttackSoundString", As.Quiet), ("playLoopSoundString", As.Quiet) }),
            ["EntityStates.TitanMonster.FireMegaLaser.OnExit"] = ("laser", new[] { ("stopLoopSoundString", As.Quiet) }),
            ["EntityStates.GreaterWispMonster.ChargeCannons.OnEnter"] = ("main", new[] { ("effectPrefab", As.Charge), ("attackString", As.Quiet) }),
            ["EntityStates.GreaterWispMonster.FireCannons.OnEnter"] = ("main", new[] { ("effectPrefab", As.None) }),
            ["EntityStates.ImpBossMonster.FireVoidspikes.OnEnter"] = ("main", new[] { ("enterSoundString", As.Quiet) }),
            ["EntityStates.ImpBossMonster.FireVoidspikes.FixedUpdate"] = ("main", new[] { ("swipeEffectPrefab", As.Nothing), ("attackSoundString", As.Quiet) }),
            ["EntityStates.VagrantMonster.ChargeTrackingBomb.OnEnter"] = ("bomb", new[] { ("chargingEffectPrefab", As.Charge), ("chargingSoundString", As.Quiet) }),
            ["EntityStates.VagrantMonster.FireTrackingBomb.OnEnter"] = ("bomb", new[] { ("muzzleEffectPrefab", As.Nothing), ("fireBombSoundString", As.Quiet) }),
            ["EntityStates.VagrantMonster.Weapon.JellyBarrage.FixedUpdate"] = ("barrage", new[] { ("muzzleflashPrefab", As.Nothing) }),
            ["EntityStates.VagrantMonster.ChargeMegaNova.OnEnter"] = ("nova", new[] { ("chargingEffectPrefab", As.Charge), ("chargingSoundString", As.Quiet) }),
            ["EntityStates.VagrantMonster.FireMegaNova.OnEnter"] = ("nova", new[] { ("novaEffectPrefab", As.Hit), ("novaImpactEffectPrefab", As.Nothing), ("novaSoundString", As.Quiet) }),
            ["EntityStates.JellyfishMonster.JellyNova.OnEnter"] = ("nova", new[] { ("chargingEffectPrefab", As.Charge), ("chargingSoundString", As.Quiet) }),
            ["EntityStates.JellyfishMonster.JellyNova.FixedUpdate"] = ("nova", new[] { ("novaEffectPrefab", As.Hit), ("novaSoundString", As.Quiet) }),
            ["EntityStates.BeetleGuardMonster.FireSunder.OnEnter"] = ("wave", new[] { ("chargeEffectPrefab", As.Charge), ("initialAttackSoundString", As.Quiet) }),
        };
        sealed class Plan { public string Attack; public (FieldInfo f, As with)[] Fields; }
        static readonly Dictionary<MethodBase, Plan> plans = new Dictionary<MethodBase, Plan>();

        static IEnumerable<MethodBase> TargetMethods()
        {
            var asm = typeof(EntityState).Assembly;
            foreach (var kv in map)
            {
                int dot = kv.Key.LastIndexOf('.');
                var type = asm.GetType(kv.Key.Substring(0, dot));
                var method = type?.GetMethod(kv.Key.Substring(dot + 1), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (method == null) { Plugin.Log.LogWarning("projectiles: Risk of Rain 2 has no " + kv.Key); continue; }
                if (!plans.ContainsKey(method))
                {
                    var fields = new List<(FieldInfo, As)>();
                    foreach (var (name, with) in kv.Value.fields)
                    {
                        var f = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                        if (f != null) fields.Add((f, with)); else Plugin.Log.LogWarning($"projectiles: {type.Name} has no {name}");
                    }
                    plans[method] = new Plan { Attack = kv.Value.attack, Fields = fields.ToArray() };
                }
                yield return method;
            }
        }

        static void Prefix(EntityState __instance, MethodBase __originalMethod, out List<(FieldInfo f, object was)> __state)
        {
            __state = null;
            try
            {
                if (!plans.TryGetValue(__originalMethod, out var plan)) return;
                var l = Projectiles.Of(__instance.outer ? __instance.outer.commonComponents.characterBody : null, plan.Attack);
                if (l == null) return;
                __state = new List<(FieldInfo, object)>(plan.Fields.Length);
                foreach (var (f, with) in plan.Fields)
                {
                    var on = f.IsStatic ? null : (object)__instance;
                    if (f.IsStatic) __state.Add((f, f.GetValue(null)));   // (a field of this one state stays changed: later calls read it too)
                    f.SetValue(on, with == As.Quiet ? (object)"" : with == As.Charge ? l.ChargeFx : with == As.Line ? l.Line : with == As.Hit ? l.HitFx
                        : with == As.Stream ? (l.Stream ? l.Stream : f.IsStatic ? Projectiles.Blank : null) : with == As.Blank ? Projectiles.Blank : with == As.Nothing ? Projectiles.Nothing : null);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("projectile effects: " + e.Message); }
        }

        static void Finalizer(List<(FieldInfo f, object was)> __state)
        {
            if (__state == null) return;
            foreach (var (f, was) in __state) f.SetValue(null, was);
        }
    }

    /// <summary>A Golem's laser hits the instant it fires; our gunners' and casters' shots fly there, and hurt when and where they land.</summary>
    [HarmonyPatch(typeof(EntityStates.GolemMonster.FireLaser), nameof(EntityStates.GolemMonster.FireLaser.OnEnter))]
    static class GolemShotPatch
    {
        static readonly AccessTools.FieldRef<BaseState, float> attackSpeed = AccessTools.FieldRefAccess<BaseState, float>("attackSpeedStat");
        static readonly AccessTools.FieldRef<BaseState, float> damage = AccessTools.FieldRefAccess<BaseState, float>("damageStat");
        static readonly AccessTools.FieldRef<EntityStates.GolemMonster.FireLaser, float> duration = AccessTools.FieldRefAccess<EntityStates.GolemMonster.FireLaser, float>("duration");

        static bool Prefix(EntityStates.GolemMonster.FireLaser __instance)
        {
            var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            var l = Projectiles.Of(body, "main");
            if (l == null || !l.Shot) return true;
            attackSpeed(__instance) = body.attackSpeed; damage(__instance) = body.damage;
            duration(__instance) = EntityStates.GolemMonster.FireLaser.baseDuration / Mathf.Max(0.1f, body.attackSpeed);
            body.SetAimTimer(2f);
            if (!Util.HasEffectiveAuthority(body.gameObject)) return false;
            var muzzle = Projectiles.Muzzle(body);
            Vector3 origin = body.inputBank ? body.inputBank.aimOrigin : body.corePosition, dir = __instance.laserDirection.sqrMagnitude > 1e-4f ? __instance.laserDirection.normalized : body.inputBank.aimDirection;
            Vector3 from = muzzle && !Physics.Linecast(origin, muzzle.position, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) ? muzzle.position : origin;
            // where its aiming line pointed as it fired, seen from the weapon's end
            Vector3 at = Physics.Raycast(new Ray(origin, dir), out var hit, 1000f, LayerIndex.CommonMasks.laser) ? hit.point : origin + dir * 200f;
            Vector3 d = at - from;
            if (d.magnitude < 2f || Vector3.Dot(d.normalized, dir) < 0.5f) d = dir;
            Projectiles.Fire(l, body, muzzle, from, d.normalized, body.damage * EntityStates.GolemMonster.FireLaser.damageCoefficient, EntityStates.GolemMonster.FireLaser.force);
            return false;
        }
    }

    /// <summary>A Titan's beam as a stream of rounds, for those whose weapon fires rounds: each carries the damage of the ticks it stands for.</summary>
    [HarmonyPatch(typeof(EntityStates.TitanMonster.FireMegaLaser), "FireBullet")]
    static class TitanStreamPatch
    {
        static readonly Dictionary<CharacterBody, int> ticks = new Dictionary<CharacterBody, int>();
        internal static bool Due(CharacterBody body, int every)
        {
            if (ticks.Count > 64) foreach (var b in ticks.Keys.Where(b => !b).ToList()) ticks.Remove(b);
            ticks.TryGetValue(body, out int n); ticks[body] = n + 1;
            return n % Mathf.Max(1, every) == 0;
        }

        static bool Prefix(EntityStates.TitanMonster.FireMegaLaser __instance, Ray aimRay)
        {
            var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            var l = Projectiles.Of(body, "laser");
            if (l == null || !l.Shot) return true;
            if (!Util.HasEffectiveAuthority(body.gameObject)) return false;
            int every = Mathf.Max(1, (int)l.Row.Every);
            if (Due(body, every))
                Projectiles.Fire(l, body, Projectiles.Muzzle(body), aimRay.origin, aimRay.direction.normalized,
                    body.damage * EntityStates.TitanMonster.FireMegaLaser.damageCoefficient / Mathf.Max(0.1f, EntityStates.TitanMonster.FireMegaLaser.fireFrequency) * every, EntityStates.TitanMonster.FireMegaLaser.force);
            return false;
        }
    }

    /// <summary>An Elder Lemurian's breath as automatic fire, for those who hold a gun.</summary>
    [HarmonyPatch(typeof(EntityStates.LemurianBruiserMonster.Flamebreath), "FireFlame")]
    static class BreathFirePatch
    {
        static readonly AccessTools.FieldRef<EntityStates.LemurianBruiserMonster.Flamebreath, float> tick = AccessTools.FieldRefAccess<EntityStates.LemurianBruiserMonster.Flamebreath, float>("tickDamageCoefficient");

        static bool Prefix(EntityStates.LemurianBruiserMonster.Flamebreath __instance)
        {
            var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            var l = Projectiles.Of(body, "flame");
            if (l == null || !l.Shot) return true;
            if (!Util.HasEffectiveAuthority(body.gameObject)) return false;
            int every = Mathf.Max(1, (int)l.Row.Every);
            if (!TitanStreamPatch.Due(body, every)) return false;
            var muzzle = Projectiles.Muzzle(body);
            Vector3 from = muzzle ? muzzle.position : body.aimOrigin;
            Projectiles.Fire(l, body, muzzle, from, Projectiles.Aim(body, from), body.damage * tick(__instance) * every, EntityStates.LemurianBruiserMonster.Flamebreath.force);
            return false;
        }
    }
}
