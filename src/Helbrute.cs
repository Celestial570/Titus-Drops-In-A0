using System;
using System.Collections.Generic;
using System.Linq;
using EntityStates;
using RoR2;
using RoR2.CharacterAI;
using RoR2.ContentManagement;
using RoR2.Projectile;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// The Helbrute, a Chaos Dreadnought: SM2's own model, plasma cannon and animations (enemies sheet HELBRUTE, a Champion of the
    /// Thousand Sons' warband, and marked bossPool so it is a teleporter boss on any stage while no faction artifact is on) with three
    /// skills of its own: the hammer smash, the hammer swipe and the plasma cannon, each from the SM2 node that does it.
    /// </summary>
    public static class Helbrute
    {
        public static Tyranids.Built Built;
        public static string Error, MuzzleNote = "";
        public static Dictionary<string, SkillDef> Skills = new Dictionary<string, SkillDef>();
        public static readonly Dictionary<string, int> Used = new Dictionary<string, int>();

        public static void Build(ContentPack pack)
        {
            Built = Tyranids.Of("HELBRUTE");
            if (Built == null) { Error = "the HELBRUTE row was not built"; return; }
            var body = Built.Body.GetComponent<CharacterBody>();
            body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage | CharacterBody.BodyFlags.Mechanical;
            Skills = OwnSkills.Install(pack, Built.Body, "TitusHelbrute", new (string, Type, float, InterruptPriority)?[]
            {
                ("Swipe", typeof(States.HelbruteSwipe), 3f, InterruptPriority.Skill),
                ("Smash", typeof(States.HelbruteSmash), 7f, InterruptPriority.Skill),
                null,
                ("Plasma", typeof(States.HelbrutePlasma), 6f, InterruptPriority.Skill),
            });
            MuzzleNote = OwnSkills.Muzzles(Built.Body, ("HelbruteCannon", "tipR"), ("HelbruteHammer", "hammer_dmg"));

            // a boss's AI: its own drivers in place of the Golem's
            var m = Built.Master;
            foreach (var d in m.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
            var T = AISkillDriver.TargetType.CurrentEnemy;
            OwnSkills.Driver(m, "Smash", SkillSlot.Secondary, 0f, 8f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold);
            OwnSkills.Driver(m, "Swipe", SkillSlot.Primary, 0f, 7f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Hold);
            OwnSkills.Driver(m, "Plasma", SkillSlot.Special, 12f, 90f, T, AISkillDriver.MovementType.Stop, AISkillDriver.ButtonPressType.Hold, los: true);
            OwnSkills.Driver(m, "Chase", SkillSlot.None, 0f, float.PositiveInfinity, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            Plugin.Log.LogInfo($"Helbrute ready: skills {string.Join(", ", Skills.Keys)}, muzzles {MuzzleNote}");
        }

        public static bool Is(CharacterBody b) => b && Built != null && b.bodyIndex != BodyIndex.None && BodyCatalog.FindBodyIndex(Built.Body) == b.bodyIndex;
    }
}

namespace TitusDropsIn.States
{
    /// <summary>The Helbrute's overhead hammer smash: the hammer's head hits the ground in front and the ground bursts around it.</summary>
    public sealed class HelbruteSmash : OwnSkillBase
    {
        protected override Dictionary<string, int> UseCounts => Helbrute.Used;
        public static Vector3 LastStrike; bool struck;
        public override void OnEnter() { duration = 2.5f; base.OnEnter(); Sounds.Play("HELBRUTE_SCREAM", null, transform, 1f, true); }
        public override void FixedUpdate()
        {
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!struck && fixedAge >= 0.85f)   // SM2's hammer meets the ground 1.57 s into its smash (sheet: started at 0.6 s, sped to land here)
            {
                struck = true;
                var h = Node("hammer_dmg");
                Vector3 at = h ? h.position : characterBody.footPosition + characterDirection.forward * 4f;
                if (Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out var g, 6f, LayerIndex.world.mask)) at = g.point;
                LastStrike = at;
                Sounds.Play("HELBRUTE_SMASH", at, null, 1f, true);
                Blast(at, 8f, 5f, 3000f, DamageType.Stun1s);
            }
            base.FixedUpdate();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>The Helbrute's sideways hammer swipe: the hammer's arc in front, knocking everything it meets aside.</summary>
    public sealed class HelbruteSwipe : OwnSkillBase
    {
        protected override Dictionary<string, int> UseCounts => Helbrute.Used;
        public static Vector3 LastStrike; bool struck;
        public override void OnEnter() { duration = 1.9f; base.OnEnter(); }
        public override void FixedUpdate()
        {
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!struck && fixedAge >= 0.7f)   // the swing's fastest point, 1.33 s into SM2's left horizontal
            {
                struck = true;
                var h = Node("hammer_dmg");
                Vector3 at = h ? h.position : characterBody.corePosition + characterDirection.forward * 3.5f;
                LastStrike = at;
                Blast(at, 5f, 3f, 2400f, DamageType.Generic);
            }
            base.FixedUpdate();
        }
    }

    /// <summary>The Helbrute's plasma cannon: a charged shot from the cannon's own tip that bursts where it hits.</summary>
    public sealed class HelbrutePlasma : OwnSkillBase
    {
        protected override Dictionary<string, int> UseCounts => Helbrute.Used;
        public static Vector3 LastShotFrom; public static int Shots; bool fired;
        public override void OnEnter() { duration = 2.4f; base.OnEnter(); }
        public override void FixedUpdate()
        {
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!fired && fixedAge >= 1.1f)   // SM2's heavy shot goes off 2.2 s into its clip (sheet: started at 0.9 s)
            {
                fired = true; Shots++;
                var tip = Node("tipR"); Vector3 o = tip.position;
                LastShotFrom = o;
                Sounds.Play("HELBRUTE_PLASMA", o, null, 1f, true);
                if (Projectiles.Of("HELBRUTE", "main") == null) WarFx.Muzzle("PLASMA_MUZZLE", gameObject, "HelbruteCannon", 1.8f);
                if (!Plasma) Plasma = (Projectiles.Of("HELBRUTE", "main") ?? Projectiles.Of("ALLY", "plasma_cannon"))?.Shot;
                if (isAuthority && Plasma)
                    ProjectileManager.instance.FireProjectile(new FireProjectileInfo
                    {
                        projectilePrefab = Plasma, position = o, rotation = Util.QuaternionSafeLookRotation(Aim(o)), owner = gameObject,
                        damage = damageStat * 5f, force = 1500f, crit = RollCrit(), speedOverride = 70f,
                    });
            }
            base.FixedUpdate();
        }
    }
}
