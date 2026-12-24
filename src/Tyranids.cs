using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RoR2;
using RoR2.ContentManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace TitusDropsIn
{
    public static class Tyranids
    {
        public sealed class Built { public EnemiesRow Row; public GameObject Body, Master, Template; public CharacterSpawnCard Card; public Sm2Model.Stats Stats; public TyranidFit.Info Fit; }
        public static readonly List<Built> All = new List<Built>();
        public static string Error;
        public static int CardsAdded, PoolsTouched, CardsRemoved;
        /// <summary>Test mode: monsters (not Tyranids) that started while the artifact was on, and their names.</summary>
        public static int OthersSpawned;
        public static readonly List<string> OtherNames = new List<string>();

        public static void Init()
        {
            CharacterBody.onBodyStartGlobal += b =>
            {
                try
                {
                    if (!b || !b.teamComponent || b.teamComponent.teamIndex != TeamIndex.Monster || !AnyOn || Of(b.bodyIndex) != null) return;
                    // what an elite Tyranid leaves behind is the game's elite at work, not a monster in the pool: a Mending elite's
                    // healing orb (AffixEarthHealerBody, counted once as "1 other monster"), a Malachite elite's urchins
                    string bn = b.name.Replace("(Clone)", "");
                    if (bn.StartsWith("Affix", StringComparison.Ordinal) || bn == "UrchinTurretBody") return;
                    OthersSpawned++;
                    if (OtherNames.Count < 12) OtherNames.Add(b.name.Replace("(Clone)", ""));
                }
                catch { }
            };
        }

        public static void Build(ContentPack pack)
        {
            pack.entityStateTypes.Add(new[] { typeof(States.TyranidDeath) });
            try { BuildEruption(pack); }
            catch (Exception e) { Plugin.Log.LogWarning("Carnifex eruption: " + e.Message); }
            bool dow2 = false; try { dow2 = Dow2Files.EnsureIndexed(); } catch { }
            if (!dow2) Plugin.Log.LogInfo($"{Sheets.Enemies.Count(r => r.Source == "dow2")} Dawn of War II enemies left out: {Dow2Files.Error ?? "not found"} (optional)");
            foreach (var row in Sheets.Enemies)
            {
                if (row.Source == "dow2" && !dow2) continue;
                // one creature that cannot be built leaves the rest standing
                try { BuildRow(pack, row); }
                catch (Exception e) { Error = (Error == null ? "" : Error + "; ") + row.Id + ": " + e.Message; Plugin.Log.LogError($"{row.Name} could not be built: {e}"); }
            }
        }

        static void BuildRow(ContentPack pack, EnemiesRow row)
        {
            // a Dawn of War II unit (the Orks, the Eldar, most of the Black Crusade): built from the player's DoW II, pooled the same way
            if (row.Source == "dow2") { All.Add(Dow2Enemies.Build(pack, row)); return; }
            {
                var b = new Built { Row = row, Stats = new Sm2Model.Stats() };
                var t0 = DateTime.Now;
                b.Template = Sm2Model.Build(row.Model, row.Include, row.Exclude, (int)row.TextureMax, b.Stats, out _,
                    materialFor: tex => Sm2Model.DetailMaterial(tex, (int)row.TextureMax, (int)row.NormalMax, b.Stats), tangents: true, lod: Sm2Model.Detail(row.Lod));
                b.Template.transform.SetParent(Prefabs.Holder, false);
                Arm(b.Template.transform, row, b.Stats);
                foreach (var c in new[] { row.IdleClip, row.RunClip, row.SprintClip, row.DeathClip }.Concat(Sheets.TyranidActions.Where(a => a.Enemy == row.Id).Select(a => a.Clip))) Clips.Get(c);

                var srcBody = Addressables.LoadAssetAsync<GameObject>(row.CloneBody).WaitForCompletion();
                var srcMaster = Addressables.LoadAssetAsync<GameObject>(row.CloneMaster).WaitForCompletion();
                var srcCard = Addressables.LoadAssetAsync<CharacterSpawnCard>(row.CloneSpawnCard).WaitForCompletion();

                b.Body = Prefabs.Clone(srcBody, row.BodyName, true);
                var body = b.Body.GetComponent<CharacterBody>();
                Tyranids.QuickSpawn(b.Body);
                string key = "TITUS_TYR_" + row.Id;
                body.baseNameToken = Tokens.Add(key + "_NAME", row.Name);
                body.subtitleNameToken = Tokens.Add(key + "_SUBTITLE", row.Subtitle);
                body.baseMaxHealth = row.Health; body.levelMaxHealth = row.LevelHealth;
                body.baseDamage = row.Damage; body.levelDamage = row.LevelDamage;
                body.baseArmor = row.Armor; body.baseMoveSpeed = row.MoveSpeed;
                body.isChampion = row.IsChampion;
                body.bodyColor = new Color(row.Color.x, row.Color.y, row.Color.z);
                body.portraitIcon = Icons.FactionPortrait(row, body.bodyColor);
                var model = b.Body.GetComponent<ModelLocator>().modelTransform;
                var skin = model.GetComponent<ModelSkinController>();
                string animNote = Animate(model, skin);
                if (skin) UnityEngine.Object.DestroyImmediate(skin);
                var pivot = new GameObject("SM2Pivot").transform;
                pivot.SetParent(model, false);
                var inst = UnityEngine.Object.Instantiate(b.Template, pivot);
                inst.name = "SM2" + row.Id;
                inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity;
                float s = row.Scale;
                Vector3 ls = model.lossyScale;
                inst.transform.localScale = new Vector3(s / ls.x, s / ls.y, s / ls.z);
                var vis = inst.AddComponent<TyranidVisual>();
                vis.RowId = row.Id;
                Content.HideOriginal(model, pivot);
                b.Fit = TyranidFit.Apply(b.Body, model, pivot, inst.transform, row, vis);
                Printing(model);
                // the hidden model's animator times the base monster's strikes (its hitbox curves). Nothing of it is ever drawn, so
                // Unity would stop running it and those strikes would never land
                foreach (var an in model.GetComponentsInChildren<Animator>(true)) an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var cm = model.GetComponent<CharacterModel>();
                if (cm)
                {
                    cm.baseRendererInfos = inst.GetComponentsInChildren<Renderer>(true).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).Select(r => new CharacterModel.RendererInfo
                    { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On }).ToArray();
                    cm.baseLightInfos = Array.Empty<CharacterModel.LightInfo>();
                    cm.itemDisplayRuleSet = ScriptableObject.CreateInstance<ItemDisplayRuleSet>();
                }
                var death = b.Body.GetComponent<CharacterDeathBehavior>();
                if (death && row.Corpse) death.deathState = new EntityStates.SerializableEntityStateType(typeof(States.TyranidDeath));

                b.Master = Prefabs.Clone(srcMaster, row.MasterName, true);
                b.Master.GetComponent<CharacterMaster>().bodyPrefab = b.Body;
                var drop = new HashSet<string>(row.DropDrivers.Split(','));
                foreach (var d in b.Master.GetComponents<RoR2.CharacterAI.AISkillDriver>()) if (drop.Contains(d.customName)) UnityEngine.Object.DestroyImmediate(d);
                if (Mathf.Abs(row.DriverScale - 1f) > 0.01f)
                    foreach (var d in b.Master.GetComponents<RoR2.CharacterAI.AISkillDriver>())
                    {
                        // closes in to its own reach, not the base monster's
                        if (d.maxDistance <= 30f) d.maxDistance *= row.DriverScale;
                        if (d.minDistance > 0f && d.minDistance <= 30f) d.minDistance *= row.DriverScale;
                    }

                b.Card = UnityEngine.Object.Instantiate(srcCard);
                b.Card.name = "csc" + row.Id;
                b.Card.prefab = b.Master;
                b.Card.directorCreditCost = (int)row.Cost;
                pack.bodyPrefabs.Add(new[] { b.Body });
                pack.masterPrefabs.Add(new[] { b.Master });
                All.Add(b);
                Plugin.Log.LogInfo($"{row.Name} built from Space Marine 2 in {(DateTime.Now - t0).TotalSeconds:0.0}s: {b.Stats.Meshes} meshes, {b.Stats.Triangles} triangles, {b.Stats.Textures} textures + {b.Stats.Normals} normal maps + {b.Stats.Glows} glow maps ({b.Stats.Shared} shared), idle pose {(b.Fit.Max.y - b.Fit.Min.y) * s:0.0} m tall, {b.Fit.HurtBoxes} hurtboxes, {animNote}; {b.Fit.Children}" +
                    (b.Stats.Missing.Count > 0 ? "; missing: " + string.Join(", ", b.Stats.Missing.Take(4)) : ""));
            }
        }

        /// <summary>
        /// The SM2 weapons the row puts in its hands (weaponRight / weaponLeft = model:meshes-left-out), on the model's own GUN_R / GUN_L
        /// sockets as Titus holds his; each weapon's 'tip' is renamed tipR / tipL so the row and its attacks can shoot from it.
        /// </summary>
        static void Arm(Transform template, EnemiesRow row, Sm2Model.Stats stats)
        {
            foreach (var (spec, socketName, tipName) in new[] { (row.WeaponRight, "GUN_R", "tipR"), (row.WeaponLeft, "GUN_L", "tipL") })
            {
                if (string.IsNullOrEmpty(spec) || spec == "none") continue;
                var parts = spec.Split(new[] { ':' }, 2);
                // (a model with no GUN_R carries its gun on Gun_pose: the Helbrute's plasma cannon)
                var socket = TitusVisual.FindDeep(template, socketName) ?? (socketName == "GUN_R" ? TitusVisual.FindDeep(template, "Gun_pose") : null);
                if (!socket) { Plugin.Log.LogWarning($"{row.Name}: no {socketName} socket for {parts[0]}"); continue; }
                GameObject w;
                try { w = Sm2Model.Build(parts[0], "*", parts.Length > 1 ? parts[1] : "none", (int)row.TextureMax, stats, out _, false); }
                catch (Exception e)
                {
                    // a weapon with no skeleton of its own (a sorcerer's staff): its meshes as a plain prop
                    Plugin.Log.LogInfo($"{row.Name}: {parts[0]} as a prop ({e.Message})");
                    try { w = DropPod.BuildProp(parts[0], (int)row.TextureMax, stats, parts[0]); }
                    catch (Exception e2) { Plugin.Log.LogWarning($"{row.Name}: {parts[0]} not built: {e2.Message}"); continue; }
                }
                w.name = "Weapon" + tipName.Substring(3);
                w.transform.SetParent(socket, false);
                w.transform.localPosition = Vector3.zero; w.transform.localRotation = Quaternion.identity; w.transform.localScale = Vector3.one;
                var tip = TitusVisual.FindDeep(w.transform, "tip");
                if (tip) tip.name = tipName;
            }
        }

        /// <summary>
        /// The base monster's animator gets its controller and avatar from its skin component as it spawns. That component goes (its
        /// skins would bring the game's own meshes back), so both are put on the prefab here: the controller's curves time every
        /// bite, slash, slam and spike. Without it they never landed.
        /// </summary>
        internal static string Animate(Transform model, ModelSkinController skin)
        {
            var an = model.GetComponent<Animator>() ?? model.GetComponentInChildren<Animator>(true);
            if (!an) return "no animator";
            T Load<T>(string addressField, string directField) where T : UnityEngine.Object
            {
                if (!skin) return null;
                var direct = AccessTools.Field(typeof(ModelSkinController), directField)?.GetValue(skin) as T;
                if (direct) return direct;
                var address = AccessTools.Field(typeof(ModelSkinController), addressField)?.GetValue(skin) as AssetReference;
                return address != null && address.RuntimeKeyIsValid() ? Addressables.LoadAssetAsync<T>(address.RuntimeKey).WaitForCompletion() : null;
            }
            if (!an.avatar) an.avatar = Load<Avatar>("_avatarAddress", "_avatar");
            if (!an.runtimeAnimatorController) an.runtimeAnimatorController = Load<RuntimeAnimatorController>("_animatorControllerAddress", "_animatorController");
            return an.runtimeAnimatorController ? "timed by " + an.runtimeAnimatorController.name : "NO animator controller";
        }

        /// <summary>The Carnifex drives its talons into the ground and the ground bursts under its prey: the Stone Titan's fist projectile without the stone fist.</summary>
        public static GameObject StoneFist, Eruption;
        static void BuildEruption(ContentPack pack)
        {
            StoneFist = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Titan/TitanPreFistProjectile.prefab").WaitForCompletion();
            var fistEffect = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Titan/TitanFistEffect.prefab").WaitForCompletion();
            var burst = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab").WaitForCompletion();
            var go = Prefabs.Clone(StoneFist, "SM2CarnifexEruption", true);
            var swapped = new List<string>();
            foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true))
                foreach (var f in c.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                    if (f.FieldType == typeof(GameObject) && f.GetValue(c) is GameObject g && g == fistEffect) { f.SetValue(c, burst); swapped.Add(c.GetType().Name + "." + f.Name); }
            if (swapped.Count == 0) throw new Exception("the stone fist is not where it was");
            pack.projectilePrefabs.Add(new[] { go });
            Eruption = go;
            Plugin.Log.LogInfo("Carnifex eruption: stone fist taken out of " + string.Join(", ", swapped));
        }

        /// <summary>The base monster's spawn effect draws it in from the ground up to that monster's height; a Tyranid taller than that stayed cut off, so it shows whole.</summary>
        static void Printing(Transform model)
        {
            foreach (var pc in model.GetComponentsInChildren<PrintController>(true))
            {
                float up = pc.maxPrintHeight >= pc.startingPrintHeight ? 1f : -1f;
                pc.maxPrintHeight += up * 60f;
                pc.startingPrintHeight = pc.maxPrintHeight;
                pc.startingPrintBias = pc.maxPrintBias;
            }
        }

        /// <summary>
        /// A body cloned from the Beetle starts in its main state: the beetle's spawn is a burrow out of the ground that keeps it idle
        /// for seconds, and these models have no such animation (they stood still in the open, then started fighting).
        /// </summary>
        internal static void QuickSpawn(GameObject body)
        {
            foreach (var esm in body.GetComponents<EntityStateMachine>())
            {
                var t = esm.initialStateType.stateType;
                if (t != null && t.FullName == "EntityStates.BeetleMonster.SpawnState" && esm.mainStateType.stateType != null) esm.initialStateType = esm.mainStateType;
            }
        }

        public static Built Of(BodyIndex index) => All.FirstOrDefault(b => b.Body && BodyCatalog.FindBodyIndex(b.Body) == index);
        public static Built Of(string id) => All.FirstOrDefault(b => b.Row.Id == id);

        /// <summary>While the Artifact of the Hive Fleet is on (and the config switch allows it), Tyranids are among the monsters (its swarm too).</summary>
        public static bool Enabled => On("tyranids");

        /// <summary>Whether the artifact that brings a faction's enemies (artifacts.controls) is on.</summary>
        public static bool On(string faction) =>
            Plugin.CfgTyranids.Value && (!Plugin.CfgFactions.TryGetValue(faction, out var sw) || sw.Value)
            && Content.FactionArtifacts.TryGetValue(faction, out var a) && a && RunArtifactManager.instance && RunArtifactManager.instance.IsArtifactEnabled(a);

        /// <summary>The factions a row fights for (enemies.faction, comma-separated: SM2's cultists serve the Thousand Sons and the Black Crusade alike).</summary>
        public static string[] FactionsOf(EnemiesRow r) => (r.Faction ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        public static bool InFaction(EnemiesRow r, string faction) => FactionsOf(r).Contains(faction);

        /// <summary>The factions whose artifact is on: their enemies, and only theirs, make up the stage's monsters.</summary>
        public static HashSet<string> Active() => new HashSet<string>(Content.FactionArtifacts.Keys.Where(On));
        public static bool AnyOn => Content.FactionArtifacts.Keys.Any(On);

        public static int BossPoolAdded;
        public static void AddTo(DirectorCardCategorySelection dccs) => AddTo(dccs, Active());
        public static void AddTo(DirectorCardCategorySelection dccs, bool enabled) => AddTo(dccs, enabled ? new HashSet<string> { "tyranids" } : new HashSet<string>());

        /// <summary>
        /// Makes the stage's monster categories Tyranid-only (called as the stage builds its selection, so family events, the
        /// teleporter boss and combat shrines all draw from it): every other card is taken out, then each Tyranid goes into its category.
        /// </summary>
        public static void AddTo(DirectorCardCategorySelection dccs, HashSet<string> factions)
        {
            if (All.Count == 0 || dccs == null) return;
            if (factions == null || factions.Count == 0)
            {
                // no faction artifact: the game's own monsters, with the rows marked bossPool among its Champions (the Helbrute as a
                // teleporter boss on any stage)
                if (!Plugin.CfgTyranids.Value) return;
                foreach (var b in All.Where(x => x.Row.BossPool && x.Card))
                {
                    int ci = dccs.FindCategoryIndexByName("Champions");
                    if (ci < 0) continue;
                    if (dccs.categories[ci].cards.Any(c => c.spawnCard == b.Card)) continue;
                    dccs.AddCard(ci, new DirectorCard { spawnCard = b.Card, selectionWeight = Mathf.Max(1, Mathf.RoundToInt(b.Row.Weight)), spawnDistance = DirectorCore.MonsterSpawnDistance.Standard, minimumStageCompletions = (int)b.Row.MinStage });
                    BossPoolAdded++;
                }
                return;
            }
            PoolsTouched++;
            var pool = All.Where(b => FactionsOf(b.Row).Any(factions.Contains)).ToList();
            var ours = new HashSet<SpawnCard>(pool.Select(b => (SpawnCard)b.Card));
            for (int i = 0; i < dccs.categories.Length; i++)
            {
                var cards = dccs.categories[i].cards ?? Array.Empty<DirectorCard>();
                var keep = cards.Where(c => c != null && c.spawnCard && ours.Contains(c.spawnCard)).ToArray();
                CardsRemoved += cards.Length - keep.Length;
                dccs.categories[i].cards = keep;
            }
            foreach (var b in pool)
            {
                int ci = dccs.FindCategoryIndexByName(b.Row.Category);
                if (ci < 0) ci = dccs.AddCategory(b.Row.Category, b.Row.CategoryWeight);
                if (dccs.categories[ci].cards.Any(c => c.spawnCard == b.Card)) continue;
                dccs.AddCard(ci, new DirectorCard { spawnCard = b.Card, selectionWeight = Mathf.Max(1, Mathf.RoundToInt(b.Row.Weight)), spawnDistance = DirectorCore.MonsterSpawnDistance.Standard, minimumStageCompletions = (int)b.Row.MinStage });
                CardsAdded++;
            }
        }

        public static int CardsIn(DirectorCardCategorySelection dccs, string faction = "tyranids") =>
            dccs == null ? 0 : All.Count(b => InFaction(b.Row, faction) && dccs.categories.Any(c => c.cards.Any(card => card.spawnCard == b.Card)));

        /// <summary>Cards in the selection that are none of the mod's enemies (0 while a faction's artifact is on).</summary>
        public static int OthersIn(DirectorCardCategorySelection dccs) =>
            dccs == null ? -1 : dccs.categories.Sum(c => (c.cards ?? Array.Empty<DirectorCard>()).Count(card => card != null && !All.Any(b => b.Card == card.spawnCard)));

        /// <summary>The rows of one faction.</summary>
        public static EnemiesRow[] Rows(string faction) => Sheets.Enemies.Where(r => InFaction(r, faction)).ToArray();
    }

    [HarmonyPatch(typeof(DirectorCardCategorySelection), nameof(DirectorCardCategorySelection.GenerateDirectorCardWeightedSelection))]
    static class SpawnPoolPatch
    {
        static readonly System.Reflection.FieldInfo field = AccessTools.Field(typeof(ClassicStageInfo), "modifiableMonsterCategories");
        public static DirectorCardCategorySelection Current;
        static void Prefix(DirectorCardCategorySelection __instance)
        {
            try
            {
                var csi = ClassicStageInfo.instance;
                if (!csi || field == null || !ReferenceEquals(field.GetValue(csi), __instance)) return;
                Current = __instance;
                Tyranids.AddTo(__instance);
            }
            catch (Exception e) { Plugin.Log.LogWarning("spawn pool: " + e.Message); }
        }
    }

    /// <summary>
    /// The swarm, shared by every enemy faction artifact (the Hive Fleet, the Thousand Sons, the Black Crusade, the Orks, the Eldar):
    /// while any of them is on, every combat director gets a bigger spawn budget and spends it as it comes in with no lulls
    /// (set as it wakes, at the start of a stage, a teleporter event or a shrine), and the monster team may have more members
    /// alive at once. One set of rules for all of them, the Hive Fleet's row in the artifacts sheet (the reference): several
    /// factions on together share the stage and the one cap. The game's own rules return as soon as every faction is off.
    /// </summary>
    public static class Swarm
    {
        static int defaultCap = -1;
        /// <summary>The directors set this stage, with the budget multiplier each had before (the game's own vary: 0.75 to 2).</summary>
        public static readonly Dictionary<CombatDirector, float> Directors = new Dictionary<CombatDirector, float>();
        /// <summary>The swarm rules every faction uses: the Hive Fleet's row.</summary>
        public static ArtifactsRow Row => Sheets.Artifacts.FirstOrDefault(r => r.Controls == "tyranids");
        public static int Cap => TeamCatalog.GetTeamDef(TeamIndex.Monster)?.softCharacterLimit ?? -1;
        public static int DefaultCap => defaultCap;
        public static int Live => Directors.Keys.Count(d => d);
        /// <summary>Directors set to spend as the money comes in (no waves), monsters the directors sent, and when.</summary>
        public static int Continuous, Spawns;
        public static readonly List<float> SpawnTimes = new List<float>();

        public static void Hook()
        {
            RunArtifactManager.onArtifactEnabledGlobal += (m, a) => { if (Content.FactionArtifacts.ContainsValue(a)) Apply(); };
            RunArtifactManager.onArtifactDisabledGlobal += (m, a) => { if (Content.FactionArtifacts.ContainsValue(a)) Apply(); };
            Run.onRunStartGlobal += _ => Apply();
            Stage.onServerStageBegin += _ => Apply();
            Run.onRunDestroyGlobal += _ => SetCap(false);
            // the team table loads its effects the first time it is asked for: at start-up, not in the middle of the first stage's
            // load (the game warns that can lock it up)
            RoR2Application.onLoad += () => TeamCatalog.GetTeamDef(TeamIndex.Monster);
        }

        public static void Apply() => SetCap(Tyranids.AnyOn);

        static void SetCap(bool on)
        {
            var td = TeamCatalog.GetTeamDef(TeamIndex.Monster);
            if (td == null) return;
            if (defaultCap < 0) defaultCap = td.softCharacterLimit;
            var r = Row;
            td.softCharacterLimit = on && r != null ? Mathf.Max(defaultCap, (int)r.MonsterCap) : defaultCap;
        }
    }

    [HarmonyPatch(typeof(CombatDirector), "Awake")]
    static class SwarmPatch
    {
        // before Awake: it turns creditMultiplier into its money waves
        static void Prefix(CombatDirector __instance)
        {
            try
            {
                if (!UnityEngine.Networking.NetworkServer.active || !Tyranids.AnyOn) return;   // any faction artifact: the one shared swarm
                var r = Swarm.Row;
                if (r == null) return;
                float before = __instance.creditMultiplier;
                __instance.creditMultiplier *= r.CreditMultiplier;
                __instance.maximumNumberToSpawnBeforeSkipping = Mathf.Max(__instance.maximumNumberToSpawnBeforeSkipping, (int)r.WaveSize);
                // no waves: the game's directors save up, send a wave, then rest 4.5-9 s; the swarm's spend as the money comes in
                // (one-wave directors - the teleporter boss, shrines - keep their own timing)
                if (!__instance.shouldSpawnOneWave)
                {
                    __instance.minSeriesSpawnInterval = Mathf.Min(__instance.minSeriesSpawnInterval, r.SeriesMin);
                    __instance.maxSeriesSpawnInterval = Mathf.Min(__instance.maxSeriesSpawnInterval, r.SeriesMax);
                    __instance.minRerollSpawnInterval = Mathf.Min(__instance.minRerollSpawnInterval, r.RerollMin);
                    __instance.maxRerollSpawnInterval = Mathf.Min(__instance.maxRerollSpawnInterval, r.RerollMax);
                    if (__instance.moneyWaveIntervals != null)
                        __instance.moneyWaveIntervals = __instance.moneyWaveIntervals.Select(w => new RangeFloat { min = w.min * r.MoneyWaveScale, max = w.max * r.MoneyWaveScale }).ToArray();
                    if (r.SkipCheap == 0f) __instance.skipSpawnIfTooCheap = false;
                    Swarm.Continuous++;
                }
                foreach (var gone in Swarm.Directors.Keys.Where(d => !d).ToList()) Swarm.Directors.Remove(gone);
                Swarm.Directors[__instance] = before;
                Swarm.Apply();
            }
            catch (Exception e) { Plugin.Log.LogWarning("swarm: " + e.Message); }
        }

        // every monster a director sends, timed (test mode: the swarm has no lulls)
        static void Postfix(CombatDirector __instance)
        {
            try
            {
                if (!UnityEngine.Networking.NetworkServer.active || __instance.onSpawnedServer == null) return;
                __instance.onSpawnedServer.AddListener(_ => { Swarm.Spawns++; if (Swarm.SpawnTimes.Count < 4000) Swarm.SpawnTimes.Add(Time.time); });
            }
            catch (Exception e) { Plugin.Log.LogWarning("swarm count: " + e.Message); }
        }
    }

    /// <summary>SM2 Tyranid model on a cloned monster: SM2 clips follow its movement and the states its base monster goes through.</summary>
    public sealed class TyranidVisual : MonoBehaviour
    {
        public string RowId;
        /// <summary>The clip player driving this model (a paired finisher's hit-stop holds both sides together).</summary>
        public ClipPlayer Player => player;
        /// <summary>Where shots leave from (moves between the weapon's tip and, say, the jaw with the attack); faces where it aims.</summary>
        public Transform Muzzle, WeaponTip, Pivot;
        EnemiesRow row;
        ClipPlayer player;
        CharacterBody body;
        EntityStateMachine[] machines;
        Dictionary<string, Transform> nodes;
        readonly Dictionary<EntityStateMachine, EntityStates.EntityState> last = new Dictionary<EntityStateMachine, EntityStates.EntityState>();
        readonly Dictionary<EntityStateMachine, TyranidActionsRow> playing = new Dictionary<EntityStateMachine, TyranidActionsRow>();
        Dictionary<string, TyranidActionsRow> actions;
        bool dead, victim;
        float fallSpeed, deadAt;
        public static int Spawned, Animated, Attacks;
        public static readonly HashSet<string> SeenIds = new HashSet<string>();
        public static readonly Dictionary<string, int> FramesById = new Dictionary<string, int>();      // test mode: most frames animated, per kind
        public static readonly Dictionary<string, float> HeightById = new Dictionary<string, float>();  // test mode: drawn height in metres, per kind
        Transform probe, probe2; Quaternion probeLast, probe2Last; int myFrames;
        public int Frames => myFrames;
        public float DeathLength => victim ? Mathf.Max(0.8f, victimEndsAt - Time.time + 0.5f) : player && row != null ? player.Length(row.DeathClip) + 0.4f : 1f;
        // a paired finisher: the victim's clip and Titus's share one origin, so the model is drawn onto Titus's root (and to his scale)
        Transform alignTo; float alignT0, victimEndsAt, followUntil; Vector3 fromPos, fromScale; Quaternion fromRot;
        /// <summary>Test mode: the victim clip playing, and how far the model is from Titus's root now.</summary>
        public string VictimClip = ""; public float AlignError = -1f;
        /// <summary>Test mode: finisher victims let go of Titus when his half ended.</summary>
        public static int Released;

        void Awake()
        {
            row = Sheets.Enemies.First(r => r.Id == RowId);
            nodes = TyranidFit.Nodes(transform);
            player = gameObject.AddComponent<ClipPlayer>();
            player.UpperRoot = row.UpperRoot;
            player.Init(nodes);
            // the clips' own ground speed at this size, so feet plant instead of sliding
            player.RunSpeedRef = row.RunSpeedRef * row.Scale; player.SprintSpeedRef = row.SprintSpeedRef * row.Scale;
            player.MinRate = 0.35f; player.MaxRate = 3f; player.BlendAt = 0.25f;   // up to 3x: a side or back walk kept up with a full-speed move
            string N(string c) => string.IsNullOrEmpty(c) || c == "none" ? null : c;
            // off the ground (a leap, a drop off a ledge): SM2's jump-down pose, held
            player.SetLocomotion(row.IdleClip, row.RunClip, N(row.SprintClip), row.Flying ? null : N(row.AirClip));
            // the run sideways and backwards, blended by how it moves against where it faces (a forward run slid sideways before)
            if (N(row.RunRightClip) != null || N(row.RunBackClip) != null || N(row.RunLeftClip) != null)
            {
                player.SetRunDirections(N(row.RunRightClip), N(row.RunBackClip), N(row.RunLeftClip),
                    row.RunRightSpeedRef * row.Scale, row.RunBackSpeedRef * row.Scale, row.RunLeftSpeedRef * row.Scale);
                for (int k = 0; k < 3; k++) player.DirPhase[k + 1] = TitusVisual.ClipTime(row.DirPhase, k);
            }
            noSideRun = (string.IsNullOrEmpty(row.RunRightClip) || row.RunRightClip == "none") && (string.IsNullOrEmpty(row.RunLeftClip) || row.RunLeftClip == "none");
            hasBackRun = !string.IsNullOrEmpty(row.RunBackClip) && row.RunBackClip != "none";
            feet = row.Feet == "none" ? new Transform[0] : row.Feet.Split(',').Select(n => nodes.TryGetValue(n.Trim(), out var f) ? f : null).Where(f => f).ToArray();
            footFloor = new float[feet.Length];
            for (int i = 0; i < footFloor.Length; i++) footFloor[i] = float.MaxValue;
            actions = Sheets.TyranidActions.Where(a => a.Enemy == RowId).ToDictionary(a => a.State);
            // the Imperium's own walkers and warriors carry their weight (the Tyranids keep SM2's stride)
            if (RowId == "DREADNOUGHT") Footwork.Attach(gameObject, player, Footwork.Dreadnought);
            else if (RowId == "VENERABLE_DREADNOUGHT") Footwork.Attach(gameObject, player, Footwork.Venerable);
            else if (RowId == "CALGAR") Footwork.Attach(gameObject, player, Footwork.Calgar);
            nodes.TryGetValue("HEAD", out probe);
            // a second bone that every clip moves (the row's right hand): a Dreadnought's or Vortex Beast's spine can hold still
            nodes.TryGetValue(row.HandR, out probe2);
            if (!probe) nodes.TryGetValue("BACKup", out probe);
            // creatures without a spine (the Spore Mine): a bone its idle clip moves
            var idle = Clips.Get(row.IdleClip);
            if (!probe && idle != null)
                foreach (var ch in idle.Channels)
                    if (ch != "CENTRE" && ch != "ROOT" && ch != "Trajectory" && ch != "CharacterWorldSpaceTM" && nodes.TryGetValue(ch, out probe)) break;
            player.PoseNow();
        }

        void Start()
        {
            var cm = GetComponentInParent<CharacterModel>();
            body = cm ? cm.body : null;
            if (body) machines = body.GetComponents<EntityStateMachine>();
            // off screen or far off, the swarm animates at a lower rate (its hitboxes still follow, a few frames behind)
            renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            player.Seen = renderers;
            player.Throttle = true;
            Spawned++; SeenIds.Add(row.Id);
            Sounds.Play(row.SpawnSound, null, transform);
        }

        void Update()
        {
            if (!body)
            {
                if (dead) Fall();
                return;
            }
            if (!dead && body.healthComponent && !body.healthComponent.alive)
            {
                dead = true; deadAt = Time.time;
                // a falling corpse lands by its drawn bottom: skinned bounds again (the culling box is grown 1-3 m for swings, and a
                // dead Zoanthrope came to rest that far above the ground)
                if (row.Flying && row.Corpse) foreach (var r in renderers) if (r) r.updateWhenOffscreen = true;
                player.Paused = false;
                player.Stop(true, 0.1f);
                if (!victim) player.Play(row.DeathClip, false, 1f, 0.1f, 0.2f, hold: true, lockRoot: true);
                Sounds.Play(row.DeathSound, transform.position);
                return;
            }
            if (dead) { Fall(); return; }
            var motor = body.characterMotor;
            // walkers move by their character motor; flyers (Spore Mine, Zoanthrope, Neurothrope) by a rigidbody
            // how fast it really travels, from where it goes: the game's Beetle and Golem (under the Hormagaunt and Biovore) walk
            // by root motion and keep a velocity of 0, so they glided along in their idle pose
            float dt = Time.deltaTime;
            Vector3 pos = body.transform.position;
            if (dt > 0f && hasLast)
            {
                Vector3 step = (pos - lastPos) / dt;
                if (step.magnitude < 80f) Velocity = Vector3.Lerp(Velocity, step, 1f - Mathf.Exp(-dt * 10f));   // not across a teleport
            }
            lastPos = pos; hasLast = true;
            Vector3 v = Velocity;
            if (!row.Flying) v.y = 0;
            Vector3 flat = v; flat.y = 0f;
            // where it faces, and how fast that turns
            Vector3 face = body.characterDirection ? body.characterDirection.forward : transform.forward; face.y = 0f;
            float yaw = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;
            if (dt > 0f) yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(lastYaw, yaw) / dt, 1f - Mathf.Exp(-dt * 8f));
            lastYaw = yaw;
            speed = flat.magnitude;
            float loco = v.magnitude, target = moveAngle;
            Turning = false;
            if (flat.magnitude > 0.5f && face.sqrMagnitude > 1e-4f) target = Vector3.SignedAngle(face, flat, Vector3.up);
            else if (!row.Flying && Mathf.Abs(yawRate) > 45f)
            {
                // turning on the spot: it steps around (the side run, slowly) instead of spinning on planted feet
                loco = Mathf.Max(loco, Mathf.Clamp01(Mathf.Abs(yawRate) / 180f) * 0.35f * player.RunSpeedRef);
                target = yawRate > 0f ? 90f : -90f;
                Turning = true;
            }
            // no sideways run of its own (Hormagaunt, Lictor, Tzaangor): it turns to face where it runs, as SM2's own do, instead
            // of sliding a forward run sideways (its planted feet slid at 1-2x its speed); a back run, where it has one, still
            // plays for a retreat. Back to facing its aim for an attack or standing still
            if (noSideRun && Pivot && !row.Flying)
            {
                bool moving = flat.magnitude > 1.5f && !Turning && playing.Count == 0 && hurtBy == null;
                float want = 0f;
                if (moving)
                {
                    bool back = hasBackRun && Mathf.Abs(target) >= 125f;
                    want = back ? target - 180f * Mathf.Sign(target) : target;
                }
                // an attack turns it straight back to its aim: its strikes come from its SM2 claws and jaws (a Lictor's slash
                // went wide of its target while the model still faced where it had been running). The quickest of these blows lands
                // 0.35 s in: half a turn takes 0.18 s
                bool attacking = playing.Count > 0;
                turnOffset = Mathf.MoveTowardsAngle(turnOffset, want, (attacking ? 1000f : moving ? 420f : 600f) * dt);
                Pivot.localRotation = Quaternion.Euler(0f, turnOffset, 0f);
                if (flat.magnitude > 0.5f) target = Mathf.DeltaAngle(turnOffset, target);   // (a still body keeps the angle it had)
            }
            moveAngle = Mathf.MoveTowardsAngle(moveAngle, target, 720f * dt);
            player.MoveAngle = moveAngle;
            player.LocoSpeed = loco;
            // off the ground for more than a moment (not every bump)
            airTime = row.Flying || !motor || motor.isGrounded ? 0f : airTime + dt;
            player.Grounded = airTime < 0.25f;
            player.Sprinting = row.SprintClip != "none" && Mathf.Abs(moveAngle) < 45f && v.magnitude > (player.RunSpeedRef + player.SprintSpeedRef) * 0.5f;
            if (machines == null || victim) return;
            foreach (var m in machines)
            {
                if (!m || m.state == null) continue;
                var t = m.state.GetType();
                if (last.TryGetValue(m, out var prev) && ReferenceEquals(prev, m.state)) continue;
                last[m] = m.state;
                // the same attack again with no pause seen between plays its clip again; a repeated stagger or a held or looping pose carries on
                if (prev != null && prev.GetType() == t && !(actions.TryGetValue(t.FullName, out var again) && again.Mode == "once")) continue;
                Enter(m, t.FullName);
            }
        }

        static readonly HashSet<string> HurtStates = new HashSet<string> { "EntityStates.HurtState", "EntityStates.StunState", "EntityStates.ShockState" };
        EntityStateMachine hurtBy, frozenBy;
        /// <summary>Test mode: staggers played and freezes held, per kind.</summary>
        public static readonly Dictionary<string, int> HitsById = new Dictionary<string, int>(), FreezesById = new Dictionary<string, int>();

        void Enter(EntityStateMachine m, string state)
        {
            // frozen: the pose holds where it was until the ice breaks
            if (frozenBy == m && state != "EntityStates.FrozenState") { player.Paused = false; frozenBy = null; }
            if (state == "EntityStates.FrozenState") { player.Paused = true; frozenBy = m; FreezesById.TryGetValue(row.Id, out int fz); FreezesById[row.Id] = fz + 1; return; }
            // staggered or stunned by the game: its SM2 hit reaction
            bool hurt = HurtStates.Contains(state);
            if (hurtBy == m && !hurt) { player.Stop(false, 0.25f); hurtBy = null; }
            if (hurt && row.HitClip != "none" && !actions.ContainsKey(state))
            {
                player.Play(row.HitClip, false, 1.1f, 0.08f, 0.3f, loop: row.HitClip.Contains("idle"), lockRoot: true);
                hurtBy = m;
                HitsById.TryGetValue(row.Id, out int h); HitsById[row.Id] = h + 1;
                return;
            }
            playing.TryGetValue(m, out var before);
            actions.TryGetValue(state, out var a);
            if (a == null)
            {
                if (before == null) return;
                playing.Remove(m);
                if (before.Mode == "loop" || before.Mode == "hold" || (before.Mode != "keep" && player.LocoSpeed > 1.5f)) player.Stop(before.Upper, 0.3f);
                return;
            }
            playing[m] = a;
            // (the model turns back to its aim from here, at an attack's pace: see Update. In one frame, a Lictor's tail jumped 1.6 m)
            if (a.Muzzle != "keep") SetMuzzle(a.Muzzle);
            if (a.Mode != "keep")
            {
                // full-body attacks replace what the upper body was doing
                if (before != null && before.Upper != a.Upper && before.Mode != "keep") player.Stop(before.Upper, 0.15f);
                float rate = a.Hit > a.Start && a.StateHit > 0.01f ? (a.Hit - a.Start) / a.StateHit * Mathf.Max(0.2f, body.attackSpeed) : 1f;
                rate = Mathf.Clamp(rate, 0.3f, 3f);
                player.Play(a.Clip, a.Upper, rate, 0.12f, 0.25f, loop: a.Mode == "loop", startTime: a.Start, hold: a.Mode == "hold",
                    hitTime: a.Hit, speedAfter: 1f, lockRoot: true);
                // a big creature's blow lands with weight: the strike all but stops on its own hit frame (when the game's hit
                // lands: the rate above times the clip to it). The imperium's walkers and Calgar hold theirs in their own states.
                if (!a.Upper && a.Mode == "once" && a.Hit > a.Start && (row.Category == "Minibosses" || row.Category == "Champions") && !InFaction(row, "imperium"))
                    StartCoroutine(HoldOnBlow((a.Hit - a.Start) / rate, row.Category == "Champions" ? 0.09f : 0.06f, a.Clip));
            }
            Attacks++;
            if (a.Sound != "none")
            {
                if (a.SoundDelay <= 0f) Sounds.Play(a.Sound, null, transform);
                else StartCoroutine(Later(a.Sound, a.SoundDelay / Mathf.Max(0.2f, body.attackSpeed)));
            }
        }

        static bool InFaction(EnemiesRow r, string faction) => Tyranids.InFaction(r, faction);
        public static int BlowsHeld;
        System.Collections.IEnumerator HoldOnBlow(float wait, float hold, string clip)
        {
            yield return new WaitForSeconds(Mathf.Max(0f, wait));
            // only if that blow is still the one playing (a stagger or a new attack may have replaced it)
            if (dead || !player || player.CurrentFull != clip) yield break;
            player.HitStop(hold, 0.08f);
            BlowsHeld++;
        }

        System.Collections.IEnumerator Later(string sound, float wait)
        {
            yield return new WaitForSeconds(wait);
            if (!dead) Sounds.Play(sound, null, transform);
        }

        void SetMuzzle(string where)
        {
            if (!Muzzle) return;
            var t = where == "weapon" ? WeaponTip : nodes.TryGetValue(where, out var n) ? n : WeaponTip;
            if (!t || Muzzle.parent == t) return;
            var world = Muzzle.lossyScale;
            Muzzle.SetParent(t, false);
            Muzzle.localPosition = Vector3.zero;
            var ls = t.lossyScale;
            Muzzle.localScale = new Vector3(world.x / ls.x, world.y / ls.y, world.z / ls.z);
        }

        /// <summary>A dead flyer drops to the ground under it (its body is gone: the model is left on its own).</summary>
        SkinnedMeshRenderer[] renderers = new SkinnedMeshRenderer[0];
        void Fall()
        {
            if (!row.Flying || !row.Corpse) return;
            var root = transform.root == transform ? transform : GetComponentInParent<CharacterModel>() ? GetComponentInParent<CharacterModel>().transform : transform;
            float bottom = float.MaxValue;
            foreach (var r in renderers) if (r && r.gameObject.activeInHierarchy) bottom = Mathf.Min(bottom, r.bounds.min.y);
            if (bottom == float.MaxValue) return;
            fallSpeed = Mathf.Min(25f, fallSpeed + 14f * Time.deltaTime);
            float step = fallSpeed * Time.deltaTime;
            if (Physics.Raycast(new Vector3(root.position.x, bottom + 1.5f, root.position.z), Vector3.down, out var hit, 1.5f + step, LayerIndex.world.mask, QueryTriggerInteraction.Ignore))
            { step = Mathf.Max(0f, bottom - hit.point.y); fallSpeed = 0f; }
            if (Time.time - deadAt < 12f) root.position += Vector3.down * step;
        }

        // ---------- the feet (test mode): how far the planted foot slides, against the body's speed, by direction of travel
        Transform[] feet = new Transform[0]; float[] footFloor = new float[0];
        Vector3[] lastFeet = new Vector3[0]; bool feetSeen, hasLast; Vector3 lastPos;
        /// <summary>Where it is really going (m/s), whatever moves it: velocity, root motion or a flyer's rigidbody.</summary>
        public Vector3 Velocity; float yawRate, lastYaw, speed, moveAngle, airTime, turnOffset;
        bool noSideRun, hasBackRun;
        /// <summary>Test mode: how far it has turned its model toward where it runs (degrees, now).</summary>
        public float TurnOffset => turnOffset;
        /// <summary>The legs' pace against the body's: the run's rate x the ground its clips cover, over the body's speed (1 = in step).</summary>
        public readonly List<float>[] Cadence = { new List<float>(), new List<float>(), new List<float>() };
        /// <summary>The planted foot's slide along the way it moves, over body speed: + the legs too slow (skating), - too fast.</summary>
        public readonly List<float>[] Drift = { new List<float>(), new List<float>(), new List<float>() };
        /// <summary>Test mode: samples are taken only while this is on (a drill's steady stretch, not its turns between legs).</summary>
        public bool Sampling = true;
        public bool Turning;
        /// <summary>Slide of the planted foot over the body's speed, moving ahead, sideways and backwards; and its slide (m/s) turning on the spot.</summary>
        public readonly List<float>[] Slip = { new List<float>(), new List<float>(), new List<float>() };
        public readonly List<float> TurnSlip = new List<float>();
        /// <summary>How much of each direction's run played at most while moving (ahead, right, back, left).</summary>
        public readonly float[] DirSeen = new float[4];
        public void ResetSlip() { foreach (var l in Slip) l.Clear(); foreach (var l in Cadence) l.Clear(); foreach (var l in Drift) l.Clear(); TurnSlip.Clear(); for (int k = 0; k < 4; k++) DirSeen[k] = 0f; feetSeen = false; }

        public static float Median(List<float> l)
        {
            if (l == null || l.Count == 0) return -1f;
            var s = new List<float>(l); s.Sort(); return s[s.Count / 2];
        }

        void LateUpdate()
        {
            Align();
            if (Pivot && body && row.Flying)
            {
                // the base monster pitches and rolls as it swims; a Tyranid hovers upright and turns to what it is after
                Vector3 f = body.inputBank ? body.inputBank.aimDirection : body.transform.forward;
                if (row.Id == "SPORE_MINE" && player.LocoSpeed > 1f && body.rigidbody) f = body.rigidbody.velocity;
                f.y = 0f;
                if (f.sqrMagnitude > 1e-3f) Pivot.rotation = Quaternion.RotateTowards(upright, Quaternion.LookRotation(f), 240f * Time.deltaTime);
                upright = Pivot.rotation;
            }
            if (Muzzle && body && body.inputBank)
            {
                Vector3 f = body.inputBank.aimDirection;
                var forward = Pivot ? Pivot.forward : transform.forward;
                if (Vector3.Angle(forward, f) > 80f) f = Vector3.RotateTowards(forward, f, 80f * Mathf.Deg2Rad, 0f);
                if (f.sqrMagnitude > 1e-4f) Muzzle.rotation = Quaternion.LookRotation(f);
            }
            if (!probe) return;
            var q = probe.localRotation; var q2 = probe2 ? probe2.localRotation : probe2Last;
            bool moved = Mathf.Abs(q.x - probeLast.x) + Mathf.Abs(q.y - probeLast.y) + Mathf.Abs(q.z - probeLast.z) + Mathf.Abs(q.w - probeLast.w) > 1e-5f
                || Mathf.Abs(q2.x - probe2Last.x) + Mathf.Abs(q2.y - probe2Last.y) + Mathf.Abs(q2.z - probe2Last.z) + Mathf.Abs(q2.w - probe2Last.w) > 1e-5f;
            if (moved) { Animated++; myFrames++; }
            probe2Last = q2;
            if (myFrames % 30 == 1 && row != null)
            {
                FramesById.TryGetValue(row.Id, out int best); FramesById[row.Id] = Mathf.Max(best, myFrames);
            }
            probeLast = probe.localRotation;
        }
        Quaternion upright = Quaternion.identity;

        /// <summary>Test mode: the drawn model's true height now (its skinned vertices, not the renderers' loose bounds).</summary>
        public float DrawnHeight()
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var (p, _) in TyranidFit.Skinned(transform, 23)) { lo = Mathf.Min(lo, p.y); hi = Mathf.Max(hi, p.y); }
            return hi > lo ? (hi - lo) * transform.lossyScale.y : 0f;
        }

        /// <summary>Titus's execution: the matching SM2 victim clip when the creature has one.</summary>
        public void PlayVictim(string clip, float speed, Transform titusRoot, float titusDuration = -1f)
        {
            if (string.IsNullOrEmpty(clip) || clip == "none" || Clips.Get(clip) == null) return;
            victim = true; VictimClip = clip;
            player.Stop(true, 0.1f);
            player.Play(clip, false, speed, 0.12f, 0.2f, hold: true);
            victimEndsAt = Time.time + player.Length(clip) / Mathf.Max(0.1f, speed);
            alignTo = titusRoot; alignT0 = Time.time;
            // it rides Titus only while his half of the finisher plays; after that the body stays where it fell (it went on
            // following him for the rest of its own, longer clip and a second more, stuck to him as he walked off)
            followUntil = Time.time + (titusDuration > 0f ? titusDuration : player.Length(clip) / Mathf.Max(0.1f, speed));
            fromPos = transform.position; fromRot = transform.rotation; fromScale = transform.localScale;
        }

        /// <summary>Over the finisher's first 0.2 s the model slides onto Titus's root, as SM2 pulls the two together; then it stays on it.</summary>
        void Align()
        {
            if (!alignTo) return;
            float w = Mathf.Clamp01((Time.time - alignT0) / 0.2f); w = w * w * (3f - 2f * w);
            transform.SetPositionAndRotation(Vector3.Lerp(fromPos, alignTo.position, w), Quaternion.Slerp(fromRot, alignTo.rotation, w));
            float parent = transform.parent ? transform.parent.lossyScale.x : 1f;
            float from = fromScale.x * parent, to = alignTo.lossyScale.x;
            if (parent > 1e-5f) transform.localScale = Vector3.one * (Mathf.Lerp(from, to, w) / parent);
            AlignError = Vector3.Distance(transform.position, alignTo.position);
            if (Time.time >= followUntil) { alignTo = null; Released++; }
        }

        /// <summary>A node of the SM2 model (a bone, a weapon tip), or null.</summary>
        public Transform Node(string name) => nodes != null && name != null && nodes.TryGetValue(name, out var t) ? t : null;

        public static TyranidVisual Of(CharacterBody b)
        {
            if (!b || !b.modelLocator || !b.modelLocator.modelTransform) return null;
            return b.modelLocator.modelTransform.GetComponentInChildren<TyranidVisual>();
        }
    }
}
