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

    /// <summary>
    /// Titus's voice lines from SM2: on spotting an enemy and killing it (each enemy's own lines, enemies.spotVoice and killVoice),
    /// being hit, being close to death, the teleporter event, and going down.
    /// </summary>
    public static class Events
    {
        static float nextVoice, nextHurt, nextSpot, nextLow;
        static readonly System.Collections.Generic.Dictionary<string, float> nextOwn = new System.Collections.Generic.Dictionary<string, float>();

        public static void Hook()
        {
            DeathSeen.Seen += OnDeath;   // (the game's death event is the host's alone)
            GlobalEventManager.onClientDamageNotified += OnDamage;   // (the damage numbers' message: every machine gets it, the server event only the host)
            CharacterBody.onBodyStartGlobal += OnBodyStart;
            TeleporterInteraction.onTeleporterBeginChargingGlobal += _ => Rally(Sheets.Survivor[0].TeleporterVoice);
            TeleporterInteraction.onTeleporterChargedGlobal += _ => Rally(Sheets.Survivor[0].TeleporterDoneVoice);
            Run.onRunStartGlobal += _ => { nextVoice = nextHurt = nextSpot = nextLow = 0f; nextOwn.Clear(); };
        }

        static bool IsTitus(CharacterBody b) => b && Content.BodyIndex != BodyIndex.None && b.bodyIndex == Content.BodyIndex;
        static bool Local(CharacterBody b) => b && b.master && b.master.playerCharacterMasterController && b.master.playerCharacterMasterController.networkUser && b.master.playerCharacterMasterController.networkUser.isLocalPlayer;
        static CharacterBody Me => LocalUserManager.GetFirstLocalUser()?.cachedBody;

        /// <summary>One line at a time, each with a rest after it; true when it is said.</summary>
        static bool Say(string id, float cooldown)
        {
            if (string.IsNullOrEmpty(id) || id == "none" || !Plugin.CfgVoice.Value || Time.time < nextVoice) return false;
            float len = Sounds.Play(id);
            if (len <= 0f) return false;
            nextVoice = Time.time + Mathf.Max(cooldown, len + 0.5f);
            return true;
        }

        /// <summary>Lines shared by a whole army; the rest name one enemy, and are worth breaking the silence for.</summary>
        static bool Shared(string id) => id == "VO_SPOTTED_TYR" || id == "VO_SPOTTED_XENOS" || id == "VO_SPOTTED_CHS" || id == "VO_SPOTTED_DAEMON";

        static void Rally(string id)
        {
            var me = Me;
            if (!IsTitus(me) || !me.healthComponent || !me.healthComponent.alive) return;
            nextVoice = Mathf.Min(nextVoice, Time.time + 0.1f);
            if (Time.time >= nextVoice || Plugin.Instance == null) Say(id, 5f); else Plugin.Instance.StartCoroutine(Soon(id));
        }
        static System.Collections.IEnumerator Soon(string id) { yield return new WaitForSeconds(0.6f); Say(id, 5f); }

        static void OnBodyStart(CharacterBody b)
        {
            if (!b || !b.teamComponent || b.teamComponent.teamIndex != TeamIndex.Monster) return;
            string line = Tyranids.Of(b.bodyIndex)?.Row.SpotVoice;
            if (string.IsNullOrEmpty(line) || line == "none") return;
            if (Shared(line) ? Time.time < nextSpot : nextOwn.TryGetValue(line, out float t) && Time.time < t) return;
            var me = Me;
            if (!IsTitus(me) || (b.transform.position - me.transform.position).sqrMagnitude > 60f * 60f) return;
            if (!Say(line, 4f)) return;
            nextSpot = Time.time + 40f;
            nextOwn[line] = Time.time + 75f;
        }

        static void OnDeath(CharacterBody victim, CharacterBody attacker)
        {
            if (IsTitus(victim) && Local(victim)) { nextVoice = 0; Say(Sheets.Survivor[0].DeathVoice, 2f); return; }
            if (!IsTitus(attacker) || !Local(attacker)) return;
            var row = Tyranids.Of(victim.bodyIndex)?.Row;
            if (row == null) return;
            // a champion's fall is always marked; the rank and file now and then
            if (UnityEngine.Random.value < (row.IsChampion ? 1f : 0.35f)) Say(row.KillVoice, 6f);
        }

        static void OnDamage(DamageDealtMessage m)
        {
            if (m == null || !m.victim || Time.time < nextHurt) return;
            var b = m.victim.GetComponent<CharacterBody>();
            if (!IsTitus(b) || !Local(b) || !b.healthComponent || !b.healthComponent.alive) return;
            if (Time.time >= nextLow && b.healthComponent.combinedHealthFraction < 0.25f && Say(Sheets.Survivor[0].LowVoice, 4f)) { nextLow = Time.time + 45f; nextHurt = Time.time + 5f; return; }
            if (m.damage < b.healthComponent.fullCombinedHealth * 0.08f) return;
            nextHurt = Time.time + 5f;
            Say(Sheets.Survivor[0].HurtVoice, 3f);
        }
    }
}
