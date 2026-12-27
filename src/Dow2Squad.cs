using System;
using System.Collections.Generic;
using System.Linq;
using EntityStates;
using RoR2;
using RoR2.CharacterAI;
using RoR2.ContentManagement;
using RoR2.Navigation;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// The Terminator squad: four Blood Ravens of the First Company, each in DoW II's own wargear for his role, each told apart by
    /// his trim (the squad's markings) and his weapons:
    /// - Brother-Sergeant: storm bolter and power fist, gold trim, the Blood Ravens banner on his back;
    /// - the heavy weapon: assault cannon and power fist (DoW II's Brother-Captain Lucanus' kit), brass trim, the heavy-weapon stance;
    /// - the Assault Terminator: thunder hammer and storm shield (DoW II's sm_terminator_assault; the ornate "epic" hammer), iron trim;
    /// - the claw Terminator: a pair of lightning claws (DoW II arms claws in the power-fist stance), gunmetal trim, darker red.
    /// Each is bought at the Vox Relay (src/Shop.cs) and teleports in.
    /// </summary>
    public static class Dow2Squad
    {
        const string W = "art/race_marine/troops_wargear/";
        static readonly string Armour = W + "armour/terminator_armour_common/terminator_armour_common.model", Head = W + "heads/terminator/terminator_head.model";
        static readonly string Bolter = W + "weapons_ranged/storm_bolter/storm_bolter.model", Fist = W + "weapons_melee/terminator_powerfist/terminator_powerfist.model";
        static readonly string Cannon = W + "weapons_ranged/assault_cannon_terminator/assault_cannon_terminator.model";
        static readonly string Hammer = W + "weapons_melee/thunder_hammer_epic/thunder_hammer_epic.model";   // the hammer and the storm shield, one wargear piece
        static readonly string Claws = W + "weapons_melee/terminator_lightning_claws/terminator_lightning_claws_common.model";
        static readonly string Banner = W + "accessories/bloodravens_banner_hammer/bloodravens_banner_hammer.model";

        static Dow2Unit.TeamColours Trim(Color trim, Color? primary = null) => new Dow2Unit.TeamColours
        { Primary = primary ?? Dow2Unit.BloodRavens.Primary, Secondary = Dow2Unit.BloodRavens.Secondary, Trim = trim };

        /// <summary>One squad kit: its wargear, look, stance and skills; Body and Master are built from it.</summary>
        public sealed class Kit
        {
            public string Id, Name, Subtitle, Profile, Main; public string[] Wargear; public Dow2Unit.TeamColours Colours;
            public Type Primary, Secondary, Utility, Special;
            public string PrimaryName, SecondaryName, UtilityName, SpecialName, PrimaryIcon, SecondaryIcon, UtilityIcon, SpecialIcon;
            public float SecondaryCooldown, SpecialCooldown;
            public Action<GameObject> Drivers;
            public GameObject Body, Master;
        }

        public static readonly Kit[] Kits =
        {
            new Kit { Id = "SERGEANT", Name = "Terminator Sergeant", Subtitle = "Blood Ravens First Company", Profile = "terminator",
                Wargear = new[] { Armour, Head, Bolter, Fist, Banner }, Main = Bolter, Colours = Trim(new Color(0.83f, 0.62f, 0.22f)),
                Primary = typeof(Dow2States.FireStormBolter), PrimaryName = "Storm Bolter", PrimaryIcon = "sm_wp1_storm_bolter_default.dds",
                Secondary = typeof(Dow2States.PowerFistSmash), SecondaryName = "Power Fist", SecondaryIcon = "sm_wp2_powerfist_common.dds", SecondaryCooldown = 1.6f,
                Utility = typeof(Dow2States.TeleportStrike), UtilityName = "Teleport Strike", UtilityIcon = "sm_com_teleport_terminator_pack_default.dds",
                Drivers = m => Dow2Terminator.DriversFor(m, "sergeant") },
            new Kit { Id = "HEAVY", Name = "Terminator (Assault Cannon)", Subtitle = "Blood Ravens First Company", Profile = "terminator_heavy",
                Wargear = new[] { Armour, Head, Cannon, Fist }, Main = Cannon, Colours = Trim(new Color(0.71f, 0.55f, 0.32f)),
                Primary = typeof(Dow2States.CannonBurst), PrimaryName = "Assault Cannon Burst", PrimaryIcon = "sm_wp1_assault_cannon_default.dds",
                Secondary = typeof(Dow2States.HeavyFist), SecondaryName = "Power Fist", SecondaryIcon = "sm_wp2_powerfist_common.dds", SecondaryCooldown = 1.8f,
                Utility = typeof(Dow2States.TeleportStrike), UtilityName = "Teleport Strike", UtilityIcon = "sm_com_teleport_terminator_pack_default.dds",
                Special = typeof(Dow2States.AssaultCannon), SpecialName = "Sustained Fire", SpecialIcon = "sm_wp1_assault_cannon_default.dds", SpecialCooldown = 10f,
                Drivers = m => Dow2Terminator.DriversFor(m, "heavy") },
            new Kit { Id = "ASSAULT", Name = "Assault Terminator", Subtitle = "Thunder Hammer and Storm Shield", Profile = "terminator_hammer",
                Wargear = new[] { Armour, Head, Hammer }, Colours = Trim(new Color(0.24f, 0.24f, 0.26f)),
                Primary = typeof(Dow2States.HammerCombo), PrimaryName = "Thunder Hammer", PrimaryIcon = "sm_wp2_thunder_hammer_and_storm_shield_default.dds",
                Secondary = typeof(Dow2States.HammerSlam), SecondaryName = "Thunderous Slam", SecondaryIcon = "sm_wp2_thunder_hammer_and_storm_shield_default.dds", SecondaryCooldown = 8f,
                Utility = typeof(Dow2States.TeleportStrike), UtilityName = "Teleport Strike", UtilityIcon = "sm_com_teleport_terminator_pack_default.dds",
                Special = typeof(Dow2States.ShieldBash), SpecialName = "Storm Shield", SpecialIcon = "sm_wp2_thunder_hammer_and_storm_shield_default.dds", SpecialCooldown = 12f,
                Drivers = m => Dow2Terminator.DriversFor(m, "hammer") },
            new Kit { Id = "CLAWS", Name = "Terminator (Lightning Claws)", Subtitle = "Blood Ravens First Company", Profile = "terminator_claws",
                Wargear = new[] { Armour, Head, Claws }, Colours = Trim(new Color(0.45f, 0.47f, 0.52f), new Color(0.38f, 0.03f, 0.03f)),
                Primary = typeof(Dow2States.ClawCombo), PrimaryName = "Lightning Claws", PrimaryIcon = "terminator_lightning_claw_common.dds",
                Secondary = typeof(Dow2States.ClawUppercut), SecondaryName = "Rending Uppercut", SecondaryIcon = "terminator_lightning_claw_epic.dds", SecondaryCooldown = 6f,
                Utility = typeof(Dow2States.TeleportStrike), UtilityName = "Teleport Strike", UtilityIcon = "sm_com_teleport_terminator_pack_default.dds",
                Drivers = m => Dow2Terminator.DriversFor(m, "claws") },
        };

        public static bool Ready { get; private set; }
        public static int Landed;   // test counter

        // ---------------------------------------------------------------- building
        public static void Build(ContentPack pack, GameObject srcBody)
        {
            var srcMaster = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Commando/CommandoMonsterMaster.prefab").WaitForCompletion();
            int built = 0;
            foreach (var k in Kits)
            {
                try
                {
                    var tmpl = Dow2Unit.BuildTerminator(Prefabs.Holder, 1024, k.Wargear, k.Main, null, k.Colours, k.Profile);
                    tmpl.name = "DOW2Squad" + k.Id;
                    var rig = tmpl.GetComponent<Dow2Rig>();
                    float scale = Dow2Terminator.Height / Mathf.Max(1f, rig.Height);

                    k.Body = Prefabs.Clone(srcBody, "Dow2Squad" + k.Id + "Body", true);
                    var body = k.Body.GetComponent<CharacterBody>();
                    body.baseNameToken = Tokens.Add("DOW2_SQUAD_" + k.Id + "_NAME", k.Name);
                    body.subtitleNameToken = Tokens.Add("DOW2_SQUAD_" + k.Id + "_SUBTITLE", k.Subtitle);
                    body.bodyColor = Dow2Terminator.BodyColor;
                    body.baseMaxHealth = Dow2Terminator.BaseMaxHealth; body.levelMaxHealth = Dow2Terminator.LevelMaxHealth;
                    body.baseRegen = Dow2Terminator.BaseRegen; body.levelRegen = Dow2Terminator.LevelRegen;
                    body.baseDamage = Dow2Terminator.BaseDamage; body.levelDamage = Dow2Terminator.LevelDamage;
                    body.baseArmor = Dow2Terminator.BaseArmor + (k.Id == "ASSAULT" ? 20f : 0f);   // the storm shield
                    body.baseMoveSpeed = Dow2Terminator.BaseMoveSpeed; body.baseAcceleration = Dow2Terminator.BaseAcceleration;
                    body.sprintingSpeedMultiplier = 1f; body.baseJumpPower = Dow2Terminator.BaseJumpPower; body.baseJumpCount = 1;
                    body.portraitIcon = Dow2Terminator.Portrait("ui/textures/space_marines/icon_wargear/" + (k.Id == "SERGEANT" ? k.SecondaryIcon : k.PrimaryIcon)) ?? Icons.Portrait(Dow2Terminator.BodyColor);
                    var motor = k.Body.GetComponent<CharacterMotor>(); if (motor) motor.mass = Dow2Terminator.Mass;
                    var model = k.Body.GetComponent<ModelLocator>().modelTransform;
                    Dow2Terminator.Attach(model, scale, true, tmpl, "DOW2_SQUAD_" + k.Id + "_SKIN", k.Name);
                    Dow2Terminator.SizeHurtBox(model, k.Body.GetComponent<HealthComponent>());

                    var loc = k.Body.GetComponent<SkillLocator>();
                    const string ui = "ui/textures/space_marines/icon_wargear/";
                    string fam = "Dow2Squad" + k.Id;
                    Dow2Terminator.Skill(pack, loc.primary, "primary", k.Id + "_PRIMARY", k.PrimaryName, k.PrimaryName, k.Primary, "Weapon", 0f, InterruptPriority.Any, ui + k.PrimaryIcon, 35f, fam);
                    Dow2Terminator.Skill(pack, loc.secondary, "secondary", k.Id + "_SECONDARY", k.SecondaryName, k.SecondaryName, k.Secondary, "Weapon", k.SecondaryCooldown, InterruptPriority.Skill, ui + k.SecondaryIcon, -30f, fam);
                    Dow2Terminator.Skill(pack, loc.utility, "utility", k.Id + "_UTILITY", k.UtilityName, k.UtilityName, k.Utility, "Body", 9f, InterruptPriority.PrioritySkill, ui + k.UtilityIcon, 0f, fam);
                    if (k.Special != null)
                        Dow2Terminator.Skill(pack, loc.special, "special", k.Id + "_SPECIAL", k.SpecialName, k.SpecialName, k.Special, "Weapon", k.SpecialCooldown, InterruptPriority.PrioritySkill, ui + k.SpecialIcon, 35f, fam);
                    else
                        Dow2Terminator.Skill(pack, loc.special, "special", k.Id + "_SPECIAL", k.SecondaryName, k.SecondaryName, k.Secondary, "Weapon", k.SecondaryCooldown * 2f, InterruptPriority.PrioritySkill, ui + k.SecondaryIcon, 35f, fam);
                    pack.bodyPrefabs.Add(new[] { k.Body });

                    k.Master = Prefabs.Clone(srcMaster, "Dow2Squad" + k.Id + "Master", true);
                    k.Master.GetComponent<CharacterMaster>().bodyPrefab = k.Body;
                    foreach (var d in k.Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
                    k.Drivers(k.Master);
                    if (!k.Master.GetComponent<AIOwnership>()) k.Master.AddComponent<AIOwnership>();
                    var ai = k.Master.GetComponent<BaseAI>();
                    if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
                    k.Master.AddComponent<SquadLeash>();
                    pack.masterPrefabs.Add(new[] { k.Master });

                    AllyRegistry.Register(new AllyRegistry.Character
                    {
                        Id = "TERMINATOR_" + k.Id, Name = k.Name, Group = "Terminators", Master = () => k.Master,
                        Slots = AllyRegistry.SlotsOf(k.Body),
                        Arrive = (leader, spot, me) => Teleport(leader, me, spot),   // a Terminator teleports in (the shop calls him again each stage)
                    });
                    built++;
                }
                catch (Exception e) { Plugin.Log.LogError("Terminator squad kit " + k.Id + ": " + e); k.Body = k.Master = null; }
            }
            Ready = built > 0;
            Plugin.Log.LogInfo($"Terminator squad: {built}/{Kits.Length} kits built ({string.Join(", ", Kits.Where(k => k.Body).Select(k => k.Id))})");
        }

        // ---------------------------------------------------------------- the arrival
        /// <summary>
        /// A Terminator teleports in at a spot (the Vox Relay's call, or beside his player on a new stage): a flash where he appears,
        /// then he lands with his full weight.
        /// </summary>
        public static bool Teleport(CharacterBody leader, AllyRegistry.Character ch, Vector3 spot)
        {
            if (!NetworkServer.active || !leader || !leader.master || ch == null || !Plugin.Instance) return false;
            Vector3 p = AllyRegistry.Ground(spot, leader);
            WarFx.Spawn("TELEPORT", p + Vector3.up, 1.3f, default(Vector3), true);
            var m = AllyRegistry.Summon(ch, leader, p);
            if (!m) return false;
            Landed++;
            Cue.Play("SLAM_IMPACT", p); Cue.Play("D_TELEPORT", p);
            Plugin.Instance.StartCoroutine(Dow2Terminator.LandLater(m));
            return true;
        }
    }
}
