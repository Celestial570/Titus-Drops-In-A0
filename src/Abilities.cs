using System.Linq;
using EntityStates;
using RoR2;
using RoR2.Projectile;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace TitusDropsIn.States
{
    /// <summary>Shared pieces of Titus's Space Marine 2 abilities: effects, the clip chain, his jump pack's jets.</summary>
    static class Ability
    {
        static bool loaded;
        public static GameObject DashJets, SlamFx, BlastFx, Hit;
        public static void Load()
        {
            if (loaded) return; loaded = true;
            GameObject L(params string[] keys)
            {
                foreach (var a in keys) { try { var g = Addressables.LoadAssetAsync<GameObject>(a).WaitForCompletion(); if (g) return g; } catch { } }
                return null;
            }
            // the game's own effects as its skills already hold them (the catalog's file paths are not the keys it loads by)
            DashJets = EntityStates.Commando.DodgeState.jetEffect ?? L("RoR2/Base/Commando/CommandoDashJets.prefab");
            SlamFx = L("RoR2/Base/Loader/LoaderGroundSlam.prefab", "RoR2/Base/BeetleGuard/BeetleGuardGroundSlam.prefab");
            BlastFx = L("RoR2/Base/Toolbot/OmniExplosionVFXToolbotQuick.prefab", "RoR2/Base/Common/VFX/OmniExplosionVFXQuick.prefab");
            Hit = EntityStates.Commando.CommandoWeapon.FirePistol2.hitEffectPrefab ?? L("RoR2/Base/Commando/HitsparkCommando.prefab");
            Plugin.Log.LogInfo($"ability effects: jets {(bool)DashJets}, slam {(bool)SlamFx}, blast {(bool)BlastFx}");
        }

        /// <summary>Flame from both of his backpack's big jets (SM2's jet_big_l / jet_big_r nodes) for a while.</summary>
        public static void Jets(TitusVisual vis, float seconds)
        {
            Load();
            if (!vis || !DashJets) return;
            foreach (var n in new[] { "jet_big_l", "jet_big_r" })
            {
                var t = TitusVisual.FindDeep(vis.transform, n);
                if (!t) continue;
                var fx = Object.Instantiate(DashJets, t);
                fx.transform.localPosition = Vector3.zero;
                // the nozzles point down and back: the flame along the body's down
                fx.transform.rotation = Quaternion.LookRotation(-vis.transform.up, vis.transform.forward);
                Object.Destroy(fx, seconds);
            }
            Probe.Hit("jets");
        }

        /// <summary>
        /// A blast that does not hurt the user. Fired on the server, or with authority on the machine that steers the user (a state
        /// whose blow is decided only there: a client's BlastAttack reports its hits to the server itself). Never both for one blow.
        /// </summary>
        public static int Blast(CharacterBody by, Vector3 at, float radius, float damage, DamageTypeCombo type, float force, bool crit, bool authority = false)
        {
            if (!by || (authority ? !by.hasEffectiveAuthority : !NetworkServer.active)) return 0;
            var r = new BlastAttack
            {
                attacker = by.gameObject, inflictor = by.gameObject, teamIndex = by.teamComponent.teamIndex, position = at, radius = radius,
                baseDamage = damage, baseForce = force, bonusForce = Vector3.up * force * 0.6f, procCoefficient = 1f, crit = crit,
                falloffModel = BlastAttack.FalloffModel.SweetSpot, attackerFiltering = AttackerFiltering.NeverHitSelf, damageType = type,
            }.Fire();
            return r.hitCount;
        }
    }

    /// <summary>
    /// Jump Pack Dash: a jet burst in the direction he steers (ahead if none), SM2's own dash for that way relative to where he faces
    /// (he keeps aiming: a strafe dash, as in SM2). A low arc over the ground; untouchable in the air.
    /// </summary>
    public sealed class JumpPackDash : BaseSkillState
    {
        SkillsRow row; Vector3 dir; float duration, speed;
        public static string LastClip = ""; public static Vector3 LastFrom;
        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get("JUMP_PACK");
            duration = row.Interval; speed = row.Range / duration;
            Vector3 face = characterDirection ? characterDirection.forward : transform.forward; face.y = 0; face.Normalize();
            dir = inputBank && inputBank.moveVector.sqrMagnitude > 0.01f ? inputBank.moveVector : face; dir.y = 0; dir.Normalize();
            float a = Vector3.SignedAngle(face, dir, Vector3.up);
            var clips = Row.List(row.Clip);   // ahead, back, left, right
            int pick = Mathf.Abs(a) <= 45f ? 0 : Mathf.Abs(a) >= 135f ? 1 : a < 0f ? 2 : 3;
            LastClip = clips[Mathf.Min(pick, clips.Length - 1)]; LastFrom = transform.position;
            var vis = TitusVisual.Of(characterBody);
            if (vis) { vis.PlayFull(LastClip, row.ClipSpeed, row); Ability.Jets(vis, duration + 0.15f); }
            Row.Sfx(row.Sound, characterBody);
            if (characterMotor) { characterMotor.Motor.ForceUnground(); characterMotor.velocity = dir * speed + Vector3.up * 7.5f; }
            if (NetworkServer.active) characterBody.AddTimedBuff(RoR2Content.Buffs.HiddenInvincibility, duration);
            Probe.Hit("jumpPackDash");
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor && isAuthority && fixedAge < duration)
            {
                // the burst holds its speed, then eases as the jets cut out (no stop dead on landing)
                float k = Mathf.Lerp(1f, 0.45f, fixedAge / duration);
                var v = characterMotor.velocity; float vy = v.y;
                characterMotor.velocity = dir * speed * k; characterMotor.velocity.y = vy;
            }
            if (fixedAge >= duration && isAuthority) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>
    /// Grapnel Launcher: the hook flies from his left hand to where he aims (a wall, the ground or an enemy) and reels him in through
    /// SM2's own launch, flight and landing. Reeled to an enemy, he lands with a kick that staggers it.
    /// </summary>
    public sealed class GrapnelLauncher : BaseSkillState
    {
        SkillsRow row; Vector3 point; HurtBox target; bool hooked, fired, landed, struck; float flyAt, landAt, end; LineRenderer rope;
        public static int Pulls; public static float LastPull; public static string LastHit = "";
        Vector3 start;
        public override void OnEnter()
        {
            base.OnEnter();
            row = Row.Get("GRAPNEL");
            start = transform.position;
            var aim = GetAimRay();
            // an enemy along the aim first, else the world
            var hb = new BullseyeSearch { searchOrigin = aim.origin, searchDirection = aim.direction, maxDistanceFilter = row.Range, maxAngleFilter = 10f,
                teamMaskFilter = TeamMask.GetEnemyTeams(GetTeam()), sortMode = BullseyeSearch.SortMode.Angle, filterByLoS = true };
            hb.RefreshCandidates();
            target = hb.GetResults().FirstOrDefault(h => h && h.healthComponent && h.healthComponent.alive);
            if (!target && Physics.Raycast(aim, out var eh, row.Range, LayerIndex.world.mask | LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Collide))
            {
                // the aim stops on an enemy's body, or on the ground right beside one: that enemy
                var hurt = eh.collider ? eh.collider.GetComponent<HurtBox>() : null;
                if (hurt && hurt.healthComponent && hurt.healthComponent.alive && hurt.healthComponent.body && hurt.healthComponent.body.teamComponent.teamIndex != GetTeam()) target = hurt;
                else
                {
                    var near = new BullseyeSearch { searchOrigin = eh.point, maxDistanceFilter = 3f, teamMaskFilter = TeamMask.GetEnemyTeams(GetTeam()), sortMode = BullseyeSearch.SortMode.Distance };
                    near.RefreshCandidates();
                    target = near.GetResults().FirstOrDefault(h => h && h.healthComponent && h.healthComponent.alive);
                }
            }
            if (target) { point = target.transform.position; hooked = true; LastHit = target.healthComponent.body.name; }
            else if (Physics.Raycast(aim, out var hit, row.Range, LayerIndex.world.mask, QueryTriggerInteraction.Ignore)) { point = hit.point; hooked = true; LastHit = "world"; }
            else { point = aim.GetPoint(row.Range); LastHit = "nothing"; }
            var clips = Row.List(row.Clip);
            var vis = TitusVisual.Of(characterBody);
            if (vis) { vis.PlayFull(clips[0], row.ClipSpeed, row, 0); vis.ShowGadget(Content.GrapnelTemplate, "SM2Grapnel", 3f); }
            Row.Sfx(Row.List(row.Sound)[0], characterBody);
            flyAt = TitusVisual.ClipTime(row.ClipStrike, 0) / Mathf.Max(0.1f, row.ClipSpeed);
            end = flyAt + row.Interval + 0.9f;
            Vector3 to = point - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.01f && characterDirection) characterDirection.forward = to.normalized;
        }

        Transform Hand() { var vis = TitusVisual.Of(characterBody); var t = vis ? TitusVisual.FindDeep(vis.transform, "HANDL") : null; return t ? t : transform; }

        public override void Update()
        {
            base.Update();
            if (!fired) return;
            if (!rope)
            {
                rope = new GameObject("GrapnelRope").AddComponent<LineRenderer>();
                rope.widthMultiplier = 0.04f; rope.positionCount = 2;
                var sh = Shader.Find("Sprites/Default"); if (sh) rope.material = new Material(sh);
                rope.startColor = rope.endColor = new Color(0.25f, 0.25f, 0.27f);
            }
            if (target && target.healthComponent && target.healthComponent.alive) point = target.transform.position;
            rope.enabled = !landed;
            rope.SetPosition(0, Hand().position); rope.SetPosition(1, point);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            var vis = TitusVisual.Of(characterBody);
            var clips = Row.List(row.Clip); var sounds = Row.List(row.Sound);
            if (!fired && fixedAge >= flyAt)
            {
                fired = true;
                if (!hooked) { if (isAuthority) { activatorSkillSlot.rechargeStopwatch = activatorSkillSlot.baseRechargeInterval * 0.75f; outer.SetNextStateToMain(); } return; }
                // a one-shot flight pose held at its end (looped, it snapped from its last frame to its first: a 1.2 m head jump)
                if (vis) vis.Player.Play(clips[1], false, 1f, 0.15f, 0.2f, hold: true);
                Row.Sfx(sounds.Length > 1 ? sounds[1] : sounds[0], characterBody);
                if (characterMotor) characterMotor.Motor.ForceUnground();
                Pulls++;
            }
            if (fired && !landed && characterMotor)   // (every machine sees him arrive; only the one that steers him moves him)
            {
                Vector3 to = point - characterBody.footPosition; float dist = to.magnitude;
                // reeled in hard, slowing into the last metres (no snap onto the point)
                float v = Mathf.Lerp(18f, 42f, Mathf.Clamp01(dist / 20f));
                if (isAuthority) characterMotor.velocity = to.normalized * Mathf.Min(v, dist / Time.fixedDeltaTime);
                if (dist < (target ? 2.6f : 1.6f) || fixedAge > flyAt + row.Interval) Land(vis, clips, sounds);
            }
            if (landed && !struck && target && fixedAge >= landAt + 0.12f) Kick();
            if (landed && fixedAge >= landAt + TitusVisual.ClipTime(row.ClipEnd, 2) / Mathf.Max(0.1f, row.ClipSpeed) && isAuthority) outer.SetNextStateToMain();
            if (fixedAge > end + 1.5f && isAuthority) outer.SetNextStateToMain();
        }

        void Land(TitusVisual vis, string[] clips, string[] sounds)
        {
            landed = true; landAt = fixedAge;
            LastPull = Vector3.Distance(start, transform.position);
            if (characterMotor && isAuthority) characterMotor.velocity *= 0.25f;
            if (vis) vis.PlayFull(clips[2], row.ClipSpeed, row, 2);
            Footwork.Of(characterBody)?.Impact(1.1f);     // half a ton of armour arriving
            Row.Sfx(sounds.Length > 2 ? sounds[2] : sounds[0], characterBody);
        }

        void Kick()
        {
            struck = true;
            if (!isAuthority || !target || !target.healthComponent || !target.healthComponent.alive) return;   // (one machine deals the kick: the one that steers him)
            if (!NetworkServer.active)
            {
                // a client's own Titus: the kick goes out from here as a small blast on the target, which the game reports to the server
                new BlastAttack
                {
                    attacker = gameObject, inflictor = gameObject, teamIndex = GetTeam(), position = target.transform.position, radius = 1.2f,
                    baseDamage = row.Damage * damageStat, baseForce = 1500f, procCoefficient = 1f, crit = RollCrit(), damageType = DamageType.Stun1s,
                    falloffModel = BlastAttack.FalloffModel.None, attackerFiltering = AttackerFiltering.NeverHitSelf, damageColorIndex = DamageColorIndex.Default
                }.Fire();
                if (Ability.Hit) EffectManager.SimpleImpactEffect(Ability.Hit, target.transform.position, -characterDirection.forward, true);
                Probe.Hit("grapnelKick");
                return;
            }
            var hc = target.healthComponent;
            var di = new DamageInfo { attacker = gameObject, inflictor = gameObject, position = target.transform.position, crit = RollCrit(), procCoefficient = 1f,
                damage = row.Damage * damageStat, damageType = DamageType.Stun1s, force = characterDirection.forward * 1500f, damageColorIndex = DamageColorIndex.Default };
            hc.TakeDamage(di);
            GlobalEventManager.instance.OnHitEnemy(di, hc.gameObject); GlobalEventManager.instance.OnHitAll(di, hc.gameObject);
            if (Ability.Hit) EffectManager.SimpleImpactEffect(Ability.Hit, target.transform.position, -characterDirection.forward, true);
            Probe.Hit("grapnelKick");
        }

        public override void OnExit() { if (rope) Object.Destroy(rope.gameObject); base.OnExit(); }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    /// <summary>
    /// Jump Pack Slam: the jets lift him up and toward where he aims, he hangs at the top, then drives down with his melee weapon
    /// in SM2's ground pound and the landing shakes the ground: everything near is hurt, stunned and thrown.
    /// </summary>
    public sealed class JumpPackSlam : BaseSkillState
    {
        SkillsRow row; Vector3 dest; int phase; float phaseAt; bool landedHit, striking;
        public static int Slams, LastHits; public static float LastAir;
        public override void OnEnter()
        {
            base.OnEnter();
            Ability.Load();
            row = Row.Get("JUMP_SLAM");
            var aim = GetAimRay();
            dest = Physics.Raycast(aim, out var hit, row.Range, LayerIndex.world.mask, QueryTriggerInteraction.Ignore) ? hit.point : aim.GetPoint(row.Range * 0.6f);
            Vector3 flat = dest - transform.position; flat.y = 0f;
            if (flat.magnitude > row.Range) dest = transform.position + flat.normalized * row.Range;
            if (flat.sqrMagnitude > 0.01f && characterDirection) characterDirection.forward = flat.normalized;
            var vis = TitusVisual.Of(characterBody);
            var clips = Row.List(row.Clip);
            if (vis)
            {
                vis.PlayFull(clips[0], row.ClipSpeed, row, 0);
                Ability.Jets(vis, row.Interval + 0.25f);
                string w = Execution.WeaponOf(characterBody);
                float shown = 3f;
                vis.ShowMelee(w, shown);
            }
            Row.Sfx(Row.List(row.Sound)[0], characterBody);
            Row.Voice(row.Voice, characterBody);
            if (characterMotor && isAuthority) { characterMotor.Motor.ForceUnground(); characterMotor.velocity = flat.normalized * Mathf.Min(flat.magnitude, row.Range) * 0.6f / row.Interval + Vector3.up * 16f; }
            if (NetworkServer.active) characterBody.AddTimedBuff(RoR2Content.Buffs.HiddenInvincibility, row.Interval + 1.2f);
            phaseAt = 0f;
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            var vis = TitusVisual.Of(characterBody);
            var clips = Row.List(row.Clip);
            if (!characterMotor) { if (fixedAge > 4f && isAuthority) outer.SetNextStateToMain(); return; }
            // every machine follows the phases (his clips, sounds and the ground's shake); only the one that steers him moves him and hurts
            switch (phase)
            {
                case 0:   // up and on toward the spot
                    if (fixedAge >= row.Interval)
                    {
                        phase = 1; phaseAt = fixedAge;
                        if (vis) vis.Player.Play(clips[1], false, 1f, 0.15f, 0.15f, loop: true);
                    }
                    break;
                case 1:   // a beat at the top, then straight down onto the spot
                    {
                        Vector3 to = dest - characterBody.footPosition; Vector3 flat = to; flat.y = 0f;
                        // on toward the spot, holding height (climbing where the ground rises to it), and down only once over it: a
                        // pack up a slope had him dive at once and hit the slope 10 m short
                        bool over = flat.magnitude < 2.5f || fixedAge - phaseAt > 1.1f;
                        float vy = fixedAge - phaseAt < 0.12f ? 0f : over ? -34f : Mathf.Clamp((to.y + 2f) * 4f, 0f, 14f);
                        if (isAuthority) characterMotor.velocity = flat.normalized * Mathf.Min(flat.magnitude / 0.25f, 22f) + Vector3.up * vy;
                        // the strike starts as he comes down near the ground, so it is blended in the air and the blow lands on touchdown
                        // (started on landing, it snapped in: 3,400 deg/s at the knees)
                        if (!striking && over && fixedAge - phaseAt > 0.12f && Physics.Raycast(characterBody.footPosition + Vector3.up * 0.2f, Vector3.down, out var gh, 40f, LayerIndex.world.mask)
                            && gh.distance - 0.2f < Mathf.Max(1.2f, -vy * 0.16f))
                        {
                            striking = true;
                            if (vis) vis.Player.Play(clips[2], false, row.ClipSpeed, 0.14f, row.ClipFadeOut, startTime: TitusVisual.ClipTime(row.ClipStrike, 2), endAt: TitusVisual.ClipTime(row.ClipEnd, 2));
                        }
                        if ((characterMotor.isGrounded && fixedAge - phaseAt > 0.15f && over) || fixedAge - phaseAt > 2.2f) Slam(vis, clips);
                    }
                    break;
                case 2:   // the landing plays out where he hit
                    if (!isAuthority) break;
                    characterMotor.velocity = new Vector3(0f, Mathf.Min(0f, characterMotor.velocity.y), 0f);
                    if (fixedAge - phaseAt >= TitusVisual.ClipTime(row.ClipEnd, 2) / Mathf.Max(0.1f, row.ClipSpeed)) outer.SetNextStateToMain();
                    break;
            }
            if (fixedAge > 6f && isAuthority) outer.SetNextStateToMain();
        }

        void Slam(TitusVisual vis, string[] clips)
        {
            phase = 2; phaseAt = fixedAge; LastAir = fixedAge;
            // (the strike clip, if he came down too fast for it to start in the air)
            if (vis && !striking) vis.Player.Play(clips[2], false, row.ClipSpeed, 0.12f, row.ClipFadeOut, startTime: TitusVisual.ClipTime(row.ClipStrike, 2), endAt: TitusVisual.ClipTime(row.ClipEnd, 2));
            var sounds = Row.List(row.Sound);
            Row.Sfx(sounds.Length > 1 ? sounds[1] : sounds[0], characterBody);
            Vector3 at = characterBody.footPosition;
            // the slam lands with his whole weight: the strike holds on impact, the body drives down through it, the ground shakes
            if (vis) vis.Player.HitStop(0.12f, 0.06f);
            Footwork.Of(characterBody)?.Impact(1.6f);
            Footwork.Shake(at, 1.2f, 25f, 0.4f);
            if (Ability.SlamFx) EffectManager.SpawnEffect(Ability.SlamFx, new EffectData { origin = at, scale = row.ShockRadius }, false);
            // (the blow is dealt where he is steered: a client's slam did no damage when this was a server blast)
            LastHits = Ability.Blast(characterBody, at, row.ShockRadius, row.Damage * damageStat, DamageType.Stun1s, 1800f, RollCrit(), authority: true);
            Slams++; landedHit = true;
        }

        public override void OnExit()
        {
            if (!landedHit && characterMotor && isAuthority) characterMotor.velocity = Vector3.zero;
            base.OnExit();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.Frozen;
    }

    /// <summary>
    /// Seismic Stomp: SM2's own stomp (a marine raising a boot and driving it down), the shockwave going out the moment the boot lands:
    /// damage, a stun and a shove away for everything near. He stands his ground while it plays.
    /// </summary>
    public sealed class GroundStomp : BaseSkillState
    {
        SkillsRow row; float strikeAt, duration; bool struck;
        public static int Stomps, LastHits;
        public override void OnEnter()
        {
            base.OnEnter();
            Ability.Load();
            row = Row.Get("STOMP");
            float start = row.Interval, speed = Mathf.Max(0.1f, row.ClipSpeed);
            strikeAt = (TitusVisual.ClipTime(row.ClipStrike, 0) - start) / speed;
            duration = (TitusVisual.ClipTime(row.ClipEnd, 0) - start) / speed;
            var vis = TitusVisual.Of(characterBody);
            if (vis) vis.Player.Play(Row.List(row.Clip)[0], false, speed, row.ClipFadeIn, row.ClipFadeOut, startTime: start, endAt: TitusVisual.ClipTime(row.ClipEnd, 0));
            Row.Voice(row.Voice, characterBody);
        }

        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (characterMotor && characterMotor.isGrounded) characterMotor.velocity = new Vector3(0f, characterMotor.velocity.y, 0f);
            if (inputBank) inputBank.moveVector = Vector3.zero;
            if (!struck && fixedAge >= strikeAt)
            {
                struck = true; Stomps++;
                // the boot that came down: SM2's right foot, else in front of him
                var vis = TitusVisual.Of(characterBody);
                var foot = vis ? TitusVisual.FindDeep(vis.transform, "FOOT2R") : null;
                Vector3 at = foot ? foot.position : characterBody.footPosition + characterDirection.forward * 0.6f;
                if (Physics.Raycast(at + Vector3.up, Vector3.down, out var g, 3f, LayerIndex.world.mask)) at = g.point;
                Row.Sfx(Row.List(row.Sound)[0], characterBody);
                // (every machine runs the stomp: each draws its own effect; sent on, it showed two and three times over)
                if (Ability.SlamFx) EffectManager.SpawnEffect(Ability.SlamFx, new EffectData { origin = at, scale = row.ShockRadius }, false);
                LastHits = Ability.Blast(characterBody, at, row.ShockRadius, row.Damage * damageStat, DamageType.Stun1s, 2400f, RollCrit());
                Probe.Hit("stomp");
            }
            if (isAuthority && fixedAge >= duration) outer.SetNextStateToMain();
        }

        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }
}
