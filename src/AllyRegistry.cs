using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using RoR2;
using RoR2.Skills;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// Every AI ally the mod can call down: the loadouts each supports, how it arrives, and its place in the Vox Relay's shop
    /// (src/Shop.cs; price, cap and in-the-shop from the shop sheet, each also a setting). The settings appear by themselves
    /// (config file, and Risk of Options when installed).
    ///
    /// Registering a new AI character (in content building, before Shop.Build: it then has its place in the shop's menu):
    /// <code>
    /// AllyRegistry.Register(new AllyRegistry.Character {
    ///     Id = "MY_ALLY", Name = "My Ally", Group = "Dreadnoughts", Master = () => myMasterPrefab,
    ///     Slots = AllyRegistry.SlotsOf(myBodyPrefab),               // every variant in each skill family becomes a loadout choice
    ///     Arrive = (leader, spot, me) => MyAlly.CallDown(leader, spot, me) });   // its arrival (drop pod, teleport...); true when sent
    /// AllyRegistry.AddOption("MY_ALLY", "secondary", "Other Weapon", otherSkillDef);   // optional extra loadout choices
    /// </code>
    /// Give it a row in sheets/shop.json for its price, cap and menu order (without one: price 150, cap 1, in the shop). Its
    /// arrival spawns it with <c>AllyRegistry.Summon(me, leader, position)</c>, which gives it the loadout chosen for it. The shop
    /// checks its cap before it is called, and calls it down again on every new stage until it falls.
    /// </summary>
    public static class AllyRegistry
    {
        public sealed class Option { public string Name; public SkillDef Skill; }
        public sealed class Slot { public string Id, Name; public readonly List<Option> Options = new List<Option>(); }
        public sealed class Character
        {
            public string Id, Name, Group = "Allies";
            public Func<GameObject> Master;
            public List<Slot> Slots = new List<Slot>();
            /// <summary>Per slot ("primary"...), the skill it comes with when its setting is "Default" (when not its body's own first).</summary>
            public Dictionary<string, SkillDef> Defaults = new Dictionary<string, SkillDef>();
            /// <summary>Calls it down beside the leader at a spot (the shop's, or near the leader on a new stage); true when it is on its way.</summary>
            public Func<CharacterBody, Vector3, Character, bool> Arrive;
            /// <summary>Its portrait in the shop's menu (null: its body's).</summary>
            public Texture Icon;
            // the shop (the sheet's row, then the settings)
            public int BasePrice = 150, Cap = 1, Order = 100; public bool DefaultInShop = true; public string Arrival = "drop pod";
            internal Choice[] Picks; internal ConfigEntry<bool> InShopCfg; internal ConfigEntry<int> PriceCfg;
            public int Price => PriceCfg != null ? Math.Max(1, PriceCfg.Value) : BasePrice;
            public bool InShop => InShopCfg != null ? InShopCfg.Value : DefaultInShop;
            /// <summary>Its token in the shop's menu (a hidden pickup: the game's picker lists pickups).</summary>
            public RoR2.ItemDef MenuItem;
        }

        public static readonly List<Character> Characters = new List<Character>();
        static bool bound;

        public static Character Get(string id) => Characters.FirstOrDefault(c => c.Id == id);

        public static void Register(Character c)
        {
            if (c == null || string.IsNullOrEmpty(c.Id)) return;
            var row = Sheets.Shop.FirstOrDefault(r => r.Id == c.Id);
            if (row != null) { c.BasePrice = Mathf.Max(1, (int)row.Price); c.Cap = Mathf.Max(1, (int)row.Cap); c.DefaultInShop = row.Enabled; c.Order = (int)row.Order; c.Arrival = row.Arrival; }
            Characters.RemoveAll(x => x.Id == c.Id);
            Characters.Add(c);
            if (bound) BindCharacter(c);
        }

        /// <summary>An extra choice for one of an ally's slots (a SkillDef its body can run).</summary>
        public static void AddOption(string characterId, string slotId, string name, SkillDef skill)
        {
            var c = Get(characterId); if (c == null || skill == null) return;
            var s = c.Slots.FirstOrDefault(x => x.Id == slotId);
            if (s == null) { s = new Slot { Id = slotId, Name = char.ToUpper(slotId[0]) + slotId.Substring(1) }; c.Slots.Add(s); }
            if (!s.Options.Any(o => o.Skill == skill)) s.Options.Add(new Option { Name = name, Skill = skill });
            // in the slot's own skill family too: a loadout is picked, saved and sent to every machine as a variant of that family
            var fam = SlotOf(BodyOf(c), slotId)?.skillFamily;
            if (fam && !fam.variants.Any(v => v.skillDef == skill))
                fam.variants = fam.variants.Concat(new[] { new SkillFamily.Variant { skillDef = skill, viewableNode = new ViewablesCatalog.Node(skill.skillName, false) } }).ToArray();
        }

        static GameObject BodyOf(Character c) { var mp = c?.Master?.Invoke(); return mp ? mp.GetComponent<CharacterMaster>().bodyPrefab : null; }
        static GenericSkill SlotOf(GameObject body, string slotId)
        {
            var loc = body ? body.GetComponent<SkillLocator>() : null;
            if (!loc) return null;
            return slotId == "primary" ? loc.primary : slotId == "secondary" ? loc.secondary : slotId == "utility" ? loc.utility : loc.special;
        }

        /// <summary>A body's four skill slots, each with every variant its skill family holds as a choice.</summary>
        public static List<Slot> SlotsOf(GameObject bodyPrefab)
        {
            var list = new List<Slot>();
            var loc = bodyPrefab ? bodyPrefab.GetComponent<SkillLocator>() : null;
            if (!loc) return list;
            void Add(GenericSkill g, string id, string name)
            {
                if (!g || g.skillFamily == null) return;
                var s = new Slot { Id = id, Name = name };
                foreach (var v in g.skillFamily.variants) if (v.skillDef) s.Options.Add(new Option { Name = NameOf(v.skillDef), Skill = v.skillDef });
                if (s.Options.Count > 0) list.Add(s);
            }
            Add(loc.primary, "primary", "Primary"); Add(loc.secondary, "secondary", "Secondary"); Add(loc.utility, "utility", "Utility"); Add(loc.special, "special", "Special");
            return list;
        }

        static string NameOf(SkillDef d) => d.skillNameToken != null && Tokens.Text.TryGetValue(d.skillNameToken, out var t) ? t : (d.skillName ?? "?");

        // ------------------------------------------------------------------ loadouts
        /// <summary>A loadout slot left as the ally comes (its own kit, or its sheet's choice).</summary>
        public const string DefaultChoice = "Default (its own kit)";

        /// <summary>The loadout it is called down with now, one line ("Default" slots shown as its own kit's skill).</summary>
        public static string LoadoutText(Character c)
        {
            if (c == null || c.Slots.Count == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < c.Slots.Count; i++)
            {
                var d = Chosen(c, i);
                parts.Add(c.Slots[i].Options.FirstOrDefault(o => o.Skill == d)?.Name ?? c.Slots[i].Options.FirstOrDefault()?.Name ?? "-");
            }
            return string.Join(", ", parts.Distinct());
        }

        /// <summary>The skill chosen for one of its slots: the setting's, else what it comes with (null: its body's own first).</summary>
        static SkillDef Chosen(Character c, int i)
        {
            var slot = c.Slots[i];
            string pick = c.Picks != null && i < c.Picks.Length && c.Picks[i] != null ? c.Picks[i].Value : DefaultChoice;
            if (pick != DefaultChoice) { var opt = slot.Options.FirstOrDefault(o => o.Name == pick); if (opt != null) return opt.Skill; }
            return c.Defaults.TryGetValue(slot.Id, out var d) ? d : null;
        }

        /// <summary>
        /// (host) Spawns an ally beside its leader, facing them, on their team and following them, with the loadout chosen for it.
        /// The loadout goes into its master before its body spawns, as a player's does, so every machine gets the same skills.
        /// </summary>
        public static CharacterMaster Summon(Character c, CharacterBody leader, Vector3 p, GameObject masterPrefab = null)
        {
            var mp = masterPrefab ? masterPrefab : c?.Master?.Invoke();
            if (!NetworkServer.active || !mp || !leader || !leader.master) return null;
            Vector3 face = leader.footPosition - p; face.y = 0f;
            var lo = Loadout.RequestInstance();
            try
            {
                var body = mp.GetComponent<CharacterMaster>().bodyPrefab;
                var bi = body ? BodyCatalog.FindBodyIndex(body) : BodyIndex.None;
                if (c != null && bi != BodyIndex.None)
                {
                    var slots = BodyCatalog.GetBodyPrefabSkillSlots(bi);
                    for (int i = 0; i < c.Slots.Count; i++)
                    {
                        var want = Chosen(c, i); if (!want) continue;
                        int si = Array.IndexOf(slots, SlotOf(body, c.Slots[i].Id));
                        int v = si >= 0 && slots[si].skillFamily ? Array.FindIndex(slots[si].skillFamily.variants, x => x.skillDef == want) : -1;
                        if (v >= 0) lo.bodyLoadoutManager.SetSkillVariant(bi, si, (uint)v);
                        else Plugin.Log.LogWarning($"{c.Name}: {want.skillName} is not one of its {c.Slots[i].Name} skills");
                    }
                }
                return new MasterSummon
                {
                    masterPrefab = mp, position = p, rotation = face.sqrMagnitude > 0.01f ? Quaternion.LookRotation(face) : Quaternion.identity,
                    summonerBodyObject = leader.gameObject, ignoreTeamMemberLimit = true, loadout = lo,
                }.Perform();
            }
            finally { Loadout.ReturnInstance(lo); }
        }

        /// <summary>The ground at (or just under) a spot; the leader's own feet when there is none.</summary>
        public static Vector3 Ground(Vector3 p, CharacterBody leader) =>
            Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out var g, 20f, LayerIndex.world.mask) ? g.point + Vector3.up * 0.2f : leader.footPosition + Vector3.up * 0.2f;

        // ------------------------------------------------------------------ settings
        /// <summary>Makes every setting (once the game has loaded; registrations after that get theirs at once).</summary>
        public static void Bind()
        {
            if (bound) return;
            bound = true;
            foreach (var c in Characters.OrderBy(x => x.Order)) BindCharacter(c);
            Plugin.Log.LogInfo($"40K allies: {Characters.Count} characters ({string.Join(", ", Characters.Select(c => c.Id))})");
        }

        const string LoadoutSection = "06. 40K Allies - Loadouts", ShopSection = "07. 40K Allies - Vox Relay Shop";

        static void BindCharacter(Character c)
        {
            c.Picks = new Choice[c.Slots.Count];
            for (int i = 0; i < c.Slots.Count; i++)
            {
                var slot = c.Slots[i];
                if (slot.Options.Count < 2) continue;   // nothing to choose
                c.Picks[i] = Choice.Make(LoadoutSection, $"{c.Group}: {c.Name}: {slot.Name}", new[] { DefaultChoice }.Concat(slot.Options.Select(o => o.Name)).ToList(), 0,
                    $"The {slot.Name.ToLower()} skill {c.Name} is called down with. Applies to the next one called.");
            }
            c.InShopCfg = Plugin.Instance.Config.Bind(ShopSection, $"{c.Group}: {c.Name}: in the shop", c.DefaultInShop,
                $"Whether {c.Name} is offered at the Vox Relay. Applies the next time the relay's menu opens.");
            c.PriceCfg = Plugin.Instance.Config.Bind(ShopSection, $"{c.Group}: {c.Name}: price", c.BasePrice,
                $"{c.Name}'s base price in gold at the Vox Relay, scaled with difficulty like the game's own costs (sheet default {c.BasePrice}). Applies the next time the menu opens.");
            RiskOptions.Add(c.InShopCfg); RiskOptions.Add(c.PriceCfg);
        }

        /// <summary>
        /// A dropdown setting over a list known only at runtime. Its values are an enum made for it (BepInEx saves the names; Risk
        /// of Options shows every enum setting as a dropdown), mapped back to the display names here.
        /// </summary>
        internal class Choice
        {
            ConfigEntryBase entry; List<string> names; string[] members;
            public string Value
            {
                get
                {
                    string m = entry?.BoxedValue?.ToString();
                    int i = Array.IndexOf(members, m);
                    return i >= 0 ? names[i] : names[0];
                }
            }

            /// <summary>The setting behind the choice (null for a fixed one).</summary>
            public ConfigEntryBase Entry => entry;
            /// <summary>The position of the current value in the list.</summary>
            public int Index => Math.Max(0, names.IndexOf(Value));
            /// <summary>Sets the choice by its position in the list (saved with the config).</summary>
            public void Set(int i)
            {
                if (entry == null || names.Count == 0) return;
                i = Mathf.Clamp(i, 0, names.Count - 1);
                object v = entry.SettingType.IsEnum ? Enum.ToObject(entry.SettingType, i) : (object)members[i];
                if (!Equals(entry.BoxedValue, v)) entry.BoxedValue = v;
            }

            static ModuleBuilder module; static int made;
            static readonly MethodInfo bind = typeof(ConfigFile).GetMethods().First(m => m.Name == "Bind" && m.IsGenericMethodDefinition && m.GetParameters().Length == 4
                && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[1].ParameterType == typeof(string) && m.GetParameters()[3].ParameterType == typeof(string));

            public static Choice Make(string section, string key, List<string> names, int defaultIndex, string description)
            {
                var c = new Choice { names = names };
                var used = new HashSet<string>();
                c.members = names.Select(n =>
                {
                    var chars = n.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray();
                    string s = new string(chars).Trim('_'); while (s.Contains("__")) s = s.Replace("__", "_");
                    if (s.Length == 0 || char.IsDigit(s[0])) s = "_" + s;
                    string u = s; int k = 2; while (!used.Add(u)) u = s + "_" + k++;
                    return u;
                }).ToArray();
                try
                {
                    if (module == null)
                        module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("TitusDropsInChoices"), AssemblyBuilderAccess.Run).DefineDynamicModule("Choices");
                    var eb = module.DefineEnum("TitusDropsInChoices.Choice" + made++, TypeAttributes.Public, typeof(int));
                    for (int i = 0; i < c.members.Length; i++) eb.DefineLiteral(c.members[i], i);
                    var type = eb.CreateTypeInfo().AsType();
                    var dv = Enum.ToObject(type, Mathf.Clamp(defaultIndex, 0, c.members.Length - 1));
                    c.entry = (ConfigEntryBase)bind.MakeGenericMethod(type).Invoke(Plugin.Instance.Config, new object[] { section, key, dv, description + " Choices: " + string.Join(", ", names) + "." });
                }
                catch (Exception e)
                {
                    // no runtime enums here: a plain text setting holding the choice's name
                    Plugin.Log.LogWarning("40K setting " + key + " as text: " + (e.InnerException ?? e).Message);
                    c.members = names.ToArray();
                    c.entry = Plugin.Instance.Config.Bind(section, key, names[Mathf.Clamp(defaultIndex, 0, names.Count - 1)], description + " Choices: " + string.Join(", ", names) + ".");
                }
                RiskOptions.Add(c.entry);
                return c;
            }
        }
    }

    /// <summary>
    /// Risk of Options (com.rune580.riskofoptions), when installed: this mod's settings on its own page of the game's Settings menu.
    /// Reached by reflection, so the mod neither needs it to build nor to run.
    /// </summary>
    public static class RiskOptions
    {
        public const string Guid = "com.rune580.riskofoptions";
        static bool looked; static Assembly asm; static MethodInfo addOption;
        public static bool Present => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(Guid);

        static bool Look()
        {
            if (looked) return asm != null;
            looked = true;
            if (!Present) return false;
            try
            {
                asm = BepInEx.Bootstrap.Chainloader.PluginInfos[Guid].Instance.GetType().Assembly;
                var mgr = asm.GetType("RiskOfOptions.ModSettingsManager");
                addOption = mgr?.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "AddOption" && m.GetParameters().Length == 3);
                var desc = mgr?.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "SetModDescription" && m.GetParameters().Length == 3);
                desc?.Invoke(null, new object[] { "Warhammer 40,000 content: Space Marine 2, Dawn of War II, Titus, the Tyranids, and the allies who drop in to fight beside you.", Plugin.Guid, "Titus Drops In" });
                if (addOption == null) asm = null;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Risk of Options: " + e.Message); asm = null; }
            return asm != null;
        }

        /// <summary>Adds one setting to the page (a checkbox, key, dropdown or text box by its type); restart marks it as needing one.</summary>
        public static void Add(ConfigEntryBase entry, bool restart = false)
        {
            if (entry == null || !Look()) return;
            try
            {
                var t = entry.SettingType;
                string type = t == typeof(bool) ? "CheckBoxOption" : t == typeof(KeyboardShortcut) ? "KeyBindOption" : t.IsEnum ? "ChoiceOption" : t == typeof(string) ? "StringInputFieldOption" : t == typeof(int) ? "IntFieldOption" : null;
                var ot = type != null ? asm.GetType("RiskOfOptions.Options." + type) : null;
                if (ot == null) return;
                object opt = null;
                foreach (var ctor in ot.GetConstructors().OrderByDescending(c => c.GetParameters().Length))
                {
                    var ps = ctor.GetParameters();
                    if (ps.Length == 0 || !ps[0].ParameterType.IsInstanceOfType(entry)) continue;
                    if (ps.Length == 2 && ps[1].ParameterType == typeof(bool)) { opt = ctor.Invoke(new object[] { entry, restart }); break; }
                    if (ps.Length == 1) { opt = ctor.Invoke(new object[] { entry }); break; }
                }
                if (opt != null) addOption.Invoke(null, new[] { opt, Plugin.Guid, "Titus Drops In" });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Risk of Options setting " + entry.Definition.Key + ": " + (e.InnerException ?? e).Message); }
        }
    }
}
