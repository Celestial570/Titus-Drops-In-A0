using System.Collections.Generic;
using System.Linq;
using EntityStates;
using RoR2;
using UnityEngine;
using UnityEngine.Networking;

namespace TitusDropsIn.States
{
    static class Row
    {
        public static SkillsRow Get(string id) => Sheets.Skills.First(r => r.Id == id);
        public static string[] List(string s) => s.Split(',').Select(x => x.Trim()).ToArray();
        /// <summary>A combat line: Titus's own, or for a squad member his own SM2 line of the same kind, from where he stands.</summary>
        public static void Voice(string id, CharacterBody by)
        {
            if (!Plugin.CfgVoice.Value || id == "none" || !by) return;
            var ally = Allies.VoiceFor(by, id);
            if (ally != null) { Allies.Say(by, ally, 2.5f); return; }
            Sounds.Play(id, null, by.transform);
        }

        /// <summary>A weapon or move sound: Titus's as the game plays them; a squad member's from where he stands, a little quieter.</summary>
        public static void Sfx(string id, CharacterBody by)
        {
            if (by && Allies.Of(by) != null) Sounds.Play(id, null, by.transform, 0.75f, true);
            else Sounds.Play(id);
        }
    }

    /// <summary>Probe counters the test mode reads.</summary>
    public static class Probe
    {
        static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        public static void Hit(string what) { counts.TryGetValue(what, out int n); counts[what] = n + 1; }
        public static int Get(string what) => counts.TryGetValue(what, out int n) ? n : 0;
        /// <summary>Every counter as it stands (the trailer logs what changed each frame).</summary>
        public static Dictionary<string, int> Snapshot() => new Dictionary<string, int>(counts);
    }

    /// <summary>
    /// The bolt rifle as a bolter fires in 40k: a heavy 3-round burst, then a pause. Each mass-reactive bolt strikes, then detonates
    /// a moment later where it hit. The skill's stock is the magazine (one per bolt); RoR2's ReloadSkillDef reloads it when it
    /// runs dry or after a pause in fire (ReloadBoltRifle).
    /// </summary>
    public class FireBoltRifle : BaseSkillState
    {
        /// <summary>The skills-sheet row (and bolter-sheet row of the same id) this weapon fires by.</summary>
        protected virtual string RowId => "BOLT_RIFLE";
        public static readonly List<float> ShotTimes = new List<float>();   // test mode: when each bolt left the barrel
        static GameObject blastFx; static bool blastFxLoaded;
        SkillsRow row; BolterRow b; float duration, interval, next; int fired, toFire;
        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get(RowId); b = Sheets.Bolter.First(x => x.Id == RowId);
            interval = row.Interval / attackSpeedStat;
            // the burst is counted where he is steered (only there is the magazine counted) and sent with the state: other players'
            // copies saw a full magazine and always showed the whole burst
            if (isAuthority) toFire = Mathf.Clamp(skillLocator ? skillLocator.primary.stock : (int)row.Count, 1, (int)row.Count);
            else toFire = Mathf.Clamp(toFire > 0 ? toFire : (int)row.Count, 1, (int)row.Count);
            duration = (toFire - 1) * interval + row.Recovery / attackSpeedStat;
            StartAimMode(duration + 1f);
            // the rifle stays shouldered through the pause between bursts (and a moment after the last)
            var vis = TitusVisual.Of(characterBody);
            if (vis) vis.AimUntil = Mathf.Max(vis.AimUntil, Time.time + duration + 0.8f);
            next = 0f;
        }

        public override void OnSerialize(NetworkWriter writer) { base.OnSerialize(writer); writer.Write(toFire); }
        public override void OnDeserialize(NetworkReader reader) { base.OnDeserialize(reader); toFire = reader.ReadInt32(); }

