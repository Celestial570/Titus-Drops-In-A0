using System;
using System.Collections.Generic;
using HarmonyLib;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// What an enemy is heard to do (enemies sheet): its war cry as it arrives and now and then as it fights, the grunt and the swing of
    /// a strike, the blow as it lands, its pain and its death. A horde would drown everything out, so cries and pain take turns.
    /// Heard on every machine: it all follows from what each of them sees happen.
    /// </summary>
    public sealed class EnemyVoice : MonoBehaviour
    {
        static readonly Dictionary<GameObject, EnemyVoice> byBody = new Dictionary<GameObject, EnemyVoice>();
        static readonly List<float> musters = new List<float>();
        static float nextCry, nextChatter, nextPain, nextMob;
        /// <summary>The self-check: sounds asked for, by sheet row.</summary>
        public static readonly Dictionary<string, int> Heard = new Dictionary<string, int>();

        EnemiesRow row; CharacterBody body; GameObject key;
        float cryAt = -1f, painAt, strikeUntil, swingAt = -1f; bool dead, died;

        /// <param name="died">this one also plays the death (a Space Marine 2 enemy's own visual already does)</param>
        public static EnemyVoice On(GameObject go, EnemiesRow row, CharacterBody body, bool died)
        {
            if (!go || row == null || !body) return null;
            var v = go.GetComponent<EnemyVoice>() ?? go.AddComponent<EnemyVoice>();
            v.row = row; v.body = body; v.key = body.gameObject; v.died = died;
            byBody[v.key] = v;
            if (died) v.cryAt = Time.time + UnityEngine.Random.Range(0.1f, 0.7f);
            return v;
        }

        void OnDestroy() { if (key != null && byBody.TryGetValue(key, out var v) && v == this) byBody.Remove(key); }

        void Say(string id, float volume = 1f)
        {
            if (string.IsNullOrEmpty(id) || id == "none") return;
            Heard.TryGetValue(id, out int n); Heard[id] = n + 1;
            Sounds.Play(id, transform.position, transform, volume);
        }

        void Update()
        {
            if (dead) return;
            if (!body || (body.healthComponent && !body.healthComponent.alive))
            {
                // (a body taken away with its health left was not killed: the stage ended, or it was cleared)
                dead = true;
                if (died && body) Say(row.DeathSound);
                return;
            }
            if (cryAt >= 0f && Time.time >= cryAt) { cryAt = -1f; Arrive(); }
            if (swingAt >= 0f && Time.time >= swingAt) { swingAt = -1f; Say(row.SwingSound); }
        }

        void Arrive()
        {
            bool ork = row.Faction == "orks" && !row.IsChampion;
            if (ork)
            {
                // a mob of them arriving together raises the WAAAGH! as one
                musters.RemoveAll(t => Time.time - t > 4f || t > Time.time); musters.Add(Time.time);
                if (musters.Count >= 4 && Time.time >= nextMob) { nextMob = Time.time + 25f; nextCry = Time.time + 2.5f; Say("VX_WAAAGH_MOB"); return; }
            }
            if (!row.IsChampion && Time.time < nextCry) return;
            nextCry = Time.time + 1.6f;
            Say(row.SpawnSound);
        }

        /// <summary>It strikes: the grunt now, the swing just before the blow.</summary>
        public void Strike(float untilBlow)
        {
            strikeUntil = Time.time + untilBlow + 1.2f;
            swingAt = Time.time + Mathf.Max(0f, untilBlow - 0.16f);
            if (UnityEngine.Random.value < 0.7f) Say(row.GruntSound); else Chatter();
        }
        /// <summary>It fires or casts: now and then a word with it.</summary>
        public void Chatter()
        {
            if (Time.time < nextChatter) return;
            nextChatter = Time.time + UnityEngine.Random.Range(4f, 8f);
            Say(row.SpawnSound, 0.9f);
        }

        void Hurt(float part, bool crit)
        {
            if (dead || Time.time < painAt || Time.time < nextPain || (part < 0.03f && !crit)) return;
            painAt = Time.time + UnityEngine.Random.Range(1.2f, 2.4f); nextPain = Time.time + 0.18f;
            Say(row.HitSound);
        }

        static bool listening;
        /// <summary>Once: the game tells every machine of each wound dealt.</summary>
        public static void Listen()
        {
            if (listening) return; listening = true;
            GlobalEventManager.onClientDamageNotified += m =>
            {
                if (m == null || m.damage <= 0f || !m.victim) return;
                if (byBody.TryGetValue(m.victim, out var v) && v && v.body && v.body.healthComponent) v.Hurt(m.damage / Mathf.Max(1f, v.body.healthComponent.fullCombinedHealth), m.crit);
                if (m.attacker && byBody.TryGetValue(m.attacker, out var a) && a && Time.time < a.strikeUntil)
                {
                    a.strikeUntil = 0f;   // one blow, one sound, however many it strikes
                    a.Say(a.row.BlowSound);
                    var struck = m.victim.GetComponent<CharacterBody>();
                    if (struck) WarFx.Spawn(Armoured(struck) ? "ARMOUR_HIT" : "GORE_HIT", m.position, 0.9f, a.transform.position - m.position);
                }
            };
        }
        static readonly Dictionary<BodyIndex, bool> armoured = new Dictionary<BodyIndex, bool>();
        /// <summary>Whether a blow on this one strikes sparks: Titus and the other Space Marines, and machines.</summary>
        static bool Armoured(CharacterBody b)
        {
            if ((b.bodyFlags & CharacterBody.BodyFlags.Mechanical) != 0) return true;
            if (!armoured.TryGetValue(b.bodyIndex, out bool a))
            {
                string n = BodyCatalog.GetBodyName(b.bodyIndex) ?? "";
                armoured[b.bodyIndex] = a = n == "TitusBody" || n.StartsWith("SM2") || n.StartsWith("DOW2Hero") || n.StartsWith("Dow2");
            }
            return a;
        }
    }

    /// <summary>
    /// The base monster under one of our enemies stays silent: its cries, claws and footfalls belong to a Lemurian or a Golem. Every sound
    /// a monster makes goes through this one call, named after the monster; everything else (items, hits, the interface) is let through.
    /// </summary>
    [HarmonyPatch(typeof(Util), nameof(Util.PlaySound), typeof(string), typeof(GameObject))]
    static class BaseMonsterSoundPatch
    {
        static readonly string[] names = { "lemurian", "beetle", "golem", "_imp_", "imp_overlord", "titan", "vagrant", "jellyfish", "wisp", "footstep", "footlift", "_step" };
        static readonly Dictionary<string, bool> theirs = new Dictionary<string, bool>();
        public static readonly Dictionary<string, int> Silenced = new Dictionary<string, int>();

        static bool Prefix(string soundString, GameObject gameObject, ref uint __result)
        {
            if (string.IsNullOrEmpty(soundString) || !gameObject) return true;
            if (!theirs.TryGetValue(soundString, out bool t))
            {
                t = false;
                foreach (var n in names) if (soundString.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { t = true; break; }
                theirs[soundString] = t;
            }
            if (!t) return true;
            var body = gameObject.GetComponent<CharacterBody>();
            if (!body)
            {
                var cm = gameObject.GetComponentInParent<CharacterModel>();
                body = cm ? cm.body : null;
            }
            if (!body || (Tyranids.Of(body.bodyIndex) == null && !(Tread.Of(body) && soundString.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0))) return true;
            Silenced.TryGetValue(soundString, out int c); Silenced[soundString] = c + 1;
            __result = 0u;
            return false;
        }
    }
}
