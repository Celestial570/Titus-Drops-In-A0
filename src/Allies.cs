using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    /// Titus's squad from Space Marine 2 (sheets/allies.json): Sergeant Gadriel and Brother Chairon, SM2's own story models on Titus's
    /// skeleton, fighting with Titus's own skills under the game's AI; and Calgar's two Victrix Honour Guard. Bought at the Vox Relay
    /// (src/Shop.cs), each comes down in a drop pod and follows the player who called them.
    /// </summary>
    public static class Allies
    {
        public sealed class Built { public AlliesRow Row; public GameObject Template, Body, Master; public BodyIndex Index = BodyIndex.None; }
        public static readonly List<Built> All = new List<Built>();          // the squad (group squad): Gadriel and Chairon
        public static readonly List<Built> Guard = new List<Built>();        // Calgar's Victrix Honour Guard (group honour_guard)
        public static string Error;
        public static readonly Sm2Model.Stats Stats = new Sm2Model.Stats();

        // test mode: what the squad did
        public static readonly Dictionary<string, float> DamageBy = new Dictionary<string, float>();
        public static readonly Dictionary<string, int> KillsBy = new Dictionary<string, int>();
        public static int Said, Leashed;

        public static Built Of(CharacterBody b) => b && byIndex.TryGetValue(b.bodyIndex, out var a) ? a : null;
        static readonly Dictionary<BodyIndex, Built> byIndex = new Dictionary<BodyIndex, Built>();   // (asked for on every hit and every stat change in the game)

        // ---------------------------------------------------------------- building (content load)
        public static void Build(ContentPack pack, GameObject srcBody)
        {
            var t0 = DateTime.Now;
            var srcMaster = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Commando/CommandoMonsterMaster.prefab").WaitForCompletion();
            foreach (var row in Sheets.Allies)
            {
                var b = new Built { Row = row };
                b.Template = Sm2Model.Build(row.Model, row.Include, row.Exclude, (int)row.TextureMax, Stats, out _, lod: Sm2Model.Detail(row.Lod));
                b.Template.transform.SetParent(Prefabs.Holder, false);

                // --- body: a copy of the game's Commando (as Titus is), his model hidden and the SM2 one riding it
                string pascal = row.Id.Substring(0, 1) + row.Id.Substring(1).ToLowerInvariant();
                b.Body = Prefabs.Clone(srcBody, "SM2" + pascal + "Body", true);
                var body = b.Body.GetComponent<CharacterBody>();
                body.baseNameToken = Tokens.Add($"TITUS_ALLY_{row.Id}_NAME", row.Name);
                body.subtitleNameToken = Tokens.Add($"TITUS_ALLY_{row.Id}_SUBTITLE", row.Subtitle);
                body.bodyColor = new Color(row.Color.x, row.Color.y, row.Color.z);
                body.baseMaxHealth = row.BaseMaxHealth; body.levelMaxHealth = row.LevelMaxHealth;
                body.baseRegen = row.BaseRegen; body.levelRegen = row.LevelRegen;
                body.baseDamage = row.BaseDamage; body.levelDamage = row.LevelDamage;
                body.baseArmor = row.BaseArmor; body.baseMoveSpeed = row.BaseMoveSpeed;
                body.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage;
                body.portraitIcon = Portrait(row) ?? Icons.Portrait(body.bodyColor);
                var model = b.Body.GetComponent<ModelLocator>().modelTransform;
                Content.AttachSquad(model, b.Template, row);
                // Titus's own skill families: the AI picks from them exactly as a player's Loadout would
                var loc = b.Body.GetComponent<SkillLocator>();
                loc.passiveSkill.enabled = false;
                var famField = typeof(GenericSkill).GetField("_skillFamily", BindingFlags.NonPublic | BindingFlags.Instance);
                foreach (var (gs, slot) in new[] { (loc.primary, "primary"), (loc.secondary, "secondary"), (loc.utility, "utility"), (loc.special, "special") })
                    if (gs && Content.Families.TryGetValue(slot, out var fam)) famField.SetValue(gs, fam);
                pack.bodyPrefabs.Add(new[] { b.Body });

                // --- master: the game's AI, with drivers for Titus's skills, following the player who called them
                b.Master = Prefabs.Clone(srcMaster, "SM2" + pascal + "Master", true);
                b.Master.GetComponent<CharacterMaster>().bodyPrefab = b.Body;
                foreach (var d in b.Master.GetComponents<AISkillDriver>()) UnityEngine.Object.DestroyImmediate(d);
                Drivers(b.Master, row.MeleeOnly);
                if (!b.Master.GetComponent<AIOwnership>()) b.Master.AddComponent<AIOwnership>();
                var ai = b.Master.GetComponent<BaseAI>();
                if (ai) { ai.neverRetaliateFriendlies = true; ai.fullVision = true; ai.desiredSpawnNodeGraphType = MapNodeGroup.GraphType.Ground; }
                b.Master.AddComponent<SquadLeash>();
                pack.masterPrefabs.Add(new[] { b.Master });
                (row.Group == "squad" ? All : Guard).Add(b);
                var built = b;
                // the settings: his loadout (Titus's own skills; the Victrix Guard carry no gun, so no primary choice)
                var slots = AllyRegistry.SlotsOf(b.Body);
                if (row.MeleeOnly) slots.RemoveAll(x => x.Id == "primary");
                var who = new AllyRegistry.Character
                {
                    Id = "SQUAD_" + row.Id, Name = row.Name, Group = row.Group == "squad" ? "Battle-brothers" : "Victrix Guard", Master = () => built.Master, Slots = slots,
                    Arrive = (leader, spot, me) => CallOne(leader, built, spot),
                };
                // the weapons he comes with (his row's), unless the settings pick others
                if (Content.SkillDefs.TryGetValue(row.Primary, out var pri) && !row.MeleeOnly) who.Defaults["primary"] = pri;
                if (Content.SkillDefs.TryGetValue(row.Secondary, out var sec)) who.Defaults["secondary"] = sec;
                AllyRegistry.Register(who);
                BodyCatalog.availability.CallWhenAvailable(() => { built.Index = BodyCatalog.FindBodyIndex(built.Body); if (built.Index != BodyIndex.None) byIndex[built.Index] = built; });
            }
            Plugin.Log.LogInfo($"squad built from Space Marine 2 in {(DateTime.Now - t0).TotalSeconds:0.0}s: {string.Join(", ", All.Concat(Guard).Select(x => x.Row.Name))}; " +
                $"{Stats.Meshes} meshes, {Stats.Textures} textures");
        }

        static Texture2D Portrait(AlliesRow row) => Portrait(row.Portrait, row.Id, row.Name);

        /// <summary>An SM2 UI picture (research_center/itm_*) as a portrait icon.</summary>
        public static Texture2D Portrait(string path, string id, string who)
        {
            try
            {
                var px = Pct.UiPixels(path, out int w, out int h);
                bool machine = path.IndexOf("dreadnought", StringComparison.OrdinalIgnoreCase) >= 0;   // (a whole walker, small and dark in its picture)
                return Icons.Framed(px, w, h, "TitusAllyPortrait" + id, machine ? 0.66f : 1f, machine ? 0.55f : 0.72f);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"portrait of {who}: {e.Message}"); return null; }
        }

        /// <summary>The AI's choices, first match wins: back to the player when far off, the finisher on a wounded enemy at arm's
        /// reach, the melee weapon up close, a roll when hurt and pressed, the gun in range, else follow the player. A melee-only
        /// ally (the Victrix Guard) has no gun: he runs in on whatever he can see and cuts it down.</summary>
        static void Drivers(GameObject m, bool meleeOnly)
        {
            AISkillDriver D(string name, SkillSlot slot, float min, float max, AISkillDriver.TargetType target, AISkillDriver.MovementType move,
                AISkillDriver.AimType aim, AISkillDriver.ButtonPressType press, bool los = false, bool sprint = false)
            {
                var d = m.AddComponent<AISkillDriver>();
                d.customName = name; d.skillSlot = slot; d.requireSkillReady = slot != SkillSlot.None;
                d.minDistance = min; d.maxDistance = max; d.moveTargetType = target; d.movementType = move; d.aimType = aim;
                d.buttonPressType = press; d.selectionRequiresTargetLoS = los; d.activationRequiresTargetLoS = los; d.shouldSprint = sprint;
                return d;
            }
            var T = AISkillDriver.TargetType.CurrentEnemy; var L = AISkillDriver.TargetType.CurrentLeader;
            D("ReturnToLeader", SkillSlot.None, 25f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain, sprint: true)
                .resetCurrentEnemyOnNextDriverSelection = true;
            var ex = D("Execute", SkillSlot.Special, 0f, 3.5f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold, los: true);
            ex.maxTargetHealthFraction = 0.45f;
            D("Slash", SkillSlot.Secondary, 0f, 4.5f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.TapContinuous, los: true);
            var roll = D("Roll", SkillSlot.Utility, 0f, 14f, T, AISkillDriver.MovementType.StrafeMovetarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold);
            roll.maxUserHealthFraction = 0.5f; roll.noRepeat = true;
            if (!meleeOnly)
                D("Shoot", SkillSlot.Primary, 0f, 45f, T, AISkillDriver.MovementType.StrafeMovetarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Hold, los: true)
                    .activationRequiresAimConfirmation = true;
            D("ChaseEnemy", SkillSlot.None, 0f, 35f, T, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.AtCurrentEnemy, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            D("FollowLeader", SkillSlot.None, 7f, float.PositiveInfinity, L, AISkillDriver.MovementType.ChaseMoveTarget, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain, sprint: true);
            D("IdleByLeader", SkillSlot.None, 0f, float.PositiveInfinity, L, AISkillDriver.MovementType.Stop, AISkillDriver.AimType.MoveDirection, AISkillDriver.ButtonPressType.Abstain);
        }

        /// <summary>The Vox Relay's row (sheets/beacon.json) as an interactable on a copy of the game's broken drone (its drone model and
        /// purchase gone, its highlight, hologram and ping kept), with the row's SM2 prop and banner.</summary>
        public static GameObject BuildInteractable(ContentPack pack, BeaconRow row, string prefabName, string token, out InteractableSpawnCard card)
        {
            card = null;
            var src = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Drones/Drone1Broken.prefab").WaitForCompletion();
            var srcCard = Addressables.LoadAssetAsync<InteractableSpawnCard>("RoR2/Base/Drones/iscBrokenDrone1.asset").WaitForCompletion();
            if (!src || !srcCard) return null;
            var Beacon = Prefabs.Clone(src, prefabName, true);
            foreach (var smb in Beacon.GetComponentsInChildren<SummonMasterBehavior>(true)) UnityEngine.Object.DestroyImmediate(smb);
            foreach (var pi in Beacon.GetComponentsInChildren<PurchaseInteraction>(true)) UnityEngine.Object.DestroyImmediate(pi);
            foreach (var mb in Beacon.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb && (mb.GetType().Name == "PurchaseAvailabilityIndicator" || mb.GetType().Name == "DroneAvailability")) UnityEngine.Object.DestroyImmediate(mb);
            string nameToken = Tokens.Add(token + "_NAME", row.Name);
            if (!Beacon.GetComponent<GenericDisplayNameProvider>()) Beacon.AddComponent<GenericDisplayNameProvider>();
            foreach (var g in Beacon.GetComponentsInChildren<GenericDisplayNameProvider>(true)) g.displayToken = nameToken;

            // the SM2 props, on its root (Titus's scale: 2.15 m in the game for SM2's 2.62)
            float k = Sheets.Survivor[0].Height / 2.62f;
            var holder = new GameObject("SM2" + row.Id).transform;
            holder.SetParent(Beacon.transform, false);
            var homer = DropPod.BuildProp(row.Model, (int)row.TextureMax, Stats, "Homer");
            homer.transform.SetParent(holder, false); homer.transform.localScale = Vector3.one * k * row.Scale;
            try
            {
                var banner = DropPod.BuildProp(row.BannerModel, (int)row.TextureMax, Stats, "Banner");
                banner.transform.SetParent(holder, false); banner.transform.localScale = Vector3.one * k;
                banner.transform.localPosition = row.BannerOffset; banner.transform.localRotation = Quaternion.Euler(0f, -20f, 0f);
            }
            catch (Exception e) { Plugin.Log.LogWarning("homer banner: " + e.Message); }
            Content.HideOriginal(Beacon.transform, holder);
            // hover outline and the interaction volume on the homer (the drone's own boxes stay inside it)
            var biggest = holder.GetComponentsInChildren<MeshRenderer>(true).OrderByDescending(r => r.GetComponent<MeshFilter>()?.sharedMesh?.vertexCount ?? 0).FirstOrDefault();
            foreach (var hl in Beacon.GetComponentsInChildren<Highlight>(true)) if (biggest) hl.targetRenderer = biggest;
            var loc = Beacon.GetComponentInChildren<EntityLocator>(true);
            var box = new GameObject("HomerInteraction");
            box.transform.SetParent(Beacon.transform, false);
            box.layer = loc ? loc.gameObject.layer : LayerIndex.defaultLayer.intVal;
            var bc = box.AddComponent<BoxCollider>();
            // a man's height of the prop, as wide as it stands
            var size = biggest ? Vector3.Scale(biggest.GetComponent<MeshFilter>().sharedMesh.bounds.size, Vector3.one * k * row.Scale) : Vector3.one * 1.5f;
            float hgt = Mathf.Clamp(size.y, 1.2f, 2.4f), wide = Mathf.Clamp(Mathf.Max(size.x, size.z), 1.2f, 2.4f);
            bc.center = new Vector3(0f, hgt * 0.5f, 0f); bc.size = new Vector3(wide, hgt, wide);
            var srcCol = loc ? loc.GetComponent<Collider>() : null;
            bc.isTrigger = srcCol && srcCol.isTrigger;
            box.AddComponent<EntityLocator>().entity = Beacon;
            pack.networkedObjectPrefabs.Add(new[] { Beacon });

            card = UnityEngine.Object.Instantiate(srcCard);
            card.name = "isc" + prefabName;
            card.prefab = Beacon;
            card.orientToFloor = false; card.slightlyRandomizeOrientation = false;
            card.skipSpawnWhenSacrificeArtifactEnabled = false;
            return Beacon;
        }

        // ---------------------------------------------------------------- the run
        public static void Init()
        {
            GlobalEventManager.onCharacterDeathGlobal += OnDeath;
            GlobalEventManager.onServerDamageDealt += OnDamage;
            Run.onRunDestroyGlobal += _ => nextLine.Clear();
            // their voices, on every machine
            DeathSeen.Seen += VoiceDeath;
            GlobalEventManager.onClientDamageNotified += VoiceHurt;
            CharacterMaster.onStartGlobal += m =>
            {
                // (another player's machine: the host says it as he steps out. Those who followed to a new stage arrive quietly.)
                if (!m || !Plugin.Instance || !Stage.instance || Stage.instance.entryTime.timeSince < 15f) return;
                bool squad = All.Any(b => b.Body == m.bodyPrefab);
                if (squad ? !NetworkServer.active : m.bodyPrefab && Voices(m.bodyPrefab.name) != null) Plugin.Instance.StartCoroutine(Called(m));
            };
        }

        static IEnumerator Called(CharacterMaster m)
        {
            yield return new WaitForSeconds(0.8f);
            for (float t = 0f; t < 4f && m && !m.GetBody(); t += 0.2f) yield return new WaitForSeconds(0.2f);
            var body = m ? m.GetBody() : null; var a = Of(body);
            if (a != null) Say(body, a.Row.CalledVoice, 2f);
            else if (body) Say(body, VoicesOf(body)?.Called, 2f);
        }

        // ---- those who are not of the squad: the Dawn of War II heroes and Terminators, Calgar, the Dreadnoughts (allyVoices sheet)
        static AllyVoicesRow Voices(string bodyName) => bodyName == null ? null : Sheets.AllyVoices.FirstOrDefault(r => bodyName == r.Id || bodyName.StartsWith(r.Id + "(", StringComparison.Ordinal));
        static readonly Dictionary<BodyIndex, AllyVoicesRow> voicesOf = new Dictionary<BodyIndex, AllyVoicesRow>();
        static AllyVoicesRow VoicesOf(CharacterBody b)
        {
            if (!b) return null;
            if (!voicesOf.TryGetValue(b.bodyIndex, out var v)) voicesOf[b.bodyIndex] = v = Voices(BodyCatalog.GetBodyName(b.bodyIndex));
            return v;
        }
        /// <summary>A line for something in particular (a Dreadnought's missiles away).</summary>
        public static void Speak(CharacterBody b, string id, float cooldown) => Say(b, id, cooldown);

        static void VoiceHurt(DamageDealtMessage m)
        {
            var b = m != null && m.victim ? m.victim.GetComponent<CharacterBody>() : null; var a = Of(b);
            if (b && b.healthComponent && m.damage > b.healthComponent.fullCombinedHealth * 0.1f)
            {
                if (a != null) Say(b, a.Row.HurtVoice, 5f); else Say(b, VoicesOf(b)?.Hurt, 5f);
            }
            // now and then a word as they fight
            var by = m != null && m.attacker && m.damage > 0f ? m.attacker.GetComponent<CharacterBody>() : null; var mine = VoicesOf(by);
            if (mine != null && UnityEngine.Random.value < 0.04f) Say(by, mine.Attack, 12f);
        }

        static void VoiceDeath(CharacterBody victim, CharacterBody attacker)
        {
            var v = Of(victim);
            if (v != null)
            {
                nextLine.Remove(victim);
                if (Plugin.CfgVoice.Value) Sounds.Play(v.Row.DeathVoice, null, victim.transform);
                return;
            }
            var fallen = VoicesOf(victim);
            if (fallen != null)
            {
                nextLine.Remove(victim);
                if (Plugin.CfgVoice.Value && fallen.Death != "none") Sounds.Play(fallen.Death, victim.corePosition);
                return;
            }
            var a = Of(attacker);
            if (UnityEngine.Random.value < 0.3f) Say(attacker, a != null ? a.Row.KillVoice : VoicesOf(attacker)?.Kill, 6f);
        }

        public static bool AnyTitus() => PlayerCharacterMasterController.instances.Any(p => p && p.master && Content.BodyPrefab && p.master.bodyPrefab == Content.BodyPrefab);

        /// <summary>The Vox Relay's call for one of them: his own drop pod at a spot; he steps off its ramp facing the player.</summary>
        public static bool CallOne(CharacterBody leader, Built b, Vector3 spot)
        {
            if (!NetworkServer.active || !leader || !leader.master || b == null || !Plugin.Instance) return false;
            Plugin.Instance.StartCoroutine(PodIn(leader, b, spot));
            return true;
        }

        public static int PodsLanded;

        static IEnumerator PodIn(CharacterBody leader, Built b, Vector3 spot)
        {
            GameObject pod = null; Vector3 landed = spot; bool opened = false;
            yield return Pods.Land(spot, 1.0f, at => { pod = Pods.LastPod; landed = at; opened = true; });
            if (!opened) yield break;
            PodsLanded++;
            yield return new WaitForSeconds(0.15f);   // (the ramp down)
            if (!leader || !leader.master) yield break;
            var m = Summon(b, leader, Pods.Exit(pod, landed, leader.footPosition, 0.7f));
            yield return new WaitForSeconds(0.8f);
            var body = m ? m.GetBody() : null;
            if (body) Say(body, b.Row.CalledVoice, 2f);
        }

        /// <summary>One of them at a place (from his pod, or for Calgar's guard from the Thunderhawk: src/Calgar.cs).</summary>
        public static CharacterMaster Summon(Built b, CharacterBody leader, Vector3 p, bool toGround = true) =>
            AllyRegistry.Summon(AllyRegistry.Get("SQUAD_" + b.Row.Id), leader, toGround ? AllyRegistry.Ground(p, leader) : p);

        // ---------------------------------------------------------------- voices and what they did
        static readonly Dictionary<CharacterBody, float> nextLine = new Dictionary<CharacterBody, float>();

        /// <summary>A squad member's own SM2 line, from where he stands; one at a time each.</summary>
        public static void Say(CharacterBody b, string id, float cooldown = 3f)
        {
            if (!b || id == null || id == "none" || !Plugin.CfgVoice.Value) return;
            if (nextLine.TryGetValue(b, out float t) && Time.time < t) return;
            float len = Sounds.Play(id, null, b.transform);
            if (len > 0f) { nextLine[b] = Time.time + Mathf.Max(cooldown, len + 0.4f); Said++; }
        }

        /// <summary>The squad member's own line in place of one of Titus's (roll, slash, finisher, reload); null: not a squad member.</summary>
        public static string VoiceFor(CharacterBody b, string titusLine)
        {
            var a = Of(b);
            if (a == null) return null;
            switch (titusLine)
            {
                case "VO_ROLL": return a.Row.RollVoice;
                case "VO_MELEE": return a.Row.MeleeVoice;
                case "VO_FINISHER": return a.Row.FinisherVoice;
                case "VO_RELOAD": return a.Row.ReloadVoice;
                default: return "none";
            }
        }

        static void OnDamage(DamageReport r)
        {
            if (r == null) return;
            var a = Of(r.attackerBody);
            if (a != null) { DamageBy.TryGetValue(a.Row.Id, out float d); DamageBy[a.Row.Id] = d + r.damageDealt; }
        }

        static void OnDeath(DamageReport r)
        {
            if (r == null || Of(r.victimBody) != null) return;
            var a = Of(r.attackerBody);
            if (a == null) return;
            KillsBy.TryGetValue(a.Row.Id, out int k); KillsBy[a.Row.Id] = k + 1;
        }
    }

    /// <summary>
    /// A squad member who falls far behind (a fall, a teleport, a long sprint), or who has been stuck behind the level (no closer
    /// to the player in 6 s while more than 30 m away), is brought back beside the player he follows.
    /// </summary>
    public sealed class SquadLeash : MonoBehaviour
    {
        CharacterMaster master; float next; Xoroshiro128Plus rng;
        float bestDist = float.MaxValue, bestAt;
        void Awake() { master = GetComponent<CharacterMaster>(); }
        void FixedUpdate()
        {
            if (!NetworkServer.active || Time.time < next || !master) return;
            next = Time.time + 1f;
            var body = master.GetBody();
            var leader = master.minionOwnership && master.minionOwnership.ownerMaster ? master.minionOwnership.ownerMaster.GetBody() : null;
            if (!body || !leader || leader.currentVehicle) return;
            float dist = Vector3.Distance(body.footPosition, leader.footPosition);
            if (dist < 30f || dist < bestDist - 3f) { bestDist = dist; bestAt = Time.time; }
            bool stuck = dist > 30f && Time.time - bestAt > 6f;
            if (dist < Shop.Row.LeashDistance && !stuck) return;
            bestDist = float.MaxValue; bestAt = Time.time;
            if (rng == null) rng = new Xoroshiro128Plus((ulong)GetInstanceID());
            var to = TeleportHelper.FindSafeTeleportDestination(leader.footPosition, body, rng) ?? leader.footPosition;
            TeleportHelper.TeleportBody(body, to);
            Allies.Leashed++;
        }
    }
}