        /// <summary>How fast he can walk while this weapon fires (a braced heavy weapon slows him).</summary>
        protected virtual float MoveScale => 1f;

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            while (fired < toFire && fixedAge >= next) { Shoot(); fired++; next += interval; }
            if (MoveScale < 1f && characterMotor) characterMotor.moveDirection *= MoveScale;
            if (fixedAge >= duration && isAuthority)
            {
                // a heavy weapon's barrel full: it overheats at once (not after the pause a vent waits for)
                if (b.OverheatSeconds > 0f && skillLocator && skillLocator.primary.stock == 0) outer.SetNextState(new ReloadBoltRifle());
                else outer.SetNextStateToMain();
            }
        }

        void Shoot()
        {
            var vis = TitusVisual.Of(characterBody);
            // a heavy gun still coming up from the hip fires without SM2's shot clip: that clip is the aimed pose, and its 0.03 s fade
            // yanked the heavy bolter up past the eased raise (18 cm of muzzle in 8 ms); its recoil is 1-3 cm, so nothing is lost
            bool raising = vis && vis.Player && vis.Player.AimEase && vis.Player.AimWeight < 0.9f;
            if (vis && !raising) vis.PlayUpper(row.Clip, row.ClipSpeed * attackSpeedStat, row.ClipFadeIn, row.ClipFadeOut);
            // each round kicks through the braced torso: a bolt round is a rocket; the plasma incinerator's bolt bucks hardest
            Footwork.Of(characterBody)?.Kick(row.Id == "HEAVY_PLASMA" ? 1.2f : row.Id == "HEAVY_BOLT_PISTOL" ? 0.55f : row.Id == "HEAVY_BOLTER" ? 0.4f : 0.35f);
            Row.Sfx(row.Sound, characterBody);
            EffectManager.SimpleMuzzleFlash(EntityStates.Commando.CommandoWeapon.FireBarrage.effectPrefab, gameObject, "MuzzleRight", false);
            Probe.Hit("boltShot");
            if (Allies.IsMeleeOnly(characterBody)) Probe.Hit("guardShot");   // test mode: never (the Victrix Guard carry no gun)
            if (ShotTimes.Count < 4000) ShotTimes.Add(Time.time);
            AddRecoil(-b.RecoilUp, -b.RecoilUp * 1.4f, -b.RecoilSide, b.RecoilSide);
            if (!isAuthority) return;
            if (skillLocator && skillLocator.primary.stock > 0) skillLocator.primary.DeductStock(1);
            var aim = GetAimRay();
            bool crit = RollCrit();
            float dmg = damageStat;
            var body = characterBody;
            var bolter = b;
            bool plasma = b.Tracer == "plasma";
            if (plasma) LoadPlasmaFx();
            bool burst = false;   // one detonation per bolt, however many things its hit test touches
            new BulletAttack
            {
                owner = gameObject, weapon = gameObject, origin = aim.origin, aimVector = aim.direction,
                minSpread = 0f, maxSpread = characterBody.spreadBloomAngle * 0.5f,
                damage = row.Damage * dmg, procCoefficient = row.ProcCoefficient, force = plasma ? 1200f : 600f,
                falloffModel = BulletAttack.FalloffModel.None, maxDistance = row.Range, radius = plasma ? 0.7f : 0.4f, smartCollision = true,
                isCrit = crit, damageColorIndex = DamageColorIndex.Default,
                tracerEffectPrefab = plasma && plasmaTracer ? plasmaTracer : b.Tracer == "heavy" || plasma ? EntityStates.Commando.CommandoWeapon.FireBarrage.tracerEffectPrefab : EntityStates.Commando.CommandoWeapon.FirePistol2.tracerEffectPrefab,
                hitEffectPrefab = plasma && plasmaHit ? plasmaHit : EntityStates.Commando.CommandoWeapon.FireBarrage.hitEffectPrefab,
                muzzleName = "MuzzleRight",
                hitCallback = (BulletAttack ba, ref BulletAttack.BulletHit hit) =>
                {
                    bool r = BulletAttack.defaultHitCallback(ba, ref hit);
                    if (hit.hitHurtBox && hit.hitHurtBox.healthComponent) Probe.Hit("bolt");
                    // mass-reactive: the bolt bursts a moment after it strikes, flesh or wall
                    // (on the machine that fired: for a client's own Titus that is not the server, and the bolt's hit test runs only there;
                    // BlastAttack reports a client's hits to the server itself)
                    if (!burst && body && body.hasEffectiveAuthority) { burst = true; body.StartCoroutine(Detonate(body, bolter, hit.point, dmg, crit)); }
                    return r;
                }
            }.Fire();
            characterBody.AddSpreadBloom(b.Bloom);
        }

        static GameObject plasmaTracer, plasmaHit, plasmaBurst; static bool plasmaFxLoaded;
        static void LoadPlasmaFx()
        {
            if (plasmaFxLoaded) return;
            plasmaFxLoaded = true;
            GameObject L(string key) { try { return UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>(key).WaitForCompletion(); } catch (System.Exception e) { Plugin.Log.LogWarning("plasma effect " + key + ": " + e.Message); return null; } }
            plasmaTracer = L("RoR2/DLC1/Railgunner/TracerRailgunLight.prefab");
            plasmaHit = L("RoR2/DLC1/Railgunner/ImpactRailgunLight.prefab");
            // (Artificer's lightning burst filled the screen with arcs at two shots a second)
            plasmaBurst = L("RoR2/DLC1/Railgunner/ImpactRailgun.prefab");
        }

        static System.Collections.IEnumerator Detonate(CharacterBody body, BolterRow b, Vector3 at, float dmg, bool crit)
        {
            if (b.DetonationDelay > 0f) yield return new WaitForSeconds(b.DetonationDelay);
            if (!body) yield break;
            bool plasma = b.Tracer == "plasma";
            var result = new BlastAttack
            {
                attacker = body.gameObject, inflictor = body.gameObject, teamIndex = TeamComponent.GetObjectTeam(body.gameObject),
                position = at, radius = b.DetonationRadius, baseDamage = b.DetonationDamage * dmg, procCoefficient = plasma ? 1f : 0.5f, crit = crit,
                baseForce = plasma ? 900f : 400f, falloffModel = BlastAttack.FalloffModel.None, damageColorIndex = DamageColorIndex.Default,
                damageType = plasma ? DamageType.IgniteOnHit : DamageType.Generic,
                attackerFiltering = AttackerFiltering.NeverHitSelf
            }.Fire();
            Probe.Hit(plasma ? "plasmaBurst" : "boltBlast");
            if (result.hitCount > 0) Probe.Hit(plasma ? "plasmaBurstHit" : "boltBlastHit");
            if (plasma)
            {
                Sounds.Play("PLASMA_HIT", at);
                if (plasmaBurst) EffectManager.SpawnEffect(plasmaBurst, new EffectData { origin = at, scale = b.DetonationRadius }, true);
                yield break;
            }
            if (!blastFxLoaded)
            {
                blastFxLoaded = true;
                try { blastFx = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Common/VFX/OmniExplosionVFXQuick.prefab").WaitForCompletion(); }
                catch (System.Exception e) { Plugin.Log.LogWarning("bolt blast effect: " + e.Message); }
            }
            if (blastFx) EffectManager.SpawnEffect(blastFx, new EffectData { origin = at, scale = b.DetonationRadius }, true);
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>
    /// The Heavy Bolt Pistol: one heavy mass-reactive bolt per pull from a 12-round magazine, fired from the left hand. Picking it
    /// puts Titus in SM2's pistol stance (TitusVisual): his melee weapon stays in his right hand.
    /// </summary>
    public sealed class FireHeavyBoltPistol : FireBoltRifle
    {
        protected override string RowId => "HEAVY_BOLT_PISTOL";
    }

    /// <summary>
    /// The Heavy Bolter: SM2's Heavy class gun, a stream of heavy bolts while the trigger is held, braced (he walks slower while it
    /// fires). Its stock is heat: the barrel overheats after the row's maxStock bolts and vents (ReloadBoltRifle).
    /// </summary>
    public sealed class FireHeavyBolter : FireBoltRifle
    {
        protected override string RowId => "HEAVY_BOLTER";
        protected override float MoveScale => 0.6f;
    }

    /// <summary>The Heavy Plasma Incinerator: one bolt of plasma per shot that bursts and ignites; heat as the Heavy Bolter.</summary>
    public sealed class FireHeavyPlasma : FireBoltRifle
    {
        protected override string RowId => "HEAVY_PLASMA";
        protected override float MoveScale => 0.8f;
    }

    /// <summary>Changes a bolt weapon's magazine: SM2's reload for that weapon on the upper body, its own sounds.</summary>
    public sealed class ReloadBoltRifle : BaseState
    {
        /// <summary>The bolter-sheet row of the bolt weapon the primary holds (null: not a bolt weapon).</summary>
        public static BolterRow For(GenericSkill prim)
        {
            if (!prim) return null;
            foreach (var x in Sheets.Bolter)
                if (Content.SkillDefs.TryGetValue(x.Id, out var d) && prim.skillDef == d) return x;
            return null;
        }

        /// <summary>The reload key: changes a part-empty magazine now (even mid-burst), never during a melee swing, a roll or an execution.</summary>
        public static bool Request(CharacterBody body)
        {
            var prim = body && body.skillLocator ? body.skillLocator.primary : null;
            if (prim == null || For(prim) == null || prim.stock >= prim.maxStock) return false;
            var esm = EntityStateMachine.FindByCustomName(body.gameObject, "Weapon");
            if (!esm || esm.state is ReloadBoltRifle) return false;
            bool ok = esm.SetInterruptState(new ReloadBoltRifle(), InterruptPriority.Skill);
            if (ok) Probe.Hit("boltReloadKey");
            return ok;
        }

        BolterRow b; float duration; bool done, overheat;
        /// <summary>Test mode: the last vent was a forced overheat.</summary>
        public static bool LastOverheated;
        public override void OnEnter()
        {
            base.OnEnter();
            b = (skillLocator ? For(skillLocator.primary) : null) ?? Sheets.Bolter[0];
            // a heavy weapon fired until its barrel is full overheats: SM2's overheat (clip and sound), longer than a vent after a pause.
            // Decided where he is steered (the stock is counted only there) and sent with the state: other players' copies saw a full
            // stock and showed a short vent with no overheat
            if (isAuthority) overheat = b.OverheatSeconds > 0f && skillLocator && skillLocator.primary.stock == 0;
            LastOverheated = overheat;
            duration = (overheat ? b.OverheatSeconds : b.ReloadSeconds) / attackSpeedStat;
            var vis = TitusVisual.Of(characterBody);
            // an overheat vent eases in and out (a heavy gun lifted off the hold and back): at the reload's 0.04/0.12 s it popped
            if (vis)
            {
                // the heavy bolter's overheat is played from its aim (it starts and ends there): he holds the aim through it
                if (overheat && b.Id == "HEAVY_BOLTER") vis.AimUntil = Mathf.Max(vis.AimUntil, Time.time + duration + 0.3f);
                if (overheat && b.OverheatClip != "none") vis.PlayUpper(b.OverheatClip, b.ReloadClipSpeed * attackSpeedStat, 0.18f, 0.3f);
                else vis.PlayUpper(b.ReloadClip, b.ReloadClipSpeed * attackSpeedStat);
            }
            Row.Sfx(overheat ? b.OverheatSound : b.ReloadSound, characterBody);
            if (skillLocator && skillLocator.primary.stock == 0 && Random.value < 0.4f) Row.Voice(b.ReloadVoice, characterBody);
            Probe.Hit(overheat ? "overheat" : "boltReloadStart");
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (done || fixedAge < duration) return;
            done = true;
            Row.Sfx(b.ReloadDoneSound, characterBody);
            Probe.Hit("boltReload");
            if (!isAuthority) return;
            if (skillLocator) skillLocator.primary.stock = skillLocator.primary.maxStock;
            outer.SetNextStateToMain();
        }

        public override void OnExit()
        {
            // cut short (a melee swing interrupts a reload): the reload or vent clip goes with it (it played on under the swing and
            // carried on after it with no reload happening)
            if (!done)
            {
                var vis = TitusVisual.Of(characterBody);
                string clip = overheat && b.OverheatClip != "none" ? b.OverheatClip : b.ReloadClip;
                if (vis && vis.Player && vis.Player.UpperClip == clip) vis.Player.Stop(true, 0.15f);
            }
            base.OnExit();
        }

        /// <summary>
        /// Bandolier's ammo pack refills a bolter's magazine and cools a heavy gun: the game adds a skill's rechargeStock, which is 0
        /// for these (they reload in a state of their own instead), so the pack gave them nothing.
        /// </summary>
        public static void InitAmmoPack(HarmonyLib.Harmony h)
        {
            var m = HarmonyLib.AccessTools.Method(typeof(GenericSkill), "ApplyAmmoPack");
            if (m != null) h.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(ReloadBoltRifle), nameof(AmmoPackPostfix)));
            else Plugin.Log.LogWarning("Bandolier refill: GenericSkill.ApplyAmmoPack not found");
        }
        static void AmmoPackPostfix(GenericSkill __instance) { if (__instance && For(__instance) != null) __instance.stock = __instance.maxStock; }

        public override void OnSerialize(NetworkWriter writer) { base.OnSerialize(writer); writer.Write(overheat); }
        public override void OnDeserialize(NetworkReader reader) { base.OnDeserialize(reader); overheat = reader.ReadBoolean(); }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Skill;
    }

    /// <summary>
    /// A melee combo, one swing per press. Quick presses chain the row's clips in order (slash 1 -> 2 -> 3 ...); a pause restarts
    /// at the first. The skill's stock is the swings per charge and its cooldown refills all of them. A press made during a swing
    /// is kept and plays once that swing has landed. The chainsword and the combat knife are both this.
    /// </summary>
    public abstract class MeleeCombo : BaseSkillState
    {
        public const float ComboWindow = 0.9f;   // seconds after a swing ends in which the next press continues the combo
        protected abstract string RowId { get; }
        protected abstract string Probe0 { get; }          // test-mode counter: swings; Probe0 + "Hit": enemies hit
        protected abstract void Show(TitusVisual vis, float seconds);
        protected abstract int Combo(TitusVisual vis);     // which weapon's combo step (the two weapons keep their own)
        protected abstract void SetCombo(TitusVisual vis, int step, float time);
        protected abstract float ComboEnded(TitusVisual vis);
        protected abstract void Strike(bool last, out float damageMul, out DamageType type);
        /// <summary>How hard a hit knocks its target.</summary>
        protected virtual float Force => 600f;
        /// <summary>Hold the hips over the idle spot through each swing (see ClipPlayer's root lock).</summary>
        protected virtual bool LockRoot => false;
        protected SkillsRow row; string[] clips, sounds; float duration, hitAt, handoff; protected int step; bool hit, queued, wasDown = true;

        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get(RowId);
            clips = Row.List(row.Clip); sounds = Row.List(row.Sound);
            duration = row.Interval / attackSpeedStat;
            hitAt = duration * 0.35f;   // replaced by the clip's own strike below, once the step is known
            var vis = TitusVisual.Of(characterBody);
            step = vis && Time.time - ComboEnded(vis) < ComboWindow ? (Combo(vis) + 1) % (int)row.Count : 0;
            float speed = row.ClipSpeed * attackSpeedStat;
            // the hit lands as the blade passes in the clip; the swing hands back where SM2's own combo moves on
            float strike = TitusVisual.ClipTime(row.ClipStrike, step), end = TitusVisual.ClipTime(row.ClipEnd, step);
            if (strike > 0f) hitAt = Mathf.Clamp(strike / speed, 0.05f, duration * 0.9f);
            handoff = end > 0f ? Mathf.Clamp(end / speed, hitAt, duration) : hitAt;
            // the weapon stays in hand until the arms are back at the gun (at 0.6 of the fade the rifle came back with the fist's
            // fourth punch still 40% on, the hand 72 cm off it; the heavy gun 106 cm, swung on one hand)
            float shown = (end > 0f ? end / speed : duration) + row.ClipFadeOut;
            if (vis) { SetCombo(vis, step, float.MaxValue); Show(vis, Mathf.Max(shown, duration + 0.1f)); vis.PlayFull(clips[step % clips.Length], speed, row, step, legsYield: true, lockRoot: LockRoot); }
            StartAimMode(duration + 0.5f);
            // the press that started this swing is used up: still held when the swing lands (the knife lands in 0.1 s), the
            // game would otherwise take the same press again for a second swing
            if (isAuthority && inputBank && inputBank.skill2.down) inputBank.skill2.hasPressBeenClaimed = true;
            if (step == 0) Row.Voice(row.Voice, characterBody);
            Probe.Hit(Probe0 + "Swing");
            if (Allies.IsMeleeOnly(characterBody)) Probe.Hit("guardSwing");
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            // a NEW press: the button released and pressed again since this swing began. (The press that started the swing is
            // still "just pressed" in the tick the swing begins; reading justPressed queued it again = two swings per press.)
            if (isAuthority && inputBank)
            {
                bool down = inputBank.skill2.down;
                if (down && !wasDown && !inputBank.skill2.hasPressBeenClaimed) queued = true;
                wasDown = down;
            }
            if (!hit && fixedAge >= hitAt) { hit = true; Slash(); }
            if (characterMotor) characterMotor.moveDirection *= 0.4f;
            if (!isAuthority) return;
            // a press made during this swing plays once the swing has landed and reached SM2's own hand-off to the next slash
            // (straight after the hit, each slash was cut a third of the way in and the next one snapped in over it)
            if (hit && queued && fixedAge >= handoff && skillLocator && skillLocator.secondary.stock > 0)
            {
                queued = false;
                // the game's own input may already have used this press for the next swing (button still held): never twice
                if (inputBank.skill2.down && inputBank.skill2.hasPressBeenClaimed) return;
                if (skillLocator.secondary.ExecuteIfReady()) inputBank.skill2.hasPressBeenClaimed = true;
                return;
            }
            if (fixedAge >= duration) outer.SetNextStateToMain();
        }

        public override void OnExit()
        {
            var vis = TitusVisual.Of(characterBody);
            if (vis) SetCombo(vis, Combo(vis), Time.time);
            base.OnExit();
        }

        /// <summary>As the swing lands, on every machine (sounds, effects); server-side damage of its own is the subclass's to check.</summary>
        protected virtual void Landed(bool last) { }

        void Slash()
        {
            Row.Sfx(sounds[step % sounds.Length], characterBody);
            bool last = step == row.Count - 1;
            Heft(last);
            Landed(last);
            if (!NetworkServer.active) return;
            Strike(last, out float mul, out DamageType type);
            int hits = Melee.Hit(characterBody, transform.position + Vector3.up * 1.1f, GetAimRay().direction, row.Range, 75f,
                row.Damage * mul * damageStat, row.ProcCoefficient, RollCrit(), type, Force);
            for (int k = 0; k < hits; k++) Probe.Hit(Probe0);
            if (hits > 0 && Allies.IsMeleeOnly(characterBody)) Probe.Hit("guardSwingHit");
            if (last && hits > 0) Probe.Hit(Probe0 + "Finisher");
        }

        /// <summary>
        /// The blow's weight, on every machine (visual only): a swing that connects holds on impact (the hit-stop; a chainsword's
        /// teeth bite and grind, so its hold is longer and not quite still) and drives through the body; a whiff still commits
        /// the body but carries on. Heavier weapons hold longer and land harder; the hammer's and fist's finishers shake the ground.
        /// </summary>
        void Heft(bool last)
        {
            var vis = TitusVisual.Of(characterBody);
            if (!vis || !vis.Player) return;
            float hold, rate = 0.08f, jolt;
            switch (RowId)
            {
                case "KNIFE": hold = last ? 0.06f : 0.035f; jolt = last ? 0.5f : 0.25f; break;
                case "CHAINSWORD": hold = last ? 0.11f : 0.07f; rate = 0.2f; jolt = last ? 0.8f : 0.4f; break;
                case "POWER_SWORD": hold = last ? 0.09f : 0.05f; jolt = last ? 0.8f : 0.4f; break;
                case "THUNDER_HAMMER": hold = last ? 0.16f : 0.1f; rate = 0.05f; jolt = last ? 1.6f : 0.9f; break;
                case "POWER_FIST": hold = last ? 0.14f : 0.08f; rate = 0.05f; jolt = last ? 1.4f : 0.7f; break;
                default: hold = 0.06f; jolt = 0.5f; break;
            }
            bool connects = Connects();
            if (connects) vis.Player.HitStop(hold, rate);
            Footwork.Of(characterBody)?.Impact(connects ? jolt : jolt * 0.35f);
            if (connects && last && (RowId == "THUNDER_HAMMER" || RowId == "POWER_FIST")) Footwork.Shake(transform.position + GetAimRay().direction * 2f, 0.8f, 20f, 0.3f);
        }

        /// <summary>Whether a living enemy is in the swing's reach and arc (the same cone the server's hit uses).</summary>
        bool Connects()
        {
            try
            {
                var search = new BullseyeSearch
                {
                    searchOrigin = transform.position + Vector3.up * 1.1f, searchDirection = GetAimRay().direction, maxDistanceFilter = row.Range, maxAngleFilter = 75f,
                    teamMaskFilter = TeamMask.GetEnemyTeams(GetTeam()), sortMode = BullseyeSearch.SortMode.None, filterByLoS = false
                };
                search.RefreshCandidates();
                foreach (var h in search.GetResults()) if (h && h.healthComponent && h.healthComponent.alive) return true;
            }
            catch { }
            return false;
        }

        // before the swing lands nothing (not even another swing) cuts it off; after, the next press may
        public override InterruptPriority GetMinimumInterruptPriority() => hit ? InterruptPriority.Skill : InterruptPriority.PrioritySkill;
    }

    /// <summary>Chainsword: 3 swings per charge; the third in a row stuns.</summary>
    public sealed class ChainswordFlurry : MeleeCombo
    {
        protected override string RowId => "CHAINSWORD";
        protected override string Probe0 => "chainsword";
        protected override void Show(TitusVisual vis, float seconds) => vis.ShowSword(seconds);
        protected override int Combo(TitusVisual vis) => vis.ComboStep;
        protected override float ComboEnded(TitusVisual vis) => vis.ComboTime;
        protected override void SetCombo(TitusVisual vis, int step, float time) { vis.ComboStep = step; vis.ComboTime = time; }
        protected override void Strike(bool last, out float damageMul, out DamageType type) { damageMul = 1f; type = last ? DamageType.Stun1s : DamageType.Generic; }
    }

    /// <summary>Combat knife: SM2's four light knife slashes, one per press; the fourth in a row strikes for double.</summary>
    public sealed class KnifeSlash : MeleeCombo
    {
        protected override string RowId => "KNIFE";
        protected override string Probe0 => "knife";
        protected override void Show(TitusVisual vis, float seconds) => vis.ShowKnife(seconds);
        protected override int Combo(TitusVisual vis) => vis.KnifeStep;
        protected override float ComboEnded(TitusVisual vis) => vis.KnifeTime;
        protected override void SetCombo(TitusVisual vis, int step, float time) { vis.KnifeStep = step; vis.KnifeTime = time; }
        protected override void Strike(bool last, out float damageMul, out DamageType type) { damageMul = last ? 2f : 1f; type = DamageType.Generic; }
    }

    /// <summary>
    /// Power sword: SM2's own four-cut power sword combo (sword_power_slash 1-4, handed one into the next where SM2's poses meet), one
    /// per press. Its power field cuts through armor on every swing; the fourth in a row, an overhead cut, strikes for double and stuns.
    /// The Victrix Guard fight with it too, behind their storm shields.
    /// </summary>
    public sealed class PowerSwordSlash : MeleeCombo
    {
        protected override string RowId => "POWER_SWORD";
        protected override string Probe0 => "powerSword";
        protected override void Show(TitusVisual vis, float seconds) => vis.ShowPowerSword(seconds);
        protected override int Combo(TitusVisual vis) => vis.PowerStep;
        protected override float ComboEnded(TitusVisual vis) => vis.PowerTime;
        protected override void SetCombo(TitusVisual vis, int step, float time) { vis.PowerStep = step; vis.PowerTime = time; }
        protected override void Strike(bool last, out float damageMul, out DamageType type)
        {
            damageMul = last ? 2f : 1f;
            type = DamageType.BypassArmor | (last ? DamageType.Stun1s : DamageType.Generic);
        }
    }

    /// <summary>
    /// Thunder hammer: SM2's three light hammer swings, one per press; the third in a row is an overhead slam whose shockwave
    /// (skills sheet shockDamage/shockRadius) hits everything around where it lands and stuns.
    /// </summary>
    public sealed class ThunderHammerSmash : MeleeCombo
    {
        static GameObject slamFx; static bool slamFxLoaded;
        protected override string RowId => "THUNDER_HAMMER";
        protected override string Probe0 => "hammer";
        protected override void Show(TitusVisual vis, float seconds) => vis.ShowHammer(seconds);
        protected override int Combo(TitusVisual vis) => vis.HammerStep;
        protected override float ComboEnded(TitusVisual vis) => vis.HammerTime;
        protected override void SetCombo(TitusVisual vis, int step, float time) { vis.HammerStep = step; vis.HammerTime = time; }
        protected override void Strike(bool last, out float damageMul, out DamageType type) { damageMul = 1f; type = last ? DamageType.Stun1s : DamageType.Generic; }

        protected override void Landed(bool last)
        {
            if (!last || row.ShockRadius <= 0f) return;
            Vector3 fwd = GetAimRay().direction; fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : transform.forward;
            Vector3 at = (characterBody ? characterBody.footPosition : transform.position) + fwd * 2f;
            Row.Sfx("HAMMER_SLAM", characterBody);
            if (!slamFxLoaded)
            {
                slamFxLoaded = true;
                try { slamFx = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>("RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab").WaitForCompletion(); }
                catch (System.Exception e) { Plugin.Log.LogWarning("hammer slam effect: " + e.Message); }
            }
            if (slamFx) EffectManager.SpawnEffect(slamFx, new EffectData { origin = at, scale = row.ShockRadius }, false);
            Probe.Hit("hammerSlam");
            if (!NetworkServer.active) return;
            var result = new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = row.ShockRadius,
                baseDamage = row.ShockDamage * damageStat, procCoefficient = row.ProcCoefficient, crit = RollCrit(), baseForce = 900f,
                bonusForce = Vector3.up * 700f, falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s,
                damageColorIndex = DamageColorIndex.Default, attackerFiltering = AttackerFiltering.NeverHitSelf
            }.Fire();
            for (int k = 0; k < result.hitCount; k++) Probe.Hit("hammerShock");
        }
    }

    /// <summary>
    /// Power fist: SM2's four light power-fist punches (fist_light_slash 1-4, each handed into the next where SM2's poses meet), one
    /// per press; every punch knocks back, the fourth in a row looses the power field: triple damage and a stunning shockwave.
    /// </summary>
    public sealed class PowerFistPunch : MeleeCombo
    {
        static GameObject blastFx; static bool fxLoaded;
        protected override string RowId => "POWER_FIST";
        protected override string Probe0 => "fist";
        protected override void Show(TitusVisual vis, float seconds) => vis.ShowPowerFist(seconds);
        protected override int Combo(TitusVisual vis) => vis.FistStep;
        protected override float ComboEnded(TitusVisual vis) => vis.FistTime;
        protected override void SetCombo(TitusVisual vis, int step, float time) { vis.FistStep = step; vis.FistTime = time; }
        protected override float Force => 2200f;
        // SM2's punches start and end 18-67 cm apart on the ground (its fighter steps with them): held over the idle spot, the
        // combo no longer slides the whole body back at each hand-off
        protected override bool LockRoot => true;
        protected override void Strike(bool last, out float damageMul, out DamageType type) { damageMul = last ? 3f : 1f; type = last ? DamageType.Stun1s : DamageType.Generic; }

        protected override void Landed(bool last)
        {
            if (!last || row.ShockRadius <= 0f) return;
            Vector3 fwd = GetAimRay().direction; fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : transform.forward;
            Vector3 at = (characterBody ? characterBody.corePosition : transform.position) + fwd * 1.8f;
            if (!fxLoaded)
            {
                fxLoaded = true;
                try { blastFx = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Mage/OmniImpactVFXLightningMage.prefab").WaitForCompletion(); }
                catch (System.Exception e) { Plugin.Log.LogWarning("power fist effect: " + e.Message); }
            }
            if (blastFx) EffectManager.SpawnEffect(blastFx, new EffectData { origin = at, scale = row.ShockRadius }, false);
            Probe.Hit("fistField");
            if (!NetworkServer.active) return;
            var result = new BlastAttack
            {
                attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = at, radius = row.ShockRadius,
                baseDamage = row.ShockDamage * damageStat, procCoefficient = row.ProcCoefficient, crit = RollCrit(), baseForce = 2500f,
                bonusForce = Vector3.up * 900f, falloffModel = BlastAttack.FalloffModel.None, damageType = DamageType.Stun1s,
                damageColorIndex = DamageColorIndex.Default, attackerFiltering = AttackerFiltering.NeverHitSelf
            }.Fire();
            for (int k = 0; k < result.hitCount; k++) Probe.Hit("fistShock");
        }
    }

    public sealed class CombatRoll : BaseSkillState
    {
        SkillsRow row; Vector3 dir; float duration, speed;
        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get("DODGE");
            duration = row.Interval;
            speed = row.Range / duration;
            dir = inputBank && inputBank.moveVector.sqrMagnitude > 0.01f ? inputBank.moveVector.normalized : characterDirection ? characterDirection.forward : transform.forward;
            dir.y = 0; dir.Normalize();
            if (characterDirection) characterDirection.forward = dir;
            var vis = TitusVisual.Of(characterBody);
            if (vis) vis.PlayFull(row.Clip, row.ClipSpeed, row);
            Row.Sfx(row.Sound, characterBody);
            Row.Voice(row.Voice, characterBody);
            if (NetworkServer.active) characterBody.AddTimedBuff(RoR2Content.Buffs.HiddenInvincibility, duration + 0.05f);
            Legion.OnRoll(characterBody);
            Probe.Hit("roll");
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor && isAuthority)
            {
                float k = Mathf.Lerp(1.15f, 0.6f, fixedAge / duration);
                characterMotor.rootMotion += dir * speed * k * Time.fixedDeltaTime;
                characterMotor.velocity.x = 0; characterMotor.velocity.z = 0;
            }
            if (characterDirection) characterDirection.forward = dir;
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Frozen;
    }

    /// <summary>
    /// Execution: grab the nearest enemy in front and finish it with the melee weapon the secondary has picked. Each weapon has its
    /// own SM2 finishers (sheets/executions.json): against a Termagant, Hormagaunt or Tyranid Warrior being executed, SM2's paired
    /// finisher plays, the victim's half of it on the Tyranid, drawn onto Titus; anything else takes the weapon's heavy strike.
    /// </summary>
    public sealed class Execution : BaseSkillState
    {
        SkillsRow row; ExecutionsRow ex; float duration, impact; bool struck, paired; HurtBox target; bool execute;
        public static int Kills, Strikes;
        public static string Last = ""; // test runs: what the last use found
        public static HealthComponent LastTarget; // test runs: who the last use grabbed
        public static string LastClip = "", LastVictimClip = "", LastWeapon = "";   // test runs: the finisher the last use played

        static readonly string[] MeleeIds = { "KNIFE", "THUNDER_HAMMER", "POWER_SWORD", "POWER_FIST", "CHAINSWORD" };
        /// <summary>The melee weapon the body's secondary has picked (the chainsword if none of them).</summary>
        public static string WeaponOf(CharacterBody b)
        {
            var sec = b && b.skillLocator ? b.skillLocator.secondary : null;
            if (sec)
                foreach (var id in MeleeIds)
                    if (Content.SkillDefs.TryGetValue(id, out var d) && sec.skillDef == d) return id;
            return "CHAINSWORD";
        }

        /// <summary>The finisher for a weapon against a victim kind ("ANY": the weapon's heavy strike).</summary>
        public static ExecutionsRow Pick(string weapon, string victim) =>
            Sheets.Executions.FirstOrDefault(e => e.Weapon == weapon && e.Victim == victim)
            ?? Sheets.Executions.FirstOrDefault(e => e.Weapon == weapon && e.Victim == "ANY")
            ?? Sheets.Executions[0];

        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get("EXECUTION");
            var aim = GetAimRay();
            Vector3 origin = characterBody.corePosition, flat = aim.direction; flat.y = 0;
            if (flat.sqrMagnitude < 1e-4f) flat = characterDirection ? characterDirection.forward : transform.forward;
            flat.Normalize();
            // in sight where he aims; else in sight on the level ahead (aim pitched up or down); else anything within arm's reach in front,
            // so a bump in the ground between him and a wounded enemy never makes the grab whiff
            target = Find(origin, aim.direction, row.Range, 80f, true) ?? Find(origin, flat, row.Range, 80f, true) ?? Find(origin, flat, row.Range * 0.6f, 100f, false);
            var hc = target ? target.healthComponent : null;
            execute = hc && !hc.body.isBoss && !hc.body.isChampion && hc.combinedHealthFraction <= 0.5f;
            var tv = hc ? TyranidVisual.Of(hc.body) : null;
            string weapon = WeaponOf(characterBody);
            ex = Pick(weapon, execute && tv ? tv.RowId : "ANY");
            paired = execute && tv && ex.Victim != "ANY";
            float speed = Mathf.Max(0.1f, ex.Speed);
            duration = ex.End / speed;
            impact = Mathf.Min(ex.Strike / speed, duration - 0.05f);
            LastWeapon = weapon; LastClip = ex.Clip; LastVictimClip = paired ? ex.VictimClip : "none";
            var vis = TitusVisual.Of(characterBody);
            if (vis)
            {
                vis.Player.Play(ex.Clip, false, speed, ex.FadeIn, ex.FadeOut, endAt: ex.End);
                float shown = duration + ex.FadeOut * 0.6f;
                vis.ShowMelee(weapon, shown);
            }
            if (!target)
            {
                var near = Find(origin, flat, 20f, 180f, false);
                Last = near ? $"no target within {row.Range} m (nearest enemy {Vector3.Distance(near.transform.position, origin):0.0} m, {Vector3.Angle(flat, near.transform.position - origin):0} deg off)" : $"no target within {row.Range} m (no enemy within 20 m)";
            }
            if (target)
            {
                LastTarget = hc;
                Last = $"target {hc.body.name} {Vector3.Distance(hc.transform.position, transform.position):0.0} m, health {hc.combinedHealthFraction:0.00}, execute {execute}, {weapon.ToLower()} finisher {ex.Id}";
                Vector3 to = hc.transform.position - transform.position; to.y = 0;
                if (to.sqrMagnitude > 0.01f && characterDirection) characterDirection.forward = to.normalized;
                if (NetworkServer.active)
                {
                    characterBody.AddTimedBuff(RoR2Content.Buffs.HiddenInvincibility, duration);
                    var ssoh = hc.GetComponent<SetStateOnHurt>();
                    if (ssoh && ssoh.canBeStunned) ssoh.SetStun(duration);
                }
                if (paired) tv.PlayVictim(ex.VictimClip, speed, vis ? vis.transform : null, duration);
                Row.Sfx(row.Sound, characterBody);
                Row.Voice(row.Voice, characterBody);
            }
        }

        HurtBox Find(Vector3 origin, Vector3 dir, float range, float angle, bool los)
        {
            var search = new BullseyeSearch
            {
                searchOrigin = origin, searchDirection = dir, maxDistanceFilter = range, maxAngleFilter = angle,
                teamMaskFilter = TeamMask.GetEnemyTeams(GetTeam()), sortMode = BullseyeSearch.SortMode.Distance, filterByLoS = los
            };
            search.RefreshCandidates();
            return search.GetResults().FirstOrDefault(h => h && h.healthComponent && h.healthComponent.alive);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor) characterMotor.moveDirection = Vector3.zero;
            if (!struck && fixedAge >= impact) { struck = true; Visceral(); Strike(); }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        /// <summary>
        /// The killing blow lands (every machine, visual only): both halves of the finisher hold together on it (a paired
        /// victim's clip shares Titus's timeline, so it holds by the same amount and the blade stays in it), the blow drives
        /// through his body, and the ground jolts under it.
        /// </summary>
        void Visceral()
        {
            if (!target) return;
            const float Hold = 0.16f, Rate = 0.04f;
            var vis = TitusVisual.Of(characterBody);
            if (vis && vis.Player) vis.Player.HitStop(Hold, Rate);
            if (paired) { var tv = target.healthComponent ? TyranidVisual.Of(target.healthComponent.body) : null; if (tv && tv.Player) tv.Player.HitStop(Hold, Rate); }
            Footwork.Of(characterBody)?.Impact(execute ? 1.3f : 0.9f);
            Footwork.Shake(target.transform.position, execute ? 0.9f : 0.5f, 15f, 0.25f);
        }

        void Strike()
        {
            if (!NetworkServer.active || !target || !target.healthComponent || !target.healthComponent.alive) { Last += ", target gone at impact"; return; }
            var hc = target.healthComponent;
            var di = new DamageInfo
            {
                attacker = gameObject, inflictor = gameObject, position = target.transform.position, crit = RollCrit(),
                procCoefficient = row.ProcCoefficient, damageColorIndex = DamageColorIndex.Default,
                // a paired finisher's victim stays where the clip holds it (pushed, it would slide off Titus's blade)
                force = paired ? Vector3.zero : (target.transform.position - transform.position).normalized * 800f,
                damage = execute ? hc.fullCombinedHealth * 4f + row.Damage * damageStat : row.Damage * damageStat,
                damageType = execute ? (DamageType.BypassArmor | DamageType.BypassBlock | DamageType.BypassOneShotProtection) : DamageType.Stun1s
            };
            hc.TakeDamage(di);
            GlobalEventManager.instance.OnHitEnemy(di, hc.gameObject);
            GlobalEventManager.instance.OnHitAll(di, hc.gameObject);
            Strikes++;
            if (execute)
            {
                Kills++;
                healthComponent.AddBarrier(healthComponent.fullCombinedHealth * row.Barrier * Legion.BarrierMul(characterBody));
            }
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Frozen;
    }

    /// <summary>Server-side melee: every enemy hurtbox in a forward cone, one hit per body.</summary>
    public static class Melee
    {
        public static int Hit(CharacterBody attacker, Vector3 origin, Vector3 forward, float range, float halfAngle, float damage, float proc, bool crit, DamageTypeCombo type, float force)
        {
            forward.y = 0; forward.Normalize();
            var seen = new HashSet<HealthComponent>();
            int n = 0;
            var team = attacker.teamComponent ? attacker.teamComponent.teamIndex : TeamIndex.Player;
            foreach (var col in Physics.OverlapSphere(origin, range, LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Collide))
            {
                var hb = col.GetComponent<HurtBox>();
                if (!hb || !hb.healthComponent || !hb.healthComponent.alive || hb.healthComponent == attacker.healthComponent) continue;
                if (!FriendlyFireManager.ShouldDirectHitProceed(hb.healthComponent, team)) continue;
                // the nearest point of the box: a Carnifex's middle is metres behind the leg in front of him
                Vector3 to = col.ClosestPoint(origin) - origin; to.y = 0;
                if (to.sqrMagnitude > 0.25f && Vector3.Angle(forward, to) > halfAngle) continue;
                if (!seen.Add(hb.healthComponent)) continue;
                var di = new DamageInfo
                {
                    attacker = attacker.gameObject, inflictor = attacker.gameObject, position = hb.transform.position, crit = crit,
                    procCoefficient = proc, damage = damage * Legion.MeleeMul(attacker), damageType = type, force = forward * force, damageColorIndex = DamageColorIndex.Default
                };
                float before = hb.healthComponent.combinedHealth;
                hb.healthComponent.TakeDamage(di);
                Legion.AfterMelee(attacker, Mathf.Max(0f, before - hb.healthComponent.combinedHealth));
                GlobalEventManager.instance.OnHitEnemy(di, hb.healthComponent.gameObject);
                GlobalEventManager.instance.OnHitAll(di, hb.healthComponent.gameObject);
                n++;
            }
            if (n > 0) EffectManager.SimpleImpactEffect(EntityStates.Commando.CommandoWeapon.FirePistol2.hitEffectPrefab, origin + forward * 1.5f, -forward, true);   // (server-side: sent to every player)
            return n;
        }
    }

    /// <summary>A Tyranid's death: the Space Marine 2 death clip plays (TyranidVisual) and the body stays, instead of the base monster's own end.</summary>
    public class TyranidDeath : GenericCharacterDeath
    {
        protected override void PlayDeathAnimation(float crossfadeDuration = 0.1f) { }
        protected override void PlayDeathSound() { }
        float length = 1f;
        public override void OnEnter()
        {
            base.OnEnter();
            var vis = TyranidVisual.Of(characterBody);
            if (vis) length = Mathf.Clamp(vis.DeathLength, 0.8f, 5f);
            var dv = Dow2EnemyVisual.Of(characterBody);
            if (dv) length = Mathf.Clamp(dv.DeathLength, 0.8f, 5f);
        }
        // the body stays until the death has played out: a game set to keep no corpses (corpses_max 0) clears the model with it
        protected override bool shouldAutoDestroy => fixedAge > length;
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            // a flyer never comes to rest on its own
            if (NetworkServer.active && !characterMotor && fixedAge > length) DestroyBodyAsapServer();
        }
    }
}
