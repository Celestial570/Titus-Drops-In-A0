using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RoR2;
using RoR2.CharacterAI;
using RoR2.ContentManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace TitusDropsIn
{
    /// <summary>
    /// Enemies built from Dawn of War II (enemies sheet rows with source "dow2"), read from the player's own copy: the unit's base
    /// model (its skeleton) wearing the wargear its DoW II unit data names (enemies.dow2Wargear), painted in the row's team colours,
    /// riding a copy of the Risk of Rain 2 monster the row names (which supplies its attacks, AI and hitbox timing), sized to the
    /// row's standing height (enemies.scale, in metres for these rows) so they stand beside the SM2 creatures at true scale.
    /// Its animations come from its own .hkanim: the clips of the row's stance (enemies.dow2Stance) picked by name at load
    /// (idle, run, strikes, shots, deaths, pivots), each strike's blow measured from the clip (the hand's fastest frame) and played
    /// so it lands with its base monster's attack. They join the stage pool exactly as the SM2 creatures do (Tyranids.All).
    /// </summary>
    public static class Dow2Enemies
    {
        public static int Built, Failed;
        public static readonly List<string> Report = new List<string>();

        public static Tyranids.Built Build(ContentPack pack, EnemiesRow row)
        {
            using var lap = Lap.Of("DoW2 enemies");
            if (!Dow2Files.EnsureIndexed()) throw new Exception("Dawn of War II not found (" + (Dow2Files.Error ?? "no install") + "): set its folder in the settings");
            var t0 = DateTime.Now;
            var wargear = (row.Dow2Wargear ?? "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0 && x != "none").ToArray();
            string main = wargear.FirstOrDefault(w => w.Contains("/weapons_ranged/"));
            string profile = "dow2_" + row.Id.ToLowerInvariant();
            var prof = MakeProfile(row, profile, out string clipNote);
            Dow2Animator.Named[profile] = prof;
            var team = new Dow2Unit.TeamColours
            {
                Primary = new Color(row.TeamPrimary.x, row.TeamPrimary.y, row.TeamPrimary.z),
                Secondary = new Color(row.TeamSecondary.x, row.TeamSecondary.y, row.TeamSecondary.z),
                Trim = new Color(row.TeamTrim.x, row.TeamTrim.y, row.TeamTrim.z), Badge = row.TeamBadge,
            };
            var template = Dow2Unit.BuildTerminator(Prefabs.Holder, (int)row.TextureMax, wargear, main, null, team, profile, row.Model);
            template.name = "DOW2" + row.Id;
            var rig = template.GetComponent<Dow2Rig>();
            var rep = Dow2Unit.LastReport;
            // (launchers and walkers' guns name their muzzles their own way, and a walker's gun is not among the infantry's)
            if (!rig.Muzzle) rig.Muzzle = GunMuzzle(rig, wargear.Append(row.Model));   // (the Wraithguard's cannon is part of the unit's own model)

            var srcBody = Addressables.LoadAssetAsync<GameObject>(row.CloneBody).WaitForCompletion();
            var srcMaster = Addressables.LoadAssetAsync<GameObject>(row.CloneMaster).WaitForCompletion();
            var srcCard = Addressables.LoadAssetAsync<CharacterSpawnCard>(row.CloneSpawnCard).WaitForCompletion();
            var b = new Tyranids.Built { Row = row, Stats = new Sm2Model.Stats(), Template = template, Fit = new TyranidFit.Info() };
            b.Body = Prefabs.Clone(srcBody, row.BodyName, true);
            var body = b.Body.GetComponent<CharacterBody>();
            Tyranids.QuickSpawn(b.Body);
            string key = "TITUS_DOW2_" + row.Id;
            body.baseNameToken = Tokens.Add(key + "_NAME", row.Name);
            body.subtitleNameToken = Tokens.Add(key + "_SUBTITLE", row.Subtitle);
            body.baseMaxHealth = row.Health; body.levelMaxHealth = row.LevelHealth;
            body.baseDamage = row.Damage; body.levelDamage = row.LevelDamage;
            body.baseArmor = row.Armor; body.baseMoveSpeed = row.MoveSpeed;
            body.isChampion = row.IsChampion;
            body.bodyColor = new Color(row.Color.x, row.Color.y, row.Color.z);
            body.portraitIcon = Icons.FactionPortrait(row, body.bodyColor);

            var model = b.Body.GetComponent<ModelLocator>().modelTransform;
            var skin = model.GetComponent<ModelSkinController>();
            string animNote = Tyranids.Animate(model, skin);
            if (skin) UnityEngine.Object.DestroyImmediate(skin);
            var pivot = new GameObject("DOW2Pivot").transform;
            pivot.SetParent(model, false);
            var inst = UnityEngine.Object.Instantiate(template, pivot);
            inst.name = "DOW2" + row.Id;
            inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity;
            float height = Mathf.Max(0.3f, row.Scale), s = height / Mathf.Max(0.1f, rig.Height);
            Vector3 ls = model.lossyScale;
            // (-x: Dow2Unit undoes the importers' X mirror on the rig root)
            inst.transform.localScale = new Vector3(-s / ls.x, s / ls.y, s / ls.z);
            inst.SetActive(true);
            var vis = inst.AddComponent<Dow2EnemyVisual>();
            vis.RowId = row.Id;
            Content.HideOriginal(model, pivot);
            TyranidFit.Capsule(b.Body, body, row, b.Fit);
            OneHurtBox(model, b.Body.GetComponent<HealthComponent>(), height, row.CapsuleRadius);
            vis.Muzzle = TyranidFit.ApplyDow2(body, model, pivot, inst.GetComponent<Dow2Rig>(), row, b.Fit);
            HiddenRig.On(model.gameObject, model.GetComponentsInChildren<Animator>(true));
            var cm = model.GetComponent<CharacterModel>();
            if (cm)
            {
                cm.baseRendererInfos = inst.GetComponentsInChildren<Renderer>(true).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).Select(r => new CharacterModel.RendererInfo
                { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On }).ToArray();
                cm.baseLightInfos = Array.Empty<CharacterModel.LightInfo>();
                cm.itemDisplayRuleSet = ScriptableObject.CreateInstance<ItemDisplayRuleSet>();
            }
            var death = b.Body.GetComponent<CharacterDeathBehavior>();
            if (death && row.Corpse) death.deathState = new EntityStates.SerializableEntityStateType(typeof(States.TyranidDeath));

            b.Master = Prefabs.Clone(srcMaster, row.MasterName, true);
            b.Master.GetComponent<CharacterMaster>().bodyPrefab = b.Body;
            var drop = new HashSet<string>((row.DropDrivers ?? "").Split(','));
            foreach (var d in b.Master.GetComponents<AISkillDriver>()) if (drop.Contains(d.customName)) UnityEngine.Object.DestroyImmediate(d);
            if (Mathf.Abs(row.DriverScale - 1f) > 0.01f)
                foreach (var d in b.Master.GetComponents<AISkillDriver>())
                {
                    if (d.maxDistance <= 30f) d.maxDistance *= row.DriverScale;
                    if (d.minDistance > 0f && d.minDistance <= 30f) d.minDistance *= row.DriverScale;
                }
            b.Card = UnityEngine.Object.Instantiate(srcCard);
            b.Card.name = "csc" + row.Id;
            b.Card.prefab = b.Master;
            b.Card.directorCreditCost = (int)row.Cost;
            pack.bodyPrefabs.Add(new[] { b.Body });
            pack.masterPrefabs.Add(new[] { b.Master });
            Built++;
            string line = $"{row.Name} built from Dawn of War II in {(DateTime.Now - t0).TotalSeconds:0.0}s: {rep}; {height:0.0} m tall; {clipNote}; {animNote}; {b.Fit.Children}" + (rep.Missing.Count > 0 ? "; missing: " + string.Join(", ", rep.Missing.Take(3)) : "");
            Report.Add(line);
            Plugin.Log.LogInfo(line);
            return b;
        }

        /// <summary>One capsule hurtbox the unit's size in place of its base monster's (on hidden bones, sized for that monster).</summary>
        internal static void OneHurtBox(Transform model, HealthComponent hc, float height, float radius)
        {
            var group = model.GetComponent<HurtBoxGroup>();
            if (!group) return;
            int layer = LayerIndex.entityPrecise.intVal;
            if (group.hurtBoxes != null)
                foreach (var old in group.hurtBoxes)
                {
                    if (!old) continue;
                    layer = old.gameObject.layer;
                    var col = old.GetComponent<Collider>();
                    UnityEngine.Object.DestroyImmediate(old);
                    if (col) UnityEngine.Object.DestroyImmediate(col);
                }
            Vector3 ls = model.lossyScale;
            var go = new GameObject("Dow2HurtBox") { layer = layer };
            go.transform.SetParent(model, false);
            var cap = go.AddComponent<CapsuleCollider>();
            cap.direction = 1;
            float r = Mathf.Max(0.3f, radius);
            cap.height = Mathf.Max(height, r * 2f) / ls.y; cap.radius = r / ls.x; cap.center = new Vector3(0f, height * 0.5f / ls.y, 0f);
            var hb = go.AddComponent<HurtBox>();
            hb.healthComponent = hc; hb.isBullseye = true; hb.damageModifier = HurtBox.DamageModifier.Normal;
            hb.hurtBoxGroup = group; hb.indexInGroup = 0;
            group.hurtBoxes = new[] { hb }; group.mainHurtBox = hb; group.bullseyeCount = 1;
        }

        // ------------------------------------------------------------------ animation profile from the unit's own clips
        static readonly string[] IdleNames = { "fb_idle_stand_01", "fb_stand_idle_01", "fb_idle_combat_stand_01", "fb_melee_idle_01", "fb_melee_idle", "fb_idle_01", "fb_idle", "fb_combat_idle_01_stand" };
        static readonly string[] RunNames = { "fb_run", "fb_run_01", "fb_run_f", "fb_run_slow", "fb_run_fast", "fb_aim_run", "fb_walk_01" };
        static readonly string[] SprintNames = { "fb_sprint_01", "fb_run_fast", "fb_charge_run" };
        static readonly string[] MeleeNames = { "fb_melee_attack_01", "fb_melee_attack_02", "fb_melee_attack_03", "fb_melee_claw_01", "fb_melee_claw_02", "fb_melee_attack_05" };
        static readonly string[] FireNames = { "fb_fire_stand", "fb_fire_stand_01" };
        static readonly string[] DeathNames = { "fb_die_normal_b", "fb_die_normal_f", "fb_die_normal_l", "fb_die_normal_r", "fb_die_normal", "fb_die", "fb_die_b", "fb_die_f", "fb_death_die",
            "fb_die_01", "fb_die_02", "fb_die_03", "fb_die_normal_01", "fb_die_normal_02", "fb_death", "fb_death_01_enter" };   // (heroes and daemons name theirs differently)

        /// <summary>How a faction moves and strikes (40K personality), applied to every DoW II unit of it.</summary>
        sealed class Feel { public string Name; public float Windup, Hold, HoldBig, Follow, Fade, Footfall, Breath, Impact, ImpactBig; }
        static readonly Feel Orks = new Feel { Name = "ork: brutish, wild", Windup = 1.6f, Hold = 0.07f, HoldBig = 0.12f, Follow = 1.3f, Fade = 0.1f, Footfall = 0.9f, Breath = 1.0f, Impact = 0.6f, ImpactBig = 1.2f };
        static readonly Feel Eldar = new Feel { Name = "eldar: fast, graceful", Windup = 1.1f, Hold = 0.02f, HoldBig = 0.06f, Follow = 1.7f, Fade = 0.16f, Footfall = 0.3f, Breath = 0.35f, Impact = 0.25f, ImpactBig = 0.7f };
        static readonly Feel Marines = new Feel { Name = "traitor marine: menacing", Windup = 1.45f, Hold = 0.06f, HoldBig = 0.1f, Follow = 1.5f, Fade = 0.13f, Footfall = 0.8f, Breath = 0.6f, Impact = 0.5f, ImpactBig = 1.1f };
        static readonly Feel Daemons = new Feel { Name = "daemon: savage", Windup = 1.25f, Hold = 0.05f, HoldBig = 0.12f, Follow = 1.4f, Fade = 0.1f, Footfall = 0.7f, Breath = 0.8f, Impact = 0.45f, ImpactBig = 1.3f };
        static readonly Feel Walkers = new Feel { Name = "walker: massive, mechanical", Windup = 1.6f, Hold = 0.12f, HoldBig = 0.14f, Follow = 1.8f, Fade = 0.18f, Footfall = 1.6f, Breath = 0f, Impact = 1.1f, ImpactBig = 1.4f };
        static Feel FeelOf(EnemiesRow r)
        {
            string id = r.Id ?? "", f = r.Faction ?? "";
            if (r.Model != null && r.Model.Contains("/vehicles/")) return Walkers;
            if (id.Contains("BLOODLETTER") || id.Contains("UNCLEAN") || id.Contains("AVATAR")) return Daemons;
            if (f.Contains("orks")) return Orks;
            if (f.Contains("eldar")) return Eldar;
            return Marines;
        }

        static readonly string[] muzzleNames = { "marker_muzzle", "mrkr_muzzle_01", "marker_muzzle_right", "marker_muzzle_r", "marker_muzzle_l", "marker_muzzle_autocannon_01" };
        /// <summary>The end of the first gun among the wargear that has one, under any of the names the game's guns use.</summary>
        static Transform GunMuzzle(Dow2Rig rig, IEnumerable<string> wargear)
        {
            foreach (var w in wargear)
            {
                Dow2Model m;
                try { m = Dow2Model.Load(w); } catch { continue; }   // (already reported by the build)
                foreach (var n in muzzleNames) { var t = Dow2Unit.Marker(rig, m, n, "Dow2Muzzle"); if (t) return t; }
            }
            return null;
        }

        /// <summary>The row's stance's clips by name (another stance of the unit's where the stance lacks one), measured and timed.</summary>
        static Dow2AnimProfile MakeProfile(EnemiesRow row, string name, out string note)
        {
            var keys = Dow2Havok.ClipKeys(row.Model);
            var byLower = new Dictionary<string, string>();
            foreach (var k in keys) byLower[k.ToLowerInvariant()] = k;
            string stance = (row.Dow2Stance ?? "").Trim().ToLowerInvariant();
            var stances = keys.Select(k => k.Split('\\')[0].ToLowerInvariant()).Distinct().OrderBy(x => x == stance ? 0 : 1).ToList();
            // the unit's own stance first for every name (its weapon's pose), another stance's only where it has none at all
            string In(string st, string n) => byLower.TryGetValue(st + "\\" + n, out var k) ? k : null;
            string Find(string n) { foreach (var st in stances) { var k = In(st, n); if (k != null) return k; } return null; }
            string First(string[] names) { foreach (var st in stances) foreach (var n in names) { var k = In(st, n); if (k != null) return k; } return null; }
            List<string> All(string[] names) { foreach (var st in stances) { var l = names.Select(n => In(st, n)).Where(k => k != null).ToList(); if (l.Count > 0) return l; } return new List<string>(); }

            string idle = First(IdleNames), run = First(RunNames);
            var feel = FeelOf(row);
            bool champ = row.Category == "Champions";
            var p = new Dow2AnimProfile
            {
                Idle = idle, Run = run, Sprint = First(SprintNames),
                IdleVariants = new[] { "fb_idle_stand_02", "fb_idle_stand_03", "fb_stand_idle_02", "fb_idle_02", "fb_idle_03" }.Select(Find).Where(k => k != null).ToArray(),
                PivotLeft = Find("fb_pivot_stand_l"), PivotRight = Find("fb_pivot_stand_r"),
                StrideScale = 1f, HipSinkMax = 0.15f, FlightGround = 0.6f,
                Footfall = feel.Footfall * (champ ? 1.3f : 1f), BreathDeg = feel.Breath, GunArm = new[] { "bip01 r upperarm" },
            };
            // a rig with no spine (the walkers) has no upper body to layer a shot on: its shots play on the whole body
            bool spine = false;
            try { var rc = run != null ? Dow2Havok.TryLoad(row.Model, run) : null; spine = rc?.Skeleton?.Bones?.Any(bn => string.Equals(bn, "bip01 spine", StringComparison.OrdinalIgnoreCase)) ?? false; } catch { }
            p.RelaxedIdles = idle != null ? new[] { idle } : new string[0];
            var melee = All(MeleeNames);
            int mi = 0;
            foreach (var k in melee)
            {
                var c = Dow2Havok.TryLoad(row.Model, k);
                if (c == null) continue;
                float hit = MeasureStrike(c);
                p.Actions["melee" + mi++] = new Dow2Action
                {
                    Clip = k, Hit = hit, Fade = feel.Fade, Windup = feel.Windup, HitHold = champ ? feel.HoldBig : feel.Hold, Follow = feel.Follow,
                    Impact = champ ? feel.ImpactBig : feel.Impact, LegsMove = spine,
                };
            }
            string fire = First(FireNames), fireRun = Find("ub_fire_run");
            if (fire != null) p.Actions["fire"] = new Dow2Action { Clip = fire, MovingClip = spine ? fireRun : null, Upper = spine, Fade = feel.Fade, End = 1.2f };
            var deaths = All(DeathNames);
            if (deaths.Count > 0) p.Actions["death"] = new Dow2Action { Clip = deaths[0], Random = deaths.ToArray(), Hold = true, Fade = 0.15f };
            note = $"stance {(stances.Count > 0 ? stances[0] : "none")}: idle {Short(idle)}, run {Short(run)}, {mi} strikes, fire {Short(fire)}{(spine ? "" : " (whole body)")}, {deaths.Count} deaths, feel {feel.Name}";
            if (idle == null || run == null) note += " (MISSING " + (idle == null ? "idle " : "") + (run == null ? "run" : "") + ")";
            return p;
        }
        static string Short(string k) => k == null ? "none" : k.Substring(k.LastIndexOf('\\') + 1);

        /// <summary>
        /// The moment of a strike's blow: the frame the fastest-moving hand, weapon or walker's claw moves fastest. A kick (a foot far
        /// faster than any hand, as in the Guardian's third strike) lands with the foot.
        /// </summary>
        public static float MeasureStrike(Dow2HavokClip c)
        {
            try
            {
                var sk = c.Skeleton; int nb = sk.Bones.Length; var ends = new List<int>();
                for (int b = 0; b < nb; b++) { var n = sk.Bones[b].ToLowerInvariant(); if (n.Contains("hand") || n.Contains("weapon")) ends.Add(b); }
                if (ends.Count == 0)   // (walkers have neither: their claws, saws and palms strike)
                    for (int b = 0; b < nb; b++) { var n = sk.Bones[b].ToLowerInvariant(); if (n.Contains("claw") || n.Contains("palm") || n.Contains("saw")) ends.Add(b); }
                int hands = ends.Count;
                for (int b = 0; b < nb; b++) { var n = sk.Bones[b].ToLowerInvariant(); if (n.Contains("foot") || n.Contains("toe")) ends.Add(b); }
                if (hands == 0 || c.Frames < 3) return c.Duration * 0.45f;
                var wp = new Vector3[nb]; var wr = new Quaternion[nb]; var last = new Vector3[ends.Count];
                float best = 0f, at = c.Duration * 0.45f, kick = 0f, kickAt = 0f, dt = c.Duration / (c.Frames - 1);
                for (int f = 0; f < c.Frames; f++)
                {
                    for (int b = 0; b < nb; b++)
                    {
                        Vector3 lp = sk.RefTranslation(b); Quaternion lr = sk.RefRotation(b);
                        int tr = c.TrackOf(sk.Bones[b]); if (tr >= 0) { lp = c.Translation(f, tr); lr = c.Rotation(f, tr); }
                        int p = sk.Parents[b];
                        if (p < 0) { wp[b] = lp; wr[b] = lr; } else { wp[b] = wp[p] + wr[p] * lp; wr[b] = wr[p] * lr; }
                    }
                    // the blow, not the follow-through: only the frames up to 80% of the clip (a recovery swing can be as fast)
                    bool inWindow = f * dt <= c.Duration * 0.8f, inKick = f * dt <= c.Duration * 0.6f;   // (later a foot is only stepping back)
                    for (int e = 0; e < ends.Count; e++)
                    {
                        if (f > 0 && (e < hands ? inWindow : inKick))
                        {
                            float v = (wp[ends[e]] - last[e]).magnitude / dt;
                            if (e < hands) { if (v > best) { best = v; at = (f - 0.5f) * dt; } }
                            else if (v > kick) { kick = v; kickAt = (f - 0.5f) * dt; }
                        }
                        last[e] = wp[ends[e]];
                    }
                }
                if (kick > best * 1.5f) at = kickAt;
                return Mathf.Clamp(at, 0.1f, c.Duration - 0.05f);
            }
            catch { return c.Duration * 0.45f; }
        }
    }

    /// <summary>
    /// A Dawn of War II enemy on its base monster: hands the rig to Dow2Animator (locomotion from its movement, deaths), and plays a
    /// DoW II strike or volley as the base monster begins an attack: which one by the attack itself (a bite or slam is a strike, a
    /// fireball or laser a volley), timed by the attack's own length so the blow falls on its swing. Movement states (blinks,
    /// dashes) play nothing; a charge flows into its shot without restarting; a frozen unit holds its pose; a stagger jolts it.
    /// </summary>
    public sealed class Dow2EnemyVisual : MonoBehaviour
    {
        public string RowId;
        /// <summary>Where its shots leave from (its weapon's muzzle, or the hand it casts with).</summary>
        public Transform Muzzle;
        EnemiesRow row; CharacterBody body; EntityStateMachine[] machines; Dow2Animator anim; Dow2AnimProfile prof;
        readonly Dictionary<EntityStateMachine, EntityStates.EntityState> last = new Dictionary<EntityStateMachine, EntityStates.EntityState>();
        float deathLength = 1.5f, busyUntil; string busyKind;
        int meleeCount, nextMelee; bool frozen; EnemyVoice voice;
        public static int Attacks, Strikes, Volleys, Skipped;
        public float DeathLength => deathLength;

        static readonly string[] NotAttacks = { "Main", "Idle", "Spawn", "Death", "Uninitialized", "Sleep", "Fall", "Emote", "Elevator", "Blink", "Teleport", "Dash", "Evade", "Exit", "DefenseUp", "Recharge" };
        static readonly string[] Staggers = { "Hurt", "Stun", "Shock" };
        static readonly string[] StrikeWords = { "Bite", "Slash", "Swipe", "Slam", "Headbutt", "Clap", "Swing", "Melee", "Punch", "Stomp", "Fist", "Smash", "Claw", "Strike", "Chop", "Bash", "Lunge", "Hammer", "Sword", "Combo", "Pound", "Leap", "Backstab", "Stab" };
        static readonly string[] ShotWords = { "Fire", "Shoot", "Laser", "Missile", "Flame", "Breath", "Spit", "Barrage", "Beam", "Bomb", "Orb", "Cannon", "Gun", "Charge", "Throw", "Volley", "Shot", "Rocket", "Spike", "Sunder", "Seeker", "Rain" };

        public static Dow2EnemyVisual Of(CharacterBody b)
        {
            var mt = b && b.modelLocator ? b.modelLocator.modelTransform : null;
            return mt ? mt.GetComponentInChildren<Dow2EnemyVisual>() : null;
        }

        void Start() { if (!body) Join(); }
        void Join()
        {
            var cm = GetComponentInParent<CharacterModel>();
            body = cm ? cm.body : null;
            if (body) machines = body.GetComponents<EntityStateMachine>();
            anim = Dow2Animator.Attach(gameObject, body);
            if (anim) anim.Light = true;   // one of the swarm
            if (body && row != null) voice = EnemyVoice.On(gameObject, row, body, true);
        }

        void Awake()   // (not Start: it is drawn once before that, and stood there arms out for a frame)
        {
            row = Sheets.Enemies.FirstOrDefault(r => r.Id == RowId);
            Join();
            if (Dow2Animator.Named.TryGetValue("dow2_" + (RowId ?? "").ToLowerInvariant(), out prof))
            {
                meleeCount = prof.Actions.Keys.Count(k => k.StartsWith("melee", StringComparison.Ordinal));
                if (prof.Actions.TryGetValue("death", out var d)) { var c = Dow2Havok.TryLoad(row?.Model, d.Clip); if (c != null) deathLength = c.Duration + 0.4f; }
            }
        }

        readonly Dictionary<string, float> seconds = new Dictionary<string, float>();
        /// <summary>An action's length at speed 1 (its window of its own clip, impact hold included).</summary>
        float ClipSeconds(string key)
        {
            if (seconds.TryGetValue(key, out var v)) return v;
            v = 1.5f;
            if (prof != null && prof.Actions.TryGetValue(key, out var a))
            {
                var c = Dow2Havok.TryLoad(row.Model, a.Clip);
                float end = a.End < 0f ? (c != null ? c.Duration : 1.5f) : a.End;
                v = Mathf.Max(0.2f, end - a.Start + a.HitHold * 0.9f);
            }
            return seconds[key] = v;
        }

        static bool Has(string name, string[] words) { foreach (var w in words) if (name.IndexOf(w, StringComparison.Ordinal) >= 0) return true; return false; }

        void Update()
        {
            // dying (or gone) while frozen: the animator resumes so the death plays on the lingering model
            if (frozen && anim && (!body || (body.healthComponent && !body.healthComponent.alive))) { frozen = false; anim.enabled = true; }
            if (!body || machines == null || !anim || row == null) return;
            // frozen: the pose holds until the ice breaks (no clip time passes)
            bool ice = false;
            foreach (var m in machines) if (m && m.state != null && m.state.GetType().Name.Contains("Frozen")) { ice = true; break; }
            if (ice != frozen) { frozen = ice; if (!anim.Dead) anim.enabled = !ice; }
            if (anim.Dead || frozen) return;
            foreach (var m in machines)
            {
                if (!m || m.state == null) continue;
                var t = m.state.GetType();
                // (by the state itself, not its type: the same attack twice in a row is two attacks)
                if (last.TryGetValue(m, out var prev) && ReferenceEquals(prev, m.state)) continue;
                last[m] = m.state;
                string n = t.Name;
                if (Has(n, Staggers)) { anim.Impact(row.Category == "Basic Monsters" ? 0.9f : 0.6f); continue; }   // a stagger jolts it
                if (Has(n, NotAttacks)) continue;
                Attack(m, n);
            }
        }

        /// <summary>The attack state's own length (most of the game's states keep it in a "duration" field), or a guess.</summary>
        static readonly Dictionary<Type, System.Reflection.FieldInfo[]> durationFields = new Dictionary<Type, System.Reflection.FieldInfo[]>();
        /// <summary>Where in its duration a base monster's melee state deals its damage, when not near the middle (state type name).</summary>
        static readonly Dictionary<string, float> HitFraction = new Dictionary<string, float> { ["HeadbuttState"] = 0.31f };

        static float DurationOf(EntityStateMachine m)
        {
            try
            {
                var st = m.state.GetType();
                if (!durationFields.TryGetValue(st, out var fields))
                {
                    // once per state type: its "duration" / "chargeDuration" float fields up the type chain
                    var l = new List<System.Reflection.FieldInfo>();
                    for (var t = st; t != null && t != typeof(object); t = t.BaseType)
                    {
                        // (declared on this type only: HarmonyX's AccessTools.Field logs a warning for every type that lacks the field)
                        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
                        var fi = t.GetField("duration", F) ?? t.GetField("chargeDuration", F);
                        if (fi != null && fi.FieldType == typeof(float)) l.Add(fi);
                    }
                    durationFields[st] = fields = l.ToArray();
                }
                foreach (var fi in fields) { float d = (float)fi.GetValue(m.state); if (d > 0.05f && d < 10f) return d; }
            }
            catch (Exception e) { Plugin.Once("timing an attack", e); }
            return 0.8f;
        }

        /// <summary>The muzzle faces where the unit aims: a held attack goes the way it points, and it rode the hand or gun bone's own turn.</summary>
        void LateUpdate()
        {
            if (!Muzzle || !body || !body.inputBank) return;
            Vector3 f = body.inputBank.aimDirection, ahead = body.characterDirection ? body.characterDirection.forward : body.transform.forward;
            if (Vector3.Angle(ahead, f) > 80f) f = Vector3.RotateTowards(ahead, f, 80f * Mathf.Deg2Rad, 0f);
            if (f.sqrMagnitude > 1e-4f) Muzzle.rotation = Quaternion.LookRotation(f);
        }

        void Attack(EntityStateMachine m, string state)
        {
            Attacks++;
            bool canFire = prof != null && prof.Actions.ContainsKey("fire");
            // what the attack is: its own name first, the distance to its foe only when the name says nothing
            bool strike;
            if (Has(state, StrikeWords)) strike = true;
            else if (Has(state, ShotWords)) strike = false;
            else
            {
                float dist = float.MaxValue;
                var ai = body.master ? body.master.GetComponent<BaseAI>() : null;
                var foe = ai != null && ai.currentEnemy != null ? ai.currentEnemy.characterBody : null;
                if (foe) dist = Vector3.Distance(foe.corePosition, body.corePosition);
                strike = dist <= row.Reach * 1.6f;
            }
            if (strike && meleeCount == 0) strike = false;
            if (!strike && !canFire) { if (meleeCount == 0) return; strike = true; }
            string kind = strike ? "strike" : "volley";
            // a charge flowing into its shot (or a combo's next state while the swing still plays): the running action carries on
            if (kind == busyKind && Time.time < busyUntil - 0.15f) { Skipped++; return; }
            float dur = DurationOf(m), atk = Mathf.Max(0.2f, body.attackSpeed);
            if (strike)
            {
                string key = "melee" + (nextMelee++ % meleeCount);
                // the blow on the attack's swing: about 45% of the way through it (the game's melee states strike near their middle), or
                // where a state is known to strike (the Beetle's headbutt lands at about 31%: measured in game, the DoW II swing peaked
                // 140 ms after its damage at 45%)
                float frac = m.state != null && HitFraction.TryGetValue(m.state.GetType().Name, out var f) ? f : 0.45f;
                float hit = prof.Actions[key].Hit, speed = Mathf.Clamp(hit / Mathf.Max(0.12f, dur * frac), 0.6f, 3f);
                anim.PlayAction(key, speed);
                if (voice) voice.Strike(hit / speed);
                busyUntil = Time.time + Mathf.Max(dur, ClipSeconds(key) / speed * 0.7f);
                Strikes++;
            }
            else
            {
                // the volley fits the attack: a charge's raise ends as it fires, a quick shot is quick
                float len = 1.2f, speed = Mathf.Clamp(len / Mathf.Max(0.3f, dur + 0.3f), 0.6f, 2.5f) * Mathf.Min(1.5f, atk);
                anim.PlayAction("fire", speed);
                if (voice) voice.Chatter();
                busyUntil = Time.time + len / speed;
                Volleys++;
            }
            busyKind = kind;
        }
    }
}
