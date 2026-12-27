using System.Collections.Generic;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;

namespace TitusDropsIn
{
    /// <summary>
    /// Shadows in a crowd. Every unit is made of many pieces (plates, pouches, guns), and each threw its own shadow: in a full war that alone was a
    /// third of a frame. While few are about nothing changes. In a crowd the nearest keep every piece's shadow, the rest throw it by their big
    /// pieces (the same outline on the ground), and those far off throw none.
    /// </summary>
    static class Shade
    {
        const int Crowd = 18, Whole = 8;
        const float Far = 45f, Big = 0.45f;
        sealed class Unit { public CharacterModel Model; public CharacterBody Body; public int State = 2; public bool[] Main; public float At; }
        static readonly Dictionary<CharacterBody, Unit> units = new Dictionary<CharacterBody, Unit>();
        static readonly List<Unit> near = new List<Unit>();
        static readonly List<CharacterBody> gone = new List<CharacterBody>();
        static float next;
        /// <summary>For the self-check: units throwing whole, plain and no shadows.</summary>
        public static int Full, Plain, None;

        public static void Tick()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.35f;
            var cam = Camera.main; if (!cam) return;
            Vector3 eye = cam.transform.position;
            near.Clear(); gone.Clear();
            foreach (var b in units.Keys) if (!b) gone.Add(b);
            foreach (var b in gone) units.Remove(b);
            foreach (var b in CharacterBody.readOnlyInstancesList)
            {
                if (!b || !b.modelLocator || !b.modelLocator.modelTransform) continue;
                if (!units.TryGetValue(b, out var u)) units[b] = u = new Unit { Body = b, Model = b.modelLocator.modelTransform.GetComponent<CharacterModel>() };
                if (!u.Model || !(Tread.Of(b) || Tyranids.Of(b.bodyIndex) != null)) continue;
                Pieces(u);
                // (the bigger it is, the farther its shadow is seen)
                u.At = (b.corePosition - eye).magnitude / Mathf.Clamp(b.radius, 0.7f, 4f) - (b.isPlayerControlled ? 1000f : 0f);
                near.Add(u);
            }
            bool crowd = near.Count > Crowd;
            if (crowd) near.Sort((x, y) => x.At.CompareTo(y.At));
            Full = Plain = None = 0;
            for (int i = 0; i < near.Count; i++)
            {
                int state = !crowd || i < Whole ? 2 : near[i].At < Far ? 1 : 0;
                if (state == 2) Full++; else if (state == 1) Plain++; else None++;
                Set(near[i], state);
            }
        }

        static void Pieces(Unit u)
        {
            if (u.Main != null && u.Main.Length == u.Model.baseRendererInfos.Length) return;
            // new, or its pieces have changed (an armour choice, a weapon)
            var infos = u.Model.baseRendererInfos; u.Main = new bool[infos.Length]; u.State = 2;
            float most = 0f; var size = new float[infos.Length];
            for (int i = 0; i < infos.Length; i++)
            {
                var r = infos[i].renderer; if (!r) continue;
                var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>() ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (r is SkinnedMeshRenderer k) k.skinnedMotionVectors = false;      // (kept for a blur the game does not use on them, at twice the skinning)
                size[i] = mesh ? mesh.bounds.size.magnitude : 0f; most = Mathf.Max(most, size[i]);
            }
            for (int i = 0; i < size.Length; i++) u.Main[i] = size[i] >= most * Big;
        }

        static void Set(Unit u, int state)
        {
            if (u.State == state) return;
            u.State = state;
            var infos = u.Model.baseRendererInfos;
            for (int i = 0; i < infos.Length && i < u.Main.Length; i++)
            {
                var mode = state == 2 || (state == 1 && u.Main[i]) ? ShadowCastingMode.On : ShadowCastingMode.Off;
                infos[i].defaultShadowCastingMode = mode;       // (the game puts this one back whenever it redraws the model)
                var r = infos[i].renderer; if (!r) continue;
                r.shadowCastingMode = mode;
                if (r is SkinnedMeshRenderer s) s.quality = state == 0 ? SkinQuality.Bone2 : SkinQuality.Auto;      // (far off, two bones to a point are as good as four)
            }
        }
    }
}
