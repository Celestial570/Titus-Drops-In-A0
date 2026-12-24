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
using RoR2.Projectile;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// The Ultramarines Dreadnought: Space Marine 2's own model and animations (the enemies sheet's DREADNOUGHT row, faction imperium,
    /// so never in a stage's monster pool) on a copy of the Stone Golem, with four skills of its own: the assault cannon, the
    /// flamer, the stomp and the Icarus rockets; and the Venerable Dreadnought, the same machine gilded, heavier and slower, with a kit
    /// of its own. Bought at the Vox Relay (src/Shop.cs), each comes down in an SM2 drop pod and fights beside its player.
    /// </summary>
    public static class Dreadnought
    {
        public static Tyranids.Built Built, Venerable;
        public static string Error;
        public static readonly Sm2Model.Stats Stats = new Sm2Model.Stats();
        public static readonly Dictionary<string, SkillDef> Skills = new Dictionary<string, SkillDef>();

        // test mode: what it did
        public static readonly Dictionary<string, float> DamageBy = new Dictionary<string, float>();
        public static readonly Dictionary<string, int> Used = new Dictionary<string, int>();
        public static int Landed;

        // ---------------------------------------------------------------- building (content load, after the enemies)
        public static void Build(ContentPack pack)
        {
            Built = Tyranids.Of("DREADNOUGHT");
            if (Built == null) { Error = "the DREADNOUGHT row was not built"; return; }
            pack.entityStateTypes.Add(new[] { typeof(States.DreadGun), typeof(States.DreadFlamer), typeof(States.DreadStomp), typeof(States.DreadRockets) });
            var regular = Equip(pack, Built, "Dread", new[]
            {
                ("Gun", "Assault Cannon", typeof(States.DreadGun), 0.5f, InterruptPriority.Any),
                ("Flamer", "Heavy Flamer", typeof(States.DreadFlamer), 6f, InterruptPriority.Skill),
                ("Stomp", "Stomp", typeof(States.DreadStomp), 5f, InterruptPriority.Skill),
                ("Rockets", "Icarus Rockets", typeof(States.DreadRockets), 10f, InterruptPriority.Skill),
            }, Drivers);
            AllyRegistry.Register(new AllyRegistry.Character { Id = "DREADNOUGHT", Name = "Dreadnought", Group = "Dreadnoughts", Master = () => Built?.Master, Slots = AllyRegistry.SlotsOf(Built.Body),
                Arrive = (leader, spot, me) => CallAlly(leader, spot, me) });

            // the Venerable Dreadnought: the same SM2 model and rig, gilded and honoured, heavier and slower, its own kit
            Venerable = Tyranids.Of("VENERABLE_DREADNOUGHT");
            if (Venerable != null)
            {
                try
                {
                    pack.entityStateTypes.Add(new[] { typeof(States.VenCannon), typeof(States.VenStormBolter), typeof(States.VenRockets), typeof(States.VenPound) });
                    Equip(pack, Venerable, "Ven", new[]
                    {
                        ("Cannon", "Venerable Assault Cannon", typeof(States.VenCannon), 0.8f, InterruptPriority.Any),
                        ("Bolter", "Storm Bolter", typeof(States.VenStormBolter), 3f, InterruptPriority.Skill),
                        ("Pound", "Ancient's Wrath", typeof(States.VenPound), 9f, InterruptPriority.Skill),
                        ("Rockets", "Icarus Rockets", typeof(States.VenRockets), 12f, InterruptPriority.Skill),
                    }, VenerableDrivers);
                    var vb = Venerable.Body.GetComponent<CharacterBody>();
                    vb.baseRegen = 3f; vb.levelRegen = 0.6f;
                    VenerableLook.Apply(Venerable.Body, Stats);
                    AllyRegistry.Register(new AllyRegistry.Character { Id = "VENERABLE_DREADNOUGHT", Name = "Venerable Dreadnought", Group = "Dreadnoughts", Master = () => Venerable?.Master, Slots = AllyRegistry.SlotsOf(Venerable.Body),
                        Arrive = (leader, spot, me) => CallAlly(leader, spot, me) });
                    // its loadout choices: the regular Dreadnought's weapons fit its arms and clips too
                    AllyRegistry.AddOption("VENERABLE_DREADNOUGHT", "primary", "Assault Cannon (rapid)", regular[0]);
                    AllyRegistry.AddOption("VENERABLE_DREADNOUGHT", "secondary", "Heavy Flamer", regular[1]);
                    AllyRegistry.AddOption("VENERABLE_DREADNOUGHT", "utility", "Stomp", regular[2]);
                }
                catch (Exception e) { Plugin.Log.LogError("Venerable Dreadnought: " + e); Venerable = null; }
            }

            Plugin.Log.LogInfo($"Dreadnought ready: skills {string.Join(", ", Skills.Keys)}; Venerable {(Venerable != null ? "ready" : "not built")}");
        }

        /// <summary>A Dreadnought body's four skills (in place of the Golem's), its weapons' muzzles, its AI and follow leash.</summary>
        static SkillDef[] Equip(ContentPack pack, Tyranids.Built b, string prefix, (string id, string name, Type state, float cooldown, InterruptPriority prio)[] kit, Action<GameObject> drivers)
        {
            var body = b.Body.GetComponent<CharacterBody>();
            body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage | CharacterBody.BodyFlags.Mechanical;
            body.baseRegen = 2f; body.levelRegen = 0.4f;
            var defs = new SkillDef[kit.Length];
            for (int i = 0; i < kit.Length; i++)
            {
                var (id, name, state, cooldown, prio) = kit[i];
                var d = ScriptableObject.CreateInstance<SkillDef>();
                d.skillName = "Titus" + prefix + id; (d as ScriptableObject).name = d.skillName;
                d.skillNameToken = Tokens.Add("TITUS_" + prefix.ToUpperInvariant() + "_" + id.ToUpperInvariant() + "_NAME", name);
                d.activationState = new SerializableEntityStateType(state); d.activationStateMachineName = "Weapon";
                d.baseRechargeInterval = cooldown; d.baseMaxStock = 1; d.rechargeStock = 1; d.requiredStock = 1; d.stockToConsume = 1;
                d.interruptPriority = prio; d.isCombatSkill = true; d.cancelSprintingOnActivation = true; d.beginSkillCooldownOnSkillEnd = true;
                pack.skillDefs.Add(new[] { d });
                Skills[prefix + id] = d; if (prefix == "Dread") Skills[id] = d;
                defs[i] = d;
            }
            foreach (var gs in b.Body.GetComponents<GenericSkill>()) UnityEngine.Object.DestroyImmediate(gs);
            var famField = typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance);
            var loc = b.Body.GetComponent<SkillLocator>();
            var slots = new GenericSkill[4];
            for (int i = 0; i < 4; i++)
            {
                var fam = ScriptableObject.CreateInstance<SkillFamily>();
                (fam as ScriptableObject).name = "Titus" + prefix + "Family" + i;
                fam.variants = new[] { new SkillFamily.Variant { skillDef = defs[i], viewableNode = new ViewablesCatalog.Node(defs[i].skillName, false) } };
                pack.skillFamilies.Add(new[] { fam });
                var gs = b.Body.AddComponent<GenericSkill>();
                gs.skillName = defs[i].skillName; gs.hideInCharacterSelect = true;
                famField.SetValue(gs, fam);
                slots[i] = gs;
            }
            loc.primary = slots[0]; loc.secondary = slots[1]; loc.utility = slots[2]; loc.special = slots[3];
            if (loc.passiveSkill.enabled) loc.passiveSkill.enabled = false;

            // its weapons as the model's named muzzles: the game draws a bullet's tracer and flash from the muzzle it names (with
            // none, from the body's root at its feet)
            var model = b.Body.GetComponent<ModelLocator>().modelTransform;
            var cl = model ? model.GetComponent<ChildLocator>() ?? model.gameObject.AddComponent<ChildLocator>() : null;
            var pairsField = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (cl && pairsField != null)
            {
                var pairs = new List<ChildLocator.NameTransformPair>((pairsField.GetValue(cl) as ChildLocator.NameTransformPair[]) ?? new ChildLocator.NameTransformPair[0]);
                foreach (var (name, node) in new[] { ("DreadGun", "machinegun_big_tip"), ("DreadFlamer", "machinegun_small_tip"), ("DreadRocket", "rocket_tip") })
                {
                    var t = TitusVisual.FindDeep(model, node);
                    if (t) pairs.Add(new ChildLocator.NameTransformPair { name = name, transform = t });
                    else Plugin.Log.LogWarning("Dreadnought: no " + node + " on its model");
                }
                pairsField.SetValue(cl, pairs.ToArray());
            }

            // the master: the game's AI with its own drivers, following the player who called it
            foreach (var d in b.Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
            drivers(b.Master);
            if (!b.Master.GetComponent<AIOwnership>()) b.Master.AddComponent<AIOwnership>();
            var ai = b.Master.GetComponent<BaseAI>();
            if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
            b.Master.AddComponent<SquadLeash>();
            return defs;
        }

        static AISkillDriver Driver(GameObject m, string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target, AISkillDriver.MovementType move,
            AISkillDriver.ButtonPressType press, bool los = false, bool sprint = false)
        {
            var d = m.AddComponent<AISkillDriver>();
            d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
            d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move;
            d.aimType = target == AISkillDriver.TargetType.CurrentEnemy ? AISkillDriver.AimType.AtCurrentEnemy : AISkillDriver.AimType.MoveDirection;
            d.buttonPressType = press; d.selectionRequiresTargetLoS = los; d.activationRequiresTargetLoS = los; d.shouldSprint = sprint;
            return d;
        }

        /// <summary>First match wins: back to the leader when far off, the stomp up close, the flamer at short range, the rockets at
        /// range, the cannon whenever it has a target in sight, else follow.</summary>
        static void Drivers(GameObject m)
        {
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            Driver(m, "ReturnToLeader", SkillSlot.None, 35f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true)
                .resetCurrentEnemyOnNextDriverSelection = true;
            Driver(m, "Stomp", SkillSlot.Utility, 0f, 7f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold);
            Driver(m, "Flamer", SkillSlot.Secondary, 0f, 15f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "Rockets", SkillSlot.Special, 12f, 70f, T, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "Gun", SkillSlot.Primary, 0f, 60f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "ChaseEnemy", SkillSlot.None, 0f, 45f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            Driver(m, "FollowLeader", SkillSlot.None, 10f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            Driver(m, "IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Abstain);
        }

        /// <summary>The Ancient fights deliberately: it never hurries (no sprint), plants itself to fire the rockets and the cannon,
        /// brings the ground-pound down on whatever reaches it, the storm bolter on what comes close.</summary>
        static void VenerableDrivers(GameObject m)
        {
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            Driver(m, "ReturnToLeader", SkillSlot.None, 40f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain)
                .resetCurrentEnemyOnNextDriverSelection = true;
            Driver(m, "AncientsWrath", SkillSlot.Utility, 0f, 8f, T, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Hold);
            Driver(m, "StormBolter", SkillSlot.Secondary, 0f, 28f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "Rockets", SkillSlot.Special, 14f, 75f, T, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "Cannon", SkillSlot.Primary, 0f, 65f, T, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Hold, los: true);
            Driver(m, "ChaseEnemy", SkillSlot.None, 0f, 45f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain);
            Driver(m, "FollowLeader", SkillSlot.None, 12f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain);
            Driver(m, "IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Abstain);
        }

        // ---------------------------------------------------------------- the run
        public static void Init()
        {
            GlobalEventManager.onServerDamageDealt += r =>
            {
                if (r == null || !IsDread(r.attackerBody)) return;
                var w = EntityStateMachine.FindByCustomName(r.attackerBody.gameObject, "Weapon");
                // a missile lands a second or two after the salvo: it is the rockets' whatever the guns are doing by then
                var inflictor = r.damageInfo != null ? r.damageInfo.inflictor : null;
                string k = inflictor && inflictor.GetComponent<RoR2.Projectile.MissileController>() ? "Rockets"
                    : w && w.state != null ? w.state.GetType().Name.Replace("Dread", "") : "?";
                DamageBy.TryGetValue(k, out float d); DamageBy[k] = d + r.damageDealt;
            };
        }

        static bool IsBody(Tyranids.Built b, CharacterBody body) => b != null && b.Body && body.bodyIndex != BodyIndex.None && BodyCatalog.FindBodyIndex(b.Body) == body.bodyIndex;
        /// <summary>Either Dreadnought (the regular or the Venerable).</summary>
        public static bool IsDread(CharacterBody b) => b && (IsBody(Built, b) || IsBody(Venerable, b));
        public static bool IsVenerable(CharacterBody b) => b && IsBody(Venerable, b);

        /// <summary>The living Dreadnought (either kind) a player called, if any.</summary>
        public static CharacterBody Of(CharacterMaster leader) => leader ? CharacterMaster.readOnlyInstancesList
            .Where(m => m && m.minionOwnership && m.minionOwnership.ownerMaster == leader && ((Built != null && m.bodyPrefab == Built.Body) || (Venerable != null && m.bodyPrefab == Venerable.Body)))
            .Select(m => m.GetBody()).FirstOrDefault(b => b && b.healthComponent && b.healthComponent.alive) : null;

        /// <summary>The Vox Relay's call: a drop pod brings this Dreadnought (regular or Venerable) down at a spot.</summary>
        public static bool CallAlly(CharacterBody leader, Vector3 p, AllyRegistry.Character who)
        {
            if (!NetworkServer.active || !leader || !leader.master || who == null || !who.Master?.Invoke() || !Plugin.Instance) return false;
            Plugin.Instance.StartCoroutine(Drop(leader, p, who));
            return true;
        }

        static IEnumerator Drop(CharacterBody leader, Vector3 p, AllyRegistry.Character who)
        {
            bool ancient = Venerable != null && who.Master() == Venerable.Master;
            GameObject pod = null; Vector3 landed = p; bool opened = false;
            yield return Pods.Land(p, ancient ? 1.3f : 1.15f, at => { pod = Pods.LastPod; landed = at; opened = true; });
            if (!opened) yield break;
            Landed++;
            yield return new WaitForSeconds(0.15f);   // (the ramp down)
            if (!leader || !leader.master) yield break;
            // off the ramp: its hull is nearly the pod's own size, inside it stood through the walls
            var m = AllyRegistry.Summon(who, leader, AllyRegistry.Ground(Pods.Exit(pod, landed, leader.footPosition, 1.6f), leader));
            if (m) Cue.Play("DREAD_SERVOS", m.GetBody() ? m.GetBody().corePosition : landed);
        }
    }
}

namespace TitusDropsIn.States
{
    /// <summary>The Dreadnought's attacks: shared aim, muzzles (its SM2 model's own gun tips) and effects.</summary>
    public abstract class DreadBase : BaseSkillState
    {
        static bool loaded; protected static GameObject Tracer, Spark, Flame, Slam, Muzzle, Fire;
        public static GameObject TracerFx => Tracer;
        protected float duration;
        protected abstract string MuzzleNode { get; }

        public override void OnEnter()
        {
            base.OnEnter();
            if (!loaded)
            {
                loaded = true;
                // the game's catalog path first, then the older short one
                GameObject L(params string[] keys)
                {
                    foreach (var a in keys) { try { var g = Addressables.LoadAssetAsync<GameObject>(a).WaitForCompletion(); if (g) return g; } catch { } }
                    return null;
                }
                Tracer = L("RoR2/Base/Characters/Commando/TracerCommandoDefault.prefab", "RoR2/Base/Commando/TracerCommandoDefault.prefab");
                Spark = L("RoR2/Base/Characters/Commando/HitsparkCommando.prefab", "RoR2/Base/Commando/HitsparkCommando.prefab");
                Flame = L("RoR2/Base/Characters/Mage/Skills/MageFlamethrowerEffect.prefab", "RoR2/Base/Mage/MageFlamethrowerEffect.prefab");
                Slam = L("RoR2/Base/Characters/BeetleGroup/BeetleGuard/Skills/BeetleGuardGroundSlam.prefab", "RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab");
                Muzzle = L("RoR2/Base/Characters/Engi/EngiTurret/Skills/MuzzleflashEngiTurret.prefab", "RoR2/Base/Engi/MuzzleflashEngiTurret.prefab");
                Fire = L("RoR2/Base/Characters/Mage/Skills/MuzzleflashMageFire.prefab", "RoR2/Base/Mage/MuzzleflashMageFire.prefab");
                Plugin.Log.LogInfo($"Dreadnought effects: tracer {(bool)Tracer}, hit spark {(bool)Spark}, flamer {(bool)Flame}, stomp {(bool)Slam}, muzzle flash {(bool)Muzzle}, rocket flash {(bool)Fire}");
            }
            Dreadnought.Used.TryGetValue(GetType().Name, out int n); Dreadnought.Used[GetType().Name] = n + 1;
            if (characterBody) characterBody.SetAimTimer(duration + 1f);
        }

        protected Transform Tip()
        {
            var tv = TyranidVisual.Of(characterBody);
            var t = tv ? tv.Node(MuzzleNode) : null;
            return t ? t : characterBody.aimOriginTransform;
        }

        protected Vector3 Aim(Vector3 from)
        {
            var ray = GetAimRay();
            // at what the crosshair (or the AI) is on, from the gun
            Vector3 at = Physics.Raycast(ray, out var hit, 200f, LayerIndex.world.mask | LayerIndex.entityPrecise.mask) ? hit.point : ray.origin + ray.direction * 120f;
            return (at - from).normalized;
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (isAuthority && fixedAge >= duration) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>The assault cannon: a long burst of heavy rounds from the big gun.</summary>
    public class DreadGun : DreadBase
    {
        protected override string MuzzleNode => "machinegun_big_tip";
        float next; int shots;
        protected virtual float Interval => 0.09f;
        protected virtual float Damage => 0.5f;
        protected virtual float KickStrength => 0.45f;
        protected virtual float Length => 1.8f;
        public override void OnEnter() { duration = Length; base.OnEnter(); }
        public override void FixedUpdate()
        {
            // every round flashes and hammers back through the hull on every machine; the rounds themselves are the authority's
            if (fixedAge >= next && fixedAge < duration)
            {
                next += Interval; shots++;
                Footwork.Of(characterBody)?.Kick(KickStrength);
                if (shots % 2 == 1 && Muzzle) EffectManager.SimpleMuzzleFlash(Muzzle, gameObject, "DreadGun", false);
                if (!isAuthority) { base.FixedUpdate(); return; }
                var tip = Tip(); Vector3 o = tip.position;
                new BulletAttack
                {
                    owner = gameObject, weapon = gameObject, origin = o, aimVector = Aim(o), minSpread = 0f, maxSpread = 1.6f, bulletCount = 1,
                    damage = damageStat * Damage, force = 120f * Damage / 0.5f, procCoefficient = 0.6f, maxDistance = 140f, radius = 0.4f, smartCollision = true,
                    tracerEffectPrefab = Tracer, hitEffectPrefab = Spark, falloffModel = BulletAttack.FalloffModel.None, isCrit = RollCrit(),
                    damageType = DamageType.Generic, muzzleName = "DreadGun",
                }.Fire();
            }
            base.FixedUpdate();
        }
    }

    /// <summary>The flamer: a cone of fire that sets the swarm alight.</summary>
    public sealed class DreadFlamer : DreadBase
    {
        protected override string MuzzleNode => "machinegun_small_tip";
        float next, kickAt; GameObject fx;
        public override void Update()
        {
            base.Update();
            // the flamer's pressure: a steady shudder, not single kicks
            if (fixedAge >= kickAt && fixedAge < duration) { kickAt += 0.15f; Footwork.Of(characterBody)?.Kick(0.12f); }
        }
        public override void OnEnter()
        {
            duration = 2.4f; base.OnEnter();
            if (Flame) { var tip = Tip(); fx = UnityEngine.Object.Instantiate(Flame, tip.position, Quaternion.LookRotation(GetAimRay().direction), tip); fx.transform.localScale = Vector3.one * 1.8f; }
        }
        public override void FixedUpdate()
        {
            if (isAuthority && fixedAge >= next && fixedAge < duration)
            {
                next += 0.15f;
                var tip = Tip(); Vector3 o = tip.position;
                new BulletAttack
                {
                    owner = gameObject, weapon = gameObject, origin = o, aimVector = Aim(o), minSpread = 0f, maxSpread = 4f, bulletCount = 1,
                    damage = damageStat * 0.8f, force = 60f, procCoefficient = 0.4f, maxDistance = 17f, radius = 2.6f, smartCollision = true,
                    stopperMask = LayerIndex.world.mask, hitEffectPrefab = null, falloffModel = BulletAttack.FalloffModel.None, isCrit = RollCrit(),
                    damageType = DamageType.IgniteOnHit, muzzleName = "DreadFlamer",
                }.Fire();
            }
            if (fx) fx.transform.rotation = Quaternion.LookRotation(GetAimRay().direction);
            base.FixedUpdate();
        }
        public override void OnExit() { if (fx) Destroy(fx); base.OnExit(); }
    }

    /// <summary>The stomp: a foot slammed down in front, flinging everything near away.</summary>
    public class DreadStomp : DreadBase
    {
        protected override string MuzzleNode => "FOOT1R_base";
        bool struck;
        protected virtual float HitAt => 1.1f;
        protected virtual float Length => 2.2f;
        protected virtual float Radius => 7.5f;
        protected virtual float Damage => 4f;
        protected virtual float Weight => 1f;      // how hard it lands: the hold, the jolt and the shake scale with it
        public override void OnEnter() { duration = Length; base.OnEnter(); if (characterMotor) characterMotor.moveDirection = Vector3.zero; }
        public override void FixedUpdate()
        {
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!struck && fixedAge >= HitAt)   // the foot comes down 1.13 s into SM2's stomp (the sheet's stateHit times the clip to it)
            {
                struck = true;
                Vector3 at = characterBody.footPosition + characterDirection.forward * 3f;
                if (isAuthority)
                    new BlastAttack
                    {
                        attacker = gameObject, inflictor = gameObject, teamIndex = teamComponent.teamIndex, position = at, radius = Radius,
                        baseDamage = damageStat * Damage, baseForce = 2200f, bonusForce = Vector3.up * 1400f, procCoefficient = 1f, crit = RollCrit(),
                        falloffModel = BlastAttack.FalloffModel.None, attackerFiltering = AttackerFiltering.NeverHitSelf, damageType = DamageType.Stun1s,
                    }.Fire();
                if (Slam) EffectManager.SpawnEffect(Slam, new EffectData { origin = at, scale = Radius }, false);   // (this runs on every machine)
                // the foot comes down with the whole sarcophagus behind it: it holds on the impact, the hull drops through it,
                // and the ground shakes for everyone near
                var tv = TyranidVisual.Of(characterBody);
                if (tv && tv.Player) tv.Player.HitStop(0.14f * Weight, 0.05f);
                Footwork.Of(characterBody)?.Impact(2f * Weight);
                Footwork.Shake(at, 3f * Weight, 45f * Weight, 0.6f * Weight);
            }
            base.FixedUpdate();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>The Icarus rockets: a salvo from the launcher on its shoulders, homing on what it is fighting.</summary>
    public class DreadRockets : DreadBase
    {
        protected override string MuzzleNode => "rocket_tip";
        float next = 0.3f; int fired;
        const int Salvo = 8;
        public override void OnEnter() { duration = 1.8f; base.OnEnter(); }
        public override void FixedUpdate()
        {
            if (fired < Salvo && fixedAge >= next)
            {
                next += 0.12f; fired++;
                if (Fire) EffectManager.SimpleMuzzleFlash(Fire, gameObject, "DreadRocket", false);
                Footwork.Of(characterBody)?.Kick(0.7f);     // each launch rocks the shoulders
                if (!isAuthority) { base.FixedUpdate(); return; }
                var tip = Tip();
                GameObject target = null;
                var ai = characterBody.master ? characterBody.master.GetComponent<RoR2.CharacterAI.BaseAI>() : null;
                if (ai && ai.currentEnemy != null && ai.currentEnemy.gameObject) target = ai.currentEnemy.gameObject;
                // no target of its own: the nearest enemy (of any team against it) within range, so the salvo homes instead of flying off
                if (!target)
                {
                    float best = 80f * 80f;
                    foreach (var eb in CharacterBody.readOnlyInstancesList)
                    {
                        if (!eb || !eb.healthComponent || !eb.healthComponent.alive || !eb.teamComponent || eb.teamComponent.teamIndex == TeamIndex.Neutral
                            || !FriendlyFireManager.ShouldDirectHitProceed(eb.healthComponent, teamComponent.teamIndex) || eb.teamComponent.teamIndex == teamComponent.teamIndex) continue;
                        float d = (eb.corePosition - characterBody.corePosition).sqrMagnitude;
                        if (d < best) { best = d; target = eb.gameObject; }
                    }
                }
                if (GlobalEventManager.CommonAssets.missilePrefab)
                    MissileUtils.FireMissile(tip.position, characterBody, default(ProcChainMask), target, damageStat * 1.8f, RollCrit(),
                        GlobalEventManager.CommonAssets.missilePrefab, DamageColorIndex.Default, Vector3.up + GetAimRay().direction * 0.5f, 200f, false);
            }
            base.FixedUpdate();
        }
    }

    /// <summary>The Venerable's assault cannon: slower, heavier rounds, each one bucking the old hull back.</summary>
    public class VenCannon : DreadGun
    {
        protected override float Interval => 0.14f;
        protected override float Damage => 0.95f;
        protected override float KickStrength => 0.8f;
        protected override float Length => 2.2f;
    }

    /// <summary>The storm bolter on the Venerable's fist: hard double-taps from the fist-mounted gun.</summary>
    public sealed class VenStormBolter : DreadBase
    {
        protected override string MuzzleNode => "machinegun_small_tip";
        float next;
        public override void OnEnter() { duration = 1.5f; base.OnEnter(); }
        public override void FixedUpdate()
        {
            if (fixedAge >= next && fixedAge < duration)
            {
                next += 0.16f;
                Footwork.Of(characterBody)?.Kick(0.3f);
                if (Muzzle) EffectManager.SimpleMuzzleFlash(Muzzle, gameObject, "DreadFlamer", false);
                if (!isAuthority) { base.FixedUpdate(); return; }
                var tip = Tip(); Vector3 o = tip.position;
                new BulletAttack
                {
                    owner = gameObject, weapon = gameObject, origin = o, aimVector = Aim(o), minSpread = 0f, maxSpread = 1f, bulletCount = 2,
                    damage = damageStat * 0.6f, force = 200f, procCoefficient = 0.7f, maxDistance = 90f, radius = 0.35f, smartCollision = true,
                    tracerEffectPrefab = Tracer, hitEffectPrefab = Spark, falloffModel = BulletAttack.FalloffModel.None, isCrit = RollCrit(),
                    damageType = DamageType.Generic, muzzleName = "DreadFlamer",
                }.Fire();
            }
            base.FixedUpdate();
        }
    }

    /// <summary>The Venerable's Icarus rockets (its salvo rocks the shoulders harder).</summary>
    public sealed class VenRockets : DreadRockets { }

    /// <summary>
    /// Ancient's Wrath, the Venerable's signature: SM2's Dreadnought stomp gathered slowly (the sheet stretches its wind-up from
    /// 1.1 to 1.6 s), then driven down with the full weight of the sarcophagus: a long hold on the impact, the hull dropping
    /// through it, a wide stunning shockwave and the ground shaking far around. (SM2 has no fist-slam clip for its Dreadnought.)
    /// </summary>
    public sealed class VenPound : DreadStomp
    {
        protected override float HitAt => 1.6f;
        protected override float Length => 2.9f;
        protected override float Radius => 10f;
        protected override float Damage => 6.5f;
        protected override float Weight => 1.35f;
    }
}
