using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    /// The Dawn of War II Terminator (src/Dow2Unit.cs builds him from the player's DoW II): a survivor in the lobby beside Titus (his
    /// AI master is there for the game's own uses of one, as the Artifact of Vengeance; the allied Terminators are Dow2Squad's).
    /// Body: a copy of the game's Commando (as Titus's), its model hidden, the DoW II model riding it, one hurtbox sized to the
    /// Terminator. Kit: storm bolter bursts, power fist, teleport strike, assault cannon.
    /// Animation: Dow2Animator (src/Dow2Animator.cs), reached by reflection (Dow2Anim) so this builds without it.
    /// Optional: without Dawn of War II installed nothing here is registered.
    /// </summary>
    public static class Dow2Terminator
    {
        // --- tuning (the Terminator: slow, very tough, heavy hitting; no sprint, no roll)
        public const float Height = 2.5f;              // in-game standing height in metres (Titus is 2.15)
        public const float BaseMaxHealth = 230f, LevelMaxHealth = 69f, BaseRegen = 1.5f, LevelRegen = 0.3f;
        public const float BaseDamage = 13f, LevelDamage = 2.6f, BaseArmor = 40f, BaseMoveSpeed = 5.6f, BaseAcceleration = 40f;
        public const float BaseJumpPower = 12f, Mass = 400f;
        public static readonly Color BodyColor = new Color(0.62f, 0.06f, 0.05f);   // Blood Ravens red

        public static GameObject Template, Body, Display, Master;
        public static SurvivorDef Survivor;
        public static BodyIndex Index = BodyIndex.None;
        public static string Error;
        public static readonly Dictionary<string, SkillDef> Skills = new Dictionary<string, SkillDef>();

        const string UiWargear = "ui/textures/space_marines/icon_wargear/";

        public static bool Is(CharacterBody b) => b && Index != BodyIndex.None && b.bodyIndex == Index;

        // ---------------------------------------------------------------- building (content load)
        public static void Build(ContentPack pack, GameObject srcBody, GameObject srcDisplay)
        {
            var t0 = DateTime.Now;
            if (!Dow2Files.EnsureIndexed()) { Error = Dow2Files.Error ?? "Dawn of War II was not found"; Plugin.Log.LogInfo("Terminator not built: " + Error + " (optional)"); return; }
            Template = Dow2Unit.BuildTerminator(Prefabs.Holder, 1024);
            var rep = Dow2Unit.LastReport;
            var rigT = Template.GetComponent<Dow2Rig>();
            float scale = Height / Mathf.Max(1f, rigT.Height);

            // --- body
            Body = Prefabs.Clone(srcBody, "Dow2TerminatorBody", true);
            var body = Body.GetComponent<CharacterBody>();
            body.baseNameToken = Tokens.Add("DOW2_TERMINATOR_NAME", "Terminator");
            body.subtitleNameToken = Tokens.Add("DOW2_TERMINATOR_SUBTITLE", "Blood Ravens First Company");
            body.bodyColor = BodyColor;
            body.baseMaxHealth = BaseMaxHealth; body.levelMaxHealth = LevelMaxHealth;
            body.baseRegen = BaseRegen; body.levelRegen = LevelRegen;
            body.baseDamage = BaseDamage; body.levelDamage = LevelDamage;
            body.baseArmor = BaseArmor; body.baseMoveSpeed = BaseMoveSpeed; body.baseAcceleration = BaseAcceleration;
            body.sprintingSpeedMultiplier = 1f;         // Terminators do not run
            body.baseJumpPower = BaseJumpPower; body.baseJumpCount = 1;
            body.portraitIcon = Portrait() ?? Icons.Portrait(BodyColor);
            var motor = Body.GetComponent<CharacterMotor>();
            if (motor) motor.mass = Mass;               // barely moved by knockback
            SetCamera(Body, -13.5f, 1.3f);
            var model = Body.GetComponent<ModelLocator>().modelTransform;
            Attach(model, scale, true);
            SizeHurtBox(model, Body.GetComponent<HealthComponent>());

            // --- display (character select)
            Display = Prefabs.Clone(srcDisplay, "Dow2TerminatorDisplay", false);
            var dm = Display.GetComponentInChildren<CharacterModel>(true);
            Attach(dm ? dm.transform : Display.transform, scale, false);

            // --- skills
            var loc = Body.GetComponent<SkillLocator>();
            loc.passiveSkill = new SkillLocator.PassiveSkill
            {
                enabled = true,
                skillNameToken = Tokens.Add("DOW2_TERMINATOR_PASSIVE_NAME", "Tactical Dreadnought Armour"),
                skillDescriptionToken = Tokens.Add("DOW2_TERMINATOR_PASSIVE_DESC", "Terminator plate: <style=cIsHealing>high armour</style>, and so heavy that blows barely move him. He cannot sprint."),
                icon = Logo("PASSIVE", UiWargear + "sm_arm_terminator_armour_common.dds", 0f),
            };
            Skill(pack, loc.primary, "primary", "STORM_BOLTER", "Storm Bolter", "Fire a <style=cIsDamage>3-round twin burst</style> for <style=cIsDamage>6x75% damage</style>.",
                typeof(Dow2States.FireStormBolter), "Weapon", 0f, InterruptPriority.Any, UiWargear + "sm_wp1_storm_bolter_default.dds", 35f);
            Skill(pack, loc.secondary, "secondary", "POWER_FIST", "Power Fist", "<style=cIsDamage>Stunning</style>. Punch for <style=cIsDamage>450% damage</style>; every third blow is an overhead smash for <style=cIsDamage>900%</style> and a shockwave.",
                typeof(Dow2States.PowerFistSmash), "Weapon", 1.6f, InterruptPriority.Skill, UiWargear + "sm_wp2_powerfist_common.dds", -30f);
            Skill(pack, loc.utility, "utility", "TELEPORT", "Teleport Strike", "<style=cIsUtility>Teleport</style> up to 35 m where you aim and land with a <style=cIsDamage>stunning</style> blast for <style=cIsDamage>400% damage</style>.",
                typeof(Dow2States.TeleportStrike), "Body", 9f, InterruptPriority.PrioritySkill, UiWargear + "sm_com_teleport_terminator_pack_default.dds", 0f);
            Skill(pack, loc.special, "special", "ASSAULT_CANNON", "Assault Cannon", "Spin up the assault cannon and fire <style=cIsDamage>30 rounds</style> for <style=cIsDamage>90% damage</style> each. You walk slowly while it fires.",
                typeof(Dow2States.AssaultCannon), "Weapon", 12f, InterruptPriority.PrioritySkill, UiWargear + "sm_wp1_assault_cannon_default.dds", 35f);
            pack.bodyPrefabs.Add(new[] { Body });

            // --- survivor
            Survivor = ScriptableObject.CreateInstance<SurvivorDef>();
            (Survivor as ScriptableObject).name = "Dow2Terminator";
            Survivor.cachedName = "Dow2Terminator";
            Survivor.bodyPrefab = Body;
            Survivor.displayPrefab = Display;
            Survivor.displayNameToken = "DOW2_TERMINATOR_NAME";
            Survivor.descriptionToken = Tokens.Add("DOW2_TERMINATOR_DESCRIPTION", "A veteran of the Blood Ravens' First Company in Tactical Dreadnought Armour, from Dawn of War II. Slow and nearly unstoppable: storm bolter at range, power fist up close, and a teleport homer's jump into the thick of it.");
            Survivor.outroFlavorToken = Tokens.Add("DOW2_TERMINATOR_OUTRO", "..and so he left, the planet cleansed.");
            Survivor.mainEndingEscapeFailureFlavorToken = Tokens.Add("DOW2_TERMINATOR_OUTRO_FAIL", "..and so he stood, until the last.");
            Survivor.primaryColor = BodyColor;
            Survivor.desiredSortPosition = Sheets.Survivor[0].SortPosition + 1f;
            Survivor.hidden = false;
            pack.survivorDefs.Add(new[] { Survivor });
            BodyCatalog.availability.CallWhenAvailable(() => Index = BodyCatalog.FindBodyIndex(Body));

            // --- the AI Terminator who drops in
            var srcMaster = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Commando/CommandoMonsterMaster.prefab").WaitForCompletion();
            Master = Prefabs.Clone(srcMaster, "Dow2TerminatorMaster", true);
            Master.GetComponent<CharacterMaster>().bodyPrefab = Body;
            foreach (var d in Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
            Drivers(Master);
            if (!Master.GetComponent<AIOwnership>()) Master.AddComponent<AIOwnership>();
            var ai = Master.GetComponent<BaseAI>();
            if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
            Master.AddComponent<SquadLeash>();
            pack.masterPrefabs.Add(new[] { Master });

            // --- the Terminator squad the Vox Relay calls (four loadouts)
            try { Dow2Squad.Build(pack, srcBody); }
            catch (Exception e) { Plugin.Log.LogError("Terminator squad not built (the single Terminator drops in instead): " + e); }

            Plugin.Log.LogInfo($"Terminator built from Dawn of War II in {(DateTime.Now - t0).TotalSeconds:0.0}s: {rep}; scale {scale:0.000}" +
                (rep.Missing.Count > 0 ? "; notes: " + string.Join("; ", rep.Missing.Take(4)) : ""));
        }

        static readonly HashSet<Type> registeredStates = new HashSet<Type>();
        internal static void Skill(ContentPack pack, GenericSkill slot, string slotName, string id, string name, string desc, Type state, string machine, float cooldown,
            InterruptPriority interrupt, string icon, float tilt, string family = "Dow2Terminator")
        {
            var def = ScriptableObject.CreateInstance<SkillDef>();
            def.skillName = "DOW2_TERMINATOR_" + id;
            (def as ScriptableObject).name = def.skillName;
            def.skillNameToken = Tokens.Add(def.skillName + "_NAME", name);
            def.skillDescriptionToken = Tokens.Add(def.skillName + "_DESC", desc);
            def.keywordTokens = Array.Empty<string>();
            def.icon = Logo(id, icon, tilt);
            def.activationStateMachineName = machine;
            def.activationState = new SerializableEntityStateType(state);
            def.interruptPriority = interrupt;
            def.baseRechargeInterval = cooldown;
            def.baseMaxStock = 1; def.rechargeStock = 1; def.requiredStock = 1;
            def.stockToConsume = slotName == "primary" ? 0 : 1;
            def.isCombatSkill = true;
            def.canceledFromSprinting = false; def.cancelSprintingOnActivation = true;
            def.mustKeyPress = slotName == "utility";
            def.beginSkillCooldownOnSkillEnd = slotName == "special";
            def.fullRestockOnAssign = true;
            pack.skillDefs.Add(new[] { def });
            if (registeredStates.Add(state)) pack.entityStateTypes.Add(new[] { state });   // (a state shared by several kits is registered once)
            Skills[id] = def;
            var fam = ScriptableObject.CreateInstance<SkillFamily>();
            (fam as ScriptableObject).name = family + slotName + "Family";
            fam.variants = new[] { new SkillFamily.Variant { skillDef = def, viewableNode = new ViewablesCatalog.Node(def.skillNameToken, false, null) } };
            pack.skillFamilies.Add(new[] { fam });
            typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(slot, fam);
        }

        /// <summary>A skill logo: the DoW II wargear icon on the mod's heraldic tile (Icons.Emblem), else a plain tile.</summary>
        internal static Sprite Logo(string id, string uiPath, float tilt)
        {
            Texture2D tex = null;
            try { var px = Dow2Unit.UiPixels(uiPath, out int w, out int h); tex = Icons.Emblem(BodyColor, px, w, h, tilt, 0.86f); Icons.Made.Add(("dow2 " + id, tex)); }
            catch (Exception e) { Plugin.Log.LogWarning("Terminator icon " + id + ": " + e.Message); }
            if (!tex) return Icons.Skill(new Vector3(BodyColor.r, BodyColor.g, BodyColor.b));
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        /// <summary>DoW II's own Terminator squad icon as the portrait (its rows run top first, Unity's bottom first).</summary>
        internal static Texture2D Portrait()
        {
            try
            {
                var px = Dow2Unit.UiPixels("ui/textures/space_marines/icon_squads/sm_terminator.dds", out int w, out int h);
                var flipped = new Color32[px.Length];
                for (int y = 0; y < h; y++) Array.Copy(px, y * w, flipped, (h - 1 - y) * w, w);
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Dow2TerminatorPortrait" };
                tex.SetPixels32(flipped); tex.Apply(false, false);
                return tex;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Terminator portrait: " + e.Message); return null; }
        }

        /// <summary>The DoW II Terminator on a game model: its Commando model hidden, the muzzles, renderers and one skin set.</summary>
        internal static void Attach(Transform model, float scale, bool isBody, GameObject template = null, string skinToken = "DOW2_TERMINATOR_SKIN_DEFAULT", string skinName = "Blood Ravens")
        {
            template = template ? template : Template;
            var holder = new GameObject("DOW2Models").transform;
            holder.SetParent(model, false);
            Vector3 ls = model.lossyScale;
            holder.localScale = new Vector3(scale / ls.x, scale / ls.y, scale / ls.z);
            var go = UnityEngine.Object.Instantiate(template, holder);
            go.name = "DOW2Terminator";
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(-1f, 1f, 1f);   // (Dow2Unit: undoes the importers' X mirror)
            go.SetActive(true);
            go.AddComponent<Dow2UnitHook>().IsDisplay = !isBody;
            var rig = go.GetComponent<Dow2Rig>();
            Content.HideOriginal(model, holder);

            // bolts, tracers and flashes leave from the storm bolter's muzzle (and the assault cannon's)
            var cl = model.GetComponent<ChildLocator>() ?? model.gameObject.AddComponent<ChildLocator>();
            var pairsField = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var pairs = (pairsField?.GetValue(cl) as ChildLocator.NameTransformPair[]) ?? Array.Empty<ChildLocator.NameTransformPair>();
            var muzzle = rig.Muzzle ? rig.Muzzle : go.transform;
            for (int i = 0; i < pairs.Length; i++)
                if (pairs[i].name == "MuzzleRight" || pairs[i].name == "MuzzleLeft" || pairs[i].name == "MuzzleCenter") pairs[i].transform = muzzle;
            pairs = pairs.Concat(new[]
            {
                new ChildLocator.NameTransformPair { name = Dow2States.FireStormBolter.MuzzleName, transform = muzzle },
                new ChildLocator.NameTransformPair { name = Dow2States.AssaultCannon.MuzzleName, transform = rig.AltMuzzle ? rig.AltMuzzle : muzzle },
            }).ToArray();
            pairsField?.SetValue(cl, pairs);

            var infos = rig.Renderers.Where(r => r).Select(r => new CharacterModel.RendererInfo
            { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, ignoreOverlays = false }).ToArray();
            var cm = model.GetComponent<CharacterModel>();
            if (cm)
            {
                cm.baseRendererInfos = infos;
                cm.itemDisplayRuleSet = ScriptableObject.CreateInstance<ItemDisplayRuleSet>();
                cm.baseLightInfos = Array.Empty<CharacterModel.LightInfo>();
            }
            // one skin: the game copies its renderers onto the model as it spawns (the Commando's own skins would bring his model back)
            var skin = model.GetComponent<ModelSkinController>() ?? model.gameObject.AddComponent<ModelSkinController>();
            var prm = ScriptableObject.CreateInstance<SkinDefParams>();
            prm.name = template.name + "SkinParams" + (isBody ? "" : "Display");
            prm.rendererInfos = infos;
            prm.gameObjectActivations = new[] { new SkinDefParams.GameObjectActivation { gameObject = go, shouldActivate = true } };
            var def = ScriptableObject.CreateInstance<SkinDef>();
            def.name = "skin" + template.name + (isBody ? "" : "Display");
            def.nameToken = Tokens.Add(skinToken, skinName);
            def.rootObject = model.gameObject;
            def.skinDefParams = prm;
            def.skinDefParamsAddress = new AssetReferenceT<SkinDefParams>("");
            def.baseSkins = Array.Empty<SkinDef>();
            def.icon = Icons.SkinIcon(BodyColor, Sheets.Survivor[0].Insignia);
            skin.skins = new[] { def };
        }

        /// <summary>The Commando's hurtboxes (on his hidden bones, sized for him) give way to one capsule the Terminator's size.</summary>
        internal static void SizeHurtBox(Transform model, HealthComponent hc)
        {
            var group = model.GetComponent<HurtBoxGroup>();
            if (!group) return;
            int layer = LayerIndex.entityPrecise.intVal;
            if (group.hurtBoxes != null)
                foreach (var old in group.hurtBoxes)
                {
                    if (!old) continue;
                    layer = old.gameObject.layer;
                    var col = old.GetComponent<Collider>();
                    UnityEngine.Object.DestroyImmediate(old);
                    if (col) UnityEngine.Object.DestroyImmediate(col);
                }
            Vector3 ls = model.lossyScale;
            var go = new GameObject("Dow2TerminatorHurtBox") { layer = layer };
            go.transform.SetParent(model, false);
            var cap = go.AddComponent<CapsuleCollider>();
            cap.direction = 1;
            cap.height = Height / ls.y; cap.radius = 0.8f / ls.x; cap.center = new Vector3(0f, Height * 0.5f / ls.y, 0f);
            var hb = go.AddComponent<HurtBox>();
            hb.healthComponent = hc; hb.isBullseye = true; hb.damageModifier = HurtBox.DamageModifier.Normal;
            hb.hurtBoxGroup = group; hb.indexInGroup = 0;
            group.hurtBoxes = new[] { hb };
            group.mainHurtBox = hb;
            group.bullseyeCount = 1;
        }

        internal static void SetCamera(GameObject body, float distance, float height)
        {
            var ctp = body.GetComponent<CameraTargetParams>();
            if (!ctp || !ctp.cameraParams) return;
            var p = UnityEngine.Object.Instantiate(ctp.cameraParams);
            p.name = "ccpDow2Terminator";
            var v = p.data.idealLocalCameraPos;
            v.value = new Vector3(0f, height, distance);
            p.data.idealLocalCameraPos = v;
            ctp.cameraParams = p;
        }

        /// <summary>The AI's choices, first match wins: back to the leader when far off, the fist up close, a teleport strike onto a
        /// distant enemy, the assault cannon, the storm bolter, else follow.</summary>
        static void Drivers(GameObject m)
        {
            AISkillDriver D(string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target, AISkillDriver.MovementType move,
                AISkillDriver.AimType aim, AISkillDriver.ButtonPressType press, bool los = false)
            {
                var d = m.AddComponent<AISkillDriver>();
                d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
                d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move; d.aimType = aim;
                d.buttonPressType = press; d.selectionRequiresTargetLoS = los; d.activationRequiresTargetLoS = los;
                return d;
            }
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            D("ReturnToLeader", SkillSlot.None, 30f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain)
                .resetCurrentEnemyOnNextDriverSelection = true;
            D("Fist", SkillSlot.Secondary, 0f, 4.5f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.TapContinuous, los: true);
            var tp = D("TeleportStrike", SkillSlot.Utility, 14f, 34f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold, los: true);
            tp.noRepeat = true; tp.activationRequiresAimConfirmation = true;
            D("AssaultCannon", SkillSlot.Special, 0f, 35f, T, AISkillDriver.MovementType.StrafeMovetarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold, los: true)
                .activationRequiresAimConfirmation = true;
            D("StormBolter", SkillSlot.Primary, 0f, 50f, T, AISkillDriver.MovementType.StrafeMovetarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold, los: true)
                .activationRequiresAimConfirmation = true;
            D("ChaseEnemy", SkillSlot.None, 0f, 40f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Abstain);
            D("FollowLeader", SkillSlot.None, 8f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain);
            D("IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain);
        }

        /// <summary>
        /// The squad kits' AI (first match wins, as Drivers). bolter: as the single Terminator. heavy: holds back and fires, the
        /// sustained burst whenever it is ready, the fist only for what reaches him. hammer: closes in; the shield bash when he
        /// is hurt and something is on him, the slam into a crowd, the hammer otherwise. claws: closes in fast and rakes, the
        /// uppercut when ready. Every kit teleports onto a distant enemy and comes back to its leader when far off.
        /// </summary>
        internal static void DriversFor(GameObject m, string kind)
        {
            AISkillDriver D(string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target, AISkillDriver.MovementType move,
                AISkillDriver.ButtonPressType press, bool los = true)
            {
                var d = m.AddComponent<AISkillDriver>();
                d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
                d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move;
                d.aimType = target == AISkillDriver.TargetType.CurrentLeader ? AISkillDriver.AimType.MoveDirection : AISkillDriver.AimType.AtCurrentEnemy;
                d.buttonPressType = press; d.selectionRequiresTargetLoS = los && slot != SkillSlot.None; d.activationRequiresTargetLoS = los && slot != SkillSlot.None;
                return d;
            }
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            var Chase = AISkillDriver.MovementType.ChaseMoveTarget; var Strafe = AISkillDriver.MovementType.StrafeMovetarget;
            var Tap = AISkillDriver.ButtonPressType.TapContinuous; var Hold = AISkillDriver.ButtonPressType.Hold; var None = AISkillDriver.ButtonPressType.Abstain;
            D("ReturnToLeader", SkillSlot.None, 30f, float.PositiveInfinity, L, Chase, None).resetCurrentEnemyOnNextDriverSelection = true;
            switch (kind)
            {
                case "sergeant":   // storm bolter, and the power fist in both his secondary and (a heavier blow, slower to return) his special
                    D("HeavyFist", SkillSlot.Special, 0f, 4.5f, T, Chase, Tap);
                    D("Fist", SkillSlot.Secondary, 0f, 4.5f, T, Chase, Tap);
                    D("StormBolter", SkillSlot.Primary, 0f, 50f, T, Strafe, Hold).activationRequiresAimConfirmation = true;
                    break;
                case "heavy":
                    D("Fist", SkillSlot.Secondary, 0f, 4f, T, Chase, Tap);
                    D("SustainedFire", SkillSlot.Special, 0f, 40f, T, Strafe, Hold).activationRequiresAimConfirmation = true;
                    D("CannonBurst", SkillSlot.Primary, 0f, 45f, T, Strafe, Hold).activationRequiresAimConfirmation = true;
                    break;
                case "hammer":
                    var shield = D("StormShield", SkillSlot.Special, 0f, 6f, T, Chase, Tap); shield.maxUserHealthFraction = 0.75f;
                    D("Slam", SkillSlot.Secondary, 0f, 5.5f, T, Chase, Tap);
                    D("Hammer", SkillSlot.Primary, 0f, 4.5f, T, Chase, Tap);
                    break;
                default:   // claws
                    D("Uppercut", SkillSlot.Secondary, 0f, 4.5f, T, Chase, Tap);
                    D("Claws", SkillSlot.Primary, 0f, 4f, T, Chase, Tap);
                    break;
            }
            var tp = D("TeleportStrike", SkillSlot.Utility, kind == "heavy" ? 18f : 12f, 34f, T, Chase, Hold);
            tp.noRepeat = true; tp.activationRequiresAimConfirmation = true;
            D("ChaseEnemy", SkillSlot.None, 0f, kind == "heavy" ? 40f : 60f, T, kind == "heavy" ? Strafe : Chase, None);
            D("FollowLeader", SkillSlot.None, 8f, float.PositiveInfinity, L, Chase, None);
            D("IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, None);
        }

        // ---------------------------------------------------------------- the run
        public static void Init()
        {
            Dow2AnimTest.Init();
        }

        /// <summary>He arrives: the landing action once his model is up (the body spawns this frame, the rig next).</summary>
        internal static IEnumerator LandLater(CharacterMaster m)
        {
            yield return null; yield return null;
            var b = m ? m.GetBody() : null;
            if (b) Dow2Anim.Landing(b);
        }

        /// <summary>The Terminator's rig on a body (null if he has none).</summary>
        public static Dow2Rig RigOf(CharacterBody b)
        {
            var mt = b && b.modelLocator ? b.modelLocator.modelTransform : null;
            return mt ? mt.GetComponentInChildren<Dow2Rig>(true) : null;
        }
    }

    /// <summary>
    /// Fork-only animation diagnostic: only while %LOCALAPPDATA%\TitusDropsIn\dow2-animtest.flag exists (deleted as it starts, so it
    /// runs once). Skips the intro, starts a run as the Terminator, drives him (walk forward/back/strafe/turn, sprint try, fire
    /// standing and walking, fist combo, teleport strike, assault cannon, an ally teleporting in), logs the animator and the feet, takes
    /// side-view screenshots into Sm2Files.DataDir/shots/dow2anim, and quits the game.
    /// </summary>
    public static class Dow2AnimTest
    {
        public static string Flag => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitusDropsIn", "dow2-animtest.flag");
        static CharacterBody body; static string phase = "start"; static Vector3 moveDir, aimDir = Vector3.forward;
        static bool hold1, hold2, hold4, tap3, sprint, camSide = true; static Vector3 camFrom = Vector3.right; static CharacterBody camTarget;
        static readonly Dictionary<string, List<float>> slip = new Dictionary<string, List<float>>();
        static readonly Dictionary<string, List<(float y, float v)>> feet = new Dictionary<string, List<(float, float)>>();
        static int shotN; static float camDist = 7.5f;

        public static void Init()
        {
            try
            {
                if (!System.IO.File.Exists(Flag)) return;
                System.IO.File.Delete(Flag);
                Plugin.Log.LogInfo("[animtest] Terminator animation diagnostic on");
                Plugin.Instance.StartCoroutine(SkipIntro());
                Plugin.Instance.StartCoroutine(Run());
            }
            catch (Exception e) { Plugin.Log.LogError("[animtest] " + e); }
        }

        static void Log(string s) => Plugin.Log.LogInfo("[animtest] " + s);

        static IEnumerator SkipIntro()
        {
            while (!RoR2Application.loadFinished) yield return null;
            bool IntroScene(out bool loaded)
            {
                loaded = false;
                for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var sc = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (sc.name == "intro") { loaded = sc.isLoaded; return true; }
                }
                return false;
            }
            if (IntroScene(out bool introLoaded))
            {
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 20f && (!introLoaded || !UnityEngine.Object.FindObjectOfType<IntroCutsceneController>()))
                {
                    yield return null;
                    if (!IntroScene(out introLoaded)) break;
                }
                yield return new WaitForSecondsRealtime(1.5f);
            }
            try { IntroCutsceneController.shouldSkip = true; } catch (Exception e) { Plugin.Log.LogWarning("[animtest] intro skip: " + e.Message); }
        }

        static void SignIn()
        {
            try
            {
                var save = PlatformSystems.saveSystem;
                var profile = save.userProfile ?? save.loadedUserProfiles.Values.Where(q => q != null && !q.isClaimed).OrderByDescending(q => q.totalLoginSeconds).FirstOrDefault();
                if (profile == null) return;
                LocalUserManager.SetLocalUsers(new[] { new LocalUserManager.LocalUserInitializationInfo { profile = profile } });
                var menu = RoR2.UI.MainMenu.MainMenuController.instance;
                if (menu) menu.desiredMenuScreen = menu.titleMenuScreen;
            }
            catch (Exception e) { Plugin.Log.LogWarning("[animtest] sign-in: " + e.Message); }
        }

        static void Quit(string why) { Log("done: " + why); Plugin.Instance.StartCoroutine(QuitSoon()); }
        static IEnumerator QuitSoon() { yield return new WaitForSecondsRealtime(1.5f); Application.Quit(); }

        static IEnumerator Run()
        {
            float wait = -1f, tStart = Time.realtimeSinceStartup;
            while (!RoR2Application.loadFinished || !RoR2.UI.MainMenu.MainMenuController.instance || LocalUserManager.GetFirstLocalUser() == null || RoR2.Console.instance == null)
            {
                if (Time.realtimeSinceStartup - tStart > 240f) { Quit("the main menu never came up"); yield break; }
                if (RoR2Application.loadFinished && RoR2.UI.MainMenu.MainMenuController.instance && LocalUserManager.GetFirstLocalUser() == null)
                {
                    if (wait < 0f) wait = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - wait > 6f) { SignIn(); wait = Time.realtimeSinceStartup; }
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(4f);
            if (!Dow2Terminator.Survivor) { Quit("no Terminator survivor: " + Dow2Terminator.Error); yield break; }
            var user = LocalUserManager.GetFirstLocalUser();
            RoR2.ConVar.BaseConVar podVar = null; string podWas = null;
            try
            {
                podVar = typeof(Stage).GetField("stage1PodConVar", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as RoR2.ConVar.BaseConVar;
                podWas = podVar?.GetString(); podVar?.SetString("0");   // no survivor pod: he stands on the stage at once
            }
            catch (Exception e) { Plugin.Log.LogWarning("[animtest] pod convar: " + e.Message); }
            RoR2.Console.instance.SubmitCmd((NetworkUser)null, "transition_command \"gamemode ClassicRun; host 0;\"");
            float t0 = Time.realtimeSinceStartup;
            while (!PreGameController.instance || user.currentNetworkUser == null)
            {
                if (Time.realtimeSinceStartup - t0 > 60f) { Quit("no character select"); yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(2f);
            user.currentNetworkUser.SetSurvivorPreferenceClient(Dow2Terminator.Survivor);
            yield return new WaitForSecondsRealtime(3f);
            Shot("00-lobby");
            yield return new WaitForSecondsRealtime(0.5f);
            PreGameController.instance.StartLaunch();
            t0 = Time.realtimeSinceStartup;
            while (true)
            {
                body = user.cachedBody;
                if (body && RoR2.Run.instance && body.characterMotor && body.characterMotor.isGrounded) break;
                if (Time.realtimeSinceStartup - t0 > 120f) { Quit("no grounded body"); yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            try { if (podWas != null) podVar.SetString(podWas); } catch { }
            Log($"body {body.name} is Terminator: {Dow2Terminator.Is(body)}, moveSpeed {body.moveSpeed:0.00}, scale model {body.modelLocator.modelTransform.lossyScale}");
            body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage;
            if (body.healthComponent) body.healthComponent.godMode = true;
            foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
            // the test drives the inputs: after the player's controller writes them (it stays enabled: the run counts living players by it)
            try
            {
                var h = new HarmonyLib.Harmony(Plugin.Guid + ".animtest");
                var pcmc = typeof(PlayerCharacterMasterController);
                var post = new HarmonyLib.HarmonyMethod(typeof(Dow2AnimTest).GetMethod(nameof(MovePostfix), BindingFlags.Static | BindingFlags.NonPublic));
                foreach (var m in new[] { "Update", "FixedUpdate" }) { var mi = HarmonyLib.AccessTools.Method(pcmc, m); if (mi != null) h.Patch(mi, postfix: post); }
                var poll = HarmonyLib.AccessTools.Method(pcmc, "PollButtonInput");
                h.Patch(poll, prefix: new HarmonyLib.HarmonyMethod(typeof(Dow2AnimTest).GetMethod(nameof(PollPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyLib.HarmonyMethod(typeof(Dow2AnimTest).GetMethod(nameof(PollPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                driving = true;
            }
            catch (Exception e) { Quit("input patch failed: " + e.Message); yield break; }
            Plugin.Instance.StartCoroutine(Watch());
            camTarget = body;
            Camera.onPreCull += SideCam; Camera.onPostRender += CamRestore;
            yield return new WaitForSeconds(2.5f);   // past the spawn effect

            var rig = Dow2Terminator.RigOf(body);
            if (!rig) { Quit("no rig on the body"); yield break; }
            Vector3 fwd = Flat(body.characterDirection ? body.characterDirection.forward : body.transform.forward);
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            // open ground ahead: turn toward the longest clear line
            float best = -1f; Vector3 bestDir = fwd;
            for (int i = 0; i < 16; i++)
            {
                var d = Quaternion.AngleAxis(i * 22.5f, Vector3.up) * fwd;
                float len = Physics.Raycast(body.corePosition, d, out var h, 40f, LayerIndex.world.mask) ? h.distance : 40f;
                if (len > best) { best = len; bestDir = d; }
            }
            fwd = bestDir; right = Vector3.Cross(Vector3.up, fwd);
            aimDir = fwd;

            yield return Phase("idle", 2.5f, Vector3.zero, fwd, shots: new[] { 1.5f });
            yield return Phase("walk-forward", 4f, fwd, fwd, shots: new[] { 2.0f, 2.2f, 2.4f });
            yield return Phase("turn", 3f, null, null, turn: true, shots: new[] { 1.5f });
            fwd = Flat(body.characterDirection.forward); right = Vector3.Cross(Vector3.up, fwd);
            yield return Phase("walk-back-firing", 3f, -fwd, fwd, front: true, fire: true, shots: new[] { 1.8f, 2.0f });
            yield return Phase("strafe-left-firing", 2.5f, -right, fwd, front: true, fire: true, shots: new[] { 1.6f });
            yield return Phase("strafe-right-firing", 2.5f, right, fwd, front: true, fire: true, shots: new[] { 1.6f });
            yield return Phase("sprint-try", 3f, fwd, fwd, sprintOn: true, shots: new[] { 2f });
            yield return Phase("fire-standing", 2.5f, Vector3.zero, fwd, fire: true, shots: new[] { 0.5f, 1.2f });
            yield return Phase("fire-walking", 2.5f, fwd, fwd, fire: true, shots: new[] { 1.0f, 1.3f });
            yield return Phase("fist-combo", 6f, Vector3.zero, fwd, fist: true, shots: new[] { 0.45f, 2.3f, 4.3f });
            yield return Phase("idle-2", 1.5f, Vector3.zero, fwd);
            yield return Phase("teleport", 2.5f, Vector3.zero, (fwd * 3f - Vector3.up).normalized, tele: true, shots: new[] { 0.25f, 1.0f });
            yield return Phase("assault-cannon", 4f, fwd * 0.6f, fwd, cannon: true, shots: new[] { 1.2f, 2.2f });
            yield return Phase("idle-3", 1.5f, Vector3.zero, fwd);
            // an ally Terminator teleports in, by the Vox Relay's own way
            phase = "ally"; moveDir = Vector3.zero;
            var sergeant = AllyRegistry.Get("TERMINATOR_SERGEANT");
            bool sent = sergeant != null && Dow2Squad.Teleport(body, sergeant, body.footPosition + fwd * 7f);
            yield return null; yield return null; yield return null;
            CharacterBody ally = Shop.Alive(body.master, sergeant).FirstOrDefault();
            Log($"ally sent: {sent}, ally body {(ally ? ally.name : "none")}");
            if (ally)
            {
                camTarget = ally; camDist = 10f;
                // filmed from the leader's side, a little off his line
                { var toLeader = Flat(body.footPosition - ally.footPosition); camFrom = (toLeader + Vector3.Cross(Vector3.up, toLeader) * 0.9f).normalized; }
                for (float t = 0f; t < 4f; t += 0.1f)
                {
                    var an = Animator(ally);
                    Log($"ally t{t:0.0} {(an != null ? an.Call("DebugState") : "no animator")}");
                    if (Mathf.Abs(t - 0.3f) < 0.05f || Mathf.Abs(t - 0.8f) < 0.05f || Mathf.Abs(t - 2.5f) < 0.05f) Shot($"ally-landing-{t:0.0}");
                    yield return new WaitForSeconds(0.1f);
                }
                camTarget = body; camDist = 7.5f;
            }
            // death
            phase = "death";
            if (body.healthComponent) { body.healthComponent.godMode = false; body.healthComponent.Suicide(); }
            for (float t = 0f; t < 2.5f; t += 0.1f) { if (Mathf.Abs(t - 0.6f) < 0.05f || Mathf.Abs(t - 2.2f) < 0.05f) Shot($"death-{t:0.0}"); yield return new WaitForSeconds(0.1f); }
            Camera.onPreCull -= SideCam; Camera.onPostRender -= CamRestore;
            foreach (var kv in feet) Log("feet " + kv.Key + ": " + Slip(kv.Value));
            Quit("sequence complete");
        }

        sealed class Anim { public Component C; public object Call(string m) => C ? C.GetType().GetMethod(m)?.Invoke(C, null) : null; }
        static Anim Animator(CharacterBody b)
        {
            var rig = Dow2Terminator.RigOf(b);
            var t = typeof(Dow2Terminator).Assembly.GetType("TitusDropsIn.Dow2Animator");
            var c = rig && t != null ? rig.GetComponent(t) : null;
            return c ? new Anim { C = c } : null;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        static bool frontCam;
        static IEnumerator Phase(string name, float secs, Vector3? move, Vector3? aim, bool front = false, bool fire = false, bool fist = false, bool tele = false, bool cannon = false, bool sprintOn = false, bool turn = false, float[] shots = null)
        {
            phase = name; Log($"--- {name}"); frontCam = front;
            hold1 = fire; hold2 = fist; hold4 = cannon; sprint = sprintOn;
            if (tele) tap3 = true;
            var sh = new List<float>(shots ?? new float[0]);
            Vector3 f0 = Flat(body.characterDirection.forward);
            for (float t = 0f; t < secs; t += Time.deltaTime)
            {
                if (turn) { var d = Quaternion.AngleAxis(t / secs * 270f, Vector3.up) * f0; moveDir = d; aimDir = d; }
                else { if (move.HasValue) moveDir = move.Value; if (aim.HasValue) aimDir = aim.Value; }
                // strafes and the back-pedal are filmed from in front (the legs' turn shows); the rest from the side of the facing
                Vector3 face = Flat(body.characterDirection ? body.characterDirection.forward : aimDir);
                camFrom = frontCam ? face : Vector3.Cross(Vector3.up, face);
                for (int i = sh.Count - 1; i >= 0; i--) if (t >= sh[i]) { Shot($"{name}-{sh[i]:0.0}"); sh.RemoveAt(i); }
                yield return null;
            }
            hold1 = hold2 = hold4 = sprint = false; moveDir = Vector3.zero;
        }

        static bool driving; static readonly (bool down, bool claimed)[] cap = new (bool, bool)[5]; static float tapUntil;
        static bool Mine(PlayerCharacterMasterController pc) => driving && body && pc && pc.master && pc.master.GetBody() == body && body.inputBank;
        // the buttons are structs: reached by reference so the writes land in the input bank
        static ref InputBankTest.ButtonState Btn(InputBankTest ib, int i)
        {
            switch (i) { case 0: return ref ib.skill1; case 1: return ref ib.skill2; case 2: return ref ib.skill3; case 3: return ref ib.skill4; default: return ref ib.sprint; }
        }
        static void MovePostfix(PlayerCharacterMasterController __instance)
        {
            if (!Mine(__instance)) return;
            var ib = body.inputBank;
            ib.moveVector = moveDir; ib.aimDirection = aimDir.sqrMagnitude > 0.01f ? aimDir.normalized : body.transform.forward;
        }
        static void PollPrefix(PlayerCharacterMasterController __instance)
        {
            if (!Mine(__instance)) return;
            for (int i = 0; i < cap.Length; i++) { ref var s = ref Btn(body.inputBank, i); cap[i] = (s.down, s.hasPressBeenClaimed); }
        }
        /// <summary>The button poll pushed the real (released) keys: rebuilt as a push of the test's state from the tick before.</summary>
        static void PollPostfix(PlayerCharacterMasterController __instance)
        {
            if (!Mine(__instance)) return;
            var ib = body.inputBank;
            if (tap3) { tapUntil = Time.time + 0.2f; tap3 = false; }
            bool[] want = { hold1, hold2, Time.time < tapUntil, hold4, sprint };
            for (int i = 0; i < cap.Length; i++)
            {
                ref var s = ref Btn(ib, i);
                s.wasDown = cap[i].down; s.down = want[i]; s.hasPressBeenClaimed = want[i] && cap[i].down && cap[i].claimed;
            }
            ib.jump.down = false;
            MovePostfix(__instance);
        }

        /// <summary>Every frame: the planted foot's slip; ten times a second: the animator's state.</summary>
        static IEnumerator Watch()
        {
            float next = 0f; Vector3 pl = Vector3.zero, pr = Vector3.zero; bool have = false;
            while (body)
            {
                var rig = Dow2Terminator.RigOf(body);
                if (rig && rig.Bones.TryGetValue("bip01 l foot", out var lf) && rig.Bones.TryGetValue("bip01 r foot", out var rf) && rig.Bones.TryGetValue("bip01 pelvis", out var pel))
                {
                    Vector3 l = lf.position, r = rf.position; float dt = Time.deltaTime;
                    float ground = body.footPosition.y;
                    if (have && dt > 0f)
                    {
                        var low = l.y < r.y ? l : r; var lowP = l.y < r.y ? pl : pr;
                        var d = low - lowP; d.y = 0f;
                        if (!feet.TryGetValue(phase, out var list)) feet[phase] = list = new List<(float, float)>();
                        list.Add((low.y - ground, d.magnitude / dt));
                    }
                    pl = l; pr = r; have = true;
                    if (Time.time >= next)
                    {
                        next = Time.time + 0.1f;
                        var an = Animator(body);
                        var v = body.characterMotor ? body.characterMotor.velocity : Vector3.zero; v.y = 0f;
                        rig.Bones.TryGetValue("bip01 head", out var head);
                        float Yaw(Vector3 d) => d.sqrMagnitude < 1e-4f ? 0f : Vector3.SignedAngle(Vector3.forward, Flat(d), Vector3.up);
                        var ibk = body.inputBank; var cdir = body.characterDirection;
                        string dirs = $"aimIn {Yaw(aimDir):0} aimBank {(ibk ? Yaw(ibk.aimDirection) : 0f):0} moveBank {(ibk ? Yaw(ibk.moveVector) : 0f):0} cdirMove {(cdir ? Yaw(cdir.moveVector) : 0f):0} rigFwd {Yaw(rig.transform.forward):0} vel {Yaw(v):0}";
                        Log($"{phase} t{Time.time:0.00} {dirs} v {v.magnitude:0.00} grounded {(body.characterMotor && body.characterMotor.isGrounded ? 1 : 0)} pelvis {pel.position.y - ground:0.00} head {(head ? head.position.y - ground : 0f):0.00} feet {l.y - ground:0.00}/{r.y - ground:0.00} " +
                            $"face {Vector3.SignedAngle(Vector3.forward, Flat(body.characterDirection.forward), Vector3.up):0} state {(EntityStateMachine.FindByCustomName(body.gameObject, "Weapon")?.state?.GetType().Name ?? "-")} | {(an != null ? an.Call("DebugState") : "no animator")}");
                    }
                }
                yield return null;
            }
        }

        static string Slip(List<(float y, float v)> s)
        {
            if (s.Count < 10) return "too few frames";
            float mn = s.Min(x => x.y);
            var planted = s.Where(x => x.y < mn + 0.03f).Select(x => x.v).OrderBy(x => x).ToList();
            if (planted.Count == 0) return "none planted";
            return $"lowest foot min {mn:0.00} m over the ground, planted frames {planted.Count}/{s.Count}: slip median {planted[planted.Count / 2]:0.00} p90 {planted[(int)(planted.Count * 0.9f)]:0.00} m/s";
        }

        static void Shot(string name)
        {
            try
            {
                string dir = System.IO.Path.Combine(Sm2Files.DataDir, "shots", "dow2anim");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, $"{++shotN:00}-{name}.png");
                ScreenCapture.CaptureScreenshot(file);
                Log("shot " + file);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[animtest] shot: " + e.Message); }
        }

        static Vector3 camPos0; static Quaternion camRot0; static Camera camMoved;
        /// <summary>The game's camera is put back after each frame: its rig reads its own transform for the player's aim.</summary>
        static void CamRestore(Camera c)
        {
            if (camMoved && c == camMoved) { c.transform.SetPositionAndRotation(camPos0, camRot0); camMoved = null; }
        }

        /// <summary>A side view of the subject for the whole test (the game's camera is put back by its own rig every frame).</summary>
        static void SideCam(Camera c)
        {
            try
            {
                if (!camSide || !camTarget || !c) return;
                Camera scene = null;
                foreach (var r in CameraRigController.readOnlyInstancesList) if (r && r.sceneCam) { scene = r.sceneCam; break; }
                if (c != scene) return;
                Vector3 subj = camTarget.footPosition + Vector3.up * 1.3f;
                Vector3 side = camFrom.sqrMagnitude > 0.01f ? camFrom.normalized : Vector3.right;
                Vector3 pos = subj + side * camDist + Vector3.up * 0.6f;
                if (Physics.Linecast(subj, pos, out var hit, LayerIndex.world.mask)) pos = subj + (pos - subj).normalized * Mathf.Max(2f, hit.distance - 0.3f);
                camPos0 = c.transform.position; camRot0 = c.transform.rotation; camMoved = c;
                c.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(subj - pos));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[animtest] cam: " + e.Message); camSide = false; }
        }
    }

    /// <summary>On each copy of the Terminator's rig: hands it to Dow2Animator (with its body; none in the lobby).</summary>
    public sealed class Dow2UnitHook : MonoBehaviour
    {
        public bool IsDisplay;
        public int FistStep; public float FistTime = -10f;
        void Start()
        {
            var body = IsDisplay ? null : GetComponentInParent<CharacterBody>();
            Dow2Anim.Attach(gameObject, body);
        }
    }

    /// <summary>
    /// Dow2Animator (src/Dow2Animator.cs, the animation agent's) reached by reflection, so the Terminator builds and runs (in bind
    /// pose) without it: Attach(rig, body), and on the rig's animator PlayAction(key, speed, upperOnly), PlayDeath(), PlayLanding();
    /// static Length(action, speed) and HitTime(action, speed) time the skills.
    /// </summary>
    public static class Dow2Anim
    {
        static bool looked, warned;
        static Type type;
        static MethodInfo attach, play, death, landing, length, hitTime, kick, impact;

        static void Look()
        {
            if (looked) return;
            looked = true;
            type = typeof(Dow2Anim).Assembly.GetType("TitusDropsIn.Dow2Animator");
            if (type == null) { Plugin.Log.LogInfo("Dow2Animator not present: the Terminator stands in his bind pose"); return; }
            const BindingFlags S = BindingFlags.Public | BindingFlags.Static, I = BindingFlags.Public | BindingFlags.Instance;
            attach = type.GetMethod("Attach", S, null, new[] { typeof(GameObject), typeof(CharacterBody) }, null);
            play = type.GetMethod("PlayAction", I, null, new[] { typeof(string), typeof(float), typeof(bool) }, null);
            death = type.GetMethod("PlayDeath", I, null, Type.EmptyTypes, null);
            landing = type.GetMethod("PlayLanding", I, null, Type.EmptyTypes, null);
            kick = type.GetMethod("Kick", I, null, new[] { typeof(float) }, null);
            impact = type.GetMethod("Impact", I, null, new[] { typeof(float) }, null);
            // (string action, float speed, ...optional): later optional parameters take their defaults
            MethodInfo Timing(string n) => type.GetMethods(S).FirstOrDefault(m => m.Name == n && m.ReturnType == typeof(float) && m.GetParameters().Length >= 2
                && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[1].ParameterType == typeof(float) && m.GetParameters().Skip(2).All(q => q.IsOptional));
            length = Timing("Length"); hitTime = Timing("HitTime");
        }

        static object[] Args(MethodInfo m, string key, float speed)
        {
            var ps = m.GetParameters(); var a = new object[ps.Length];
            a[0] = key; a[1] = speed;
            for (int i = 2; i < ps.Length; i++) a[i] = ps[i].DefaultValue;
            return a;
        }

        static void Warn(Exception e) { if (warned) return; warned = true; Plugin.Log.LogWarning("Dow2Animator: " + (e.InnerException ?? e)); }

        public static void Attach(GameObject rig, CharacterBody body)
        {
            Look();
            if (attach == null) return;
            try { attach.Invoke(null, new object[] { rig, body }); } catch (Exception e) { Warn(e); }
        }

        static Component Of(CharacterBody b)
        {
            Look();
            if (type == null || !b) return null;
            var rig = Dow2Terminator.RigOf(b);
            return rig ? rig.GetComponent(type) : null;
        }

        public static void Play(CharacterBody b, string key, float speed = 1f, bool upperOnly = false)
        {
            var a = Of(b);
            if (a && play != null) try { play.Invoke(a, new object[] { key, speed, upperOnly }); } catch (Exception e) { Warn(e); }
        }

        public static void Death(CharacterBody b) { var a = Of(b); if (a && death != null) try { death.Invoke(a, null); } catch (Exception e) { Warn(e); } }
        public static void Landing(CharacterBody b) { var a = Of(b); if (a && landing != null) try { landing.Invoke(a, null); } catch (Exception e) { Warn(e); } }
        /// <summary>A shot's recoil through the gun arm and torso (1: a storm bolter round).</summary>
        public static void Kick(CharacterBody b, float strength) { var a = Of(b); if (a && kick != null) try { kick.Invoke(a, new object[] { strength }); } catch (Exception e) { Warn(e); } }
        /// <summary>A heavy jolt through the body (1: a hard landing).</summary>
        public static void Impact(CharacterBody b, float strength) { var a = Of(b); if (a && impact != null) try { impact.Invoke(a, new object[] { strength }); } catch (Exception e) { Warn(e); } }

        /// <summary>Seconds an action lasts at this speed, or fallback.</summary>
        public static float Length(string key, float speed, float fallback)
        {
            Look();
            try { if (length != null && length.Invoke(null, Args(length, key, speed)) is float f && f > 0f) return f; } catch (Exception e) { Warn(e); }
            return fallback;
        }

        /// <summary>Seconds from an action's start to its hit or shot frame at this speed, or fallback.</summary>
        public static float HitTime(string key, float speed, float fallback)
        {
            Look();
            try { if (hitTime != null && hitTime.Invoke(null, Args(hitTime, key, speed)) is float f && f >= 0f) return f; } catch (Exception e) { Warn(e); }
            return fallback;
        }
    }
}

namespace TitusDropsIn.Dow2States
{
    static class Fx
    {
        static readonly Dictionary<string, GameObject> cache = new Dictionary<string, GameObject>();
        public static GameObject Get(string key)
        {
            if (cache.TryGetValue(key, out var g)) return g;
            try { g = Addressables.LoadAssetAsync<GameObject>(key).WaitForCompletion(); } catch (Exception e) { Plugin.Log.LogWarning("effect " + key + ": " + e.Message); }
            cache[key] = g;
            return g;
        }

        /// <summary>A weapon sound: the player's own as the game plays them, others' from where they stand.</summary>
        public static void Sfx(string id, CharacterBody by)
        {
            if (!by) return;
            bool local = by.hasEffectiveAuthority && by.master && by.master.playerCharacterMasterController && by.master.playerCharacterMasterController.networkUser && by.master.playerCharacterMasterController.networkUser.isLocalPlayer;
            Sounds.Play(id, null, by.transform, local ? 1f : 0.75f, !local);
        }

        public static Dow2UnitHook Hook(CharacterBody b) { var rig = Dow2Terminator.RigOf(b); return rig ? rig.GetComponent<Dow2UnitHook>() : null; }
    }

    /// <summary>The storm bolter: a 3-round burst, each round from both barrels (DoW II's own fire clip, shots on its frames).</summary>
    public class FireStormBolter : BaseSkillState
    {
        public const string MuzzleName = "Dow2Muzzle";
        const float Coefficient = 0.75f;
        static readonly float[] Shots = { 0.07f, 0.27f, 0.47f };
        float duration; int fired;

        public override void OnEnter()
        {
            base.OnEnter();
            duration = Dow2Anim.Length("fire", attackSpeedStat, 0.7f / attackSpeedStat);
            StartAimMode(duration + 1f);
            Dow2Anim.Play(characterBody, "fire", attackSpeedStat, true);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            while (fired < Shots.Length && fixedAge >= Shots[fired] / attackSpeedStat) { Shoot(); fired++; }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        void Shoot()
        {
            Fx.Sfx("HEAVY_BOLTER_SHOT", characterBody);
            EffectManager.SimpleMuzzleFlash(EntityStates.Commando.CommandoWeapon.FireBarrage.effectPrefab, gameObject, MuzzleName, false);
            Dow2Anim.Kick(characterBody, 1f);
            AddRecoil(-0.4f, -0.8f, -0.3f, 0.3f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction, bulletCount = 2,
                minSpread = 0f, maxSpread = 1.2f + characterBody.spreadBloomAngle * 0.5f,
                damage = Coefficient * damageStat, procCoefficient = 0.7f, force = 350f,
                falloffModel = BulletAttack.FalloffModel.None, maxDistance = 150f, radius = 0.35f, smartCollision = true,
                isCrit = RollCrit(), damageColorIndex = DamageColorIndex.Default,
                tracerEffectPrefab = EntityStates.Commando.CommandoWeapon.FireBarrage.tracerEffectPrefab,
                hitEffectPrefab = EntityStates.Commando.CommandoWeapon.FireBarrage.hitEffectPrefab,
                muzzleName = MuzzleName,
            }.Fire();
            characterBody.AddSpreadBloom(0.35f);
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>The power fist: two punches, then an overhead smash with a shockwave (presses within 2.5 s keep the combo).</summary>
    public class PowerFistSmash : BaseSkillState
    {
        protected virtual string[] Keys => new[] { "melee1", "melee2", "melee3" };
        static readonly float[] HitFallback = { 0.40f, 0.40f, 0.97f }, LengthFallback = { 1.0f, 1.0f, 2.0f };
        int step; float duration, hitAt; bool hit;

        public override void OnEnter()
        {
            base.OnEnter();
            var hook = Fx.Hook(characterBody);
            if (hook) { step = Time.time - hook.FistTime < 2.5f ? (hook.FistStep + 1) % 3 : 0; hook.FistStep = step; hook.FistTime = Time.time + 10f; }
            float speed = attackSpeedStat;
            duration = Dow2Anim.Length(Keys[step], speed, LengthFallback[step] / speed);
            hitAt = Dow2Anim.HitTime(Keys[step], speed, HitFallback[step] / speed);
            if (hitAt <= 0f || hitAt >= duration) hitAt = duration * 0.45f;
            // the recovery after the blow (its impact hold included) can be walked out of; the clip's own follow-through fades out under it
            duration = Mathf.Min(duration, hitAt + (step == 2 ? 0.82f : 0.41f) / speed);
            StartAimMode(duration + 0.5f);
            Dow2Anim.Play(characterBody, Keys[step], speed, false);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection *= 0.3f;
            if (!hit && fixedAge >= hitAt) { hit = true; Strike(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        void Strike()
        {
            bool last = step == 2;
            Fx.Sfx(last ? "FIST_POWER" : (step == 0 ? "FIST_PUNCH_1" : "FIST_PUNCH_2"), characterBody);
            Vector3 fwd = GetAimRay().direction; fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : transform.forward;
            Vector3 core = characterBody ? characterBody.corePosition : transform.position;
            if (last)
            {
                var fx = Fx.Get("RoR2/Base/Mage/OmniImpactVFXLightningMage.prefab");
                if (fx) EffectManager.SpawnEffect(fx, new EffectData { origin = core + fwd * 2f, scale = 5f }, false);
            }
            var hook = Fx.Hook(characterBody);
            if (hook) hook.FistTime = Time.time;
            if (!NetworkServer.active) return;
            States.Melee.Hit(characterBody, core, fwd, 4.2f, 70f, (last ? 9f : 4.5f) * damageStat, 1f, RollCrit(), DamageType.Stun1s, last ? 3200f : 2200f);
            if (last)
                new BlastAttack
                {
                    attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = core + fwd * 2f, radius = 6f,
                    baseDamage = 3f * damageStat, procCoefficient = 0.6f, crit = RollCrit(), baseForce = 2000f, bonusForce = Vector3.up * 900f,
                    falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s, damageColorIndex = DamageColorIndex.Default,
                    attackerFiltering = AttackerFiltering.NeverHitSelf,
                }.Fire();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>Teleport strike: he braces, vanishes, and lands up to 35 m where he aims with a stunning blast.</summary>
    public class TeleportStrike : BaseSkillState
    {
        const float Range = 35f, VanishAt = 0.35f, Duration = 0.85f, Radius = 7f;
        Vector3 dest; bool gone;

        public override void OnEnter()
        {
            base.OnEnter();
            // the crouch bottoms out as he vanishes: the clip is sped up so its lowest point lands on VanishAt
            float crouch = Dow2Anim.HitTime("ability", 1f, -1f);
            Dow2Anim.Play(characterBody, "ability", crouch > 0f ? Mathf.Clamp(crouch / VanishAt, 1f, 2.5f) : 1f, false);
            if (isAuthority) dest = Destination();
            var fx = Fx.Get("RoR2/Base/Common/VFX/TeleportOutBoom.prefab");
            if (fx && isAuthority) EffectManager.SpawnEffect(fx, new EffectData { origin = characterBody.corePosition, scale = 1.6f }, true);
        }

        Vector3 Destination()
        {
            var aim = GetAimRay();
            Vector3 p = characterBody.footPosition;
            if (Physics.Raycast(aim, out var hit, Range, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) p = hit.point + hit.normal * 1.2f;
            else p = aim.origin + aim.direction * Range;
            // onto the ground below that spot (not higher than it is above him now)
            if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var g, 60f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) p = g.point + Vector3.up * 0.3f;
            else return characterBody.footPosition;
            return p;
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) { characterMotor.moveDirection = Vector3.zero; if (!gone) characterMotor.velocity = Vector3.zero; }
            if (!gone && fixedAge >= VanishAt)
            {
                gone = true;
                Fx.Sfx("SLAM_IMPACT", characterBody);
                Dow2Anim.Impact(characterBody, 1.4f);     // he arrives with his full weight
                if (isAuthority)
                {
                    if ((dest - characterBody.footPosition).sqrMagnitude > 1f) TeleportHelper.TeleportBody(characterBody, dest, false);
                    var fx = Fx.Get("RoR2/Base/Common/VFX/TeleportOutBoom.prefab");
                    if (fx) EffectManager.SpawnEffect(fx, new EffectData { origin = dest + Vector3.up, scale = 2.5f }, true);
                    var slam = Fx.Get("RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab");
                    if (slam) EffectManager.SpawnEffect(slam, new EffectData { origin = dest, scale = Radius }, true);
                    new BlastAttack
                    {
                        attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = dest, radius = Radius,
                        baseDamage = 4f * damageStat, procCoefficient = 1f, crit = RollCrit(), baseForce = 1500f, bonusForce = Vector3.up * 1200f,
                        falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s, damageColorIndex = DamageColorIndex.Default,
                        attackerFiltering = AttackerFiltering.NeverHitSelf,
                    }.Fire();
                }
            }
            if (fixedAge >= Duration && isAuthority) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Frozen;
    }

    /// <summary>The assault cannon: it takes the storm bolter's place, spins up, and fires 30 rounds while he walks slowly.</summary>
    public class AssaultCannon : BaseSkillState
    {
        public const string MuzzleName = "Dow2AltMuzzle";
        protected virtual int Rounds => 30;
        protected virtual float SpinUp => 0.5f;
        const float Interval = 0.05f, Coefficient = 0.9f;
        float duration, nextClip, spin, spinSpeed; int fired;
        Dow2Rig rig; Dow2Animator anim; Vector3 barrelAxis = Vector3.right;

        public override void OnEnter()
        {
            base.OnEnter();
            duration = SpinUp + Rounds * Interval / attackSpeedStat + 0.3f;
            StartAimMode(duration + 1f);
            rig = Dow2Terminator.RigOf(characterBody);
            if (rig)
            {
                rig.ShowAlt(true);
                anim = rig.GetComponent<Dow2Animator>();
                // spin about the barrel's own axis: from the barrel bone toward the muzzle
                if (rig.AltBarrel && rig.AltMuzzle)
                {
                    Vector3 a = rig.AltBarrel.InverseTransformPoint(rig.AltMuzzle.position);
                    if (a.sqrMagnitude > 1e-6f) barrelAxis = a.normalized;
                }
            }
            Fx.Sfx("HEAVY_BOLTER_COOLED", characterBody);
            Dow2Anim.Play(characterBody, "cannon_brace", 1f, true);     // brought up and braced while the barrels spin
        }

        public override void Update()
        {
            base.Update();
            spinSpeed = Mathf.MoveTowards(spinSpeed, fired < Rounds ? 1440f : 0f, 2880f * Time.deltaTime);
            spin += spinSpeed * Time.deltaTime;
            if (anim && rig.AltBarrel) anim.Spin(rig.AltBarrel, barrelAxis, spin);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection *= 0.5f;
            if (fixedAge >= SpinUp)
            {
                if (fixedAge >= nextClip && fired < Rounds) { Dow2Anim.Play(characterBody, "fire_assault_cannon", 1f, true); nextClip = fixedAge + Dow2Anim.Length("fire_assault_cannon", 1f, 0.7f); }
                while (fired < Rounds && fixedAge >= SpinUp + fired * Interval / attackSpeedStat) { Shoot(); fired++; }
            }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        void Shoot()
        {
            if (fired % 2 == 0) Fx.Sfx("HEAVY_BOLTER_SHOT", characterBody);
            EffectManager.SimpleMuzzleFlash(EntityStates.Commando.CommandoWeapon.FireBarrage.effectPrefab, gameObject, MuzzleName, false);
            Dow2Anim.Kick(characterBody, 0.35f);     // rapid small kicks build into a sustained judder
            AddRecoil(-0.25f, -0.5f, -0.3f, 0.3f);
            if (!isAuthority) return;
            var aim = GetAimRay();
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction,
                minSpread = 0f, maxSpread = 2.5f, damage = Coefficient * damageStat, procCoefficient = 0.5f, force = 250f,
                falloffModel = BulletAttack.FalloffModel.None, maxDistance = 120f, radius = 0.4f, smartCollision = true,
                isCrit = RollCrit(), damageColorIndex = DamageColorIndex.Default,
                tracerEffectPrefab = EntityStates.Commando.CommandoWeapon.FireBarrage.tracerEffectPrefab,
                hitEffectPrefab = EntityStates.Commando.CommandoWeapon.FireBarrage.hitEffectPrefab,
                muzzleName = MuzzleName,
            }.Fire();
        }

        public override void OnExit()
        {
            if (rig)
            {
                rig.ShowAlt(false);
                if (anim) anim.Spin(null, barrelAxis, 0f);
            }
            base.OnExit();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }
}
