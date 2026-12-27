using System.Collections.Generic;
using EntityStates;
using HarmonyLib;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The base monster's own skeleton, hidden under an enemy of ours. Its attacks are timed by it (the curves that open its hit boxes), so it has to
    /// run, though it is never drawn; but only while it does something. Walking or standing, its animators rest: with a late run's crowd they cost
    /// as much as the enemies' own thinking.
    /// </summary>
    public sealed class HiddenRig : MonoBehaviour
    {
        static readonly Dictionary<EntityStateMachine, HiddenRig> byMachine = new Dictionary<EntityStateMachine, HiddenRig>();
        /// <summary>For the self-check: how many there are, and how many of them run now.</summary>
        public static int Count, Running;
        Animator[] animators; EntityStateMachine[] machines; HealthComponent health;
        bool awake = true; float look;

        public static void On(GameObject model, IEnumerable<Animator> of)
        {
            foreach (var a in of) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            model.AddComponent<HiddenRig>();
        }

        void Start()
        {
            var cm = GetComponent<CharacterModel>();
            var body = cm ? cm.body : null;
            if (!body) { enabled = false; return; }
            health = body.healthComponent;
            machines = body.GetComponents<EntityStateMachine>();
            var list = new List<Animator>();
            foreach (var a in GetComponentsInChildren<Animator>(true)) if (a.cullingMode == AnimatorCullingMode.AlwaysAnimate) list.Add(a);
            animators = list.ToArray();
            foreach (var m in machines) byMachine[m] = this;
            Count++; Running++;
            look = Time.time + 1f + Random.value * 0.3f;
        }

        void OnDestroy()
        {
            if (machines == null) return;
            foreach (var m in machines) if (byMachine.TryGetValue(m, out var r) && r == this) byMachine.Remove(m);
            Count--; if (awake) Running--;
        }

        void Update()
        {
            if (!awake || Time.time < look) return;
            look = Time.time + 0.3f;
            if (!health || !health.alive) return;      // (its fall plays on)
            foreach (var m in machines) if (m && !m.IsInMainState()) return;
            Set(false);
        }

        void Set(bool on)
        {
            if (awake == on) return;
            awake = on; Running += on ? 1 : -1;
            foreach (var a in animators) if (a) a.cullingMode = on ? AnimatorCullingMode.AlwaysAnimate : AnimatorCullingMode.CullCompletely;
        }

        /// <summary>Before a state begins: it asks its animator how long the move is, so that has to run by then.</summary>
        [HarmonyPatch(typeof(EntityStateMachine), nameof(EntityStateMachine.SetState))]
        static class WakePatch
        {
            static void Prefix(EntityStateMachine __instance, EntityState newState)
            {
                if (!byMachine.TryGetValue(__instance, out var rig) || !rig) return;
                if (newState == null || newState.GetType() == __instance.mainStateType.stateType) return;
                rig.look = Time.time + 0.3f;
                rig.Set(true);
            }
        }
    }
}
