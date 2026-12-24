using EntityStates;
using RoR2;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn.Dow2States
{
    /// <summary>
    /// A Terminator's melee strike timed by his animation: the blow lands on the clip's impact frame (Dow2Animator.HitTime, the
    /// eased wind-up keeps it exact), the swing hands back a recovery after it, presses within the window chain the combo.
    /// </summary>
    public abstract class TermMelee : BaseSkillState
    {
        protected abstract string[] Keys { get; }
        protected abstract float[] Damage { get; }          // damage coefficients per step
        protected virtual float Range => 4.2f;
        protected virtual float Arc => 70f;
        protected virtual float Recovery => 0.4f;           // seconds after the blow before he can act again (at attack speed 1)
        protected virtual float Force => 2200f;
        protected virtual float ComboWindow => 2f;
        protected virtual float MoveScale => 0.3f;
        protected virtual DamageType TypeFor(bool last) => DamageType.Generic;
        protected virtual string SoundFor(bool last) => last ? "FIST_POWER" : "FIST_PUNCH_1";
        protected virtual void OnStrike(bool last, Vector3 core, Vector3 fwd) { }
        protected int step; float duration, hitAt; bool hit;
        protected bool Last => step == Keys.Length - 1;

        public override void OnEnter()
        {
            base.OnEnter();
            var hook = Fx.Hook(characterBody);
            if (hook && Keys.Length > 1) { step = Time.time - hook.FistTime < ComboWindow ? (hook.FistStep + 1) % Keys.Length : 0; hook.FistStep = step; hook.FistTime = Time.time + 10f; }
            float speed = attackSpeedStat;
            string key = Keys[step];
            duration = Dow2Anim.Length(key, speed, 1.4f / speed);
            hitAt = Dow2Anim.HitTime(key, speed, 0.5f / speed);
            if (hitAt <= 0f || hitAt >= duration) hitAt = duration * 0.45f;
            duration = Mathf.Min(duration, hitAt + Recovery / speed);
            StartAimMode(duration + 0.5f);
            Dow2Anim.Play(characterBody, key, speed, false);
            OnBegin();
        }

        protected virtual void OnBegin() { }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection *= MoveScale;
            if (!hit && fixedAge >= hitAt) { hit = true; Strike(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        void Strike()
        {
            bool last = Last;
            Fx.Sfx(SoundFor(last), characterBody);
            Vector3 fwd = GetAimRay().direction; fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : transform.forward;
            Vector3 core = characterBody ? characterBody.corePosition : transform.position;
            var hook = Fx.Hook(characterBody);
            if (hook) hook.FistTime = Time.time;
            OnStrike(last, core, fwd);
            if (!NetworkServer.active) return;
            States.Melee.Hit(characterBody, core, fwd, Range, Arc, Damage[Mathf.Min(step, Damage.Length - 1)] * damageStat, 1f, RollCrit(), TypeFor(last), Force);
        }

        protected void Blast(Vector3 at, float radius, float coefficient, float force)
        {
            if (!NetworkServer.active) return;
            new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = radius,
                baseDamage = coefficient * damageStat, procCoefficient = 0.8f, crit = RollCrit(), baseForce = force, bonusForce = Vector3.up * force * 0.4f,
                falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s, damageColorIndex = DamageColorIndex.Default,
                attackerFiltering = AttackerFiltering.NeverHitSelf,
            }.Fire();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => hit ? InterruptPriority.Skill : InterruptPriority.PrioritySkill;
    }

    /// <summary>The Assault Terminator's thunder hammer: an overhead blow and a sweep, each stunning, each a slow terrible arc.</summary>
    public class HammerCombo : TermMelee
    {
        protected override string[] Keys => new[] { "hammer1", "hammer2" };
        protected override float[] Damage => new[] { 6f, 6.5f };
        protected override float Range => 4.8f;
        protected override float Arc => 85f;
        protected override float Recovery => 0.55f;
        protected override float Force => 3000f;
        protected override DamageType TypeFor(bool last) => DamageType.Stun1s;
        protected override string SoundFor(bool last) => "HAMMER_SLAM";
        protected override void OnStrike(bool last, Vector3 core, Vector3 fwd) => Footwork.Shake(core + fwd * 2f, 0.6f, 18f, 0.25f);
    }

    /// <summary>The thunder hammer brought down two-handed from a leap: a stunning shockwave all around the strike.</summary>
    public class HammerSlam : TermMelee
    {
        protected override string[] Keys => new[] { "hammer_slam" };
        protected override float[] Damage => new[] { 4f };
        protected override float Range => 5f;
        protected override float Recovery => 0.7f;
        protected override float MoveScale => 0.1f;
        protected override DamageType TypeFor(bool last) => DamageType.Stun1s;
        protected override string SoundFor(bool last) => "HAMMER_SLAM";
        protected override void OnStrike(bool last, Vector3 core, Vector3 fwd)
        {
            Vector3 at = characterBody.footPosition + fwd * 2.5f;
            var fx = Fx.Get("RoR2/Base/Mage/OmniImpactVFXLightningMage.prefab");
            if (fx) EffectManager.SpawnEffect(fx, new EffectData { origin = at, scale = 8f }, false);
            Footwork.Shake(at, 2f, 35f, 0.5f);
            Blast(at, 8f, 8f, 2600f);
        }
    }

    /// <summary>The storm shield raised and driven forward: a stunning bash, and the shield held up (armour) for a few seconds.</summary>
    public class ShieldBash : TermMelee
    {
        protected override string[] Keys => new[] { "shield_bash" };
        protected override float[] Damage => new[] { 3f };
        protected override float Range => 4f;
        protected override float Recovery => 0.35f;
        protected override float Force => 3500f;
        protected override DamageType TypeFor(bool last) => DamageType.Stun1s;
        protected override string SoundFor(bool last) => "SLAM_IMPACT";
        protected override void OnBegin() { if (NetworkServer.active) characterBody.AddTimedBuff(RoR2Content.Buffs.ArmorBoost, 4f); }
    }

    /// <summary>Lightning claws: two quick rakes and a double thrust that leaves its victims bleeding. Fast, short recoveries.</summary>
    public class ClawCombo : TermMelee
    {
        protected override string[] Keys => new[] { "claw1", "claw2", "claw3" };
        protected override float[] Damage => new[] { 2.4f, 2.4f, 5f };
        protected override float Range => 4f;
        protected override float Recovery => 0.25f;
        protected override float Force => 900f;
        protected override float ComboWindow => 1.6f;
        protected override float MoveScale => 0.5f;
        protected override DamageType TypeFor(bool last) => last ? DamageType.BleedOnHit : DamageType.Generic;
        protected override string SoundFor(bool last) => last ? "FIST_POWER" : "FIST_PUNCH_2";
    }

    /// <summary>Both claws driven up under a foe's guard: a heavy rending blow that throws it.</summary>
    public class ClawUppercut : TermMelee
    {
        protected override string[] Keys => new[] { "claw_uppercut" };
        protected override float[] Damage => new[] { 9f };
        protected override float Range => 4.5f;
        protected override float Recovery => 0.5f;
        protected override float Force => 3200f;
        protected override DamageType TypeFor(bool last) => DamageType.BleedOnHit;
    }

    /// <summary>The heavy weapon Terminator's power fist: the same blows, from the heavy-weapon stance.</summary>
    public class HeavyFist : PowerFistSmash
    {
        protected override string[] Keys => new[] { "hmelee1", "hmelee2", "hmelee3" };
    }

    /// <summary>The assault cannon carried as his gun: short bursts, the barrels spun up for each.</summary>
    public class CannonBurst : AssaultCannon
    {
        protected override int Rounds => 10;
        protected override float SpinUp => 0.3f;
    }
}
