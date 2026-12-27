using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EntityStates;
using RoR2;
using RoR2.CharacterAI;
using RoR2.ContentManagement;
using RoR2.Navigation;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// Dawn of War II hero allies (sheets heroes and heroSkills): Techmarine Martellus, Sergeant Avitus, Captain Diomedes, Librarian
    /// Jonah Orion and Gabriel Angelos, built from the player's own Dawn of War II: each hero's unit skeleton wearing his own wargear
    /// (from his DoW II unit data), with every weapon his loadout choices can put in his hands built in and shown as chosen
    /// (HeroLoadout), each weapon fought in its own DoW II stance (a profile per stance: idle, run, turn steps, deaths, strikes with
    /// their blows measured, shots, psychic casts, set-up and tear-down). Bought at the Vox Relay; they follow their player.
    /// </summary>
    public static class Dow2Heroes
    {
        public sealed class Hero { public HeroesRow Row; public GameObject Template, Body, Master; public float Scale; }
        public static readonly List<Hero> All = new List<Hero>();
        static readonly Dictionary<string, HeroSkillsRow> skillRows = new Dictionary<string, HeroSkillsRow>();   // by SkillDef name
        public static GameObject TurretBolterMaster, TurretLasMaster;
        static readonly HashSet<Type> registered = new HashSet<Type>();
        public static int Built;

        public static HeroSkillsRow RowOf(SkillDef d) => d && skillRows.TryGetValue(d.skillName, out var r) ? r : null;
        public static string Profile(string heroId, string stance) => "hero_" + heroId.ToLowerInvariant() + "_" + stance.ToLowerInvariant();

        // ---------------------------------------------------------------- building
        public static void Build(ContentPack pack, GameObject srcBody)
        {
            if (!Dow2Files.EnsureIndexed()) { Plugin.Log.LogInfo("Dawn of War II heroes not built: Dawn of War II not found"); return; }
            var srcMaster = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Commando/CommandoMonsterMaster.prefab").WaitForCompletion();
            try { BuildTurrets(pack); } catch (Exception e) { Plugin.Log.LogError("Tarantula turrets: " + e); }
            foreach (var row in Sheets.Heroes)
            {
                try { BuildHero(pack, row, srcBody, srcMaster); Built++; }
                catch (Exception e) { Plugin.Log.LogError(row.Name + " could not be built: " + e); }
            }
        }

        static HeroSkillsRow Skill(string id) => Sheets.HeroSkills.FirstOrDefault(s => s.Id == id);

        static void BuildHero(ContentPack pack, HeroesRow row, GameObject srcBody, GameObject srcMaster)
        {
            var t0 = DateTime.Now;
            // every skill he can carry: his four, then the loadout choices
            var bySlot = new Dictionary<string, List<HeroSkillsRow>>();
            foreach (var (slot, id) in new[] { ("primary", row.Primary), ("secondary", row.Secondary), ("utility", row.Utility), ("special", row.Special) })
                bySlot[slot] = new List<HeroSkillsRow> { Skill(id) ?? throw new Exception("no heroSkills row " + id) };
            foreach (var opt in (row.Options ?? "none").Split('|').Where(x => x.Contains(':')))
            {
                var parts = opt.Split(':'); var sk = Skill(parts[1].Trim());
                if (sk != null && bySlot.ContainsKey(parts[0].Trim())) bySlot[parts[0].Trim()].Add(sk);
            }
            var allSkills = bySlot.Values.SelectMany(x => x).ToList();
            var weapons = allSkills.SelectMany(s => Weapons(s)).Distinct().ToList();
            var wargear = (row.Wargear ?? "").Split('|').Where(x => x.Length > 0 && x != "none").Concat(weapons).Distinct().ToArray();
            var team = new Dow2Unit.TeamColours
            {
                Primary = new Color(row.TeamPrimary.x, row.TeamPrimary.y, row.TeamPrimary.z),
                Secondary = new Color(row.TeamSecondary.x, row.TeamSecondary.y, row.TeamSecondary.z),
                Trim = new Color(row.TeamTrim.x, row.TeamTrim.y, row.TeamTrim.z),
            };
            // a profile per stance he fights in
            var stances = allSkills.Select(s => s.Stance).Where(s => !string.IsNullOrEmpty(s) && s != "none").Distinct().ToList();
            if (stances.Count == 0) stances.Add("melee_blade_range_pistol");
            string notes = "";
            foreach (var st in stances) notes += MakeProfile(row, st) + "; ";
            string first = Profile(row.Id, StanceOf(row, bySlot.ToDictionary(kv => kv.Key, kv => kv.Value[0])) ?? stances[0]);
            var template = Dow2Unit.BuildTerminator(Prefabs.Holder, 1024, wargear, null, null, team, first, row.Skeleton);
            template.name = "DOW2Hero" + row.Id;
            var rig = template.GetComponent<Dow2Rig>();
            var rep = Dow2Unit.LastReport;
            // the weapons as groups the loadout shows or hides, each with its muzzle
            var lo = template.AddComponent<HeroLoadout>();
            lo.HeroId = row.Id;
            foreach (var w in weapons)
            {
                string prefix = "mesh_" + System.IO.Path.GetFileNameWithoutExtension(w) + "_";
                var g = new HeroLoadout.Group { Path = w, Meshes = rig.Renderers.Where(r => r && r.gameObject.name.StartsWith(prefix, StringComparison.Ordinal)).Select(r => r.gameObject).ToArray() };
                try { g.Muzzle = Dow2Unit.Marker(rig, Dow2Model.Load(w), "marker_muzzle", "HeroMuzzle_" + System.IO.Path.GetFileNameWithoutExtension(w)); }
                catch (Exception e) { Plugin.Log.LogWarning($"{row.Name}: no muzzle point on {System.IO.Path.GetFileNameWithoutExtension(w)} ({e.Message}); it fires from the hand"); }
                lo.Groups.Add(g);
            }
            var hero = new Hero { Row = row, Template = template, Scale = row.Height / Mathf.Max(0.5f, rig.Height) };

            // --- body: a copy of the Commando (as Titus and the Terminators), the DoW II model riding it
            hero.Body = Prefabs.Clone(srcBody, "DOW2Hero" + row.Id + "Body", true);
            var body = hero.Body.GetComponent<CharacterBody>();
            string key = "DOW2_HERO_" + row.Id;
            body.baseNameToken = Tokens.Add(key + "_NAME", row.Name);
            body.subtitleNameToken = Tokens.Add(key + "_SUBTITLE", row.Subtitle);
            body.bodyColor = new Color(row.TeamPrimary.x, row.TeamPrimary.y, row.TeamPrimary.z);
            body.baseMaxHealth = row.Health; body.levelMaxHealth = row.Health * 0.3f;
            body.baseRegen = row.Regen; body.levelRegen = row.Regen * 0.2f;
            body.baseDamage = row.Damage; body.levelDamage = row.Damage * 0.2f;
            body.baseArmor = row.Armor; body.baseMoveSpeed = row.MoveSpeed; body.baseAcceleration = 50f;
            body.sprintingSpeedMultiplier = 1.25f; body.baseJumpCount = 1;
            body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage;
            body.portraitIcon = Portrait(row) ?? Icons.Portrait(body.bodyColor);
            var motor = hero.Body.GetComponent<CharacterMotor>(); if (motor) motor.mass = row.Id == "ANGELOS" ? 500f : 300f;
            var model = hero.Body.GetComponent<ModelLocator>().modelTransform;
            Dow2Terminator.Attach(model, hero.Scale, true, template, key + "_SKIN", "Blood Ravens");
            Dow2Enemies.OneHurtBox(model, hero.Body.GetComponent<HealthComponent>(), row.Height, 0.6f);
            AddMuzzle(model);
            if (row.Aura == "commander") hero.Body.AddComponent<CommanderAura>();

            // --- skills: a family per slot, his default first, the loadout choices after
            var loc = hero.Body.GetComponent<SkillLocator>();
            loc.passiveSkill.enabled = false;
            var famField = typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (var (gs, slot) in new[] { (loc.primary, "primary"), (loc.secondary, "secondary"), (loc.utility, "utility"), (loc.special, "special") })
            {
                var defs = bySlot[slot].Select(s => MakeSkill(pack, row, s)).ToArray();
                var fam = ScriptableObject.CreateInstance<SkillFamily>();
                (fam as ScriptableObject).name = "DOW2Hero" + row.Id + slot + "Family";
                fam.variants = defs.Select(d => new SkillFamily.Variant { skillDef = d, viewableNode = new ViewablesCatalog.Node(d.skillNameToken, false, null) }).ToArray();
                pack.skillFamilies.Add(new[] { fam });
                famField.SetValue(gs, fam);
            }
            pack.bodyPrefabs.Add(new[] { hero.Body });

            // --- master: the game's AI with drivers for his role, following the player who called him
            hero.Master = Prefabs.Clone(srcMaster, "DOW2Hero" + row.Id + "Master", true);
            hero.Master.GetComponent<CharacterMaster>().bodyPrefab = hero.Body;
            foreach (var d in hero.Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
            Drivers(hero.Master, row.Ai);
            if (!hero.Master.GetComponent<AIOwnership>()) hero.Master.AddComponent<AIOwnership>();
            var ai = hero.Master.GetComponent<BaseAI>();
            if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
            hero.Master.AddComponent<SquadLeash>();
            pack.masterPrefabs.Add(new[] { hero.Master });
            All.Add(hero);

            var me = hero;
            AllyRegistry.Register(new AllyRegistry.Character
            {
                Id = "HERO_" + row.Id, Name = row.Name, Group = "Blood Ravens heroes", Master = () => me.Master, Slots = AllyRegistry.SlotsOf(hero.Body),
                Arrive = (leader, spot, ch) => Arrive(leader, spot, ch, me),
            });
            Plugin.Log.LogInfo($"{row.Name} built from Dawn of War II in {(DateTime.Now - t0).TotalSeconds:0.0}s: {rep}; {row.Height:0.00} m; {weapons.Count} weapons; {notes}");
        }

        static IEnumerable<string> Weapons(HeroSkillsRow s) => (s.Weapon ?? "none").Split('+').Select(x => x.Trim()).Where(x => x.Length > 0 && x != "none");

        /// <summary>The stance he fights in with these skills: the stance-giving slot's skill's, else any of theirs.</summary>
        internal static string StanceOf(HeroesRow row, Dictionary<string, HeroSkillsRow> skills)
        {
            string Of(string slot) => skills.TryGetValue(slot, out var s) && s != null && s.Stance != "none" ? s.Stance : null;
            return Of(row.StanceFrom) ?? Of("primary") ?? Of("secondary") ?? Of("utility") ?? Of("special");
        }

        static Texture2D Portrait(HeroesRow row)
        {
            if (string.IsNullOrEmpty(row.Portrait) || row.Portrait == "none") return null;
            try
            {
                var px = Dow2Unit.UiPixels(row.Portrait, out int w, out int h);
                var flipped = new Color32[px.Length];
                for (int y = 0; y < h; y++) Array.Copy(px, y * w, flipped, (h - 1 - y) * w, w);
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DOW2HeroPortrait" + row.Id };
                tex.SetPixels32(flipped); tex.Apply(false, false);
                return tex;
            }
            catch (Exception e) { Plugin.Log.LogWarning(row.Name + " portrait: " + e.Message); return null; }
        }

        static void AddMuzzle(Transform model)
        {
            var cl = model.GetComponent<ChildLocator>() ?? model.gameObject.AddComponent<ChildLocator>();
            var f = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var pairs = (f?.GetValue(cl) as ChildLocator.NameTransformPair[]) ?? Array.Empty<ChildLocator.NameTransformPair>();
            if (pairs.Any(p => p.name == HeroLoadout.MuzzleName)) return;
            f?.SetValue(cl, pairs.Concat(new[] { new ChildLocator.NameTransformPair { name = HeroLoadout.MuzzleName, transform = model } }).ToArray());
        }

        static SkillDef MakeSkill(ContentPack pack, HeroesRow hero, HeroSkillsRow s)
        {
            var type = typeof(Dow2Heroes).Assembly.GetType("TitusDropsIn.Dow2States." + s.State) ?? throw new Exception("no state " + s.State);
            var d = s.State == "HeroRepair" ? ScriptableObject.CreateInstance<RepairSkillDef>() : ScriptableObject.CreateInstance<SkillDef>();
            d.skillName = "DOW2Hero_" + s.Id;
            (d as ScriptableObject).name = d.skillName;
            d.skillNameToken = Tokens.Add("DOW2_HERO_SKILL_" + s.Id + "_NAME", s.Name);
            d.skillDescriptionToken = Tokens.Add("DOW2_HERO_SKILL_" + s.Id + "_DESC", s.Desc);
            d.keywordTokens = Array.Empty<string>();
            d.icon = s.Icon != "none" ? Dow2Terminator.Logo(s.Id, s.Icon, 0f) : Icons.Skill(new Vector3(hero.TeamPrimary.x, hero.TeamPrimary.y, hero.TeamPrimary.z));
            // a body move (a leap, setting up a heavy weapon) runs beside the weapon (he can fire braced)
            d.activationStateMachineName = s.State == "HeroLeap" || s.State == "HeroBrace" ? "Body" : "Weapon";
            d.activationState = new SerializableEntityStateType(type);
            d.interruptPriority = s.Slot == "primary" ? InterruptPriority.Any : InterruptPriority.Skill;
            d.baseRechargeInterval = s.Cooldown; d.baseMaxStock = 1; d.rechargeStock = 1; d.requiredStock = 1;
            d.stockToConsume = s.Slot == "primary" ? 0 : 1;
            d.isCombatSkill = s.State != "HeroBarrier" && s.State != "HeroRepair" && s.State != "HeroRally";
            d.canceledFromSprinting = false; d.cancelSprintingOnActivation = true; d.beginSkillCooldownOnSkillEnd = s.Slot != "primary";
            d.fullRestockOnAssign = true;
            skillRows[d.skillName] = s;
            pack.skillDefs.Add(new[] { d });
            if (registered.Add(type)) pack.entityStateTypes.Add(new[] { type });
            return d;
        }

        // ---------------------------------------------------------------- animation profiles (one per stance)
        static readonly string[] IdleNames = { "fb_idle_stand_01", "fb_stand_idle_01", "fb_aim_stand_combat_idle_01", "fb_idle_combat_stand_01", "fb_melee_idle_01", "fb_idle_01" };
        static readonly string[] RunNames = { "fb_run", "fb_run_01", "fb_run_f" };
        static readonly string[] StrikeNames = { "fb_melee_attack_01", "fb_melee_attack_02", "fb_melee_attack_03" };
        static readonly string[] DeathNames = { "fb_die_normal_b", "fb_die_normal_f", "fb_die_normal_l", "fb_die_normal_r", "fb_death" };   // (the Librarian's is fb_death)

        /// <summary>One stance's clips into a named profile; returns a note for the log.</summary>
        static string MakeProfile(HeroesRow row, string stance)
        {
            var keys = Dow2Havok.ClipKeys(row.Skeleton);
            var byLower = new Dictionary<string, string>();
            foreach (var k in keys) byLower[k.ToLowerInvariant()] = k;
            var stances = keys.Select(k => k.Split('\\')[0].ToLowerInvariant()).Distinct().OrderBy(x => x == stance ? 0 : 1).ToList();
            string In(string st, string n) => byLower.TryGetValue(st + "\\" + n, out var k) ? k : null;
            string First(string[] names, bool own = false) { foreach (var st in own ? stances.Take(1) : stances) foreach (var n in names) { var k = In(st, n); if (k != null) return k; } return null; }
            string Own(string n) => In(stance, n);
            var p = new Dow2AnimProfile
            {
                Idle = First(IdleNames), Run = First(RunNames), Sprint = Own("fb_sprint_01"),
                IdleVariants = new[] { "fb_idle_stand_02", "fb_idle_stand_03" }.Select(Own).Where(k => k != null).ToArray(),
                PivotLeft = Own("fb_pivot_stand_l") ?? First(new[] { "fb_pivot_stand_l" }), PivotRight = Own("fb_pivot_stand_r") ?? First(new[] { "fb_pivot_stand_r" }),
                // power-armoured marines: SM2's measure of weight (strides a little longer, footfalls felt, the hips sink into them)
                StrideScale = 1.15f, HipSinkMax = 0.16f, FlightGround = 0.6f, Footfall = row.Id == "ANGELOS" ? 1.1f : 0.85f, BreathDeg = 0.6f,
                GunArm = new[] { "bip01 l upperarm", "bip01 r upperarm" },
            };
            p.RelaxedIdles = p.Idle != null ? new[] { p.Idle } : new string[0];
            int n = 0;
            foreach (var nm in StrikeNames)
            {
                var k = Own(nm) ?? (n == 0 ? First(new[] { nm }) : null); if (k == null) continue;
                var c = Dow2Havok.TryLoad(row.Skeleton, k); if (c == null) continue;
                bool heavy = stance.Contains("hammer") || stance.Contains("powerfist") || row.Id == "ANGELOS";
                p.Actions["strike" + n++] = new Dow2Action { Clip = k, Hit = Dow2Enemies.MeasureStrike(c), Fade = 0.14f, Windup = heavy ? 1.55f : 1.35f, HitHold = heavy ? 0.12f : 0.06f, Follow = heavy ? 1.7f : 1.5f, Impact = heavy ? 1.1f : 0.5f, LegsMove = true };
            }
            string fire = Own("fb_fire_stand") ?? Own("fb_fire_stand_01");
            if (fire != null) p.Actions["fire"] = new Dow2Action { Clip = fire, MovingClip = Own("ub_fire_run"), Upper = true, Fade = 0.1f, End = 1.0f };
            void Act(string key, string clip, bool hold = false, bool upper = false, float hitAt = -1f)
            {
                if (clip == null) return;
                var c = Dow2Havok.TryLoad(row.Skeleton, clip);
                p.Actions[key] = new Dow2Action { Clip = clip, Hold = hold, Upper = upper, Fade = 0.15f, Hit = hitAt >= 0f ? hitAt : c != null ? Dow2Enemies.MeasureStrike(c) : -1f, Windup = 1.2f, Follow = 1.4f };
            }
            Act("weaponskill", Own("fb_weaponskill_01"));
            Act("cast", Own("fb_ability_cast"));
            Act("smite", Own("fb_ability_smite"));
            Act("channel_in", Own("fb_ability_sustained_enter"));
            Act("channel", Own("fb_ability_sustained_loop"));
            Act("setup", Own("fb_setup"), hold: true, hitAt: 0f);
            Act("teardown", Own("fb_teardown"), hitAt: 0f);
            Act("aim", Own("fb_aim_stand"), upper: true, hitAt: 0f);
            Act("leap", First(new[] { "fb_melee_leap_fly_01", "fb_melee_leap_fly" }), hold: true, hitAt: 0f);
            var deaths = DeathNames.Select(Own).Where(k => k != null).ToArray();
            if (deaths.Length == 0) deaths = DeathNames.Select(x => First(new[] { x })).Where(k => k != null).ToArray();
            if (deaths.Length > 0) p.Actions["death"] = new Dow2Action { Clip = deaths[0], Random = deaths, Hold = true, Fade = 0.15f };
            Dow2Animator.Named[Profile(row.Id, stance)] = p;
            return $"{stance}: {n} strikes{(fire != null ? ", fire" : "")}{(p.Actions.ContainsKey("cast") ? ", casts" : "")}{(p.Actions.ContainsKey("setup") ? ", set-up" : "")}{(p.Idle == null || p.Run == null ? " (MISSING idle/run)" : "")}";
        }

        // ---------------------------------------------------------------- AI
        static void Drivers(GameObject m, string role)
        {
            AISkillDriver D(string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target, AISkillDriver.MovementType move, AISkillDriver.ButtonPressType press, bool los = true)
            {
                var d = m.AddComponent<AISkillDriver>();
                d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
                d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move;
                d.aimType = target == AISkillDriver.TargetType.CurrentLeader ? AISkillDriver.AimType.MoveDirection : AISkillDriver.AimType.AtCurrentEnemy;
                d.buttonPressType = press; d.selectionRequiresTargetLoS = los && slot != SkillSlot.None; d.activationRequiresTargetLoS = los && slot != SkillSlot.None;
                return d;
            }
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            var Chase = AISkillDriver.MovementType.ChaseMoveTarget; var Strafe = AISkillDriver.MovementType.StrafeMovetarget; var Stop = AISkillDriver.MovementType.Stop;
            var Hold = AISkillDriver.ButtonPressType.Hold; var Tap = AISkillDriver.ButtonPressType.TapContinuous; var None = AISkillDriver.ButtonPressType.Abstain;
            D("ReturnToLeader", SkillSlot.None, 32f, float.PositiveInfinity, L, Chase, None).resetCurrentEnemyOnNextDriverSelection = true;
            switch (role)
            {
                case "support":   // Martellus: repairs first (the skill is ready only when a machine nearby is hurt), then a turret, the axe up close, the pistol
                    D("Repair", SkillSlot.Special, 0f, float.PositiveInfinity, L, Chase, Hold, los: false);
                    D("Turret", SkillSlot.Utility, 0f, 40f, T, Strafe, Tap);
                    D("Axe", SkillSlot.Secondary, 0f, 4f, T, Chase, Tap);
                    D("Pistol", SkillSlot.Primary, 0f, 35f, T, Strafe, Hold).activationRequiresAimConfirmation = true;
                    break;
                case "heavy":     // Avitus: braces and holds a firing line behind his player, grenades a crowd, bashes what reaches him
                    D("Bash", SkillSlot.Secondary, 0f, 3.5f, T, Strafe, Tap);
                    D("Brace", SkillSlot.Utility, 12f, 55f, T, Stop, Tap);
                    D("Krak", SkillSlot.Special, 8f, 30f, T, Stop, Tap);
                    D("HeavyWeapon", SkillSlot.Primary, 0f, 60f, T, Strafe, Hold).activationRequiresAimConfirmation = true;
                    break;
                case "leader":    // Diomedes: rallies the squad at the fight, leaps in, cuts down whatever is close, shoots what isn't
                    D("BattleCry", SkillSlot.Special, 0f, 25f, T, Chase, Tap, los: false);
                    D("JumpAssault", SkillSlot.Utility, 10f, 30f, T, Chase, Tap);
                    D("Blade", SkillSlot.Secondary, 0f, 4.2f, T, Chase, Tap);
                    D("Pistol", SkillSlot.Primary, 4f, 25f, T, Chase, Hold).activationRequiresAimConfirmation = true;
                    break;
                case "caster":    // Orion: shields his player when they are hurt, keeps to middle range, smites, freezes a crowd
                    var barrier = D("Barrier", SkillSlot.Utility, 0f, 30f, L, Chase, Tap, los: false); barrier.maxTargetHealthFraction = 0.7f;
                    D("Stasis", SkillSlot.Special, 6f, 25f, T, Strafe, Tap);
                    D("Staff", SkillSlot.Secondary, 0f, 3.5f, T, Strafe, Tap);
                    var smite = D("Smite", SkillSlot.Primary, 8f, 35f, T, Strafe, Hold); smite.activationRequiresAimConfirmation = true;
                    D("KeepDistance", SkillSlot.None, 0f, 8f, T, AISkillDriver.MovementType.FleeMoveTarget, None);
                    break;
                default:          // Angelos: into the thickest of it
                    D("HammerOfWrath", SkillSlot.Special, 0f, 8f, T, Chase, Tap);
                    D("Charge", SkillSlot.Utility, 9f, 32f, T, Chase, Tap);
                    D("GodSplitter", SkillSlot.Primary, 0f, 5f, T, Chase, Tap);
                    D("Pistol", SkillSlot.Secondary, 5f, 20f, T, Chase, Tap);
                    break;
            }
            D("ChaseEnemy", SkillSlot.None, 0f, role == "brawler" || role == "leader" ? 70f : 40f, T, role == "caster" || role == "heavy" ? Strafe : Chase, None);
            D("FollowLeader", SkillSlot.None, 8f, float.PositiveInfinity, L, Chase, None);
            D("IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, Stop, None);
        }

        // ---------------------------------------------------------------- arrival
        /// <summary>The Vox Relay's call (or a new stage's): a drop pod (Angelos' bigger, landing with a shockwave), or Orion's warp teleport.</summary>
        static bool Arrive(CharacterBody leader, Vector3 spot, AllyRegistry.Character ch, Hero hero)
        {
            if (!NetworkServer.active || !leader || !leader.master || !Plugin.Instance || !hero.Master) return false;
            if (hero.Row.Arrival == "teleport")
            {
                Vector3 p = AllyRegistry.Ground(spot, leader);
                WarFx.Spawn("TELEPORT", p + Vector3.up, 1.2f, default(Vector3), true);
                WarFx.Spawn("PSY_BLAST", p + Vector3.up, 3f, default(Vector3), true);
                Cue.Play("D_VORTEX", p);
                var m = AllyRegistry.Summon(ch, leader, p);
                if (m) Plugin.Instance.StartCoroutine(Jolt(m, 0.9f));
                return m;
            }
            Plugin.Instance.StartCoroutine(PodIn(leader, spot, hero, ch, hero.Row.Arrival == "pod_big"));
            return true;
        }

        static IEnumerator PodIn(CharacterBody leader, Vector3 spot, Hero hero, AllyRegistry.Character ch, bool big)
        {
            GameObject pod = null; Vector3 landed = spot; bool opened = false;
            yield return Pods.Land(spot, big ? 1.3f : 1.0f, at => { pod = Pods.LastPod; landed = at; opened = true; });
            if (!opened || !leader || !leader.master) yield break;
            if (big)
            {
                // the Chapter Master arrives: the ground shakes and the swarm is thrown back from his pod
                Footwork.Shake(landed, 3f, 40f, 0.6f);
                new BlastAttack
                {
                    attacker = leader.gameObject, inflictor = leader.gameObject, teamIndex = leader.teamComponent.teamIndex, position = landed, radius = 12f,
                    baseDamage = leader.damage * 4f, baseForce = 2500f, bonusForce = Vector3.up * 1200f, procCoefficient = 0.5f, falloffModel = BlastAttack.FalloffModel.Linear,
                    damageType = DamageType.Stun1s, attackerFiltering = AttackerFiltering.NeverHitSelf,
                }.Fire();
            }
            yield return new WaitForSeconds(0.15f);
            var m = AllyRegistry.Summon(ch, leader, AllyRegistry.Ground(Pods.Exit(pod, landed, leader.footPosition, 1f), leader));
            if (m) Plugin.Instance.StartCoroutine(Jolt(m, big ? 1.6f : 1.1f));
        }

        static IEnumerator Jolt(CharacterMaster m, float strength)
        {
            yield return null; yield return null;
            var b = m ? m.GetBody() : null;
            if (b) Dow2Anim.Impact(b, strength);
        }

        // ---------------------------------------------------------------- the Techmarine's tools
        /// <summary>The ally most in need of repair within range: a machine (a Dreadnought, a turret, a drone) or a Terminator, below 75%.</summary>
        public static HealthComponent FindPatient(CharacterBody healer, float range)
        {
            if (!healer || !healer.teamComponent) return null;
            HealthComponent best = null; float lowest = 0.75f;
            foreach (var tc in TeamComponent.GetTeamMembers(healer.teamComponent.teamIndex))
            {
                var b = tc ? tc.body : null;
                if (!b || b == healer || !b.healthComponent || !b.healthComponent.alive) continue;
                bool machine = (b.bodyFlags & CharacterBody.BodyFlags.Mechanical) != 0 || Dow2Terminator.Is(b) || Dow2Squad.Kits.Any(k => k.Body && BodyCatalog.FindBodyIndex(k.Body) == b.bodyIndex);
                if (!machine || (b.corePosition - healer.corePosition).sqrMagnitude > range * range) continue;
                float f = b.healthComponent.combinedHealthFraction;
                if (f < lowest) { lowest = f; best = b.healthComponent; }
            }
            return best;
        }

        /// <summary>The Tarantula sentry guns: the game's Engineer turrets (gauss: the heavy bolter; laser: the lascannon) under SM2's Tarantula.</summary>
        static void BuildTurrets(ContentPack pack)
        {
            var stats = new Sm2Model.Stats();
            GameObject Make(string bodyAddr, string masterAddr, string name)
            {
                var srcBody = Addressables.LoadAssetAsync<GameObject>(bodyAddr).WaitForCompletion();
                var srcMaster = Addressables.LoadAssetAsync<GameObject>(masterAddr).WaitForCompletion();
                if (!srcBody || !srcMaster) return null;
                var body = Prefabs.Clone(srcBody, name + "Body", true);
                var cb = body.GetComponent<CharacterBody>();
                cb.baseNameToken = Tokens.Add("DOW2_" + name.ToUpperInvariant() + "_NAME", name == "TarantulaBolter" ? "Tarantula (Heavy Bolter)" : "Tarantula (Lascannon)");
                cb.baseMoveSpeed = 0f;   // a Tarantula does not walk
                var model = body.GetComponent<ModelLocator>()?.modelTransform;
                if (model)
                {
                    try
                    {
                        // (its skins would put the Engineer's turret back on top of ours as it spawns)
                        var skin = model.GetComponent<ModelSkinController>();
                        Tyranids.Animate(model, skin);
                        if (skin) UnityEngine.Object.DestroyImmediate(skin);
                        var holder = new GameObject("Tarantula").transform; holder.SetParent(model, false);
                        var prop = Sm2Model.Build("cc_wpn_tarantula_sentry_gun_01", "*", "_cdt", 1024, stats, out _, false);
                        prop.name = "TarantulaSentryGun";
                        prop.transform.SetParent(holder, false); prop.SetActive(true);
                        var ls = model.lossyScale; holder.localScale = new Vector3(0.82f / ls.x, 0.82f / ls.y, 0.82f / ls.z);
                        Content.HideOriginal(model, holder);
                        // its own turret turns and rises to the aim, and its shots leave from its own two barrels
                        var aim = holder.gameObject.AddComponent<TarantulaAim>();
                        aim.Turret = TitusVisual.FindDeep(prop.transform, "turret"); aim.Guns = TitusVisual.FindDeep(prop.transform, "elevating");
                        Transform left = TitusVisual.FindDeep(prop.transform, "L_muzzle"), right = TitusVisual.FindDeep(prop.transform, "R_muzzle");
                        var cl = model.GetComponent<ChildLocator>();
                        var f = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (cl && f?.GetValue(cl) is ChildLocator.NameTransformPair[] pairs)
                        {
                            for (int i = 0; i < pairs.Length; i++)
                            {
                                // (the turret's "hands" become its two barrels)
                                var to = pairs[i].name == "Muzzle" || pairs[i].name == "HandR" ? right : pairs[i].name == "HandL" ? left : null;
                                if (to) pairs[i].transform = to;
                            }
                            Plugin.Log.LogInfo($"{name}: turret {(bool)aim.Turret}, guns {(bool)aim.Guns}, muzzles {(bool)left}/{(bool)right}, named points {string.Join(", ", pairs.Select(p => p.name))}");
                        }
                        var cm = model.GetComponent<CharacterModel>();
                        if (cm) cm.baseRendererInfos = holder.GetComponentsInChildren<Renderer>(true).Select(r => new CharacterModel.RendererInfo { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On }).ToArray();
                    }
                    catch (Exception e) { Plugin.Log.LogWarning("Tarantula model (the Engineer's turret stays): " + e.Message); }
                }
                // its rounds are an Imperial gun's, not the Engineer's: bolt shells, or a lascannon's beam
                bool las = name.Contains("Las");
                foreach (var gs in body.GetComponents<GenericSkill>())
                {
                    var fam = gs.skillFamily; var was = fam && fam.variants.Length > 0 ? fam.variants[0].skillDef : null;
                    if (!was) continue;
                    var def = UnityEngine.Object.Instantiate(was);
                    (def as ScriptableObject).name = "DOW2" + name + "Fire"; def.skillName = def.skillNameToken = "DOW2_" + name.ToUpperInvariant() + "_FIRE";
                    def.activationState = new EntityStates.SerializableEntityStateType(las ? typeof(Dow2States.TarantulaLascannon) : typeof(Dow2States.TarantulaBolter));
                    if (las) { def.baseRechargeInterval = 0f; }
                    pack.skillDefs.Add(new[] { def }); pack.entityStateTypes.Add(new[] { def.activationState.stateType });
                    var own = ScriptableObject.CreateInstance<SkillFamily>(); (own as ScriptableObject).name = "DOW2" + name + "Family";
                    own.variants = new[] { new SkillFamily.Variant { skillDef = def, viewableNode = new ViewablesCatalog.Node(def.skillNameToken, false, null) } };
                    pack.skillFamilies.Add(new[] { own });
                    typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(gs, own);
                    break;
                }
                var death = body.GetComponent<CharacterDeathBehavior>();
                if (death) { death.deathState = new EntityStates.SerializableEntityStateType(typeof(Dow2States.TarantulaDeath)); if (!las) pack.entityStateTypes.Add(new[] { typeof(Dow2States.TarantulaDeath) }); }
                var master = Prefabs.Clone(srcMaster, name + "Master", true);
                master.GetComponent<CharacterMaster>().bodyPrefab = body;
                pack.bodyPrefabs.Add(new[] { body }); pack.masterPrefabs.Add(new[] { master });
                return master;
            }
            TurretBolterMaster = Make("RoR2/Base/Engi/EngiTurretBody.prefab", "RoR2/Base/Engi/EngiTurretMaster.prefab", "TarantulaBolter");
            TurretLasMaster = Make("RoR2/Base/Engi/EngiWalkerTurretBody.prefab", "RoR2/Base/Engi/EngiWalkerTurretMaster.prefab", "TarantulaLascannon");
        }
    }

    /// <summary>On a Tarantula's model: its turret turns to where it aims and its guns rise to it (the game's own turret is hidden,
    /// and with it the turning it did).</summary>
    public sealed class TarantulaAim : MonoBehaviour
    {
        public Transform Turret, Guns;
        CharacterBody body; Quaternion turretRest, gunsRest; float yaw, pitch;

        void Start()
        {
            var cm = GetComponentInParent<CharacterModel>(); body = cm ? cm.body : null;
            var inv = Quaternion.Inverse(transform.rotation);
            if (Turret) turretRest = inv * Turret.rotation;
            if (Guns) gunsRest = inv * Guns.rotation;
        }

        void LateUpdate()
        {
            if (!body || !body.inputBank || !Turret) return;
            Vector3 d = Quaternion.Inverse(transform.rotation) * body.inputBank.aimDirection;
            if (d.sqrMagnitude < 1e-4f) return;
            yaw = Mathf.MoveTowardsAngle(yaw, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 270f * Time.deltaTime);
            pitch = Mathf.MoveTowards(pitch, Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(d.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, -40f, 25f), 120f * Time.deltaTime);
            var turn = transform.rotation * Quaternion.AngleAxis(yaw, Vector3.up);
            Turret.rotation = turn * turretRest;
            if (Guns) Guns.rotation = turn * Quaternion.AngleAxis(pitch, Vector3.right) * gunsRest;
        }
    }

    /// <summary>Ready only when a machine or Terminator nearby needs repair: the Techmarine's AI repairs first whenever it is ready.</summary>
    public sealed class RepairSkillDef : SkillDef
    {
        public override bool IsReady(GenericSkill skillSlot) => base.IsReady(skillSlot) && skillSlot && Dow2Heroes.FindPatient(skillSlot.characterBody, 30f);
    }

    /// <summary>
    /// On each hero's DoW II rig: hands it to the animator, then shows the weapons his current skills carry (hiding the others),
    /// switches the animation to that weapon's stance, and points his muzzle at that weapon's.
    /// </summary>
    public sealed class HeroLoadout : MonoBehaviour
    {
        public const string MuzzleName = "HeroMuzzle";
        [Serializable] public sealed class Group { public string Path; public GameObject[] Meshes; public Transform Muzzle; }
        public string HeroId;
        public List<Group> Groups = new List<Group>();
        CharacterBody body; Dow2Animator anim; float next; string applied;
        public bool Braced;   // (Avitus) set up: the heavy weapon is braced

        public static HeroLoadout Of(CharacterBody b) { var rig = Dow2Terminator.RigOf(b); return rig ? rig.GetComponent<HeroLoadout>() : null; }

        void Start()
        {
            var cm = GetComponentInParent<CharacterModel>();
            body = cm ? cm.body : null;
            anim = Dow2Animator.Attach(gameObject, body);
            Apply();
        }

        Transform Hand() { var rig = GetComponent<Dow2Rig>(); return rig && rig.Bones.TryGetValue("bip01 l hand", out var h) && h ? h : transform; }

        void Update() { if (Time.time >= next) { next = Time.time + 1f; Apply(); } }

        void Apply()
        {
            var row = Sheets.Heroes.FirstOrDefault(r => r.Id == HeroId);
            var loc = body ? body.skillLocator : null;
            var skills = new Dictionary<string, HeroSkillsRow>();
            if (loc != null)
                foreach (var (gs, slot) in new[] { (loc.primary, "primary"), (loc.secondary, "secondary"), (loc.utility, "utility"), (loc.special, "special") })
                    if (gs && gs.skillDef) skills[slot] = Dow2Heroes.RowOf(gs.skillDef);
            if (row == null) return;
            if (skills.Count == 0)
                foreach (var (slot, id) in new[] { ("primary", row.Primary), ("secondary", row.Secondary), ("utility", row.Utility), ("special", row.Special) })
                    skills[slot] = Sheets.HeroSkills.FirstOrDefault(s => s.Id == id);
            string sig = string.Join(",", skills.Values.Select(s => s?.Id ?? "-"));
            if (sig == applied) return;
            applied = sig;
            var shown = new HashSet<string>(skills.Values.Where(s => s != null).SelectMany(s => (s.Weapon ?? "none").Split('+')).Select(x => x.Trim()));
            foreach (var g in Groups) foreach (var m in g.Meshes) if (m) m.SetActive(shown.Contains(g.Path));
            // the muzzle: the primary's weapon, else any shown ranged weapon's, else his left hand (a smite, a sidearm with no model:
            // with none, they left from his feet)
            Transform muzzle = null;
            foreach (var s in new[] { "primary", "secondary" })
                if (skills.TryGetValue(s, out var sk) && sk != null)
                    foreach (var w in (sk.Weapon ?? "none").Split('+')) { var g = Groups.FirstOrDefault(x => x.Path == w.Trim() && x.Muzzle); if (g != null) { muzzle = g.Muzzle; break; } }
            if (!muzzle) muzzle = Groups.FirstOrDefault(g => g.Muzzle && shown.Contains(g.Path))?.Muzzle;
            var model = body && body.modelLocator ? body.modelLocator.modelTransform : null;
            var cl = model ? model.GetComponent<ChildLocator>() : null;
            if (cl)
            {
                var f = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var pairs = f?.GetValue(cl) as ChildLocator.NameTransformPair[];
                if (pairs != null) for (int i = 0; i < pairs.Length; i++) if (pairs[i].name == MuzzleName) pairs[i].transform = muzzle ? muzzle : Hand();
            }
            string stance = Dow2Heroes.StanceOf(row, skills);
            if (anim && stance != null) anim.SetProfile(Dow2Heroes.Profile(row.Id, stance));
        }
    }

    /// <summary>Gabriel Angelos' presence: every ally within 20 m fights faster and moves faster while he stands.</summary>
    public sealed class CommanderAura : MonoBehaviour
    {
        CharacterBody body; float next;
        void Awake() { body = GetComponent<CharacterBody>(); }
        void FixedUpdate()
        {
            if (!NetworkServer.active || !body || !body.healthComponent || !body.healthComponent.alive || Time.time < next) return;
            next = Time.time + 1f;
            foreach (var tc in TeamComponent.GetTeamMembers(body.teamComponent.teamIndex))
            {
                var b = tc ? tc.body : null;
                if (b && (b.corePosition - body.corePosition).sqrMagnitude < 400f) b.AddTimedBuff(Rally.Presence ? Rally.Presence : RoR2Content.Buffs.Warbanner, 1.5f);
            }
        }
    }
}
