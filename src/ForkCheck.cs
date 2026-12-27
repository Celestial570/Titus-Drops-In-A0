using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Reflection;
using System.Text;
using RoR2;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn
{
    /// <summary>
    /// Whole-mod check, run by hand: only while %LOCALAPPDATA%\TitusDropsIn\forkcheck.flag exists (deleted as it starts).
    /// It plays one run as Titus by itself and writes forkcheck\report.txt plus screenshots next to it, then quits the game:
    ///  - Titus: each skill fired at a target (state entered, hit landed, the body animating), each skin and Customize Titus pieces;
    ///  - the Vox Relay: every ally bought through its own menu, then each ally filmed fighting a target;
    ///  - every enemy row spawned in turn and filmed attacking: drawn, animating (not frozen/T-posed), no NaN bones, on the ground,
    ///    and how far each melee hit lands from the strike (the fastest-moving bone) before it;
    ///  - stage 2 with every faction artifact on: the shared swarm rules on each director, the monster cap, who spawns;
    ///  - every warning and error logged meanwhile.
    /// The player's own Customize Titus choices are put back before it quits.
    /// </summary>
    public static partial class ForkCheck
    {
        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitusDropsIn", "forkcheck");
        public static string Flag => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitusDropsIn", "forkcheck.flag");
        static readonly StringBuilder report = new StringBuilder();
        static readonly Dictionary<string, int> logs = new Dictionary<string, int>();
        static readonly List<(float t, CharacterBody attacker, CharacterBody victim, float dmg, bool shot)> hits = new List<(float, CharacterBody, CharacterBody, float, bool)>();
        static CharacterBody titus, camTarget; static Vector3 camFrom = Vector3.right; static float camDist = 7f;
        static int shotN, fails;
        static string only = "";   // the flag's text: sections to run (empty: all)

        public static void Init()
        {
            try
            {
                if (!File.Exists(Flag)) return;
                only = File.ReadAllText(Flag).Trim().ToLowerInvariant();
                File.Delete(Flag);
                Directory.CreateDirectory(Dir);
                foreach (var f in Directory.GetFiles(Dir)) try { File.Delete(f); } catch { }
                Application.logMessageReceived += OnLog;
                Spy.On();
                Plugin.Instance.gameObject.AddComponent<ForkWatch>();
                Plugin.Log.LogInfo("[forkcheck] whole-mod check on" + (only.Length > 0 ? " (" + only + ")" : ""));
                Plugin.Instance.StartCoroutine(SkipIntro());
                Plugin.Instance.StartCoroutine(Run());
            }
            catch (Exception e) { Plugin.Log.LogError("[forkcheck] " + e); }
        }

        static bool Want(string section) => only.Length == 0 || only.Contains(section);

        static void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            if (msg.StartsWith("[forkcheck]")) return;
            string key = type + ": " + (msg.Length > 220 ? msg.Substring(0, 220) : msg);
            if (type == LogType.Exception && !string.IsNullOrEmpty(stack)) key += " @ " + (stack.Split('\n').FirstOrDefault(l => l.Contains("TitusDropsIn")) ?? string.Join(" < ", stack.Split('\n').Take(4)));
            lock (logs) { logs.TryGetValue(key, out int n); logs[key] = n + 1; }
        }

        static void Line(string s) { report.AppendLine(s); Plugin.Log.LogInfo("[forkcheck] " + s); }
        static void Check(string name, bool ok, string detail) { if (!ok) fails++; Line($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }

        static void Shot(string name)
        {
            if (meter) meter.SkipUntil = Time.unscaledTime + 0.4f;
            try { ScreenCapture.CaptureScreenshot(Path.Combine(Dir, $"{++shotN:000}-{Safe(name)}.png")); } catch { }
        }
        static bool StartsWithSafe(this string s, string with) => s != null && s.StartsWith(with, StringComparison.Ordinal);
        static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());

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
            try { IntroCutsceneController.shouldSkip = true; } catch { }
        }

        // ------------------------------------------------------------------------------------------------ the run
        static IEnumerator Run()
        {
            float tStart = Time.realtimeSinceStartup, wait = -1f;
            while (!RoR2Application.loadFinished || !RoR2.UI.MainMenu.MainMenuController.instance || LocalUserManager.GetFirstLocalUser() == null || RoR2.Console.instance == null)
            {
                if (Time.realtimeSinceStartup - tStart > 300f) { Finish("the main menu never came up"); yield break; }
                if (RoR2Application.loadFinished && RoR2.UI.MainMenu.MainMenuController.instance && LocalUserManager.GetFirstLocalUser() == null)
                {
                    if (wait < 0f) wait = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - wait > 6f) { SignIn(); wait = Time.realtimeSinceStartup; }
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(4f);
            if (!Content.Built)
            {
                // no Titus: the player is told why on the menu, and the rest of the game must work as if the mod weren't there
                Check("notice", UnityEngine.Object.FindObjectOfType<RoR2.UI.SimpleDialogBox>(), "the reason on the main menu: " + (Plugin.Sm2Error ?? Content.Error ?? "none")); Shot("notice"); yield return new WaitForSecondsRealtime(1f);
                RoR2.Console.instance.SubmitCmd((NetworkUser)null, "transition_command \"gamemode ClassicRun; host 0;\"");
                float tn = Time.realtimeSinceStartup;
                while (!PreGameController.instance && Time.realtimeSinceStartup - tn < 60f) yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForSecondsRealtime(3f); Shot("lobby-without-titus"); yield return new WaitForSecondsRealtime(1f);
                if (PreGameController.instance) PreGameController.instance.StartLaunch();
                tn = Time.realtimeSinceStartup; var lu = LocalUserManager.GetFirstLocalUser();
                while (!lu.cachedBody && Time.realtimeSinceStartup - tn < 90f) yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForSecondsRealtime(12f); Shot("run-without-titus"); yield return new WaitForSecondsRealtime(1f);
                Check("the game without the mod's content", lu.cachedBody && Exceptions() == 0, $"{(lu.cachedBody ? lu.cachedBody.GetDisplayName() + " on " + Stage.instance?.sceneDef?.cachedName : "no survivor")}; {Exceptions()} errors");
                Finish("nothing of the mod to check"); yield break;
            }
            Line($"build: Titus {Content.Built} ({Content.Error ?? "no error"}); skins {Skins.All.Count}/{Skins.Titus.Length}; enemies {Tyranids.All.Count}/{Sheets.Enemies.Length} ({Tyranids.Error ?? "no error"}); " +
                $"heroes {Dow2Heroes.All.Count}; allies in the registry {AllyRegistry.Characters.Count}; armour slots {TitusArmour.Slots.Count} ({string.Join(", ", TitusArmour.Slots.Select(s => s.Id + " " + s.Options.Skip(1).Count(o => o.Available) + "/" + (s.Options.Count - 1)))}), left out: {(TitusArmour.Dropped.Count == 0 ? "none" : string.Join("; ", TitusArmour.Dropped))}");
            Check("enemy shots built", Projectiles.Missing.Count == 0 && Projectiles.Error == null, $"{Projectiles.All.Count()} built, {Projectiles.Missing.Count} missing" + (Projectiles.Missing.Count > 0 ? ": " + string.Join("; ", Projectiles.Missing.Take(4)) : "") + (Projectiles.Error != null ? "; " + Projectiles.Error : ""));
            Check("clips", Content.ClipFailures.Count == 0, Content.ClipFailures.Count == 0 ? "every Titus clip loaded" : "failed: " + string.Join(", ", Content.ClipFailures));
            var saved = TitusArmour.Slots.ToDictionary(s => s, TitusArmour.Current);
            // (a check that was cut short leaves its own lobby picks behind: those aren't the player's, so go back to Titus's own armour)
            if (LobbyPicks.All(k => saved.Any(s => s.Key.Id == k.Key && s.Value >= 0 && s.Value < s.Key.Options.Count && s.Key.Options[s.Value].Id == k.Value)))
            { foreach (var s in saved.Keys.ToArray()) saved[s] = 0; Line("the last check's armour was still on; Titus's own goes back on at the end"); }
            var user = LocalUserManager.GetFirstLocalUser();
            RoR2.ConVar.BaseConVar podVar = null; string podWas = null;
            try
            {
                podVar = typeof(Stage).GetField("stage1PodConVar", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as RoR2.ConVar.BaseConVar;
                podWas = podVar?.GetString(); podVar?.SetString("0");
            }
            catch { }
            RoR2.Console.instance.SubmitCmd((NetworkUser)null, "transition_command \"gamemode ClassicRun; host 0;\"");
            float t1 = Time.realtimeSinceStartup;
            while (!PreGameController.instance || user.currentNetworkUser == null)
            {
                if (Time.realtimeSinceStartup - t1 > 60f) { Finish("no character select"); yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(2f);
            user.currentNetworkUser.SetSurvivorPreferenceClient(Content.Survivor);
            yield return new WaitForSecondsRealtime(3f);
            // --- the lobby: Customize Titus on the display
            if (Want("lobby")) yield return Lobby();
            PreGameController.instance.StartLaunch();
            t1 = Time.realtimeSinceStartup;
            while (true)
            {
                titus = user.cachedBody;
                if (titus && RoR2.Run.instance && titus.characterMotor && titus.characterMotor.isGrounded) break;
                if (Time.realtimeSinceStartup - t1 > 120f) { Finish("Titus never stood on the stage"); yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            try { if (podWas != null) podVar.SetString(podWas); } catch { }
            GlobalEventManager.onServerDamageDealt += OnDamage;
            Camera.onPreCull += Cam; Camera.onPostRender += CamRestore; Projectiles.EyeAt = CamEye;
            Tough(titus);
            foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
            ClearMonsters();
            yield return new WaitForSeconds(2.5f);
            Colliders("stage 1");
            if (titus) Line($"light on the smoke here {WarFx.Ambient}, the ground's tint {WarFx.Ground(titus.footPosition)}, ambient {RenderSettings.ambientMode} {RenderSettings.ambientLight} x{RenderSettings.ambientIntensity}, sun {(RenderSettings.sun ? RenderSettings.sun.color + " x" + RenderSettings.sun.intensity : "none")}");
            // "stage=NAME" and "diff=drizzle|rainstorm|monsoon" in the flag: the same checks somewhere else (names as in SceneCatalog)
            string place = Word("stage"), hard = Word("diff");
            if (hard != null) RoR2.Run.instance.selectedDifficulty = hard == "monsoon" ? DifficultyIndex.Hard : hard == "drizzle" ? DifficultyIndex.Easy : DifficultyIndex.Normal;
            if (place != null)
            {
                var to = SceneCatalog.GetSceneDefFromSceneName(place);
                if (!to) Check("stage " + place, false, "no such stage");
                else
                {
                    RoR2.Run.instance.nextStageScene = to;
                    yield return NextStage("moved to");
                    if (!titus) { Finish("lost on the way to " + place); yield break; }
                    foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
                    ClearMonsters();
                    yield return new WaitForSeconds(1.5f);
                }
            }

            // "light=stage,stage,...": the units' looks in each one's light, one after the other
            foreach (var where in (Word("light") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var to = SceneCatalog.GetSceneDefFromSceneName(where);
                if (!to) { Check("stage " + where, false, "no such stage"); continue; }
                RoR2.Run.instance.nextStageScene = to;
                yield return NextStage("moved to");
                if (!titus) { Finish("lost on the way to " + where); yield break; }
                foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
                ClearMonsters();
                yield return new WaitForSeconds(1.5f);
                yield return Safe(Light(), "in this stage's light");
            }
            if (Want("titus")) yield return Safe(TitusSkills(), "titus skills");
            if (Want("skins")) yield return Safe(SkinsAndArmour(), "skins and armour");
            if (Want("loadouts")) yield return Safe(Loadouts(), "every weapon and skill");
            if (Want("pieces")) yield return Safe(Pieces(), "every armour piece");
            if (Want("shop")) yield return Safe(ShopAndAllies(), "vox relay and allies");
            if (Want("enemies")) yield return Safe(Enemies(), "enemies");
            if (Want("factions")) yield return Safe(Factions(), "faction artifacts");

            if (Want("solo") && titus) yield return Safe(Solo(), "each faction alone");
            if (Word("company") != null && titus) yield return Safe(Company(), "the whole company");
            if (Word("war") != null && titus) yield return Safe(War(), "a long war");
            if (Want("flow") && titus) yield return Safe(Flow(), "a run's life");

            // the player's choices back
            foreach (var kv in saved) try { TitusArmour.Set(kv.Key, kv.Value); } catch { }
            Finish("sequence complete");
        }

        static IEnumerator Safe(IEnumerator part, string name)
        {
            Line($"--- {name}");
            while (true)
            {
                object cur;
                try { if (!part.MoveNext()) break; cur = part.Current; }
                catch (Exception e) { Check(name, false, "the check itself failed: " + e); break; }
                yield return cur;
            }
        }

        static void Finish(string why)
        {
            Line("done: " + why + $" ({fails} failed)");
            Line("--- log (warnings, errors, exceptions while the check ran)");
            lock (logs) foreach (var kv in logs.OrderByDescending(k => k.Value)) Line($"{kv.Value,4}x {kv.Key}");
            try { File.WriteAllText(Path.Combine(Dir, "report.txt"), report.ToString()); } catch { }
            try
            {
                string ic = Path.Combine(Dir, "icons"); Directory.CreateDirectory(ic);
                foreach (var (name, tex) in Icons.Made) if (tex) File.WriteAllBytes(Path.Combine(ic, Safe(name) + ".png"), tex.EncodeToPNG());
            }
            catch (Exception e) { Plugin.Log.LogWarning("icons: " + e.Message); }
            Camera.onPreCull -= Cam; Camera.onPostRender -= CamRestore; Projectiles.EyeAt = null;
            Plugin.Instance.StartCoroutine(QuitSoon());
        }
        static IEnumerator QuitSoon() { yield return new WaitForSecondsRealtime(2f); Application.Quit(); }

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
            catch { }
        }

        static void OnDamage(DamageReport r)
        {
            if (r == null || !r.attackerBody || !r.victimBody || r.dotType != DotController.DotIndex.None) return;   // (bleeding and burning are not blows)
            if (hits.Count < 20000) hits.Add((Time.time, r.attackerBody, r.victimBody, r.damageDealt, r.damageInfo?.inflictor && r.damageInfo.inflictor.GetComponent<RoR2.Projectile.ProjectileController>()));
        }

        /// <summary>Titus can't die during the check, but still takes hits (they are counted): a deep health pool topped up.</summary>
        static void Tough(CharacterBody b)
        {
            if (!b) return;
            b.bodyFlags |= CharacterBody.BodyFlags.IgnoreFallDamage;
            b.baseMaxHealth = 1e6f; b.levelMaxHealth = 0f; b.RecalculateStats();
            if (b.healthComponent) b.healthComponent.HealFraction(1f, default);
            Plugin.Instance.StartCoroutine(TopUp(b));
        }
        static IEnumerator TopUp(CharacterBody b)
        {
            while (b && b.healthComponent && b.healthComponent.alive) { if (b.healthComponent.combinedHealthFraction < 0.5f) b.healthComponent.HealFraction(1f, default); yield return new WaitForSeconds(1f); }
        }

        static void ClearMonsters()
        {
            foreach (var b in CharacterBody.readOnlyInstancesList.ToArray())
                if (b && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Monster && b.healthComponent && b.healthComponent.alive)
                    try { b.healthComponent.Suicide(); } catch { }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        /// <summary>The longest clear line from Titus (the gallery is filmed there).</summary>
        static Vector3 OpenDir()
        {
            Vector3 f = Flat(titus.characterDirection ? titus.characterDirection.forward : titus.transform.forward), best = f; float len = -1f;
            for (int i = 0; i < 16; i++)
            {
                var d = Quaternion.AngleAxis(i * 22.5f, Vector3.up) * f;
                float l = Physics.Raycast(titus.corePosition, d, out var h, 30f, LayerIndex.world.mask) ? h.distance : 30f;
                if (l > len) { len = l; best = d; }
            }
            return best;
        }
        static Vector3 Ground(Vector3 p) => Physics.Raycast(p + Vector3.up * 8f, Vector3.down, out var h, 30f, LayerIndex.world.mask) ? h.point : p;

        static Vector3 Flattest(out float off)
        {
            Vector3 best = titus.footPosition; off = float.MaxValue;
            var g = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
            if (!g) return best;
            foreach (var n in g.GetActiveNodesForHullMask(HullMask.Golem).OrderBy(x => x.nodeIndex * 7919 % 1009).Take(500))
            {
                if (!g.GetNodePosition(n, out var p) || Physics.Raycast(p + Vector3.up, Vector3.up, 25f, LayerIndex.world.mask)) continue;
                float worst = 0f;
                for (int i = 0; i < 24 && worst < off; i++)
                {
                    var at = p + Quaternion.Euler(0f, i * 45f + (i / 8) * 15f, 0f) * Vector3.forward * (4f + 5f * (i / 8));
                    worst = Mathf.Max(worst, Physics.Raycast(at + Vector3.up * 6f, Vector3.down, out var h, 20f, LayerIndex.world.mask) ? Mathf.Abs(h.point.y - p.y) : 20f);
                }
                if (worst < off) { off = worst; best = p; }
            }
            return best;
        }

        static CharacterBody Spawn(GameObject masterPrefab, Vector3 pos, Quaternion rot, TeamIndex team, bool ai = true)
        {
            if (!masterPrefab) return null;
            var m = new MasterSummon { masterPrefab = masterPrefab, position = pos, rotation = rot, teamIndexOverride = team, ignoreTeamMemberLimit = true, useAmbientLevel = true }.Perform();
            if (!m) return null;
            if (!ai) foreach (var a in m.GetComponents<RoR2.CharacterAI.BaseAI>()) a.enabled = false;
            return m.GetBody();
        }
        static void Kill(CharacterBody b) { try { if (b && b.healthComponent && b.healthComponent.alive) { b.healthComponent.godMode = false; b.healthComponent.Suicide(); } } catch { } }

        // ------------------------------------------------------------------------------------------------ measuring one character
        sealed class Probe
        {
            public CharacterBody B; public string Name;
            public float Motion, Frames, Visible, MinFoot = 99f, MaxFoot = -99f; public int Nan, Renderers; public readonly List<float> Foot = new List<float>(), Low = new List<float>();
            public readonly List<(float t, float s)> Speed = new List<(float, float)>();
            public readonly List<string> States = new List<string>();
            public readonly HashSet<string> Worn = new HashSet<string>();   // the game's own particles on its body (a state may hang one there itself, past the effect manager)
            public string Note = "", LowBone = ""; public readonly List<string> Clear = new List<string>(), FootLog = new List<string>(), Pops = new List<string>();
            public readonly int SpyAt = Spy.Seen.Count, HeardAt = EnemyVoice.Heard.Values.Sum(), PlayedAt = Spy.Played.Count; public readonly Dictionary<string, int> Fx0 = new Dictionary<string, int>(WarFx.Shown);
            public float MoveTime, RunSum, TopSpeed, Barrel;   // (DoW II rigs) time spent really moving, the run's weight over it; the barrels' fastest turn
        }

        /// <summary>Meshes of the monster or survivor a character was made from that are still drawn on it (none should be).</summary>
        static string Foreign(Transform mt)
        {
            var seen = new List<string>();
            foreach (var r in mt.GetComponentsInChildren<Renderer>(false))
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || !r.enabled || r.forceRenderingOff) continue;
                bool ours = false;
                for (var t = r.transform; t && t != mt; t = t.parent) if (t.name.StartsWith("SM2") || t.name.StartsWith("DOW2") || t.name.StartsWith("Dow2") || t.name.StartsWith("Tarantula")) { ours = true; break; }
                if (!ours) seen.Add(r.name);
            }
            return string.Join(" ", seen.Distinct().Take(6));
        }

        /// <summary>Films and measures a body for some seconds: bones moving, drawn, on its feet, NaN-free, its strikes' timing.</summary>
        static IEnumerator Measure(Probe p, float seconds, float[] shots = null)
        {
            var b = p.B;
            var mt = b && b.modelLocator ? b.modelLocator.modelTransform : null;
            if (!mt) { p.Note = "no model"; yield break; }
            var smrs = mt.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            p.Renderers = smrs.Count(r => r.gameObject.activeInHierarchy && r.enabled && r.sharedMaterial);
            // "drawn" by Unity, yet nothing to see: no mesh, or every vertex colour transparent
            foreach (var r in smrs)
                if (r.gameObject.activeInHierarchy && r.enabled && (!r.sharedMesh || r.sharedMesh.colors32 is Color32[] vc && vc.Length > 0 && vc.All(c => c.a == 0))) p.Clear.Add(r.name);
            string foreign = Foreign(mt);
            if (foreign != "") p.Clear.Add("the game's own model shows (" + foreign + ")");
            var bones = smrs.SelectMany(r => r.bones ?? new Transform[0]).Where(x => x).Distinct().ToArray();
            if (bones.Length == 0) bones = mt.GetComponentsInChildren<Transform>(true);
            // which meshes each bone carries: a put-away gun or the game's own hidden skeleton moves unseen, and says nothing about the look
            var carries = new List<int>[bones.Length]; var shown = new bool[smrs.Length]; var seenLast = new bool[bones.Length];
            {
                var at = new Dictionary<Transform, int>(); for (int i = 0; i < bones.Length; i++) { at[bones[i]] = i; carries[i] = new List<int>(); }
                for (int r = 0; r < smrs.Length; r++) foreach (var x in (smrs[r].bones ?? new Transform[0]).Where(x => x).Distinct()) if (at.TryGetValue(x, out int i)) carries[i].Add(r);
            }
            var lastR = bones.Select(x => x.localRotation).ToArray(); var lastL = bones.Select(x => x.localPosition).ToArray();
            // measured in the model's own space (its metres): a body shoved or carried along is the game's doing, a jump in here is the animation's
            float ms = Mathf.Max(1e-3f, Mathf.Abs(mt.lossyScale.y));
            var lastP = bones.Select(x => mt.InverseTransformPoint(x.position) * ms).ToArray();
            Vector3 mtAt = mt.position; Quaternion mtRot = mt.rotation; string lastMove = ""; var tops = new List<(float d, string n)>(); string lastTops = ""; int shoves = 0; float shoveMax = 0f; Vector3 lastShove = Vector3.zero;
            var sh = new List<float>(shots ?? new float[0]);
            var machines = b.GetComponents<EntityStateMachine>(); var vis0 = mt.GetComponentInChildren<TyranidVisual>(true);
            ClipPlayer sm2 = null; float lastPosed = 0f, poseDt = Time.deltaTime;
            string lastState = ""; float nextFoot = 0f; float lastTop = 0f, lastDt = 0f; string lastBone = "";
            Dow2Animator anim = mt.GetComponentInChildren<Dow2Animator>(true); float nextAnim = 0f;
            var rig = mt.GetComponentInChildren<Dow2Rig>(true); var barrel = rig ? rig.AltBarrel : null; var barrelWas = barrel ? barrel.localRotation : Quaternion.identity;
            Vector3 was = b.transform.position; float going = 0f;
            for (float t = 0f; t < seconds && b; t += Time.deltaTime)
            {
                yield return null;
                if (!b || !mt) break;
                // (the pose on the bones now was made at the end of the last frame: over that frame's time, not this one's)
                float dt = Mathf.Max(1e-4f, poseDt), top = 0f; int topAt = 0; poseDt = Time.deltaTime; float turnMost = 0f, slidMost = 0f; string turnName = "", slidName = "";
                if (!anim) anim = mt.GetComponentInChildren<Dow2Animator>(true);   // (an enemy's joins it a frame after it spawned)
                if (!sm2 || !sm2.isActiveAndEnabled || !sm2.HasPosed) sm2 = mt.GetComponentsInChildren<ClipPlayer>(false).FirstOrDefault(c => c.isActiveAndEnabled && c.HasPosed);
                Vector3 shove = mt.position - mtAt; float spun = Quaternion.Angle(mt.rotation, mtRot); mtAt = mt.position; mtRot = mt.rotation;
                // jerked to and fro: this frame's step goes against the last one's, both of a hand's breadth or more
                if (shove.magnitude > 0.1f && lastShove.magnitude > 0.1f && Vector3.Dot(shove, lastShove) < 0f) { shoves++; shoveMax = Mathf.Max(shoveMax, shove.magnitude); }
                lastShove = shove; tops.Clear();
                for (int r = 0; r < smrs.Length; r++) shown[r] = smrs[r] && smrs[r].enabled && smrs[r].gameObject.activeInHierarchy && !smrs[r].forceRenderingOff;
                for (int i = 0; i < bones.Length; i++)
                {
                    var x = bones[i]; if (!x) continue;
                    bool drawn = carries[i].Count == 0; for (int c = 0; c < carries[i].Count && !drawn; c++) drawn = shown[carries[i][c]];
                    bool was0 = seenLast[i]; seenLast[i] = drawn;
                    var q = x.localRotation; var pos = mt.InverseTransformPoint(x.position) * ms;
                    if (float.IsNaN(q.x) || float.IsNaN(pos.x) || float.IsInfinity(pos.x)) { p.Nan++; continue; }
                    float own = Quaternion.Angle(lastR[i], q), slid = (x.localPosition - lastL[i]).magnitude * ms; lastL[i] = x.localPosition;
                    p.Motion += own;
                    if (drawn && own > turnMost) { turnMost = own; turnName = x.name; }
                    if (drawn && slid > slidMost) { slidMost = slid; slidName = x.name; }
                    float sp = (pos - lastP[i]).magnitude / dt; if (drawn && was0 && sp > top && sp < 200f && !x.name.Contains("teeth")) { top = sp; topAt = i; }
                    if (drawn && was0 && sp * dt > 0.2f) tops.Add((sp * dt, x.name));
                    lastR[i] = q; lastP[i] = pos;
                }
                p.Speed.Add((Time.time, top));
                // a pop: one frame's jump (over 0.25 m) between two much calmer ones
                int sn = p.Speed.Count;
                // (a creature nobody saw is posed one frame in four: the pose that catches up is no pop)
                if (sn > 2 && lastTop * lastDt > 0.25f && lastPosed < lastDt * 1.7f && p.Speed[sn - 3].s < lastTop * 0.35f && top < lastTop * 0.35f) p.Pops.Add($"{t:0.00}s {lastBone} {lastTop * lastDt:0.00} m ({lastState}{(vis0 && vis0.Player != null ? " " + vis0.Player.CurrentFull : "")}; frame {lastDt * 1000f:0} ms; {lastTops}; {lastMove}{(anim ? "; " + anim.DebugState() : sm2 ? "; " + sm2.Detail() : "")})");
                lastTops = tops.Count + " bones over 0.2 m: " + string.Join(" ", tops.OrderByDescending(x => x.d).Take(4).Select(x => $"{x.n} {x.d:0.00}")); lastMove = $"model moved {shove.magnitude:0.00} m, turned {spun:0}, own turn {turnName} {turnMost:0}, own slide {slidName} {slidMost:0.00}";
                lastPosed = sm2 && sm2.PosedThisFrame ? sm2.PosedDt : 0f;
                lastTop = top; lastDt = dt; lastBone = bones[topAt] ? bones[topAt].name : "?";
                // how fast it really travels, and whether it runs meanwhile (a walk clip that doesn't play is a glide)
                Vector3 step = b.transform.position - was; was = b.transform.position; step.y = 0f;
                float gs = step.magnitude / dt; if (gs < 60f) going = Mathf.Lerp(going, gs, 1f - Mathf.Exp(-6f * dt));
                p.TopSpeed = Mathf.Max(p.TopSpeed, going);
                if (anim && going > 1.5f && !p.States.LastOrDefault().StartsWithSafe("Head")) { p.MoveTime += dt; p.RunSum += anim.RunWeight * dt; }
                if (barrel) { p.Barrel = Mathf.Max(p.Barrel, Quaternion.Angle(barrelWas, barrel.localRotation) / dt); barrelWas = barrel.localRotation; }
                p.Frames++;
                if (smrs.Any(r => r && r.isVisible && r.enabled && r.gameObject.activeInHierarchy)) p.Visible++;
                // the feet against the ground: the lowest point really drawn (every 23rd vertex, skinned) against the body's foot position;
                // bones say nothing for the Dreadnoughts and Calgar, whose rigs carry some under the floor
                if (p.Frames % 10 == 0)
                    foreach (var ps in b.GetComponentsInChildren<ParticleSystem>(false).Concat(mt.GetComponentsInChildren<ParticleSystem>(false)))
                    {
                        if (!ps.isPlaying || !ps.GetComponent<ParticleSystemRenderer>() || !ps.GetComponent<ParticleSystemRenderer>().enabled) continue;
                        var top0 = ps.transform; while (top0.parent && top0.parent != mt && top0.parent != b.transform && !bones.Contains(top0.parent)) top0 = top0.parent;
                        if (p.Worn.Count < 12) p.Worn.Add(top0.name + (top0 == ps.transform ? "" : "/" + ps.name));
                    }
                if (Time.time >= nextFoot && b.characterMotor && b.characterMotor.isGrounded && !machines.Any(m => m && m.state != null && m.state.GetType().Name == "SpawnState"))   // (rising out of the ground)
                {
                    nextFoot = Time.time + 0.3f;
                    float minY = float.MaxValue; string low = ""; Vector3 lowAt = Vector3.zero;
                    float footY = float.MaxValue; string footLow = ""; Vector3 footAt = Vector3.zero;
                    foreach (var (q, bone) in TyranidFit.Skinned(mt, 11, null, true))
                    {
                        var at = mt.TransformPoint(q); string bn = bone ? bone.name : "?";
                        if (at.y < minY) { minY = at.y; lowAt = at; low = bn; }
                        if (at.y < footY && (bn.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("toe", StringComparison.OrdinalIgnoreCase) >= 0)) { footY = at.y; footAt = at; footLow = bn; }
                    }
                    // its feet where the rig has them (a long blade or a tail reaches over the edge of a slope); the lowest point is kept beside it
                    if (footY < float.MaxValue)
                    {
                        // (not while it strikes: a hammer or a fist driven into the ground belongs there)
                        if (!(vis0 && vis0.Player != null && !string.IsNullOrEmpty(vis0.Player.CurrentFull)) && Physics.Raycast(new Vector3(lowAt.x, b.corePosition.y + 1f, lowAt.z), Vector3.down, out var under, 30f, LayerIndex.world.mask)) p.Low.Add(minY - under.point.y);
                        minY = footY; lowAt = footAt; low = footLow;
                    }
                    // the ground straight under (or over) that point: on a slope it is not the height under his middle
                    if (minY < float.MaxValue && Physics.Raycast(new Vector3(lowAt.x, b.corePosition.y + 1f, lowAt.z), Vector3.down, out var floor, 30f, LayerIndex.world.mask)) 
                    {
                        float gap = minY - floor.point.y;
                        // on a slope a level model has one foot over the ground and one under: right anywhere between the ground there and under its middle
                        float mid = b.footPosition.y - floor.point.y; if (gap * mid > 0f) gap = Mathf.Abs(gap) <= Mathf.Abs(mid) ? 0f : gap - mid;
                        p.Foot.Add(gap); p.LowBone = low;
                        p.FootLog.Add($"{t:0.0}s {gap:0.00} {low} {lastState}{(vis0 && vis0.Player != null ? " " + vis0.Player.CurrentFull : "")}");
                    }
                }
                foreach (var m in machines)
                {
                    var st = m && m.state != null ? m.state.GetType().Name : null;
                    if (st != null && st != "Idle" && st != "GenericCharacterMain" && st != lastState) { string tag = (m.customName == "Body" ? "body:" : "") + st; if (p.States.Count < 16 && !p.States.Contains(tag)) p.States.Add(tag); lastState = st; }
                }
                for (int i = sh.Count - 1; i >= 0; i--) if (t >= sh[i]) { Shot($"{p.Name}-{sh[i]:0.0}"); sh.RemoveAt(i); }
                if (anim && Time.time >= nextAnim) { nextAnim = Time.time + 1f; try { Plugin.Log.LogInfo($"[forkcheck] {p.Name} t{t:0.0} {anim.DebugState()}"); } catch { } }
            }
            if (shoves > 3) p.Note += $"{(p.Note.Length > 0 ? ", " : "")}jerked to and fro {shoves} times (up to {shoveMax:0.00} m a frame)";
        }

        /// <summary>Its hits on others: how long after the fastest bone movement before each (melee range) the damage landed.</summary>
        static string Sync(Probe p, out bool ok, out int melee)
        {
            ok = true; melee = 0;
            var mine = hits.Where(h => h.attacker == p.B).ToList();
            if (p.States.Contains("body:JellyNova")) return $"{mine.Count} hits (it bursts: no swing to time)";
            if (mine.Count == 0) { return "no hits landed"; }
            var lags = new List<float>();
            foreach (var h in mine)
            {
                if (h.shot || !h.victim || !p.B || (h.victim.corePosition - p.B.corePosition).magnitude > p.B.radius + h.victim.radius + 2f) continue;   // shots and spells travel
                melee++;
                // the swing's fastest moment within 0.5 s before to 0.35 s after the damage (a combo's follow-through, sped up after the
                // impact, is often faster than its wind-up: looking only before the hit found the previous swing's follow-through)
                var win = p.Speed.Where(s => s.t <= h.t + 0.35f && s.t >= h.t - 0.5f).ToList();
                if (win.Count == 0) continue;
                // of the moments nearly as fast as the fastest, the one nearest the damage: in a combo the blow before may be a touch faster
                float top = win.Max(s => s.s);
                var peak = win.Where(s => s.s >= top * 0.75f).OrderBy(s => Mathf.Abs(s.t - h.t)).First();
                lags.Add(h.t - peak.t);
            }
            if (lags.Count == 0) return $"{mine.Count} hits (all at range)";
            lags.Sort();
            float med = lags[lags.Count / 2];
            ok = med >= -0.3f && med <= 0.3f;
            return $"{mine.Count} hits, {melee} in melee range, the damage {med * 1000f:0} ms after the fastest swing (median; {lags.Count(l => l > 0.35f)} late, {lags.Count(l => l < -0.05f)} early)";
        }

        static void Report(Probe p, bool expectHits, float seconds)
        {
            bool drawn = p.Frames > 0 && p.Visible / p.Frames > 0.5f && p.Renderers > 0;
            float motionPerSec = p.Frames > 0 ? p.Motion / Mathf.Max(0.5f, seconds) : 0f;
            bool animates = motionPerSec > 40f;   // degrees of bone turn a second summed over the rig: a frozen or T-posed rig is near 0
            // the middle 80% of the samples (a spawn frame or a kill can put a bone far off for one frame)
            if (p.Foot.Count > 5) { var f = p.Foot.OrderBy(x => x).ToList(); p.MinFoot = f[f.Count / 10]; p.MaxFoot = f[f.Count * 9 / 10]; }
            // judged by the middle sample: a slam, a dragging tail or a jump leaves the ground for a moment, a sunk or floating unit stays so.
            // SM2's lesser sorcerer levitates in every clip.
            float mid = p.Foot.Count > 0 ? p.Foot.OrderBy(x => x).ElementAt(p.Foot.Count / 2) : 99f;
            bool feet = mid > 50f || (mid > -0.35f && mid < (p.Name.Contains("LESSER_SORCERER") ? 1.2f : 0.45f));
            // something else of it through the floor all the time (a staff hung wrong) is a fault too
            float lowMid = p.Low.Count > 0 ? p.Low.OrderBy(x => x).ElementAt(p.Low.Count / 2) : 0f;
            if (lowMid < -0.6f) { feet = false; p.Note += $"{(p.Note.Length > 0 ? ", " : "")}something reaches {-lowMid:0.00} m into the ground"; }
            string sync = Sync(p, out bool syncOk, out int melee);
            bool glides = p.MoveTime > 0.8f && p.RunSum / p.MoveTime < 0.4f;
            if (p.MoveTime > 0f) p.Note += $"{(p.Note.Length > 0 ? ", " : "")}moving {p.MoveTime:0.0} s (to {p.TopSpeed:0.0} m/s) with the run at {p.RunSum / p.MoveTime:P0}{(glides ? " GLIDES" : "")}";
            if (p.Barrel > 60f) p.Note += $"{(p.Note.Length > 0 ? ", " : "")}barrels to {p.Barrel:0} deg/s";
            if (p.Clear.Count > 0) p.Note += $"{(p.Note.Length > 0 ? ", " : "")}MESHES: {string.Join(" ", p.Clear)}";
            if (!syncOk) { var blow = hits.LastOrDefault(h => h.attacker == p.B); Line(p.Name + " bone speed (ms from its last blow: m/s): " + string.Join(" ", p.Speed.Where(s => Mathf.Abs(s.t - blow.t) < 0.7f).Select(s => $"{(s.t - blow.t) * 1000f:0}:{s.s:0}")) + $"; blows at {string.Join(" ", hits.Where(h => h.attacker == p.B).Select(h => h.t.ToString("0.00")))}"); }
            if (p.Pops.Count > 0) Line($"{p.Name} pops ({p.Pops.Count}): {string.Join(" | ", p.Pops.Take(8))}");
            if (!feet) Line(p.Name + " feet: " + string.Join(" | ", p.FootLog));
            // whose effects and sounds went with it: the game's own around a 40K fighter are listed by name
            string Tally(IEnumerable<string> l) => string.Join(", ", l.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key + " x" + g.Count()));
            string ours = string.Join(", ", WarFx.Shown.Where(k => !p.Fx0.TryGetValue(k.Key, out int n) || n < k.Value).Select(k => k.Key));
            Line($"{p.Name} effects: ours [{ours}], the game's [{Tally(Spy.Seen.Skip(p.SpyAt))}]; {(p.Worn.Count > 0 ? "the game's particles on it [" + string.Join(", ", p.Worn) + "]; " : "")}{EnemyVoice.Heard.Values.Sum() - p.HeardAt} enemy sounds; played [{Tally(Spy.Played.Skip(p.PlayedAt))}]");
            bool ok = drawn && p.Clear.Count == 0 && animates && p.Nan == 0 && feet && (syncOk || melee == 0) && !glides;
            Check(p.Name, ok, $"drawn {p.Visible / Mathf.Max(1f, p.Frames):P0} ({p.Renderers} renderers), animates {motionPerSec:0} deg/s{(animates ? "" : " (FROZEN?)")}, NaN bones {p.Nan}, " +
                $"feet {(p.MinFoot > 50f ? "not grounded" : $"{p.MinFoot:0.00}..{p.MaxFoot:0.00} m off the ground (lowest: {p.LowBone})")}, states [{string.Join(",", p.States)}], {sync}{(expectHits && melee == 0 && !sync.Contains("range") ? " (no hits)" : "")}{(p.Note.Length > 0 ? ", " + p.Note : "")}");
        }

        // ------------------------------------------------------------------------------------------------ sections
        static readonly Dictionary<string, string> LobbyPicks = new Dictionary<string, string> { { "helmet", "D2_SGT_HELMET" }, { "pauldronL", "SOLDIER_PADL2" }, { "pauldronR", "D2_COMMANDER_PADR" }, { "backpack", "ASSAULT_JUMPPACK" }, { "torso", "TAC_TORSO" } };
        static IEnumerator Lobby()
        {
            Line("--- lobby");
            var disp = UnityEngine.Object.FindObjectsOfType<TitusVisual>().FirstOrDefault(v => v.IsDisplay && v.isActiveAndEnabled);
            Check("lobby display", disp, disp ? "Titus stands in the lobby" : "no Titus display");
            Shot("lobby");
            if (!disp || TitusArmour.Slots.Count == 0) yield break;
            var picks = LobbyPicks;
            foreach (var kv in picks)
            {
                var s = TitusArmour.Slots.FirstOrDefault(x => x.Id == kv.Key); if (s == null) continue;
                int i = s.Options.FindIndex(o => o.Id == kv.Value); if (i > 0) TitusArmour.Set(s, i);
            }
            yield return new WaitForSecondsRealtime(1.5f);
            var wear = disp.GetComponent<TitusArmourWear>();
            yield return null;
            int on = wear ? wear.GetComponentsInChildren<TitusPart>(false).Count(t => t.GetComponent<Renderer>() && t.GetComponent<Renderer>().enabled && t.GetComponent<Renderer>().sharedMaterial) : 0;
            Check("lobby armour pieces", wear && picks.All(kv => wear.Worn.TryGetValue(kv.Key, out var w) && (w == kv.Value || !TitusArmour.Slots.First(x => x.Id == kv.Key).Options.Any(o => o.Id == kv.Value) || (kv.Value.StartsWith("D2_") && Dow2Files.Root == null))) && on > 0,
                wear ? $"worn {string.Join(", ", wear.Worn.Select(k => k.Key + "=" + k.Value))}; {on} piece meshes drawn" : "no TitusArmourWear on the display");
            Shot("lobby-armour");
            // the window itself: opened, drawn, and catching the clicks on it
            var menu = Plugin.Instance.GetComponent<TitusArmourMenu>();
            var win = menu ? menu.Window : null;
            if (win) win.Show(true);
            yield return new WaitForSecondsRealtime(1f);
            string top = win ? win.TopAtWindow() : "no window";
            Check("Customize Titus menu", win && win.enabled && top == "blocked", $"window {(win ? win.enabled ? "up" : "off" : "missing")}, a click on it lands on: {top}");
            Shot("lobby-menu");
            yield return new WaitForSecondsRealtime(0.3f);
            if (win) win.Show(false);
        }

        static IEnumerator TitusSkills()
        {
            var dir = OpenDir();
            var at = Ground(titus.footPosition + dir * 5f);
            var target = Tyranids.All.FirstOrDefault(x => x.Row.Id == "WARRIOR" || x.Row.Id == "TYRANID_WARRIOR") ?? Tyranids.All.FirstOrDefault();
            var dummy = target != null ? Spawn(target.Master, at, Quaternion.LookRotation(-dir), TeamIndex.Monster, false) : null;
            if (dummy) { dummy.baseMaxHealth = 1e6f; dummy.RecalculateStats(); dummy.healthComponent.HealFraction(1f, default); }
            camTarget = titus; camDist = 6f;
            var loc = titus.skillLocator;
            // (the special three times: one blow a use, and one sample says little about its timing)
            foreach (var (gs, slot, secs) in new[] { (loc.primary, "primary", 2.5f), (loc.secondary, "secondary", 3f), (loc.utility, "utility", 2.5f), (loc.special, "special", 3.5f), (loc.special, "special", 3.5f), (loc.special, "special", 3.5f) })
            {
                if (!gs) continue;
                if (gs.stock < 1) gs.stock = 1;
                if (dummy) dummy.transform.position = at;
                var p = new Probe { B = titus, Name = "Titus " + slot + " (" + (gs.skillDef ? gs.skillDef.skillName : "-") + ")" };
                int h0 = hits.Count;
                Plugin.Instance.StartCoroutine(Press(gs, secs, dummy));
                camFrom = Vector3.Cross(Vector3.up, Flat(titus.characterDirection.forward));
                yield return Measure(p, secs + 1f, new[] { secs * 0.4f });
                bool landed = hits.Skip(h0).Any(h => h.attacker == titus);
                p.Note = landed ? "it hit the target" : "nothing hit the target";
                Report(p, true, secs + 1f);
                if (slot == "special")
                {
                    var blow = hits.Skip(h0).FirstOrDefault(h => h.attacker == titus);
                    Line($"{p.Name}: {States.Execution.LastClip}, {States.Execution.Last}" + (landed ? "; bone speed (ms from the blow: m/s) " + string.Join(" ", p.Speed.Where(s => Mathf.Abs(s.t - blow.t) < 0.6f).Select(s => $"{(s.t - blow.t) * 1000f:0}:{s.s:0}")) : ""));
                }
                yield return new WaitForSeconds(0.5f);
            }
            Kill(dummy);
        }

        static IEnumerator Press(GenericSkill gs, float secs, CharacterBody aimAt)
        {
            for (float t = 0f; t < secs && gs && titus; t += Time.deltaTime)
            {
                if (aimAt && titus.inputBank)
                {
                    var d = (aimAt.corePosition - titus.inputBank.aimOrigin).normalized;
                    titus.inputBank.aimDirection = d;
                    if (titus.characterDirection) titus.characterDirection.forward = Flat(d);
                }
                gs.ExecuteIfReady();
                yield return null;
            }
        }

        /// <summary>No drawn part of a man far from him (a piece hung wrong, a stretched spike): everything within 2.4 m of his middle.</summary>
        static bool Together(Transform look, out string stray)
        {
            stray = "";
            var hips = look.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "HEAD");
            Vector3 mid = hips ? hips.position - Vector3.up * 0.8f : look.position + Vector3.up;
            float far = 0f; string what = "";
            foreach (var (p, bone) in TyranidFit.Skinned(look, 11, null, true)) { float d = (look.TransformPoint(p) - mid).magnitude; if (d > far) { far = d; what = bone ? bone.name : "?"; } }
            if (far <= 2.4f) return true;
            stray = $", A PART {far:0.0} m OFF ({what})";
            return false;
        }

        /// <summary>Everyone but the one filmed leaves the picture (their fights go on).</summary>
        static void Alone(CharacterBody who, bool on)
        {
            foreach (var b in CharacterBody.readOnlyInstancesList)
            {
                if (!b || b == who || b.teamComponent.teamIndex != TeamIndex.Player || !b.modelLocator || !b.modelLocator.modelTransform) continue;
                var mt = b.modelLocator.modelTransform;
                if (on) { if (!unseen.Any(u => u.t == mt)) { unseen.Add((mt, mt.localScale)); mt.localScale = Vector3.one * 0.001f; } }
            }
            if (!on) { foreach (var (t, s) in unseen) if (t) t.localScale = s; unseen.Clear(); }
        }
        static readonly List<(Transform t, Vector3 s)> unseen = new List<(Transform, Vector3)>();

        /// <summary>Titus beside the game's own Commando and one of the swarm, in this stage's light, with different strengths of edge light.</summary>
        static IEnumerator Light()
        {
            Vector3 at = Flattest(out _);
            TeleportHelper.TeleportBody(titus, at + Vector3.up * 0.2f);
            yield return new WaitForSeconds(1f);
            Vector3 f = Flat(titus.characterDirection.forward), side = Vector3.Cross(Vector3.up, f);
            var commando = Spawn(UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Commando/CommandoMonsterMaster.prefab").WaitForCompletion(), Ground(at + side * 2.6f - f * 0.5f), Quaternion.LookRotation(f), TeamIndex.Player, false);
            var foe = Spawn(Tyranids.All.First(x => x.Row.Id.Contains("HORMAGAUNT")).Master, Ground(at - side * 2.8f - f * 0.5f), Quaternion.LookRotation(f), TeamIndex.Player, false);
            camTarget = titus; camDist = 5f; camFrom = f;
            yield return new WaitForSeconds(2f);
            Line($"light here: ambient {RenderSettings.ambientMode} sky {RenderSettings.ambientSkyColor} equator {RenderSettings.ambientEquatorColor} ground {RenderSettings.ambientGroundColor} x{RenderSettings.ambientIntensity}; sun {(RenderSettings.sun ? RenderSettings.sun.color + " x" + RenderSettings.sun.intensity : "none")}");
            Line($"light {EdgeLight.Light():0.00}, edge light {EdgeLight.Boost:0.00}");
            if (commando) { commando.baseMoveSpeed = 0f; commando.RecalculateStats(); }
            Shot("light-" + SceneCatalog.mostRecentSceneDef.cachedName); yield return new WaitForSecondsRealtime(0.6f);
            var mats = Resources.FindObjectsOfTypeAll<Material>().Where(m => m && m.IsKeywordEnabled("FRESNEL_EMISSION") && (m.name.StartsWith("SM2_") || m.name.StartsWith("DOW2_"))).ToList();
            foreach (var m in mats) m.SetFloat("_FresnelBoost", 0f);
            yield return new WaitForSecondsRealtime(0.4f);
            Shot("light-" + SceneCatalog.mostRecentSceneDef.cachedName + "-without"); yield return new WaitForSecondsRealtime(0.6f);
            foreach (var m in mats) m.SetFloat("_FresnelBoost", EdgeLight.Boost * EdgeLight.ShareOf(m));
            Kill(commando); Kill(foe);
            camTarget = null;
        }

        static IEnumerator SkinsAndArmour()
        {
            var mt = titus.modelLocator.modelTransform;
            var msc = mt ? mt.GetComponent<ModelSkinController>() : null;
            // in the open, in the stage's own light
            TeleportHelper.TeleportBody(titus, Flattest(out _) + Vector3.up * 0.2f);
            yield return new WaitForSeconds(1.5f);
            camTarget = titus; camDist = 5f; camFrom = Flat(titus.characterDirection.forward);
            if (!msc) { Check("skins", false, "no skin controller"); yield break; }
            foreach (var s in TitusArmour.Slots) TitusArmour.Set(s, 0);   // each skin as it comes, not under the player's own picks
            yield return new WaitForSeconds(0.5f);
            for (int i = 0; i < msc.skins.Length; i++)
            {
                msc.ApplySkin(i);
                yield return new WaitForSeconds(1.2f);
                var look = mt.GetComponentsInChildren<TitusVisual>(false).FirstOrDefault(v => v.isActiveAndEnabled);
                int drawn = look ? look.GetComponentsInChildren<SkinnedMeshRenderer>(false).Count(r => r.enabled && r.sharedMaterial && r.isVisible) : 0;
                var leg = Legion.Of(titus);
                string gun = "no look", stray = "";
                bool armed = look && look.ArmedNow(out gun), whole = look && Together(look.transform, out stray);
                Check("skin " + i + " " + (look ? look.name : "?"), look && drawn > 3 && armed && whole, $"{drawn} meshes drawn, legion {(leg != null ? leg.Name : "none")}; {gun}{stray}");
                Shot("skin-" + i);
                yield return null; yield return null;   // (the picture is taken at the end of the frame: not of the next skin)
            }
            msc.ApplySkin(0);
            yield return new WaitForSeconds(1f);
            // Customize Titus in the run: his body reads the player's Loadout
            var wear = mt.GetComponentsInChildren<TitusArmourWear>(false).FirstOrDefault(w => w.isActiveAndEnabled);
            foreach (var s in TitusArmour.Slots)
            {
                int idx = s.Options.FindLastIndex(o => o.Available);
                if (idx < 1) continue;
                TitusArmour.Set(s, idx);
                yield return new WaitForSeconds(0.8f);
                camFrom = s.Id == "backpack" ? -Flat(titus.characterDirection.forward) : Flat(titus.characterDirection.forward);
                yield return new WaitForSeconds(0.2f);
                int on = wear ? wear.GetComponentsInChildren<TitusPart>(false).Count(t => t.Option == s.Options[idx].Id && t.GetComponent<Renderer>().enabled && t.GetComponent<Renderer>().sharedMaterial) : 0;
                bool wantMeshes = s.Options[idx].Template;
                bool ok = wear && wear.Worn.TryGetValue(s.Id, out var w) && w == s.Options[idx].Id && (!wantMeshes || on > 0);
                string gun = "no look", stray = "";
                var look = wear ? wear.GetComponent<TitusVisual>() : null;
                ok &= look && look.ArmedNow(out gun) & Together(look.transform, out stray);
                Check("armour " + s.Id + " = " + s.Options[idx].Id, ok, $"{gun}{stray}; worn {(wear && wear.Worn.TryGetValue(s.Id, out var w2) ? w2 : "-")}, {on} meshes drawn");
                Shot("armour-" + s.Id);
                yield return null; yield return null;
            }
            // the jump pack puts bones of its own on him: put on mid-run, its thrusters must sit on his back
            int jp = -1; var bp = TitusArmour.Slots.FirstOrDefault(s => s.Id == "backpack");
            if (bp != null) jp = bp.Options.FindIndex(o => o.Id == "ASSAULT_JUMPPACK" && o.Available);
            if (jp > 0 && wear)
            {
                TitusArmour.Set(bp, jp);
                camFrom = -Flat(titus.characterDirection.forward);
                yield return new WaitForSeconds(1f);
                bool whole = Together(wear.transform, out string stray);
                Check("jump pack on his back", whole, "worn mid-run" + stray);
                Shot("armour-jump-pack");
                yield return null; yield return null;
            }
        }

        static IEnumerator ShopAndAllies()
        {
            var relay = UnityEngine.Object.FindObjectOfType<VoxRelay>();
            Check("vox relay placed", relay, relay ? $"at {relay.transform.position} ({Shop.LastPlacement})" : "no relay on the stage (placed " + Shop.Placed + ")");
            if (!relay) yield break;
            var dir = OpenDir();
            relay.transform.position = Ground(titus.footPosition + dir * 3f);
            camTarget = titus; camFrom = Vector3.Cross(Vector3.up, dir); camDist = 8f;
            yield return new WaitForSeconds(1f);
            Shot("relay");
            yield return null; yield return null;
            var inter = titus.GetComponent<Interactor>();
            var picker = relay.GetComponent<PickupPickerController>();
            titus.master.GiveMoney(200000);
            // the menu as a player sees it, with everyone affordable
            inter.AttemptInteraction(relay.gameObject);
            yield return new WaitForSeconds(0.7f);
            Shot("relay-menu");
            yield return new WaitForSeconds(0.2f);
            {
                var panel = UnityEngine.Object.FindObjectOfType<RoR2.UI.PickupPickerPanel>();
                Check("vox relay panel", panel, panel ? $"open, {(picker.options ?? new PickupPickerController.Option[0]).Count(o => o.available)}/{(picker.options ?? new PickupPickerController.Option[0]).Length} available" : "no panel came up");
                if (panel) UnityEngine.Object.Destroy(panel.gameObject);
            }
            relay.GetComponent<NetworkUIPromptController>().ClearParticipant();
            yield return new WaitForSeconds(0.2f);
            var bought = new List<string>(); var refused = new List<string>();
            foreach (var c in AllyRegistry.Characters.Where(c => c.InShop && c.MenuItem).OrderBy(c => c.Order))
            {
                // arriving allies shove him about; past the menu's own reach it closes, as it should: he steps back up to it
                float off = (titus.footPosition - relay.transform.position).magnitude;
                if (off > 8f) { Line($"Titus was {off:0.0} m from the relay before {c.Id}: back to it"); TeleportHelper.TeleportBody(titus, Ground(relay.transform.position - dir * 3f)); yield return new WaitForSeconds(0.3f); }
                int b0 = Shop.Bought; uint m0 = titus.master.money;
                inter.AttemptInteraction(relay.gameObject);
                yield return new WaitForSeconds(0.3f);
                var opts = picker.options ?? new PickupPickerController.Option[0];
                var want = PickupCatalog.FindPickupIndex(c.MenuItem.itemIndex);
                int i = Array.FindIndex(opts, o => o.pickupIndex == want);
                if (i < 0) { refused.Add(c.Id + " (not in the menu)"); continue; }
                if (!opts[i].available) { refused.Add(c.Id + " (greyed)"); continue; }
                picker.SubmitChoice(i);
                yield return new WaitForSeconds(0.4f);
                if (Shop.Bought > b0 && titus.master.money < m0) bought.Add(c.Id);
                else refused.Add($"{c.Id} (not bought; Titus {(titus.inputBank.aimOrigin - relay.transform.position).magnitude:0.0} m from it, reach {picker.cutoffDistance:0} m)");
            }
            foreach (var panel in UnityEngine.Object.FindObjectsOfType<RoR2.UI.PickupPickerPanel>()) UnityEngine.Object.Destroy(panel.gameObject);
            Check("vox relay menu", refused.Count == 0, $"bought {bought.Count}: {string.Join(", ", bought)}" + (refused.Count > 0 ? $"; refused {string.Join(", ", refused)}" : ""));
            // a second purchase over the cap is refused
            {
                var c = AllyRegistry.Characters.FirstOrDefault(x => bought.Contains(x.Id));
                if (c != null)
                {
                    int b0 = Shop.Bought;
                    inter.AttemptInteraction(relay.gameObject);
                    yield return new WaitForSeconds(0.3f);
                    var opts = picker.options ?? new PickupPickerController.Option[0];
                    int i = Array.FindIndex(opts, o => o.pickupIndex == PickupCatalog.FindPickupIndex(c.MenuItem.itemIndex));
                    if (i >= 0) picker.SubmitChoice(i);
                    yield return new WaitForSeconds(0.4f);
                    foreach (var panel in UnityEngine.Object.FindObjectsOfType<RoR2.UI.PickupPickerPanel>()) UnityEngine.Object.Destroy(panel.gameObject);
                    Check("vox relay cap", Shop.Bought == b0 && (i < 0 || !opts[i].available), $"{c.Id} again: {(i >= 0 ? (opts[i].available ? "offered" : "greyed") : "not listed")}, bought {Shop.Bought - b0}");
                }
            }
            // they arrive (pods, teleports, the Thunderhawk)
            yield return new WaitForSeconds(16f);
            Shot("allies-arrived");
            var allies = CharacterBody.readOnlyInstancesList.Where(b => b && b != titus && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Player && b.master && b.master.minionOwnership && b.master.minionOwnership.ownerMaster == titus.master && b.healthComponent && b.healthComponent.alive).ToList();
            Line($"allies on the field: {allies.Count} ({string.Join(", ", allies.Select(a => a.GetDisplayName()))})");
            Check("allies arrived", allies.Count >= bought.Count, $"{allies.Count} bodies for {bought.Count} bought (Calgar brings his guard, Martellus his turret)");
            // each one fights a target in front of it
            var target = Tyranids.All.FirstOrDefault(x => x.Row.Id == "WARRIOR" || x.Row.Id == "TYRANID_WARRIOR") ?? Tyranids.All.FirstOrDefault();
            var field = Flattest(out _);
            foreach (var a in allies.ToList())
            {
                if (!a || !a.healthComponent.alive) continue;
                // "allies=Dreadnought,Gadriel" in the flag: only those whose name has one of these
                if (only.Contains("allies=") && !only.Substring(only.IndexOf("allies=") + 7).Split(' ')[0].Split(',').Any(x => a.GetDisplayName().IndexOf(x.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                foreach (var o in allies) if (o && o != a) o.gameObject.SetActive(true);
                TeleportHelper.TeleportBody(a, field + Vector3.up * 0.2f);
                yield return new WaitForSeconds(0.8f);
                if (!a || !a.healthComponent.alive) continue;
                var d = Flat(a.characterDirection ? a.characterDirection.forward : a.transform.forward);
                var dummy = target != null ? Spawn(target.Master, Ground(a.footPosition + d * 4f), Quaternion.LookRotation(-d), TeamIndex.Monster, false) : null;
                if (dummy) { dummy.baseMaxHealth = 1e6f; dummy.RecalculateStats(); dummy.healthComponent.HealFraction(1f, default); }
                camTarget = a; camDist = Mathf.Clamp(a.radius * 6f, 5f, 16f); camFrom = Vector3.Cross(Vector3.up, d);
                var p = new Probe { B = a, Name = "ally " + a.GetDisplayName() };
                Alone(a, true);
                yield return Measure(p, 7f, new[] { 1.5f, 4.5f });
                Alone(a, false);
                Report(p, true, 7f);
                Kill(dummy);
                yield return new WaitForSeconds(0.3f);
            }
            foreach (var a in allies) Kill(a);
            yield return new WaitForSeconds(1f);
            // the Tarantulas: turret to the target, shots from its barrels (on flat ground: one set over an edge fell out of the test)
            TeleportHelper.TeleportBody(titus, Flattest(out _) + Vector3.up * 0.2f);
            yield return new WaitForSeconds(1.5f);
            dir = OpenDir();
            foreach (var t in new[] { Dow2Heroes.TurretBolterMaster, Dow2Heroes.TurretLasMaster })
            {
                if (!t) continue;
                // the target where the turret can see it: level ground and nothing between, as far to the side as there is room
                var stand = Ground(titus.footPosition + dir * 5f);
                var side = Vector3.Cross(Vector3.up, dir); float room = -1f; var post = stand + side * 9f;
                foreach (var turn in new[] { 90f, -90f, 60f, -60f, 120f, -120f, 30f, -30f, 0f })
                    foreach (var far in new[] { 9f, 7f })
                    {
                        var way = Quaternion.AngleAxis(turn, Vector3.up) * Flat(dir); var spot = Ground(stand + way * far);
                        if (room > 0f || Mathf.Abs(spot.y - stand.y) > 2.5f || Physics.Linecast(stand + Vector3.up * 1.5f, spot + Vector3.up * 1.5f, LayerIndex.world.mask)) continue;
                        room = far; side = way; post = spot;
                    }
                if (room < 0f) Line("(no open spot for the turret's target here)");
                var tb = Spawn(t, stand, Quaternion.LookRotation(dir), TeamIndex.Player);
                var dummy = target != null ? Spawn(target.Master, post, Quaternion.LookRotation(-side), TeamIndex.Monster, false) : null;
                if (!tb || !dummy) continue;
                dummy.baseMaxHealth = 1e6f; dummy.RecalculateStats(); dummy.healthComponent.HealFraction(1f, default);
                camTarget = tb; camDist = 5f; camFrom = -dir;
                tb.baseMaxHealth = 1e6f; tb.RecalculateStats(); tb.healthComponent.HealFraction(1f, default);   // (the stage's own monsters shot it down)
                int h0 = hits.Count;
                Alone(tb, true);
                yield return new WaitForSeconds(3f);
                Shot("turret-" + tb.name);
                yield return new WaitForSeconds(2f);
                if (!tb || !tb.modelLocator || !tb.modelLocator.modelTransform) { Check("turret " + t.name, false, "gone before it could be judged"); Kill(dummy); continue; }
                Alone(tb, false);
                int n = hits.Skip(h0).Count(h => h.attacker == tb);
                var ta = tb.modelLocator.modelTransform.GetComponentInChildren<TarantulaAim>();
                // where the barrels really point (from the turret's middle out through its muzzles) against where it aims
                float off = 180f;
                if (ta && ta.Turret)
                {
                    var mz = ta.GetComponentsInChildren<Transform>(true).Where(x => x.name == "L_muzzle" || x.name == "R_muzzle").ToArray();
                    if (mz.Length > 0)
                    {
                        var at = Vector3.zero; foreach (var m in mz) at += m.position / mz.Length;
                        off = Vector3.Angle(Flat(at - ta.Turret.position), Flat(tb.inputBank.aimDirection));
                    }
                }
                var foe = dummy ? Vector3.Angle(Flat(tb.inputBank.aimDirection), Flat(dummy.corePosition - tb.corePosition)) : -1f;
                string own = Foreign(tb.modelLocator.modelTransform);
                Check("turret " + tb.GetDisplayName(), n > 0 && off < 20f && own == "", $"{(own != "" ? "the Engineer's turret shows (" + own + "), " : "")}{n} hits, barrels {off:0} degrees off its aim; its aim {foe:0} degrees off the target set up");
                Kill(tb); Kill(dummy);
                yield return new WaitForSeconds(0.5f);
            }
        }

        /// <summary>Box colliders under a negative scale (the engine warns of each): whose they are.</summary>
        static void Colliders(string when)
        {
            var bad = UnityEngine.Object.FindObjectsOfType<BoxCollider>().Where(c => { var s = c.transform.lossyScale; var z = c.size; return s.x * z.x < 0f || s.y * z.y < 0f || s.z * z.z < 0f; }).ToList();
            var mine = bad.Where(c => c.GetComponentInParent<Dow2Rig>() || c.GetComponentInParent<TitusVisual>() || c.GetComponentInParent<TyranidVisual>() || c.GetComponentInParent<VoxRelay>() || c.GetComponentInParent<AllyPod>()).ToList();
            Check("colliders " + when, mine.Count == 0, $"{bad.Count} box colliders with a negative size or scale, {mine.Count} of them the mod's; roots: {string.Join(", ", bad.GroupBy(c => c.transform.root.name).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key + " " + g.Count()))}");
        }

        static IEnumerator Enemies()
        {
            ClearMonsters();
            // on the flattest open ground there is: bodies never tilt, so on a slope one foot always reads as sunk
            Vector3 flat = Flattest(out float off);
            TeleportHelper.TeleportBody(titus, flat + Vector3.up * 0.2f);
            yield return new WaitForSeconds(1.5f);
            Line($"filmed on ground level within {off:0.00} m over 14 m around; standing near: {string.Join(", ", UnityEngine.Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && (r.bounds.center - flat).magnitude < 14f && r.bounds.size.magnitude < 5f && !(r is ParticleSystemRenderer) && !r.GetComponentInParent<CharacterModel>()).Select(r => r.transform.root.name + "/" + r.name).Distinct().Take(20))}");
            var dir = OpenDir();
            Vector3 home = titus.footPosition;
            int nth = 0;
            // "rows=A,B" in the flag: only those enemy rows
            var rows = only.Contains("rows=") ? new HashSet<string>(only.Substring(only.IndexOf("rows=") + 5).Split(' ')[0].Split(',').Select(x => x.Trim().ToUpperInvariant())) : null;
            foreach (var e in Tyranids.All)
            {
                if (rows != null && !rows.Contains(e.Row.Id)) continue;
                if (!titus || !titus.healthComponent.alive) break;
                // back to where he stood: big ones push him along, in the end over an edge (what spawned there fell to its death)
                TeleportHelper.TeleportBody(titus, home + Vector3.up * 0.2f);
                // (the Dawn of War II ones start well off: their walk is measured on the way in)
                var at = Ground(home + dir * (e.Row.Source == "dow2" ? 15f : Mathf.Clamp(3f + e.Row.Scale, 5f, 12f)));
                var b = Spawn(e.Master, at, Quaternion.LookRotation(-dir), TeamIndex.Monster);
                if (!b) { Check("enemy " + e.Row.Id, false, "did not spawn"); continue; }
                b.baseMaxHealth = Mathf.Max(b.baseMaxHealth, 5000f); b.RecalculateStats(); b.healthComponent.HealFraction(1f, default);
                camTarget = b; camDist = Mathf.Clamp(b.radius * 7f, 5f, 24f); camFrom = Vector3.Cross(Vector3.up, dir);
                var p = new Probe { B = b, Name = $"enemy {e.Row.Id} ({e.Row.Source})" };
                yield return Measure(p, 8f, new[] { 3.0f, 6.0f });
                Report(p, true, 8f);
                // stunned: our own discharge over it, not the game's yellow stars
                var hurt = b ? b.GetComponent<SetStateOnHurt>() : null;
                if (hurt && hurt.canBeStunned && nth++ % 10 == 0)
                {
                    WarFx.Shown.TryGetValue("STUNNED", out int before);
                    hurt.SetStun(1.5f);
                    yield return new WaitForSeconds(0.7f);
                    WarFx.Shown.TryGetValue("STUNNED", out int after);
                    var stars = b ? b.GetComponentsInChildren<ScaleParticleSystemDuration>().Where(x => x.particleSystems.Length > 0).Select(x => x.name).ToList() : new List<string>();
                    Check("stunned " + e.Row.Id, after > before && stars.Count == 0, $"{after - before} discharges, the game's own: {(stars.Count == 0 ? "none" : string.Join(", ", stars))}");
                    Shot("stunned " + e.Row.Id);
                    yield return new WaitForSeconds(0.2f);
                }
                Kill(b);
                yield return new WaitForSeconds(1.2f);
                ClearMonsters();
                // (rows that keep the base attack's ray or burst launch nothing: only what is seen and heard of them is the row's)
                foreach (var l in Projectiles.All.Where(l => l.Row.Enemy == e.Row.Id))
                {
                    string said = $"{l.Row.Weapon} ({l.Row.Attack}, {l.Row.Kind}): fired {l.Fired}, seen {l.Seen}, hits {l.Hits}";
                    if (l.Shot && l.Fired > 0) Check("shot " + l.Row.Id, l.Seen >= l.Fired, said);
                    else Line($"shot {l.Row.Id}: {said}" + (l.Shot ? ", not used in this time" : ""));
                }
            }
            // nothing of a shot may outlive it
            yield return new WaitForSeconds(9f);
            int left = UnityEngine.Object.FindObjectsOfType<ShotGhost>().Length, fx = Puffs.Live + UnityEngine.Object.FindObjectsOfType<ShotTrail>().Length;
            Check("shots all gone", left == 0 && fx == 0, $"{left} rounds and {fx} effects still there 9 s after the last enemy" + (Projectiles.Missing.Count > 0 ? "; missing art: " + string.Join(", ", Projectiles.Missing) : ""));
        }

        static IEnumerator Factions()
        {
            var on = new List<string>();
            foreach (var kv in Content.FactionArtifacts)
                if (kv.Value) { RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, true); on.Add(kv.Key); }
            Line("artifacts on: " + string.Join(", ", on));
            int others0 = Tyranids.OthersSpawned, spawns0 = Swarm.Spawns;
            // everyone bought again, to see them follow to the next stage
            var sent = new List<AllyRegistry.Character>();
            if (Want("shop"))
            {
                titus.master.GiveMoney(200000);
                foreach (var c in AllyRegistry.Characters.Where(c => c.InShop)) if (Shop.Buy(titus.master, c, titus.footPosition + OpenDir() * 4f)) sent.Add(c);
                yield return new WaitForSeconds(12f);
            }
            var leader = titus.master; int recalled0 = Shop.Recalled, alive0 = sent.Count(c => Shop.Alive(leader, c).Any());
            var next = RoR2.Run.instance.nextStageScene;
            RoR2.Run.instance.AdvanceStage(next);
            float t0 = Time.realtimeSinceStartup;
            var user = LocalUserManager.GetFirstLocalUser();
            titus = null;
            while (Time.realtimeSinceStartup - t0 < 90f)
            {
                var b = user.cachedBody;
                if (b && b.characterMotor && b.characterMotor.isGrounded && Stage.instance && Stage.instance.sceneDef == next) { titus = b; break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            if (!titus) { Check("stage 2", false, "Titus never stood on the next stage"); yield break; }
            Tough(titus);
            camTarget = titus; camDist = 12f; camFrom = Vector3.Cross(Vector3.up, Flat(titus.characterDirection.forward));
            Colliders("stage 2");
            if (sent.Count > 0)
            {
                yield return new WaitForSeconds(20f);
                Volumes("followers"); Shot("followers");
                var gone = sent.Where(c => !Shop.Alive(leader, c).Any()).Select(c => c.Id).ToList();
                Check("allies follow", Shop.Recalled - recalled0 == sent.Count, $"{alive0}/{sent.Count} stood on stage 1; {Shop.Recalled - recalled0} called to stage 2, {sent.Count - gone.Count} standing 20 s in{(gone.Count > 0 ? " (not: " + string.Join(", ", gone) + ")" : "")}");
                yield return new WaitForSeconds(20f);
            }
            else yield return new WaitForSeconds(40f);
            Shot("factions-swarm");
            var r = Swarm.Row;
            var dirs = Swarm.Directors.Where(kv => kv.Key).ToList();
            bool rates = r != null && dirs.Count > 0 && dirs.All(kv => Mathf.Abs(kv.Key.creditMultiplier - kv.Value * r.CreditMultiplier) < 0.01f);
            Check("swarm rates", rates, r == null ? "no HIVE_FLEET row" : $"{dirs.Count} directors, credit multipliers {string.Join("/", dirs.Select(kv => kv.Key.creditMultiplier.ToString("0.0")))} (base x{r.CreditMultiplier})");
            Check("monster cap", r != null && Swarm.Cap == Mathf.Max(Swarm.DefaultCap, (int)r.MonsterCap), $"cap {Swarm.Cap} (default {Swarm.DefaultCap}, sheet {r?.MonsterCap})");
            var live = CharacterBody.readOnlyInstancesList.Where(b => b && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Monster).ToList();
            var by = live.GroupBy(b => Tyranids.Of(b.bodyIndex) is Tyranids.Built er ? string.Join("+", Tyranids.FactionsOf(er.Row)) : "other: " + b.name.Replace("(Clone)", "")).ToDictionary(g => g.Key, g => g.Count());
            int others = Tyranids.OthersSpawned - others0;
            Check("faction pool", others == 0 && live.Count > 0, $"{Swarm.Spawns - spawns0} spawned, {live.Count} alive: {string.Join(", ", by.Select(kv => kv.Key + " " + kv.Value))}; non-faction monsters {others} {string.Join(",", Tyranids.OtherNames.Skip(Math.Max(0, Tyranids.OtherNames.Count - others)))}");
            var relay = UnityEngine.Object.FindObjectOfType<VoxRelay>();
            Check("vox relay on stage 2", relay, relay ? "placed" : "missing");
        }

        // ------------------------------------------------------------------------------------------------ camera
        static Vector3 camPos0; static Quaternion camRot0; static Camera camMoved;
        static void CamRestore(Camera c) { if (camMoved && c == camMoved) { c.transform.SetPositionAndRotation(camPos0, camRot0); camMoved = null; } }
        static Vector3 CamSpot(out Vector3 subj)
        {
            float h = Mathf.Clamp(camTarget.radius * 1.6f, 1f, 6f);
            subj = camTarget.footPosition + Vector3.up * h;
            Vector3 side = camFrom.sqrMagnitude > 0.01f ? camFrom.normalized : Vector3.right;
            Vector3 pos = subj + side * camDist + Vector3.up * (camDist * 0.15f);
            if (Physics.Linecast(subj, pos, out var hit, LayerIndex.world.mask)) pos = subj + (pos - subj).normalized * Mathf.Max(2f, hit.distance - 0.3f);
            return pos;
        }
        static Vector3? CamEye() => camTarget ? CamSpot(out _) : (Vector3?)null;
        static void Cam(Camera c)
        {
            try
            {
                if (!camTarget || !c) return;
                Camera scene = null;
                foreach (var r in CameraRigController.readOnlyInstancesList) if (r && r.sceneCam) { scene = r.sceneCam; break; }
                if (c != scene) return;
                Vector3 pos = CamSpot(out var subj);
                camPos0 = c.transform.position; camRot0 = c.transform.rotation; camMoved = c;
                c.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(subj - pos));
            }
            catch { }
        }
    }
}
