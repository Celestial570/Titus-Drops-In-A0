using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using EntityStates;
using RoR2;
using RoR2.CharacterAI;
using RoR2.ContentManagement;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    public sealed class Content : IContentPackProvider
    {
        public string identifier => Plugin.Guid;
        readonly ContentPack pack = new ContentPack();
        public static GameObject BodyPrefab, DisplayPrefab, TitusTemplate, RifleTemplate, SwordTemplate, KnifeTemplate, PistolTemplate, HammerTemplate, PowerSwordTemplate;
        public static GameObject HeavyBolterTemplate, PlasmaTemplate, PowerFistTemplate;
        /// <summary>The abilities' SM2 gadgets (skills sheet, gadget column), by skill id.</summary>
        public static GameObject GrapnelTemplate;
        public static SurvivorDef Survivor;
        public static BodyIndex BodyIndex = BodyIndex.None;
        public static string Error;
        public static Sm2Model.Stats TitusStats = new Sm2Model.Stats();
        public static readonly Dictionary<string, SkillDef> SkillDefs = new Dictionary<string, SkillDef>();
        /// <summary>Titus's skill family per slot (primary, secondary, utility, special); his squad fights from the same families.</summary>
        public static readonly Dictionary<string, SkillFamily> Families = new Dictionary<string, SkillFamily>();
        public static readonly List<string> ClipFailures = new List<string>();
        public static bool Built;

        public IEnumerator LoadStaticContentAsync(LoadStaticContentAsyncArgs args)
        {
            try { Build(); }
            catch (Exception e) { Error = e.ToString(); Plugin.Log.LogError("Titus could not be built: " + e); }
            finally { ReadAhead.Done(); }
            args.ReportProgress(1f);
            yield break;
        }

        public IEnumerator GenerateContentPackAsync(GetContentPackAsyncArgs args)
        {
            ContentPack.Copy(pack, args.output);
            args.ReportProgress(1f);
            yield break;
        }

        public IEnumerator FinalizeAsync(FinalizeAsyncArgs args) { args.ReportProgress(1f); yield break; }

        static readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
        /// <summary>How long each part of the mod took to load, in the log.</summary>
        static void Took(string what)
        {
            Plugin.Log.LogInfo($"load: {what} {clock.Elapsed.TotalSeconds:0.0} s ({GC.GetTotalMemory(false) >> 20} MB managed)");
            // the big steps leave hundreds of MB of read files behind; cleared here, the next step fills the same memory again
            Tidy(700);
            clock.Restart();
        }

        /// <summary>Lets go of what a loading step has finished with, once it is worth the pause: the game never gives grown memory back.</summary>
        internal static void Tidy(int overMegabytes) { if (GC.GetTotalMemory(false) > (long)overMegabytes << 20) GC.Collect(); }

        void Build()
        {
            clock.Restart();
            if (Plugin.Sm2Error != null) throw new Exception(Plugin.Sm2Error);
            var sv = Sheets.Survivor[0];
            var t0 = DateTime.Now;
            var srcBody = Addressables.LoadAssetAsync<GameObject>(sv.CloneBody).WaitForCompletion();
            var srcDisplay = Addressables.LoadAssetAsync<GameObject>(sv.CloneDisplay).WaitForCompletion();
            Sm2Model.Template = TemplateMaterial(srcBody);

            // --- SM2 assets first: if they fail, nothing half-made is registered
            TitusTemplate = Sm2Model.Build(sv.Model, sv.Include, sv.Exclude, (int)sv.TextureMax, TitusStats, out _, lod: Sm2Model.Detail(sv.Lod), groupOf: TitusArmour.BaseGroups);
            TitusTemplate.transform.SetParent(Prefabs.Holder, false);
            RifleTemplate = Sm2Model.Build(sv.RifleModel, "*", sv.RifleExclude, (int)sv.TextureMax, TitusStats, out _, false);
            RifleTemplate.transform.SetParent(Prefabs.Holder, false);
            SwordTemplate = Sm2Model.Build(sv.SwordModel, "*", sv.SwordExclude, (int)sv.TextureMax, TitusStats, out _, false);
            SwordTemplate.transform.SetParent(Prefabs.Holder, false);
            KnifeTemplate = Sm2Model.Build(sv.KnifeModel, "*", sv.KnifeExclude, (int)sv.TextureMax, TitusStats, out _, false);
            KnifeTemplate.transform.SetParent(Prefabs.Holder, false);
            PistolTemplate = Sm2Model.Build(sv.PistolModel, "*", sv.PistolExclude, (int)sv.TextureMax, TitusStats, out _, false);
            PistolTemplate.transform.SetParent(Prefabs.Holder, false);
            HammerTemplate = Sm2Model.Build(sv.HammerModel, "*", sv.HammerExclude, (int)sv.TextureMax, TitusStats, out _, false);
            HammerTemplate.transform.SetParent(Prefabs.Holder, false);
            PowerSwordTemplate = Sm2Model.Build(sv.PowerSwordModel, "*", sv.PowerSwordExclude, (int)sv.TextureMax, TitusStats, out _, false,
                materialFor: tex => Sm2Model.DetailMaterial(tex, (int)sv.TextureMax, 512, TitusStats), tangents: true);   // (with its glow)
            PowerSwordTemplate.transform.SetParent(Prefabs.Holder, false);
            HeavyBolterTemplate = Sm2Model.Build(sv.HeavyBolterModel, "*", sv.HeavyBolterExclude, (int)sv.TextureMax, TitusStats, out _, false);
            HeavyBolterTemplate.transform.SetParent(Prefabs.Holder, false);
            PlasmaTemplate = Sm2Model.Build(sv.PlasmaModel, "*", sv.PlasmaExclude, (int)sv.TextureMax, TitusStats, out _, false);
            PlasmaTemplate.transform.SetParent(Prefabs.Holder, false);
            PowerFistTemplate = Sm2Model.Build(sv.PowerFistModel, "*", sv.PowerFistExclude, (int)sv.TextureMax, TitusStats, out _, false);
            PowerFistTemplate.transform.SetParent(Prefabs.Holder, false);
            // the abilities' gadgets: a weapon model with its own skeleton, else plain meshes
            GameObject Gadget(string id)
            {
                var r = Sheets.Skills.FirstOrDefault(x => x.Id == id);
                if (r == null || r.Gadget == "none") return null;
                GameObject g = null;
                try { g = Sm2Model.Build(r.Gadget, "*", "rb_,_dropped,sfx", (int)sv.TextureMax, TitusStats, out _, false); }
                catch (Exception e) { Plugin.Log.LogInfo($"{r.Gadget} as a prop ({e.Message})"); try { g = DropPod.BuildProp(r.Gadget, (int)sv.TextureMax, TitusStats, r.Gadget); } catch (Exception e2) { Plugin.Log.LogWarning($"{r.Gadget}: {e2.Message}"); } }
                if (g) { g.transform.SetParent(Prefabs.Holder, false); g.SetActive(false); }
                return g;
            }
            GrapnelTemplate = Gadget("GRAPNEL");
            var stanceClips = new[] { sv.IdleClip, sv.RunClip, sv.SprintClip, sv.AirClip, sv.RunRightClip, sv.RunBackClip, sv.RunLeftClip, sv.AimClip,
                sv.PistolIdleClip, sv.PistolRunClip, sv.PistolRunRightClip, sv.PistolRunBackClip, sv.PistolRunLeftClip, sv.PistolSprintClip, sv.PistolAirClip, sv.PistolAimClip,
                sv.HeavyIdleClip, sv.HeavyRunClip, sv.HeavyRunRightClip, sv.HeavyRunBackClip, sv.HeavyRunLeftClip, sv.HeavySprintClip, sv.HeavyAirClip, sv.HeavyAimClip, sv.PlasmaAimClip, sv.PlasmaHoldClip };
            foreach (var clip in stanceClips.Concat(Sheets.Skills.SelectMany(r => r.Clip.Split(','))).Concat(Sheets.Bolter.Select(b => b.ReloadClip)).Concat(Sheets.Bolter.Select(b => b.OverheatClip))
                .Concat(Sheets.Executions.SelectMany(e => new[] { e.Clip, e.VictimClip }).Where(c => c != "none")))
                if (clip != "none" && Clips.Get(clip.Trim()) == null) ClipFailures.Add(clip);
            Plugin.Log.LogInfo($"Titus built from Space Marine 2 in {(DateTime.Now - t0).TotalSeconds:0.0}s: {TitusStats.Meshes} meshes, {TitusStats.Triangles} triangles, {TitusStats.Textures} textures, {Clips.Loaded} clips" +
                (TitusStats.Missing.Count > 0 ? "; missing: " + string.Join(", ", TitusStats.Missing.Take(6)) : "") + (ClipFailures.Count > 0 ? "; clips failed: " + string.Join(", ", ClipFailures) : ""));
            Took("Titus");
            // chapter skins: optional, Titus works without them
            try { Skins.Build(); Took("Skins"); }
            catch (Exception e) { Skins.Error = e.Message; Plugin.Log.LogError("skins could not be built: " + e); }
            // Titus's swappable armour pieces (Customize Titus): optional, he wears his own armour without them
            try { TitusArmour.BuildParts(); Took("TitusArmour"); }
            catch (Exception e) { TitusArmour.Error = e.Message; TitusArmour.Slots.Clear(); Plugin.Log.LogError("Titus's armour pieces could not be built: " + e); }

            // --- body
            BodyPrefab = Prefabs.Clone(srcBody, sv.BodyName, true);
            var body = BodyPrefab.GetComponent<CharacterBody>();
            body.baseNameToken = Tokens.Add("TITUS_NAME", sv.Name);
            body.subtitleNameToken = Tokens.Add("TITUS_SUBTITLE", sv.Subtitle);
            body.bodyColor = new Color(sv.Color.x, sv.Color.y, sv.Color.z);
            body.baseMaxHealth = sv.BaseMaxHealth; body.levelMaxHealth = sv.LevelMaxHealth;
            body.baseRegen = sv.BaseRegen; body.levelRegen = sv.LevelRegen;
            body.baseDamage = sv.BaseDamage; body.levelDamage = sv.LevelDamage;
            body.baseArmor = sv.BaseArmor;
            body.baseMoveSpeed = sv.BaseMoveSpeed;
            body.sprintingSpeedMultiplier = sv.SprintingSpeedMultiplier;
            body.baseJumpPower = sv.BaseJumpPower;
            body.baseJumpCount = (int)sv.BaseJumpCount;
            body.baseAcceleration = sv.BaseAcceleration;
            body.portraitIcon = Allies.Portrait("textures/ui/research_center/itm_titus", "TITUS", sv.Name) ?? Icons.Portrait(body.bodyColor);
            SetCamera(BodyPrefab, sv.CameraDistance, sv.CameraHeight);
            var model = BodyPrefab.GetComponent<ModelLocator>().modelTransform;
            AttachTitus(model, sv, true);
            // the Imperial drop pod: optional, Titus arrives in the game's own pod without it
            try { DropPod.Build(body, pack); }
            catch (Exception e) { DropPod.Error = e.Message; Plugin.Log.LogError("drop pod could not be built: " + e); }

            // --- display (character select)
            DisplayPrefab = Prefabs.Clone(srcDisplay, sv.BodyName + "Display", false);
            var dm = DisplayPrefab.GetComponentInChildren<CharacterModel>(true);
            AttachTitus(dm ? dm.transform : DisplayPrefab.transform, sv, false);

            // --- skills
            var loc = BodyPrefab.GetComponent<SkillLocator>();
            // one family per slot; a slot's rows are its variants (the first is the default, the others are picked in the Loadout)
            var families = Families;
            foreach (var row in Sheets.Skills)
            {
                Tokens.Add(Tokens.SkillName(row.Id), row.Name);
                Tokens.Add(Tokens.SkillDesc(row.Id), row.Description);
                if (row.Slot == "passive")
                {
                    loc.passiveSkill = new SkillLocator.PassiveSkill { enabled = true, skillNameToken = Tokens.SkillName(row.Id), skillDescriptionToken = Tokens.SkillDesc(row.Id), icon = Icons.SkillLogo(row) };
                    continue;
                }
                // a bolt weapon's stock is its magazine: RoR2's ReloadSkillDef reloads it when empty or after a pause in fire
                var bolter = Sheets.Bolter.FirstOrDefault(b => b.Id == row.Id);
                bool magazine = bolter != null;
                var def = magazine ? ScriptableObject.CreateInstance<ReloadSkillDef>() : ScriptableObject.CreateInstance<SkillDef>();
                if (def is ReloadSkillDef rel)
                {
                    rel.reloadState = new SerializableEntityStateType(typeof(States.ReloadBoltRifle));
                    rel.reloadInterruptPriority = InterruptPriority.Any;   // only when the rifle is idle
                    rel.graceDuration = bolter.ReloadGrace;
                    if (!reloadRegistered) { reloadRegistered = true; pack.entityStateTypes.Add(new[] { typeof(States.ReloadBoltRifle) }); }
                }
                def.skillName = "TITUS_" + row.Id;
                (def as ScriptableObject).name = def.skillName;
                def.skillNameToken = Tokens.SkillName(row.Id);
                def.skillDescriptionToken = Tokens.SkillDesc(row.Id);
                def.keywordTokens = row.Keywords == "none" ? Array.Empty<string>() : row.Keywords.Split(',');
                def.icon = Icons.SkillLogo(row);
                def.activationStateMachineName = row.StateMachine;
                var type = typeof(Content).Assembly.GetType(row.State, true);
                def.activationState = new SerializableEntityStateType(type);
                def.interruptPriority = (InterruptPriority)Enum.Parse(typeof(InterruptPriority), row.Interrupt);
                def.baseRechargeInterval = row.Cooldown;
                def.baseMaxStock = Mathf.Max(1, (int)row.MaxStock);
                def.rechargeStock = def.baseMaxStock; def.requiredStock = 1; def.stockToConsume = row.Slot == "primary" ? 0 : 1;
                if (magazine) { def.rechargeStock = 0; def.baseRechargeInterval = 0f; def.stockToConsume = 0; }   // the fire state takes one per bolt
                def.isCombatSkill = row.IsCombat;
                def.canceledFromSprinting = row.CanceledFromSprinting;
                def.cancelSprintingOnActivation = row.CancelSprinting;
                def.mustKeyPress = row.MustKeyPress;
                def.beginSkillCooldownOnSkillEnd = row.Slot == "special";
                def.fullRestockOnAssign = true;
                pack.skillDefs.Add(new[] { def });
                pack.entityStateTypes.Add(new[] { type });
                SkillDefs[row.Id] = def;
                var variant = new SkillFamily.Variant { skillDef = def, viewableNode = new ViewablesCatalog.Node(def.skillNameToken, false, null) };
                if (families.TryGetValue(row.Slot, out var have)) { have.variants = have.variants.Concat(new[] { variant }).ToArray(); continue; }
                var fam = ScriptableObject.CreateInstance<SkillFamily>();
                (fam as ScriptableObject).name = "Titus" + row.Slot + "Family";
                fam.variants = new[] { variant };
                families[row.Slot] = fam;
                pack.skillFamilies.Add(new[] { fam });
                GenericSkill gs = row.Slot == "primary" ? loc.primary : row.Slot == "secondary" ? loc.secondary : row.Slot == "utility" ? loc.utility : loc.special;
                typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(gs, fam);
            }
            try { TitusArmour.BuildSkills(pack, BodyPrefab); Took("TitusArmour"); }
            catch (Exception e) { TitusArmour.Error = e.ToString(); TitusArmour.Slots.Clear(); Plugin.Log.LogError("Titus's armour rows could not be built: " + e); }

            // --- survivor
            Survivor = ScriptableObject.CreateInstance<SurvivorDef>();
            (Survivor as ScriptableObject).name = sv.Id;
            Survivor.cachedName = sv.Id;
            Survivor.bodyPrefab = BodyPrefab;
            Survivor.displayPrefab = DisplayPrefab;
            if (!DisplayPrefab.GetComponent<KeyLight>()) DisplayPrefab.AddComponent<KeyLight>();
            Survivor.displayNameToken = "TITUS_NAME";
            Survivor.descriptionToken = Tokens.Add("TITUS_DESCRIPTION", sv.Description);
            Survivor.outroFlavorToken = Tokens.Add("TITUS_OUTRO", sv.Outro);
            Survivor.mainEndingEscapeFailureFlavorToken = Tokens.Add("TITUS_OUTRO_FAIL", "..and so he fell, his duty unfinished.");
            Survivor.primaryColor = body.bodyColor;
            Survivor.desiredSortPosition = sv.SortPosition;
            Survivor.hidden = false;
            pack.bodyPrefabs.Add(new[] { BodyPrefab });
            pack.survivorDefs.Add(new[] { Survivor });
            BodyCatalog.availability.CallWhenAvailable(() => BodyIndex = BodyCatalog.FindBodyIndex(BodyPrefab));
            Built = true;

            // --- the allies' drop pods, then Titus's squad (Gadriel and Chairon) and the Victrix Guard: optional, Titus works without them
            try { Pods.Build(pack); }
            catch (Exception e) { Plugin.Log.LogError("the allies' drop pods could not be built: " + e); }
            try { Allies.Build(pack, srcBody); Took("Allies"); }
            catch (Exception e) { Allies.Error = e.ToString(); Plugin.Log.LogError("the squad could not be built: " + e); }
            // --- the Dawn of War II Terminators (a survivor, and the allies): optional, needs Dawn of War II installed
            try { Dow2Terminator.Build(pack, srcBody, srcDisplay); Took("Dow2Terminator"); }
            catch (Exception e) { Dow2Terminator.Error = e.ToString(); Plugin.Log.LogError("the Terminator could not be built: " + e); }

            // --- Tyranids
            try { Tyranids.Build(pack); Took("Tyranids"); }
            catch (Exception e) { Tyranids.Error = e.ToString(); Plugin.Log.LogError("Tyranids could not be built: " + e); }
            // --- the Dawn of War II heroes (Martellus, Avitus, Diomedes, Orion, Angelos): optional, need Dawn of War II
            try { Dow2Heroes.Build(pack, srcBody); Took("Dow2Heroes"); }
            catch (Exception e) { Plugin.Log.LogError("Dawn of War II heroes could not be built: " + e); }
            try { Dreadnought.Build(pack); Took("Dreadnought"); }
            catch (Exception e) { Dreadnought.Error = e.ToString(); Plugin.Log.LogError("Dreadnought could not be built: " + e); }
            try { Calgar.Build(pack); Took("Calgar"); }
            catch (Exception e) { Calgar.Error = e.ToString(); Plugin.Log.LogError("Marneus Calgar could not be built: " + e); }
            try { Helbrute.Build(pack); Took("Helbrute"); }
            catch (Exception e) { Helbrute.Error = e.ToString(); Plugin.Log.LogError("Helbrute could not be built: " + e); }

            // --- muzzle flashes, blasts, blows and the rest of the battlefield (effects sheet)
            try { WarFx.Build(pack); Took("WarFx"); }
            catch (Exception e) { Plugin.Log.LogError("the battlefield effects could not be built: " + e); }
            try { Rally.Build(pack); Took("Rally"); }
            catch (Exception e) { Plugin.Log.LogError("the commanders' buffs could not be built: " + e); }

            // --- what every enemy shoots (after the enemies: a row whose unit is not there is left out)
            try { Projectiles.Build(pack); Took("Projectiles"); }
            catch (Exception e) { Projectiles.Error = e.ToString(); Plugin.Log.LogError("the enemies' projectiles could not be built, they keep their base monsters': " + e); }

            // --- what their bodies throw up where they are hit: blood or sparks (after the effects)
            try
            {
                Surfaces.Build(pack);
                foreach (var b in pack.bodyPrefabs)
                {
                    var kind = Tyranids.All.FirstOrDefault(k => k.Body == b);
                    var ml = b ? b.GetComponent<ModelLocator>() : null;
                    if (ml) Surfaces.On(ml.modelTransform, kind != null && WarFx.Flesh(kind.Row.Id));
                    // the hidden stock body's own footsteps throw brown cartoon puffs of their own (Tread.cs does ours); the handler itself
                    // stays, since it is what tells the body which ground it is on
                    if (b) foreach (var f in b.GetComponentsInChildren<FootstepHandler>(true)) f.enableFootstepDust = false;
                }
            }
            catch (Exception e) { Plugin.Log.LogError("the bodies' own hit effects could not be built: " + e); }

            // --- the Vox Relay: one shrine whose menu sells every registered ally (after all of them have registered above)
            try { Shop.Build(pack); Took("Shop"); }
            catch (Exception e) { Plugin.Log.LogError("Vox Relay could not be built: " + e); }

            // --- artifacts (lobby toggles)
            foreach (var row in Sheets.Artifacts)
            {
                if (!row.Enabled) continue;
                // a faction none of whose enemies could be built (the Orks and the Eldar without Dawn of War II): its artifact would
                // take the game's monsters off every stage and put nothing in their place
                if (!Tyranids.All.Any(b => Tyranids.InFaction(b.Row, row.Controls))) { Plugin.Log.LogInfo(row.Name + " left out: none of its enemies are here"); continue; }
                var a = ScriptableObject.CreateInstance<ArtifactDef>();
                a.cachedName = "TitusDropsIn" + row.Id;
                (a as ScriptableObject).name = a.cachedName;
                a.nameToken = Tokens.Add("TITUS_ARTIFACT_" + row.Id + "_NAME", row.Name);
                a.descriptionToken = Tokens.Add("TITUS_ARTIFACT_" + row.Id + "_DESC", row.Description);
                a.smallIconSelectedSprite = Icons.Artifact(row, true);
                a.smallIconDeselectedSprite = Icons.Artifact(row, false);
                pack.artifactDefs.Add(new[] { a });
                FactionArtifacts[row.Controls] = a;
                if (row.Controls == "tyranids") HiveFleet = a;
                if (row.Controls == "thousand_sons") ThousandSons = a;
            }

            // Everything above is numbered by the game, and every player needs the same numbers: with Dawn of War II there is more of it
            // than without. The game compares this list as someone joins; a mismatch is refused there, naming the lines that differ.
            Skins.DoneLoading();
            bool dow2 = Dow2Files.Indexed;
            NetworkModCompatibilityHelper.networkModList = NetworkModCompatibilityHelper.networkModList.Concat(new[]
                { $"{Plugin.Guid} {Plugin.Version} ({pack.bodyPrefabs.Length} characters, Dawn of War II {(dow2 ? "installed" : "not installed")})" }).ToArray();
        }

        /// <summary>Artifact of the Hive Fleet: Tyranids join the stage's monsters only while it is on.</summary>
        public static ArtifactDef HiveFleet;
        /// <summary>Artifact of the Thousand Sons: the Thousand Sons replace the stage's monsters (alongside the Tyranids when both are on).</summary>
        public static ArtifactDef ThousandSons;
        /// <summary>Each faction's artifact (artifacts.controls -> its ArtifactDef).</summary>
        public static readonly Dictionary<string, ArtifactDef> FactionArtifacts = new Dictionary<string, ArtifactDef>();
        static bool reloadRegistered;

        static void AttachTitus(Transform model, SurvivorRow sv, bool isBody)
        {
            // every look (Titus, then each chapter skin) is its own SM2 model under one holder; a skin switches its model on
            var holder = new GameObject("SM2Models").transform;
            holder.SetParent(model, false);
            float s = sv.Height / 2.62f; // Titus (and an intercessor) stands 2.62 m in Space Marine 2
            Vector3 ls = model.lossyScale;
            GameObject Add(GameObject template, string name)
            {
                var go = UnityEngine.Object.Instantiate(template, holder);
                go.name = name;
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = new Vector3(s / ls.x, s / ls.y, s / ls.z);
                // bolt rifle and chainsword are part of the prefab, so the skins and CharacterModel list their renderers too
                TitusVisual.AttachWeapons(go.transform);
                go.AddComponent<TitusVisual>().IsDisplay = !isBody;
                return go;
            }
            var looks = new List<(GameObject go, string id, string name, Color color, string insignia)> { (Add(TitusTemplate, "SM2Titus"), "DEFAULT", "Ultramarines", new Color(sv.Color.x, sv.Color.y, sv.Color.z), sv.Insignia) };
            foreach (var sk in Skins.All)
            {
                var go = Add(sk.Template, "SM2Skin_" + sk.Row.Id);
                go.SetActive(false);
                looks.Add((go, sk.Row.Id, sk.Row.Name, new Color(sk.Row.Icon.x, sk.Row.Icon.y, sk.Row.Icon.z), sk.Row.Insignia));
            }
            foreach (var look in looks) { var wear = look.go.AddComponent<TitusArmourWear>(); wear.LookId = look.id; wear.IsDisplay = !isBody; }
            HideOriginal(model, holder);
            // the game's muzzles were on the hidden model's pistols: bolts, tracers and flashes now leave from the bolt rifle's tip
            // (TitusVisual keeps this node there)
            var muzzle = new GameObject(TitusVisual.MuzzleName).transform;
            muzzle.SetParent(model, false);
            var cl = model.GetComponent<ChildLocator>();
            var pairsField = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (cl && pairsField?.GetValue(cl) is ChildLocator.NameTransformPair[] pairs)
            {
                for (int i = 0; i < pairs.Length; i++)
                    if (pairs[i].name == "MuzzleRight" || pairs[i].name == "MuzzleLeft" || pairs[i].name == "MuzzleCenter") pairs[i].transform = muzzle;
                pairsField.SetValue(cl, pairs);
            }
            CharacterModel.RendererInfo[] Infos(GameObject go) => go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => new CharacterModel.RendererInfo
            { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, ignoreOverlays = false }).ToArray();
            var cm = model.GetComponent<CharacterModel>();
            if (cm)
            {
                cm.baseRendererInfos = Infos(looks[0].go);
                cm.itemDisplayRuleSet = ScriptableObject.CreateInstance<ItemDisplayRuleSet>();
                cm.baseLightInfos = Array.Empty<CharacterModel.LightInfo>();
            }
            var skin = model.GetComponent<ModelSkinController>() ?? model.gameObject.AddComponent<ModelSkinController>();
            var defs = new List<SkinDef>();
            foreach (var look in looks)
            {
                var prm = ScriptableObject.CreateInstance<SkinDefParams>();
                prm.name = "TitusSkinParams" + look.id + (isBody ? "" : "Display");
                prm.rendererInfos = Infos(look.go);
                prm.gameObjectActivations = looks.Select(o => new SkinDefParams.GameObjectActivation { gameObject = o.go, shouldActivate = o.go == look.go }).ToArray();
                var def = ScriptableObject.CreateInstance<SkinDef>();
                def.name = "skinTitus" + look.id + (isBody ? "" : "Display");
                def.nameToken = Tokens.Add("TITUS_SKIN_" + look.id + "_NAME", look.name);
                def.rootObject = model.gameObject;
                def.skinDefParams = prm;
                def.skinDefParamsAddress = new AssetReferenceT<SkinDefParams>("");
                def.baseSkins = Array.Empty<SkinDef>();
                def.icon = Icons.SkinIcon(look.color, look.insignia);
                defs.Add(def);
            }
            skin.skins = defs.ToArray();
        }

        /// <summary>A squad member's SM2 model on a copy of the game's Commando body: one look, Titus's weapons and clips.</summary>
        public static void AttachSquad(Transform model, GameObject template, AlliesRow row)
        {
            var holder = new GameObject("SM2Models").transform;
            holder.SetParent(model, false);
            float s = row.Height / 2.62f;
            Vector3 ls = model.lossyScale;
            var go = UnityEngine.Object.Instantiate(template, holder);
            go.name = "SM2" + row.Id;
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(s / ls.x, s / ls.y, s / ls.z);
            TitusVisual.AttachWeapons(go.transform);
            var tv = go.AddComponent<TitusVisual>(); tv.IsAlly = true; tv.MeleeOnly = row.MeleeOnly;
            HideOriginal(model, holder);
            var muzzle = new GameObject(TitusVisual.MuzzleName).transform;
            muzzle.SetParent(model, false);
            var cl = model.GetComponent<ChildLocator>();
            var pairsField = typeof(ChildLocator).GetField("transformPairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (cl && pairsField?.GetValue(cl) is ChildLocator.NameTransformPair[] pairs)
            {
                for (int i = 0; i < pairs.Length; i++)
                    if (pairs[i].name == "MuzzleRight" || pairs[i].name == "MuzzleLeft" || pairs[i].name == "MuzzleCenter") pairs[i].transform = muzzle;
                pairsField.SetValue(cl, pairs);
            }
            var infos = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => new CharacterModel.RendererInfo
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
            prm.name = "TitusAllySkinParams" + row.Id;
            prm.rendererInfos = infos;
            prm.gameObjectActivations = new[] { new SkinDefParams.GameObjectActivation { gameObject = go, shouldActivate = true } };
            var def = ScriptableObject.CreateInstance<SkinDef>();
            def.name = "skinTitusAlly" + row.Id;
            def.nameToken = Tokens.Add("TITUS_ALLY_" + row.Id + "_SKIN", row.Name);
            def.rootObject = model.gameObject;
            def.skinDefParams = prm;
            def.skinDefParamsAddress = new AssetReferenceT<SkinDefParams>("");
            def.baseSkins = Array.Empty<SkinDef>();
            def.icon = Icons.SkinIcon(new Color(row.Color.x, row.Color.y, row.Color.z), Sheets.Survivor[0].Insignia);
            skin.skins = new[] { def };
        }

        /// <summary>The cloned game model keeps running (its animator drives hitboxes and timings) but draws nothing.</summary>
        public static void HideOriginal(Transform model, Transform keep)
        {
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                if (!r.transform.IsChildOf(keep)) { r.enabled = false; r.forceRenderingOff = true; }
            foreach (var p in model.GetComponentsInChildren<ParticleSystem>(true))
                if (!p.transform.IsChildOf(keep)) { var em = p.emission; em.enabled = false; }
            foreach (var l in model.GetComponentsInChildren<Light>(true))
                if (!l.transform.IsChildOf(keep)) l.enabled = false;
        }

        /// <summary>Risk of Rain 2's own lit character material (HG Standard), to put SM2 textures on.</summary>
        public static Material TemplateMaterial(GameObject srcBody)
        {
            const string hg = "Hopoo Games/Deferred/Standard";
            foreach (var key in new[] { "RoR2/Base/Commando/matCommandoDualies.mat", "RoR2/Base/Commando/matCommando.mat" })
            {
                try { var m = Addressables.LoadAssetAsync<Material>(key).WaitForCompletion(); if (m && m.shader && m.shader.name == hg) return m; } catch { }
            }
            foreach (var r in srcBody.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial && r.sharedMaterial.shader && r.sharedMaterial.shader.name == hg) return r.sharedMaterial;
            Shader shader = null;
            try { shader = Addressables.LoadAssetAsync<Shader>("RoR2/Base/Shaders/HGStandard.shader").WaitForCompletion(); } catch { }
            if (!shader) shader = Shader.Find(hg);
            if (!shader) shader = Shader.Find("Standard");
            return new Material(shader);
        }

        static void SetCamera(GameObject body, float distance, float height)
        {
            var ctp = body.GetComponent<CameraTargetParams>();
            if (!ctp || !ctp.cameraParams) return;
            var p = UnityEngine.Object.Instantiate(ctp.cameraParams);
            p.name = "ccpTitus";
            var v = p.data.idealLocalCameraPos;
            v.value = new Vector3(0f, height, distance);
            p.data.idealLocalCameraPos = v;
            ctp.cameraParams = p;
        }
    }

    public static class Prefabs
    {
        static Transform holder;
        public static Transform Holder
        {
            get
            {
                if (!holder)
                {
                    var go = new GameObject("TitusDropsInPrefabs");
                    go.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    go.hideFlags = HideFlags.HideAndDontSave;
                    holder = go.transform;
                }
                return holder;
            }
        }

        public static GameObject Clone(GameObject src, string name, bool networked)
        {
            var go = UnityEngine.Object.Instantiate(src, Holder);
            go.name = name;
            var ni = go.GetComponent<NetworkIdentity>();
            if (ni)
            {
                if (networked) Identify(ni, name);
                else UnityEngine.Object.DestroyImmediate(ni);
            }
            return go;
        }

        /// <summary>An empty networked prefab (the host's NetworkServer.Spawn makes it on every machine).</summary>
        public static GameObject Networked(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Holder, false);
            Identify(go.AddComponent<NetworkIdentity>(), name);
            return go;
        }

        /// <summary>The same asset id on every machine: made from the mod's id and the prefab's name.</summary>
        static void Identify(NetworkIdentity ni, string name)
        {
            using (var md5 = MD5.Create())
            {
                var hex = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(Plugin.Guid + name))).Replace("-", "");
                typeof(NetworkIdentity).GetField("m_AssetId", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ni, NetworkHash128.Parse(hex));
            }
        }
    }
}
