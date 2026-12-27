using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RoR2;
using RoR2.UI;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// Each skin's legion passive (sheets/legions.json): stat changes on Titus's body, damage changes on his hits and the hits he
    /// takes, an on-hit DoT, melee lifesteal and what a Combat Roll gives. Only Titus bodies are touched.
    /// </summary>
    public static class Legion
    {
        static readonly Action<CharacterBody, float> setDamage = Setter("damage"), setArmor = Setter("armor"), setMove = Setter("moveSpeed"),
            setAttackSpeed = Setter("attackSpeed"), setCrit = Setter("crit");
        static Action<CharacterBody, float> Setter(string prop) =>
            AccessTools.MethodDelegate<Action<CharacterBody, float>>(AccessTools.PropertySetter(typeof(CharacterBody), prop));

        // bodies whose next hit is a Raven Guard roll strike, until this time
        static readonly Dictionary<CharacterBody, float> rollStrike = new Dictionary<CharacterBody, float>();
        /// <summary>Test mode: every on-hit DoT rolls as if lucky.</summary>
        public static bool ForceProc;
        /// <summary>Test mode: how often each effect fired, and what the stats did on the last recalculation.</summary>
        public static readonly Dictionary<string, int> Fired = new Dictionary<string, int>();
        public static string LastStats = "";
        public static (string id, float d0, float d1, float a0, float a1, float m0, float m1, float s0, float s1, float c0, float c1) Last;
        public static float Healed;
        static void Count(string what) { Fired.TryGetValue(what, out int n); Fired[what] = n + 1; }

        public static void Init(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(CharacterBody), nameof(CharacterBody.RecalculateStats)), postfix: new HarmonyMethod(typeof(Legion), nameof(StatsPostfix)));
            h.Patch(AccessTools.Method(typeof(HealthComponent), nameof(HealthComponent.TakeDamage)), prefix: new HarmonyMethod(typeof(Legion), nameof(TakeDamagePrefix)));
            var row = AccessTools.Inner(typeof(LoadoutPanelController), "Row");
            var add = row != null ? AccessTools.Method(row, "AddButton") : null;
            if (add != null) h.Patch(add, prefix: new HarmonyMethod(typeof(Legion), nameof(SkinTooltipPrefix)));
            else Plugin.Log.LogWarning("legions: Loadout skin tooltips not found");
            GlobalEventManager.onServerDamageDealt += OnDamageDealt;
            foreach (var r in Sheets.Legions)
            {
                Tokens.Add(DescToken(r.Id), $"<style=cIsUtility>{r.Name}</style>\n{r.Description}");
                Tokens.Add("TITUS_LEGION_" + r.Id + "_NAME", r.Name);
            }
        }

        public static string DescToken(string id) => "TITUS_LEGION_" + id + "_DESC";

        /// <summary>The legion of the skin the body wears (the model's skin as drawn; the Loadout's before the model has one).</summary>
        public static LegionsRow Of(CharacterBody body)
        {
            if (!body) return null;
            if (body.bodyIndex != Content.BodyIndex)
            {
                // Gadriel and Chairon: Ultramarines, their own fixed look
                if (Allies.Of(body) == null) return null;
                return Sheets.Legions.FirstOrDefault(r => r.Id == "DEFAULT");
            }
            int k = -1;
            var msc = body.modelLocator && body.modelLocator.modelTransform ? body.modelLocator.modelTransform.GetComponent<ModelSkinController>() : null;
            if (msc) k = msc.currentSkinIndex;
            if (k < 0) k = (int)body.skinIndex;
            string id = k <= 0 || k > Skins.Titus.Length ? "DEFAULT" : Skins.Titus[k - 1].Id;
            return Sheets.Legions.FirstOrDefault(r => r.Id == id);
        }

        static void StatsPostfix(CharacterBody __instance)
        {
            Rally.Stats(__instance, setAttackSpeed, setMove);
            var l = Of(__instance);
            if (l == null) return;
            float d0 = __instance.damage, a0 = __instance.armor, m0 = __instance.moveSpeed, s0 = __instance.attackSpeed, c0 = __instance.crit;
            setDamage(__instance, d0 * l.DamageMul);
            setArmor(__instance, a0 + l.ArmorAdd);
            setMove(__instance, m0 * l.MoveMul);
            setAttackSpeed(__instance, s0 * l.AttackSpeedMul);
            setCrit(__instance, c0 + l.CritAdd);
            var sl = __instance.skillLocator;
            if (sl && Math.Abs(l.CooldownMul - 1f) > 1e-4f)
                foreach (var s in new[] { sl.primary, sl.secondary, sl.utility, sl.special })
                    if (s) s.cooldownScale *= l.CooldownMul;
            Last = (l.Id, d0, __instance.damage, a0, __instance.armor, m0, __instance.moveSpeed, s0, __instance.attackSpeed, c0, __instance.crit);
            LastStats = $"{l.Id}: damage {d0:0.0}->{__instance.damage:0.0}, armor {a0:0}->{__instance.armor:0}, move {m0:0.00}->{__instance.moveSpeed:0.00}, " +
                $"attack speed {s0:0.00}->{__instance.attackSpeed:0.00}, crit {c0:0}->{__instance.crit:0}, cooldown x{(sl && sl.special ? sl.special.cooldownScale : 1f):0.00}";
        }

        static void TakeDamagePrefix(HealthComponent __instance, DamageInfo damageInfo)
        {
            if (damageInfo == null || damageInfo.rejected) return;
            // the hit Titus takes
            var victim = Of(__instance.body);
            if (victim != null && victim.DamageTakenMul != 1f) { damageInfo.damage *= victim.DamageTakenMul; Count("damageTaken"); }
            // the hit Titus deals
            var attacker = damageInfo.attacker ? damageInfo.attacker.GetComponent<CharacterBody>() : null;
            var l = Of(attacker);
            if (l == null || damageInfo.dotIndex != DotController.DotIndex.None) return;
            if (l.WoundedMul != 1f && __instance.combinedHealthFraction < 0.5f) { damageInfo.damage *= l.WoundedMul; Count("wounded"); }
            if (rollStrike.TryGetValue(attacker, out float until))
            {
                rollStrike.Remove(attacker);
                if (Time.time <= until) { damageInfo.damage *= l.RollStrikeMul; Count("rollStrike"); }
            }
        }

        static void OnDamageDealt(DamageReport report)
        {
            var l = Of(report?.attackerBody);
            if (l == null || l.OnHitDot == "none" || !report.victim || report.damageInfo.dotIndex != DotController.DotIndex.None) return;
            if (!Enum.TryParse(l.OnHitDot, out DotController.DotIndex dot)) return;
            float chance = l.DotChance * report.damageInfo.procCoefficient;
            if (chance <= 0f || (!ForceProc && !Util.CheckRoll(chance, report.attackerMaster))) return;
            DotController.InflictDot(report.victim.gameObject, report.attacker, dot, l.DotDuration, 1f, null);
            Count("dot " + l.OnHitDot);
        }

        /// <summary>Melee (src/States.cs Melee.Hit): the legion's melee multiplier.</summary>
        public static float MeleeMul(CharacterBody attacker) { var l = Of(attacker); return l != null ? l.MeleeMul : 1f; }

        /// <summary>Melee: heals the attacker for the legion's share of the damage dealt.</summary>
        public static void AfterMelee(CharacterBody attacker, float damageDealt)
        {
            var l = Of(attacker);
            if (l == null || l.Lifesteal <= 0f || !attacker.healthComponent || damageDealt <= 0f) return;
            float amount = damageDealt * l.Lifesteal;
            attacker.healthComponent.Heal(amount, default(ProcChainMask));
            Healed += amount; Count("lifesteal");
        }

        /// <summary>Combat Roll: the legion's cloak and roll strike.</summary>
        public static void OnRoll(CharacterBody body)
        {
            var l = Of(body);
            if (l == null || !NetworkServer.active) return;
            if (l.RollCloak > 0f) { body.AddTimedBuff(RoR2Content.Buffs.Cloak, l.RollCloak); body.AddTimedBuff(RoR2Content.Buffs.CloakSpeed, l.RollCloak); Count("rollCloak"); }
            if (l.RollStrikeMul == 1f) return;
            foreach (var gone in rollStrike.Keys.Where(k => !k).ToList()) rollStrike.Remove(gone);   // (bodies of earlier stages)
            rollStrike[body] = Time.time + 4f;
        }

        /// <summary>Execution: the legion's armour multiplier.</summary>
        public static float BarrierMul(CharacterBody body) { var l = Of(body); return l != null ? l.ExecutionBarrierMul : 1f; }

        /// <summary>The Loadout's skin tooltips: RoR2 shows a skin's name only; Titus's show the skin's legion passive under it.</summary>
        static void SkinTooltipPrefix(string titleToken, ref string bodyToken)
        {
            if (titleToken == null || !titleToken.StartsWith("TITUS_SKIN_") || !titleToken.EndsWith("_NAME") || !string.IsNullOrEmpty(bodyToken)) return;
            string id = titleToken.Substring("TITUS_SKIN_".Length, titleToken.Length - "TITUS_SKIN_".Length - "_NAME".Length);
            if (Sheets.Legions.Any(r => r.Id == id)) bodyToken = DescToken(id);
        }
    }
}
