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
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// A monster row (enemies sheet) given skills of its own in place of its base monster's: one skill family per slot, the row's
    /// muzzles named on the model's child locator (the game draws a bullet's tracer from the muzzle it names), and the AI's drivers.
    /// Used by Marneus Calgar (an ally) and the Helbrute (a boss).
    /// </summary>
    public static class OwnSkills
    {
        static readonly FieldInfo famField = typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo pairsField = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static Dictionary<string, SkillDef> Install(ContentPack pack, GameObject body, string prefix, (string id, Type state, float cooldown, InterruptPriority prio)?[] slots)
        {
            var defs = new Dictionary<string, SkillDef>();
            pack.entityStateTypes.Add(slots.Where(x => x.HasValue).Select(x => x.Value.state).ToArray());
            foreach (var gs in body.GetComponents<GenericSkill>()) UnityEngine.Object.DestroyImmediate(gs);
            var loc = body.GetComponent<SkillLocator>();
            var made = new GenericSkill[4];
            for (int i = 0; i < 4 && i < slots.Length; i++)
            {
                if (!slots[i].HasValue) continue;
                var (id, state, cd, prio) = slots[i].Value;
                var d = ScriptableObject.CreateInstance<SkillDef>();
                d.skillName = prefix + id; (d as ScriptableObject).name = d.skillName;
                d.skillNameToken = Tokens.Add(("TITUS_" + prefix + "_" + id).ToUpperInvariant() + "_NAME", id);
                d.activationState = new SerializableEntityStateType(state); d.activationStateMachineName = "Weapon";
                d.baseRechargeInterval = cd; d.baseMaxStock = 1; d.rechargeStock = 1; d.requiredStock = 1; d.stockToConsume = 1;
                d.interruptPriority = prio; d.isCombatSkill = true; d.cancelSprintingOnActivation = true; d.beginSkillCooldownOnSkillEnd = true;
                pack.skillDefs.Add(new[] { d });
                defs[id] = d;
                var fam = ScriptableObject.CreateInstance<SkillFamily>();
                (fam as ScriptableObject).name = prefix + "Family" + i;
                fam.variants = new[] { new SkillFamily.Variant { skillDef = d, viewableNode = new ViewablesCatalog.Node(d.skillName, false) } };
                pack.skillFamilies.Add(new[] { fam });
                var gs = body.AddComponent<GenericSkill>();
                gs.skillName = d.skillName; gs.hideInCharacterSelect = true;
                famField.SetValue(gs, fam);
                made[i] = gs;
            }
            loc.primary = made[0]; loc.secondary = made[1]; loc.utility = made[2]; loc.special = made[3];
            if (loc.passiveSkill.enabled) loc.passiveSkill.enabled = false;
            return defs;
        }

        /// <summary>Names SM2 nodes of the model as muzzles the game can draw tracers and flashes from.</summary>
        public static string Muzzles(GameObject body, params (string name, string node)[] muzzles)
        {
            var model = body.GetComponent<ModelLocator>().modelTransform;
            var cl = model ? model.GetComponent<ChildLocator>() ?? model.gameObject.AddComponent<ChildLocator>() : null;
            if (!cl || pairsField == null) return "no child locator";
            var pairs = new List<ChildLocator.NameTransformPair>((pairsField.GetValue(cl) as ChildLocator.NameTransformPair[]) ?? new ChildLocator.NameTransformPair[0]);
            var notes = new List<string>();
            foreach (var (name, node) in muzzles)
            {
                var t = TitusVisual.FindDeep(model, node);
                if (t) { pairs.Add(new ChildLocator.NameTransformPair { name = name, transform = t }); notes.Add(name + ">" + node); }
                else notes.Add(name + ": NO " + node);
            }
            pairsField.SetValue(cl, pairs.ToArray());
            return string.Join(", ", notes);
        }

        public static AISkillDriver Driver(GameObject m, string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target,
            AISkillDriver.MovementType move, AISkillDriver.ButtonPressType press, bool los = false, bool sprint = false)
        {
            var d = m.AddComponent<AISkillDriver>();
            d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
            d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move;
            d.aimType = target == AISkillDriver.TargetType.CurrentEnemy ? AISkillDriver.AimType.AtCurrentEnemy : AISkillDriver.AimType.MoveDirection;
            d.buttonPressType = press; d.selectionRequiresTargetLoS = los; d.activationRequiresTargetLoS = los; d.shouldSprint = sprint;
            return d;
        }
    }

    /// <summary>
    /// Marneus Calgar, Lord Macragge: SM2's own model and animations (enemies sheet CALGAR, faction imperium, so never in a monster
    /// pool) with two skills of his own: the bolters in the Gauntlets of Ultramar, fired from the gauntlets' own gun points, and his
    /// heavy power-fist blow. Bought at the Vox Relay (src/Shop.cs): a Thunderhawk gunship comes in low over the spot and he and his
    /// two Victrix Honour Guard jump from its rear hatch.
    /// </summary>
    public static class Calgar
    {
        public static Tyranids.Built Built;
        public static GameObject GunshipTemplate;
        public static string Error, MuzzleNote = "";
        public static readonly Sm2Model.Stats Stats = new Sm2Model.Stats();
        public static Dictionary<string, SkillDef> Skills = new Dictionary<string, SkillDef>();

        // test mode
        public static readonly Dictionary<string, float> DamageBy = new Dictionary<string, float>();
        public static readonly Dictionary<string, int> Used = new Dictionary<string, int>();
        public static int Jumped, Landed;

        public static void Build(ContentPack pack)
        {
            Built = Tyranids.Of("CALGAR");
            if (Built == null) { Error = "the CALGAR row was not built"; return; }
            var body = Built.Body.GetComponent<CharacterBody>();
            body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage;
            body.baseRegen = 2f; body.levelRegen = 0.4f;
            body.portraitIcon = Allies.Portrait("textures/ui/research_center/itm_marneus_calgar", "CALGAR", "Marneus Calgar") ?? body.portraitIcon;
            Skills = OwnSkills.Install(pack, Built.Body, "TitusCalgar", new (string, Type, float, InterruptPriority)?[]
            {
                ("Bolters", typeof(States.CalgarBolters), 0.4f, InterruptPriority.Any),
                ("Fist", typeof(States.CalgarFist), 5f, InterruptPriority.Skill),
                null, null,
            });
            MuzzleNote = OwnSkills.Muzzles(Built.Body, ("CalgarGunR", "GUN_R"), ("CalgarGunL", "GUN_L"));

            foreach (var d in Built.Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
            var m = Built.Master;
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            OwnSkills.Driver(m, "ReturnToLeader", SkillSlot.None, 35f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true)
                .resetCurrentEnemyOnNextDriverSelection = true;
            OwnSkills.Driver(m, "Fist", SkillSlot.Secondary, 0f, 4.5f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold);
            OwnSkills.Driver(m, "Bolters", SkillSlot.Primary, 0f, 50f, T, AISkillDriver.MovementType.StrafeMovetarget, AISkillDriver.ButtonPressType.Hold, los: true);
            OwnSkills.Driver(m, "ChaseEnemy", SkillSlot.None, 0f, 45f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            OwnSkills.Driver(m, "FollowLeader", SkillSlot.None, 8f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            OwnSkills.Driver(m, "IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Abstain);
            if (!m.GetComponent<AIOwnership>()) m.AddComponent<AIOwnership>();
            var ai = m.GetComponent<BaseAI>();
            if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
            m.AddComponent<SquadLeash>();

            try
            {
                GunshipTemplate = DropPod.BuildProp(Shop.Row.Gunship, 1024, Stats, "Thunderhawk");
                GunshipTemplate.transform.SetParent(Prefabs.Holder, false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Thunderhawk: " + e.Message); }
            Gunship.Prefab = Prefabs.Networked("SM2Thunderhawk");
            Gunship.Prefab.AddComponent<ThunderhawkFlight>();
            pack.networkedObjectPrefabs.Add(new[] { Gunship.Prefab });
            // the Vox Relay's shop: Calgar, by Thunderhawk with his two Honour Guard
            AllyRegistry.Register(new AllyRegistry.Character
            {
                Id = "CALGAR", Name = "Marneus Calgar", Group = "Ultramarines", Master = () => Built?.Master, Slots = AllyRegistry.SlotsOf(Built.Body),
                Arrive = (leader, spot, me) => CallAt(leader, spot, me),
            });
            Plugin.Log.LogInfo($"Marneus Calgar ready: skills {string.Join(", ", Skills.Keys)}, muzzles {MuzzleNote}, Thunderhawk {(GunshipTemplate ? "built" : "missing")}, " +
                $"Honour Guard {Allies.Guard.Count}");
        }

        public static void Init()
        {
            GlobalEventManager.onServerDamageDealt += r =>
            {
                if (r == null || !IsCalgar(r.attackerBody)) return;
                var w = EntityStateMachine.FindByCustomName(r.attackerBody.gameObject, "Weapon");
                string k = w && w.state != null ? w.state.GetType().Name.Replace("Calgar", "") : "?";
                DamageBy.TryGetValue(k, out float d); DamageBy[k] = d + r.damageDealt;
            };
        }

        public static bool IsCalgar(CharacterBody b) => b && Built != null && b.bodyIndex != BodyIndex.None && BodyCatalog.FindBodyIndex(Built.Body) == b.bodyIndex;

        public static CharacterBody Of(CharacterMaster leader) => leader ? CharacterMaster.readOnlyInstancesList
            .Where(m => m && m.minionOwnership && m.minionOwnership.ownerMaster == leader && Built != null && m.bodyPrefab == Built.Body)
            .Select(m => m.GetBody()).FirstOrDefault(b => b && b.healthComponent && b.healthComponent.alive) : null;

        public static List<CharacterBody> GuardOf(CharacterMaster leader) => CharacterMaster.readOnlyInstancesList
            .Where(m => m && m.minionOwnership && m.minionOwnership.ownerMaster == leader && Allies.Guard.Any(g => g.Body == m.bodyPrefab))
            .Select(m => m.GetBody()).Where(b => b && b.healthComponent && b.healthComponent.alive).ToList();

        /// <summary>The Vox Relay's call: the Thunderhawk brings Calgar and his Honour Guard to a spot.</summary>
        public static bool CallAt(CharacterBody leader, Vector3 spot, AllyRegistry.Character who)
        {
            if (!NetworkServer.active || !leader || !leader.master || !Plugin.Instance) return false;
            Plugin.Instance.StartCoroutine(Gunship.Deliver(leader, spot, Passengers(leader, who)));
            return true;
        }

        /// <summary>Who rides the Thunderhawk, in the order they jump: the Honour Guard not already with this player, then their lord.</summary>
        static List<Action<Vector3, Vector3>> Passengers(CharacterBody leader, AllyRegistry.Character who)
        {
            var list = new List<Action<Vector3, Vector3>>();
            foreach (var g in Allies.Guard)
            {
                var gg = g;
                if (!Shop.Alive(leader.master, AllyRegistry.Get("SQUAD_" + g.Row.Id)).Any()) list.Add((at, push) => Launch(Allies.Summon(gg, leader, at, false), push));
            }
            list.Add((at, push) => Launch(AllyRegistry.Summon(who, leader, at), push));
            return list;
        }

        static CharacterMaster Launch(CharacterMaster m, Vector3 push)
        {
            var b = m ? m.GetBody() : null;
            if (b && b.characterMotor) { b.characterMotor.Motor.ForceUnground(); b.characterMotor.velocity = push; }
            if (b) { b.gameObject.AddComponent<LandingImpact>(); Jumped++; }
            return m;
        }

    }

    /// <summary>
    /// The Thunderhawk's run (host): the gunship is a networked object that flies its own path on every machine (ThunderhawkFlight);
    /// here its passengers jump from the hatch one after another while it hovers.
    /// </summary>
    public static class Gunship
    {
        public static GameObject Prefab;
        public static int Hovers;
        public static Vector3 LastHatch; public static Transform Live;

        public static IEnumerator Deliver(CharacterBody leader, Vector3 spot, List<Action<Vector3, Vector3>> passengers)
        {
            if (Physics.Raycast(spot + Vector3.up * 30f, Vector3.down, out var g, 80f, LayerIndex.world.mask)) spot = g.point;
            // in from behind the player, nose first, its tail coming to rest over the spot
            Vector3 fwd = leader ? spot - leader.footPosition : Vector3.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            var go = UnityEngine.Object.Instantiate(Prefab, spot, Quaternion.LookRotation(fwd));
            var ship = go.GetComponent<ThunderhawkFlight>();
            ship.Hover = 0.7f + 0.55f * passengers.Count + 1.4f;
            NetworkServer.Spawn(go);
            Live = go.transform;
            while (ship && ship.Age < ThunderhawkFlight.Approach) yield return null;
            Hovers++;
            for (int i = 0; i < passengers.Count; i++)
            {
                while (ship && ship.Age < ThunderhawkFlight.Approach + 0.7f + 0.55f * i) yield return null;
                if (!ship || !leader) yield break;   // (the stage ended, or the player fell)
                LastHatch = ship.Hatch;
                // out of the hatch, back and down: they land a few metres behind the ship, around the spot
                var side = Vector3.Cross(Vector3.up, fwd) * UnityEngine.Random.Range(-1.6f, 1.6f);
                try { passengers[i](LastHatch + side, -fwd * 5f + Vector3.up * 3f + side); }
                catch (Exception e) { Plugin.Log.LogError("Thunderhawk passenger: " + e); }
            }
        }
    }

    /// <summary>The Thunderhawk on every machine: SM2's gunship comes in low and fast over its own position, slows to a hover with
    /// its rear hatch over it for as long as the host says, and climbs away.</summary>
    public sealed class ThunderhawkFlight : NetworkBehaviour
    {
        public const float Approach = 3.2f, Climb = 4f;
        const float Scale = 0.6f, Length = 42f * Scale;     // RoR2 m per SM2 m (Titus's own is 0.82: a smaller gunship that fits the stages); nose to tail
        public float Hover = 3f;
        public float Age { get; private set; }
        Transform ship; Vector3 fwd, hover;

        public override bool OnSerialize(NetworkWriter writer, bool initialState) { if (initialState) writer.Write(Hover); return initialState; }
        public override void OnDeserialize(NetworkReader reader, bool initialState) { if (initialState) Hover = reader.ReadSingle(); }

        /// <summary>The hatch: the tail end of the hull, a little below its middle.</summary>
        public Vector3 Hatch => (ship ? ship.position : hover) - fwd * Length * 0.45f - Vector3.up * 1.2f;

        void Start()
        {
            fwd = transform.forward;
            // the ship's centre sits half a length ahead of the spot, so its tail (the hatch) is over it
            hover = transform.position + Vector3.up * 7.5f + fwd * Length * 0.45f;
            if (Calgar.GunshipTemplate)
            {
                ship = Instantiate(Calgar.GunshipTemplate, transform).transform;
                ship.gameObject.SetActive(true);
                ship.localScale = Vector3.one * Scale;
            }
            Fly();
            Sounds.Play("THUNDERHAWK", null, ship ? ship : transform, 1f, true);
        }

        void Update()
        {
            Age += Time.deltaTime;
            Fly();
            if (Age > Approach + Hover + Climb && NetworkServer.active) NetworkServer.Destroy(gameObject);
        }

        void Fly()
        {
            if (!ship) return;
            var face = Quaternion.LookRotation(fwd);
            // each leg blends into the hover's slow bob, so the ship never jumps between them
            float w = Time.time, bob = Mathf.Clamp01((Age - Approach) / 0.6f) * Mathf.Clamp01((Approach + Hover - Age) / 0.6f);
            Vector3 at = hover + Vector3.up * Mathf.Sin(w * 1.7f) * 0.25f * bob;
            var turn = Quaternion.Euler(Mathf.Sin(w * 1.1f) * 1.2f * bob, 0f, Mathf.Sin(w * 0.9f) * 1.5f * bob);
            if (Age < Approach)
            {
                // the approach: fast, then easing into the hover, nose up a little as it brakes
                float k = Age / Approach, e = 1f - (1f - k) * (1f - k) * (1f - k);
                at = Vector3.Lerp(hover - fwd * 140f + Vector3.up * 45f, hover, e); turn = Quaternion.Euler(-12f * Mathf.Sin(k * Mathf.PI), 0f, 0f);
            }
            else if (Age > Approach + Hover)
            {
                float k = Mathf.Clamp01((Age - Approach - Hover) / Climb);
                at = Vector3.Lerp(hover, hover + fwd * 160f + Vector3.up * 70f, k * k); turn = Quaternion.Euler(-10f * k, 0f, 0f);
            }
            ship.SetPositionAndRotation(at, face * turn);
        }
    }

    /// <summary>Someone who jumped from the Thunderhawk: a burst of dust where they come down (and the count of landings, for the test).</summary>
    public sealed class LandingImpact : MonoBehaviour
    {
        CharacterBody body; float born; bool left;
        void Awake() { body = GetComponent<CharacterBody>(); born = Time.time; }
        void FixedUpdate()
        {
            if (!body || !body.characterMotor) { Destroy(this); return; }
            if (!left) { left = !body.characterMotor.isGrounded || Time.time - born > 0.4f; return; }
            if (body.characterMotor.isGrounded || Time.time - born > 6f)
            {
                Calgar.Landed++;
                States.Ability.Load();
                if (States.Ability.SlamFx) EffectManager.SpawnEffect(States.Ability.SlamFx, new EffectData { origin = body.footPosition, scale = 4f }, true);
                Cue.Play("SLAM_IMPACT", body.footPosition, 0.8f);
                Destroy(this);
            }
        }
    }
}

namespace TitusDropsIn.States
{
    /// <summary>A skill of a row with its own skills: aim from a named node of its SM2 model, effects, a use count.</summary>
    public abstract class OwnSkillBase : BaseSkillState
    {
        static bool loaded; protected static GameObject Tracer, Spark, Slam, Muzzle, Plasma, PlasmaBlast;
        protected float duration;
        protected abstract Dictionary<string, int> UseCounts { get; }

        public override void OnEnter()
        {
            base.OnEnter();
            if (!loaded)
            {
                loaded = true;
                GameObject L(params string[] keys)
                {
                    foreach (var a in keys) { try { var g = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>(a).WaitForCompletion(); if (g) return g; } catch { } }
                    return null;
                }
                Tracer = L("RoR2/Base/Commando/TracerCommandoDefault.prefab");
                Spark = L("RoR2/Base/Commando/HitsparkCommando.prefab");
                Slam = L("RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab");
                Muzzle = L("RoR2/Base/Commando/MuzzleflashCommando.prefab", "RoR2/Base/Engi/MuzzleflashEngiTurret.prefab");
                Plasma = L("RoR2/Base/Mage/MageLightningBombProjectile.prefab", "RoR2/Base/LunarGolem/LunarGolemTwinShotProjectile.prefab");
                PlasmaBlast = L("RoR2/Base/Common/VFX/OmniExplosionVFXQuick.prefab");
                Plugin.Log.LogInfo($"own-skill effects: tracer {(bool)Tracer}, spark {(bool)Spark}, slam {(bool)Slam}, muzzle {(bool)Muzzle}, plasma {(bool)Plasma}");
            }
            UseCounts.TryGetValue(GetType().Name, out int n); UseCounts[GetType().Name] = n + 1;
            if (characterBody) characterBody.SetAimTimer(duration + 1f);
        }

        protected Transform Node(string name)
        {
            var tv = TyranidVisual.Of(characterBody);
            var t = tv ? tv.Node(name) : null;
            return t ? t : characterBody.aimOriginTransform;
        }

        protected Vector3 Aim(Vector3 from)
        {
            var ray = GetAimRay();
            Vector3 at = Physics.Raycast(ray, out var hit, 200f, LayerIndex.world.mask | LayerIndex.entityPrecise.mask) ? hit.point : ray.origin + ray.direction * 120f;
            return (at - from).normalized;
        }

        protected void Blast(Vector3 at, float radius, float dmg, float force, DamageTypeCombo type)
        {
            if (!NetworkServer.active) return;
            new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = teamComponent.teamIndex, position = at, radius = radius,
                baseDamage = damageStat * dmg, baseForce = force, bonusForce = Vector3.up * force * 0.6f, procCoefficient = 1f, crit = RollCrit(),
                falloffModel = BlastAttack.FalloffModel.None, attackerFiltering = AttackerFiltering.NeverHitSelf, damageType = type,
            }.Fire();
            if (Slam) EffectManager.SpawnEffect(Slam, new EffectData { origin = at, scale = radius }, true);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (isAuthority && fixedAge >= duration) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>The Gauntlets of Ultramar: both of Calgar's gauntlet bolters, firing in turn from their own gun points.</summary>
    public sealed class CalgarBolters : OwnSkillBase
    {
        protected override Dictionary<string, int> UseCounts => Calgar.Used;
        public static Vector3 LastShotFrom; public static string LastShotNode = "";
        float next = 0.15f; int shots;
        public override void OnEnter() { duration = 1.5f; base.OnEnter(); }
        public override void FixedUpdate()
        {
            // the flash and the report on every machine; the rounds themselves are the authority's
            if (fixedAge >= next && fixedAge < duration)
            {
                next += 0.16f; shots++;
                string node = shots % 2 == 1 ? "GUN_R" : "GUN_L", muzzle = shots % 2 == 1 ? "CalgarGunR" : "CalgarGunL";
                var tip = Node(node); Vector3 o = tip.position;
                LastShotFrom = o; LastShotNode = node;
                if (Muzzle) EffectManager.SimpleMuzzleFlash(Muzzle, gameObject, muzzle, false);
                Sounds.Play("CALGAR_BOLTER", o, null, 1f, true);
                if (isAuthority) new BulletAttack
                {
                    owner = gameObject, weapon = gameObject, origin = o, aimVector = Aim(o), minSpread = 0f, maxSpread = 1.2f, bulletCount = 1,
                    damage = damageStat * 1.1f, force = 200f, procCoefficient = 0.8f, maxDistance = 120f, radius = 0.3f, smartCollision = true,
                    tracerEffectPrefab = Tracer, hitEffectPrefab = Spark, falloffModel = BulletAttack.FalloffModel.None, isCrit = RollCrit(), muzzleName = muzzle,
                }.Fire();
            }
            base.FixedUpdate();
        }
    }

    /// <summary>Calgar's heavy blow: his power fist driven down into the ground in front of him, flinging everything near away.</summary>
    public sealed class CalgarFist : OwnSkillBase
    {
        protected override Dictionary<string, int> UseCounts => Calgar.Used;
        public static Vector3 LastStrike; bool struck;
        public override void OnEnter() { duration = 2.3f; base.OnEnter(); if (characterMotor) characterMotor.moveDirection = Vector3.zero; }
        public override void FixedUpdate()
        {
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!struck && fixedAge >= 1.2f)   // the fist lands 3.0 s into SM2's heavy attack (sheet: started at 1.6 s, sped to land here)
            {
                struck = true;
                var fist = Node("HANDR");
                Vector3 at = fist ? fist.position : characterBody.footPosition + characterDirection.forward * 2f;
                if (Physics.Raycast(at + Vector3.up, Vector3.down, out var g, 4f, LayerIndex.world.mask)) at = g.point;
                LastStrike = at;
                // the Gauntlets of Ultramar land: the blow holds, his weight drives down through it, the ground shakes
                var tv = TyranidVisual.Of(characterBody);
                if (tv && tv.Player) tv.Player.HitStop(0.14f, 0.05f);
                Footwork.Of(characterBody)?.Impact(1.6f);
                Footwork.Shake(at, 1.8f, 35f, 0.45f);
                Sounds.Play("HAMMER_SLAM", at, null, 1f, true);
                Blast(at, 6.5f, 6f, 2600f, DamageType.Stun1s);
            }
            base.FixedUpdate();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }
}
