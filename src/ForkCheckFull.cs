using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RoR2;
using RoR2.Skills;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The rest of the whole-mod check (flag words in brackets; all run when the flag is empty):
    ///  - [loadouts] every weapon and skill Titus can pick, and each finisher and slam with each melee weapon;
    ///  - [pieces] every single armour piece, worn and pictured;
    ///  - [solo] each faction artifact alone on a stage of its own: who spawns, its boss at the teleporter, frame times and memory;
    ///  - [flow] items on Titus, a revive, dying, the end screen, back to the menu, and a second run in the same game.
    /// </summary>
    public static partial class ForkCheck
    {
        // ------------------------------------------------------------------------------------------------ frame times
        sealed class Frames : MonoBehaviour
        {
            public readonly List<float> Times = new List<float>(20000);
            public float SkipUntil;
            void Update() { if (Time.unscaledTime > SkipUntil) Times.Add(Time.unscaledDeltaTime); }
        }
        static Frames meter;
        static void MeterStart() { if (!meter) meter = Plugin.Instance.gameObject.AddComponent<Frames>(); meter.Times.Clear(); meter.SkipUntil = Time.unscaledTime + 0.5f; }
        static string MeterRead(out float median, out float p99, out int hitches)
        {
            var t = meter ? meter.Times.OrderBy(x => x).ToList() : new List<float>();
            median = p99 = 0f; hitches = 0;
            if (t.Count < 20) return "too few frames";
            median = t[t.Count / 2]; p99 = t[(int)(t.Count * 0.99f)]; hitches = t.Count(x => x > 0.1f);
            return $"{t.Count} frames, median {1f / median:0} fps, slowest 1% {1f / p99:0} fps, worst {t[t.Count - 1] * 1000f:0} ms, {hitches} over 100 ms";
        }
        static string Memory()
        {
            GC.Collect();
            return $"managed {GC.GetTotalMemory(true) / 1048576} MB, graphics {UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() / 1048576} MB, total {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576} MB, " +
                $"materials {Resources.FindObjectsOfTypeAll<Material>().Length}, meshes {Resources.FindObjectsOfTypeAll<Mesh>().Length}, textures {Resources.FindObjectsOfTypeAll<Texture>().Length}, objects {Resources.FindObjectsOfTypeAll<GameObject>().Length}, voices {Mixer.Active}";
        }

        // ------------------------------------------------------------------------------------------------ every weapon and skill
        static CharacterBody Dummy(Vector3 at, Vector3 face)
        {
            var target = Tyranids.Of("WARRIOR") ?? Tyranids.All.FirstOrDefault();
            var d = target != null ? Spawn(target.Master, at, Quaternion.LookRotation(face), TeamIndex.Monster, false) : null;
            if (d) { d.baseMaxHealth = 1e6f; d.RecalculateStats(); d.healthComponent.HealFraction(1f, default); }
            return d;
        }

        static IEnumerator Loadouts()
        {
            ClearMonsters();
            TeleportHelper.TeleportBody(titus, Flattest(out _) + Vector3.up * 0.2f);
            yield return new WaitForSeconds(1.5f);
            var loc = titus.skillLocator; var dir = OpenDir(); Vector3 home = titus.footPosition;
            var was = new[] { loc.primary, loc.secondary, loc.utility, loc.special }.Select(g => (g, def: g ? g.skillDef : null)).ToList();
            SkillDef Def(string id) => Content.SkillDefs.TryGetValue(id, out var d) ? d : null;
            var rows = Sheets.Skills.Where(r => r.Slot != "passive" && Def(r.Id)).ToList();
            var melee = rows.Where(r => r.Slot == "secondary").ToList();
            var tries = new List<(string name, SkillsRow row, SkillsRow with)>();
            foreach (var r in rows)
                if (r.Slot == "special" && r.Id != "STOMP") foreach (var m in melee) tries.Add((r.Id + " with " + m.Id, r, m));
                else tries.Add((r.Id, r, null));
            foreach (var (name, r, with) in tries)
            {
                if (!titus) yield break;
                TeleportHelper.TeleportBody(titus, home + Vector3.up * 0.1f);
                if (with != null) loc.secondary.SetBaseSkill(Def(with.Id));
                var gs = r.Slot == "primary" ? loc.primary : r.Slot == "secondary" ? loc.secondary : r.Slot == "utility" ? loc.utility : loc.special;
                gs.SetBaseSkill(Def(r.Id));
                yield return new WaitForSeconds(0.7f);   // (the stance changes over)
                gs.stock = Mathf.Max(1, gs.maxStock);
                var dummy = Dummy(Ground(home + dir * (r.Slot == "primary" ? 9f : r.Slot == "utility" ? 14f : r.Id == "JUMP_SLAM" ? 8f : 3.2f)), -dir);
                yield return new WaitForSeconds(0.2f);
                camTarget = titus; camDist = 5.5f; camFrom = Vector3.Cross(Vector3.up, dir) + dir * 0.35f;
                var p = new Probe { B = titus, Name = "loadout " + name };
                int h0 = hits.Count; float secs = r.Slot == "primary" ? 2.2f : 2.6f;
                Plugin.Instance.StartCoroutine(Press(gs, r.Slot == "special" ? 0.3f : secs, dummy));
                yield return Measure(p, secs, r.Slot == "special" ? new[] { 0.45f, 1.1f } : new[] { 0.35f, 1.2f });
                bool landed = hits.Skip(h0).Any(h => h.attacker == titus);
                p.Note = landed ? "it hit the target" : "nothing hit the target";
                Report(p, true, secs);
                if (r.Damage > 0f && !landed) Check("loadout " + name + " hits", false, "never hurt the target in front of him");
                Kill(dummy);
                yield return new WaitForSeconds(0.4f);
                ClearMonsters();
            }
            foreach (var (g, def) in was) if (g && def) g.SetBaseSkill(def);
            yield return new WaitForSeconds(0.6f);
        }

        // ------------------------------------------------------------------------------------------------ every armour piece
        static IEnumerator Pieces()
        {
            var mt = titus.modelLocator.modelTransform;
            var wear = mt.GetComponentsInChildren<TitusArmourWear>(false).FirstOrDefault(w => w.isActiveAndEnabled);
            if (!wear) { Check("armour pieces", false, "no TitusArmourWear on him"); yield break; }
            camTarget = titus; camDist = 3.4f;
            foreach (var s in TitusArmour.Slots) TitusArmour.Set(s, 0);
            yield return new WaitForSeconds(0.6f);
            int good = 0, all = 0;
            foreach (var s in TitusArmour.Slots)
            {
                for (int i = 1; i < s.Options.Count; i++)
                {
                    var o = s.Options[i];
                    if (!o.Available) continue;
                    all++;
                    TitusArmour.Set(s, i);
                    var f = Flat(titus.characterDirection.forward);
                    camFrom = s.Id == "backpack" ? -f + Vector3.Cross(Vector3.up, f) * 0.4f : f + Vector3.Cross(Vector3.up, f) * (s.Id == "pauldronL" ? -0.8f : s.Id == "pauldronR" ? 0.8f : 0.25f);
                    yield return new WaitForSeconds(0.35f);
                    int on = wear.GetComponentsInChildren<TitusPart>(false).Count(t => t.Option == o.Id && t.GetComponent<Renderer>() && t.GetComponent<Renderer>().enabled && t.GetComponent<Renderer>().sharedMaterial);
                    bool ok = wear.Worn.TryGetValue(s.Id, out var w) && w == o.Id && (!o.Template || on > 0) && Together(wear.transform, out string stray);
                    if (ok) good++; else Check("piece " + s.Id + " " + o.Id, false, $"worn {(wear.Worn.TryGetValue(s.Id, out var w2) ? w2 : "-")}, {on} meshes drawn");
                    Shot("piece-" + s.Id + "-" + o.Id);
                    yield return null; yield return null;
                }
                TitusArmour.Set(s, 0);
                yield return new WaitForSeconds(0.2f);
            }
            Check("armour pieces", good == all, $"{good}/{all} worn, drawn and in place");
        }

        // ------------------------------------------------------------------------------------------------ each faction alone
        static IEnumerator NextStage(string what)
        {
            var next = RoR2.Run.instance.nextStageScene; var user = LocalUserManager.GetFirstLocalUser();
            RoR2.Run.instance.AdvanceStage(next);
            titus = null; float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 90f)
            {
                var b = user.cachedBody;
                if (b && b.characterMotor && b.characterMotor.isGrounded && Stage.instance && Stage.instance.sceneDef == next) { titus = b; break; }
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (!titus) { Check(what, false, "Titus never stood on the next stage"); yield break; }
            Tough(titus);
            Line($"{what}: {next.cachedName}, there after {Time.realtimeSinceStartup - t0:0.0} s");
        }

        static IEnumerator Solo()
        {
            var all = Content.FactionArtifacts.Where(kv => kv.Value).ToList();
            foreach (var kv in all) RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, false);
            Check("cap back to the game's", Swarm.DefaultCap < 0 || Swarm.Cap == Swarm.DefaultCap, $"cap {Swarm.Cap} with every artifact off (default {Swarm.DefaultCap})");
            foreach (var kv in all)
            {
                RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, true);
                yield return NextStage("solo " + kv.Key);
                if (!titus) yield break;
                camTarget = titus; camDist = 14f; camFrom = Vector3.Cross(Vector3.up, Flat(titus.characterDirection.forward));
                int others0 = Tyranids.OthersSpawned;
                MeterStart(); yield return new WaitForSeconds(2.5f); MeterRead(out float bare, out _, out _);   // (hardly anyone has come yet)
                yield return new WaitForSeconds(9.5f);
                MeterStart();
                yield return new WaitForSeconds(14f);
                string fps = MeterRead(out float med, out float p99, out int hitches);
                var live = CharacterBody.readOnlyInstancesList.Where(b => b && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Monster).ToList();
                var wrong = live.Where(b => { var e = Tyranids.Of(b.bodyIndex); return e != null && !Tyranids.InFaction(e.Row, kv.Key); }).Select(b => b.name).Distinct().ToList();
                Check("solo " + kv.Key + " pool", live.Count > 0 && wrong.Count == 0 && Tyranids.OthersSpawned == others0, $"{live.Count} alive: {string.Join(", ", live.GroupBy(b => b.GetDisplayName()).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()))}" + (wrong.Count > 0 ? "; of another faction: " + string.Join(", ", wrong) : "") + (Tyranids.OthersSpawned != others0 ? "; the game's own: " + string.Join(", ", Tyranids.OtherNames) : ""));
                // (some stages take most of a frame by themselves: the crowd is judged by what it adds)
                Check("solo " + kv.Key + " frames", (med < 1f / 45f || med - bare < 0.012f) && hitches <= 3, $"{fps}; the stage alone {1f / bare:0} fps, the crowd adds {(med - bare) * 1000f:0.0} ms with {CharacterBody.readOnlyInstancesList.Count} units");
                // nobody stands idle: those near enough to fight have moved or attacked
                var at0 = live.Where(b => b).ToDictionary(b => b, b => b.transform.position); int h0 = hits.Count;
                yield return new WaitForSeconds(4f);
                var idle = at0.Where(k => k.Key && k.Key.healthComponent && k.Key.healthComponent.alive && (k.Key.transform.position - k.Value).magnitude < 0.3f && !hits.Skip(h0).Any(h => h.attacker == k.Key)
                    && (k.Key.corePosition - titus.corePosition).magnitude > 8f).Select(k => k.Key).ToList();
                Line($"solo {kv.Key}: {idle.Count} of {at0.Count} neither moved nor hit anything in 4 s: {string.Join(", ", idle.GroupBy(b => b.GetDisplayName()).Select(g => g.Key + " " + g.Count()))}");
                Volumes("solo " + kv.Key); Shot("solo-" + kv.Key);
                yield return new WaitForSeconds(0.3f);
                yield return Boss(kv.Key);
                RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, false);
            }
            Line("memory after the solo stages: " + Memory());
        }

        /// <summary>The teleporter started as a player starts it: the faction's own boss comes, is filmed, falls, and the way on opens.</summary>
        static IEnumerator Boss(string faction)
        {
            var tp = TeleporterInteraction.instance;
            if (!tp) { Line($"boss {faction}: no teleporter on this stage"); yield break; }
            TeleportHelper.TeleportBody(titus, tp.transform.position + Vector3.up * 1.5f + tp.transform.forward * 3f);
            yield return new WaitForSeconds(1.2f);
            titus.GetComponent<Interactor>().AttemptInteraction(tp.gameObject);
            float t0 = Time.time; var bg = tp.bossGroup;
            while (Time.time - t0 < 14f && !(bg && bg.combatSquad && bg.combatSquad.memberCount > 0)) yield return new WaitForSeconds(0.25f);
            var bosses = bg && bg.combatSquad ? bg.combatSquad.readOnlyMembersList.Select(m => m ? m.GetBody() : null).Where(b => b).ToList() : new List<CharacterBody>();
            var rows = bosses.Select(b => Tyranids.Of(b.bodyIndex)?.Row).ToList();
            Check("boss " + faction, bosses.Count > 0 && rows.All(r => r != null && Tyranids.InFaction(r, faction)), $"after {Time.time - t0:0.0} s: {string.Join(", ", bosses.Select(b => b.GetDisplayName()))}");
            if (bosses.Count > 0)
            {
                camTarget = bosses[0]; camDist = Mathf.Clamp(bosses[0].radius * 7f, 7f, 26f);
                yield return new WaitForSeconds(2.5f); Check("boss bar " + faction, !bg || bg.bestObservedName.Length > 0, $"\"{(bg ? bg.bestObservedName : "-")}\" / \"{(bg ? bg.bestObservedSubtitle : "-")}\""); Shot("boss-" + faction); yield return new WaitForSeconds(3f); Shot("boss-" + faction + "-2");
                yield return new WaitForSeconds(0.3f);
            }
            camTarget = titus;
            foreach (var b in bosses) Kill(b);
            tp.holdoutZoneController.baseChargeDuration = 1f;
            TeleportHelper.TeleportBody(titus, tp.transform.position + Vector3.up * 1.5f + tp.transform.forward * 3f);
            t0 = Time.time;
            while (Time.time - t0 < 25f && tp && !tp.isCharged)
            {
                if (bg && bg.combatSquad) foreach (var m in bg.combatSquad.readOnlyMembersList.ToArray()) if (m && m.GetBody()) Kill(m.GetBody());
                yield return new WaitForSeconds(0.5f);
            }
            Check("teleporter " + faction, tp && tp.isCharged, tp && tp.isCharged ? "charged, the way on is open" : "never finished charging");
        }

        static string Word(string name) { int i = only.IndexOf(name + "=", StringComparison.Ordinal); return i < 0 ? null : only.Substring(i + name.Length + 1).Split(' ')[0]; }

        // ------------------------------------------------------------------------------------------------ a long war
        /// <summary>[war], only when asked for: every faction at once, every ally bought, Titus fighting without a pause for war=MINUTES (5),
        /// changing his weapons as he goes. Frame rate, memory and what is left lying about, minute by minute.</summary>
        static IEnumerator War()
        {
            foreach (var kv in Content.FactionArtifacts) if (kv.Value) RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, true);
            yield return NextStage("war");
            if (!titus) yield break;
            if (float.TryParse(Word("clock"), out float late)) RoR2.Run.instance.SetRunStopwatch(late * 60f);   // (as hard as a run that old)
            bool elites = Word("elites") != null;   // [elites=1] a run gone round its stages once, and every enemy a random elite of any kind
            if (elites) { RoR2.Run.instance.NetworkstageClearCount = Mathf.Max(8, RoR2.Run.instance.stageClearCount); RoR2.Run.instance.Network_loopClearCount = 1; CharacterBody.onBodyStartGlobal += Crown; }
            titus.master.GiveMoney(1000000);
            foreach (var c in AllyRegistry.Characters.Where(c => c.InShop)) Shop.Buy(titus.master, c, titus.footPosition + OpenDir() * 4f);
            int minutes = int.TryParse(Word("war"), out int n) ? n : 5, ex0 = Exceptions();
            var loc = titus.skillLocator; var guns = Sheets.Skills.Where(r => r.Slot == "primary" && Content.SkillDefs.ContainsKey(r.Id)).ToList(); var blades = Sheets.Skills.Where(r => r.Slot == "secondary" && Content.SkillDefs.ContainsKey(r.Id)).ToList();
            float first = 0f; long mem0 = 0; Dictionary<string, int> mats0 = null;
            camTarget = null;   // (as a player sees it)
            for (int min = 0; min < minutes && titus; min++)
            {
                loc.primary.SetBaseSkill(Content.SkillDefs[guns[min % guns.Count].Id]); loc.secondary.SetBaseSkill(Content.SkillDefs[blades[min % blades.Count].Id]);
                yield return new WaitForSeconds(1f);
                MeterStart(); float until = Time.time + 58f; int turn = 0; int most = 0;
                while (Time.time < until && titus)
                {
                    var foe = CharacterBody.readOnlyInstancesList.Where(b => b && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Monster && b.healthComponent && b.healthComponent.alive).OrderBy(b => (b.corePosition - titus.corePosition).sqrMagnitude).FirstOrDefault();
                    most = Mathf.Max(most, TeamComponent.GetTeamMembers(TeamIndex.Monster).Count);
                    if (!foe) { yield return new WaitForSeconds(0.5f); continue; }
                    // into the thick of it, now and then
                    if ((foe.corePosition - titus.corePosition).magnitude > 35f) TeleportHelper.TeleportBody(titus, Ground(foe.footPosition + (titus.footPosition - foe.footPosition).normalized * 10f) + Vector3.up * 0.3f);
                    var gs = turn % 4 == 0 ? loc.secondary : turn % 7 == 3 ? loc.special : turn % 5 == 2 ? loc.utility : loc.primary; turn++;
                    yield return Press(gs, gs == loc.primary ? 2.5f : 1f, foe);
                    if (turn == 6) { Volumes("war " + (min + 1)); Shot("war-" + (min + 1)); yield return null; yield return null; }
                }
                string fps = MeterRead(out float med, out float p99, out int hitches);
                string mem = Memory(); long managed = GC.GetTotalMemory(false);
                if (min == 0) { first = med; mem0 = managed; }
                Line($"war minute {min + 1} ({guns[min % guns.Count].Id}, {blades[min % blades.Count].Id}): up to {most} enemies; {fps}; {mem}; effects {Puffs.Live}, rounds {UnityEngine.Object.FindObjectsOfType<ShotGhost>().Length}");
                // which materials pile up, by name
                var mats = Resources.FindObjectsOfTypeAll<Material>().GroupBy(m => m.name).ToDictionary(g => g.Key, g => g.Count());
                if (mats0 != null) Line("  more of these materials than after minute 1: " + string.Join(", ", mats.Select(kv => (kv.Key, More: kv.Value - (mats0.TryGetValue(kv.Key, out int was) ? was : 0))).Where(x => x.More > 20).OrderByDescending(x => x.More).Take(8).Select(x => $"{x.Key} +{x.More}")));
                else mats0 = mats;
                if (min == 0) yield return Costs();      // (with the allies still up)
                if (min == minutes - 1) Check("a long war", med < 1f / 40f && med < first * 1.5f && Exceptions() == ex0 && managed < mem0 + (300L << 20), $"{minutes} minutes: median {1f / first:0} fps at first, {1f / med:0} at the end; {(managed - mem0) >> 20} MB more in use; {Exceptions() - ex0} new errors");
            }
            if (elites) CharacterBody.onBodyStartGlobal -= Crown;
            yield return Costs();
            foreach (var kv in Content.FactionArtifacts) if (kv.Value) RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, false);
        }

        /// <summary>What colours the whole picture now: every grading in force at the camera, whose it is, and how hard it pushes.</summary>
        static void Volumes(string when)
        {
            var cam = Camera.main; if (!cam) return;
            var on = UnityEngine.Object.FindObjectsOfType<UnityEngine.Rendering.PostProcessing.PostProcessVolume>()
                .Where(v => v.isActiveAndEnabled && v.weight > 0.01f && (v.isGlobal || v.GetComponents<Collider>().Any(c => (c.ClosestPoint(cam.transform.position) - cam.transform.position).magnitude < v.blendDistance + 0.1f)))
                .Select(v =>
                {
                    var p = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile; string g = "";
                    if (p && p.TryGetSettings(out UnityEngine.Rendering.PostProcessing.ColorGrading c) && c.active)
                        g = $" contrast {(c.contrast.overrideState ? c.contrast.value : 0f):0} saturation {(c.saturation.overrideState ? c.saturation.value : 0f):0} exposure {(c.postExposure.overrideState ? c.postExposure.value : 0f):0.0}";
                    return $"{v.transform.root.name}/{v.name} ({(p ? p.name : "none")}, weight {v.weight:0.00}, order {v.priority:0}{g})";
                }).ToList();
            Line($"picture ({when}, {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}): {string.Join("; ", on.GroupBy(s => s).Select(g => g.Count() > 1 ? g.Count() + "x " + g.Key : g.Key))}");
        }

        static void Crown(CharacterBody b)
        {
            if (!b.inventory || !b.teamComponent || b.teamComponent.teamIndex != TeamIndex.Monster || b.isElite) return;
            var kinds = EliteCatalog.eliteList.Select(EliteCatalog.GetEliteDef).Where(e => e && e.eliteEquipmentDef && e.IsAvailable()).ToList();
            if (kinds.Count > 0) b.inventory.SetEquipmentIndex(kinds[UnityEngine.Random.Range(0, kinds.Count)].eliteEquipmentDef.equipmentIndex, false);
        }

        /// <summary>[company], only when asked for: every ally at once on a quiet stage, and what each part of them takes of a frame.</summary>
        static IEnumerator Company()
        {
            foreach (var kv in Content.FactionArtifacts) if (kv.Value) RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, false);
            yield return NextStage("company");
            if (!titus) yield break;
            foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
            ClearMonsters(); yield return new WaitForSeconds(3f); ClearMonsters();
            camTarget = null; var said = new List<string>(); float was = 0f;
            IEnumerator Take(string what)
            {
                yield return new WaitForSeconds(0.6f); ClearMonsters();
                MeterStart(); yield return new WaitForSeconds(3f); MeterRead(out float med, out _, out _);
                said.Add($"{what} {med * 1000f:0.0} ms" + (was > 0f ? $" ({(med - was) * 1000f:+0.0;-0.0})" : "")); was = med;
            }
            yield return Take("Titus alone");
            titus.master.GiveMoney(1000000);
            foreach (var c in AllyRegistry.Characters.Where(c => c.InShop)) Shop.Buy(titus.master, c, titus.footPosition + OpenDir() * 4f);
            yield return new WaitForSeconds(16f);
            var them = TeamComponent.GetTeamMembers(TeamIndex.Player).Select(t => t.body).Where(b => b && b != titus).ToList();
            yield return Take($"with {them.Count} allies");
            Clock.Begin(); int f0 = Time.frameCount; float r0 = Time.realtimeSinceStartup; yield return new WaitForSeconds(3f);
            Line($"a frame with the company: {(Time.realtimeSinceStartup - r0) * 1000f / Mathf.Max(1, Time.frameCount - f0):0.0} ms; of it: {Clock.End(Time.frameCount - f0)}");
            yield return Take("(after timing)");
            var huds = UnityEngine.Object.FindObjectsOfType<RoR2.UI.AllyCardManager>().ToList(); foreach (var h in huds) h.gameObject.SetActive(false); yield return Take("without their cards on the screen");
            var bars = UnityEngine.Object.FindObjectsOfType<RoR2.UI.CombatHealthBarViewer>().ToList(); foreach (var h in bars) h.gameObject.SetActive(false); yield return Take("without health bars");
            foreach (var b in them) if (b && b.master) foreach (var ai in b.master.GetComponents<RoR2.CharacterAI.BaseAI>()) ai.enabled = false; yield return Take("without their thinking");
            IEnumerable<T> In<T>() where T : Component => them.Where(b => b && b.modelLocator && b.modelLocator.modelTransform).SelectMany(b => b.modelLocator.modelTransform.GetComponentsInChildren<T>(true));
            foreach (var l in In<Light>()) l.enabled = false; yield return Take("without their lights");
            foreach (var r in In<Renderer>()) r.enabled = false; yield return Take("without their bodies drawn");
            foreach (var a in In<Animator>()) a.enabled = false; yield return Take("without the game's animators");
            foreach (var p in In<MonoBehaviour>().Where(m => m is ClipPlayer || m is Dow2Animator)) p.enabled = false; yield return Take("without our animation");
            foreach (var c in In<Collider>()) c.enabled = false; yield return Take("without their hit boxes");
            foreach (var p in In<MonoBehaviour>()) p.enabled = false; yield return Take("without anything on the model");
            foreach (var b in them) if (b) foreach (var m in b.GetComponents<MonoBehaviour>()) if (!(m is CharacterBody)) m.enabled = false; yield return Take("without anything on the body");
            foreach (var b in them) if (b) b.gameObject.SetActive(false); yield return Take("without them at all");
            Line("cost of the company: " + string.Join("; ", said));
        }

        /// <summary>Times every Update of the mod, and a few of the game's own, while a fight runs.</summary>
        static class Clock
        {
            static readonly Dictionary<System.Reflection.MethodBase, (long ticks, int calls)> spent = new Dictionary<System.Reflection.MethodBase, (long, int)>(); static HarmonyLib.Harmony h; static bool on;
            static void Pre(out long __state) => __state = on ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            static void Post(long __state, System.Reflection.MethodBase __originalMethod)
            {
                if (!on || __state == 0L) return;
                spent.TryGetValue(__originalMethod, out var s); spent[__originalMethod] = (s.ticks + System.Diagnostics.Stopwatch.GetTimestamp() - __state, s.calls + 1);
            }
            public static void Begin()
            {
                var pre = new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(Clock), nameof(Pre))); var post = new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(Clock), nameof(Post)));
                if (h == null)
                {
                    h = new HarmonyLib.Harmony("titus.clock");
                    var names = new HashSet<string> { "Update", "LateUpdate", "FixedUpdate", "Start", "Spawn", "Play", "Emit", "OnEnter" };
                    var all = typeof(Clock).Assembly.GetTypes().Where(t => !t.IsGenericTypeDefinition && !t.FullName.Contains("ForkCheck") && !t.FullName.Contains("Test")).SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)).Where(m => names.Contains(m.Name) && !m.IsAbstract).Cast<System.Reflection.MethodBase>().ToList();
                    foreach (var (t, m) in new[] { (typeof(RoR2.CharacterAI.BaseAI), "ManagedFixedUpdate"), (typeof(RoR2.CharacterAI.BaseAI), "FixedUpdate"), (typeof(BulletAttack), "Fire"), (typeof(HealthComponent), "TakeDamageProcess"), (typeof(CharacterBody), "RecalculateStats"), (typeof(CharacterModel), "UpdateMaterials"), (typeof(CharacterModel), "UpdateOverlays"), (typeof(EntityStateMachine), "ManagedFixedUpdate"), (typeof(EntityStateMachine), "FixedUpdate"), (typeof(EntityStateMachine), "Update"), (typeof(CombatDirector), "FixedUpdate"), (typeof(RoR2.UI.HUD), "Update"), (typeof(CharacterMotor), "UpdateVelocity"), (typeof(FootstepHandler), "Footstep") })
                        all.AddRange(t.GetMethods(System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Where(x => x.Name == m && !x.IsAbstract && !x.IsGenericMethod));
                    foreach (var m in all) try { h.Patch(m, pre, post); } catch { }
                }
                spent.Clear(); on = true;
            }
            public static string End(int frames)
            {
                on = false; double per = 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, frames);
                return string.Join(", ", spent.OrderByDescending(k => k.Value.ticks).Take(16).Select(k => $"{k.Key.DeclaringType.Name}.{k.Key.Name} {k.Value.ticks * per:0.00} ms (x{k.Value.calls / (double)Math.Max(1, frames):0.0})"));
            }
        }

        /// <summary>Where a crowded frame's time goes: the frame rate again with one part of the mod after another switched off.</summary>
        static IEnumerator Costs()
        {
            var said = new List<string>(); float was = 0f;
            string res = Screen.width + "x" + Screen.height;
            IEnumerator Take(string what)
            {
                yield return new WaitForSeconds(0.5f);
                MeterStart(); yield return new WaitForSeconds(3f); MeterRead(out float med, out _, out _);
                said.Add($"{what} {med * 1000f:0.0} ms" + (was > 0f ? $" ({(med - was) * 1000f:+0.0;-0.0})" : "")); was = med;
            }
            int skins = 0; long tris = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()) if (r.isVisible && r.sharedMesh) { skins++; for (int i = 0; i < r.sharedMesh.subMeshCount; i++) tris += r.sharedMesh.GetIndexCount(i) / 3; }
            yield return Take($"everything ({TeamComponent.GetTeamMembers(TeamIndex.Monster).Count} enemies, {TeamComponent.GetTeamMembers(TeamIndex.Player).Count} on Titus's side, {skins} skinned meshes in view with {tris / 1000}k triangles, {res})");
            // the same crowd with Titus firing without a pause, and what each part of the mod (and the game's likeliest) takes of a frame
            Clock.Begin(); int f0 = Time.frameCount; float r0 = Time.realtimeSinceStartup;
            for (int k = 0; k < 3; k++) { var foe = CharacterBody.readOnlyInstancesList.FirstOrDefault(b => b && b.teamComponent && b.teamComponent.teamIndex == TeamIndex.Monster && b.healthComponent && b.healthComponent.alive); if (foe && titus) yield return Press(titus.skillLocator.primary, 2.5f, foe); else yield return new WaitForSeconds(2.5f); }
            Line($"a frame in the fight: {(Time.realtimeSinceStartup - r0) * 1000f / Mathf.Max(1, Time.frameCount - f0):0.0} ms; of it: {Clock.End(Time.frameCount - f0)}");
            Line("what is drawn, by kind (pieces, thousand triangles): " + string.Join("; ", CharacterBody.readOnlyInstancesList.Where(b => b && b.modelLocator && b.modelLocator.modelTransform)
                .Select(b => (Name: b.GetDisplayName(), Parts: b.modelLocator.modelTransform.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.enabled && r.sharedMesh).ToList()))
                .GroupBy(x => x.Name).Select(g => (g.Key, N: g.Count(), P: g.Sum(x => x.Parts.Count), T: g.Sum(x => x.Parts.Sum(r => (long)Enumerable.Range(0, r.sharedMesh.subMeshCount).Sum(i => (long)r.sharedMesh.GetIndexCount(i)) / 3000))))
                .OrderByDescending(x => x.P).Take(24).Select(x => $"{x.N}x {x.Key} {x.P}, {x.T}k")));
            if (titus && titus.modelLocator && titus.modelLocator.modelTransform)
            {
                var cm = titus.modelLocator.modelTransform.GetComponent<CharacterModel>(); var rs = titus.modelLocator.modelTransform.GetComponentsInChildren<Renderer>(true);
                Line($"Titus: {cm.visibility}, invisible {cm.invisibilityCount}, {rs.Count(r => r.enabled && r.gameObject.activeInHierarchy)} of {rs.Length} pieces shown, {cm.baseRendererInfos.Length} known to the game, alive {titus.healthComponent.alive}, states {string.Join(" ", titus.GetComponents<EntityStateMachine>().Select(m => m.state?.GetType().Name))}, buffs {string.Join(" ", BuffCatalog.nonHiddenBuffIndices.Where(titus.HasBuff).Select(b => BuffCatalog.GetBuffDef(b).name))}");
                Check("Titus is drawn", !titus.healthComponent.alive || cm.invisibilityCount > 0 || rs.Count(r => r.enabled && r.gameObject.activeInHierarchy) > 10, "in the thick of it");
                Shot("crowd"); yield return null; yield return null;
            }
            var shadows = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.shadows != LightShadows.None).Select(l => (l, l.shadows)).ToList();
            foreach (var s in shadows) s.l.shadows = LightShadows.None; yield return Take($"without shadows ({Shade.Full} units threw a whole one, {Shade.Plain} a plain one, {Shade.None} none)"); 
            var hidden = UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>().Where(r => r.enabled).ToList();
            foreach (var r in hidden) r.forceRenderingOff = true; yield return Take("and without any body drawn");
            var boxes = UnityEngine.Object.FindObjectsOfType<HurtBox>().Select(b => b.GetComponent<Collider>()).Where(c => c && c.enabled).ToList();
            foreach (var c in boxes) c.enabled = false; yield return Take($"and without {boxes.Count} hit boxes");
            var under = UnityEngine.Object.FindObjectsOfType<Animator>().Where(a => a.enabled).ToList();
            foreach (var a in under) a.enabled = false; yield return Take($"and without {under.Count} of the game's animators ({HiddenRig.Running} of {HiddenRig.Count} hidden enemy skeletons running)");
            var players = UnityEngine.Object.FindObjectsOfType<ClipPlayer>().Cast<MonoBehaviour>().Concat(UnityEngine.Object.FindObjectsOfType<Dow2Animator>()).Where(p => p.enabled).ToList();
            foreach (var p in players) p.enabled = false; yield return Take("and without our animation");
            var fx = UnityEngine.Object.FindObjectsOfType<Puffs>().Cast<MonoBehaviour>().Concat(UnityEngine.Object.FindObjectsOfType<Tread>()).Concat(UnityEngine.Object.FindObjectsOfType<EnemyVoice>()).Where(p => p.enabled).ToList();
            foreach (var p in fx) p.enabled = false; yield return Take("and without our effects and footsteps");
            foreach (var p in fx) if (p) p.enabled = true; foreach (var p in players) if (p) p.enabled = true; foreach (var a in under) if (a) a.enabled = true; foreach (var c in boxes) if (c) c.enabled = true; foreach (var r in hidden) if (r) r.forceRenderingOff = false; foreach (var s in shadows) if (s.l) s.l.shadows = s.shadows;
            Line("cost of a crowded frame: " + string.Join("; ", said));
        }

        // ------------------------------------------------------------------------------------------------ a run's life
        static IEnumerator Flow()
        {
            foreach (var kv in Content.FactionArtifacts) if (kv.Value) RunArtifactManager.instance.SetArtifactEnabledServer(kv.Value, false);
            ClearMonsters();
            foreach (var cd in UnityEngine.Object.FindObjectsOfType<CombatDirector>()) cd.enabled = false;
            var user = LocalUserManager.GetFirstLocalUser(); var inv = titus.inventory; int ex0 = Exceptions();
            // every ordinary item at once, then a fight with each slot (the faction swarm before it cleared away first)
            ClearMonsters(); yield return new WaitForSeconds(4f); ex0 = Exceptions();
            int given = 0;
            foreach (var i in ItemCatalog.allItems)
            {
                var d = ItemCatalog.GetItemDef(i);
                if (!d || d.hidden || d.isConsumed || d.ContainsTag(ItemTag.WorldUnique) || d == RoR2Content.Items.ExtraLife || d == RoR2Content.Items.LunarPrimaryReplacement || d == RoR2Content.Items.LunarSecondaryReplacement
                    || d == RoR2Content.Items.LunarUtilityReplacement || d == RoR2Content.Items.LunarSpecialReplacement || d.tier == ItemTier.NoTier || d.tier == ItemTier.Lunar || d.name.Contains("ExtraLife") || d.name.Contains("Convert") || d.tier.ToString().StartsWith("Void")) continue;
                inv.GiveItem(i, 1); given++;
            }
            yield return new WaitForSeconds(1f);
            camTarget = titus; camDist = 5f; camFrom = Flat(titus.characterDirection.forward) + Vector3.Cross(Vector3.up, Flat(titus.characterDirection.forward)) * 0.4f;
            yield return new WaitForSeconds(0.4f);
            Shot("items-front");
            yield return new WaitForSeconds(0.3f); camFrom = -camFrom; yield return new WaitForSeconds(0.3f); Shot("items-back"); yield return new WaitForSeconds(0.2f);
            var dir = OpenDir(); var dummy = Dummy(Ground(titus.footPosition + dir * 5f), -dir); int h0 = hits.Count;
            foreach (var gs in new[] { titus.skillLocator.primary, titus.skillLocator.secondary, titus.skillLocator.utility, titus.skillLocator.special }) yield return Press(gs, 1.5f, dummy);
            Check("items", hits.Skip(h0).Any(h => h.attacker == titus) && Exceptions() == ex0, $"{given} items carried; speed {titus.moveSpeed:0.0}, attack speed {titus.attackSpeed:0.0}; {Exceptions() - ex0} new errors while fighting with them");
            Kill(dummy);
            var held = new List<string>();
            foreach (var id in new[] { "CommandMissile", "Jetpack", "Fruit", "Saw", "GoldGat", "Blackhole", "Gateway", "Cleanse" })
            {
                var ei = EquipmentCatalog.FindEquipmentIndex(id); if (ei == EquipmentIndex.None) continue;
                inv.SetEquipmentIndex(ei); yield return new WaitForSeconds(0.25f);
                if (titus.equipmentSlot) titus.equipmentSlot.ExecuteIfReady();
                held.Add(id); yield return new WaitForSeconds(0.4f);
            }
            inv.SetEquipmentIndex(EquipmentIndex.None);
            Check("equipment", Exceptions() == ex0, $"used {string.Join(", ", held)}; {Exceptions() - ex0} new errors");
            foreach (var i in ItemCatalog.allItems) { int n = inv.GetItemCount(i); if (n > 0) inv.RemoveItem(i, n); }
            // a revive
            inv.GiveItem(RoR2Content.Items.ExtraLife, 1); var dead = titus; var master = titus.master;
            dead.healthComponent.Suicide();
            float t0 = Time.time; yield return new WaitForSeconds(0.9f); camTarget = null;
            while (Time.time - t0 < 15f && !(master.GetBody() && master.GetBody() != dead && master.GetBody().healthComponent.alive)) yield return new WaitForSeconds(0.25f);
            titus = master.GetBody();
            yield return new WaitForSeconds(2f);
            Check("revive", titus && Standing(titus, out string how) , titus ? "back " + (Time.time - t0).ToString("0.0") + " s after falling; " + Look(titus) : "never came back");
            camTarget = titus; camDist = 5f; yield return new WaitForSeconds(0.3f); Shot("revived"); yield return new WaitForSeconds(0.3f);
            // the end
            Line("memory before the run ends: " + Memory());
            if (titus) titus.healthComponent.Suicide();
            yield return new WaitForSeconds(1.0f); Shot("death"); yield return new WaitForSeconds(9f); camTarget = null; Shot("end-screen"); yield return new WaitForSeconds(0.5f);
            Check("game over", RoR2.Run.instance && RoR2.Run.instance.isGameOverServer, UnityEngine.Object.FindObjectOfType<RoR2.UI.GameEndReportPanelController>() ? "the end report is up" : "no end report panel");
            RoR2.Console.instance.SubmitCmd((NetworkUser)null, "disconnect");
            t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 60f && !(RoR2.UI.MainMenu.MainMenuController.instance && !RoR2.Run.instance)) yield return new WaitForSecondsRealtime(0.5f);
            yield return new WaitForSecondsRealtime(4f);
            Check("back to the menu", RoR2.UI.MainMenu.MainMenuController.instance && !RoR2.Run.instance, $"after {Time.realtimeSinceStartup - t0:0} s; monster cap {Swarm.Cap} (default {Swarm.DefaultCap})");
            Shot("menu-again");
            Line("memory in the menu: " + Memory());
            // and again
            RoR2.Console.instance.SubmitCmd((NetworkUser)null, "transition_command \"gamemode ClassicRun; host 0;\"");
            t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 60f && (!PreGameController.instance || user.currentNetworkUser == null)) yield return new WaitForSecondsRealtime(0.5f);
            if (!PreGameController.instance) { Check("second run", false, "no character select"); yield break; }
            yield return new WaitForSecondsRealtime(2f);
            user.currentNetworkUser.SetSurvivorPreferenceClient(Content.Survivor);
            yield return new WaitForSecondsRealtime(2.5f); Shot("lobby-again"); yield return new WaitForSecondsRealtime(0.5f);
            PreGameController.instance.StartLaunch(); titus = null;
            t0 = Time.realtimeSinceStartup;
            bool podSeen = false;
            while (Time.realtimeSinceStartup - t0 < 120f)
            {
                var b = user.cachedBody;
                // this run comes down in the pod, as a player's would: wait for it to land, then climb out the way a key press does
                if (b && b.currentVehicle && !podSeen)
                {
                    podSeen = true; yield return new WaitForSeconds(7f); Shot("second-run-pod"); yield return new WaitForSeconds(0.3f);
                    if (b && b.currentVehicle) b.currentVehicle.GetComponent<IInteractable>()?.OnInteractionBegin(b.GetComponent<Interactor>());
                }
                if (b && RoR2.Run.instance && b.characterMotor && b.characterMotor.isGrounded) { titus = b; break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            if (!titus) { Check("second run", false, "Titus never stood on the stage"); yield break; }
            yield return new WaitForSeconds(3f);
            Check("second run", Standing(titus, out _), $"{Look(titus)}; {(podSeen ? "climbed out of the pod" : "no pod")}; relay {(UnityEngine.Object.FindObjectOfType<VoxRelay>() ? "placed" : "MISSING")}; monster cap {Swarm.Cap} (default {Swarm.DefaultCap}); allies carried over: {CharacterMaster.readOnlyInstancesList.Count(m => m && m.minionOwnership && m.minionOwnership.ownerMaster == titus.master)}");
            camTarget = titus; camDist = 5f; camFrom = Flat(titus.characterDirection.forward); yield return new WaitForSeconds(0.3f); Shot("second-run"); yield return new WaitForSeconds(0.3f);
            Line("memory in the second run: " + Memory());
        }

        static int Exceptions() { lock (logs) return logs.Where(k => (k.Key.StartsWith("Exception") || k.Key.StartsWith("Error")) && !GamesOwn.Any(k.Key.Contains)).Sum(k => k.Value); }
        // errors the game logs without any mod: joining a run, opening a stage's gates, summoning an item's helper
        static readonly string[] GamesOwn = { "ActivityManager::CurrentSurvivor", "A connection has already been set as ready", "Unable to set gate state", "AssignClientAuthority can only be used", "TetherVfxOrigin.RemoveTetherAt", "PointSoundManager.EmitSoundLocal", "ImpMonster.BlinkState", "Unable to SpawnEffect.  Is null? True.  Name = ''.\n  at RoR2.EffectManager" };
        static bool Standing(CharacterBody b, out string how)
        {
            how = "";
            var mt = b && b.modelLocator ? b.modelLocator.modelTransform : null;
            var look = mt ? mt.GetComponentsInChildren<TitusVisual>(false).FirstOrDefault(v => v.isActiveAndEnabled) : null;
            return look && look.ArmedNow(out how) && Foreign(mt) == "" && look.GetComponentsInChildren<SkinnedMeshRenderer>(false).Count(r => r.enabled && r.sharedMaterial) > 3;
        }
        static string Look(CharacterBody b) { bool ok = Standing(b, out string how); return (ok ? "drawn and armed" : "NOT RIGHT") + " (" + how + "); " + Foreign(b.modelLocator.modelTransform); }

        // ------------------------------------------------------------------------------------------------ whose effects and sounds are these
        static class Spy
        {
            public static readonly List<string> Seen = new List<string>(), Played = new List<string>();
            public static void On()
            {
                var h = new HarmonyLib.Harmony("forkcheck");
                var start = HarmonyLib.AccessTools.Method(typeof(EffectComponent), "Start");
                if (start != null) h.Patch(start, postfix: new HarmonyLib.HarmonyMethod(typeof(Spy), nameof(Effect)));
                foreach (var m in typeof(EffectManager).GetMethods().Where(x => x.Name == nameof(EffectManager.SpawnEffect) && x.GetParameters()[0].ParameterType == typeof(GameObject)))
                    h.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(Spy), nameof(From)));
                h.Patch(HarmonyLib.AccessTools.Method(typeof(Util), nameof(Util.PlaySound), new[] { typeof(string), typeof(GameObject) }), postfix: new HarmonyLib.HarmonyMethod(typeof(Spy), nameof(Sound)));
                if (EffectManager.UsePools) EffectManager.TogglePooling();   // (a pooled effect starts only once)
            }
            static readonly HashSet<string> traced = new HashSet<string>();
            /// <summary>Where each of the game's own effects was asked for, once.</summary>
            static void From(GameObject effectPrefab)
            {
                if (!effectPrefab || effectPrefab.name.StartsWith("WF_") || effectPrefab.name.StartsWith("PF_") || !traced.Add(effectPrefab.name)) return;
                var at = new System.Diagnostics.StackTrace(2, false).GetFrames().Select(f => f.GetMethod()).Where(m => m != null).Select(m => (m.DeclaringType != null ? m.DeclaringType.Name + "." : "") + m.Name).Take(7);
                Line($"stock effect {effectPrefab.name} from {string.Join(" < ", at)}");
            }
            static void Effect(EffectComponent __instance)
            {
                string n = __instance.name.Replace("(Clone)", "");
                if (!n.StartsWith("WF_") && !n.StartsWith("PF_") && Seen.Count < 100000) Seen.Add(n);
            }
            static void Sound(string soundString, GameObject gameObject, uint __result)
            {
                if (__result == 0 || string.IsNullOrEmpty(soundString) || Played.Count >= 100000) return;
                Played.Add(soundString);
                if (traced.Add("sound " + soundString)) Line($"game sound {soundString} on {(gameObject ? gameObject.transform.root.name + "/" + gameObject.name : "nothing")}");
            }
        }
    }
}
