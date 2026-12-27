using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using RoR2.UI;
using RoR2.UI.MainMenu;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>What a player has to know before playing (a game that could not be found), said once in the game's own dialog on the main menu.</summary>
    static class Notice
    {
        static bool said;
        static float menuSince = -1f;

        static string Text()
        {
            if (Plugin.Sm2Error != null)
                return Plugin.Sm2Error + "\n\nUntil then Titus, his allies and the enemy factions are left out: everything in this mod is read from your own copy of the game. Restart Risk of Rain 2 afterwards.";
            if (Content.Error != null)
                return "Titus could not be built from Space Marine 2's files, so he is left out. Checking the game's files in Steam (Properties, Installed Files, Verify) often helps. Details are in BepInEx's log.";
            string cfg = (Plugin.CfgDow2Dir?.Value ?? "").Trim();
            if (cfg.Length > 0 && !cfg.Equals("off", StringComparison.OrdinalIgnoreCase) && Dow2Files.Root == null)
                return "Dawn of War II was not found in the folder set in the mod's settings:\n" + cfg + "\n\nIts Orks, Eldar, daemons, Terminators and heroes are left out. Correct the folder (the one holding GameAssets), or empty the setting to have it found through Steam, and restart.";
            return null;
        }

        /// <summary>Called every frame: waits for the main menu to stand still, then speaks at most once.</summary>
        public static void Tick()
        {
            if (said) return;
            if (!MainMenuController.instance) { menuSince = -1f; return; }
            if (menuSince < 0f) menuSince = Time.unscaledTime;
            if (Time.unscaledTime - menuSince < 1.5f) return;
            said = true;
            string text = Text();
            if (text == null) return;
            var box = SimpleDialogBox.Create();
            if (!box) return;
            box.headerToken = new SimpleDialogBox.TokenParamsPair("Titus Drops In");
            box.descriptionToken = new SimpleDialogBox.TokenParamsPair(text);
            box.AddCancelButton("OK");
        }
    }

    /// <summary>Where Steam keeps its games: every library it knows, wherever Steam and Risk of Rain 2 themselves are.</summary>
    static class SteamFolders
    {
        /// <summary>The places a game of this folder name may be, likeliest first.</summary>
        public static List<string> Of(string game)
        {
            var found = new List<string>();
            string common = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            found.Add(Path.Combine(common, game));   // (beside Risk of Rain 2)
            foreach (var steam in new[] { Path.GetDirectoryName(Path.GetDirectoryName(common)), Environment.GetEnvironmentVariable("SteamPath"), FromRegistry(), @"C:\Program Files (x86)\Steam" })
            {
                if (string.IsNullOrEmpty(steam)) continue;
                try
                {
                    string list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                    if (!File.Exists(list)) continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\""))
                        found.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps", "common", game));
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Steam's list of game folders in {steam} could not be read: {e.Message}"); }
            }
            return found;
        }

        /// <summary>Steam's own folder as it notes it in the registry (reached by name: the class is not part of .NET Standard). Null: not there.</summary>
        static string FromRegistry()
        {
            try
            {
                var type = Type.GetType("Microsoft.Win32.Registry, mscorlib") ?? Type.GetType("Microsoft.Win32.Registry, Microsoft.Win32.Registry");
                return type?.GetMethod("GetValue", new[] { typeof(string), typeof(string), typeof(object) })?.Invoke(null, new object[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null }) as string;
            }
            catch (Exception e) { Plugin.Log.LogInfo("Steam's folder could not be read from the registry: " + e.Message); return null; }
        }
    }
}
