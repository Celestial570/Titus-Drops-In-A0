using RoR2;
using RoR2.ContentManagement;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// What a commander's presence does to the brothers around him (Gabriel Angelos's aura, Diomedes's rally): the same bonus as the
    /// Warbanner item gives (+30% attack speed and movement speed), as a buff of the mod's own with the Chapter's mark. The Warbanner's
    /// yellow ring round each of them belongs to the item.
    /// </summary>
    public static class Rally
    {
        public static BuffDef Presence;
        const string Emblem = "textures/ui/chapters_icons/chapter_blood_ravens";

        public static void Build(ContentPack pack)
        {
            Presence = ScriptableObject.CreateInstance<BuffDef>();
            (Presence as ScriptableObject).name = "TitusInspiringPresence";
            Presence.canStack = false; Presence.isDebuff = false; Presence.buffColor = Color.white;
            var tile = Icons.EmblemTile(Emblem, new Color(0.5f, 0.09f, 0.08f), 0.8f);
            if (tile) Presence.iconSprite = Sprite.Create(tile, new Rect(0, 0, tile.width, tile.height), new Vector2(0.5f, 0.5f));
            pack.buffDefs.Add(new[] { Presence });
        }

        /// <summary>After the game has added up a body's stats: the bonus, unless a Warbanner already gives it.</summary>
        public static void Stats(CharacterBody b, System.Action<CharacterBody, float> setAttackSpeed, System.Action<CharacterBody, float> setMove)
        {
            if (!Presence || !b || !b.HasBuff(Presence) || b.HasBuff(RoR2Content.Buffs.Warbanner)) return;
            setAttackSpeed(b, b.attackSpeed + b.baseAttackSpeed * 0.3f);
            setMove(b, b.moveSpeed + b.baseMoveSpeed * 0.3f * (b.isSprinting ? b.sprintingSpeedMultiplier : 1f));
        }
    }
}
