using System.Linq;
using EntityStates;
using RoR2;
using RoR2.Orbs;
using RoR2.Projectile;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn.Dow2States
{
    /// <summary>
    /// A Dawn of War II hero's skill: its numbers, weapon, projectile and effects come from its heroSkills row; its animations are
    /// this hero's own (his rig's current stance profile: strikes with measured blows, shots, casts, set-up), timed by that rig.
    /// </summary>
    public abstract class HeroState : BaseSkillState
    {
        protected HeroSkillsRow Row; protected Dow2Animator Anim; protected HeroLoadout Loadout;
        protected float Coef => Row != null ? Row.Damage : 1f;

        public override void OnEnter()
        {
            base.OnEnter();
            Row = Dow2Heroes.RowOf(activatorSkillSlot ? activatorSkillSlot.skillDef : null);
            var rig = Dow2Terminator.RigOf(characterBody);
            Anim = rig ? rig.GetComponent<Dow2Animator>() : null;
            Loadout = rig ? rig.GetComponent<HeroLoadout>() : null;
        }

        protected bool Play(string key, float speed = 1f, bool upper = false)
        {
            if (!Anim || !Anim.Has(key)) return false;
            Anim.PlayAction(key, speed, upper);
            return true;
        }
        protected float Hit(string key, float speed, float fallback) { float h = Anim ? Anim.HitOf(key, speed) : -1f; return h > 0f ? h : fallback; }
        protected float Length(string key, float speed, float fallback) { float l = Anim ? Anim.LengthOf(key, speed) : 0f; return l > 0f ? l : fallback; }
        protected bool Braced => Loadout && Loadout.Braced;
        protected Vector3 MuzzlePos()
        {
            var model = characterBody && characterBody.modelLocator ? characterBody.modelLocator.modelTransform : null;
            var cl = model ? model.GetComponent<ChildLocator>() : null;
            var t = cl ? cl.FindChild(HeroLoadout.MuzzleName) : null;
            return t ? t.position : GetAimRay().origin;
        }
        protected Vector3 AimPoint(float range)
        {
            var ray = GetAimRay();
            return Physics.Raycast(ray, out var hit, range, LayerIndex.world.mask | LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Ignore) ? hit.point : ray.origin + ray.direction * range;
        }
        /// <summary>The skill's own sound (heroSkills sheet), or this one when it names none.</summary>
        protected void Fire(string otherwise) => Fx.Sfx(Row != null && Row.Sound != "none" && Sounds.Has(Row.Sound) ? Row.Sound : otherwise, characterBody);
        /// <summary>An effect here and now, on this machine: the states run on every machine, so each shows its own.</summary>
        protected void Effect(string address, Vector3 at, float scale)
        {
            var fx = !string.IsNullOrEmpty(address) && address != "none" ? Fx.Get(address) : null;
            if (fx) EffectManager.SpawnEffect(fx, new EffectData { origin = at, scale = scale }, false);
        }
        protected DamageType TypeOf(string keyword) => keyword == "STUN" ? DamageType.Stun1s : keyword == "BLEED" ? DamageType.BleedOnHit : DamageType.Generic;
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>Bullets: a burst of count rounds, interval apart (bolt pistol, bolter, heavy bolter). Braced: +50% damage, half the spread.</summary>
    public class HeroGun : HeroState
    {
        float duration, next; int fired;
        public override void OnEnter()
        {
            base.OnEnter();
            int n = Row != null ? Mathf.Max(1, (int)Row.Count) : 1; float iv = Row != null ? Row.Interval : 0.2f;
            duration = (n * iv + 0.25f) / attackSpeedStat;
            StartAimMode(duration + 1f);
            Play("fire", attackSpeedStat, true);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            int n = Row != null ? Mathf.Max(1, (int)Row.Count) : 1; float iv = Row != null ? Row.Interval : 0.2f;
            while (fired < n && fixedAge >= next) { Shoot(); fired++; next += iv / attackSpeedStat; }
            if (Braced && characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Shoot()
        {
            Fire("HEAVY_BOLTER_SHOT");
            WarFx.Muzzle("BOLT_MUZZLE", gameObject, HeroLoadout.MuzzleName, Row != null && Row.Id.Contains("HEAVY") ? 1.3f : 1f);
            Dow2Anim.Kick(characterBody, Row != null && Row.Id.Contains("HEAVY") ? 0.5f : 0.7f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction, minSpread = 0f, maxSpread = Braced ? 0.6f : 1.4f,
                damage = Coef * damageStat * (Braced ? 1.5f : 1f), procCoefficient = 0.8f, force = 250f, falloffModel = BulletAttack.FalloffModel.None, maxDistance = 120f,
                radius = 0.35f, smartCollision = true, isCrit = RollCrit(), muzzleName = HeroLoadout.MuzzleName,
                tracerEffectPrefab = WarFx.Get(Row != null && Row.Id.Contains("HEAVY") ? "HEAVY_TRACER" : "BOLT_TRACER"), hitEffectPrefab = WarFx.Get("BOLT_HIT"),
            }.Fire();
        }
    }

    /// <summary>Projectiles: plasma, a plasma cannon's ball, missiles, a grenade (the row's projectile address, or MISSILE).</summary>
    public class HeroProjectile : HeroState
    {
        float duration, next; int fired;
        public override void OnEnter()
        {
            base.OnEnter();
            int n = Row != null ? Mathf.Max(1, (int)Row.Count) : 1; float iv = Row != null ? Row.Interval : 0.5f;
            duration = Mathf.Max(0.35f, n * iv) / attackSpeedStat;
            StartAimMode(duration + 1f);
            if (!Play("fire", attackSpeedStat, true)) Play("aim", 1f, true);
            next = 0.12f / attackSpeedStat;
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            int n = Row != null ? Mathf.Max(1, (int)Row.Count) : 1; float iv = Row != null ? Row.Interval : 0.5f;
            while (fired < n && fixedAge >= next) { Shoot(); fired++; next += iv / attackSpeedStat * (n > 1 ? 0.4f : 1f); }
            if (Braced && characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Shoot()
        {
            Dow2Anim.Kick(characterBody, 1.2f);
            Fire("HEAVY_BOLTER_SHOT");
            if (Row != null && Row.Weapon != "none") WarFx.Muzzle(Row.Id.Contains("PLASMA") ? "PLASMA_MUZZLE" : "BOLT_MUZZLE", gameObject, HeroLoadout.MuzzleName, Row.Id.Contains("CANNON") ? 1.6f : 1.1f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            float dmg = Coef * damageStat * (Braced ? 1.5f : 1f);
            if (Row != null && Row.Projectile == "ALLY:missile")
            {
                var missile = Fx.Get(Row.Projectile) ?? GlobalEventManager.CommonAssets.missilePrefab;
                if (missile)
                    MissileUtils.FireMissile(MuzzlePos(), characterBody, default(ProcChainMask), null, dmg, RollCrit(), missile, DamageColorIndex.Default, aim.direction + Vector3.up * 0.3f, 200f, false);
                return;
            }
            var prefab = Row != null && Row.Projectile != "none" ? Fx.Get(Row.Projectile) : null;
            if (!prefab) return;
            ProjectileManager.instance.FireProjectile(prefab, MuzzlePos(), Util.QuaternionSafeLookRotation(aim.direction), gameObject, dmg, 400f, RollCrit());
        }
    }

    /// <summary>A lascannon: a moment to charge, then one beam that pierces everything in its line.</summary>
    public class HeroBeam : HeroState
    {
        float duration; bool fired;
        const float Charge = 0.35f;
        public override void OnEnter() { base.OnEnter(); duration = (Charge + 0.5f) / attackSpeedStat; StartAimMode(duration + 1f); Play("aim", 1f, true); }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (Braced && characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!fired && fixedAge >= Charge / attackSpeedStat) { fired = true; Fire(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Fire()
        {
            Play("fire", attackSpeedStat, true);     // (with the beam: the charge before it is aimed, not fired)
            Dow2Anim.Kick(characterBody, 1.8f);
            Fire("HEAVY_BOLTER_SHOT");
            WarFx.Muzzle("LAS_MUZZLE", gameObject, HeroLoadout.MuzzleName, 1.2f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            var tracer = Row != null && Row.Projectile != "none" ? Fx.Get(Row.Projectile) : null;
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction, maxSpread = 0f, damage = Coef * damageStat * (Braced ? 1.5f : 1f),
                procCoefficient = 1f, force = 900f, falloffModel = BulletAttack.FalloffModel.None, maxDistance = 160f, radius = 0.7f, stopperMask = LayerIndex.world.mask,
                isCrit = RollCrit(), muzzleName = HeroLoadout.MuzzleName, tracerEffectPrefab = tracer, hitEffectPrefab = WarFx.Get("LAS_HIT"),
            }.Fire();
        }
    }

    /// <summary>Smite: warp lightning from his hand, arcing on to count more foes (the game's chain lightning, the Librarius' blue).</summary>
    public class HeroSmite : HeroState
    {
        float duration, hitAt; bool fired;
        public override void OnEnter()
        {
            base.OnEnter();
            float iv = Row != null ? Row.Interval : 0.9f;
            duration = iv / attackSpeedStat;
            hitAt = Mathf.Min(duration * 0.8f, Hit("smite", attackSpeedStat * 1.6f, duration * 0.45f));
            StartAimMode(duration + 1f);
            if (!Play("smite", attackSpeedStat * 1.6f, true)) Play("cast", attackSpeedStat * 1.6f, true);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (!fired && fixedAge >= hitAt) { fired = true; Fire(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Fire()
        {
            Effect(Row?.Effect, MuzzlePos(), 1f);
            Fire("D_SMITE");
            // (the lightning is drawn on every machine toward where he aims; what it strikes and leaps to is the host's to say)
            { var ps = new EffectData { origin = AimPoint(40f), start = MuzzlePos() }; if (WarFx.Get("PSY_BEAM")) EffectManager.SpawnEffect(WarFx.Get("PSY_BEAM"), ps, false); WarFx.Spawn("PSY_BLAST", ps.origin, 1.4f); }
            if (!NetworkServer.active) return;
            var aim = GetAimRay();
            var search = new BullseyeSearch { searchOrigin = aim.origin, searchDirection = aim.direction, maxDistanceFilter = 40f, maxAngleFilter = 20f, teamMaskFilter = TeamMask.GetEnemyTeams(GetTeam()), sortMode = BullseyeSearch.SortMode.Angle, filterByLoS = true };
            search.RefreshCandidates();
            var target = search.GetResults().FirstOrDefault();
            if (!target) return;
            OrbManager.instance.AddOrb(new PsyArcOrb { origin = MuzzlePos(), Damage = Coef * damageStat, Crit = RollCrit(), Leaps = Row != null ? (int)Row.Count : 3, Team = GetTeam(), Attacker = gameObject, target = target });
        }
    }

    /// <summary>Melee: the hero's own strikes in turn, each blow landing on its measured frame; the row's keyword (STUN, BLEED, KNOCKBACK) on every hit.</summary>
    public class HeroMelee : HeroState
    {
        float duration, hitAt; bool hit; int step;
        public override void OnEnter()
        {
            base.OnEnter();
            int n = 0; while (Anim && Anim.Has("strike" + n)) n++;
            var hook = Fx.Hook(characterBody);
            if (hook && n > 0) { step = Time.time - hook.FistTime < 2f ? (hook.FistStep + 1) % n : 0; hook.FistStep = step; hook.FistTime = Time.time + 10f; }
            string key = "strike" + step;
            float speed = attackSpeedStat * (Row != null && Row.Id.StartsWith("ANGELOS") ? 1.05f : 1.25f);
            duration = Length(key, speed, 1.1f / attackSpeedStat);
            hitAt = Hit(key, speed, duration * 0.45f);
            if (hitAt >= duration) hitAt = duration * 0.45f;
            duration = Mathf.Min(duration, hitAt + 0.45f / attackSpeedStat);
            StartAimMode(duration + 0.5f);
            Play(key, speed, false);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection *= 0.4f;
            if (!hit && fixedAge >= hitAt) { hit = true; Strike(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Strike()
        {
            bool heavy = Row != null && (Row.Projectile == "STUN" || Row.Projectile == "KNOCKBACK");
            Fire("FIST_PUNCH_2");
            if (heavy) Fx.Sfx("D_HAMMER_HIT", characterBody);
            var hook = Fx.Hook(characterBody); if (hook) hook.FistTime = Time.time;
            Vector3 fwd = GetAimRay().direction; fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : transform.forward;
            Vector3 core = characterBody.corePosition;
            if (Row != null && Row.Effect != "none") Effect(Row.Effect, core + fwd * 2f, 1.3f);
            if (heavy) Footwork.Shake(core + fwd * 2f, Row.Projectile == "KNOCKBACK" ? 1.4f : 0.7f, 20f, 0.3f);
            if (!NetworkServer.active) return;
            float force = Row != null && Row.Projectile == "KNOCKBACK" ? 5000f : heavy ? 2600f : 1200f;
            States.Melee.Hit(characterBody, core, fwd, Row != null && Row.Radius > 0f ? Row.Radius : 4f, 80f, Coef * damageStat, 1f, RollCrit(), TypeOf(Row?.Projectile), force, Row != null && Row.Weapon != "none" ? "power" : "");
        }
        public override InterruptPriority GetMinimumInterruptPriority() => hit ? InterruptPriority.Skill : InterruptPriority.PrioritySkill;
    }

    /// <summary>A ground slam: the overhead strike's blow becomes a shockwave all around, stunning and throwing back.</summary>
    public class HeroSlam : HeroState
    {
        float duration, hitAt; bool hit;
        public override void OnEnter()
        {
            base.OnEnter();
            string key = Anim && Anim.Has("weaponskill") ? "weaponskill" : Anim && Anim.Has("strike2") ? "strike2" : "strike0";
            float speed = attackSpeedStat * 0.9f;
            duration = Length(key, speed, 1.6f); hitAt = Hit(key, speed, duration * 0.5f);
            duration = Mathf.Min(duration, hitAt + 0.7f);
            StartAimMode(duration);
            Play(key, speed, false);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!hit && fixedAge >= hitAt) { hit = true; Slam(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        void Slam()
        {
            Vector3 fwd = transform.forward; fwd.y = 0f;
            Vector3 at = characterBody.footPosition + fwd.normalized * 2f;
            float r = Row != null && Row.Radius > 0f ? Row.Radius : 9f;
            Effect(Row?.Effect, at, r);
            Effect("POWER_BLAST", at + Vector3.up, r * 0.55f);
            Footwork.Shake(at, 3f, 40f, 0.6f);
            Dow2Anim.Impact(characterBody, 1.8f);
            Fx.Sfx("HAMMER_SLAM", characterBody); Fire("HAMMER_SLAM");
            if (!NetworkServer.active) return;
            new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = r, baseDamage = Coef * damageStat, procCoefficient = 1f, crit = RollCrit(),
                baseForce = 3500f, bonusForce = Vector3.up * 1800f, falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s, attackerFiltering = AttackerFiltering.NeverHitSelf,
            }.Fire();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>A leap (jump pack, a charge): arcs onto where he aims and crashes down with a stunning blast all around.</summary>
    public class HeroLeap : HeroState
    {
        bool launched, landed; Vector3 target;
        public override void OnEnter()
        {
            base.OnEnter();
            target = AimPoint(32f);
            if (characterMotor && isAuthority)
            {
                Vector3 d = target - characterBody.footPosition; float flight = 0.85f;
                var v = d / flight; v.y = d.y / flight + 0.5f * 30f * flight;
                characterMotor.Motor.ForceUnground();
                characterMotor.velocity = v;
                characterMotor.disableAirControlUntilCollision = true;   // (or the air control brakes the leap to nothing half way)
            }
            launched = true;
            if (!Play("leap", 1f, false)) Play("strike0", 0.6f, false);
            Fire("SLAM_IMPACT");
            Effect("DUST", characterBody.footPosition, 1.2f);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (launched && !landed && fixedAge > 0.25f && characterMotor && characterMotor.isGrounded) { landed = true; Land(); }
            if (isAuthority && (landed && fixedAge > 0.25f || fixedAge > 2.5f)) outer.SetNextStateToMain();
        }
        public override void OnExit()
        {
            if (!landed && Anim) Anim.Release();
            base.OnExit();
        }
        void Land()
        {
            Vector3 at = characterBody.footPosition;
            float r = Row != null && Row.Radius > 0f ? Row.Radius : 7f;
            Effect(Row?.Effect, at, r);
            Fx.Sfx("SLAM_IMPACT", characterBody);
            Footwork.Shake(at, 1.8f, 30f, 0.4f);
            Dow2Anim.Impact(characterBody, 1.6f);
            if (!Play("strike2", 1.3f, false) && Anim) Anim.Release();   // (out of the held leap)
            if (!NetworkServer.active) return;
            new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = r, baseDamage = Coef * damageStat, procCoefficient = 1f, crit = RollCrit(),
                baseForce = 2000f, bonusForce = Vector3.up * 900f, falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s, attackerFiltering = AttackerFiltering.NeverHitSelf,
            }.Fire();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>Battle cry: every ally within the radius gains armour and the Warbanner's speed for duration seconds.</summary>
    public class HeroRally : HeroState
    {
        float duration = 1.1f; bool done;
        public override void OnEnter() { base.OnEnter(); if (!Play("weaponskill", 1.1f, false)) Play("strike0", 0.8f, false); }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (!done && fixedAge >= 0.4f)
            {
                done = true;
                float r = Row != null ? Row.Radius : 25f, t = Row != null ? Row.Duration : 8f;
                Effect(Row?.Effect, characterBody.corePosition, 1.6f);
                Fx.Sfx("SLAM_IMPACT", characterBody);
                if (NetworkServer.active)
                    foreach (var tc in TeamComponent.GetTeamMembers(GetTeam()))
                    {
                        var b = tc ? tc.body : null;
                        if (!b || (b.corePosition - characterBody.corePosition).sqrMagnitude > r * r) continue;
                        b.AddTimedBuff(Rally.Presence ? Rally.Presence : RoR2Content.Buffs.Warbanner, t); b.AddTimedBuff(RoR2Content.Buffs.ArmorBoost, t * 0.75f);
                    }
            }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
    }

    /// <summary>Force Barrier: the most hurt ally within range (or Orion himself) is wrapped in a warp shield (barrier).</summary>
    public class HeroBarrier : HeroState
    {
        bool done;
        public override void OnEnter() { base.OnEnter(); Play("cast", 1.3f, true); }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (!done && fixedAge >= 0.35f)
            {
                done = true;
                float r = Row != null ? Row.Radius : 30f;
                HealthComponent best = characterBody.healthComponent; float lowest = best ? best.combinedHealthFraction : 1f;
                foreach (var tc in TeamComponent.GetTeamMembers(GetTeam()))
                {
                    var b = tc ? tc.body : null;
                    if (!b || !b.healthComponent || !b.healthComponent.alive || (b.corePosition - characterBody.corePosition).sqrMagnitude > r * r) continue;
                    if (b.healthComponent.combinedHealthFraction < lowest) { lowest = b.healthComponent.combinedHealthFraction; best = b.healthComponent; }
                }
                if (best)
                {
                    Effect("PSY_SHIELD", best.body.corePosition, 1.8f); Fire("D_FORCE_BARRIER");
                    if (NetworkServer.active) best.AddBarrier(best.fullCombinedHealth * (Row != null ? Row.Damage : 0.3f));
                }
            }
            if (fixedAge >= 0.8f && isAuthority) outer.SetNextStateToMain();
        }
    }

    /// <summary>Stasis Field: every enemy within the radius of where he aims is frozen in the warp's grip.</summary>
    public class HeroStasis : HeroState
    {
        bool done; Vector3 at;
        public override void OnEnter() { base.OnEnter(); at = AimPoint(35f); Play("cast", 1f, true); }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (!done && fixedAge >= 0.4f)
            {
                done = true;
                float r = Row != null ? Row.Radius : 12f;
                Effect(Row?.Effect, at, r);
                Fire("D_VORTEX");
                if (NetworkServer.active)
                    new BlastAttack
                    {
                        attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = r, baseDamage = Coef * damageStat, procCoefficient = 0.5f, crit = RollCrit(),
                        baseForce = 0f, falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Freeze2s, attackerFiltering = AttackerFiltering.NeverHitSelf,
                    }.Fire();
            }
            if (fixedAge >= 0.9f && isAuthority) outer.SetNextStateToMain();
        }
    }

    /// <summary>Vortex of Doom: a warp rift where he aims, pulling enemies in and tearing at them every interval while he channels.</summary>
    public class HeroVortex : HeroState
    {
        Vector3 at; float next, duration;
        public override void OnEnter()
        {
            base.OnEnter();
            at = AimPoint(35f); duration = Row != null ? Row.Duration : 3f;
            if (!Play("channel_in", 1f, true)) Play("cast", 1f, true);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (fixedAge > 0.45f && fixedAge >= next && fixedAge < duration)
            {
                next = fixedAge + (Row != null ? Row.Interval : 0.5f);
                Play("channel", 1f, true);
                float r = Row != null ? Row.Radius : 10f;
                Effect(Row?.Effect, at + Vector3.up, r * 0.5f);
                Fire("D_VORTEX");
                if (NetworkServer.active)
                    new BlastAttack
                    {
                        attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = r, baseDamage = Coef * damageStat, procCoefficient = 0.4f, crit = RollCrit(),
                        baseForce = -1600f, falloffModel = BlastAttack.FalloffModel.None, attackerFiltering = AttackerFiltering.NeverHitSelf,
                    }.Fire();
            }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>Deploys a Tarantula sentry gun ahead of him for duration seconds (one at a time: the last one powers down).</summary>
    public class HeroTurret : HeroState
    {
        bool done;
        public override void OnEnter() { base.OnEnter(); if (!Play("weaponskill", 1.2f, false)) Play("strike0", 1f, false); }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (!done && fixedAge >= 0.5f)
            {
                done = true;
                if (NetworkServer.active)
                {
                    var prefab = Row != null && Row.Projectile == "LASCANNON" ? Dow2Heroes.TurretLasMaster : Dow2Heroes.TurretBolterMaster;
                    Vector3 fwd = transform.forward; fwd.y = 0f;
                    Vector3 p = characterBody.footPosition + fwd.normalized * 2.5f;
                    if (Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var g, 8f, LayerIndex.world.mask)) p = g.point;
                    if (characterBody.master && turrets.TryGetValue(characterBody.master, out var old) && old && old.alive) old.Suicide();
                    if (prefab)
                    {
                        var m = new MasterSummon { masterPrefab = prefab, position = p, rotation = Quaternion.LookRotation(fwd.sqrMagnitude > 0.01f ? fwd : Vector3.forward), summonerBodyObject = gameObject, ignoreTeamMemberLimit = true }.Perform();
                        var tb = m ? m.GetBody() : null;
                        if (tb)
                        {
                            tb.gameObject.AddComponent<Expire>().At = Time.time + (Row != null ? Row.Duration : 30f);
                            if (characterBody.master) turrets[characterBody.master] = tb.healthComponent;
                        }
                    }
                }
                Fx.Sfx("SLAM_IMPACT", characterBody);
            }
            if (fixedAge >= 1f && isAuthority) outer.SetNextStateToMain();
        }
        // the turret each Techmarine has out (the game makes an ally's summons its player's own, so ownership does not tell)
        static readonly System.Collections.Generic.Dictionary<CharacterMaster, HealthComponent> turrets = new System.Collections.Generic.Dictionary<CharacterMaster, HealthComponent>();
    }

    /// <summary>A Tarantula's twin heavy bolters: three quick rounds from its barrels in turn.</summary>
    public class TarantulaBolter : BaseSkillState
    {
        float next; int fired;
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            while (fired < 3 && fixedAge >= next) { Shoot(fired % 2 == 0 ? "HandL" : "HandR"); fired++; next += 0.11f / attackSpeedStat; }
            if (isAuthority && fixedAge >= 0.6f / attackSpeedStat) outer.SetNextStateToMain();
        }
        void Shoot(string muzzle)
        {
            Fx.Sfx("HEAVY_BOLTER_SHOT", characterBody);
            WarFx.Muzzle("BOLT_MUZZLE", gameObject, muzzle, 1.3f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction, minSpread = 0f, maxSpread = 0.8f, damage = 0.7f * damageStat, procCoefficient = 1f, force = 200f,
                falloffModel = BulletAttack.FalloffModel.None, maxDistance = 100f, radius = 0.25f, smartCollision = true, isCrit = RollCrit(), muzzleName = muzzle,
                tracerEffectPrefab = WarFx.Get("HEAVY_TRACER"), hitEffectPrefab = WarFx.Get("BOLT_HIT"),
            }.Fire();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>A Tarantula's lascannon: one red beam that burns through everything in its line.</summary>
    public class TarantulaLascannon : BaseSkillState
    {
        public override void OnEnter()
        {
            base.OnEnter();
            Fx.Sfx(Sounds.Has("D_LASCANNON") ? "D_LASCANNON" : "HEAVY_BOLTER_SHOT", characterBody);
            WarFx.Muzzle("LAS_MUZZLE", gameObject, "Muzzle", 1f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction, maxSpread = 0f, damage = LasDamage * damageStat, procCoefficient = LasProc, force = 300f,
                falloffModel = BulletAttack.FalloffModel.None, maxDistance = 60f, radius = 0.5f, stopperMask = LayerIndex.world.mask, isCrit = RollCrit(), muzzleName = "Muzzle",
                tracerEffectPrefab = WarFx.Get("LAS_BEAM"), hitEffectPrefab = WarFx.Get("LAS_HIT"),
            }.Fire();
        }
        const float Every = 1.2f, LasDamage = 2.4f, LasProc = 1f;
        public override void FixedUpdate() { base.FixedUpdate(); if (isAuthority && fixedAge >= Every / attackSpeedStat) outer.SetNextStateToMain(); }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>A Tarantula destroyed or out of time: it goes up on its mount.</summary>
    public class TarantulaDeath : GenericCharacterDeath
    {
        protected override bool shouldAutoDestroy => false;
        public override void OnEnter()
        {
            base.OnEnter();
            WarFx.Spawn("FRAG_BLAST", transform.position + Vector3.up * 0.6f, 2.2f);
            Sounds.Play("D_EXPLOSION", transform.position, null, 0.8f, true);
            DestroyModel();
        }
        public override void FixedUpdate() { base.FixedUpdate(); if (NetworkServer.active && fixedAge > 0.3f) EntityState.Destroy(gameObject); }
    }

    /// <summary>A turret's lifetime.</summary>
    public sealed class Expire : MonoBehaviour
    {
        public float At;
        void FixedUpdate() { if (NetworkServer.active && Time.time >= At) { var hc = GetComponent<HealthComponent>(); if (hc && hc.alive) hc.Suicide(); Destroy(this); } }
    }

    /// <summary>Servo-harness repair: count ticks on the most damaged machine or Terminator within range, its servo arms at work.</summary>
    public class HeroRepair : HeroState
    {
        HealthComponent patient; float next; int ticks;
        public override void OnEnter()
        {
            base.OnEnter();
            patient = Dow2Heroes.FindPatient(characterBody, Row != null ? Row.Radius : 30f);
            if (!Play("weaponskill", 0.9f, false)) Play("cast", 0.9f, false);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection *= 0.2f;
            int n = Row != null ? (int)Row.Count : 5;
            if (patient && patient.alive && ticks < n && fixedAge >= next)
            {
                next = fixedAge + (Row != null ? Row.Interval : 0.5f); ticks++;
                if (ticks == 1) Effect(Row?.Effect, patient.body.corePosition, 1.5f);
                if (NetworkServer.active) patient.Heal(patient.fullHealth * (Row != null ? Row.Damage : 0.45f) / n, default(ProcChainMask));
            }
            if ((fixedAge >= (Row != null ? Row.Duration : 2.5f) || !patient || !patient.alive) && isAuthority) outer.SetNextStateToMain();
        }
    }

    /// <summary>Brace (Avitus): sets up the heavy weapon (DoW II's set-up), rooted and firing harder until he tears down.</summary>
    public class HeroBrace : HeroState
    {
        float duration;
        public override void OnEnter()
        {
            base.OnEnter();
            duration = Row != null ? Row.Duration : 6f;
            Play("setup", 1.4f, false);
            if (Loadout) Loadout.Braced = true;
            Dow2Anim.Impact(characterBody, 0.6f);
        }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) { characterMotor.moveDirection = Vector3.zero; characterMotor.velocity = new Vector3(0f, characterMotor.velocity.y, 0f); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }
        public override void OnExit()
        {
            if (Loadout) Loadout.Braced = false;
            Play("teardown", 1.6f, false);
            base.OnExit();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }
}
