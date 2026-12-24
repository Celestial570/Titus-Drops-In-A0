using System.Collections.Generic;
using System.Linq;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Titus's SM2 model on the survivor: SM2 clips follow movement and skills; rifle or chainsword in his hand.</summary>
    public sealed class TitusVisual : MonoBehaviour
    {
        public bool IsDisplay;
        /// <summary>A squad member (Gadriel, Chairon) wearing Titus's clips and weapons: left out of Titus's own test measurements.</summary>
        public bool IsAlly;
        /// <summary>An ally who fights with the melee weapon alone (the Victrix Guard): SM2's shield stance, no gun ever drawn.</summary>
        public bool MeleeOnly;
        bool Probed => !IsDisplay && !IsAlly;
        /// <summary>Frames in which a clip moved this model's arm (test mode, per model).</summary>
        public int Frames;
        public ClipPlayer Player;
        public CharacterBody Body;
        public Dictionary<string, Transform> Nodes;
        GameObject rifle, sword, knife, pistol, hammer, power, heavyBolter, plasma, fist;
        public float SwordUntil, KnifeUntil, HammerUntil, PowerUntil, FistUntil;
        /// <summary>The Heavy Bolt Pistol is the primary: SM2's pistol-and-melee stance (pistol in the left hand, melee weapon in the right).</summary>
        public bool PistolStance;
        /// <summary>The clip set playing: "rifle", "pistol", "heavy" (Heavy Bolter), "plasma" (Heavy Plasma Incinerator) or "shield" (melee-only allies).</summary>
        public string Stance { get; private set; } = "";
        public static int StanceSwitches;   // test mode
        public float AimUntil;              // the rifle stays shouldered until then (set by each burst)
        public static bool TestReloadPress; // test mode: a press of the reload key
        float moveAngle;
        public int ComboStep; public float ComboTime = -99f;   // chainsword combo: last slash played and when its swing ended
        public int KnifeStep; public float KnifeTime = -99f;   // the combat knife's combo, kept apart
        public int HammerStep; public float HammerTime = -99f; // and the thunder hammer's
        public int PowerStep; public float PowerTime = -99f;   // and the power sword's
        public int FistStep; public float FistTime = -99f;     // and the power fist's
        public static int Animated;          // frames in which a clip moved a bone (test mode)
        Transform probe; Quaternion probeLast; Vector3 lastPos; float speed;

        void Awake()
        {
            Nodes = new Dictionary<string, Transform>();
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != transform && !Nodes.ContainsKey(t.name)) Nodes[t.name] = t;
            Player = gameObject.AddComponent<ClipPlayer>();
            Player.LoopDriftFix = true;   // the marines' loops only: the Tyranids' own drift is measured and matched by their stride
            Player.Init(Nodes);
            var sv = Sheets.Survivor[0];
            if (!string.IsNullOrEmpty(sv.HeavyRunLeftClip)) Player.PinnedHips.Add(sv.HeavyRunLeftClip);   // its hips step 21 cm in one frame
            // the sheet's speeds keep his feet planted; at his 7 m/s run that is about 1.7x the clip's pace
            Player.MaxRate = 2.1f; Player.SprintMaxRate = 1.9f;
            // SM2's hammer clips move GUN_R/GUN_L for its own weapon animation (the hammer floated up to 1.6 m off his hands, the
            // pistol jumped 29 cm into the palm): they leave both sockets where the stance holds them, and the grip slides instead
            Player.FixChannels(Sheets.Skills.Where(r => r.Id == "THUNDER_HAMMER").SelectMany(r => r.Clip.Split(','))
                .Concat(Sheets.Executions.Where(e => e.Weapon == "THUNDER_HAMMER").Select(e => e.Clip)), new[] { sv.WeaponSocket, sv.PistolSocket });
            // the other finishers keep the pistol (pistol stance) in the left hand's grip; their blades stay as SM2 turns them in the hand
            Player.FixChannels(Sheets.Executions.Where(e => e.Weapon != "THUNDER_HAMMER").Select(e => e.Clip), new[] { sv.PistolSocket });
            ApplyStance("rifle", false);
            Player.SteadyUpper = true;
            // the weapons are normally built into the prefab (AttachWeapons) so the game's skin and CharacterModel list them
            GameObject Find(string n) { var t = FindDeep(transform, n); return t ? t.gameObject : null; }
            if (!Find(RifleName) || !Find(SwordName) || !Find(KnifeName) || !Find(PistolName) || !Find(HammerName) || !Find(PowerSwordName)
                || !Find(HeavyBolterName) || !Find(PlasmaName) || !Find(PowerFistName)) AttachWeapons(transform);
            rifle = Find(RifleName); sword = Find(SwordName); knife = Find(KnifeName); pistol = Find(PistolName); hammer = Find(HammerName); power = Find(PowerSwordName);
            heavyBolter = Find(HeavyBolterName); plasma = Find(PlasmaName); fist = Find(PowerFistName);
            foreach (var w in new[] { sword, knife, pistol, hammer, power, heavyBolter, plasma, fist }) if (w) w.SetActive(false);
            SkinnedMeshRenderer[] Rs(GameObject w) => w ? w.GetComponentsInChildren<SkinnedMeshRenderer>(true) : new SkinnedMeshRenderer[0];
            rifleRenderers = Rs(rifle); swordRenderers = Rs(sword); knifeRenderers = Rs(knife); pistolRenderers = Rs(pistol); hammerRenderers = Rs(hammer); powerRenderers = Rs(power);
            heavyRenderers = Rs(heavyBolter); plasmaRenderers = Rs(plasma); fistRenderers = Rs(fist);
            weapons = new[] { rifle, sword, knife, pistol, hammer, power, heavyBolter, plasma, fist };
            weaponRenderers = new[] { rifleRenderers, swordRenderers, knifeRenderers, pistolRenderers, hammerRenderers, powerRenderers, heavyRenderers, plasmaRenderers, fistRenderers };
            own = GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => !IsWeapon(r.transform)).ToArray();
            Nodes.TryGetValue("ARM2R", out probe);
            legs = LegNames.Select(n => Nodes.TryGetValue(n, out var t) ? t : null).ToArray();
            Nodes.TryGetValue("Gun_pose", out gunPose);
            Nodes.TryGetValue("Right_hand_hold", out gripHold);
            Nodes.TryGetValue("HANDR", out handR);
            // the power fist is worn on the hand: on GUN_R every clip's own GUN_R moved it (the heavy idle holds GUN_R 86 cm off the
            // hand, so in the heavy stances the fist flew onto the hand from 70 cm and twisted 23 degrees on the wrist at every fade).
            // It goes on HANDR where SM2's first fist punch holds it, so no clip can move it off
            var punch = Clips.Get("tacticus_melee_attack_fist_light_slash_1_intercessor");
            if (fist && handR && punch != null && punch.ChannelIndex.TryGetValue(sv.WeaponSocket, out int gunCh))
            {
                Vector3 gp = Vector3.zero; Quaternion gq = Quaternion.identity;
                punch.Sample(gunCh, 0f, false, ref gp, ref gq, out bool hasGp, out bool hasGq);
                if (hasGp && hasGq) { fist.transform.SetParent(handR, false); fist.transform.localPosition = gp; fist.transform.localRotation = gq; }
                else Plugin.Log.LogWarning("power fist: the punch clip has no GUN_R pose; the fist stays on " + sv.WeaponSocket);
            }
            Nodes.TryGetValue("HANDL", out handL);
            Nodes.TryGetValue("HEAD", out head);
            rifleTip = rifle ? FindDeep(rifle.transform, sv.MuzzleNode) : null;
            heavyTip = heavyBolter ? FindDeep(heavyBolter.transform, sv.MuzzleNode) : null;
            plasmaTip = plasma ? FindDeep(plasma.transform, sv.MuzzleNode) : null;
            pistolTip = pistol ? FindDeep(pistol.transform, sv.PistolMuzzleNode) : null;
            // the way to the hammer's head (its "hammer" node), in the hammer's own space: the grip slides the other way down the haft
            var hammerHead = hammer ? FindDeep(hammer.transform, "hammer") : null;
            if (hammerHead && hammerHead != hammer.transform)
            {
                var dir = hammer.transform.InverseTransformPoint(hammerHead.position);
                if (dir.sqrMagnitude > 1e-6f) { hammerHeadDir = dir.normalized; HammerHeadFound = true; }
            }
            Player.AfterPose += PlaceRifle;
            // the weight of power armour: longer planted strides, footfalls, blows and recoil through the body (runs first after
            // each pose, so the rifle is placed from the hands where they end up)
            Footwork.Attach(gameObject, Player, Footwork.Marine);
        }

        /// <summary>
        /// The rifle's clip set, SM2's pistol-and-melee set (wpn0: the melee weapon in the right hand, the pistol in the left,
        /// raised in the left hand alone to aim), or SM2's shield set (melee-only allies: the storm shield raised in front, the
        /// sword out to the right). Every locomotion clip swaps at once, so the pose on screen fades into the new stance instead of
        /// snapping (blend).
        /// </summary>
        void ApplyStance(string stance, bool blend)
        {
            var sv = Sheets.Survivor[0];
            var p = Player;
            Stance = stance;
            PistolStance = stance == "pistol";
            if (stance == "pistol")
            {
                p.RunSpeedRef = sv.PistolRunSpeedRef; p.SprintSpeedRef = sv.PistolSprintSpeedRef; p.SprintPhase = sv.PistolSprintPhase;
                p.SetLocomotion(sv.PistolIdleClip, sv.PistolRunClip, sv.PistolSprintClip, sv.PistolAirClip);
                p.SetRunDirections(sv.PistolRunRightClip, sv.PistolRunBackClip, sv.PistolRunLeftClip, sv.PistolRunRightSpeedRef, sv.PistolRunBackSpeedRef, sv.PistolRunLeftSpeedRef);
                p.SetAim(sv.PistolAimClip);
                p.DirPhase[0] = 0f;
                for (int k = 0; k < 3; k++) p.DirPhase[k + 1] = ClipTime(sv.PistolDirPhase, k);
            }
            else if (stance == "shield")
            {
                // (its runs are the pistol stance's stride: the same speeds and phases, scaled by each clip's own planted foot)
                p.RunSpeedRef = sv.ShieldRunSpeedRef; p.SprintSpeedRef = sv.ShieldSprintSpeedRef; p.SprintPhase = sv.ShieldSprintPhase;
                p.SetLocomotion(sv.ShieldIdleClip, sv.ShieldRunClip, sv.ShieldSprintClip, sv.ShieldAirClip);
                p.SetRunDirections(sv.ShieldRunRightClip, sv.ShieldRunBackClip, sv.ShieldRunLeftClip, sv.ShieldRunRightSpeedRef, sv.ShieldRunBackSpeedRef, sv.ShieldRunLeftSpeedRef);
                p.SetAim(sv.ShieldIdleClip);   // (never raised: a melee-only ally fires nothing)
                p.DirPhase[0] = 0f;
                for (int k = 0; k < 3; k++) p.DirPhase[k + 1] = ClipTime(sv.ShieldDirPhase, k);
                // the storm shield held straight up in front through every cut; it tumbles with the body only in a roll or dash
                p.HoldShield("ARM1L", "ARM2L", "GUN_L", Sheets.Skills.Where(r => r.Slot == "utility").SelectMany(r => r.Clip.Split(',')));
            }
            else if (stance == "heavy" || stance == "plasma")
            {
                // SM2's heavy-weapon set (wpn2): both heavy guns are carried two-handed; its runs are in step like the rifle's
                p.RunSpeedRef = sv.HeavyRunSpeedRef; p.SprintSpeedRef = sv.HeavySprintSpeedRef;
                p.SprintPhase = 0.075f;   // (the same foot timing as the rifle's sprint against its run, measured)
                p.SetLocomotion(sv.HeavyIdleClip, sv.HeavyRunClip, sv.HeavySprintClip, sv.HeavyAirClip);
                p.SetRunDirections(sv.HeavyRunRightClip, sv.HeavyRunBackClip, sv.HeavyRunLeftClip, sv.HeavyRunRightSpeedRef, sv.HeavyRunBackSpeedRef, sv.HeavyRunLeftSpeedRef);
                // the plasma incinerator is raised in its own shot's rest pose (held still): SM2 authored that shot on the heavy bolter's
                // torso with the plasma's hands, so aimed in SM2's wpn210 hold every shot threw the head 18 cm and 30 degrees
                p.SetAim(stance == "plasma" ? sv.PlasmaAimClip : sv.HeavyAimClip, still: stance == "plasma");
                for (int k = 0; k < 4; k++) p.DirPhase[k] = 0f;
            }
            else
            {
                p.RunSpeedRef = sv.RunSpeedRef; p.SprintSpeedRef = sv.SprintSpeedRef;
                p.SprintPhase = 0.075f;   // SM2's rifle sprint lifts the left foot 0.075 of a loop later than its run (measured)
                p.SetLocomotion(sv.IdleClip, sv.RunClip, sv.SprintClip, sv.AirClip);
                p.SetRunDirections(sv.RunRightClip, sv.RunBackClip, sv.RunLeftClip, sv.RunRightSpeedRef, sv.RunBackSpeedRef, sv.RunLeftSpeedRef);
                p.SetAim(sv.AimClip);
                for (int k = 0; k < 4; k++) p.DirPhase[k] = 0f;   // SM2 authored the rifle runs in step
            }
            // a heavy gun comes up from the hip with weight: eased at both ends (its hands travel 30 cm and 35 degrees to the aim),
            // at about the speed the rifle's linear raise peaks at
            p.AimEase = stance == "heavy" || stance == "plasma";
            p.AimRate = p.AimEase ? 5.5f : 8f;
            if (stance != "shield") p.ReleaseShield();
            // the heavy runs carry the heavy bolter by its handle; the plasma incinerator is held under its barrel, at the hip
            p.SetHold(stance == "plasma" ? sv.PlasmaHoldClip : null);
            if (blend) p.BlendFromCurrent(0.3f);
        }

        void UpdateStance()
        {
            var prim = Body && Body.skillLocator ? Body.skillLocator.primary : null;
            // the lobby: the pistol picked, or a melee skill picked last (he then stands holding that weapon, as the pistol stance holds it)
            bool pistolOn = IsDisplay ? previewPrimary == "HEAVY_BOLT_PISTOL" || lobbyMelee : Is(prim, "HEAVY_BOLT_PISTOL");
            bool heavyOn = IsDisplay ? previewPrimary == "HEAVY_BOLTER" : Is(prim, "HEAVY_BOLTER");
            bool plasmaOn = IsDisplay ? previewPrimary == "HEAVY_PLASMA" : Is(prim, "HEAVY_PLASMA");
            string want = MeleeOnly ? "shield" : pistolOn ? "pistol" : heavyOn ? "heavy" : plasmaOn ? "plasma" : "rifle";
            if (want == Stance) return;
            ApplyStance(want, true);
            StanceSwitches++;
            // the lobby's opening idle is the stance's own: the rifle's, played with the heavy bolter, held the left hand 44 cm off its handle
            if (IsDisplay && Player.CurrentFull != null && Player.CurrentFull.EndsWith("_idle_active_v1_intercessor") && Player.CurrentFull != DisplayIdle)
                Player.Play(DisplayIdle, false, 1f, 0.2f, 0.3f);
        }

        string DisplayIdle => Stance == "heavy" ? "tacticus_wpn2_idle_active_v1_intercessor" : "tacticus_wpn1_idle_active_v1_intercessor";

        static bool Is(RoR2.GenericSkill slot, string id) => slot && Content.SkillDefs.TryGetValue(id, out var d) && slot.skillDef == d;

        /// <summary>The melee weapon the secondary has picked: in the pistol stance it is always in his right hand.</summary>
        GameObject EquippedMelee()
        {
            if (IsDisplay) return MeleeObject(previewMelee);
            return MeleeObject(States.Execution.WeaponOf(Body));
        }

        /// <summary>The model of a melee skill's weapon (the chainsword for anything else).</summary>
        GameObject MeleeObject(string skillId) => skillId == "KNIFE" ? knife : skillId == "THUNDER_HAMMER" ? hammer : skillId == "POWER_SWORD" ? power : skillId == "POWER_FIST" ? fist : sword;
        SkinnedMeshRenderer[] MeleeRenderers(GameObject w) => w == knife ? knifeRenderers : w == hammer ? hammerRenderers : w == power ? powerRenderers : w == fist ? fistRenderers : swordRenderers;

        /// <summary>A melee skill's weapon in his right hand for a while (a swing, a finisher, a slam).</summary>
        public void ShowMelee(string skillId, float seconds)
        {
            if (skillId == "KNIFE") ShowKnife(seconds);
            else if (skillId == "THUNDER_HAMMER") ShowHammer(seconds);
            else if (skillId == "POWER_SWORD") ShowPowerSword(seconds);
            else if (skillId == "POWER_FIST") ShowPowerFist(seconds);
            else ShowSword(seconds);
        }

        // SM2 carries the gun on its own animated node (Gun_pose, on the chest): its +z is the barrel (level when aiming,
        // low ready at idle), and the rifle model sits on it exactly (origin above the magazine; the pistol grip is 27 cm behind
        // it). Right_hand_hold / Left_hand_hold mark the grip and handguard; SM2 pulls the hands onto them with IK, and its clips
        // leave the hands 2-15 cm (reload: 30 cm) short of them. So the rifle goes where the right hand really is, holding it by
        // the grip: Gun_pose as seen from Right_hand_hold, laid on HANDR. The left hand then lands on the handguard too (the
        // clips keep both hands' offsets the same). (0.1.18-0.1.24 put the rifle's origin in the hand: hand on the magazine.)
        Transform gunPose, gripHold, handR, handL, rifleTip, pistolTip, heavyTip, plasmaTip, muzzle;
        Vector3 hammerHeadDir = Vector3.forward; float hammerGrip, HammerGripUntil;
        /// <summary>Test mode: metres down the haft the hand holds the hammer now.</summary>
        public float HammerGrip => hammerGrip;
        public static float HammerGripPeak; public bool HammerHeadFound;
        bool muzzleLooked;
        public bool RifleOnGunPose => rifle && gunPose && gripHold;
        /// <summary>The two-handed gun in hand now (the bolt rifle, the heavy bolter or the plasma incinerator), or null.</summary>
        GameObject LongGun => heavyBolter && heavyBolter.activeSelf ? heavyBolter : plasma && plasma.activeSelf ? plasma : rifle && rifle.activeSelf ? rifle : null;
        Transform LongGunTip => LongGun == heavyBolter ? heavyTip : LongGun == plasma ? plasmaTip : rifleTip;

        void PlaceRifle()
        {
            // the hammer: at rest held at the middle of the haft; for a swing the hand slides down toward the pommel
            if (hammer && hammer.activeSelf)
            {
                float want = Time.time < HammerGripUntil ? Sheets.Survivor[0].HammerGrip : 0f;
                hammerGrip = Mathf.MoveTowards(hammerGrip, want, Time.deltaTime * 4f);
                hammer.transform.localPosition = hammerHeadDir * hammerGrip;
                if (Probed) HammerGripPeak = Mathf.Max(HammerGripPeak, hammerGrip);
            }
            else hammerGrip = 0f;
            // every two-handed gun sits on Gun_pose held by its grip (SM2's heavy guns too: their grips are where the rifle's is)
            var gun = LongGun;
            if (gun && gunPose && gripHold)
            {
                if (handR)
                {
                    var off = gripHold.InverseTransformPoint(gunPose.position);
                    var turn = Quaternion.Inverse(gripHold.rotation) * gunPose.rotation;
                    gun.transform.SetPositionAndRotation(handR.TransformPoint(off), handR.rotation * turn);
                }
                else gun.transform.SetPositionAndRotation(gunPose.position, gunPose.rotation);
                if ((gun == heavyBolter || gun == plasma) && handR && handL) FitToHands(gun);
            }
            // bolts, tracers and the muzzle flash leave from the barrel's tip (the game's own "MuzzleRight", moved here: Content).
            // The pistol sits on SM2's left-hand gun socket (GUN_L), which its clips carry with the hand: nothing to place
            if (!muzzleLooked) { muzzleLooked = true; var cm = GetComponentInParent<CharacterModel>(); muzzle = cm ? cm.transform.Find(MuzzleName) : null; }
            if (!muzzle) return;
            if (pistol && pistolTip && pistol.activeSelf) muzzle.SetPositionAndRotation(pistolTip.position, pistol.transform.rotation);
            else if (gun && LongGunTip) muzzle.SetPositionAndRotation(LongGunTip.position, gun.transform.rotation);
        }
        // where each heavy gun is held, in its own metres: the grip, and the foregrip (plasma) or carry handle (heavy bolter)
        // (SM2's Right_hand_hold / Left_hand_hold in the gun's own space, x mirrored as the models are: 0.1.49-0.1.59 had x unmirrored,
        // so the fit turned the plasma 26-29 degrees off its aim and the bolter 9, and the in-game hand check read them as 0 cm)
        static readonly Vector3 BolterGrip = new Vector3(0.02f, -0.08f, -0.27f), BolterHandle = new Vector3(-0.05f, 0.39f, 0.56f);
        static readonly Vector3 PlasmaGrip = new Vector3(0.06f, -0.12f, -0.27f), PlasmaForegrip = new Vector3(-0.10f, -0.12f, 0.36f);
        /// <summary>Test mode: how much the last frame's heavy gun was turned onto his left hand (0-1).</summary>
        public float HandFit;
        float fitW = 1f;

        /// <summary>
        /// A heavy gun held by both hands: its grip in the right hand and the gun turned (the least it takes) so its foregrip or
        /// handle lies in the left. SM2's heavy runs and holds leave the left hand 10-20 cm off the gun's own hold, which SM2 closes
        /// with IK; here the gun follows the hands instead. When the left hand lets go (the overheat vent) the fit eases off.
        /// </summary>
        void FitToHands(GameObject gun)
        {
            Vector3 g = gun == plasma ? PlasmaGrip : BolterGrip, f = gun == plasma ? PlasmaForegrip : BolterHandle;
            float sc = gun.transform.lossyScale.x;
            var rot = gun.transform.rotation;
            Vector3 have = rot * (f - g), want = handL.position - handR.position;
            float gap = Mathf.Abs(want.magnitude - (f - g).magnitude * sc);
            float angle = Vector3.Angle(have, want);
            float want01 = Mathf.Clamp01(1f - (gap - 0.1f) / 0.15f) * Mathf.Clamp01(1f - (angle - 30f) / 20f);
            // eased over a few frames: read fresh every frame, a hand passing the cut-off swung the gun between its two holds at once
            fitW = Mathf.MoveTowards(fitW, want01, Time.deltaTime * 5f);
            float w = fitW * fitW * (3f - 2f * fitW);
            HandFit = w;
            if (w <= 0.001f) return;
            rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(have, want), w) * rot;
            Vector3 pos = Vector3.Lerp(gun.transform.position, handR.position - rot * (g * sc), w);
            gun.transform.SetPositionAndRotation(pos, rot);
        }

        public const string MuzzleName = "TitusMuzzle";
        public Vector3 MuzzlePosition => PistolStance && pistolTip ? pistolTip.position : LongGun && LongGunTip ? LongGunTip.position : rifleTip ? rifleTip.position : transform.position;
        /// <summary>Test mode: the heavy gun in hand and how its grips sit in his hands (gun space, m: bolter grip (0.02, -0.08, -0.27), handle (-0.05, 0.39, 0.56); plasma grip (0.06, -0.12, -0.27), foregrip (-0.10, -0.12, 0.36)).</summary>
        public bool HandsOnHeavy(out string why)
        {
            var gun = LongGun;
            if (!gun || gun == rifle || !handR || !handL) { why = "no heavy gun in hand (" + HeldWeapons() + ")"; return false; }
            Vector3 r = gun.transform.InverseTransformPoint(handR.position), l = gun.transform.InverseTransformPoint(handL.position);
            // where SM2's own clips put the hands on each (measured offline: the heavy idle on the bolter, the wpn210 hip hold on the plasma)
            Vector3 lw = gun == heavyBolter ? BolterHandle : PlasmaForegrip;
            Vector3 rw = gun == heavyBolter ? BolterGrip : PlasmaGrip;
            float gr = Vector3.Distance(r, rw), gl = Vector3.Distance(l, lw);
            why = $"{gun.name}: right hand {gr * 100f:0} cm off its grip, left hand {gl * 100f:0} cm off its {(gun == heavyBolter ? "carry handle" : "foregrip")} (gun fitted to the hands {HandFit:0.00}, hold layer {Player.HoldWeight:0.00}, aim {Player.AimWeight:0.00})";
            return gr < 0.15f && gl < 0.2f;
        }
        public Vector3 PistolForward => pistol ? pistol.transform.forward : Vector3.up;

        /// <summary>
        /// Test mode: the pistol stance as SM2 holds it: pistol drawn on the left-hand socket with the left hand on it, the picked
        /// melee weapon in the right hand, no rifle.
        /// </summary>
        public bool StanceHands(out string why)
        {
            var sv = Sheets.Survivor[0];
            var melee = EquippedMelee();
            bool pistolOn = pistol && pistol.activeInHierarchy && pistol.transform.parent && pistol.transform.parent.name == sv.PistolSocket;
            bool meleeOn = melee && melee.activeInHierarchy && melee.transform.parent && (melee.transform.parent.name == sv.WeaponSocket || (melee == fist && melee.transform.parent == handR));
            bool rifleOff = !rifle || !rifle.activeSelf;
            float lh = Near(pistolRenderers, handL), rh = Near(MeleeRenderers(melee), handR);
            why = $"pistol on {(pistol && pistol.transform.parent ? pistol.transform.parent.name : "-")} drawn {pistolOn}, left hand {lh * 100f:0} cm off it; {(melee ? melee.name : "no melee")} drawn {meleeOn}, right hand {rh * 100f:0} cm off it; rifle hidden {rifleOff}";
            return pistolOn && meleeOn && rifleOff && lh < 0.12f && rh < 0.12f;
        }

        static float Near(SkinnedMeshRenderer[] rs, Transform hand)
        {
            if (!hand || rs == null) return 9f;
            float best = 9f;
            foreach (var r in rs) if (r && r.gameObject.activeInHierarchy) best = Mathf.Min(best, Mathf.Sqrt(r.bounds.SqrDistance(hand.position)));
            return best;
        }

        /// <summary>Test mode: the hands against the rifle, in the rifle model's own metres (+z = barrel; grip at z -0.27, handguard z 0.19-0.74).</summary>
        public bool HandsOnRifle(out string why)
        {
            if (!rifle || !handR || !handL) { why = "no rifle or hands"; return false; }
            Vector3 r = rifle.transform.InverseTransformPoint(handR.position), l = rifle.transform.InverseTransformPoint(handL.position);
            bool gripOk = r.z > -0.40f && r.z < -0.14f && Mathf.Abs(r.y + 0.1f) < 0.15f && Mathf.Abs(r.x) < 0.15f;
            bool guardOk = l.z > 0.15f && l.z < 0.78f && Mathf.Abs(l.y) < 0.3f && Mathf.Abs(l.x) < 0.25f;
            why = $"right hand at rifle z {r.z:0.00} y {r.y:0.00} (grip {(gripOk ? "yes" : "NO")}), left hand at z {l.z:0.00} y {l.y:0.00} (handguard {(guardOk ? "yes" : "NO")})";
            return gripOk && guardOk;
        }

        /// <summary>Test mode: degrees between the rifle's barrel (its +z) and a direction.</summary>
        public float RifleAngleTo(Vector3 dir) => rifle ? Vector3.Angle(rifle.transform.forward, dir) : 180f;
        public Vector3 RifleForward => rifle ? rifle.transform.forward : Vector3.up;

        // leg check (test mode): how far each thigh/knee swings and the fastest turn of any of them
        public static readonly string[] LegNames = { "LEG1L", "LEG1R", "LEG2L", "LEG2R" };
        public static readonly float[] LegRange = new float[4];
        public static float LegMaxSpeed;     // degrees per second
        public static string LegMaxWhy = "";  // test mode: the animation state in the frame of the fastest turn
        static bool legReset = true;
        Transform[] legs; Quaternion[] legStart = new Quaternion[4], legLast = new Quaternion[4]; bool legInit;
        public static void ResetLegs() { legReset = true; LegMaxSpeed = 0f; LegMaxWhy = ""; for (int i = 0; i < 4; i++) LegRange[i] = 0f; }

        // smoothness check (test mode): how fast the head moves in Titus's own space (his turning and travel left out). A pose
        // snap shows as a jump: the old slash-to-slash snap moved it 64 cm in one frame (38 m/s); SM2's own chainsword clips stay
        // under 15 m/s, its knife under 31, its roll under 25
        public static float HeadPeak; public static string HeadPeakWhy = "";
        static bool headReset = true;
        Transform head; Vector3 headLast; string headDetail = "";
        public static void ResetHead() { headReset = true; HeadPeak = 0f; HeadPeakWhy = ""; GunPeak = 0f; GunPeakWhy = ""; gunReset = true; AimOffPeak = 0f; AimOffWhy = ""; }
        /// <summary>Test mode: the most a raised heavy gun's barrel pointed sideways off where he faces (degrees, level).</summary>
        public static float AimOffPeak; public static string AimOffWhy = "";
        /// <summary>Test mode: the fastest the long gun's muzzle moved in his own space (a pose snap shows as a jump of the gun).</summary>
        public static float GunPeak; public static string GunPeakWhy = "";
        static bool gunReset = true;
        GameObject gunLastObj; Vector3 gunLast;

        public const string RifleName = "SM2Rifle", SwordName = "SM2Chainsword", KnifeName = "SM2Knife", PistolName = "SM2HeavyBoltPistol", HammerName = "SM2ThunderHammer", PowerSwordName = "SM2PowerSword";
        public const string HeavyBolterName = "SM2HeavyBolter", PlasmaName = "SM2HeavyPlasma", PowerFistName = "SM2PowerFist";
        SkinnedMeshRenderer[] own = new SkinnedMeshRenderer[0];   // his armour and head (the weapons left out)
        SkinnedMeshRenderer[] rifleRenderers, swordRenderers, knifeRenderers, pistolRenderers, hammerRenderers, powerRenderers, heavyRenderers, plasmaRenderers, fistRenderers; SkinnedMeshRenderer bodyRef;
        GameObject[] weapons = new GameObject[0]; SkinnedMeshRenderer[][] weaponRenderers = new SkinnedMeshRenderer[0][];
        public static int WeaponRelit;   // frames in which the game had switched the held weapon off while Titus was drawn

        bool IsWeapon(Transform t) => weapons.Any(w => w && t.IsChildOf(w.transform));

        internal static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        /// <summary>
        /// Puts the SM2 bolt rifle, chainsword, combat knife and thunder hammer on the right-hand weapon socket of a Titus model and
        /// the heavy bolt pistol on the left-hand one (all but the rifle hidden until used).
        /// </summary>
        public static void AttachWeapons(Transform titusRoot)
        {
            var sv = Sheets.Survivor[0];
            var socket = FindDeep(titusRoot, sv.WeaponSocket);
            if (!socket) { Plugin.Log.LogWarning("weapon socket " + sv.WeaponSocket + " not found on Titus"); return; }
            if (!FindDeep(socket, RifleName)) Attach(Content.RifleTemplate, socket, RifleName);
            if (!FindDeep(socket, SwordName)) { var s = Attach(Content.SwordTemplate, socket, SwordName); if (s) s.SetActive(false); }
            if (!FindDeep(socket, KnifeName)) { var k = Attach(Content.KnifeTemplate, socket, KnifeName); if (k) k.SetActive(false); }
            if (!FindDeep(socket, HammerName)) { var h = Attach(Content.HammerTemplate, socket, HammerName); if (h) h.SetActive(false); }
            if (!FindDeep(socket, PowerSwordName)) { var ps = Attach(Content.PowerSwordTemplate, socket, PowerSwordName); if (ps) ps.SetActive(false); }
            if (!FindDeep(socket, HeavyBolterName)) { var hb = Attach(Content.HeavyBolterTemplate, socket, HeavyBolterName); if (hb) hb.SetActive(false); }
            if (!FindDeep(socket, PlasmaName)) { var pl = Attach(Content.PlasmaTemplate, socket, PlasmaName); if (pl) pl.SetActive(false); }
            // the power fist is worn on HANDR (see Awake), and mounted there already here: the skins record each renderer's path
            // when they are made, and a fist moved off GUN_R afterwards was missing from every skin ("Could not find transform")
            if (!FindDeep(titusRoot, PowerFistName))
            {
                var hand = FindDeep(titusRoot, "HANDR");
                var pf = Attach(Content.PowerFistTemplate, hand ? hand : socket, PowerFistName);
                if (pf)
                {
                    var punch = Clips.Get("tacticus_melee_attack_fist_light_slash_1_intercessor");
                    if (hand && punch != null && punch.ChannelIndex.TryGetValue(sv.WeaponSocket, out int gunCh))
                    {
                        Vector3 gp = Vector3.zero; Quaternion gq = Quaternion.identity;
                        punch.Sample(gunCh, 0f, false, ref gp, ref gq, out bool hasGp, out bool hasGq);
                        if (hasGp && hasGq) { pf.transform.localPosition = gp; pf.transform.localRotation = gq; }
                    }
                    pf.SetActive(false);
                }
            }
            var left = FindDeep(titusRoot, sv.PistolSocket);
            if (!left) { Plugin.Log.LogWarning("pistol socket " + sv.PistolSocket + " not found on Titus"); return; }
            if (!FindDeep(left, PistolName)) { var p = Attach(Content.PistolTemplate, left, PistolName); if (p) p.SetActive(false); }
        }

        /// <summary>The held weapon is drawn exactly when Titus's body is (cloak, death, spawn effect included).</summary>
        void SyncWeaponRenderers()
        {
            // whichever of his own meshes is showing now: Customize Titus hides the ones it replaces (always reading the first mesh
            // left him without a gun as soon as that one was swapped)
            if (!bodyRef || !bodyRef.gameObject.activeInHierarchy) bodyRef = own.FirstOrDefault(r => r && r.gameObject.activeInHierarchy);
            if (!bodyRef) return;
            bool on = bodyRef.enabled && !bodyRef.forceRenderingOff;
            // every weapon in hand (the pistol stance holds two)
            for (int i = 0; i < weapons.Length; i++)
            {
                if (!weapons[i] || !weapons[i].activeSelf) continue;
                foreach (var r in weaponRenderers[i])
                {
                    if (!r) continue;
                    if (on && (!r.enabled || r.forceRenderingOff)) { if (Probed) WeaponRelit++; }
                    r.enabled = on; r.forceRenderingOff = !on;
                }
            }
        }

        /// <summary>Test mode: the rifle is drawn (enabled, active) and a camera sees it.</summary>
        public bool RifleDrawn(out string why)
        {
            var r = rifleRenderers != null && rifleRenderers.Length > 0 ? rifleRenderers[0] : null;
            why = r ? $"rifle enabled {r.enabled}, active {r.gameObject.activeInHierarchy}, forced off {r.forceRenderingOff}, seen by a camera {r.isVisible}, {Vector3.Distance(r.bounds.center, transform.position):0.0} m from Titus" : "no rifle renderer";
            return r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.isVisible;
        }

        public bool SwordDrawn(out string why)
        {
            var r = swordRenderers != null && swordRenderers.Length > 0 ? swordRenderers[0] : null;
            why = r ? $"chainsword enabled {r.enabled}, active {r.gameObject.activeInHierarchy}, seen by a camera {r.isVisible}" : "no chainsword renderer";
            return r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.isVisible;
        }

        public bool PistolDrawn(out string why) => Drawn(pistolRenderers, "heavy bolt pistol", out why);
        public bool HammerDrawn(out string why) => Drawn(hammerRenderers, "thunder hammer", out why);
        public bool PowerSwordDrawn(out string why) => Drawn(powerRenderers, "power sword", out why);
        public bool PowerFistDrawn(out string why) => Drawn(fistRenderers, "power fist", out why);
        public bool HeavyBolterDrawn(out string why) => Drawn(heavyRenderers, "heavy bolter", out why);
        public bool PlasmaDrawn(out string why) => Drawn(plasmaRenderers, "heavy plasma incinerator", out why);
        /// <summary>Test mode: how far the power fist is from his right hand (m; 9 = not drawn).</summary>
        public float PowerFistToHand => Near(fistRenderers, handR);
        /// <summary>Test mode: how far the power sword's blade is from his right hand (m; 9 = not drawn).</summary>
        public float PowerSwordToHand => Near(powerRenderers, handR);
        bool Drawn(SkinnedMeshRenderer[] rs, string what, out string why)
        {
            var r = rs != null && rs.Length > 0 ? rs[0] : null;
            why = r ? $"{what} enabled {r.enabled}, active {r.gameObject.activeInHierarchy}, seen by a camera {r.isVisible}" : "no " + what + " renderer";
            return r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.isVisible;
        }

        public bool KnifeDrawn(out string why)
        {
            var r = knifeRenderers != null && knifeRenderers.Length > 0 ? knifeRenderers[0] : null;
            why = r ? $"knife enabled {r.enabled}, active {r.gameObject.activeInHierarchy}, seen by a camera {r.isVisible}" : "no knife renderer";
            return r && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.isVisible;
        }

        public static GameObject Attach(GameObject template, Transform socket, string name)
        {
            if (!template) return null;
            var w = Instantiate(template, socket);
            w.name = name;
            w.transform.localPosition = Vector3.zero; w.transform.localRotation = Quaternion.identity; w.transform.localScale = Vector3.one;
            // weapon meshes are skinned to their own root bone: keep them with the socket
            return w;
        }

        void Start()
        {
            var cm = GetComponentInParent<CharacterModel>();
            Body = cm ? cm.body : null;
            if (IsDisplay) Player.Play(DisplayIdle, false, 1f, 0.2f, 0.3f);
            // the weapons' renderers join the character model so overlays (elites, hit flash, cloak) cover them too
            if (cm && weapons.Any(w => w))
            {
                var extra = new List<CharacterModel.RendererInfo>(cm.baseRendererInfos);
                foreach (var w in weapons)
                    if (w) foreach (var r in w.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            if (!extra.Any(e => e.renderer == r)) extra.Add(new CharacterModel.RendererInfo { renderer = r, defaultMaterial = r.sharedMaterial, defaultShadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On });
                cm.baseRendererInfos = extra.ToArray();
            }
        }

        void Update()
        {
            // rifle stance: one weapon in hand, the melee weapon while it is swung, otherwise the rifle. Pistol stance: the pistol in
            // the left hand and the secondary's melee weapon always in the right (the one swung, if another: an execution's sword)
            if (IsDisplay) UpdateDisplay();
            UpdateStance();
            float now = Time.time;
            bool knifeOut = now < KnifeUntil, swordOut = !knifeOut && now < SwordUntil, hammerOut = !knifeOut && !swordOut && now < HammerUntil;
            bool powerOut = !knifeOut && !swordOut && !hammerOut && now < PowerUntil;
            bool fistOut = !knifeOut && !swordOut && !hammerOut && !powerOut && now < FistUntil;
            GameObject melee = knifeOut ? knife : swordOut ? sword : hammerOut ? hammer : powerOut ? power : fistOut ? fist : null;
            // the pistol stance and a melee-only ally always hold the secondary's weapon
            if ((PistolStance || MeleeOnly) && !melee) melee = EquippedMelee();
            void Set(GameObject w, bool on) { if (w && w.activeSelf != on) w.SetActive(on); }
            Set(knife, knife && melee == knife); Set(sword, sword && melee == sword); Set(hammer, hammer && melee == hammer); Set(power, power && melee == power); Set(fist, fist && melee == fist);
            // the stance's gun while no melee weapon is out
            Set(rifle, Stance == "rifle" && !melee); Set(heavyBolter, Stance == "heavy" && !melee); Set(plasma, Stance == "plasma" && !melee);
            // a gadget in the left hand (grapnel, melta charge) while an ability uses it: the pistol makes way
            bool gadgetOut = false;
            foreach (var kv in gadgets) { bool on = kv.Value.go && now < kv.Value.until; if (kv.Value.go && kv.Value.go.activeSelf != on) kv.Value.go.SetActive(on); gadgetOut |= on; }
            Set(pistol, PistolStance && !MeleeOnly && !gadgetOut && !(IsDisplay && previewPrimary != "HEAVY_BOLT_PISTOL"));
            if (!Body || IsDisplay) return;
            // a new skin (a new legion): the body's stats are worked out again with its passive
            var legion = Legion.Of(Body);
            if (legion != shownLegion) { shownLegion = legion; Body.RecalculateStats(); }
            var motor = Body.characterMotor;
            // ground speed from how far he really moved (velocity misses root motion)
            Vector3 pos = Body.transform.position, d = pos - lastPos; d.y = 0; lastPos = pos;
            float measured = Time.deltaTime > 0f ? d.magnitude / Time.deltaTime : 0f;
            speed = Mathf.Lerp(speed, Mathf.Min(measured, 30f), 1f - Mathf.Exp(-Time.deltaTime * 10f));
            Player.LocoSpeed = speed;
            Player.Grounded = !motor || motor.isGrounded;
            Player.Sprinting = Body.isSprinting;
            // where he moves against where he faces: aiming while moving sideways or back plays that direction's run. The way the
            // player steers, not the frame-to-frame motion: on bumpy ground that wobbles 30-60 degrees and flicked the legs between
            // the forward and sideways runs (a 2,300 deg/s knee in a test)
            Vector3 fwd = Body.characterDirection ? Body.characterDirection.forward : Body.transform.forward; fwd.y = 0f;
            Vector3 steer = Body.inputBank ? Body.inputBank.moveVector : Vector3.zero; steer.y = 0f;
            if (steer.sqrMagnitude < 0.01f && measured > 0.8f) steer = d;   // pushed along with no input: the motion itself
            if (steer.sqrMagnitude > 1e-4f && fwd.sqrMagnitude > 1e-4f)
                moveAngle = Mathf.MoveTowardsAngle(moveAngle, Vector3.SignedAngle(fwd, steer, Vector3.up), 360f * Time.deltaTime);
            Player.MoveAngle = moveAngle;
            Player.Aiming = Time.time < AimUntil;
            if (Body.hasEffectiveAuthority && Body.isPlayerControlled && (TestReloadPress || ReloadKeyDown()))
            {
                TestReloadPress = false;
                States.ReloadBoltRifle.Request(Body);
            }
        }

        bool ReloadKeyDown()
        {
            if (!Plugin.CfgReloadKey.Value.IsDown()) return false;
            // not while typing in the chat or the console, or in a menu
            var lu = Body.master && Body.master.playerCharacterMasterController && Body.master.playerCharacterMasterController.networkUser
                ? Body.master.playerCharacterMasterController.networkUser.localUser : null;
            return lu == null || !lu.isUIFocused;
        }

        /// <summary>
        /// Test mode probe (frames a clip moved a bone) and the weapons' renderers. Its state after the pose:
        /// paired with the wrong frame's time, a 59 ms hitch then a 20 ms frame once read as a 3,000 deg/s knee that never happened.
        /// </summary>
        void LateUpdate()
        {
            if (probe)
            {
                var q = probe.localRotation; if (Mathf.Abs(q.x - probeLast.x) + Mathf.Abs(q.y - probeLast.y) + Mathf.Abs(q.z - probeLast.z) + Mathf.Abs(q.w - probeLast.w) > 1e-5f) { Frames++; if (!IsAlly) Animated++; }
                probeLast = probe.localRotation;
            }
            SyncWeaponRenderers();
        }

        // ---------- the lobby: picking a skill in the Loadout plays its preview on Titus (as RoR2's own survivors do)
        /// <summary>Test mode: slot -> skill id read in place of the player's Loadout (the player's profile is never touched).</summary>
        public static Dictionary<string, string> TestLoadout;
        public static int Previews; public static readonly List<string> PreviewLog = new List<string>();
        public string LastPreview = "";
        string previewPrimary = "BOLT_RIFLE", previewMelee = "CHAINSWORD";
        /// <summary>The lobby: a melee skill (or Execution) was picked last, so he keeps that weapon in hand; a primary picked puts the gun back.</summary>
        bool lobbyMelee;
        public bool LobbyMelee => lobbyMelee;
        readonly Dictionary<string, string> shownLoadout = new Dictionary<string, string>();
        float nextLoadoutRead; Coroutine previewRun;
        CharacterSelectSurvivorPreviewDisplayController previewCtl;
        RoR2.SurvivorMannequins.SurvivorMannequinSlotController slotCtl;
        /// <summary>Test mode: where the display found the player whose Loadout it shows.</summary>
        public string LoadoutSource = "not read yet";

        void UpdateDisplay()
        {
            if (Time.unscaledTime < nextLoadoutRead) return;
            nextLoadoutRead = Time.unscaledTime + 0.2f;
            var now = ReadLoadout();
            if (now == null) return;
            bool first = shownLoadout.Count == 0;
            foreach (var kv in now)
            {
                shownLoadout.TryGetValue(kv.Key, out var was);
                if (was == kv.Value) continue;
                shownLoadout[kv.Key] = kv.Value;
                if (kv.Key == "primary") previewPrimary = kv.Value;
                if (kv.Key == "secondary") previewMelee = kv.Value;
                if (!first && kv.Key == "primary") lobbyMelee = false;
                if (!first && (kv.Key == "secondary" || kv.Key == "special")) lobbyMelee = true;
                // the Loadout as it opens sets the stance and weapon quietly; a change the player makes is previewed
                if (!first) Preview(kv.Value);
            }
        }

        /// <summary>Test mode: the player's own Loadout as this display reads it (the test's stand-in ignored), slot=skill.</summary>
        public string PlayerLoadout() { var d = ReadLoadout(true); return (d == null ? "not readable" : string.Join(", ", d.Select(kv => kv.Key + "=" + kv.Value))) + " (from " + LoadoutSource + ")"; }

        /// <summary>The Titus skill picked in each slot of the Loadout this display shows (null: not known yet).</summary>
        Dictionary<string, string> ReadLoadout(bool own = false)
        {
            if (TestLoadout != null && !own) return new Dictionary<string, string>(TestLoadout);
            // whose Loadout this display shows: the lobby slot holding it (the Commando display Titus's is copied from has no preview
            // controller of its own, so that alone found nobody and the lobby always showed the rifle and chainsword), else the player here
            if (!previewCtl) previewCtl = GetComponentInParent<CharacterSelectSurvivorPreviewDisplayController>();
            if (!slotCtl) slotCtl = GetComponentInParent<RoR2.SurvivorMannequins.SurvivorMannequinSlotController>();
            var nu = previewCtl && previewCtl.networkUser ? previewCtl.networkUser : slotCtl && slotCtl.networkUser ? slotCtl.networkUser : null;
            if (!nu) nu = LocalUserManager.GetFirstLocalUser()?.currentNetworkUser;
            LoadoutSource = nu ? (previewCtl && previewCtl.networkUser ? "preview" : slotCtl && slotCtl.networkUser ? "lobby slot" : "local player") : "nobody";
            if (!nu || !nu.networkLoadout || !Content.BodyPrefab) return null;
            var bi = BodyCatalog.FindBodyIndex(Content.BodyPrefab);
            if (bi == BodyIndex.None) return null;
            var lo = Loadout.RequestInstance();
            try
            {
                nu.networkLoadout.CopyLoadout(lo);
                var slots = BodyCatalog.GetBodyPrefabSkillSlots(bi);
                var res = new Dictionary<string, string>();
                for (int i = 0; i < slots.Length; i++)
                {
                    var fam = slots[i] ? slots[i].skillFamily : null;
                    if (!fam) continue;
                    uint v = lo.bodyLoadoutManager.GetSkillVariant(bi, i);
                    if (v >= fam.variants.Length) continue;
                    var def = fam.variants[v].skillDef;
                    var id = Content.SkillDefs.FirstOrDefault(p => p.Value == def).Key;
                    var row = id != null ? Sheets.Skills.FirstOrDefault(r => r.Id == id) : null;
                    if (row != null) res[row.Slot] = id;
                }
                return res;
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("lobby loadout: " + e.Message); return null; }
            finally { Loadout.ReturnInstance(lo); }
        }

        /// <summary>Test mode: forget what the display last showed for a slot, so picking the same skill again counts as a change.</summary>
        public void ForgetShown(string slot) => shownLoadout.Remove(slot);
        /// <summary>Test mode: the weapons in his hands now.</summary>
        public string HeldWeapons() => string.Join("+", new[] { rifle, heavyBolter, plasma, pistol, sword, knife, hammer, power, fist }.Where(w => w && w.activeInHierarchy).Select(w => w.name));

        /// <summary>Plays a skill's preview on the lobby display: the weapon drawn, its stance, its shots, swings, roll or finisher.</summary>
        public void Preview(string id)
        {
            var row = Sheets.Skills.FirstOrDefault(r => r.Id == id);
            if (row == null || row.Slot == "passive") return;
            LastPreview = id; Previews++; PreviewLog.Add(id);
            if (previewRun != null) StopCoroutine(previewRun);
            // a gun picked mid-swing: the melee weapon still out from that swing goes away now, not when the swing would have ended
            if (row.Slot == "primary") { SwordUntil = KnifeUntil = HammerUntil = PowerUntil = FistUntil = HammerGripUntil = 0f; }
            previewRun = StartCoroutine(PreviewRun(row));
        }

        System.Collections.IEnumerator PreviewRun(SkillsRow row)
        {
            yield return null;   // the stance change (if any) is applied by Update first
            switch (row.Slot)
            {
                case "primary":
                    // the weapon raised and fired: a burst from the rifle, two heavy bolts from the pistol
                    AimUntil = Time.time + 2.2f;
                    yield return new WaitForSeconds(0.35f);
                    int shots = row.Id == "BOLT_RIFLE" ? (int)row.Count : row.Id == "HEAVY_BOLTER" ? 8 : 2;
                    for (int i = 0; i < shots; i++)
                    {
                        PlayUpper(row.Clip, row.ClipSpeed, row.ClipFadeIn, row.ClipFadeOut);
                        Sounds.Play(row.Sound);
                        yield return new WaitForSeconds(row.Id == "HEAVY_BOLTER" ? row.Recovery : Mathf.Max(row.Interval, 0.12f) + (row.Id == "BOLT_RIFLE" ? 0f : 0.25f));
                    }
                    break;
                case "secondary":
                    // the weapon's combo, slash into slash at SM2's own hand-off points
                    var clips = row.Clip.Split(',');
                    for (int i = 0; i < clips.Length; i++)
                    {
                        float handoff = ClipTime(row.ClipEnd, i) / Mathf.Max(0.1f, row.ClipSpeed);
                        float seconds = handoff + row.ClipFadeOut + 0.1f;
                        ShowMelee(row.Id, seconds);
                        // the fist's punches hold the hips over the spot as in a run (each one lands its hips 18-67 cm from the last)
                        PlayFull(clips[i].Trim(), row.ClipSpeed, row, i, lockRoot: row.Id == "POWER_FIST");
                        yield return new WaitForSeconds(ClipTime(row.ClipStrike, i) / Mathf.Max(0.1f, row.ClipSpeed));
                        Sounds.Play(row.Sound.Split(',')[i % row.Sound.Split(',').Length].Trim());
                        yield return new WaitForSeconds(Mathf.Max(0.05f, handoff - ClipTime(row.ClipStrike, i) / Mathf.Max(0.1f, row.ClipSpeed)));
                    }
                    break;
                case "utility":
                case "special" when row.Id != "EXECUTION":
                    {
                        // the ability's clips one into the next at their hand-off points (the melee weapon out for the slam)
                        var chain = row.Clip.Split(',');
                        var snd = row.Sound.Split(',');
                        if (row.Id == "JUMP_SLAM") ShowMelee(previewMelee, 3f);
                        if (row.Id == "GRAPNEL") ShowGadget(Content.GrapnelTemplate, "SM2Grapnel", 2.6f);
                        int n = row.Id == "JUMP_PACK" ? 1 : chain.Length;
                        for (int i = 0; i < n; i++)
                        {
                            if (row.UpperBody) PlayUpper(chain[i].Trim(), row.ClipSpeed, row.ClipFadeIn, row.ClipFadeOut); else PlayFull(chain[i].Trim(), row.ClipSpeed, row, i);
                            Sounds.Play(snd[Mathf.Min(i, snd.Length - 1)].Trim());
                            float hand = ClipTime(row.ClipEnd, i); if (hand <= 0f) hand = Player.Length(chain[i].Trim());
                            yield return new WaitForSeconds(Mathf.Max(0.2f, hand / Mathf.Max(0.1f, row.ClipSpeed) - row.ClipFadeOut * 0.5f));
                        }
                    }
                    break;
                case "special":
                    // the finisher of the melee weapon picked (its own heavy strike: there is no victim in the lobby)
                    var ex = States.Execution.Pick(previewMelee, "ANY");
                    float dur = ex.End / Mathf.Max(0.1f, ex.Speed);
                    ShowMelee(previewMelee, dur + 0.2f);
                    Player.Play(ex.Clip, false, ex.Speed, ex.FadeIn, ex.FadeOut, endAt: ex.End);
                    yield return new WaitForSeconds(ex.Strike / Mathf.Max(0.1f, ex.Speed));
                    Sounds.Play(row.Sound);
                    break;
            }
            previewRun = null;
        }

        /// <summary>A whole-body action timed by its skills-sheet row: clip seconds where it hands back, blend in and out.</summary>
        public void PlayFull(string clip, float speed, SkillsRow row, int step = 0, bool legsYield = false, bool lockRoot = false) =>
            Player.Play(clip, false, speed, row.ClipFadeIn, row.ClipFadeOut, endAt: ClipTime(row.ClipEnd, step), legsYield: legsYield, lockRoot: lockRoot);
        public void PlayUpper(string clip, float speed, float fadeIn = 0.04f, float fadeOut = 0.12f) => Player.Play(clip, true, speed, fadeIn, fadeOut);
        /// <summary>A sheet's per-clip second list ("0.73,0.67,0.75"): the one for this step, 0 for none.</summary>
        public static float ClipTime(string list, int step)
        {
            var parts = (list ?? "0").Split(',');
            float.TryParse(parts[step % parts.Length].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v);
            return v;
        }
        readonly Dictionary<string, (GameObject go, float until)> gadgets = new Dictionary<string, (GameObject, float)>();
        /// <summary>An SM2 gadget (grapnel launcher, melta charge) in his left hand for a while, built on first use.</summary>
        public void ShowGadget(GameObject template, string name, float seconds)
        {
            if (!template) return;
            gadgets.TryGetValue(name, out var g);
            if (!g.go)
            {
                var left = FindDeep(transform, Sheets.Survivor[0].PistolSocket);
                if (!left) return;
                g.go = Instantiate(template, left);
                g.go.name = name;
                g.go.transform.localPosition = Vector3.zero; g.go.transform.localRotation = Quaternion.identity; g.go.transform.localScale = Vector3.one;
            }
            g.until = Time.time + seconds;
            g.go.SetActive(true);
            gadgets[name] = g;
        }
        public bool GadgetShown(string name) => gadgets.TryGetValue(name, out var g) && g.go && g.go.activeSelf;

        public void ShowSword(float seconds) { SwordUntil = Mathf.Max(SwordUntil, Time.time + seconds); KnifeUntil = HammerUntil = PowerUntil = FistUntil = 0f; }
        public void ShowKnife(float seconds) { KnifeUntil = Mathf.Max(KnifeUntil, Time.time + seconds); SwordUntil = HammerUntil = PowerUntil = FistUntil = 0f; }
        public void ShowPowerSword(float seconds) { PowerUntil = Mathf.Max(PowerUntil, Time.time + seconds); SwordUntil = KnifeUntil = HammerUntil = FistUntil = 0f; }
        public void ShowPowerFist(float seconds) { FistUntil = Mathf.Max(FistUntil, Time.time + seconds); SwordUntil = KnifeUntil = HammerUntil = PowerUntil = 0f; }
        public void ShowHammer(float seconds)
        {
            HammerUntil = Mathf.Max(HammerUntil, Time.time + seconds); SwordUntil = KnifeUntil = PowerUntil = FistUntil = 0f;
            // the grip slides back up the haft as the swing returns to rest
            HammerGripUntil = Mathf.Max(HammerGripUntil, Time.time + Mathf.Max(0.2f, seconds - 0.35f));
        }

        LegionsRow shownLegion;

        public static TitusVisual Of(CharacterBody body)
        {
            if (!body || !body.modelLocator || !body.modelLocator.modelTransform) return null;
            return body.modelLocator.modelTransform.GetComponentInChildren<TitusVisual>();
        }
    }
}
