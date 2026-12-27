using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RoR2;
using RoR2.Orbs;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// Footfalls: the sound of each foot as it comes down (power armour, claws, hooves, walkers), dust and a tremor under the biggest, and
    /// the landing after a jump or a drop. It watches the feet of the model that is drawn, so it is in step with what is seen. The game's own
    /// body (hidden under ours) walks at its own pace and with a Commando's boots: its footsteps are silenced (BaseMonsterSoundPatch).
    /// Heard and seen on every machine by itself; nothing is sent.
    /// </summary>
    [DefaultExecutionOrder(900)]    // after every animator has posed its model
    public sealed class Tread : MonoBehaviour
    {
        const float Hearing = 45f;
        static readonly Dictionary<GameObject, Tread> byBody = new Dictionary<GameObject, Tread>();
        static float window; static int inWindow;
        /// <summary>The self-check: footfalls heard, by sound.</summary>
        public static readonly Dictionary<string, int> Heard = new Dictionary<string, int>();

        struct Foot { public Transform T; public float H, Floor, Peak, At; public bool Up, Seen; }
        Foot[] feet = new Foot[0];
        CharacterBody body; GameObject key;
        string step = "none", land = "none"; float weight = 1f; bool giant;
        Vector3 lastAt; bool moved;
        public static Tread Of(CharacterBody b) => b && byBody.TryGetValue(b.gameObject, out var t) && t ? t : null;
        /// <summary>For the self-check: how many feet it watches.</summary>
        public int Feet => feet.Length;
        public string Step => step;

        public static void On(GameObject model, Func<string, Transform> bone, string feet = null)
        {
            if (!model || model.GetComponent<Tread>()) return;
            var t = model.AddComponent<Tread>();
            var names = !string.IsNullOrEmpty(feet) && feet != "none" ? feet.Split(',') : new[] { "bip01 l foot", "bip01 r foot", "FOOT1L", "FOOT1R" };
            t.feet = names.Select(n => bone(n.Trim())).Where(f => f).Distinct().Select(f => new Foot { T = f }).ToArray();
        }

        void Start()
        {
            var cm = GetComponentInParent<CharacterModel>();
            body = cm ? cm.body : null;
            if (!body) { enabled = false; return; }     // (on show in the lobby)
            key = body.gameObject; byBody[key] = this;
            var kind = Tyranids.Of(body.bodyIndex);
            if (kind != null)
            {
                step = kind.Row.StepSound; giant = kind.Row.IsChampion || kind.Row.Category == "Minibosses";
                land = step; weight = giant ? 1.25f : 1f;
            }
            else
            {
                var rig = GetComponentInChildren<Dow2Rig>();
                bool terminator = rig && ((rig.AnimProfile ?? "").StartsWith("terminator") || (rig.ModelPath ?? "").Contains("terminator"));
                step = terminator ? "STEP_TERMINATOR" : "STEP_MARINE"; land = terminator ? "LAND_TERMINATOR" : "LAND_MARINE";
            }
        }
        void OnDestroy() { if (key != null && byBody.TryGetValue(key, out var t) && t == this) byBody.Remove(key); }

        void LateUpdate()
        {
            if (!body || step == "none" || feet.Length == 0) return;
            float dt = Time.deltaTime; if (dt <= 0f) return;
            Vector3 at = body.transform.position, move = moved ? (at - lastAt) / dt : Vector3.zero; lastAt = at; moved = true; move.y = 0f;
            var motor = body.characterMotor;
            bool walks = (!motor || motor.isGrounded) && move.sqrMagnitude > 0.6f && move.sqrMagnitude < 3600f && body.healthComponent && body.healthComponent.alive;
            var cam = Camera.main;
            if (cam && (cam.transform.position - at).sqrMagnitude > Hearing * Hearing) return;
            float size = Mathf.Max(0.5f, body.radius);
            for (int i = 0; i < feet.Length; i++)
            {
                if (!feet[i].T) continue;
                float h = feet[i].T.position.y - transform.position.y;
                if (!feet[i].Seen) { feet[i].Seen = true; feet[i].H = feet[i].Floor = feet[i].Peak = h; continue; }
                // its floor: the lowest it has been lately
                feet[i].Floor = Mathf.Min(feet[i].Floor + 0.12f * size * dt, h);
                float over = h - feet[i].Floor, lift = 0.10f * size;
                if (over > lift) { feet[i].Up = true; feet[i].Peak = Mathf.Max(feet[i].Peak, over); }
                else if (feet[i].Up && over < Mathf.Max(0.03f, feet[i].Peak * 0.3f))
                {
                    feet[i].Up = false; feet[i].Peak = 0f;
                    if (walks && Time.time - feet[i].At > 0.18f) { feet[i].At = Time.time; Fall(feet[i].T.position, move.magnitude); }
                }
                feet[i].H = h;
            }
        }

        void Fall(Vector3 at, float speed)
        {
            // a swarm's feet blur into one: no more than a handful in the same moment
            if (Time.time - window > 0.1f || Time.time < window) { window = Time.time; inWindow = 0; }
            if (++inWindow > (giant ? 10 : 6)) return;
            Heard.TryGetValue(step, out int n); Heard[step] = n + 1;
            Sounds.Play(step, at, null, weight * Mathf.Clamp(0.65f + speed * 0.05f, 0.7f, 1.1f), true);
            if (!giant) return;
            WarFx.Spawn("STEP_DUST", at, Mathf.Clamp(body.radius, 0.6f, 3f));
            Footwork.Shake(at, 0.35f * Mathf.Clamp(body.radius, 0.8f, 2.5f), 18f, 0.2f);
        }

        /// <summary>It comes down after a jump or a fall.</summary>
        public void Landed(Vector3 at, float speed)
        {
            float hard = Mathf.Clamp(speed / 14f, 0.55f, 1.4f);
            WarFx.Spawn("DUST", at, Mathf.Clamp(body.radius, 0.5f, 4f) * hard);
            Sounds.Play(land, at, null, Mathf.Clamp(hard * weight, 0.6f, 1.3f), true);
        }
    }

    /// <summary>One of ours comes down: its own dust and its own weight, instead of a Commando's boots. Water still splashes; a fall that hurts still sounds so.</summary>
    [HarmonyPatch(typeof(GlobalEventManager), nameof(GlobalEventManager.OnCharacterHitGroundSFX))]
    static class LandingPatch
    {
        static bool Prefix(CharacterBody characterBody, CharacterMotor.HitGroundInfo hitGroundInfo, bool tookFallDamage)
        {
            var t = Tread.Of(characterBody);
            if (!t) return true;
            var motor = characterBody.characterMotor;
            if (!motor || (!hitGroundInfo.isValidForEffect && !(Run.FixedTimeStamp.now - motor.lastGroundedTime > 0.2f))) return false;
            Vector3 at = hitGroundInfo.position;
            if (!Physics.Raycast(new Ray(at + Vector3.up * 1.5f, Vector3.down), out var hit, 4f, (int)LayerIndex.world.mask | (int)LayerIndex.water.mask, QueryTriggerInteraction.Collide)) return false;
            var ground = SurfaceDefProvider.GetObjectSurfaceDef(hit.collider, hit.point);
            if (ground && ground.footstepEffectPrefab && ground.name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) >= 0)
                EffectManager.SpawnEffect(ground.footstepEffectPrefab, new EffectData { origin = hit.point, scale = characterBody.radius * 3f }, false);
            t.Landed(hit.point, Mathf.Abs(hitGroundInfo.velocity.y));
            var sfx = characterBody.GetComponent<SfxLocator>();
            if (tookFallDamage && sfx) Util.PlaySound(sfx.fallDamageSound, characterBody.gameObject);
            return false;
        }
    }

    /// <summary>
    /// The game's own body still plays its animations, hidden, under ours, and those throw up their own effects and noises (a Lemurian
    /// hatching, a Beetle Guard's slam, a Golem falling to rubble). What an animation asks for is not shown for one of ours; the
    /// events that matter to the game (states, limbs) go on.
    /// </summary>
    [HarmonyPatch(typeof(AnimationEvents))]
    static class HiddenBodyPatch
    {
        static readonly Dictionary<AnimationEvents, bool> ours = new Dictionary<AnimationEvents, bool>();
        static bool Theirs(AnimationEvents a)
        {
            if (ours.TryGetValue(a, out bool o)) return !o;
            if (ours.Count > 400) ours.Clear();     // (those of stages long gone)
            var cm = a.GetComponentInParent<CharacterModel>();
            if (!cm || !cm.body) return true;
            o = Tread.Of(cm.body) || Tyranids.Of(cm.body.bodyIndex) != null;
            ours[a] = o;
            return !o;
        }
        [HarmonyPrefix, HarmonyPatch(nameof(AnimationEvents.CreateEffect))]
        static bool Effect(AnimationEvents __instance) => Theirs(__instance);
        [HarmonyPrefix, HarmonyPatch(nameof(AnimationEvents.CreatePrefab))]
        static bool Prefab(AnimationEvents __instance) => Theirs(__instance);
        [HarmonyPrefix, HarmonyPatch(nameof(AnimationEvents.PlaySound))]
        static bool Sound(AnimationEvents __instance) => Theirs(__instance);
    }

    /// <summary>The hidden body still walks: its steps tell the game what ground it is on, but a monster's own footfall (a Beetle Guard's
    /// cracking ground) is not ours.</summary>
    [HarmonyPatch(typeof(FootstepHandler), nameof(FootstepHandler.Footstep), typeof(string), typeof(GameObject))]
    static class HiddenStepPatch
    {
        static void Prefix(CharacterBody ___body, ref GameObject footstepEffect)
        {
            if (footstepEffect && ___body && (Tread.Of(___body) || Tyranids.Of(___body.bodyIndex) != null)) footstepEffect = null;
        }
    }

    /// <summary>One of ours springs up: dust off his boots (the game's puff is a Commando's landing).</summary>
    [HarmonyPatch]
    static class JumpPatch
    {
        static CharacterBody jumping; static GameObject puff;
        [HarmonyPrefix, HarmonyPatch(typeof(EntityStates.GenericCharacterMain), "ProcessJump", typeof(bool))]
        static void Before(EntityStates.GenericCharacterMain __instance)
        {
            var b = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            jumping = b && Tread.Of(b) ? b : null;
        }
        [HarmonyFinalizer, HarmonyPatch(typeof(EntityStates.GenericCharacterMain), "ProcessJump", typeof(bool))]
        static void After() { jumping = null; }
        [HarmonyPrefix, HarmonyPatch(typeof(EffectManager), nameof(EffectManager.SpawnEffect), typeof(GameObject), typeof(EffectData), typeof(bool))]
        static void Swap(ref GameObject effectPrefab, EffectData effectData)
        {
            if (!jumping) return;
            if (!puff) puff = LegacyResourcesAPI.Load<GameObject>("Prefabs/Effects/ImpactEffects/CharacterLandImpact");
            if (effectPrefab != puff) return;
            var own = WarFx.Get("STEP_DUST");
            if (own) { effectPrefab = own; effectData.scale = Mathf.Clamp(jumping.radius * 1.3f, 0.8f, 4f); }
        }
    }

    /// <summary>One of ours is stunned: the discharge crawls over it (the game's own is a ring of yellow cartoon stars).</summary>
    [HarmonyPatch(typeof(EntityStates.StunState), "PlayStunAnimation")]
    static class StunPatch
    {
        static GameObject own;
        static GameObject Own()
        {
            if (own) return own;
            var shelf = new GameObject("StunnedShelf"); shelf.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(shelf);
            own = new GameObject("WF_Stunned"); own.transform.SetParent(shelf.transform, false);
            own.AddComponent<VFXAttributes>().DoNotPool = true;
            own.AddComponent<ScaleParticleSystemDuration>().particleSystems = Array.Empty<ParticleSystem>();
            own.AddComponent<Stunned>();
            return own;
        }
        static void Prefix(EntityStates.StunState __instance, out GameObject __state)
        {
            __state = null;
            var body = __instance.outer ? __instance.outer.commonComponents.characterBody : null;
            if (!body || !Tread.Of(body)) return;
            __state = EntityStates.StunState.stunVfxPrefab;
            EntityStates.StunState.stunVfxPrefab = Own();
        }
        static void Finalizer(GameObject __state) { if (__state) EntityStates.StunState.stunVfxPrefab = __state; }

        /// <summary>Hung on the stunned body by its stun state, and taken away with it.</summary>
        sealed class Stunned : MonoBehaviour
        {
            CharacterBody body; float next;
            void Start() => body = GetComponentInParent<CharacterBody>();
            void Update()
            {
                if (!body || Time.time < next) return;
                next = Time.time + 0.09f;
                float r = Mathf.Clamp(body.radius, 0.6f, 3f);
                WarFx.Spawn("STUNNED", body.corePosition + UnityEngine.Random.insideUnitSphere * r * 0.8f + Vector3.up * r * 0.4f, Mathf.Max(1f, r));
            }
        }
    }

    /// <summary>One of ours fires at the ground, a rock or a wall: dirt and chips fly in the colour of what was hit (the game's is a cartoon puff).</summary>
    [HarmonyPatch(typeof(BulletAttack), "PlayHitEffect")]
    static class GroundShotPatch
    {
        static bool Prefix(BulletAttack bulletAttack, ref BulletAttack.BulletHit hitInfo)
        {
            if (hitInfo.isSniperHit || !hitInfo.collider || !bulletAttack.owner) return true;
            var by = bulletAttack.owner.GetComponent<CharacterBody>();
            if (!by || !(Tread.Of(by) || by.name.StartsWith("Tarantula"))) return true;
            var ground = SurfaceDefProvider.GetObjectSurfaceDef(hitInfo.collider, hitInfo.point);
            if (!ground || ground == Surfaces.Flesh || ground == Surfaces.Armour || hitInfo.hitHurtBox) return true;
            if (bulletAttack.hitEffectPrefab) EffectManager.SimpleImpactEffect(bulletAttack.hitEffectPrefab, hitInfo.point, bulletAttack.HitEffectNormal ? hitInfo.surfaceNormal : -hitInfo.direction, true);
            WarFx.Spawn("GROUND_SHOT", hitInfo.point, 1f, hitInfo.surfaceNormal, true);
            return false;
        }
    }

    /// <summary>What a shot or a blow throws up where it lands on one of ours: blood from flesh, sparks from armour (the game's own bodies are stone, metal or generic blood).</summary>
    public static class Surfaces
    {
        public static SurfaceDef Flesh, Armour;
        public static void Build(RoR2.ContentManagement.ContentPack pack)
        {
            SurfaceDef Make(string name, string fx, Color c)
            {
                var s = ScriptableObject.CreateInstance<SurfaceDef>();
                s.name = "sdTitus" + name; s.approximateColor = c; s.impactEffectPrefab = WarFx.Get(fx);
                s.impactSoundString = ""; s.materialSwitchString = "";
                pack.surfaceDefs.Add(new[] { s });
                return s;
            }
            Flesh = Make("Flesh", "FLESH_SHOT", new Color(0.35f, 0.05f, 0.04f));
            Armour = Make("Armour", "ARMOUR_SHOT", new Color(0.55f, 0.5f, 0.45f));
        }
        /// <summary>On every part of a body that can be hit.</summary>
        public static void On(Transform model, bool bleeds)
        {
            var s = bleeds ? Flesh : Armour;
            if (!s || !model) return;
            foreach (var hb in model.GetComponentsInChildren<HurtBox>(true))
                (hb.GetComponent<SurfaceDefProvider>() ?? hb.gameObject.AddComponent<SurfaceDefProvider>()).surfaceDef = s;
        }
    }

    /// <summary>A Librarian's lightning, leaping from one enemy to the next: the game's chain lightning in its working, drawn as his own.</summary>
    public sealed class PsyArcOrb : Orb
    {
        public GameObject Attacker; public float Damage; public bool Crit; public int Leaps; public TeamIndex Team; public float Range = 18f, Proc = 0.8f;
        public List<HealthComponent> Struck = new List<HealthComponent>();
        public override void Begin()
        {
            duration = 0.1f;
            var fx = WarFx.Get("PSY_BEAM");
            if (target && fx) EffectManager.SpawnEffect(fx, new EffectData { start = origin, origin = target.transform.position }, true);
        }
        public override void OnArrival()
        {
            if (!target) return;
            var hc = target.healthComponent; Vector3 at = target.transform.position;
            if (hc)
            {
                var d = new DamageInfo { damage = Damage, attacker = Attacker, crit = Crit, procCoefficient = Proc, position = at, damageColorIndex = DamageColorIndex.Default, damageType = DamageType.Generic, inflictedHurtbox = target };
                d.damageType.damageTypeExtended = DamageTypeExtended.Electrical;
                hc.TakeDamage(d);
                GlobalEventManager.instance.OnHitEnemy(d, hc.gameObject);
                GlobalEventManager.instance.OnHitAll(d, hc.gameObject);
                Struck.Add(hc);
            }
            WarFx.Spawn("PSY_BLAST", at, 0.9f, Vector3.up, true);
            if (Leaps <= 0) return;
            var search = new BullseyeSearch { searchOrigin = at, searchDirection = Vector3.zero, teamMaskFilter = TeamMask.GetEnemyTeams(Team), filterByLoS = false, sortMode = BullseyeSearch.SortMode.Distance, maxDistanceFilter = Range };
            search.RefreshCandidates();
            var next = search.GetResults().FirstOrDefault(h => h && !Struck.Contains(h.healthComponent));
            if (next) OrbManager.instance.AddOrb(new PsyArcOrb { origin = at, target = next, Attacker = Attacker, Damage = Damage, Crit = Crit, Leaps = Leaps - 1, Team = Team, Range = Range, Proc = Proc, Struck = Struck });
        }
    }
}
