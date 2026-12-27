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
            if (Display && !Display.GetComponent<KeyLight>()) Display.AddComponent<KeyLight>();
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
        /// <param name="weapon">a wargear picture laid in its lower corner, so the four Terminators can be told apart (null: none)</param>
        internal static Texture2D Portrait(string weapon = null)
        {
            try
            {
                var px = Dow2Unit.UiPixels("ui/textures/space_marines/icon_squads/sm_terminator.dds", out int w, out int h);
                var flipped = new Color32[px.Length];
                for (int y = 0; y < h; y++) Array.Copy(px, y * w, flipped, (h - 1 - y) * w, w);
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Dow2TerminatorPortrait" };
                if (weapon != null)
                {
                    var wp = Dow2Unit.UiPixels(weapon, out int ww, out int wh);
                    int side = w * 48 / 100, x0 = w - side - w / 32, y0 = h / 32;
                    for (int y = -2; y < side + 2; y++) for (int x = -2; x < side + 2; x++)
                    {
                        int px0 = x0 + x, py0 = y0 + y; if (px0 < 0 || py0 < 0 || px0 >= w || py0 >= h) continue;
                        Color32 c = new Color32(186, 148, 70, 255);   // (a brass rim)
                        if (x >= 0 && y >= 0 && x < side && y < side) { c = wp[Mathf.Min(wh - 1, (side - 1 - y) * wh / side) * ww + Mathf.Min(ww - 1, x * ww / side)]; c.a = 255; }
                        flipped[py0 * w + px0] = c;
                    }
                    tex.name += "_" + System.IO.Path.GetFileNameWithoutExtension(weapon);
                }
                tex.SetPixels32(flipped); tex.Apply(false, false);
                Icons.Made.Add(("portrait " + tex.name, tex));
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
            // the mod's own (effects sheet), or a round of the projectiles sheet ("ALLY:missile")
            if (key.StartsWith("ALLY:")) return Projectiles.Of("ALLY", key.Substring(5))?.Shot;
            var own = WarFx.Get(key); if (own) return own;
            if (key.IndexOf('/') < 0) return null;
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
            WarFx.Muzzle("BOLT_MUZZLE", gameObject, MuzzleName, 1.15f);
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
                tracerEffectPrefab = WarFx.Get("HEAVY_TRACER"),
                hitEffectPrefab = WarFx.Get("BOLT_HIT"),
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
                WarFx.Spawn("POWER_BLAST", core + fwd * 2f, 4f);
            }
            var hook = Fx.Hook(characterBody);
            if (hook) hook.FistTime = Time.time;
            if (!NetworkServer.active) return;
            States.Melee.Hit(characterBody, core, fwd, 4.2f, 70f, (last ? 9f : 4.5f) * damageStat, 1f, RollCrit(), DamageType.Stun1s, last ? 3200f : 2200f, "power");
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
            if (isAuthority) WarFx.Spawn("TELEPORT", characterBody.corePosition, 1f, default(Vector3), true);
            Fx.Sfx("D_TELEPORT", characterBody);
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
                    WarFx.Spawn("TELEPORT", dest + Vector3.up, 1.3f, default(Vector3), true);
                    WarFx.Spawn("GROUND_SLAM", dest, Radius, default(Vector3), true);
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
            WarFx.Muzzle("BOLT_MUZZLE", gameObject, MuzzleName, 1.15f);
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
                tracerEffectPrefab = WarFx.Get("HEAVY_TRACER"),
                hitEffectPrefab = WarFx.Get("BOLT_HIT"),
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
