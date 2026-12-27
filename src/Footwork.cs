using System;
using RoR2;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The body's weight on a ClipPlayer-driven Space Marine 2 character, layered on top of SM2's own clips after each pose:
    /// - longer, slower strides (the player's StrideScale slows the legs; each step is lengthened here to cover the ground),
    /// - feet planted where they land (two-bone leg IK, a foot locked to the ground through its step, released as it lifts),
    /// - the hips sinking into each planted step and every footfall jolting the body (hips, torso, and for the heaviest a
    ///   ground-shaking camera shake and a step sound),
    /// - impacts (blows struck, landings) and gun recoil through the torso,
    /// - for walkers whose torso turns on its own (the Dreadnought), the torso tracking the aim at a servo's pace, lagging the hips.
    /// Everything here is visual: the body, its speed and its hitboxes are the game's.
    /// </summary>
    public sealed class Footwork : MonoBehaviour
    {
        /// <summary>A unit's sense of weight.</summary>
        public sealed class Feel
        {
            public string Name = "";
            public float StrideScale = 1f;      // strides this much longer (cadence this much slower) than SM2's at the same speed
            public float HipSinkMax = 0.1f;     // metres the hips may sink so a planted foot stays in reach
            public float Footfall = 1f;         // how hard each footfall lands through the body
            public float StepShake;             // camera shake per footfall (0: none) and how far it carries
            public float StepShakeRadius = 30f;
            public string StepSound;            // played at each footfall (null: none)
            public float Bow = 1f, Recoil = 1f; // how much the torso answers footfalls/blows and shots
            public float SpringFreq = 1f;       // the body's springs' pace (lower: a slower, heavier answer)
            public float TorsoTurnRate;         // degrees per second the torso turns toward the aim by itself (0: it turns with the hips)
            public float TorsoMax = 70f;
            public float IdleSway, IdleSwayRate = 0.12f;   // degrees and cycles per second of a slow sway while it stands (0: none)
            public string[] LegL = { "LEG1L", "LEG2L", "FOOT1L" }, LegR = { "LEG1R", "LEG2R", "FOOT1R" };
            public string Hips = "CENTRE", Torso = "BACKdown";
            public string[] Spine = { "BACKmiddle", "BACKup" };
        }

        /// <summary>
        /// Titus and his battle-brothers: 7-foot transhumans in power armour. At 7 m/s SM2's run (4.16 m/s) played the legs at
        /// 1.7x; x1.3 brings that to 1.3x with each stride lengthened to match. Footfalls land firmly but under control.
        /// </summary>
        public static readonly Feel Marine = new Feel { Name = "marine", StrideScale = 1.3f, HipSinkMax = 0.1f, Footfall = 0.75f, Bow = 1f, Recoil = 1f, SpringFreq = 1f };
        /// <summary>Marneus Calgar in Gravis armour, the Gauntlets of Ultramar: heavier than a line marine, a lordly tread.</summary>
        public static readonly Feel Calgar = new Feel { Name = "calgar", StrideScale = 1.35f, HipSinkMax = 0.12f, Footfall = 1.05f, Bow = 1.1f, Recoil = 0.8f, SpringFreq = 0.85f,
            LegL = new[] { "LEG1L", "LEG2L", "FOOT1L" }, LegR = new[] { "LEG1R", "LEG2R", "FOOT1R" } };
        /// <summary>
        /// The Dreadnought: a walking sarcophagus. Its walk (authored for 5.2 m/s, 4.4 at its size) played at 1.6x to keep up
        /// with its 7 m/s: x1.45 lumbers it down to 1.1x. Every step shakes the ground and grinds its servos; the hips drop
        /// hard and the slow springs let the whole hull rock; the torso turns on its own, at a servo's pace, toward what it aims at.
        /// </summary>
        public static readonly Feel Dreadnought = new Feel { Name = "dreadnought", StrideScale = 1.45f, HipSinkMax = 0.22f, Footfall = 1.2f, StepShake = 1.1f, StepShakeRadius = 35f,
            StepSound = "DREAD_STEP", Bow = 0.6f, Recoil = 1.4f, SpringFreq = 0.6f, TorsoTurnRate = 110f, TorsoMax = 80f,
            LegL = new[] { "LEG1L", "LEG2L", "FOOT1L_base" }, LegR = new[] { "LEG1R", "LEG2R", "FOOT1R_base" } };

        /// <summary>
        /// The Venerable Dreadnought: older, heavier, more deliberate. It walks slower still (5.4 m/s) on strides 1.4x SM2's, so its
        /// legs play at about 0.8x their authored pace: a ponderous tread. Its steps shake the ground further, its slow springs
        /// let the hull settle long after each footfall or shot, its torso turns at an old servo's pace, and standing, it sways
        /// slowly in place: a dignified idle, the ancient within shifting in his sarcophagus.
        /// </summary>
        public static readonly Feel Venerable = new Feel { Name = "venerable", StrideScale = 1.4f, HipSinkMax = 0.26f, Footfall = 1.6f, StepShake = 1.6f, StepShakeRadius = 45f,
            StepSound = "DREAD_STEP", Bow = 0.5f, Recoil = 1.8f, SpringFreq = 0.45f, TorsoTurnRate = 70f, TorsoMax = 80f, IdleSway = 0.9f, IdleSwayRate = 0.11f,
            LegL = new[] { "LEG1L", "LEG2L", "FOOT1L_base" }, LegR = new[] { "LEG1R", "LEG2R", "FOOT1R_base" } };

        public Feel Kind = Marine;
        ClipPlayer player;
        CharacterBody body;
        Transform hips, torso; Transform[] spine = new Transform[0];
        struct Leg { public Vector3 Fix, At0; public Transform A, B, C; public float Floor; public bool FloorSet, Locked, Was; public float LockW, Off, Age; public Vector3 Lock, Rel, KneeLocal; public bool HaveRel, HaveKnee; }
        Leg[] legs = new Leg[0];
        bool ok;
        Vector3 lastPos; bool havePos; Vector3 vel;
        float hipSink, torsoYaw, torsoOff, swayT; bool torsoSet;
        readonly Vector3[] tgtBuf = new Vector3[2]; readonly float[] preHBuf = new float[2];
        struct Spring { public float X, V; public void Step(float dt, float w, float z) { int k = Mathf.Max(1, Mathf.CeilToInt(dt / 0.008f)); float h = dt / k; for (int i = 0; i < k; i++) { V += (-w * w * X - 2f * z * w * V) * h; X += V * h; } } }
        Spring sink, bow, recoil;
        /// <summary>Test mode / diagnostics: footfalls landed, by all.</summary>
        public static int Footfalls;

        /// <summary>Adds the footwork to a model driven by this player (once), with the given feel. The body is found through the
        /// model's CharacterModel when it is not given (none: a lobby display, nothing happens).</summary>
        public static Footwork Attach(GameObject model, ClipPlayer player, Feel feel, CharacterBody body = null)
        {
            if (!model || !player) return null;
            var f = model.GetComponent<Footwork>();
            if (!f) f = model.AddComponent<Footwork>();
            f.Kind = feel ?? Marine; f.player = player; if (body) f.body = body;
            f.Setup();
            // first among the after-pose steps: weapons placed from the hands, and test probes, see the final pose
            player.AfterPose -= f.Run;
            player.AfterPose = f.Run + player.AfterPose;
            return f;
        }

        public static Footwork Of(CharacterBody b)
        {
            var mt = b && b.modelLocator ? b.modelLocator.modelTransform : null;
            return mt ? mt.GetComponentInChildren<Footwork>() : null;
        }

        void Setup()
        {
            ok = false;
            var nodes = player.Nodes; if (nodes == null) return;
            nodes.TryGetValue(Kind.Hips, out hips);
            nodes.TryGetValue(Kind.Torso, out torso);
            spine = Array.FindAll(Array.ConvertAll(Kind.Spine, n => nodes.TryGetValue(n, out var t) ? t : null), t => t);
            var ls = new[] { Kind.LegL, Kind.LegR };
            var built = new Leg[2]; bool chain = true;
            for (int k = 0; k < 2 && chain; k++)
            {
                var names = ls[k];
                Transform a = null, b = null, c = null;
                chain = names != null && names.Length >= 3 && nodes.TryGetValue(names[0], out a) && nodes.TryGetValue(names[1], out b) && nodes.TryGetValue(names[2], out c)
                    // a chain: the knee under the thigh, the ankle under the knee (helper bones between ride along)
                    && b.IsChildOf(a) && c.IsChildOf(b) && b != a && c != b && player.Drives(a) && player.Drives(b) && player.Drives(c);
                if (chain) built[k] = new Leg { A = a, B = b, C = c };
            }
            legs = chain ? built : new Leg[0];
            ok = hips && player.Drives(hips);
            // the slower stride only where the feet can be planted to match it (else SM2's own pace, which keeps them planted)
            player.StrideScale = ok && legs.Length == 2 ? Kind.StrideScale : 1f;
            Plugin.Log.LogInfo($"Footwork ({Kind.Name}) on {name}: {(!ok ? "no hips: off" : legs.Length == 2 ? $"legs {legs[0].A.name}>{legs[0].B.name}>{legs[0].C.name}, stride x{Kind.StrideScale:0.00}" : "no leg chain found: weight, recoil and torso only")}");
        }

        /// <summary>A heavy jolt through the body: a blow landing (0.5), a finisher (1), a slam or a stomp (1.5-2).</summary>
        public void Impact(float strength)
        {
            sink.V += 0.9f * strength; bow.V += 70f * strength * Kind.Bow;
        }
        /// <summary>A shot's kick: the torso rocks back and the guns climb (1: a bolt rifle round).</summary>
        public void Kick(float strength)
        {
            recoil.V -= 120f * strength * Kind.Recoil; sink.V += 0.15f * strength * Kind.Recoil;
        }
        /// <summary>Ground-shaking: a camera shake here (the heaviest walkers' steps, a stomp).</summary>
        public static void Shake(Vector3 at, float amplitude, float radius, float seconds = 0.35f)
        {
            if (amplitude <= 0f) return;
            try
            {
                var wave = new Wave { amplitude = amplitude, frequency = 18f, cycleOffset = 0f };
                ShakeEmitter.CreateSimpleShakeEmitter(at, wave, seconds, radius, true);
            }
            catch (Exception e) { Plugin.Once("shaking the camera", e); }
        }

        void Run()
        {
            if (!ok || !player.PosedThisFrame) return;
            float dt = Mathf.Clamp(player.PosedDt, 1e-4f, 0.1f);
            if (!body)
            {
                var cm = GetComponentInParent<CharacterModel>();
                body = cm ? cm.body : null;
                if (!body) return;
            }
            try { Frame(dt); } catch (Exception e) { ok = false; Plugin.Log.LogWarning("Footwork off on " + name + ": " + e.Message); }
        }

        float gait;
        void Frame(float dt)
        {
            Vector3 up = transform.up;
            float w = Kind.SpringFreq;
            sink.Step(dt, 18f * w, 0.55f); bow.Step(dt, 14f * w, 0.5f); recoil.Step(dt, 28f * w, 0.45f);
            bool alive = body.healthComponent ? body.healthComponent.alive : true;
            if (!alive || player.Paused) { for (int j = 0; j < legs.Length; j++) { legs[j].Locked = false; legs[j].LockW = 0f; } return; }

            // how the body really moves (whatever moves it: motor, root motion, a push)
            Vector3 pos = body.transform.position;
            if (havePos) { var step = (pos - lastPos) / dt; if (step.magnitude < 60f) vel = Vector3.Lerp(vel, step, 1f - Mathf.Exp(-12f * dt)); }
            lastPos = pos; havePos = true;
            Vector3 flat = Vector3.ProjectOnPlane(vel, up); float speed = flat.magnitude;
            Vector3 dir = speed > 0.3f ? flat / speed : Vector3.ProjectOnPlane(transform.forward, up).normalized;
            bool grounded = player.Grounded;
            // gait weight: the stride layer works while it walks on the ground and no whole-body action has the legs
            // (eased: an action taking the legs dropped it, and the lengthened stride with it, in one frame)
            gait = Mathf.MoveTowards(gait, grounded && !player.LegsBusy ? Mathf.Clamp01((speed - 0.8f) / 1.5f) : 0f, 10f * dt);
            float gw = gait;
            float k = Kind.StrideScale;

            // the torso's own turn (walkers): toward the aim at a servo's pace; the hips turn with the body under it
            torsoOff = 0f;
            if (Kind.TorsoTurnRate > 0f && torso && player.Drives(torso))
            {
                Vector3 aim = body.inputBank ? body.inputBank.aimDirection : transform.forward;
                Vector3 hipsFwd = Vector3.ProjectOnPlane(transform.forward, up);
                Vector3 aimFlat = Vector3.ProjectOnPlane(aim, up);
                float hipsYaw = Mathf.Atan2(hipsFwd.x, hipsFwd.z) * Mathf.Rad2Deg, aimYaw = aimFlat.sqrMagnitude > 1e-4f ? Mathf.Atan2(aimFlat.x, aimFlat.z) * Mathf.Rad2Deg : hipsYaw;
                if (!torsoSet) { torsoYaw = hipsYaw; torsoSet = true; }
                torsoYaw = Mathf.MoveTowardsAngle(torsoYaw, aimYaw, Kind.TorsoTurnRate * dt);
                // never wound past its stop against the hips
                float off = Mathf.Clamp(Mathf.DeltaAngle(hipsYaw, torsoYaw), -Kind.TorsoMax, Kind.TorsoMax);
                torsoYaw = hipsYaw + off; torsoOff = off;
                if (Mathf.Abs(off) > 0.05f) { torso.rotation = Quaternion.AngleAxis(off, up) * torso.rotation; player.Touch(torso); }
            }

            // ---- the legs: stride, locks, sink
            float scale = legs.Length > 0 ? Mathf.Max(0.05f, (legs[0].A.position - legs[0].B.position).magnitude + (legs[0].B.position - legs[0].C.position).magnitude)
                : Mathf.Max(0.05f, Vector3.Dot(hips.position - transform.position, up));
            float band = 0.07f * scale;
            var tgt = tgtBuf; var preH = preHBuf;   // (reused: no allocation per frame)
            float low = float.MaxValue, drop = 0f;
            for (int i = 0; i < legs.Length; i++)
            {
                Vector3 A = legs[i].A.position, C = legs[i].C.position; legs[i].At0 = C;
                tgt[i] = C + dir * (Vector3.Dot(C - A, dir) * (k - 1f) * gw);
                // the foot's height over the model's floor, and its floor: the lowest it has been lately (eases back up)
                Vector3 rel = C - transform.position; float h = Vector3.Dot(rel, up);
                if (!legs[i].FloorSet || !grounded) { legs[i].Floor = h; legs[i].FloorSet = grounded; }
                legs[i].Floor = Mathf.Min(legs[i].Floor + 0.15f * scale * dt, h);
                preH[i] = Vector3.Dot(tgt[i] - transform.position, up);
                low = Mathf.Min(low, preH[i] - legs[i].Floor);
                // planted: low, and travelling back under the body as fast as a third of its speed
                Vector3 lrel = transform.InverseTransformVector(rel);
                float back = 0f;
                if (legs[i].HaveRel) back = -Vector3.Dot(transform.TransformVector(lrel - legs[i].Rel) / dt, dir);
                legs[i].Rel = lrel; legs[i].HaveRel = true;
                // a step lands when the foot comes down low and travels back under the body; once planted it stays until the foot
                // clearly lifts (hysteresis: a noisy frame's velocity never drops and re-places the lock, which popped the foot)
                bool planted = gw > 0.3f && h - legs[i].Floor < band && back > 0.3f * speed;
                if (planted && !legs[i].Was && !legs[i].Locked)
                {
                    Vector3 at = tgt[i]; at += up * (legs[i].Floor - Vector3.Dot(at - transform.position, up));
                    legs[i].Lock = at; legs[i].Locked = true; legs[i].Age = 0f;
                    Footfall(gw, speed, C);
                }
                if (legs[i].Locked)
                {
                    legs[i].Age += dt;
                    if (gw <= 0.3f || h - legs[i].Floor > band * 1.8f || legs[i].Age > 1.2f) legs[i].Locked = false;
                }
                legs[i].Was = planted;
                legs[i].LockW = Mathf.MoveTowards(legs[i].LockW, legs[i].Locked ? 1f : 0f, dt / (legs[i].Locked ? 0.04f : 0.08f));
            }
            // the hips sink so each locked foot stays in reach (a walk at this pace has the weight down in its knees)
            float reach = scale * 0.995f;
            for (int i = 0; i < legs.Length; i++)
            {
                if (legs[i].LockW <= 0f) continue;
                Vector3 d = legs[i].Lock - legs[i].A.position; float vd = -Vector3.Dot(d, up); float hd = (d + up * vd).magnitude;
                float need = hd < reach ? vd - Mathf.Sqrt(reach * reach - hd * hd) : vd;
                drop = Mathf.Max(drop, need * legs[i].LockW);
            }
            drop = Mathf.Clamp(drop, 0f, Kind.HipSinkMax * gw);
            // down fast but continuously as the weight lands (in one frame it popped up to a hand's breadth), back up eased
            hipSink = Mathf.Lerp(hipSink, drop, 1f - Mathf.Exp((drop > hipSink ? -25f : -12f) * dt));
            // (the jolt spring is in leg lengths: about 2 cm for a marine's footfall, a hand's breadth for the Dreadnought's)
            float total = hipSink + sink.X * scale;

            // torso: bows with footfalls and blows, rocks back on shots; a slow sway while it stands (the heaviest walkers)
            float still = 1f - Mathf.Clamp01(speed / 1.5f);
            if (Kind.IdleSway > 0f) swayT += dt;
            float pitch = bow.X + recoil.X + Kind.IdleSway * still * Mathf.Sin(swayT * Kind.IdleSwayRate * 2f * Mathf.PI);
            float roll = Kind.IdleSway * 0.6f * still * Mathf.Sin(swayT * Kind.IdleSwayRate * 2f * Mathf.PI * 0.73f + 1.3f);
            // the torso's facing: the model's, turned by the torso's own turn (an SM2 bone's own axes say nothing of where the body
            // faces: BACKdown's forward runs along the spine, which twisted and rolled the torso instead of pitching it)
            Vector3 facing = Quaternion.AngleAxis(torsoOff, up) * Vector3.ProjectOnPlane(transform.forward, up).normalized;
            Vector3 right = Vector3.Cross(up, facing).normalized;
            if (Mathf.Abs(roll) > 0.02f && torso && player.Drives(torso)) { torso.rotation = Quaternion.AngleAxis(roll, facing) * torso.rotation; player.Touch(torso); }
            if (Mathf.Abs(pitch) > 0.02f && spine.Length > 0 && right.sqrMagnitude > 0.5f)
                foreach (var s in spine) if (player.Drives(s)) { s.rotation = Quaternion.AngleAxis(pitch / spine.Length, right) * s.rotation; player.Touch(s); }

            // no leg IK on this rig: the hips stay where the clip has them (dropped without the knees taking it, the feet sank into the floor)
            if (legs.Length < 2) return;
            bool anyLock = legs[0].LockW > 0f || legs[1].LockW > 0f;
            if (Mathf.Abs(total) < 1e-4f && gw <= 0f && !anyLock && legs[0].Fix.sqrMagnitude < 1e-5f && legs[1].Fix.sqrMagnitude < 1e-5f) { legs[0].Fix = legs[1].Fix = Vector3.zero; return; }
            if (Mathf.Abs(total) > 1e-5f) { hips.position -= up * total; player.Touch(hips); }
            for (int i = 0; i < legs.Length; i++)
            {
                // a foot in the air goes down with the body; a foot on the ground stays on it
                Vector3 T = tgt[i] - up * total;
                float hT = Vector3.Dot(T - transform.position, up), keep = Mathf.Min(preH[i], legs[i].Floor + band * 0.5f);
                if (hT < keep) T += up * (keep - hT);
                if (legs[i].LockW > 0f)
                {
                    // a lock the leg can no longer reach lets go (the toe lifting off) instead of dragging the foot
                    float over = (legs[i].Lock - legs[i].A.position).magnitude - reach;
                    if (over > 0.1f * scale) legs[i].Locked = false;
                    T = Vector3.Lerp(T, legs[i].Lock, legs[i].LockW * Mathf.Clamp01(1f - Mathf.Max(0f, over) / (0.1f * scale)));
                }
                // how far this may take the foot from where the clip has it changes only so fast: a foot planted again before its last
                // hold had faded, or the stride layer letting go, jumped it up to a stride in one frame
                legs[i].Fix = Vector3.MoveTowards(legs[i].Fix, T - legs[i].At0, (6f + speed) * scale * dt);
                Solve(ref legs[i], legs[i].At0 + legs[i].Fix, Vector3.Cross(facing, up));
            }
        }

        void Footfall(float gw, float speed, Vector3 foot)
        {
            Footfalls++;
            float s = Kind.Footfall * gw * Mathf.Clamp(speed / 6f, 0.4f, 1.3f);
            sink.V += 0.8f * s; bow.V += 40f * s * Kind.Bow;
            if (Kind.StepShake > 0f) Shake(foot, Kind.StepShake * Mathf.Clamp01(s / Kind.Footfall), Kind.StepShakeRadius, 0.3f);
            if (!string.IsNullOrEmpty(Kind.StepSound)) Sounds.Play(Kind.StepSound, foot, null, 0.8f, true);
        }

        /// <summary>Two-bone IK on the transforms: the knee bends to the length the target needs, in the leg's own plane; the
        /// thigh swings the ankle onto it; the foot keeps the orientation the clip gave it.</summary>
        void Solve(ref Leg l, Vector3 T, Vector3 bendAxis)
        {
            Vector3 A = l.A.position, B = l.B.position, C = l.C.position;
            float lab = (B - A).magnitude, lcb = (C - B).magnitude;
            if (lab < 1e-4f || lcb < 1e-4f) return;
            float lat = Mathf.Clamp((T - A).magnitude, Mathf.Abs(lab - lcb) + 1e-3f, lab + lcb - 1e-3f);
            Quaternion foot = l.C.rotation;
            Vector3 u = A - B, v = C - B;
            float cur = Vector3.Angle(u, v), want = Mathf.Acos(Mathf.Clamp((lab * lab + lcb * lcb - lat * lat) / (2f * lab * lcb), -1f, 1f)) * Mathf.Rad2Deg;
            // the knee's hinge: the leg's own bend plane while it is bent (learned in the shin's own frame), that learned hinge
            // when the leg is nearly straight (there the plane's sign is noise and the knee could fold backwards)
            Vector3 axis = Vector3.Cross(u, v);
            if (axis.magnitude > 0.05f * lab * lcb) { axis.Normalize(); l.KneeLocal = Quaternion.Inverse(l.B.rotation) * axis; l.HaveKnee = true; }
            else axis = l.HaveKnee ? l.B.rotation * l.KneeLocal : bendAxis.normalized;
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            if (Mathf.Abs(want - cur) > 1e-3f) l.B.rotation = Quaternion.AngleAxis(want - cur, axis) * l.B.rotation;
            l.A.rotation = Quaternion.FromToRotation(l.C.position - A, T - A) * l.A.rotation;
            l.C.rotation = foot;
            player.Touch(l.A); player.Touch(l.B); player.Touch(l.C);
        }
    }
}
