using System;
using System.Collections.Generic;
using System.Linq;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>One RoR2 action mapped to a DoW II clip: which clip, which part of it, how it layers and how it is timed.</summary>
    public sealed class Dow2Action
    {
        public string Clip;             // "stance\clip" in the unit's .hkanim (or a loose .hkx)
        public string MovingClip;       // optional: used instead of Clip while running (blended by run weight); upper-body actions only
        public string[] Random;         // optional: pick one of these clips at random each time (deaths)
        public float Start, End = -1f;  // window in clip seconds (End < 0: the clip's end)
        public float Hit = -1f;         // impact / shot time in clip seconds (-1: none)
        public float Fade = 0.12f;      // crossfade in and out (seconds)
        public bool Upper;              // upper body only: the legs keep the locomotion
        public bool Hold;               // hold the last frame instead of ending (death)
        // timing shape around Hit (full-body strikes): the wind-up eases in (slow gather, fast strike: exponent > 1),
        // the clip all but freezes for HitHold clip-seconds on the blow, and the recovery eases out (exponent > 1: fast, then settling)
        public float Windup = 1f, HitHold, Follow = 1f;
        public float Impact;            // body jolt on the blow (0: none; 1: a heavy hit)
        public bool LegsMove;           // while he moves, the legs keep walking under it (no skating)
    }

    /// <summary>A unit's clip set: locomotion clips, the action table, the skeleton's key bones and its sense of weight.</summary>
    public sealed class Dow2AnimProfile
    {
        public string Idle; public string[] IdleVariants = new string[0];
        public string[] RelaxedIdles = new string[0];          // no body (lobby display)
        public string Run, Sprint, PivotLeft, PivotRight;
        public float RunSpeedRef = 5.3f, SprintSpeedRef = 7.8f; // clip units per second; replaced at runtime by the measured foot-plant speed
        public string RootBone = "bip01", LegRoot = "bip01 pelvis", UpperRoot = "bip01 spine";
        public string[] AimBones = { "bip01 spine1", "bip01 spine2", "bip01 spine3" };
        public string[] LegL = { "bip01 l thigh", "bip01 l calf", "bip01 l foot" }, LegR = { "bip01 r thigh", "bip01 r calf", "bip01 r foot" };
        public string Neck = "bip01 neck", Head = "bip01 head";
        public string[] Clavicles = { "bip01 l clavicle", "bip01 r clavicle" };
        public string[] GunArm = { "bip01 l upperarm" };       // what climbs when a shot kicks
        // weight: the run's stride is lengthened by StrideScale (slower, longer steps at the same speed), the hips sink into
        // planted steps (at most HipSinkMax clip units) and fall by FlightGround of the run's airborne height; each footfall jolts the body
        public float StrideScale = 1f, HipSinkMax = 0.2f, FlightGround = 0.7f, Footfall = 1f;
        public float BreathDeg = 0.7f, BreathRate = 0.22f;      // degrees of chest swell, breaths per second
        public readonly Dictionary<string, Dow2Action> Actions = new Dictionary<string, Dow2Action>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Drives a Dow2Rig's bones from the unit's Havok clips. Layers, in order: locomotion (idle / run / sprint by ground
    /// speed, the legs turned toward the move direction, the run reversed when backing up, pivot steps when turning on the
    /// spot), an upper-body action layer (shooting while walking), a procedural aim, a full-body action layer (melee,
    /// landing, death; the legs keep walking under strikes made on the move), then the body's weight: footfall and hit
    /// jolts, gun recoil, breathing and the head following the aim, and two-bone leg IK that plants the feet (foot locks
    /// during each step, the hips sinking into the stride). Clips play in place (no root motion).
    /// </summary>
    public sealed class Dow2Animator : MonoBehaviour
    {
        // ---------------- the mapping tables ----------------
        const string PF = "melee_powerfist_range_pistol\\";
        const string HA = "range_heavy_automatic\\";

        const string HS = "melee_hammer_shield\\";

        public static readonly Dow2AnimProfile Terminator = MakeTerminator();
        /// <summary>Profiles by base .model path (Dow2Rig.ModelPath); other units add theirs here.</summary>
        public static readonly Dictionary<string, Dow2AnimProfile> Profiles = new Dictionary<string, Dow2AnimProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["art/race_marine/troops/terminator/terminator.model"] = Terminator,
        };
        /// <summary>Profiles by name (Dow2Rig.AnimProfile): the same skeleton in another weapon stance.</summary>
        public static readonly Dictionary<string, Dow2AnimProfile> Named = new Dictionary<string, Dow2AnimProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["terminator"] = Terminator,
            ["terminator_heavy"] = MakeHeavy(),
            ["terminator_hammer"] = MakeHammer(),
            ["terminator_claws"] = MakeClaws(),
        };

        /// <summary>
        /// The heavy-weapon Terminator (assault cannon and power fist, as DoW II's Brother-Captain Lucanus): DoW II's
        /// range_heavy_automatic stance throughout, the cannon carried at the hip and braced to fire; its fist blows are that
        /// stance's own (hits measured: 1.00, 1.00, 1.12 s).
        /// </summary>
        static Dow2AnimProfile MakeHeavy()
        {
            var p = new Dow2AnimProfile
            {
                Idle = HA + "fb_idle_stand_01", IdleVariants = new[] { HA + "fb_idle_stand_02", HA + "fb_idle_stand_03" },
                RelaxedIdles = new[] { HA + "fb_idle_stand_01", HA + "fb_idle_stand_02", HA + "fb_idle_stand_03", HA + "fb_idle_stand_04" },
                Run = HA + "fb_run_01", Sprint = HA + "fb_sprint_01", PivotLeft = HA + "fb_pivot_stand_l", PivotRight = HA + "fb_pivot_stand_r",
                StrideScale = 1.2f, HipSinkMax = 0.22f, FlightGround = 0.75f, Footfall = 1.1f, BreathDeg = 0.6f,
                GunArm = new[] { "bip01 l upperarm", "bip01 r upperarm" },   // the cannon is held in both hands: both climb
            };
            var a = p.Actions;
            a["hmelee1"] = new Dow2Action { Clip = HA + "fb_melee_attack_01", Start = 0.35f, Hit = 1.0f, Fade = 0.15f, Windup = 1.45f, HitHold = 0.08f, Follow = 1.5f, Impact = 0.7f, LegsMove = true };
            a["hmelee2"] = new Dow2Action { Clip = HA + "fb_melee_attack_02", Start = 0.35f, Hit = 1.0f, Fade = 0.15f, Windup = 1.45f, HitHold = 0.08f, Follow = 1.5f, Impact = 0.8f, LegsMove = true };
            a["hmelee3"] = new Dow2Action { Clip = HA + "fb_melee_attack_03", Start = 0.3f, Hit = 1.12f, Fade = 0.15f, Windup = 1.6f, HitHold = 0.12f, Follow = 1.7f, Impact = 1.1f, LegsMove = true };
            a["death"] = new Dow2Action { Clip = HA + "fb_die_normal_b", Random = new[] { HA + "fb_die_normal_b", HA + "fb_die_normal_f", HA + "fb_die_normal_l", HA + "fb_die_normal_r" }, Hold = true, Fade = 0.15f };
            // (no landing clip of its own: the brace pose takes the drop)
            a["land"] = new Dow2Action { Clip = HA + "fb_aim_stand_01", Start = 0f, End = 1.2f, Fade = 0.15f };
            a["ability"] = Terminator.Actions["ability"];
            return p;
        }

        /// <summary>
        /// The Assault Terminator (thunder hammer and storm shield, DoW II's sm_terminator_assault): DoW II's melee_hammer_shield
        /// stance, the shield held forward. The hammer comes down slow and enormous: long gathered wind-ups, a long hold on the
        /// blow, a heavy settle. Hits measured: overhead 1.00 s, sweep 1.00 s, leaping slam 1.33 s, shield bash 1.00 s.
        /// </summary>
        static Dow2AnimProfile MakeHammer()
        {
            var p = new Dow2AnimProfile
            {
                Idle = HS + "fb_melee_idle_01", IdleVariants = new[] { HS + "fb_melee_idle_02", HS + "fb_melee_idle_03" },
                RelaxedIdles = new[] { HS + "fb_melee_idle_01", HS + "fb_melee_idle_02", HS + "fb_melee_idle_03", HS + "fb_melee_idle_04", HS + "fb_melee_idle_05", HS + "fb_melee_idle_06" },
                Run = HS + "fb_run_01", Sprint = HS + "fb_sprint_01", PivotLeft = HS + "fb_pivot_stand_l", PivotRight = HS + "fb_pivot_stand_r",
                StrideScale = 1.2f, HipSinkMax = 0.22f, FlightGround = 0.7f, Footfall = 1.05f,
                GunArm = new string[0],
            };
            var a = p.Actions;
            a["hammer1"] = new Dow2Action { Clip = HS + "fb_melee_attack_01", Start = 0.3f, Hit = 1.0f, Fade = 0.16f, Windup = 1.7f, HitHold = 0.15f, Follow = 1.8f, Impact = 1.3f, LegsMove = true };
            a["hammer2"] = new Dow2Action { Clip = HS + "fb_melee_attack_05", Start = 0.35f, Hit = 1.0f, Fade = 0.16f, Windup = 1.6f, HitHold = 0.13f, Follow = 1.7f, Impact = 1.1f, LegsMove = true };
            a["hammer_slam"] = new Dow2Action { Clip = HS + "fb_weaponskill_01", Start = 0.1f, Hit = 1.33f, Fade = 0.14f, Windup = 1.8f, HitHold = 0.18f, Follow = 1.9f, Impact = 2f };
            a["shield_bash"] = new Dow2Action { Clip = HS + "fb_melee_attack_02", Start = 0.4f, Hit = 1.0f, Fade = 0.14f, Windup = 1.3f, HitHold = 0.08f, Follow = 1.4f, Impact = 0.8f, LegsMove = true };
            a["death"] = new Dow2Action { Clip = HS + "fb_die_normal_b", Random = new[] { HS + "fb_die_normal_b", HS + "fb_die_normal_f", HS + "fb_die_normal_l", HS + "fb_die_normal_r" }, Hold = true, Fade = 0.15f };
            // the drop: the end of the leaping slam (he lands hammer-first)
            a["land"] = new Dow2Action { Clip = HS + "fb_weaponskill_01", Start = 1.2f, Hit = 1.33f, Fade = 0.12f, HitHold = 0.1f, Follow = 1.6f };
            // the teleport: the slam's crouch (its lowest point 0.6 s in from 0.4, as the power-fist ability's is from 0)
            a["ability"] = new Dow2Action { Clip = HS + "fb_weaponskill_01", Start = 0.4f, Hit = 1.0f, Fade = 0.12f, Windup = 1.2f, Follow = 1.4f };
            return p;
        }

        /// <summary>
        /// The lightning-claw Terminator: DoW II arms claws in the power-fist stance (sm_wp2_lightning_claw_epic: melee_powerfist),
        /// whose quick strikes are its claw rakes. Fast, raking, little hold; the finisher drives both claws in.
        /// </summary>
        static Dow2AnimProfile MakeClaws()
        {
            var p = new Dow2AnimProfile
            {
                Idle = PF + "fb_idle_stand_01", IdleVariants = new[] { PF + "fb_idle_stand_02", PF + "fb_idle_stand_03" },
                RelaxedIdles = Terminator.RelaxedIdles,
                Run = PF + "fb_run_01", Sprint = PF + "fb_sprint_01", PivotLeft = PF + "fb_pivot_stand_l", PivotRight = PF + "fb_pivot_stand_r",
                StrideScale = 1.2f, HipSinkMax = 0.22f, FlightGround = 0.7f, Footfall = 0.95f,
                GunArm = new string[0],
            };
            var a = p.Actions;
            a["claw1"] = new Dow2Action { Clip = PF + "fb_melee_claw_01", Hit = 0.45f, Fade = 0.1f, Windup = 1.2f, HitHold = 0.035f, Follow = 1.3f, Impact = 0.3f, LegsMove = true };
            a["claw2"] = new Dow2Action { Clip = PF + "fb_melee_claw_02", Hit = 0.47f, Fade = 0.1f, Windup = 1.2f, HitHold = 0.035f, Follow = 1.3f, Impact = 0.3f, LegsMove = true };
            a["claw3"] = new Dow2Action { Clip = PF + "fb_melee_attack_03", Start = 0.45f, Hit = 1.12f, Fade = 0.14f, Windup = 1.5f, HitHold = 0.09f, Follow = 1.6f, Impact = 0.9f, LegsMove = true };
            a["claw_uppercut"] = new Dow2Action { Clip = PF + "fb_weaponskill_01", Hit = 1.27f, Fade = 0.12f, Windup = 1.5f, HitHold = 0.1f, Follow = 1.6f, Impact = 1f };
            a["death"] = Terminator.Actions["death"]; a["land"] = Terminator.Actions["land"]; a["ability"] = Terminator.Actions["ability"];
            return p;
        }

        /// <summary>An action by key: the given profile's own first, then any profile's (the keys of the stances are distinct).</summary>
        static Dow2Action FindAction(string key, Dow2AnimProfile prefer)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (prefer != null && prefer.Actions.TryGetValue(key, out var a)) return a;
            if (Terminator.Actions.TryGetValue(key, out a)) return a;
            foreach (var p in Named.Values) if (p.Actions.TryGetValue(key, out a)) return a;
            return null;
        }

        static Dow2AnimProfile MakeTerminator()
        {
            var p = new Dow2AnimProfile
            {
                // the stand idle is the pose the fire and fist clips start and end on (the combat_stand loops squat 0.27 m every 3 s)
                Idle = PF + "fb_idle_stand_01",
                IdleVariants = new[] { PF + "fb_idle_stand_02", PF + "fb_idle_stand_03" },
                RelaxedIdles = new[] { PF + "fb_idle_stand_01", PF + "fb_idle_stand_02", PF + "fb_idle_stand_03", PF + "fb_idle_stand_04", PF + "fb_idle_stand_05" },
                Run = PF + "fb_run_01", Sprint = PF + "fb_sprint_01",
                PivotLeft = PF + "fb_pivot_stand_l", PivotRight = PF + "fb_pivot_stand_r",
                // DoW II has no Terminator walk: its run has an airborne phase at 3 steps/s. Measured offline on fb_run_01
                // (scratchpad dow2/anim2/gait2.py): stride x1.2 and a 0.22 hip sink give 2.5 steps/s with the planted foot
                // reachable ~93% of each step (the rest is the toe lifting off), the bounce turned into a sink into each step.
                StrideScale = 1.2f, HipSinkMax = 0.22f, FlightGround = 0.7f, Footfall = 1f,
            };
            var a = p.Actions;
            // storm bolter: one burst of the standing fire loop (shots every 0.2 s from 0.27 s); the running clip is upper body only.
            // The clip has no recoil of its own: each shot kicks the gun arm (Kick).
            a["fire"] = new Dow2Action { Clip = PF + "fb_fire_stand", MovingClip = PF + "ub_fire_run", Start = 0.2f, End = 0.9f, Hit = 0.27f, Fade = 0.1f, Upper = true };
            // power fist: two quick jabs, then the overhead smash. Hit = the frame the fist stops dead (measured: peak speed
            // then hardest deceleration, hits.py): claw_01 0.45, claw_02 0.47, attack_02 1.00, weaponskill 1.27.
            a["melee1"] = new Dow2Action { Clip = PF + "fb_melee_claw_01", Hit = 0.45f, Fade = 0.15f, Windup = 1.35f, HitHold = 0.06f, Follow = 1.5f, Impact = 0.45f, LegsMove = true };
            a["melee2"] = new Dow2Action { Clip = PF + "fb_melee_claw_02", Hit = 0.47f, Fade = 0.15f, Windup = 1.35f, HitHold = 0.06f, Follow = 1.5f, Impact = 0.5f, LegsMove = true };
            a["melee3"] = new Dow2Action { Clip = PF + "fb_melee_attack_02", Start = 0.2f, Hit = 1.0f, Fade = 0.15f, Windup = 1.6f, HitHold = 0.12f, Follow = 1.7f, Impact = 1.1f, LegsMove = true };
            a["melee_heavy"] = new Dow2Action { Clip = PF + "fb_weaponskill_01", Hit = 1.27f, Fade = 0.12f, Windup = 1.5f, HitHold = 0.12f, Follow = 1.6f, Impact = 1.2f };
            a["melee_slow"] = new Dow2Action { Clip = PF + "fb_melee_attack_01", Start = 0.4f, Hit = 1.0f, Windup = 1.5f, HitHold = 0.1f, Follow = 1.6f, Impact = 1f, LegsMove = true };
            // the ability's crouch bottoms out at 0.60 s (pelvis lowest): that is the moment he vanishes (TeleportStrike times it)
            a["ability"] = new Dow2Action { Clip = PF + "fb_ability_01", Hit = 0.6f, Fade = 0.12f, Windup = 1.2f, Follow = 1.4f };
            // ends with the skill (spin-up 0.5 + 30 rounds 1.5 + 0.3 s): the 3 s clip used to hold the pose after the cannon was put away
            a["fire_assault_cannon"] = new Dow2Action { Clip = HA + "fb_fire_stand", MovingClip = HA + "ub_fire_run", End = 1.8f, Upper = true, Fade = 0.15f };
            // the cannon is brought up and braced while the barrels spin up (the heavy-weapon aim pose)
            a["cannon_brace"] = new Dow2Action { Clip = HA + "fb_aim_stand_01", MovingClip = HA + "ub_aim_run_vert", Start = 0f, End = 0.5f, Upper = true, Fade = 0.2f };
            a["death"] = new Dow2Action { Clip = PF + "fb_die_normal_b", Random = new[] { PF + "fb_die_normal_b", PF + "fb_die_normal_f", PF + "fb_die_normal_l", PF + "fb_die_normal_r" }, Hold = true, Fade = 0.15f };
            // no deploy / drop clip exists: the ability's crouch from just before its lowest point stands in for the pod landing
            // (PlayLanding jolts the body as he touches down; the crouch then takes the weight and he rises, easing out)
            a["land"] = new Dow2Action { Clip = PF + "fb_ability_01", Start = 0.45f, Fade = 0.15f, Follow = 1.4f, Hit = 0.6f };
            // the model agent's first names
            a["fire_storm_bolter"] = a["fire"]; a["melee_1"] = a["melee1"]; a["melee_2"] = a["melee2"]; a["melee_3"] = a["melee3"];
            return p;
        }

        /// <summary>Seconds the action lasts at this speed (0 when unknown), including its impact hold.</summary>
        public static float Length(string action, float speed = 1f, string modelPath = null)
        {
            var a = FindAction(action, ProfileFor(modelPath)); if (a == null) return 0f;
            float end = a.End;
            if (end < 0f) { var c = Dow2Havok.TryLoad(UnitFor(modelPath), a.Clip); end = c != null ? c.Duration : 0f; }
            return Total(a, a.Start, end) / Mathf.Max(0.05f, speed);
        }
        /// <summary>Seconds from the action's start to its impact / first shot at this speed (-1 when it has none). The wind-up
        /// easing keeps this exact: the blow lands when the gameplay hit does.</summary>
        public static float HitTime(string action, float speed = 1f)
        {
            var a = FindAction(action, null); if (a == null || a.Hit < 0f) return -1f;
            return Mathf.Max(0f, a.Hit - a.Start) / Mathf.Max(0.05f, speed);
        }
        internal static Dow2AnimProfile ProfileFor(string modelPath) => modelPath != null && Profiles.TryGetValue(modelPath.Replace('\\', '/'), out var p) ? p : Terminator;
        static string UnitFor(string modelPath) => string.IsNullOrEmpty(modelPath) ? "art/race_marine/troops/terminator/terminator.model" : modelPath;

        // ---------------- action timing ----------------
        const float HoldRate = 0.1f;    // clip speed during the impact hold
        static bool Shaped(Dow2Action a, float start, float end) => a.Hit > start && a.Hit < end;
        /// <summary>Progress units (clip seconds at speed 1) the action takes from start to end.</summary>
        static float Total(Dow2Action a, float start, float end)
        {
            float t = Mathf.Max(0f, end - start);
            return Shaped(a, start, end) ? t + a.HitHold * (1f - HoldRate) : t;
        }
        /// <summary>Clip time after u progress units: eased wind-up, near-frozen impact, eased recovery.</summary>
        static float Warp(Dow2Action a, float start, float end, float u)
        {
            if (!Shaped(a, start, end)) return start + u;
            float w = a.Hit - start, h = a.HitHold;
            if (u < w) return start + w * Mathf.Pow(Mathf.Max(0f, u) / w, Mathf.Max(0.2f, a.Windup));
            if (u < w + h) return a.Hit + (u - w) * HoldRate;
            float h2 = h * HoldRate, rest = end - a.Hit - h2;
            if (rest <= 1e-4f) return end;
            float x = Mathf.Clamp01((u - w - h) / rest);
            return a.Hit + h2 + rest * (1f - Mathf.Pow(1f - x, Mathf.Max(0.2f, a.Follow)));
        }

        // ---------------- attach ----------------
        /// <summary>Adds (once) the animator to a GameObject carrying a Dow2Rig. body may be null (lobby model: it just idles).</summary>
        public static Dow2Animator Attach(GameObject rig, CharacterBody body)
        {
            if (rig == null) return null;
            var r = rig.GetComponent<Dow2Rig>();
            if (r) r.EnsureBones();     // an instantiated copy rebuilds its dictionary from the serialized bone list
            if (!r || r.Bones == null || r.Bones.Count == 0) { Plugin.Log.LogWarning("Dow2Animator: " + rig.name + " has no Dow2Rig bones"); return null; }
            var an = rig.GetComponent<Dow2Animator>();
            if (!an) an = rig.AddComponent<Dow2Animator>();
            var bones = rig.GetComponent<Dow2Rig>();
            if (bones) { bones.EnsureBones(); Tread.On(rig, n => bones.Bones.TryGetValue(n, out var t) ? t : null); }
            try { an.Init(r, body); an.PoseFirst(); }
            catch (Exception e) { Plugin.Log.LogWarning("Dow2Animator: " + e); }
            return an;
        }

        // ---------------- state ----------------
        Dow2Rig rig; CharacterBody body; bool hadBody; float lookBody; Dow2AnimProfile prof; string unit;
        bool[] driven;                  // bones some played clip has a track for (or the IK moves): the others are never written
        Transform[] bones; int[] parent; int n;
        Vector3[] bindP, bindS; Quaternion[] bindR;
        Vector3[] P, S, outP, outS, snapP, snapS, tP, tS, t2P, t2S, lP, lS, gp, gs, preP, preS; Quaternion[] R, preR, outR, snapR, tR, t2R, lR, gr;
        Quaternion[] baseR;             // root bones: their parent's rotation in the rig root's space
        bool[] upperMask, lowerMask, fadeMask; bool hasOut;
        int rootB = -1, legB = -1, upperRootB = -1, neckB = -1, headB = -1; int[] aimB, clavB, gunB;
        readonly Dictionary<Dow2HavokClip, int[]> maps = new Dictionary<Dow2HavokClip, int[]>();
        readonly Dictionary<string, Dow2HavokClip> clips = new Dictionary<string, Dow2HavokClip>(StringComparer.OrdinalIgnoreCase);
        readonly System.Random rng = new System.Random();

        Dow2HavokClip idle, run, sprint; float idleT, phase, runGround, sprintGround;
        float speed, moveAngle, twist, runW, sprintW, aimW, aimYaw, aimPitch, fadeT = 1f, fadeDur = 0.12f, lastFire = -10f, clock;
        bool reverse, dead; Vector3 lastPos, moved; bool havePos;
        float yawLast, yawRate; bool haveYaw;

        sealed class Playing { public Dow2Action A; public Dow2HavokClip Clip, Moving; public float U, Total, T, Start, End, Speed; public bool Upper, HitDone; }
        Playing upper, full, pivot;
        float pivotNext, legMoveW;

        // the legs: chains, the clip's floor and each foot's planted part of the stride
        struct Leg { public Vector3 Fix, At0; public int A, B, C; public float W0, W1; public bool Locked, Was, HaveKnee; public float LockW; public Vector3 Lock, KneeLocal; }
        Leg[] legs; bool legsOk; Transform space; int topB = -1; float floorH, legMax, hipSink;

        // the body's weight: damped springs kicked by footfalls, blows and shots
        struct Spring
        {
            public float X, V;
            public void Step(float dt, float w, float z) { int k = Mathf.Max(1, Mathf.CeilToInt(dt / 0.008f)); float h = dt / k; for (int i = 0; i < k; i++) { V += (-w * w * X - 2f * z * w * V) * h; X += V * h; } }
        }
        Spring sink, bow, arms, recoil;
        float headYaw, headPitch, glance, glancePitch, glanceNext;

        public bool Dead => dead;
        public float Speed => speed;
        /// <summary>How far he is into his run (0: standing, 1: running).</summary>
        public float RunWeight => runW;
        /// <summary>A swarm creature: no leg IK, and posed one frame in four while none of it is on screen (time is carried over).</summary>
        public bool Light;
        float owed; int skip;
        /// <summary>The run's foot-plant speed in world units per second at the rig's current scale (stride lengthening included).</summary>
        public float RunSpeedWorld => runGround * prof.StrideScale * WorldScale;

        void Init(Dow2Rig r, CharacterBody b)
        {
            body = b; hadBody |= b != null;
            if (!b) FindModelBody();
            if (rig == r && bones != null) return;
            rig = r; unit = UnitFor(r.ModelPath);
            prof = !string.IsNullOrEmpty(r.AnimProfile) && Named.TryGetValue(r.AnimProfile, out var np) ? np : ProfileFor(r.ModelPath);

            // bones in parent-first order (depth-first walk of the hierarchy, keeping the rig's named bones)
            var list = new List<Transform>(); var par = new List<int>();
            var set = new HashSet<Transform>(r.Bones.Values);
            set.Remove(transform);     // the rig root itself is never driven (it carries the mirror and the placement)
            Walk(transform, -1, set, list, par);
            bones = list.ToArray(); parent = par.ToArray(); n = bones.Length;
            bindP = new Vector3[n]; bindR = new Quaternion[n]; bindS = new Vector3[n]; baseR = new Quaternion[n];
            P = new Vector3[n]; R = new Quaternion[n]; S = new Vector3[n]; outP = new Vector3[n]; outR = new Quaternion[n]; outS = new Vector3[n];
            legP = new Vector3[n]; legR = new Quaternion[n]; fadeWay = new Quaternion[n]; legWay = new Quaternion[n]; preP = new Vector3[n]; preR = new Quaternion[n]; preS = new Vector3[n];
            snapP = new Vector3[n]; snapR = new Quaternion[n]; snapS = new Vector3[n]; tP = new Vector3[n]; tR = new Quaternion[n]; tS = new Vector3[n];
            t2P = new Vector3[n]; t2R = new Quaternion[n]; t2S = new Vector3[n]; lP = new Vector3[n]; lR = new Quaternion[n]; lS = new Vector3[n];
            gp = new Vector3[n]; gr = new Quaternion[n]; gs = new Vector3[n];
            upperMask = new bool[n]; lowerMask = new bool[n]; fadeMask = new bool[n]; driven = new bool[n];
            var inv = Quaternion.Inverse(transform.rotation);
            for (int i = 0; i < n; i++)
            {
                bindP[i] = bones[i].localPosition; bindR[i] = bones[i].localRotation; bindS[i] = bones[i].localScale;
                baseR[i] = parent[i] < 0 && bones[i].parent != null ? inv * bones[i].parent.rotation : Quaternion.identity;
            }
            rootB = Index(prof.RootBone); legB = Index(prof.LegRoot); upperRootB = Index(prof.UpperRoot);
            neckB = Index(prof.Neck); headB = Index(prof.Head);
            aimB = Array.ConvertAll(prof.AimBones, Index); clavB = Array.ConvertAll(prof.Clavicles, Index); gunB = Array.ConvertAll(prof.GunArm, Index);
            for (int i = 0; i < n; i++)
                for (int k = i; k >= 0; k = parent[k])
                {
                    if (k == upperRootB) { upperMask[i] = true; break; }
                    if (k == legB) { lowerMask[i] = true; break; }
                }

            idle = Clip(!body && prof.RelaxedIdles.Length > 0 ? prof.RelaxedIdles[0] : prof.Idle);
            run = Clip(prof.Run); sprint = Clip(prof.Sprint);
            runGround = run != null ? MeasureGroundSpeed(run, prof.RunSpeedRef) : prof.RunSpeedRef;
            sprintGround = sprint != null ? MeasureGroundSpeed(sprint, prof.SprintSpeedRef) : prof.SprintSpeedRef;
            try { SetupLegs(); } catch (Exception e) { legsOk = false; Plugin.Log.LogWarning("Dow2Animator legs: " + e.Message); }
            var untracked = new List<string>();
            if (run != null) { var rm = Map(run); for (int i = 0; i < n; i++) if (rm[i] < 0) untracked.Add(bones[i].name); }
            Plugin.Log.LogInfo($"Dow2Animator on {name}: {n} bones, body {(b ? b.name : "none")}, run {runGround:0.00} u/s (stride x{prof.StrideScale:0.00}), sprint {sprintGround:0.00} u/s (x scale {WorldScale:0.000}), " +
                $"idle {(idle != null ? idle.Key : "none")}; legs {(legsOk ? $"ok, floor {floorH:0.000}, reach {legMax:0.000}, steps L {legs[0].W0:0.00}-{legs[0].W1:0.00} R {legs[1].W0:0.00}-{legs[1].W1:0.00}" : "no IK")}; " +
                $"bones without a run track ({untracked.Count}): {string.Join(", ", untracked)}");
        }

        static void Walk(Transform t, int p, HashSet<Transform> set, List<Transform> list, List<int> par)
        {
            int me = p;
            if (set.Contains(t)) { me = list.Count; list.Add(t); par.Add(p); }
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), me, set, list, par);
        }
        int Index(string bone)
        {
            if (bone == null || !rig.Bones.TryGetValue(bone, out var t)) return -1;
            return Array.IndexOf(bones, t);
        }

        /// <summary>The leg chains, the run's floor height and each foot's planted window, measured on the run clip itself.</summary>
        void SetupLegs()
        {
            legsOk = false;
            if (run == null || rootB < 0) return;
            legs = new Leg[2];
            var names = new[] { prof.LegL, prof.LegR };
            for (int k = 0; k < 2; k++)
            {
                if (names[k] == null || names[k].Length < 3) return;
                int a = Index(names[k][0]), b = Index(names[k][1]), c = Index(names[k][2]);
                if (a < 0 || b < 0 || c < 0 || parent[b] != a || parent[c] != b) return;
                legs[k].A = a; legs[k].B = b; legs[k].C = c;
            }
            topB = legs[0].A; while (parent[topB] >= 0) topB = parent[topB];
            int top2 = legs[1].A; while (parent[top2] >= 0) top2 = parent[top2];
            if (top2 != topB) return;
            space = bones[topB].parent != null ? bones[topB].parent : transform;
            Vector3 up = UpS(), fwd = FwdS(0f);

            const int M = 48;
            var h = new float[2, M]; var z = new float[2, M]; float lmax = 0f;
            floorH = float.MaxValue;
            for (int m = 0; m < M; m++)
            {
                SampleInto(run, m * run.Duration / M, true, P, R, S);
                FK();
                for (int k = 0; k < 2; k++)
                {
                    h[k, m] = Vector3.Dot(gp[legs[k].C], up);
                    z[k, m] = Vector3.Dot(gp[legs[k].C] - gp[legs[k].A], fwd);
                    floorH = Mathf.Min(floorH, h[k, m]);
                    if (m == 0) lmax = Mathf.Max(lmax, (gp[legs[k].B] - gp[legs[k].A]).magnitude + (gp[legs[k].C] - gp[legs[k].B]).magnitude);
                }
            }
            legMax = lmax * 0.995f;
            // a foot is planted where it is low (bottom quarter of its height range) and travelling backward
            for (int k = 0; k < 2; k++)
            {
                float hi = float.MinValue; for (int m = 0; m < M; m++) hi = Mathf.Max(hi, h[k, m]);
                float band = floorH + 0.25f * (hi - floorH);
                var c = new bool[M];
                for (int m = 0; m < M; m++) c[m] = h[k, m] <= band && z[k, (m + 1) % M] <= z[k, m] + 1e-4f;
                int st = -1;
                for (int m = 0; m < M; m++) if (c[m] && !c[(m + M - 1) % M]) { st = m; break; }
                if (st < 0) return;
                int len = 0; while (len < M && c[(st + len) % M]) len++;
                legs[k].W0 = st / (float)M; legs[k].W1 = (st + len) / (float)M;
            }
            Bind(P, R, S);
            legsOk = legMax > 1e-3f;
        }

        /// <summary>Its idle at once, before anyone sees the arms-out shape the model is built in (the first animated frame comes after the first drawn one).</summary>
        void PoseFirst()
        {
            if (hasOut || bones == null || idle == null) return;
            SampleInto(idle, idleT, true, P, R, S);
            for (int i = 0; i < n; i++)
            {
                if (float.IsNaN(P[i].x + P[i].y + P[i].z + R[i].x + R[i].y + R[i].z + R[i].w + S[i].x + S[i].y + S[i].z)) { P[i] = bindP[i]; R[i] = bindR[i]; S[i] = bindS[i]; }
                preP[i] = outP[i] = P[i]; preR[i] = outR[i] = R[i]; preS[i] = outS[i] = S[i];
                if (!driven[i]) continue;
                bones[i].localPosition = P[i]; bones[i].localRotation = R[i]; bones[i].localScale = S[i];
            }
            hasOut = true;
        }

        Dow2HavokClip Clip(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (clips.TryGetValue(key, out var c)) return c;
            try { c = Dow2Havok.TryLoad(unit, key); } catch (Exception e) { Plugin.Log.LogWarning("Dow2Animator clip " + key + ": " + e.Message); c = null; }
            if (c == null) Plugin.Log.LogWarning("Dow2Animator: missing clip " + key);
            clips[key] = c;
            return c;
        }

        // rig bone -> clip track (-1: no track), cached per clip
        int[] Map(Dow2HavokClip c)
        {
            if (maps.TryGetValue(c, out var m)) return m;
            m = new int[n];
            for (int i = 0; i < n; i++) m[i] = c.TrackOf(bones[i].name);
            maps[c] = m;
            if (driven != null) for (int i = 0; i < n; i++) if (m[i] >= 0) driven[i] = true;
            return m;
        }

        /// <summary>The planted foot's speed in clip units per second: the median horizontal speed of the lowest foot while it is near the floor.</summary>
        public static float MeasureGroundSpeed(Dow2HavokClip c, float fallback)
        {
            try
            {
                var sk = c.Skeleton; int nb = sk.Bones.Length; var feet = new List<int>();
                for (int b = 0; b < nb; b++) if (sk.Bones[b].IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0) feet.Add(b);
                if (feet.Count == 0 || c.Frames < 3) return fallback;
                int frames = c.Frames; var pos = new Vector3[frames, feet.Count];
                var wp = new Vector3[nb]; var wr = new Quaternion[nb];
                for (int f = 0; f < frames; f++)
                {
                    for (int b = 0; b < nb; b++)
                    {
                        Vector3 lp = sk.RefTranslation(b); Quaternion lr = sk.RefRotation(b);
                        int tr = c.TrackOf(sk.Bones[b]); if (tr >= 0) { lp = c.Translation(f, tr); lr = c.Rotation(f, tr); }
                        int p = sk.Parents[b];
                        if (p < 0) { wp[b] = lp; wr[b] = lr; } else { wp[b] = wp[p] + wr[p] * lp; wr[b] = wr[p] * lr; }
                    }
                    for (int k = 0; k < feet.Count; k++) pos[f, k] = wp[feet[k]];
                }
                float minY = float.MaxValue, maxY = float.MinValue;
                foreach (var v in pos) { minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y); }
                float band = minY + Mathf.Max(0.02f, (maxY - minY) * 0.2f);
                var sp = new List<float>(); float dt = c.Duration / (frames - 1);
                for (int f = 0; f + 1 < frames; f++)
                    for (int k = 0; k < feet.Count; k++)
                    {
                        Vector3 a = pos[f, k], b2 = pos[f + 1, k];
                        if (a.y > band || b2.y > band) continue;
                        float dx = b2.x - a.x, dz = b2.z - a.z;
                        sp.Add(Mathf.Sqrt(dx * dx + dz * dz) / dt);
                    }
                if (sp.Count < 2) return fallback;
                sp.Sort(); float med = sp[sp.Count / 2];
                return med > 0.1f ? med : fallback;
            }
            catch { return fallback; }
        }

        float WorldScale
        {
            get
            {
                var t = rootB >= 0 ? bones[rootB].parent : transform;
                if (t == null) t = transform;
                float s = Mathf.Abs(t.lossyScale.y);
                return s > 1e-4f ? s : 1f;
            }
        }

        // ---------------- public actions ----------------
        public void PlayAction(string key, float speed = 1f, bool upperOnly = false)
        {
            if (dead || bones == null || string.IsNullOrEmpty(key)) return;
            var a = FindAction(key, prof) ?? new Dow2Action { Clip = key.Replace('/', '\\'), Upper = upperOnly };
            Begin(a, speed, upperOnly || a.Upper);
        }

        public void PlayDeath()
        {
            if (dead || bones == null) return;
            var a = FindAction("death", prof); if (a == null) return;
            if (a.Random != null && a.Random.Length > 0) a = new Dow2Action { Clip = a.Random[rng.Next(a.Random.Length)], Hold = true, Fade = a.Fade };
            dead = true; upper = null; pivot = null;
            for (int k = 0; legs != null && k < legs.Length; k++) { legs[k].Locked = false; legs[k].LockW = 0f; }
            Begin(a, 1f, false);
        }

        public void PlayLanding()
        {
            if (dead || bones == null) return;
            var a = FindAction("land", prof); if (a != null) Begin(a, 1f, false);
            Impact(1.3f);
        }

        /// <summary>Lets go of a held full-body action (a leap's pose once he is down): it fades back into the stride or the stance.</summary>
        public void Release(float fade = 0.2f)
        {
            if (dead || full == null) return;
            full = null; BeginFade(fade, false);
        }

        /// <summary>A bone turned further about one of its own axes after the clips have posed it (degrees): a cannon's spinning barrels,
        /// which the firing clips hold.</summary>
        public void Spin(Transform bone, Vector3 axis, float degrees) { spinBone = bone; spinAxis = axis; spinBy = degrees; }
        Transform spinBone; Vector3 spinAxis; float spinBy;

        /// <summary>A shot's kick: the gun arm climbs and the torso rocks back, then settles (strength 1: a storm bolter round).</summary>
        public void Kick(float strength = 1f)
        {
            if (dead || bones == null) return;
            recoil.V -= 260f * strength; bow.V -= 45f * strength;
        }

        /// <summary>
        /// Switches the rig to another profile (another weapon stance of the same skeleton: a hero whose loadout put a different
        /// weapon in his hands). Locomotion clips, the stride measurement and the leg setup follow; the pose fades across.
        /// </summary>
        public void SetProfile(string name)
        {
            if (bones == null || string.IsNullOrEmpty(name) || !Named.TryGetValue(name, out var p) || p == prof) return;
            prof = p;
            idle = Clip(p.Idle); run = Clip(p.Run); sprint = Clip(p.Sprint); idleT = 0f;
            runGround = run != null ? MeasureGroundSpeed(run, p.RunSpeedRef) : p.RunSpeedRef;
            sprintGround = sprint != null ? MeasureGroundSpeed(sprint, p.SprintSpeedRef) : p.SprintSpeedRef;
            neckB = Index(p.Neck); headB = Index(p.Head);
            aimB = Array.ConvertAll(p.AimBones, Index); clavB = Array.ConvertAll(p.Clavicles, Index); gunB = Array.ConvertAll(p.GunArm, Index);
            try { SetupLegs(); } catch (Exception e) { legsOk = false; Plugin.Log.LogWarning("Dow2Animator legs (" + name + "): " + e.Message); }
            upper = null; full = null; pivot = null;
            BeginFade(0.3f, false);
        }

        /// <summary>This rig's own timing of an action (its profile first): seconds it lasts, and seconds to its blow (-1: none).</summary>
        public float LengthOf(string key, float speed = 1f)
        {
            var a = FindAction(key, prof); if (a == null) return 0f;
            float end = a.End >= 0f ? a.End : (Clip(a.Clip)?.Duration ?? 0f);
            return Total(a, a.Start, end) / Mathf.Max(0.05f, speed);
        }
        public float HitOf(string key, float speed = 1f)
        {
            var a = FindAction(key, prof); if (a == null || a.Hit < 0f) return -1f;
            return Mathf.Max(0f, a.Hit - a.Start) / Mathf.Max(0.05f, speed);
        }
        /// <summary>Whether this rig's own profile has the action (another profile's same-named action is not its own).</summary>
        public bool Has(string key) => prof != null && prof.Actions.ContainsKey(key ?? "");

        /// <summary>A heavy jolt through the body (landing, a blow struck, arriving from a teleport): the hips give, the torso bows, the arms swing.</summary>
        public void Impact(float strength = 1f)
        {
            if (dead || bones == null) return;
            sink.V += 2.2f * strength; bow.V += 90f * strength; arms.V += 120f * strength;
        }

        void Begin(Dow2Action a, float spd, bool up)
        {
            var c = Clip(a.Clip); if (c == null) return;
            var p = new Playing { A = a, Clip = c, Moving = up && a.MovingClip != null ? Clip(a.MovingClip) : null, Speed = Mathf.Max(0.05f, spd), Upper = up };
            p.Start = Mathf.Clamp(a.Start, 0f, c.Duration);
            p.End = a.End < 0f ? c.Duration : Mathf.Min(a.End, c.Duration);
            p.Total = Total(a, p.Start, p.End); p.U = 0f; p.T = p.Start;
            Map(c); if (p.Moving != null) Map(p.Moving);
            if (up) { upper = p; lastFire = clock; } else { full = p; pivot = null; }
            BeginFade(a.Fade, up);
        }

        void BeginFade(float dur, bool upperOnly)
        {
            if (!hasOut) return;
            // from the clips' pose, before the weight and the leg IK went on it: those go on again after the blend, and a snapshot that
            // held them already turned the head twice (up to 50 degrees at once) and lengthened the stride twice as every action began
            Array.Copy(preP, snapP, n); Array.Copy(preR, snapR, n); Array.Copy(preS, snapS, n);
            for (int i = 0; i < n; i++) fadeMask[i] = !upperOnly || upperMask[i] || (fadeT < fadeDur && fadeMask[i]);
            fadeDur = Mathf.Max(0.01f, dur); fadeT = 0f;
            Array.Copy(snapR, fadeWay, n);
        }

        /// <summary>The legs alone go over from where they are; what else is fading keeps its own time.</summary>
        void FadeLegs(float dur)
        {
            if (!hasOut) return;
            Array.Copy(preP, legP, n); Array.Copy(preR, legR, n); legT = 0f; legDur = Mathf.Max(0.01f, dur);
            Array.Copy(legR, legWay, n);
        }
        Vector3[] legP; Quaternion[] legR; float legT = 1f, legDur = 1f;

        /// <summary>
        /// Where each bone was last headed in a blend. The two poses keep moving while they blend, and once they are half a turn apart
        /// the short way between them changes sides: hips swung 150 degrees in one frame. A blend that set out one way round stays on it.
        /// </summary>
        Quaternion[] fadeWay, legWay;
        static Quaternion Turn(Quaternion from, Quaternion to, float w, ref Quaternion way)
        {
            if (Quaternion.Dot(to, way) < 0f) to = new Quaternion(-to.x, -to.y, -to.z, -to.w);
            way = to;
            float th = Mathf.Acos(Mathf.Clamp(Quaternion.Dot(from, to), -1f, 1f)), s = Mathf.Sin(th);
            if (s < 1e-4f) return Quaternion.Slerp(from, to, w);
            float a = Mathf.Sin((1f - w) * th) / s, b = Mathf.Sin(w * th) / s;
            return new Quaternion(a * from.x + b * to.x, a * from.y + b * to.y, a * from.z + b * to.z, a * from.w + b * to.w);
        }

        // ---------------- per frame ----------------
        /// <summary>The body this model belongs to, through the game's CharacterModel (the model may sit apart from its body).</summary>
        bool FindModelBody()
        {
            var cm = GetComponentInParent<CharacterModel>();
            var b = cm ? cm.body : null;
            if (!b) return false;
            body = b; hadBody = true;
            // a body's model idles in combat stance from the start (the relaxed idles are the lobby's)
            if (prof != null && idle != null && Array.IndexOf(prof.RelaxedIdles, idle.Key) >= 0) { var c = Clip(prof.Idle); if (c != null && c != idle) { idle = c; idleT = 0f; BeginFade(0.2f, false); } }
            Plugin.Log.LogInfo("Dow2Animator: found body " + b.name + " through its CharacterModel");
            return true;
        }

        /// <summary>One line of what the animator is doing (diagnostics).</summary>
        public string DebugState()
        {
            string act(Playing p) => p == null ? "-" : $"{Short(p.Clip.Key)}@{p.T:0.00}/{p.End:0.00}x{p.Speed:0.00}";
            string lk = legs == null ? "-" : $"{legs[0].LockW:0.0}/{legs[1].LockW:0.0}";
            return $"body {(body ? "y" : "n")} spd {speed:0.00} ref {RunSpeedWorld:0.00} runW {runW:0.00} sprW {sprintW:0.00} phase {phase:0.00} rate {lastRate:0.00}c/s twist {twist:0} rev {(reverse ? 1 : 0)} " +
                $"move {moveAngle:0} idle {(idle != null ? Short(idle.Key) : "-")} upper {act(upper)} full {act(full)} pivot {act(pivot)} aimW {aimW:0.00} yaw {aimYaw:0} pitch {aimPitch:0} " +
                $"sink {hipSink:0.000}+{sink.X:0.000} locks {lk} fade {(fadeT < fadeDur ? 1 : 0)} dead {(dead ? 1 : 0)}";
        }
        float lastRate;
        static string Short(string key) { int i = key.LastIndexOfAny(new[] { '/', (char)92 }); return i >= 0 ? key.Substring(i + 1) : key; }

        void LateUpdate()
        {
            if (bones == null) return;
            float dt = Time.deltaTime; if (dt <= 0f) return;
            if (Light)
            {
                owed += dt;
                bool seen = false;
                if (rig && rig.Renderers != null) foreach (var r in rig.Renderers) if (r && r.isVisible) { seen = true; break; }
                if (!seen && ++skip < 4) return;
                skip = 0; dt = owed; owed = 0f;
            }
            dt = Mathf.Min(dt, Light ? 0.3f : 0.1f);   // (a skipped swarm creature's owed time is kept, or it fell behind its clips)
            clock += dt;
            if (!hadBody && clock >= lookBody) { lookBody = clock + 0.5f; FindModelBody(); }
            ReadBody(dt);
            if (hadBody && !dead && (!body || (body.healthComponent && !body.healthComponent.alive))) PlayDeath();

            Locomotion(dt);
            AdvanceActions(dt);

            // legs toward the move direction (not under a full-body action)
            float fullW = full != null ? 1f - legMoveW : 0f;
            if (legB >= 0 && Mathf.Abs(twist) > 0.01f && fullW < 1f)
            {
                var yaw = Quaternion.AngleAxis(twist * (1f - fullW), Vector3.up);
                Twist(legB, yaw);
                // the root's sway is authored along the stride: turn its horizontal offset with the legs or the planted foot slides
                if (rootB >= 0) { var pc = ParentChar(rootB); var c = pc * P[rootB]; var h = new Vector3(c.x, 0f, c.z); P[rootB] = Quaternion.Inverse(pc) * (yaw * h + new Vector3(0f, c.y, 0f)); }
            }
            // turning on the spot: the pivot steps on the legs
            if (pivot != null && pivot.Clip != null)
            {
                float t = pivot.T, pw = Mathf.Min(1f, (t - pivot.Start) / (0.08f * pivot.Speed), (pivot.End - t) / (0.12f * pivot.Speed)) * Mathf.Clamp01(1f - runW * 3f);
                if (pw > 0f) { SampleInto(pivot.Clip, t, false, tP, tR, tS); BlendLower(tP, tR, tS, Mathf.Clamp01(pw)); }
            }
            bool keepLegs = full != null && full.A.LegsMove;
            if (keepLegs) { Array.Copy(P, lP, n); Array.Copy(R, lR, n); Array.Copy(S, lS, n); }

            if (upper != null) ApplyAction(upper, true);
            Aim(dt);
            if (full != null)
            {
                ApplyAction(full, false);
                if (keepLegs && legMoveW > 0f) BlendLower(lP, lR, lS, legMoveW);
            }

            if (fadeT < fadeDur)
            {
                fadeT += dt; float w = Mathf.SmoothStep(0f, 1f, fadeT / fadeDur);
                for (int i = 0; i < n; i++) if (fadeMask[i])
                    {
                        P[i] = Vector3.LerpUnclamped(snapP[i], P[i], w); S[i] = Vector3.LerpUnclamped(snapS[i], S[i], w);
                        R[i] = Turn(snapR[i], R[i], w, ref fadeWay[i]);
                    }
            }

            if (legT < legDur)
            {
                legT += dt; float w = Mathf.SmoothStep(0f, 1f, legT / legDur);
                for (int i = 0; i < n; i++) if (lowerMask[i]) { P[i] = Vector3.LerpUnclamped(legP[i], P[i], w); R[i] = Turn(legR[i], R[i], w, ref legWay[i]); }
                if (rootB >= 0) P[rootB] = Vector3.LerpUnclamped(legP[rootB], P[rootB], w);   // (the stride's sway turns round with the legs)
            }

            for (int i = 0; i < n; i++)
                if (float.IsNaN(P[i].x + P[i].y + P[i].z + R[i].x + R[i].y + R[i].z + R[i].w)) { P[i] = hasOut ? preP[i] : bindP[i]; R[i] = hasOut ? preR[i] : bindR[i]; S[i] = hasOut ? preS[i] : bindS[i]; }
            Array.Copy(P, preP, n); Array.Copy(R, preR, n); Array.Copy(S, preS, n);
            fullE = Mathf.MoveTowards(fullE, full != null ? 1f : 0f, dt / 0.12f);

            Weight(dt);
            try { if (legsOk && body && !dead && !Light) Legs(dt); } catch (Exception e) { legsOk = false; Plugin.Log.LogWarning("Dow2Animator leg IK off: " + e.Message); }

            for (int i = 0; i < n; i++)
            {
                if (float.IsNaN(P[i].x + P[i].y + P[i].z + R[i].x + R[i].y + R[i].z + R[i].w + S[i].x + S[i].y + S[i].z)) { P[i] = outP[i]; R[i] = outR[i]; S[i] = outS[i]; if (!hasOut) { P[i] = bindP[i]; R[i] = bindR[i]; S[i] = bindS[i]; } }
                outP[i] = P[i]; outR[i] = R[i]; outS[i] = S[i];
                if (!driven[i]) continue;
                var t = bones[i]; t.localPosition = P[i]; t.localRotation = t == spinBone ? R[i] * Quaternion.AngleAxis(spinBy, spinAxis) : R[i]; t.localScale = S[i];
            }
            hasOut = true;
        }

        float fullE;   // a full-body action's hold on the layers over the clips (weight, head, leg IK), eased in and out: at once, they popped
        void ReadBody(float dt)
        {
            Vector3 vel = Vector3.zero, fwd = transform.forward, aim = fwd;
            if (body)
            {
                var m = body.characterMotor;
                var p = body.transform.position;
                // an enemy on a game monster (Light): the Beetle's and the Golem's bodies walk by their own animation's root motion and
                // leave the motor's velocity at zero, so its speed is how far it really went (a teleport is not a step)
                if (m && !Light) vel = m.velocity;
                else if (havePos)
                {
                    var step = (p - lastPos) / dt;
                    if (step.sqrMagnitude < 80f * 80f) moved = Vector3.Lerp(moved, step, 1f - Mathf.Exp(-10f * dt));
                    vel = moved;
                }
                lastPos = p; havePos = true;
                if (body.inputBank) aim = body.inputBank.aimDirection;
            }
            var up = transform.rotation * Vector3.up;
            var flat = Vector3.ProjectOnPlane(vel, up);
            float target = dead ? 0f : flat.magnitude;
            speed = Mathf.MoveTowards(speed, target, 40f * dt);
            // directions in the rig root's own space (it may carry a mirror scale, which flips the sense of yaw)
            var lm = transform.InverseTransformVector(flat); lm.y = 0f;
            if (flat.sqrMagnitude > 0.04f && lm.sqrMagnitude > 1e-8f) moveAngle = Mathf.Atan2(lm.x, lm.z) * Mathf.Rad2Deg;
            var la = transform.InverseTransformVector(aim); la.y = 0f;
            float yawT = la.sqrMagnitude > 1e-8f ? Mathf.Clamp(Mathf.Atan2(la.x, la.z) * Mathf.Rad2Deg, -60f, 60f) : 0f;
            float pitchT = Mathf.Clamp(90f - Mathf.Acos(Mathf.Clamp(Vector3.Dot(aim.normalized, up), -1f, 1f)) * Mathf.Rad2Deg, -50f, 50f);
            // eased so a snapping AI target or a turn never pops the torso
            aimYaw = Mathf.MoveTowards(aimYaw, yawT, 300f * dt); aimPitch = Mathf.MoveTowards(aimPitch, pitchT, 300f * dt);
            // how fast the body is turning (degrees per second, + = to his right), for the pivot steps
            var f = transform.forward; float yawNow = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            if (haveYaw) yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(yawLast, yawNow) / dt, 1f - Mathf.Exp(-10f * dt));
            yawLast = yawNow; haveYaw = true;
        }

        void Locomotion(float dt)
        {
            float scale = WorldScale, refRun = Mathf.Max(0.1f, runGround * prof.StrideScale * scale), refSprint = Mathf.Max(refRun, sprintGround * scale);
            float targetRun = run != null ? Mathf.Clamp01(speed / (refRun * 0.3f)) : 0f;
            // he settles into a stride and out of it: a quick gather from standing, a heavier stop
            runW = Mathf.MoveTowards(runW, targetRun, (targetRun > runW ? 4.5f : 3f) * dt);
            bool sprinting = body && body.isSprinting && sprint != null && !reverse;
            // only when he really moves faster than the run (a sprint flag at run speed, as on the Terminator whose sprint adds no speed, keeps the run)
            float targetSprint = sprinting ? Mathf.Clamp01((speed - refRun * 1.15f) / Mathf.Max(0.1f, refSprint - refRun * 1.15f)) : 0f;
            sprintW = Mathf.MoveTowards(sprintW, targetSprint, 4f * dt);

            // direction: forward run for the front half (with hysteresis), reversed run for the back half; legs turn the rest.
            // Switching crossfades the legs instead of swinging them through 180 degrees.
            float a = moveAngle; bool was = reverse;
            if (!reverse && Mathf.Abs(a) > 110f) reverse = true; else if (reverse && Mathf.Abs(a) < 70f) reverse = false;
            float tw = reverse ? Mathf.DeltaAngle(0f, a + 180f) : a;
            tw = Mathf.Clamp(tw, -90f, 90f) * runW;
            if (was != reverse && runW > 0.2f) { twist = tw; if (full == null) BeginFade(0.22f, false); else if (legMoveW > 0f) FadeLegs(0.22f); }   // (a strike on the move too: the legs flipped round under it in one frame)
            twist = Mathf.MoveTowards(twist, tw, 360f * dt);

            // one stride clock for run and sprint: distance per cycle in world units decides the rate (feet don't skate)
            if (run != null)
            {
                float rd = run.Duration, sd = sprint != null ? sprint.Duration : rd;
                float cycle = Mathf.Lerp(rd, sd, sprintW), dist = Mathf.Lerp(runGround * prof.StrideScale * rd, sprintGround * sd, sprintW) * scale;
                float rate = dist > 1e-3f ? speed / dist : 0f;                       // cycles per second
                rate = Mathf.Clamp(rate, 0.5f / cycle, 3f / cycle);
                lastRate = rate;
                phase += (reverse ? -1f : 1f) * rate * dt;
                phase -= Mathf.Floor(phase);
            }

            // turning on the spot: a pivot step when the body swings round while standing
            if (pivot == null && full == null && !dead && body && runW < 0.15f && Mathf.Abs(yawRate) > 45f && clock >= pivotNext)
            {
                var pc = Clip(yawRate > 0f ? prof.PivotRight : prof.PivotLeft);
                if (pc != null)
                {
                    Map(pc);
                    pivot = new Playing { A = new Dow2Action(), Clip = pc, Speed = Mathf.Clamp(Mathf.Abs(yawRate) / 120f, 0.8f, 1.6f), Start = 0f, End = pc.Duration, T = 0f };
                    pivot.Total = pc.Duration;
                }
            }

            // idle (with variants at loop ends)
            if (idle != null)
            {
                idleT += dt;
                if (idleT >= idle.Duration)
                {
                    idleT -= idle.Duration;
                    var pool = body ? prof.IdleVariants : prof.RelaxedIdles;
                    string next = prof.Idle;
                    if (!body && pool.Length > 0) next = pool[rng.Next(pool.Length)];
                    else if (pool.Length > 0 && rng.Next(4) == 0) next = pool[rng.Next(pool.Length)];
                    var c = Clip(next);
                    if (c != null && c != idle) { idle = c; idleT = 0f; if (full == null) BeginFade(0.4f, false); }
                }
                SampleInto(idle, idleT, true, P, R, S);
            }
            else Bind(P, R, S);
            if (runW > 0f && run != null)
            {
                SampleInto(run, phase * run.Duration, true, tP, tR, tS);
                if (sprintW > 0f && sprint != null) { SampleInto(sprint, phase * sprint.Duration, true, t2P, t2R, t2S); Mix(tP, tR, tS, t2P, t2R, t2S, sprintW, null); }
                // eased blend weight: the stride gathers and settles instead of cross-dissolving linearly
                Mix(P, R, S, tP, tR, tS, Mathf.SmoothStep(0f, 1f, runW), null);
            }
        }

        void AdvanceActions(float dt)
        {
            if (Advance(upper, dt)) upper = null;
            if (Advance(full, dt)) full = null;
            if (pivot != null) { pivot.T += dt * pivot.Speed; if (pivot.T >= pivot.End || runW > 0.4f) { pivot = null; pivotNext = clock + 0.25f; } }
            aimW = Mathf.MoveTowards(aimW, !dead && full == null && (upper != null || clock - lastFire < 1.0f) ? 1f : 0f, 5f * dt);
            legMoveW = Mathf.MoveTowards(legMoveW, full != null && full.A.LegsMove ? Mathf.Clamp01(runW * 1.5f) : 0f, 6f * dt);
        }

        // true when the action has ended (it then fades back out)
        bool Advance(Playing p, float dt)
        {
            if (p == null) return false;
            p.U += dt * p.Speed;
            p.T = Warp(p.A, p.Start, p.End, Mathf.Min(p.U, p.Total));
            if (!p.HitDone && p.A.Hit >= 0f && p.T >= p.A.Hit)
            {
                p.HitDone = true;
                if (p.A.Impact > 0f && !p.Upper) Impact(p.A.Impact * (p.A.Hold ? 0.5f : 1f));
            }
            if (p.U < p.Total) return false;
            if (p.A.Hold) { p.T = p.End; return false; }
            BeginFade(p.A.Fade * 1.6f, p.Upper);
            return true;
        }

        void ApplyAction(Playing p, bool upperLayer)
        {
            float t = Mathf.Min(p.T, p.End);
            SampleInto(p.Clip, t, false, tP, tR, tS);
            var map = maps[p.Clip];
            if (!upperLayer)
            {
                for (int i = 0; i < n; i++) if (map[i] >= 0) { P[i] = tP[i]; R[i] = tR[i]; S[i] = tS[i]; }
                return;
            }
            // standing target: bones the clip leaves alone keep the locomotion
            for (int i = 0; i < n; i++) if (upperMask[i] && map[i] < 0) { tP[i] = P[i]; tR[i] = R[i]; tS[i] = S[i]; }
            // the torso root keeps the action's orientation in character space whatever the hips do
            if (upperRootB >= 0 && rootB >= 0 && parent[upperRootB] == rootB && map[rootB] >= 0 && map[upperRootB] >= 0)
            { tR[upperRootB] = Quaternion.Inverse(R[rootB]) * (tR[rootB] * tR[upperRootB]); tP[upperRootB] = P[upperRootB]; }
            // running: the upper-body run clip (its uncovered bones swing with the run), blended in by run weight
            if (p.Moving != null && runW > 0f)
            {
                SampleInto(p.Moving, Mathf.Min(t, p.Moving.Duration), false, t2P, t2R, t2S);
                var mm = maps[p.Moving];
                for (int i = 0; i < n; i++)
                {
                    if (!upperMask[i]) continue;
                    Vector3 mp = mm[i] >= 0 ? t2P[i] : P[i], ms = mm[i] >= 0 ? t2S[i] : S[i]; Quaternion mr = mm[i] >= 0 ? t2R[i] : R[i];
                    tP[i] = Vector3.LerpUnclamped(tP[i], mp, runW); tS[i] = Vector3.LerpUnclamped(tS[i], ms, runW); tR[i] = Quaternion.SlerpUnclamped(tR[i], mr, runW);
                }
            }
            for (int i = 0; i < n; i++) if (upperMask[i]) { P[i] = tP[i]; R[i] = tR[i]; S[i] = tS[i]; }
        }

        /// <summary>Blends the legs (and the root under them) toward another pose by w, keeping the torso's orientation in
        /// character space (the upper body does not tip when the hips change under it).</summary>
        void BlendLower(Vector3[] sp, Quaternion[] sr, Vector3[] ss, float w)
        {
            if (w <= 0f || rootB < 0) return;
            Quaternion rootOld = R[rootB], spineOld = upperRootB >= 0 ? R[upperRootB] : Quaternion.identity;
            for (int i = 0; i < n; i++)
            {
                if (!lowerMask[i] && i != rootB) continue;
                P[i] = Vector3.LerpUnclamped(P[i], sp[i], w); S[i] = Vector3.LerpUnclamped(S[i], ss[i], w);
                R[i] = Quaternion.SlerpUnclamped(R[i], sr[i], w);
            }
            if (upperRootB >= 0 && parent[upperRootB] == rootB) R[upperRootB] = Quaternion.Inverse(R[rootB]) * (rootOld * spineOld);
        }

        // rotate a bone by a character-space rotation q about its own origin
        void Twist(int b, Quaternion q)
        {
            if (b < 0) return;
            var pc = ParentChar(b);
            R[b] = Quaternion.Inverse(pc) * q * pc * R[b];
        }
        Quaternion ParentChar(int b)
        {
            int p = parent[b];
            if (p < 0) return baseR[b];
            // char rotation of the parent chain
            Quaternion q = Quaternion.identity; int k = p; int guard = 0;
            var chain = stackChain; int len = 0;
            while (k >= 0 && guard++ < 256) { chain[len++] = k; k = parent[k]; }
            q = baseR[chain[len - 1]];
            for (int i = len - 1; i >= 0; i--) q = q * R[chain[i]];
            return q;
        }
        readonly int[] stackChain = new int[256];

        void Aim(float dt)
        {
            if (aimW <= 0.001f || aimB == null) return;
            int cnt = 0; foreach (var b in aimB) if (b >= 0) cnt++;
            if (cnt == 0) return;
            float yaw = aimYaw * aimW / cnt, pitch = -aimPitch * aimW / cnt;
            foreach (var b in aimB)
            {
                if (b < 0) continue;
                // yaw about the character's up, pitch about its (yawed) right
                var q = Quaternion.AngleAxis(yaw, Vector3.up);
                var right = Quaternion.AngleAxis(aimYaw * aimW, Vector3.up) * Vector3.right;
                Twist(b, Quaternion.AngleAxis(pitch, right) * q);
            }
        }

        // ---------------- weight ----------------
        /// <summary>Springs (footfalls, blows, recoil), breathing, the head following the aim. Rotations here; the hip drop is
        /// applied with the leg IK so the feet stay where they are.</summary>
        void Weight(float dt)
        {
            sink.Step(dt, 20f, 0.55f); bow.Step(dt, 15f, 0.5f); arms.Step(dt, 13f, 0.45f); recoil.Step(dt, 30f, 0.45f);
            if (dead) return;
            float bodyW = Mathf.Lerp(1f, 0.5f, fullE);
            // the torso bows with footfalls and blows, rocks back on shots
            if (Mathf.Abs(bow.X) > 0.01f && aimB != null)
            {
                int cnt = 0; foreach (var b in aimB) if (b >= 0) cnt++;
                if (cnt > 0) foreach (var b in aimB) if (b >= 0) Twist(b, Quaternion.AngleAxis(bow.X * bodyW / cnt, Vector3.right));
            }
            // the arms carry on down after a footfall (armour and weapons have weight)
            if (Mathf.Abs(arms.X) > 0.01f && clavB != null) foreach (var b in clavB) Twist(b, Quaternion.AngleAxis(arms.X * 0.5f * bodyW, Vector3.right));
            // the gun arm climbs with each shot
            if (Mathf.Abs(recoil.X) > 0.01f && gunB != null) foreach (var b in gunB) Twist(b, Quaternion.AngleAxis(recoil.X, Vector3.right));

            // breathing: a slow chest swell, strongest standing still
            float breathW = (1f - runW) * Mathf.Lerp(1f, 0.3f, fullE);
            if (breathW > 0.01f && prof.BreathDeg > 0f && aimB != null)
            {
                float s = Mathf.Sin(clock * prof.BreathRate * 2f * Mathf.PI);
                int cnt = 0; foreach (var b in aimB) if (b >= 0) cnt++;
                if (cnt > 0) foreach (var b in aimB) if (b >= 0) Twist(b, Quaternion.AngleAxis(-prof.BreathDeg * s * breathW / cnt, Vector3.right));
                if (clavB != null) foreach (var b in clavB) Twist(b, Quaternion.AngleAxis(-0.6f * s * breathW, Vector3.right));
            }

            // the head: follows the aim the spine has not taken, and glances about when he stands idle
            if (body && headB >= 0)
            {
                bool idleNow = runW < 0.1f && upper == null && full == null && clock - lastFire > 4f;
                if (clock >= glanceNext)
                {
                    glanceNext = clock + 2.5f + (float)rng.NextDouble() * 3.5f;
                    bool look = idleNow && rng.Next(3) > 0;
                    glance = look ? ((float)rng.NextDouble() * 2f - 1f) * 28f : 0f;
                    glancePitch = look ? ((float)rng.NextDouble() * 12f - 8f) : 0f;
                }
                if (!idleNow) { glance = 0f; glancePitch = 0f; }
                float wHead = Mathf.Lerp(1f, legMoveW, fullE);     // a full-body action owns the head, except a strike made on the move
                float yT = Mathf.Clamp(aimYaw * (1f - aimW) + glance, -50f, 50f) * wHead, pT = Mathf.Clamp(aimPitch * (1f - aimW) + glancePitch, -30f, 35f) * wHead;
                headYaw = Mathf.MoveTowards(headYaw, yT, 160f * dt); headPitch = Mathf.MoveTowards(headPitch, pT, 120f * dt);
                if (Mathf.Abs(headYaw) + Mathf.Abs(headPitch) > 0.05f)
                {
                    var right = Quaternion.AngleAxis(aimYaw * aimW + headYaw, Vector3.up) * Vector3.right;
                    if (neckB >= 0) Twist(neckB, Quaternion.AngleAxis(-headPitch * 0.4f, right) * Quaternion.AngleAxis(headYaw * 0.4f, Vector3.up));
                    Twist(headB, Quaternion.AngleAxis(-headPitch * (neckB >= 0 ? 0.6f : 1f), right) * Quaternion.AngleAxis(headYaw * (neckB >= 0 ? 0.6f : 1f), Vector3.up));
                }
            }
        }

        // ---------------- legs ----------------
        Vector3 UpS() { var u = Quaternion.Inverse(baseR[topB]) * Vector3.up; return u.normalized; }
        Vector3 FwdS(float tw) { var f = Quaternion.Inverse(baseR[topB]) * (Quaternion.AngleAxis(tw, Vector3.up) * Vector3.forward); return f.normalized; }
        static bool InWindow(float w0, float w1, float ph) { ph -= Mathf.Floor(ph); return w1 <= 1f ? ph >= w0 && ph < w1 : ph >= w0 || ph < w1 - 1f; }

        /// <summary>Forward kinematics of the current pose in the space of the skeleton's top bone's parent.</summary>
        void FK()
        {
            for (int i = 0; i < n; i++)
            {
                int p = parent[i];
                if (p < 0) { gp[i] = P[i]; gr[i] = R[i]; gs[i] = S[i]; }
                else { gp[i] = gp[p] + gr[p] * Vector3.Scale(gs[p], P[i]); gr[i] = gr[p] * R[i]; gs[i] = Vector3.Scale(gs[p], S[i]); }
            }
        }

        readonly Vector3[] tgt = new Vector3[2]; readonly float[] preH = new float[2];

        /// <summary>
        /// Plants the feet. On the move: the stride lengthened along the move direction, each foot locked to the ground where
        /// it lands for its planted part of the stride (released smoothly when the leg can no longer reach it), the hips
        /// lowered so the airborne part of the run becomes a sink into each step and a locked foot stays in reach. Footfalls
        /// jolt the body. Always: the hip drop from the springs and breathing is taken by the knees (feet stay put).
        /// </summary>
        void Legs(float dt)
        {
            FK();
            Vector3 up = UpS(), fwd = FwdS(twist);
            float pw = pivot != null ? 1f : 0f;
            float gw = run != null ? Mathf.SmoothStep(0f, 1f, runW) * (1f - sprintW) * Mathf.Lerp(1f, legMoveW, fullE) * (1f - pw) : 0f;
            float k = prof.StrideScale;

            // stride-lengthened targets
            float low = float.MaxValue;
            for (int i = 0; i < 2; i++)
            {
                Vector3 hip = gp[legs[i].A], foot = gp[legs[i].C]; legs[i].At0 = foot;
                tgt[i] = foot + fwd * (Vector3.Dot(foot - hip, fwd) * (k - 1f) * gw);
                preH[i] = Vector3.Dot(tgt[i], up);
                low = Mathf.Min(low, preH[i] - floorH);
            }
            // the airborne part of the run: the body comes down onto the lower foot
            float drop = gw * (low > 0f ? prof.FlightGround * low : 0f);

            // foot locks through each planted window
            for (int i = 0; i < 2; i++)
            {
                bool c = gw > 0.3f && InWindow(legs[i].W0, legs[i].W1, phase);
                if (c && !legs[i].Was)
                {
                    Vector3 at = tgt[i] - up * drop; at += up * (floorH - Vector3.Dot(at, up));
                    legs[i].Lock = space.TransformPoint(at); legs[i].Locked = true;
                    // footfall: the weight lands on it
                    float s = prof.Footfall * gw * Mathf.Clamp(speed / Mathf.Max(0.5f, RunSpeedWorld), 0.35f, 1.2f);
                    sink.V += 1.4f * s; bow.V += 55f * s; arms.V += 100f * s;
                }
                if (!c) legs[i].Locked = false;
                legs[i].Was = c;
                legs[i].LockW = Mathf.MoveTowards(legs[i].LockW, legs[i].Locked ? 1f : 0f, dt / (legs[i].Locked ? 0.04f : 0.08f));
            }
            // the hips sink so a locked foot stays in reach
            for (int i = 0; i < 2; i++)
            {
                if (legs[i].LockW <= 0f) continue;
                Vector3 L = space.InverseTransformPoint(legs[i].Lock), hip = gp[legs[i].A];
                Vector3 d = L - hip; float vd = -Vector3.Dot(d, up); Vector3 hz = d + up * vd; float hd = hz.magnitude;
                float need = hd < legMax ? vd - Mathf.Sqrt(legMax * legMax - hd * hd) : vd;
                drop = Mathf.Max(drop, need * legs[i].LockW);
            }
            drop = Mathf.Clamp(drop, 0f, prof.HipSinkMax);
            // down fast but continuously as the weight lands (in one frame it popped), back up eased
            hipSink = Mathf.Lerp(hipSink, drop, 1f - Mathf.Exp((drop > hipSink ? -25f : -14f) * dt));
            float breath = (1f - runW) * Mathf.Lerp(1f, 0.3f, fullE) * 0.006f * Mathf.Sin(clock * prof.BreathRate * 2f * Mathf.PI);
            float total = hipSink + sink.X * Mathf.Lerp(1f, 0.6f, fullE) - breath;
            if (Mathf.Abs(total) < 1e-5f && gw <= 0f && legs[0].LockW <= 0f && legs[1].LockW <= 0f && legs[0].Fix.sqrMagnitude < 1e-5f && legs[1].Fix.sqrMagnitude < 1e-5f) { legs[0].Fix = legs[1].Fix = Vector3.zero; return; }

            // move the hips: the root bone's offset in its parent's space
            if (rootB >= 0 && Mathf.Abs(total) > 1e-6f)
            {
                var pr = parent[rootB] >= 0 ? gr[parent[rootB]] : Quaternion.identity;
                var ps = parent[rootB] >= 0 ? gs[parent[rootB]] : Vector3.one;
                var off = Quaternion.Inverse(pr) * (-up * total);
                P[rootB] += new Vector3(off.x / Mathf.Max(1e-4f, ps.x), off.y / Mathf.Max(1e-4f, ps.y), off.z / Mathf.Max(1e-4f, ps.z));
                driven[rootB] = true;
                FK();
            }
            for (int i = 0; i < 2; i++)
            {
                // a foot in the air goes down with the body; a foot on the ground stays on it
                Vector3 T = tgt[i] - up * total;
                float hT = Vector3.Dot(T, up), keep = Mathf.Min(preH[i], floorH + 0.03f);
                if (hT < keep) T += up * (keep - hT);
                if (legs[i].LockW > 0f)
                {
                    Vector3 L = space.InverseTransformPoint(legs[i].Lock);
                    // a lock the leg can no longer reach lets go (the toe lifting off) instead of dragging the foot
                    float over = (L - gp[legs[i].A]).magnitude - legMax;
                    if (over > 0.12f) legs[i].Locked = false;
                    float w = legs[i].LockW * Mathf.Clamp01(1f - Mathf.Max(0f, over) / 0.12f);
                    T = Vector3.Lerp(T, L, w);
                }
                // how far this may take the foot from where the clip has it changes only so fast: a foot planted again before its last hold
                // had faded jumped up to a stride in one frame
                legs[i].Fix = Vector3.MoveTowards(legs[i].Fix, T - legs[i].At0, (6f + speed / Mathf.Max(0.1f, WorldScale)) * legMax * dt);
                SolveLeg(ref legs[i], legs[i].At0 + legs[i].Fix, Vector3.Cross(fwd, up));
                driven[legs[i].A] = driven[legs[i].B] = driven[legs[i].C] = true;
            }
        }

        /// <summary>Two-bone IK: the knee bends to the length the target needs (in the leg's own bend plane), the thigh swings
        /// the ankle onto the target, the foot keeps its orientation.</summary>
        void SolveLeg(ref Leg leg, Vector3 T, Vector3 bendAxis)
        {
            int a = leg.A, b = leg.B, c = leg.C;
            Vector3 A = gp[a], B = gp[b], C = gp[c];
            float lab = (B - A).magnitude, lcb = (C - B).magnitude;
            if (lab < 1e-5f || lcb < 1e-5f) return;
            float lat = Mathf.Clamp((T - A).magnitude, Mathf.Abs(lab - lcb) + 1e-3f, lab + lcb - 1e-3f);
            Quaternion footW = gr[c];
            // knee: interior angle at B
            Vector3 u = A - B, v = C - B;
            float cur = Vector3.Angle(u, v), want = Mathf.Acos(Mathf.Clamp((lab * lab + lcb * lcb - lat * lat) / (2f * lab * lcb), -1f, 1f)) * Mathf.Rad2Deg;
            // the knee's hinge: its own bend plane while bent (learned in the shin's frame), that learned hinge when nearly straight
            // (there the plane's sign is noise and the knee could fold backwards)
            Vector3 axis = Vector3.Cross(u, v);
            if (axis.magnitude > 0.05f * lab * lcb) { axis.Normalize(); leg.KneeLocal = Quaternion.Inverse(gr[b]) * axis; leg.HaveKnee = true; }
            else axis = leg.HaveKnee ? gr[b] * leg.KneeLocal : bendAxis;
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            if (Mathf.Abs(want - cur) > 1e-3f) R[b] = R[b] * Quaternion.AngleAxis(want - cur, Quaternion.Inverse(gr[b]) * axis);
            // thigh: swing the ankle onto the target
            Quaternion pa = parent[a] >= 0 ? gr[parent[a]] : Quaternion.identity;
            Vector3 sa = parent[a] >= 0 ? gs[parent[a]] : Vector3.one;
            Quaternion ga = pa * R[a], gb = ga * R[b];
            Vector3 B2 = A + ga * Vector3.Scale(Vector3.Scale(sa, S[a]), P[b]);
            Vector3 C2 = B2 + gb * Vector3.Scale(Vector3.Scale(Vector3.Scale(sa, S[a]), S[b]), P[c]);
            Quaternion swing = Quaternion.FromToRotation(C2 - A, T - A);
            ga = swing * ga; gb = ga * R[b];
            R[a] = Quaternion.Inverse(pa) * ga;
            R[c] = Quaternion.Inverse(gb) * footW;
            gr[a] = ga; gr[b] = gb; gr[c] = footW;
        }

        void SampleInto(Dow2HavokClip c, float time, bool loop, Vector3[] pp, Quaternion[] rr, Vector3[] ss)
        {
            var map = Map(c);
            for (int i = 0; i < n; i++)
            {
                int tr = map[i];
                if (tr >= 0) c.Sample(tr, time, loop, out pp[i], out rr[i], out ss[i]);
                else { pp[i] = bindP[i]; rr[i] = bindR[i]; ss[i] = bindS[i]; }
            }
        }
        void Bind(Vector3[] pp, Quaternion[] rr, Vector3[] ss) { Array.Copy(bindP, pp, n); Array.Copy(bindR, rr, n); Array.Copy(bindS, ss, n); }
        void Mix(Vector3[] ap, Quaternion[] ar, Vector3[] asc, Vector3[] bp, Quaternion[] br, Vector3[] bs, float w, bool[] mask)
        {
            if (w <= 0f) return;
            for (int i = 0; i < n; i++)
            {
                if (mask != null && !mask[i]) continue;
                if (w >= 1f) { ap[i] = bp[i]; ar[i] = br[i]; asc[i] = bs[i]; continue; }
                ap[i] = Vector3.LerpUnclamped(ap[i], bp[i], w); asc[i] = Vector3.LerpUnclamped(asc[i], bs[i], w);
                ar[i] = Quaternion.SlerpUnclamped(ar[i], br[i], w);
            }
        }
    }
}
