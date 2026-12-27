using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RoR2;
using RoR2.ContentManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// The Vox Relay: the one shrine that calls down every AI ally. One per stage near where the players arrive, while a player is
    /// Titus. Using it opens the game's own pick-one panel (the command essence's) listing every ally in the AI-character registry
    /// that is in the shop (AllyRegistry: settings and the shop sheet): its portrait, its name and price, and, on hover, its current
    /// loadout, how it arrives and how many you may have. An ally you can't afford, or already have as many of as its cap, is
    /// greyed out. Picking one charges you its price (scaled with difficulty like the game's costs) and calls it down by its own
    /// arrival: a drop pod, a Terminator's teleport, Calgar's Thunderhawk.
    ///
    /// Rules: the relay can be used any number of times per stage, with no cooldown; each ally's cap (per player) is the limit. Every
    /// ally bought follows you from stage to stage until it falls: on a new stage each is called down again around you by its own
    /// arrival, free.
    ///
    /// Multiplayer: the panel is the game's PickupPickerController and NetworkUIPromptController, networked by the game itself (one
    /// player at a time, the choice sent to the host). Every check and the charge are made on the host, for the player using it.
    /// </summary>
    public static class Shop
    {
        public static GameObject Relay;
        public static InteractableSpawnCard RelayCard;
        public static BeaconRow Row => Sheets.Beacon.FirstOrDefault(r => r.Id == "VOX_RELAY");
        public static int Placed, Bought, Refused;
        public static string LastPlacement = "none";
        static readonly Dictionary<PickupIndex, AllyRegistry.Character> byPickup = new Dictionary<PickupIndex, AllyRegistry.Character>();

        // ---------------------------------------------------------------- building (content load, after every ally has registered)
        public static void Build(ContentPack pack)
        {
            // each ally's token in the menu: a hidden item (never dropped, never in the logbook) with its portrait and name
            foreach (var c in AllyRegistry.Characters.OrderBy(x => x.Order))
            {
                var d = ScriptableObject.CreateInstance<ItemDef>();
                d.name = "TitusShop" + c.Id;
                string key = "TITUS_SHOP_" + c.Id;
                var me = c;
                d.nameToken = Tokens.Add(key + "_NAME", c.Name);
                d.pickupToken = Tokens.Add(key + "_PICKUP", "Call down " + c.Name + ".");
                d.descriptionToken = Tokens.Add(key + "_DESC", c.Name);
                d.loreToken = Tokens.Add(key + "_LORE", "");
                Tokens.Dynamic[d.nameToken] = () => $"{me.Name}  (${Cost(me)})";
                Tokens.Dynamic[d.descriptionToken] = () => Describe(me);
                Tokens.Dynamic[d.pickupToken] = () => Describe(me);
                // no tier: never in a drop table (the field is private in this game version)
                HarmonyLib.AccessTools.Field(typeof(ItemDef), "deprecatedTier")?.SetValue(d, ItemTier.NoTier);
                d.hidden = true; d.canRemove = false;
                d.tags = new[] { ItemTag.WorldUnique, ItemTag.AIBlacklist, ItemTag.CannotSteal, ItemTag.CannotCopy };
                d.pickupIconSprite = Portrait(c);
                pack.itemDefs.Add(new[] { d });
                c.MenuItem = d;
            }

            var row = Row;
            if (row == null) { Plugin.Log.LogError("Vox Relay: no VOX_RELAY beacon row"); return; }
            Relay = Allies.BuildInteractable(pack, row, "SM2VoxRelay", "TITUS_VOX_RELAY", out RelayCard);
            if (!Relay) { Plugin.Log.LogError("Vox Relay: the game's drone purchasable was not found"); return; }
            // a menu, not a single purchase: the game's picker and its networked prompt
            Relay.AddComponent<NetworkUIPromptController>();
            var picker = Relay.AddComponent<PickupPickerController>();
            picker.panelPrefab = Panel(Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Command/CommandPickerPanel.prefab").WaitForCompletion());
            picker.contextString = Tokens.Add("TITUS_VOX_RELAY_CONTEXT2", row.Context);
            picker.cutoffDistance = 12f;
            picker.shouldProximityHighlight = true;
            Relay.AddComponent<VoxRelay>();
            Plugin.Log.LogInfo($"Vox Relay ready: {AllyRegistry.Characters.Count} allies in its menu ({string.Join(", ", AllyRegistry.Characters.OrderBy(x => x.Order).Select(x => x.Id))}), panel {(picker.panelPrefab ? "found" : "MISSING")}");
        }

        /// <summary>The menu: the game's picker (mouse and controller both work in it), with its own title and portraits large enough to know a face by.</summary>
        static GameObject Panel(GameObject src)
        {
            if (!src) return null;
            var go = Prefabs.Clone(src, "TitusVoxRelayPanel", false);
            try
            {
                string title = Tokens.Add("TITUS_VOX_RELAY_TITLE", "Vox Relay: call for reinforcements");
                // (the first text that is not on a button is the title)
                foreach (var t in go.GetComponentsInChildren<RoR2.UI.LanguageTextMeshController>(true))
                    if (!t.GetComponentInParent<UnityEngine.UI.Button>()) { t.token = title; break; }
                var panel = go.GetComponent<RoR2.UI.PickupPickerPanel>();
                if (panel && panel.gridlayoutGroup) { panel.gridlayoutGroup.cellSize *= 1.3f; panel.gridlayoutGroup.spacing *= 1.3f; }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Vox Relay menu: " + e.Message); }
            return go;
        }

        static Sprite Portrait(AllyRegistry.Character c)
        {
            Texture t = c.Icon;
            if (!t) { var mp = c.Master?.Invoke(); var bp = mp ? mp.GetComponent<CharacterMaster>().bodyPrefab : null; var body = bp ? bp.GetComponent<CharacterBody>() : null; t = body ? body.portraitIcon : null; }
            var tex = t as Texture2D;
            if (!tex) return Icons.Skill(new Vector3(0.5f, 0.5f, 0.6f));
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        /// <summary>An ally's price now: its base price (setting) scaled with difficulty like the game's own costs.</summary>
        public static int Cost(AllyRegistry.Character c) => Run.instance ? Run.instance.GetDifficultyScaledCost(c.Price) : c.Price;

        static string Describe(AllyRegistry.Character c)
        {
            string loadout = AllyRegistry.LoadoutText(c);
            return $"<style=cIsUtility>${Cost(c)}</style>. Arrives by {c.Arrival}." + (loadout.Length > 0 ? $"\nLoadout: {loadout}." : "") +
                   $"\nUp to {c.Cap} with you at once. Follows you from stage to stage until it falls.";
        }

        // ---------------------------------------------------------------- the rules
        // allies on their way down: how many of its kind the player will have once it is down, and until when it is waited for
        static readonly Dictionary<(CharacterMaster, string), (int total, float until)> incoming = new Dictionary<(CharacterMaster, string), (int, float)>();

        /// <summary>The living allies of this kind a player has.</summary>
        public static IEnumerable<CharacterBody> Alive(CharacterMaster leader, AllyRegistry.Character c)
        {
            var mp = c?.Master?.Invoke(); if (!mp || !leader) return Enumerable.Empty<CharacterBody>();
            var bp = mp.GetComponent<CharacterMaster>().bodyPrefab;
            return CharacterMaster.readOnlyInstancesList.Where(m => m && m.minionOwnership && m.minionOwnership.ownerMaster == leader && m.bodyPrefab == bp)
                .Select(m => m.GetBody()).Where(b => b && b.healthComponent && b.healthComponent.alive);
        }

        /// <summary>How many of this ally the player has now (alive, or on its way down).</summary>
        public static int Count(CharacterMaster leader, AllyRegistry.Character c)
        {
            int n = Alive(leader, c).Count();
            return incoming.TryGetValue((leader, c.Id), out var i) && Time.time < i.until ? Mathf.Max(n, i.total) : n;
        }

        /// <summary>(host) Sends an ally down to a spot by its own arrival, and counts it from now on.</summary>
        static bool Send(CharacterBody body, AllyRegistry.Character c, Vector3 spot)
        {
            var leader = body.master; int had = Count(leader, c);
            bool sent;
            try { sent = c.Arrive(body, spot, c); } catch (Exception e) { Plugin.Log.LogError("Vox Relay: " + c.Id + ": " + e); sent = false; }
            if (sent) incoming[(leader, c.Id)] = (had + 1, Time.time + 12f);
            return sent;
        }

        public static bool CanBuy(CharacterMaster leader, AllyRegistry.Character c, out string why)
        {
            why = null;
            if (c == null || !leader) { why = "nobody"; return false; }
            if (!c.InShop) { why = "not in the shop"; return false; }
            if (c.Arrive == null || !(c.Master?.Invoke())) { why = "can't be called"; return false; }
            if (Count(leader, c) >= c.Cap) { why = "already with you"; return false; }
            if (leader.money < (uint)Cost(c)) { why = "can't afford"; return false; }
            return true;
        }

        internal static List<PickupPickerController.Option> OptionsFor(CharacterMaster leader)
        {
            var list = new List<PickupPickerController.Option>();
            foreach (var c in AllyRegistry.Characters.Where(x => x.InShop && x.MenuItem).OrderBy(x => x.Order))
            {
                var pi = PickupCatalog.FindPickupIndex(c.MenuItem.itemIndex);
                if (!pi.isValid) continue;
                byPickup[pi] = c;
                list.Add(new PickupPickerController.Option { pickup = new UniquePickup(pi), available = CanBuy(leader, c, out _) });
            }
            return list;
        }

        /// <summary>The host takes the pick: checks it again for that player, charges them and calls the ally down.</summary>
        internal static bool Buy(CharacterMaster leader, PickupIndex pick, Vector3 relay) => Buy(leader, byPickup.TryGetValue(pick, out var c) ? c : null, relay);

        internal static bool Buy(CharacterMaster leader, AllyRegistry.Character c, Vector3 relay)
        {
            if (!NetworkServer.active || !leader) return false;
            if (!CanBuy(leader, c, out string why)) { Refused++; Plugin.Log.LogInfo($"Vox Relay: refused ({why ?? "unknown pick"})"); return false; }
            var body = leader.GetBody();
            if (!body) return false;
            // a little beyond the relay as the player stands (never onto them)
            Vector3 away = relay - body.footPosition; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = body.transform.forward;
            Vector3 spot = relay + away.normalized * 7f;
            int cost = Cost(c);
            leader.money -= (uint)cost;
            if (!Send(body, c, spot)) { leader.money += (uint)cost; Refused++; return false; }
            Followers.TryGetValue((leader, c.Id), out int n); Followers[(leader, c.Id)] = n + 1;
            Bought++;
            if (Row.CalledSound != "none" && body.isPlayerControlled && leader.bodyPrefab == Content.BodyPrefab) Cue.Play(Row.CalledSound, body.corePosition);
            Plugin.Log.LogInfo($"Vox Relay: {leader.name} bought {c.Name} for ${cost}");
            return true;
        }

        // ---------------------------------------------------------------- placing, following
        // who each player has bought and not lost: called down again on every new stage
        static readonly Dictionary<(CharacterMaster, string), int> Followers = new Dictionary<(CharacterMaster, string), int>();

        public static void Init()
        {
            SceneDirector.onPostPopulateSceneServer += Place;
            Stage.onServerStageBegin += _ => { incoming.Clear(); if (Followers.Count > 0 && Plugin.Instance) Plugin.Instance.StartCoroutine(Recall()); };
            Run.onRunDestroyGlobal += _ => { Followers.Clear(); incoming.Clear(); };
            GlobalEventManager.onCharacterDeathGlobal += r =>
            {
                // a follower that falls is gone for good (bought again at a relay)
                if (r == null || !r.victimMaster || !r.victimMaster.minionOwnership) return;
                var leader = r.victimMaster.minionOwnership.ownerMaster;
                foreach (var f in Followers.Where(x => x.Key.Item1 == leader).ToList())
                {
                    var mp = AllyRegistry.Get(f.Key.Item2)?.Master?.Invoke();
                    if (!mp || mp.GetComponent<CharacterMaster>().bodyPrefab != r.victimMaster.bodyPrefab) continue;
                    if (f.Value > 1) Followers[f.Key] = f.Value - 1; else Followers.Remove(f.Key);
                    break;
                }
            };
        }

        /// <summary>One relay per stage, near where the players arrive, while a player is Titus.</summary>
        static void Place(SceneDirector sd)
        {
            try
            {
                var row = Row;
                if (!NetworkServer.active || !RelayCard || row == null || !Run.instance || !DirectorCore.instance) return;
                var scene = SceneCatalog.mostRecentSceneDef;
                if (!scene || scene.sceneType != SceneType.Stage || !Allies.AnyTitus()) return;
                var rng = new Xoroshiro128Plus(Run.instance.stageRng.nextUlong);
                var sp = SpawnPoint.readOnlyInstancesList.FirstOrDefault(s => s);
                for (int i = 0; i < (int)row.PerStage; i++)
                {
                    GameObject go = null;
                    if (sp) go = DirectorCore.instance.TrySpawnObject(new DirectorSpawnRequest(RelayCard,
                        new DirectorPlacementRule { placementMode = DirectorPlacementRule.PlacementMode.Approximate, position = sp.transform.position, minDistance = 15f, maxDistance = 60f }, rng));
                    if (!go) go = DirectorCore.instance.TrySpawnObject(new DirectorSpawnRequest(RelayCard, new DirectorPlacementRule { placementMode = DirectorPlacementRule.PlacementMode.Random }, rng));
                    if (go) { Placed++; LastPlacement = $"{scene.cachedName} at {go.transform.position}"; } else LastPlacement = scene.cachedName + ": no room for it";
                }
                Plugin.Log.LogInfo("Vox Relay: " + LastPlacement);
            }
            catch (Exception e) { Plugin.Log.LogError("Vox Relay: " + e); }
        }

        /// <summary>A new stage: everyone a player has bought and not lost is called down again around them, free, once they are on
        /// the ground: one after another, each at a place of its own.</summary>
        static IEnumerator Recall()
        {
            yield return new WaitForSeconds(3f);
            float t0 = Time.time;
            var pending = Followers.Keys.Select(k => k.Item1).Where(m => m).Distinct().ToList();
            while (pending.Count > 0 && Time.time - t0 < 45f)
            {
                foreach (var leader in pending.ToArray())
                {
                    if (!leader) { pending.Remove(leader); continue; }
                    var body = leader.GetBody();
                    if (!body || !body.characterMotor || !body.characterMotor.isGrounded || body.currentVehicle) continue;
                    pending.Remove(leader);
                    if (Plugin.Instance) Plugin.Instance.StartCoroutine(Recall(leader));
                }
                yield return new WaitForSeconds(0.5f);
            }
        }

        static IEnumerator Recall(CharacterMaster leader)
        {
            var who = Followers.Where(f => f.Key.Item1 == leader).Select(f => (c: AllyRegistry.Get(f.Key.Item2), n: f.Value)).Where(x => x.c?.Arrive != null)
                .OrderBy(x => x.c.Order).SelectMany(x => Enumerable.Repeat(x.c, x.n)).ToList();
            for (int i = 0; i < who.Count; i++)
            {
                var body = leader ? leader.GetBody() : null; if (!body) yield break;
                int need = who.Take(i + 1).Count(x => x == who[i]);
                if (Count(leader, who[i]) < need && !Send(body, who[i], Place(body, i))) Plugin.Log.LogWarning($"follower {who[i].Id} could not be called to this stage");
                Recalled++;
                yield return new WaitForSeconds(0.5f);
            }
        }
        public static int Recalled;

        /// <summary>The i-th place around a player: six to a ring, ahead first, each with ground near their height.</summary>
        static Vector3 Place(CharacterBody body, int i)
        {
            Vector3 fwd = body.characterDirection ? body.characterDirection.forward : body.transform.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            int ring = i / 6; float[] turn = { 0f, 60f, -60f, 120f, -120f, 180f };
            Vector3 dir = Quaternion.AngleAxis(turn[i % 6] + ring * 30f, Vector3.up) * fwd, home = body.footPosition;
            for (float r = 9f + ring * 8f; r > 3f; r -= 2f)
                if (Physics.Raycast(home + dir * r + Vector3.up * 15f, Vector3.down, out var g, 30f, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) && Mathf.Abs(g.point.y - home.y) < 6f) return g.point;
            return home + dir * 3f;
        }
    }

    /// <summary>On each Vox Relay: fills the game's picker with the allies for whoever opens it, and takes their pick (host).</summary>
    public sealed class VoxRelay : MonoBehaviour
    {
        PickupPickerController picker; NetworkUIPromptController prompt;
        public static int Opened;

        void Awake()
        {
            picker = GetComponent<PickupPickerController>();
            prompt = GetComponent<NetworkUIPromptController>();
            if (!picker) return;
            picker.onServerInteractionBegin.AddListener(OnOpen);
            picker.onPickupSelected.AddListener(OnPicked);
        }

        void Start() { if (NetworkServer.active && picker) picker.SetAvailable(true); }

        // (host) the menu for the player who opened it: greyed where they can't afford it or have as many as its cap
        void OnOpen(Interactor activator)
        {
            if (!NetworkServer.active || !activator) return;
            var body = activator.GetComponent<CharacterBody>();
            var leader = body ? body.master : null;
            if (!leader) return;
            picker.SetOptionsServer(Shop.OptionsFor(leader).ToArray());
            Opened++;
        }

        // (host) their pick, checked again and paid by them alone
        void OnPicked(int pickupIndex) => Take(new PickupIndex(pickupIndex));
        void OnPicked(PickupIndex pick) => Take(pick);
        void Take(PickupIndex pick)
        {
            if (!NetworkServer.active) return;
            var leader = prompt ? prompt.currentParticipantMaster : null;
            if (!leader) return;
            if (!Shop.Buy(leader, pick, transform.position)) Util.PlaySound("Play_UI_insufficient_funds", gameObject);
            if (prompt) prompt.ClearParticipant();
        }
    }
}
