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
        /// frames), ":n" (one frame), ":anim" (played through) or ":row" (one row of it played through), and "|v" where the picture runs up the texture instead of along it.</summary>
        public sealed class Tex
        {
            public Texture2D T; public int Cols = 1, Rows = 1, Cell; public bool Anim, RowAnim, AlongV;
            readonly Dictionary<float, Material> glow = new Dictionary<float, Material>(); Material plain;

            /// <summary>Light: added to what is behind it. (Unity's sprite shader multiplies colour by alpha and lets alpha hide what is
            /// behind: a huge colour with a tiny alpha hides nothing and only adds.)</summary>
            public Material Glow(float bright)
            {
                if (glow.TryGetValue(bright, out var m) && m) return m;
                const float K = 64f;
                float c = K * Mathf.Max(0.05f, bright);
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) c = Mathf.LinearToGammaSpace(c);   // (a material's colour is taken as gamma)
                m = new Material(Shader) { name = "PF_glow_" + (T ? T.name : "white"), mainTexture = T, color = new Color(c, c, c, 1f / K), renderQueue = 3100 };   // (light over the smoke it lights)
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
            static Shader Shader => SpriteShader ? SpriteShader : throw new InvalidOperationException("Unity's sprite shader was not found");
        }

        static Shader spriteShader;
        /// <summary>
        /// Unity's own sprite shader, taken from a sprite renderer's default material. Not by Shader.Find: the community bugfix pack
        /// every mod profile has (RoR2BepInExPack) answers it from a list of the game's shaders and throws for any other name.
        /// </summary>
        public static Shader SpriteShader
        {
            get
            {
                if (spriteShader) return spriteShader;
                var go = new GameObject("PF_ShaderProbe") { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    var m = go.AddComponent<SpriteRenderer>().sharedMaterial;
                    if (m && m.shader && m.shader.name == "Sprites/Default") spriteShader = m.shader;
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
                if (!spriteShader) spriteShader = Resources.FindObjectsOfTypeAll<Shader>().FirstOrDefault(s => s && s.name == "Sprites/Default");
                if (!spriteShader) try { spriteShader = Shader.Find("Sprites/Default"); } catch { }
                return spriteShader;
            }
        }

        public sealed class Look
        {
            public ProjectilesRow Row;
            public Tex Core, Glow, Trail, Smoke, Flash, Hit;
            public GameObject Shot, Ghost, HitFx, ChargeFx, Line, Stream;
            public float DamageScale = 1f;
            public Color CoreC, GlowC, TrailC, SmokeC, HitC;
            public string Note = "", HitWar;   // HitWar: the burst is one of the effects sheet's ("fx:FRAG_BLAST")
            // test mode and the fork check
            public int Fired, Seen, Hits;
        }

        static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>();
        static readonly Dictionary<string, Tex> textures = new Dictionary<string, Tex>();
        // the base monsters' own attacks, and the row that takes each one's place. Nothing else an enemy sends out is touched: an elite's
        // lightning or orbs, an item's missiles. (Turned into its shots too, an Overloading elite's lightning made a new shot of every hit, without end.)
        static readonly Dictionary<GameObject, string> attackOf = new Dictionary<GameObject, string>();
        /// <summary>An attack of the unit's own, base monster's or ours: it leaves from its weapon.</summary>
        public static bool IsAttack(GameObject prefab) => prefab && (attackOf.ContainsKey(prefab) || ours.Contains(prefab));
        static readonly HashSet<GameObject> ours = new HashSet<GameObject>();
        public static readonly List<string> Missing = new List<string>();
        public static IEnumerable<Look> All => looks.Values;
        public static string Error;
        /// <summary>An effect with nothing in it: for states that must be given one. Blank stays until its state removes it; Nothing goes by itself.</summary>
        public static GameObject Blank, Nothing;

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
            Missile = "RoR2/Base/Common/MissileProjectile.prefab", Grenade = "RoR2/Base/Commando/CommandoGrenadeProjectile.prefab", VagrantCannon = "RoR2/Base/Vagrant/VagrantCannon.prefab", TrackingBomb = "RoR2/Base/Vagrant/VagrantTrackingBomb.prefab", Sunder = "RoR2/Base/BeetleGuard/Sunder.prefab", TitanRock = "RoR2/Base/Titan/TitanRockProjectile.prefab";
        static GameObject Load(string address) => Addressables.LoadAssetAsync<GameObject>(address).WaitForCompletion();

        public static void Build(ContentPack pack)
        {
            var t0 = DateTime.Now;
            foreach (var a in new[] { Fireball, BigFireball, WispCannon, Voidspike, TitanRock }) attackOf[Load(a)] = "main";
            attackOf[Load(VagrantCannon)] = "barrage"; attackOf[Load(TrackingBomb)] = "bomb"; attackOf[Load(Sunder)] = "wave";
            Blank = FxPrefab("PF_Blank"); Nothing = FxPrefab("PF_Nothing"); Nothing.AddComponent<Vanish>();
            pack.effectDefs.Add(new[] { new EffectDef(Blank), new EffectDef(Nothing) });
            int built = 0;
            foreach (var row in Sheets.Projectiles)
            {
                var kind = Tyranids.Of(row.Enemy);
                if (kind == null && row.Enemy != "ALLY") continue;   // its game is not installed, or the unit could not be built
                try { BuildRow(pack, row, kind); built++; }
                catch (Exception e) { looks.Remove(Key(row.Enemy, row.Attack)); Missing.Add(row.Id + ": " + e.Message); Plugin.Log.LogError($"projectile {row.Id} could not be built, {row.Enemy} keeps its base monster's: {e}"); }
            }
            Plugin.Log.LogInfo($"projectiles: {built} of {Sheets.Projectiles.Length} rows built in {(DateTime.Now - t0).TotalSeconds:0.0}s, {textures.Count} textures" + (Missing.Count > 0 ? "; missing: " + string.Join(", ", Missing.Take(8)) : ""));
        }

        // a hair of light with a soft edge: a plain white strip in its place read as a solid bar
        static Tex aimTex;
        static Tex AimTex
        {
            get
            {
                if (aimTex != null) return aimTex;
                var t = new Texture2D(4, 64, TextureFormat.RGBA32, false, true) { name = "aim", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int y = 0; y < 64; y++)
                {
                    float d = Mathf.Abs(y - 31.5f) / 31.5f, v = Mathf.Exp(-d * d * 60f) + 0.18f * Mathf.Exp(-d * d * 7f) * (1f - d);
                    for (int x = 0; x < 4; x++) t.SetPixel(x, y, new Color(v, v, v, 1f));
                }
                t.Apply(false, true);
                return aimTex = new Tex { T = t };
            }
        }
        /// <summary>The aiming line's colour: the first of the shot's colours that is one (most Dawn of War II rounds keep theirs in the texture), at the same strength for every row.</summary>
        static Color AimColor(ProjectilesRow row)
        {
            Vector3 c = row.Enemy.StartsWith("ELD") ? new Vector3(0.25f, 0.65f, 1f) : new Vector3(1f, 0.32f, 0.08f);
            foreach (var v in new[] { row.GlowColor, row.TrailColor, row.HitColor })
                if (Mathf.Max(v.x, v.y, v.z) - Mathf.Min(v.x, v.y, v.z) > 0.25f) { c = v; break; }
            c /= Mathf.Max(0.01f, Mathf.Max(c.x, c.y, c.z));
            var k = new Color(c.x * c.x, c.y * c.y, c.z * c.z, 0.85f);   // (squared: a pastel burns out to white)
            return k;
        }

        static Color Tint(Vector3 v) => new Color(v.x, v.y, v.z, 1f).linear;

        static void BuildRow(ContentPack pack, ProjectilesRow row, Tyranids.Built kind)
        {
            string key = Key(row.Enemy, row.Attack);
            var l = new Look
            {
                Row = row, Core = Texture(row.Core), Glow = Texture(row.Glow), Trail = Texture(row.Trail), Smoke = Texture(row.Smoke), Flash = Texture(row.Flash), Hit = row.Hit.StartsWith("fx:") ? null : Texture(row.Hit), HitWar = row.Hit.StartsWith("fx:") ? row.Hit.Substring(3) : null,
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
            lr.useWorldSpace = true; lr.positionCount = 2; lr.sharedMaterial = AimTex.Glow(1f); lr.shadowCastingMode = ShadowCastingMode.Off; lr.receiveShadows = false;
            lr.startColor = lr.endColor = AimColor(row); lr.startWidth = lr.endWidth = 0f;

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

        internal static GameObject FxPrefab(string name)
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
            // (the allies' rounds, enemy "ALLY": their missile and grenade are the game's own to fly and burst, and look like the Chapter's)
            string baseBody = kind != null ? kind.Row.CloneBody : "";
            string stock = row.Attack == "missile" ? Missile : row.Attack == "krak" ? Grenade : row.Attack == "bomb" ? TrackingBomb : row.Attack == "barrage" ? VagrantCannon : row.Attack == "wave" ? Sunder
                : baseBody.Contains("/GreaterWisp/") ? WispCannon : baseBody.Contains("/ImpBoss/") ? Voidspike : baseBody.Contains("LemurianBruiser") ? BigFireball : Fireball;
            bool own = row.Base == "stock";
            var src = Load(own ? stock : row.Base == "blast" ? BigFireball : Fireball);
            var go = l.Shot = Prefabs.Clone(src, name + "_Shot", true);
            var pc = go.GetComponent<ProjectileController>();
            pc.ghostPrefabAddress = new AssetReferenceT<GameObject>("");
#pragma warning disable CS0618
            pc.ghostPrefab = l.Ghost;
#pragma warning restore CS0618
            foreach (var ev in go.GetComponents<AkEvent>()) UnityEngine.Object.DestroyImmediate(ev);   // (a missile's own launch and burst sounds)
            pc.startSound = ""; flightLoop?.SetValue(pc, null);
            pc.allowPrediction = false;   // fired by the host for everyone: each machine draws the host's round

            var simple = go.GetComponent<ProjectileSimple>();
            var boom = go.GetComponent<ProjectileImpactExplosion>();
            var single = go.GetComponent<ProjectileSingleTargetImpact>();
            var notes = new List<string>();
            if (single)
            {
                single.hitSound = null; single.enemyHitSound = null;    // (the row's own sounds, not a missile's or a fireball's)
#pragma warning disable CS0618
                single.hitSoundString = ""; single.enemyHitSoundString = "";
#pragma warning restore CS0618
            }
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
                    single.impactEffect = boom ? null : l.HitFx; single.destroyOnWorld = true; single.destroyWhenNotAlive = true;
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
                if (kind != null && row.Attack == "main" && !baseBody.Contains("/Golem/"))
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

        internal static Tex Texture(string spec)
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
                if (f.Length > 1) { if (f[1] == "anim") t.Anim = true; else if (f[1] == "row") { t.Anim = t.RowAnim = true; } else t.Cell = int.Parse(f[1]); }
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
            if (!info.projectilePrefab || !attackOf.TryGetValue(info.projectilePrefab, out var attack)) return;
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
        /// <summary>Set by the self-check while it films from its own spot, so the effects turn to that and not to the player's camera.</summary>
        internal static Func<Vector3?> EyeAt;
        public static Vector3 Eye
        {
            get
            {
                if (camFrame != Time.frameCount) { camFrame = Time.frameCount; var c = Camera.main; var e = EyeAt?.Invoke(); if (e != null) cam = e.Value; else if (c) cam = c.transform.position; }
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

        public FxMesh(Material m, bool keep = false)
        {
            go = new GameObject("PF_Fx"); if (keep) UnityEngine.Object.DontDestroyOnLoad(go);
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

        /// <summary>A cloud facing the camera that thins out where it nears the ground (a plane: normal and offset), instead of being cut off in a line.</summary>
        public void Cloud(Vector3 p, float size, float rot, Rect f, Color c, Vector4 floor)
        {
            var n = new Vector3(floor.x, floor.y, floor.z);
            if (Vector3.Dot(n, p) + floor.w > size * 0.95f) { Billboard(p, size, rot, f, c); return; }
            Vector3 z = Projectiles.Eye - p; if (z.sqrMagnitude < 1e-4f) return;
            z.Normalize();
            Vector3 x = Vector3.Cross(Vector3.up, z); if (x.sqrMagnitude < 1e-5f) x = Vector3.right; x.Normalize();
            Vector3 y = Vector3.Cross(z, x);
            if (rot != 0f) { float cs = Mathf.Cos(rot), sn = Mathf.Sin(rot); var x2 = x * cs + y * sn; y = y * cs - x * sn; x = x2; }
            const int N = 5; int first = v.Count; float soft = 1f / Mathf.Max(0.05f, size * 0.22f);
            for (int b = 0; b <= N; b++)
                for (int a = 0; a <= N; a++)
                {
                    float u = a / (float)N, w = b / (float)N;
                    var q = p + x * ((u - 0.5f) * size) + y * ((w - 0.5f) * size);
                    var k = c; k.a *= Mathf.Clamp01((Vector3.Dot(n, q) + floor.w) * soft);
                    Corner(q, Mathf.Lerp(f.xMin, f.xMax, u), Mathf.Lerp(f.yMax, f.yMin, w), k);
                }
            for (int b = 0; b < N; b++)
                for (int a = 0; a < N; a++)
                {
                    int i = first + b * (N + 1) + a, up = i + N + 1;
                    tri.Add(i); tri.Add(up); tri.Add(up + 1); tri.Add(i); tri.Add(up + 1); tri.Add(i + 1);
                }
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

        /// <summary>A streak that stands on its foot; soft: fading in over its lowest third, so the ground does not cut it off in a line.</summary>
        public void Plume(Vector3 head, Vector3 dir, float length, float width, Rect f, Color c, bool soft)
        {
            if (!soft) { Streak(head, dir, length, width, f, true, c); return; }
            Vector3 tail = head - dir * length, mid = tail + dir * (length * 0.35f);
            Vector3 side = Vector3.Cross(dir, Projectiles.Eye - (head + tail) * 0.5f);
            if (side.sqrMagnitude < 1e-6f) return;
            side = side.normalized * (width * 0.5f);
            float vm = Mathf.Lerp(f.yMax, f.yMin, 0.35f); var none = c; none.a = 0f;
            int i = v.Count;
            Corner(tail - side, f.xMin, f.yMax, none); Corner(mid - side, f.xMin, vm, c); Corner(mid + side, f.xMax, vm, c); Corner(tail + side, f.xMax, f.yMax, none);
            Face(i); i = v.Count;
            Corner(mid - side, f.xMin, vm, c); Corner(head - side, f.xMin, f.yMin, c); Corner(head + side, f.xMax, f.yMin, c); Corner(mid + side, f.xMax, vm, c);
            Face(i);
        }

        /// <summary>A square lying across an axis (a ring on the ground).</summary>
        public void Flat(Vector3 p, Vector3 n, float size, float rot, Rect f, Color c)
        {
            Vector3 x = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up).normalized; x = Quaternion.AngleAxis(rot * Mathf.Rad2Deg, n) * x;
            Vector3 y = Vector3.Cross(n, x) * (size * 0.5f); x *= size * 0.5f;
            int i = v.Count;
            Corner(p - x - y, f.xMin, f.yMax, c); Corner(p - x + y, f.xMin, f.yMin, c); Corner(p + x + y, f.xMax, f.yMin, c); Corner(p + x - y, f.xMax, f.yMax, c);
            Face(i);
        }

        /// <summary>A length of a ray or a trail, each end turned to the camera by itself (one end may be right beside it).</summary>
        public void Beam(Vector3 a, Vector3 b, float wa, float wb, float ta, float tb, float ka, float kb, Rect f, Color c)
        {
            Vector3 d = b - a, sa = Vector3.Cross(d, Projectiles.Eye - a), sb = Vector3.Cross(d, Projectiles.Eye - b);
            if (sa.sqrMagnitude < 1e-8f || sb.sqrMagnitude < 1e-8f) return;
            sa = sa.normalized * (wa * 0.5f); sb = sb.normalized * (wb * 0.5f);
            float va = Mathf.LerpUnclamped(f.yMax, f.yMin, ta), vb = Mathf.LerpUnclamped(f.yMax, f.yMin, tb);
            var ca = c; ca.a *= ka; var cb = c; cb.a *= kb;
            int i = v.Count;
            Corner(a - sa, f.xMin, va, ca); Corner(b - sb, f.xMin, vb, cb); Corner(b + sb, f.xMax, vb, cb); Corner(a + sa, f.xMax, va, ca);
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

    /// <summary>
    /// Short-lived flat pieces: a muzzle's flash, a burst, sparks, flame, smoke. All pieces of one texture and strength are drawn together
    /// as one mesh, however many weapons and hits they come from.
    /// </summary>
    sealed class Puffs : MonoBehaviour
    {
        public enum Shape : byte { Puff, Plume, Ring, Shell, Bullet, Ball, Wake, Arc }
        public struct P
        {
            public Vector3 At, V, Axis; public float Born, Life, S0, S1, Rot, Drag, Fall, Streak, Delay, Length, Dist, Speed; public Color C; public int Cell; public Shape Shape; public Transform Follow;
            internal bool Tied;
            /// <summary>The ground under a cloud (normal and offset; zero: none near).</summary>
            public Vector4 Floor;
        }
        const int Most = 1500;
        static readonly Dictionary<Material, Puffs> shared = new Dictionary<Material, Puffs>();
        public static int Live { get { int n = 0; foreach (var p in shared.Values) if (p) n += p.live.Count; return n; } }
        readonly List<P> live = new List<P>(); FxMesh mesh; Projectiles.Tex tex; bool lit, empty = true;

        public static Puffs Make(Projectiles.Tex t, Material m, bool lit = false)
        {
            if (shared.TryGetValue(m, out var p) && p) return p;
            var go = new GameObject("PF_Puffs_" + m.name); DontDestroyOnLoad(go);
            p = go.AddComponent<Puffs>();
            p.tex = t; p.mesh = new FxMesh(m, true); p.lit = lit;
            return shared[m] = p;
        }
        public void Add(P p)
        {
            if (live.Count >= Most) return;
            p.Born = Time.time + p.Delay; p.Tied = p.Follow;
            if (!tex.Anim) p.Cell = tex.Cell < 0 ? UnityEngine.Random.Range(0, tex.Frames) : tex.Cell;
            else if (tex.RowAnim) p.Cell = UnityEngine.Random.Range(0, tex.Rows);
            live.Add(p);
        }
        void LateUpdate()
        {
            if (live.Count == 0) { if (!empty) { mesh.Begin(); mesh.End(); empty = true; } return; }
            empty = false;
            float dt = Time.deltaTime; var place = lit ? WarFx.Ambient : Color.white;
            mesh.Begin();
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var p = live[i]; float t = (Time.time - p.Born) / Mathf.Max(0.01f, p.Life);
                if (t >= 1f || p.Tied && !p.Follow) { live[i] = live[live.Count - 1]; live.RemoveAt(live.Count - 1); continue; }
                if (t < 0f) continue;
                if (p.Drag > 0f) p.V *= Mathf.Exp(-p.Drag * dt);
                p.V.y -= p.Fall * dt; p.At += p.V * dt; live[i] = p;
                Vector3 at = p.At, axis = p.Axis, v3 = p.V;
                if (p.Tied) { var q = p.Follow.rotation; at = p.Follow.position + q * at; axis = q * axis; v3 = q * v3; }
                int cell = tex.RowAnim ? p.Cell * tex.Cols + Mathf.Min(tex.Cols - 1, (int)(t * tex.Cols)) : tex.Anim ? (int)(t * tex.Frames) : p.Cell;
                var f = tex.Frame(cell);
                var c = p.C; c.r *= place.r; c.g *= place.g; c.b *= place.b;
                c.a *= tex.Anim ? Mathf.Clamp01((1f - t) * 4f) : 1f - t * t;
                float ease = 1f - (1f - t) * (1f - t), s = Mathf.Lerp(p.S0, p.S1, ease);
                switch (p.Shape)
                {
                    case Shape.Puff:
                        if (p.Streak > 0f) { float v = v3.magnitude; if (v > 0.01f) mesh.Streak(at, v3 / v, s * p.Streak, s, f, tex.AlongV, c); }
                        else if (p.Floor != Vector4.zero) mesh.Cloud(at, s, p.Rot, f, c, p.Floor);
                        else mesh.Billboard(at, s, p.Rot, f, c);
                        break;
                    case Shape.Plume: { float len = p.Length * s; mesh.Plume(at + axis * len, axis, len, s, f, c, lit); break; }
                    case Shape.Ring: mesh.Flat(at, axis, s, p.Rot, f, c); break;
                    case Shape.Shell: { var d = Quaternion.AngleAxis((Time.time - p.Born) * 900f, axis) * Vector3.Cross(axis, Vector3.up).normalized; c.a = p.C.a * Mathf.Clamp01((1f - t) * 6f); mesh.Streak(at + d * (p.Length * 0.5f), d, p.Length, p.S0, f, true, c); break; }
                    case Shape.Bullet:
                    {
                        float head = (Time.time - p.Born) * p.Speed, tail = Mathf.Max(0f, head - p.Length); head = Mathf.Min(head, p.Dist);
                        c.a = p.C.a; if (head > tail) mesh.Beam(at + axis * tail, at + axis * head, p.S0, p.S0, 0f, 1f, 1f, 1f, f, c);
                        break;
                    }
                    case Shape.Ball: c.a = p.C.a; mesh.Billboard(at + axis * Mathf.Min(p.Dist, (Time.time - p.Born) * p.Speed), p.S0, p.Rot + t * 5f, f, c); break;
                    default:
                    {
                        // smoke hanging along the shot's way, a ray, or lightning that jumps from shape to shape
                        float to = p.Speed > 0f ? Mathf.Min(p.Dist, (Time.time - p.Born) * p.Speed) : p.Dist;
                        if (p.Shape == Shape.Arc) f = tex.Frame((int)(Time.time * 24f + p.Rot * 7f) % tex.Frames);
                        int n = Mathf.Clamp((int)(to / 5f), 1, 20); float tile = p.Length > 0f && tex.Frames == 1 ? to / p.Length : 1f;
                        for (int k = 0; k < n; k++)
                        {
                            float a = k / (float)n, b = (k + 1) / (float)n;
                            mesh.Beam(at + axis * (to * a), at + axis * (to * b), s, s, tile * a, tile * b, 1f, 1f, f, c);
                        }
                        break;
                    }
                }
            }
            mesh.End();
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
                if (!wave) { wave = Puffs.Make(look.Hit, look.Hit.Glow(r.Bright)); }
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
            if (l.HitWar != null) WarFx.Spawn(l.HitWar, at, r.HitSize, l.HitWar == "FRAG_BLAST" ? Vector3.zero : n);
            if (l.Hit != null)
            {
                var p = Puffs.Make(l.Hit, l.Hit.Glow(r.Bright));
                p.Add(new Puffs.P { At = at, Life = r.HitTime, S0 = r.HitSize * 0.45f, S1 = r.HitSize, Rot = UnityEngine.Random.value * 6.28f, C = l.HitC });
                if (r.HitSize > 3f) for (int i = 0; i < 4; i++)
                    p.Add(new Puffs.P { At = at + UnityEngine.Random.insideUnitSphere * r.HitSize * 0.22f, V = UnityEngine.Random.onUnitSphere * 2f, Life = r.HitTime * UnityEngine.Random.Range(0.7f, 1.3f), S0 = r.HitSize * 0.2f, S1 = r.HitSize * 0.6f, Rot = UnityEngine.Random.value * 6.28f, C = l.HitC });
            }
            if (l.Glow != null && l.HitWar == null)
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
            if (r.Kind == "jet" && look.Core != null) { jet = Puffs.Make(look.Core, look.Core.Glow(r.Bright)); }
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
        void OnDestroy() { ray?.Destroy(); glow?.Destroy(); }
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
            ["EntityStates.TitanMonster.FireFist.OnEnter"] = ("laser", new[] { ("chargeEffectPrefab", As.Charge) }),
            ["EntityStates.TitanMonster.ChargeMegaLaser.OnEnter"] = ("laser", new[] { ("effectPrefab", As.Charge), ("laserPrefab", As.Line), ("chargeAttackSoundString", As.Quiet) }),
            ["EntityStates.TitanMonster.FireMegaLaser.OnEnter"] = ("laser", new[] { ("effectPrefab", As.None), ("hitEffectPrefab", As.Hit), ("laserPrefab", As.Stream), ("playAttackSoundString", As.Quiet), ("playLoopSoundString", As.Quiet) }),
            ["EntityStates.TitanMonster.FireMegaLaser.OnExit"] = ("laser", new[] { ("stopLoopSoundString", As.Quiet) }),
            ["EntityStates.GreaterWispMonster.ChargeCannons.OnEnter"] = ("main", new[] { ("effectPrefab", As.Charge), ("attackString", As.Quiet) }),
            ["EntityStates.GreaterWispMonster.FireCannons.OnEnter"] = ("main", new[] { ("effectPrefab", As.None) }),
            ["EntityStates.ImpBossMonster.FireVoidspikes.OnEnter"] = ("main", new[] { ("enterSoundString", As.Quiet), ("hitEffectPrefab", As.Nothing) }),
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

        static bool Prefix(EntityStates.LemurianBruiserMonster.Flamebreath __instance, out float __state)
        {
            __state = EntityStates.LemurianBruiserMonster.Flamebreath.ignitePercentChance;
            var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            var l = Projectiles.Of(body, "flame");
            if (l != null && l.Row.Enemy == "WARRIOR") EntityStates.LemurianBruiserMonster.Flamebreath.ignitePercentChance = 0f;   // venom does not set fire as flames do
            if (l == null || !l.Shot) return true;
            if (!Util.HasEffectiveAuthority(body.gameObject)) return false;
            int every = Mathf.Max(1, (int)l.Row.Every);
            if (!TitanStreamPatch.Due(body, every)) return false;
            var muzzle = Projectiles.Muzzle(body);
            Vector3 from = muzzle ? muzzle.position : body.aimOrigin;
            Projectiles.Fire(l, body, muzzle, from, Projectiles.Aim(body, from), body.damage * tick(__instance) * every, EntityStates.LemurianBruiserMonster.Flamebreath.force);
            return false;
        }

        static void Finalizer(float __state) => EntityStates.LemurianBruiserMonster.Flamebreath.ignitePercentChance = __state;
    }
    /// <summary>
    /// What a base monster shows of its own blows (a Lemurian's bite, an Imp's claws and void steps, a Golem's glowing fists, a Beetle
    /// Guard's spikes) when one of our enemies stands in its place: a warrior's leap raises dust and his slam breaks the ground, a daemon
    /// steps out of a rift, a sorcerer or a Warp Spider out of a teleporter's lightning, and the blood and sparks of a blow are the
    /// enemy's own (src/EnemyVoice.cs).
    /// </summary>
    [HarmonyPatch]
    static class StockBlowsPatch
    {
        static readonly HashSet<string> daemons = new HashSet<string> { "CSM_BLOODLETTER" };
        static readonly HashSet<string> psykers = new HashSet<string> { "TERMINATOR_SORCERER", "LESSER_SORCERER", "LORD_OF_CHANGE", "CSM_SORCERER", "ELD_FARSEER", "ELD_WARLOCK", "ELD_WARP_SPIDER" };

        // s: a champion's slam, m: a warrior's, d: how it arrives, n: an effect with nothing in it, b: a blank that waits to be removed, g: gore, 0: none, q: no sound
        static readonly Dictionary<string, (string field, char with)[]> map = new Dictionary<string, (string, char)[]>
        {
            ["EntityStates.ImpBossMonster.GroundPound.OnEnter"] = new[] { ("initialAttackSoundString", 'q') },
            ["EntityStates.ImpBossMonster.GroundPound.FixedUpdate"] = new[] { ("slamEffectPrefab", 's'), ("swipeEffectPrefab", 'n') },
            ["EntityStates.ImpBossMonster.BlinkState.OnEnter"] = new[] { ("blinkPrefab", 'd'), ("blinkDestinationPrefab", '0'), ("destealthMaterial", '0'), ("beginSoundString", 'q'), ("endSoundString", 'q') },
            ["EntityStates.ImpBossMonster.SpawnState.OnEnter"] = new[] { ("spawnEffectPrefab", 'd'), ("destealthMaterial", '0'), ("spawnSoundString", 'q') },
            ["EntityStates.ImpBossMonster.DeathState.OnEnter"] = new[] { ("initialEffect", 'n') },
            ["EntityStates.ImpBossMonster.DeathState.FixedUpdate"] = new[] { ("deathEffect", 'd') },
            ["EntityStates.ImpMonster.SpawnState.OnEnter"] = new[] { ("spawnEffectPrefab", 'd'), ("spawnSoundString", 'q') },
            ["EntityStates.ImpMonster.BlinkState.OnEnter"] = new[] { ("blinkPrefab", 'd'), ("beginSoundString", 'q') },
            ["EntityStates.ImpMonster.BlinkState.OnExit"] = new[] { ("blinkPrefab", 'd'), ("destealthMaterial", '0'), ("endSoundString", 'q') },
            ["EntityStates.ImpMonster.DoubleSlash.OnEnter"] = new[] { ("hitEffectPrefab", 'n'), ("enterSoundString", 'q') },
            ["EntityStates.ImpMonster.DoubleSlash.HandleSlash"] = new[] { ("swipeEffectPrefab", 'n'), ("slashSoundString", 'q') },
            ["EntityStates.ImpMonster.DeathState.OnEnter"] = new[] { ("initialEffect", 'n') },
            ["EntityStates.ImpMonster.DeathState.FixedUpdate"] = new[] { ("deathEffect", 'n') },
            ["EntityStates.LemurianMonster.Bite.OnEnter"] = new[] { ("hitEffectPrefab", 'n'), ("attackString", 'q') },
            ["EntityStates.LemurianMonster.Bite.FixedUpdate"] = new[] { ("biteEffectPrefab", 'n') },
            ["EntityStates.LemurianBruiserMonster.SpawnState.OnEnter"] = new[] { ("spawnEffectPrefab", 'd'), ("spawnSoundString", 'q') },
            ["EntityStates.BeetleMonster.HeadbuttState.OnEnter"] = new[] { ("hitEffectPrefab", 'n'), ("attackSoundString", 'q') },
            ["EntityStates.BeetleGuardMonster.GroundSlam.OnEnter"] = new[] { ("chargeEffectPrefab", 'b'), ("hitEffectPrefab", 'n'), ("initialAttackSoundString", 'q') },
            ["EntityStates.BeetleGuardMonster.GroundSlam.FixedUpdate"] = new[] { ("slamEffectPrefab", 'm') },
            ["EntityStates.GolemMonster.DeathState.OnEnter"] = new[] { ("initialDeathExplosionPrefab", 'n') },
            ["EntityStates.TitanMonster.SpawnState.OnEnter"] = new[] { ("burrowPrefab", 'd'), ("spawnSoundString", 'q') },
            ["EntityStates.TitanMonster.FireFist.FixedUpdate"] = new[] { ("fireEffectPrefab", 'n') },
            ["EntityStates.TitanMonster.DeathState.OnEnter"] = new[] { ("initialEffect", 'n') },
            ["EntityStates.VagrantMonster.SpawnState.OnEnter"] = new[] { ("spawnEffectPrefab", 'd'), ("spawnSoundString", 'q') },
            ["EntityStates.JellyfishMonster.DeathState.CreateDeathEffects"] = new[] { ("enterEffectPrefab", 'g') },
            ["EntityStates.VagrantMonster.DeathState.OnEnter"] = new[] { ("initialExplosion", 's'), ("deathString", 'q') },
        };
        static readonly Dictionary<MethodBase, (FieldInfo f, char with)[]> plans = new Dictionary<MethodBase, (FieldInfo, char)[]>();

        static IEnumerable<MethodBase> TargetMethods()
        {
            var asm = typeof(EntityState).Assembly;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            foreach (var kv in map)
            {
                int dot = kv.Key.LastIndexOf('.');
                var type = asm.GetType(kv.Key.Substring(0, dot));
                var method = type?.GetMethod(kv.Key.Substring(dot + 1), all | BindingFlags.DeclaredOnly);
                if (method == null) { Plugin.Log.LogWarning("projectiles: Risk of Rain 2 has no " + kv.Key); continue; }
                var fields = new List<(FieldInfo, char)>();
                foreach (var (name, with) in kv.Value)
                {
                    var f = type.GetField(name, all);
                    if (f != null) fields.Add((f, with)); else Plugin.Log.LogWarning($"projectiles: {type.Name} has no {name}");
                }
                plans[method] = fields.ToArray();
                yield return method;
            }
        }

        static readonly Dictionary<GameObject, RoR2.AsyncManagement.EntityStateGameObject> wrapped = new Dictionary<GameObject, RoR2.AsyncManagement.EntityStateGameObject>();
        /// <summary>An effect as the field wants it (some states hold theirs in a loader of the game's).</summary>
        static object For(FieldInfo f, GameObject fx)
        {
            if (f.FieldType != typeof(RoR2.AsyncManagement.EntityStateGameObject)) return fx;
            if (!fx) return null;
            if (!wrapped.TryGetValue(fx, out var w)) { w = new RoR2.AsyncManagement.EntityStateGameObject(); w.SetDirectRef(fx, true); wrapped[fx] = w; }
            return w;
        }

        static void Prefix(EntityState __instance, MethodBase __originalMethod, out List<(FieldInfo f, object was)> __state)
        {
            __state = null;
            try
            {
                var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
                var kind = body ? Tyranids.Of(body.bodyIndex) : null;
                if (kind == null || !plans.TryGetValue(__originalMethod, out var plan)) return;
                string id = kind.Row.Id;
                __state = new List<(FieldInfo, object)>(plan.Length);
                foreach (var (f, with) in plan)
                {
                    object v;
                    if (with == 'q') v = "";
                    else
                    {
                        var fx = with == '0' ? null : with == 'b' ? Projectiles.Blank : with == 'n' ? Projectiles.Nothing
                            : with == 's' ? WarFx.Get("SLAM_CHAMPION") : with == 'm' ? WarFx.Get("SLAM_WARRIOR") : with == 'g' ? WarFx.Get("GORE_HIT")
                            : WarFx.Get(daemons.Contains(id) ? "WARP_RIFT" : psykers.Contains(id) ? "TELEPORT" : "DUST");
                        if (!fx && with != '0') fx = Projectiles.Nothing;
                        v = For(f, fx);
                    }
                    if (f.IsStatic) __state.Add((f, f.GetValue(null)));
                    f.SetValue(f.IsStatic ? null : (object)__instance, v);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("blow effects: " + e.Message); }
        }

        static void Finalizer(List<(FieldInfo f, object was)> __state)
        {
            if (__state == null) return;
            foreach (var (f, was) in __state) f.SetValue(null, was);
        }
    }

    /// <summary>A Golem's clap: the light it gathers in its fists is a Golem's (the game loads it by name inside the state), and where our
    /// great walkers bring a fist down the ground breaks.</summary>
    [HarmonyPatch(typeof(EntityStates.GolemMonster.ClapState))]
    static class ClapPatch
    {
        static readonly HashSet<string> heavy = new HashSet<string> { "ELD_WRAITHLORD", "ELD_WRAITHGUARD", "CSM_DREADNOUGHT", "HELBRUTE" };
        static readonly MethodInfo clear = AccessTools.Method(typeof(EntityStates.GolemMonster.ClapState), "DestroyChargeEffects");
        static readonly AccessTools.FieldRef<EntityStates.GolemMonster.ClapState, bool> done = AccessTools.FieldRefAccess<EntityStates.GolemMonster.ClapState, bool>("hasAttacked");
        static Tyranids.Built Kind(EntityState s) { var b = s.outer ? s.outer.commonComponents.characterBody : null; return b ? Tyranids.Of(b.bodyIndex) : null; }

        [HarmonyPostfix, HarmonyPatch("OnEnter")]
        static void Enter(EntityStates.GolemMonster.ClapState __instance) { if (Kind(__instance) != null) clear?.Invoke(__instance, null); }
        [HarmonyPrefix, HarmonyPatch("FixedUpdate")]
        static void Before(EntityStates.GolemMonster.ClapState __instance, out bool __state) => __state = done(__instance);
        [HarmonyPostfix, HarmonyPatch("FixedUpdate")]
        static void After(EntityStates.GolemMonster.ClapState __instance, bool __state)
        {
            if (__state || !done(__instance)) return;
            var kind = Kind(__instance);
            if (kind == null || !heavy.Contains(kind.Row.Id)) return;
            var body = __instance.outer.commonComponents.characterBody;
            var dir = body.characterDirection ? body.characterDirection.forward : body.transform.forward;
            WarFx.Spawn("SLAM_WARRIOR", body.footPosition + dir * (body.radius + 1.2f));
        }
    }
}
