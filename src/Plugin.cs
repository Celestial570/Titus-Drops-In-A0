using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using RoR2;
using RoR2.ContentManagement;
using UnityEngine;

namespace TitusDropsIn
{
    [BepInPlugin(Guid, "Titus Drops In", Version)]
    [BepInDependency(RiskOptions.Guid, BepInDependency.DependencyFlags.SoftDependency)]   // its Settings page when installed; never required
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "celestial570.titusdropsin";
        public const string Version = ModInfo.Version;
        public static ManualLogSource Log;
        public static Plugin Instance;
        public static ConfigEntry<string> CfgSm2Dir, CfgDow2Dir;
        /// <summary>Each enemy faction artifact's own on/off switch (artifacts.controls -> setting), under the Tyranids master switch.</summary>
        public static readonly System.Collections.Generic.Dictionary<string, ConfigEntry<bool>> CfgFactions = new System.Collections.Generic.Dictionary<string, ConfigEntry<bool>>();
        public static ConfigEntry<bool> CfgTyranids, CfgVoice;
        public static ConfigEntry<KeyboardShortcut> CfgReloadKey;
        public static ConfigEntry<Sm2Model.DetailSetting> CfgDetail;
        public static string Sm2Error;
        float volumeTimer;

        void Awake()
        {
            Log = Logger; Instance = this;
            CfgSm2Dir = Config.Bind("01. Space Marine 2", "Folder", "", "Your Warhammer 40,000: Space Marine 2 folder. Leave empty: found through Steam. Takes effect the next time the game starts.");
            CfgDow2Dir = Config.Bind("01. Space Marine 2", "Dawn of War II folder", "", "Your Warhammer 40,000: Dawn of War II folder (the one holding GameAssets). Leave empty: found through Steam. Optional: without it (or with \"off\" here) the mod leaves its units out. The Terminators, the Orks, the Eldar and most of the Chaos warband are read from your own copy; nothing of the game is shipped with the mod. Takes effect the next time the game starts.");
            CfgTyranids = Config.Bind("02. Tyranids", "Tyranids in the enemy pool", true, "Master switch for every enemy faction artifact (the Hive Fleet, the Thousand Sons, the Black Crusade, the Orks, the Eldar). When on, a faction replaces every stage's monsters while its artifact is enabled in the lobby.");
            foreach (var row in Sheets.Artifacts)
                if (row.Enabled) CfgFactions[row.Controls] = Config.Bind("02. Tyranids", row.Name, true, $"Whether the {row.Name} can be used: with it off, the artifact does nothing even when enabled in the lobby. Applies from the next stage.");
            CfgVoice = Config.Bind("03. Sound", "Titus speaks", true, "Titus's own combat lines from Space Marine 2.");
            var key = (KeyCode)Enum.Parse(typeof(KeyCode), Sheets.Survivor[0].ReloadKey);
            CfgReloadKey = Config.Bind("04. Controls", "Reload", new KeyboardShortcut(key), "Reloads the bolt weapon, or vents the heat of a heavy weapon. The game's own default puts the special skill on R too; change this, or the special's key in the game's controls, if both are on R.");
            CfgDetail = Config.Bind("05. Performance", "Model detail", Sm2Model.DetailSetting.Balanced, "How detailed the Space Marine 2 models are. Balanced uses SM2's own lower-detail versions for the swarm (as SM2 does at a distance) and Titus one step below full; High draws SM2's full models everywhere (slow with a big swarm); Fast goes one step lower again. Takes effect the next time the game starts.");
            // the 40K settings page (Risk of Options, when installed): the folder and model detail apply at the next start
            RiskOptions.Add(CfgSm2Dir, restart: true); RiskOptions.Add(CfgDow2Dir, restart: true); RiskOptions.Add(CfgTyranids);
            foreach (var f in CfgFactions.Values) RiskOptions.Add(f); RiskOptions.Add(CfgVoice); RiskOptions.Add(CfgReloadKey); RiskOptions.Add(CfgDetail, restart: true);
            // the allies' loadouts and who each summon calls: once every ally has registered (content building), as the game finishes loading
            RoR2.RoR2Application.onLoad += AllyRegistry.Bind;
            RoR2.RoR2Application.onLoad += TitusArmour.Bind;

            var t0 = DateTime.Now;
            try
            {
                if (Sm2Files.Locate() == null) Sm2Error = "Warhammer 40,000: Space Marine 2 was not found. Install it from Steam, or set its folder in the mod's settings.";
                else
                {
                    Sm2Files.BuildIndex();
                    ReadAhead.Start();
                    Log.LogInfo($"Reading Space Marine 2 from {Sm2Files.Root}: {Sm2Files.Entries} archive entries indexed in {(DateTime.Now - t0).TotalSeconds:0.0}s");
                }
            }
            catch (Exception e) { Sm2Error = "Space Marine 2's archives could not be read: " + e.Message; Log.LogError(e); }
            if (Sm2Error != null) Log.LogError(Sm2Error);
            Dow2Files.ProbeInBackground();   // optional Dawn of War II groundwork: worker-thread index + one log line, never fatal

            Mixer.Start();
            if (Sm2Error == null) Sounds.LoadAllAsync();
            ContentManager.collectContentPackProviders += add => add(new Content());
            var harmony = new Harmony(Guid);
            // every patch in the mod, each by itself: one the game has moved from under is named in the log and costs only itself
            foreach (var type in typeof(Plugin).Assembly.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0))
                try { harmony.PatchAll(type); }
                catch (System.Exception e) { Log.LogError($"{type.Name} could not be applied: {e.Message}"); }
            EnemyVoice.Listen();
            Legion.Init(harmony);
            States.ReloadBoltRifle.InitAmmoPack(harmony);
            Swarm.Hook();
            Events.Hook();
            Tyranids.Init();
            Allies.Init();
            Dow2Terminator.Init();
            Dreadnought.Init();
            Calgar.Init();
            Shop.Init();
            ForkCheck.Init();
        }

        void Update()
        {
            Mixer.UpdateListener(UnityEngine.Camera.main ? UnityEngine.Camera.main.transform : null);
            Notice.Tick();
            EdgeLight.Tick();
            Shade.Tick();
            volumeTimer -= UnityEngine.Time.unscaledDeltaTime;
            if (volumeTimer > 0f) return;
            volumeTimer = 1f;
            Mixer.Master = ConVar("volume_master");
            Mixer.Sfx = ConVar("volume_sfx");
            Mixer.Music = ConVar("volume_music");
            if (!UnityEngine.Application.isFocused && RoR2.Console.instance)
            {
                var mute = RoR2.Console.instance.FindConVar("mute_on_focus_lost") ?? RoR2.Console.instance.FindConVar("audio_focused_only");
                if (mute != null && mute.GetString() == "1") Mixer.Master = 0f;
            }
        }

        static readonly HashSet<string> told = new HashSet<string>();
        /// <summary>Something that should not fail did, in code that runs many times a second: said once, not hidden and not repeated.</summary>
        public static void Once(string what, Exception e) { if (told.Add(what)) Log.LogWarning($"{what} failed (said once): {e}"); }

        static float ConVar(string name)
        {
            try
            {
                var cv = RoR2.Console.instance ? RoR2.Console.instance.FindConVar(name) : null;
                if (cv != null && float.TryParse(cv.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                    return UnityEngine.Mathf.Clamp01(v / 100f);
            }
            catch { }
            return 1f;
        }

        void OnDestroy() { Mixer.Shutdown(); }
        void OnApplicationQuit() { Mixer.Shutdown(); }
    }

    /// <summary>All the mod's display texts, from the sheets.</summary>
    public static class Tokens
    {
        public static readonly Dictionary<string, string> Text = new Dictionary<string, string>();
        public static string Add(string token, string text) { Text[token] = text; return token; }
        /// <summary>Tokens whose text is made each time it is read (prices that scale with the run, a loadout from the settings).</summary>
        public static readonly Dictionary<string, System.Func<string>> Dynamic = new Dictionary<string, System.Func<string>>();
        public static string SkillName(string id) => "TITUS_SKILL_" + id + "_NAME";
        public static string SkillDesc(string id) => "TITUS_SKILL_" + id + "_DESC";
    }

    [HarmonyPatch(typeof(Language), nameof(Language.GetLocalizedStringByToken))]
    static class LanguagePatch
    {
        static bool Prefix(string token, ref string __result)
        {
            if (token != null && Tokens.Dynamic.TryGetValue(token, out var f)) { try { __result = f(); return false; } catch (Exception e) { Plugin.Once("writing " + token, e); } }   // text read live (the Vox Relay's prices)
            if (token != null && Tokens.Text.TryGetValue(token, out var s)) { __result = s; return false; }
            return true;
        }
    }
}
