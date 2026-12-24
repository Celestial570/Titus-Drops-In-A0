using System;
using System.Linq;
using HarmonyLib;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>A character going down, seen on every machine (each one runs this as its health reaches nothing), with whoever hit it last.</summary>
    [HarmonyPatch(typeof(CharacterDeathBehavior), nameof(CharacterDeathBehavior.OnDeath))]
    public static class DeathSeen
    {
        public static event Action<CharacterBody, CharacterBody> Seen;
        static void Postfix(CharacterDeathBehavior __instance)
        {
            var hc = __instance ? __instance.GetComponent<HealthComponent>() : null;
            if (!hc || !hc.body) return;
            try { Seen?.Invoke(hc.body, hc.lastHitAttacker ? hc.lastHitAttacker.GetComponent<CharacterBody>() : null); }
            catch (Exception e) { Plugin.Log.LogWarning("A death's voice line: " + e.Message); }
        }
    }

    /// <summary>Titus's voice lines from SM2: on spotting Tyranids, killing them, being hit and going down.</summary>
    public static class Events
    {
        static float nextVoice, nextHurt, nextSpot;

        public static void Hook()
        {
            DeathSeen.Seen += OnDeath;   // (the game's death event is the host's alone)
            GlobalEventManager.onClientDamageNotified += OnDamage;   // (the damage numbers' message: every machine gets it, the server event only the host)
            CharacterBody.onBodyStartGlobal += OnBodyStart;
        }

        static bool IsTitus(CharacterBody b) => b && Content.BodyIndex != BodyIndex.None && b.bodyIndex == Content.BodyIndex;
        static bool Local(CharacterBody b) => b && b.master && b.master.playerCharacterMasterController && b.master.playerCharacterMasterController.networkUser && b.master.playerCharacterMasterController.networkUser.isLocalPlayer;

        static void Say(string id, float cooldown)
        {
            if (!Plugin.CfgVoice.Value || Time.time < nextVoice) return;
            float len = Sounds.Play(id);
            if (len > 0f) nextVoice = Time.time + Mathf.Max(cooldown, len + 0.5f);
        }

        static void OnBodyStart(CharacterBody b)
        {
            if (!b || Time.time < nextSpot || Tyranids.Of(b.bodyIndex)?.Row.Faction != "tyranids") return;
            var me = LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if (!IsTitus(me)) return;
            if ((b.transform.position - me.transform.position).sqrMagnitude > 60f * 60f) return;
            nextSpot = Time.time + 40f;
            Say(Sheets.Survivor[0].SpawnVoice, 4f);
        }

        static void OnDeath(CharacterBody victim, CharacterBody attacker)
        {
            if (IsTitus(victim) && Local(victim)) { nextVoice = 0; Say(Sheets.Survivor[0].DeathVoice, 2f); return; }
            if (IsTitus(attacker) && Local(attacker) && Tyranids.Of(victim.bodyIndex)?.Row.Faction == "tyranids" && UnityEngine.Random.value < 0.35f)
                Say(Sheets.Survivor[0].KillVoice, 6f);
        }

        static void OnDamage(DamageDealtMessage m)
        {
            if (m == null || !m.victim || Time.time < nextHurt) return;
            var b = m.victim.GetComponent<CharacterBody>();
            if (!IsTitus(b) || !Local(b) || !b.healthComponent || m.damage < b.healthComponent.fullCombinedHealth * 0.08f) return;
            nextHurt = Time.time + 5f;
            Say(Sheets.Survivor[0].HurtVoice, 3f);
        }
    }
}
