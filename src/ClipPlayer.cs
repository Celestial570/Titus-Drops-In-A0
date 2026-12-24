using System;
using System.Collections.Generic;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Loads Space Marine 2 clips once per name (from the player's install) and shares them.</summary>
    public static class Clips
    {
        static readonly Dictionary<string, Sani> cache = new Dictionary<string, Sani>(StringComparer.OrdinalIgnoreCase);
        public static readonly List<string> Failed = new List<string>();
        public static int Loaded => cache.Count;
        public static Sani Get(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "none") return null;
            if (cache.TryGetValue(name, out var c)) return c;
            try { c = Sani.Load(name); c.Prepare(); }
            catch (Exception e) { Failed.Add(name + ": " + e.Message); Plugin.Log.LogWarning("clip " + name + ": " + e.Message); c = null; }
            cache[name] = c;
            return c;
        }
    }

    /// <summary>
    /// Drives an SM2 skeleton with SM2 clips: a locomotion blend chosen by ground speed, an upper-body
    /// action layer (shooting while running) and a full-body action layer (melee, dodge, executions, deaths).
    /// </summary>
    public sealed class ClipPlayer : MonoBehaviour
    {
        public Dictionary<string, Transform> Nodes;
        // clips whose named channels are left alone (SM2's thunder hammer clips move the weapon sockets for its own weapon animation)
        readonly Dictionary<string, HashSet<string>> fixedClips = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>These clips leave these channels (e.g. weapon sockets) where the other layers put them. Call before the clips first play.</summary>
        public void FixChannels(IEnumerable<string> clips, IEnumerable<string> channels)
        {
            foreach (var c in clips)
            {
                if (string.IsNullOrEmpty(c) || c == "none") continue;
                if (!fixedClips.TryGetValue(c.Trim(), out var set)) fixedClips[c.Trim()] = set = new HashSet<string>();
                foreach (var n in channels) set.Add(n);
            }
        }
        public string UpperRoot = "BACKdown";
        /// <summary>How fast the aim layer raises the gun (per second), and whether it eases in and out (heavy guns: a weight to lift).</summary>
        public float AimRate = 8f; public bool AimEase;
        public float Scale = 1f;   // the model root's scale: clip positions are SM2 metres in the model's local space

        // a clip bound to this skeleton: per channel, the index of the bone it drives (-1: none here)
        sealed class Binding { public Sani Clip; public int[] Target; public bool[] Upper; public int Centre = -1, UpperRootCh = -1; public Vector3 First, Last; public bool Drifts; }
        public static readonly HashSet<string> DriftingLoops = new HashSet<string>();   // test mode: clips whose hips drift between their ends
        public bool LoopDriftFix;
        /// <summary>Loops whose hips are held over the feet across the floor (SM2's heavy strafe left steps its hips 21 cm in one frame).</summary>
        public readonly HashSet<string> PinnedHips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        sealed class Track { public int[] WayPose; public Quaternion[] WayA, WayB; public Binding B; public float Time, Speed = 1f, Weight, FadeIn, FadeOut, Target = 1f, EndAt; public bool Loop, Upper, Ending, Hold, LockRoot, LegsYield, Action; public float HitTime, SpeedAfter = 1f; public Action OnEnd; public Vector3 LockEnd; public Track Under; }

        // ---- a held storm shield (the Victrix Guard) ----
        // The guard's shield is skinned to GUN_L. Every SM2 clip poses GUN_L as the pistol grip in the left palm, which laid the
        // shield flat like a tray; the model's own GUN_L placement is the shield grip, so no clip moves it. The swings are Titus's
        // power-sword cuts, whose free left hand flails: they leave the shield arm on the stance, the arm keeps the stance's
        // angle to the body however the torso twists or leans, and the forearm then stands the shield straight up.
        Transform shieldSocket, shieldArm, shieldForearm;
        int shieldSocketI = -1, shieldArmI = -1, shieldForearmI = -1;
        bool[] shieldBranch;
        readonly HashSet<string> shieldLoose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The shield's long edge in the GUN_L socket's own space (SM2's -x, mirrored).</summary>
        public Vector3 ShieldLongAxis = Vector3.right;
        /// <summary>How upright the shield stands now: |cos| of its long edge against straight up (1 = straight).</summary>
        public float ShieldUpright = 1f;
        /// <summary>Test mode: the least upright the shield stood during a swing, over all guards (reset by the test).</summary>
        public static float ShieldWorstInSwing = 1f;
        public static int ShieldSwingFrames;

        /// <summary>Holds a storm shield on <paramref name="socket"/>: clips never move the socket, actions leave the arm from
        /// <paramref name="arm"/> down on the stance, and <paramref name="forearm"/> stands the shield upright. looseClips (rolls,
        /// dashes) let the shield tumble with the body.</summary>
        public void HoldShield(string arm, string forearm, string socket, IEnumerable<string> looseClips)
        {
            if (Nodes == null || !Nodes.TryGetValue(arm, out shieldArm) || !Nodes.TryGetValue(forearm, out shieldForearm) || !Nodes.TryGetValue(socket, out shieldSocket))
            { shieldSocket = null; return; }
            shieldBranch = new bool[all.Length];
            foreach (var t in shieldArm.GetComponentsInChildren<Transform>(true)) if (index.TryGetValue(t, out int k)) shieldBranch[k] = true;
            shieldSocketI = index.TryGetValue(shieldSocket, out int si) ? si : -1;
            shieldArmI = index.TryGetValue(shieldArm, out int ai) ? ai : -1;
            shieldForearmI = index.TryGetValue(shieldForearm, out int fi) ? fi : -1;
            shieldLoose.Clear();
            foreach (var c in looseClips) if (!string.IsNullOrEmpty(c)) shieldLoose.Add(c.Trim());
        }
        public void ReleaseShield() { shieldSocket = null; shieldBranch = null; shieldSocketI = shieldArmI = shieldForearmI = -1; }

        void ShieldPose(Quaternion stance, Vector3 stanceAxis)
        {
            float act = 0f, loose = 0f;
            void Add(Track t)
            {
                if (t?.B == null || t.Weight <= 0f) return;
                if (shieldLoose.Contains(t.B.Clip.Name)) loose += t.Weight; else act += t.Weight;
            }
            Add(upper); Add(full); foreach (var f in fadingUpper) Add(f); foreach (var f in fadingFull) Add(f);
            act = Mathf.Clamp01(act); loose = Mathf.Clamp01(loose);
            // the arm turned at the shoulder back to the angle the stance holds it at against the body's facing
            if (act > 0.001f)
            {
                var d = transform.rotation * stance * Quaternion.Inverse(shieldSocket.rotation);
                shieldArm.rotation = Quaternion.Slerp(Quaternion.identity, d, act) * shieldArm.rotation;
            }
            // then stood straight up at the forearm (the smallest turn that does it), except while it tumbles in a roll
            float straight = 1f - loose;
            var axis = shieldSocket.rotation * ShieldLongAxis;
            var up = Vector3.Dot(stanceAxis, Vector3.up) >= 0f ? Vector3.up : Vector3.down;   // which end is the top: the stance's
            if (straight > 0.001f)
                shieldForearm.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(axis, up), straight) * shieldForearm.rotation;
            ShieldUpright = Mathf.Abs(Vector3.Dot((shieldSocket.rotation * ShieldLongAxis).normalized, Vector3.up));
            if (act > 0.5f && loose < 0.01f) { ShieldWorstInSwing = Mathf.Min(ShieldWorstInSwing, ShieldUpright); ShieldSwingFrames++; }
        }
        // actions that a newer one replaced: they fade out under it instead of vanishing (a vanished track snapped the pose back
        // to the run in one frame: head 64 cm, sword hand 1.4 m between two slashes)
        readonly List<Track> fadingUpper = new List<Track>(), fadingFull = new List<Track>();
        float legsMove;   // 0 standing .. 1 moving: how much a LegsYield action leaves the legs to the run
        /// <summary>Test mode: actions started, and how many of them took over from one still on screen.</summary>
        public static int Started, CrossFaded;

        readonly Dictionary<Sani, Binding> bindings = new Dictionary<Sani, Binding>();
        // the skeleton as arrays: the pose is blended here and each bone a clip drives is written once a frame (writing every
        // node, layer after layer, cost a few thousand transform calls per creature per frame)
        readonly Dictionary<Transform, int> index = new Dictionary<Transform, int>();
        Vector3[] bindP, P, lastP; Quaternion[] bindR, R, lastR;
        bool[] driven; readonly List<int> drivenList = new List<int>();
        bool[] upperSet;
        Transform[] all;
        int centreI = -1, ways; int[] wayOf;   // the bones whose blends keep to one way round (see Blend)

        // locomotion
        readonly Track[] loco = new Track[4]; // idle, walk/run, sprint, air
        public float LocoSpeed;       // m/s on the ground
        /// <summary>Held where it is (a frozen creature): no clip time passes and the pose stays as it was.</summary>
        public bool Paused;
        public bool Grounded = true, Sprinting;
        public float RunSpeedRef = 7f, SprintSpeedRef = 10f;
        public float BlendAt = 0.5f;                   // fraction of the run clip's speed at which it fully replaces the idle
        public float MinRate = 0.6f, MaxRate = 1.6f, SprintMaxRate = 1.5f;   // how far a run clip may slow down or speed up to match the ground
        public float SprintPhase;   // where in its loop the sprint is when the run is at the same step
        /// <summary>
        /// Longer, slower strides: the runs play as if they covered this much more ground per step (a Footwork layer lengthens
        /// each step to match and plants the feet). 1 = SM2's own stride. RoR2 moves these bodies 1.3-1.9x faster than SM2's run
        /// clips cover, which played the legs at that pace: a scurry, not a half-ton warrior's stride.
        /// </summary>
        public float StrideScale = 1f;
        // the impact hold: actions (not locomotion) all but stop for a moment as a blow lands
        float hitStopLeft, hitStopRate = 1f;
        /// <summary>Freezes the actions on screen (upper and full body, fading ones too) to rate for seconds: the blow's weight.</summary>
        public void HitStop(float seconds, float rate = 0.08f) { if (seconds <= 0f) return; hitStopLeft = Mathf.Max(hitStopLeft, seconds); hitStopRate = Mathf.Clamp01(rate); }
        /// <summary>A bone something moved after the pose was written: it is written again next frame (never left to accumulate).</summary>
        public void Touch(Transform t) { if (t && index.TryGetValue(t, out int i)) lastR[i] = new Quaternion(9f, 9f, 9f, 9f); }
        /// <summary>Whether some clip drives this bone (it is rewritten every pose; others keep whatever was last set).</summary>
        public bool Drives(Transform t) => t && index.TryGetValue(t, out int i) && driven[i];
        /// <summary>A whole-body action has the legs now (a roll, a finisher, a standing swing): no footwork under it.</summary>
        public bool LegsBusy
        {
            get
            {
                bool Busy(Track t) => t?.B != null && t.Weight > 0.25f && !(t.LegsYield && legsMove > 0.5f);
                if (Busy(full)) return true;
                for (int i = 0; i < fadingFull.Count; i++) if (Busy(fadingFull[i])) return true;
                return false;
            }
        }
        // the run in four directions (ahead = loco[1], right, back, left), blended by where the body moves against where it faces.
        // SM2 authored them in step (each starts on the same foot), so they share one stride clock and blend without crossed legs
        readonly Track[] dirRun = new Track[4];
        readonly float[] dirRef = { 7f, 7f, 7f, 7f };
        public float MoveAngle;                                // degrees: 0 = moving the way it faces, 90 = to its right, 180 = backwards
        public readonly float[] DirWeight = new float[4];     // test mode: how much of each direction's run is playing
        /// <summary>Where each direction's stride sits against the run ahead (fractions of a loop), so a blend plants the same foot.</summary>
        public readonly float[] DirPhase = new float[4];
        // a pose crossfade (stance changes): the last frame's pose, faded out over the new one
        Vector3[] snapP; Quaternion[] snapR; float blendLeft, blendTotal;
        /// <summary>Test mode: pose crossfades started.</summary>
        public static int PoseBlends;
        float runPhase;
        // an upper-body pose held while aiming (the bolt rifle shouldered between bursts), and the upper body kept turned with the
        // model, not with the hips: a run's hips sway and turn, which would swing the aimed rifle 30-45 degrees off where he aims
        Track aim;
        public bool Aiming, SteadyUpper;
        public float AimWeight => aim != null ? aim.Weight : 0f;
        public float HoldWeight => hold != null ? hold.Weight : 0f;
        Transform centreT; Quaternion centreBind = Quaternion.identity;
        // a stance's upper-body hold under the aim (the heavy plasma incinerator at the hip: the shared heavy runs hold a different gun)
        Track hold; bool holdOn;
        Track upper, full;
        Vector3 home;   // where the idle clip keeps the body (CENTRE), on the ground plane

        public string CurrentFull => full != null && !full.Ending ? full.B.Clip.Name : null;
        /// <summary>The upper-body action on screen now, fading out or not (null when none).</summary>
        public string UpperClip => upper != null ? upper.B.Clip.Name : null;
        public bool ActionActive => upper != null || full != null || fadingFull.Count > 0 || fadingUpper.Count > 0;
        /// <summary>Called at the end of every LateUpdate, once the pose for the frame is set.</summary>
        public Action AfterPose;
        public float FullTime => full != null ? full.Time : 0f;
        float lastRunRate;
        /// <summary>The run's playback rate now, and the ground speed (m/s) its blended clips cover at rate 1.</summary>
        public float RunRate => lastRunRate;
        public float RunRef { get; private set; }
        /// <summary>Test mode: what the player is blending this frame.</summary>
        public string State()
        {
            string W(Track t) => t?.B == null ? "-" : t.Weight.ToString("0.00");
            return $"idle {W(loco[0])} run {W(dirRun[0])}/{W(dirRun[1])}/{W(dirRun[2])}/{W(dirRun[3])} sprint {W(loco[2])} air {W(loco[3])} (air t {(loco[3] != null ? loco[3].Time : 0f):0.00}), " +
                $"rate {lastRunRate:0.00}, phase {runPhase:0.00}, speed {LocoSpeed:0.0}, grounded {Grounded}, sprinting {Sprinting}, angle {MoveAngle:0}, upper {(upper != null ? upper.B.Clip.Name + " " + upper.Weight.ToString("0.00") : "-")}, full {(full != null ? full.B.Clip.Name + " " + full.Weight.ToString("0.00") : "-")}";
        }

        /// <summary>Test mode: every layer behind the pose (fading actions too, with their clip times), for a speed peak's report.</summary>
        public string Detail()
        {
            string T(Track t) => t?.B == null ? "-" : $"{t.B.Clip.Name.Replace("tacticus_", "").Replace("_intercessor", "")} w{t.Weight:0.00} t{t.Time:0.00}{(t.Ending ? " ending" : "")}";
            var sb = new System.Text.StringBuilder();
            sb.Append($"full {T(full)}; fading full [{string.Join(", ", fadingFull.ConvertAll(t => T(t)))}]; upper {T(upper)}; fading upper [{string.Join(", ", fadingUpper.ConvertAll(t => T(t)))}]; ");
            sb.Append($"hold {T(hold)}; aim {T(aim)}; snapshot blend {blendLeft:0.00}/{blendTotal:0.00} s; legs moving {legsMove:0.00}; speed {LocoSpeed:0.0}; grounded {Grounded}");
            return sb.ToString();
        }

        public void Init(Dictionary<string, Transform> nodes)
        {
            Nodes = nodes;
            stagger = UnityEngine.Random.Range(0, 12);
            var list = new List<Transform>();
            foreach (var kv in nodes) if (kv.Value && !index.ContainsKey(kv.Value)) { index[kv.Value] = list.Count; list.Add(kv.Value); }
            all = list.ToArray();
            int n = all.Length;
            bindP = new Vector3[n]; bindR = new Quaternion[n]; P = new Vector3[n]; R = new Quaternion[n]; lastP = new Vector3[n]; lastR = new Quaternion[n];
            driven = new bool[n]; upperSet = new bool[n];
            for (int i = 0; i < n; i++) { bindP[i] = P[i] = lastP[i] = all[i].localPosition; bindR[i] = R[i] = lastR[i] = all[i].localRotation; }
            if (nodes.TryGetValue(UpperRoot, out var ur)) foreach (var t in ur.GetComponentsInChildren<Transform>(true)) if (index.TryGetValue(t, out int k)) upperSet[k] = true;
            wayOf = new int[n]; ways = 0;
            for (int i = 0; i < n; i++) wayOf[i] = all[i].name == "CENTRE" || all[i].name.StartsWith("ARM1", StringComparison.Ordinal) || all[i].name.StartsWith("ARM2", StringComparison.Ordinal) ? ways++ : -1;
            if (nodes.TryGetValue("CENTRE", out centreT) && centreT) { centreBind = centreT.localRotation; centreI = index.TryGetValue(centreT, out int ci) ? ci : -1; }
        }

        Binding Bind(Sani c)
        {
            if (c == null) return null;
            if (bindings.TryGetValue(c, out var b)) return b;
            b = new Binding { Clip = c, Target = new int[c.Channels.Length], Upper = new bool[c.Channels.Length] };
            fixedClips.TryGetValue(c.Name, out var fixedChannels);
            for (int i = 0; i < c.Channels.Length; i++)
            {
                string n = c.Channels[i];
                b.Target[i] = -1;
                if (n == "ROOT" || n == "Trajectory" || n == "CharacterWorldSpaceTM") continue;
                if (fixedChannels != null && fixedChannels.Contains(n)) continue;
                if (!Nodes.TryGetValue(n, out var t) || !t || !index.TryGetValue(t, out int k)) continue;
                b.Target[i] = k; b.Upper[i] = upperSet[k];
                if (!driven[k]) { driven[k] = true; drivenList.Add(k); }
                if (n == "CENTRE") b.Centre = i;
                if (n == UpperRoot) b.UpperRootCh = i;
            }
            if (b.Centre >= 0)
            {
                b.First = At(c, b.Centre, 0f); b.Last = At(c, b.Centre, Mathf.Max(0f, c.Duration - 0.001f));
                var d = b.Last - b.First; b.Drifts = new Vector2(d.x, d.z).magnitude * Scale > 0.02f;
                if (b.Drifts && LoopDriftFix) DriftingLoops.Add($"{c.Name} {new Vector2(d.x, d.z).magnitude * Scale * 100f:0} cm");
            }
            bindings[c] = b;
            return b;
        }

        static Vector3 At(Sani c, int channel, float time)
        {
            c.FrameAt(time, false, out int f0, out int f1, out float a);
            Vector3 p = Vector3.zero; Quaternion q = Quaternion.identity;
            c.SampleFast(channel, f0, f1, a, ref p, ref q, out _, out _);
            return p;
        }

        public void SetLocomotion(string idle, string run, string sprint, string air)
        {
            var names = new[] { idle, run, sprint, air };
            // idle, run and sprint loop; the air clip (SM2's hover-to-fall) is a one-shot whose last frame is 26-35 deg off its
            // first on every leg bone: looped, the legs snapped every 1.2 s of a long fall. It plays once per leap and holds its end.
            // A second call (a stance change) keeps each slot's weight and time: running stays running, a leap keeps falling
            for (int i = 0; i < 4; i++)
            {
                var old = loco[i];
                loco[i] = new Track { B = Bind(Clips.Get(names[i])), Loop = i != 3, Weight = old != null ? old.Weight : i == 0 ? 1f : 0f, Time = old != null ? old.Time : 0f };
            }
            if (loco[0].B != null) home = loco[0].B.First;
            dirRun[0] = loco[1];
        }

        /// <summary>The run to the right, backwards and to the left, each with the ground speed (m/s) at which its feet stay planted.</summary>
        public void SetRunDirections(string right, string back, string left, float refRight, float refBack, float refLeft)
        {
            var names = new[] { right, back, left }; var refs = new[] { refRight, refBack, refLeft };
            for (int k = 0; k < 3; k++)
            {
                var b = Bind(Clips.Get(names[k]));
                var old = dirRun[k + 1];
                dirRun[k + 1] = b != null ? new Track { B = b, Loop = true, Weight = old != null ? old.Weight : 0f } : null;
                dirRef[k + 1] = refs[k];
            }
        }

        /// <summary>An upper-body pose held under everything else while set (null: none; fades either way).</summary>
        public void SetHold(string clip)
        {
            var b = string.IsNullOrEmpty(clip) || clip == "none" ? null : Bind(Clips.Get(clip));
            holdOn = b != null;
            if (b == null) return;
            if (hold != null && hold.B == b) return;
            hold = new Track { B = b, Loop = true, Upper = true, Weight = hold != null ? hold.Weight : 0f, Time = hold != null ? hold.Time : 0f };
        }

        /// <summary>The upper-body pose held while <see cref="Aiming"/>.</summary>
        /// <param name="still">hold the clip's first frame (a shot's rest pose used as the aim) instead of playing it</param>
        public void SetAim(string clip, bool still = false)
        {
            var b = Bind(Clips.Get(clip));
            var old = aim;
            aimStill = still;
            aim = b != null ? new Track { B = b, Loop = true, Upper = true, Weight = old != null ? old.Weight : 0f, Time = still ? 0f : old != null ? old.Time : 0f } : null;
        }
        bool aimStill;

        /// <summary>A pose has been made at least once (the bones hold an animated pose, not the bind pose).</summary>
        public bool HasPosed { get; private set; }

        /// <summary>
        /// Fades from the pose on screen now to whatever the layers make, over the given seconds: a stance change swaps every
        /// locomotion clip at once, which alone would snap the arms from the rifle to the pistol-and-blade in one frame.
        /// </summary>
        public void BlendFromCurrent(float seconds)
        {
            if (all == null || seconds <= 0f) return;
            // nothing posed yet (a body just spawned): the bones are still in the bind pose, and blending from that unfolded him
            // from a T-pose over 0.3 s (hands 69-102 cm off) at every spawn, revive and lobby pick
            if (!HasPosed) return;
            if (snapP == null) { snapP = new Vector3[all.Length]; snapR = new Quaternion[all.Length]; }
            // the pose as the clips made it, not as it stands on the bones: the footwork (leg IK, the hips' give) goes on again after the
            // blend, and was on twice for its first frames
            for (int i = 0; i < all.Length; i++) { snapP[i] = P[i]; snapR[i] = R[i]; }
            blendTotal = blendLeft = seconds;
            PoseBlends++;
        }

        /// <summary>
        /// Plays a one-shot (or looping) action. upper = only the spine and above; otherwise the whole body. endAt = the clip time
        /// at which it starts handing back (SM2's long recoveries are cut where its own combos move on); legsYield = while the
        /// body moves, the legs keep running and only the upper body plays the action.
        /// </summary>
        public void Play(string clip, bool upperOnly, float speed = 1f, float fadeIn = 0.1f, float fadeOut = 0.15f, bool loop = false, float startTime = 0f, Action onEnd = null, bool hold = false,
            float hitTime = 0f, float speedAfter = 0f, bool lockRoot = false, float endAt = 0f, bool legsYield = false)
        {
            var b = Bind(Clips.Get(clip));
            if (b == null) { onEnd?.Invoke(); return; }
            var now = upperOnly ? upper : full;
            if (loop && now != null && now.B == b && now.Loop && !now.Ending) { now.Speed = speed; return; }   // already looping it
            var tr = new Track { B = b, Speed = speed, FadeIn = fadeIn, FadeOut = fadeOut, Loop = loop, Upper = upperOnly, Time = startTime, Weight = 0f, OnEnd = onEnd, Hold = hold,
                HitTime = hitTime, SpeedAfter = speedAfter > 0f ? speedAfter : speed, LockRoot = lockRoot, EndAt = endAt, LegsYield = legsYield, Action = true };
            if (lockRoot && endAt > 0f && b.Centre >= 0) tr.LockEnd = At(b.Clip, b.Centre, endAt);
            Started++;
            if (now != null && now.Weight > 0.001f)
            {
                // the one on screen hands over as the new one comes in
                // it stays under the new one until that is fully in, then goes over fadeIn: faded out together, the stance showed
                // through both (a quarter of it mid-fade) and the fist's 3rd-to-4th punch turned the hips 103 degrees in a frame
                now.Ending = true; now.Under = tr; now.FadeOut = Mathf.Max(0.01f, fadeIn);
                (upperOnly ? fadingUpper : fadingFull).Add(now);
                CrossFaded++;
            }
            if (upperOnly) upper = tr; else full = tr;
        }

        public void Stop(bool upperOnly, float fade = 0.15f)
        {
            var tr = upperOnly ? upper : full;
            if (tr == null) return;
            tr.Ending = true; tr.FadeOut = fade;
        }

        public float Length(string clip) { var c = Clips.Get(clip); return c != null ? c.Duration : 0f; }

        void Advance(Track t, float dt)
        {
            if (t == null) return;
            t.Time += dt * (t.HitTime > 0f && t.Time >= t.HitTime ? t.SpeedAfter : t.Speed);
            var c = t.B.Clip;
            if (!t.Loop && !t.Hold && !t.Ending && t.Time >= (t.EndAt > 0f ? Mathf.Min(t.EndAt, c.Duration - t.FadeOut) : c.Duration - t.FadeOut)) { t.Ending = true; }
            if (t.Ending) { if (t.Under == null || t.Under.Ending || t.Under.Weight >= 1f) t.Weight -= dt / Mathf.Max(0.01f, t.FadeOut); }
            else t.Weight = Mathf.Min(1f, t.Weight + dt / Mathf.Max(0.01f, t.FadeIn));
        }

        // ---- fewer poses for what nobody is looking at (the swarm): set by the creature
        /// <summary>Animate at a lower rate while off screen or far away (creatures; never Titus or his squad).</summary>
        public bool Throttle;
        public Renderer[] Seen = Array.Empty<Renderer>();
        /// <summary>Whether this frame's pose was made, and over how much time (seconds since the last one).</summary>
        public bool PosedThisFrame { get; private set; }
        public float PosedDt { get; private set; }
        float owedDt; int skipCount;
        int stagger;   // spreads the throttled players' frames apart
        static Camera cam; static int camFrame = -1;
        /// <summary>Test mode: poses made and skipped by throttled players; time spent making poses (ms, all players).</summary>
        public static long Poses, Skipped; public static double PoseMs;
        static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        int Every()
        {
            if (!Throttle) return 1;
            bool seen = false;
            for (int i = 0; i < Seen.Length; i++) if (Seen[i] && Seen[i].isVisible) { seen = true; break; }
            if (!seen) return 4;
            if (camFrame != Time.frameCount) { camFrame = Time.frameCount; cam = Camera.main; }
            if (cam && (cam.transform.position - transform.position).sqrMagnitude > 60f * 60f) return 2;
            return 1;
        }

        /// <summary>
        /// Puts the first pose on at once. A creature is drawn in the frame it is made, before any animation has run (and an unseen one
        /// waits up to four): it flashed up in the arms-out shape its model is built in.
        /// </summary>
        public void PoseNow()
        {
            if (all == null || HasPosed) return;
            Pose(0f); HasPosed = true;
        }

        void LateUpdate()
        {
            PosedThisFrame = false;
            if (all == null || Paused) return;
            owedDt += Time.deltaTime;
            int every = Every();
            if (every > 1 && (Time.frameCount + stagger) % every != 0 && skipCount < every) { skipCount++; Skipped++; return; }
            skipCount = 0;
            float dt = owedDt; owedDt = 0f;
            PosedThisFrame = true; PosedDt = dt; Poses++;
            watch.Restart();
            Pose(dt);
            HasPosed = true;
            watch.Stop();
            PoseMs += watch.Elapsed.TotalMilliseconds;
            AfterPose?.Invoke();
        }

        readonly float[] target = new float[4], dw = new float[4];

        void Pose(float dt)
        {
            // locomotion weights from speed
            float idleW, runW, sprintW, airW;
            if (!Grounded && loco[3]?.B != null) { airW = 1f; idleW = runW = sprintW = 0f; }
            else
            {
                airW = 0f;
                float s = LocoSpeed;
                if (Sprinting && loco[2]?.B != null) { sprintW = Mathf.Clamp01(s / (SprintSpeedRef * 0.6f)); runW = 0f; idleW = 1f - sprintW; }
                else { sprintW = 0f; runW = Mathf.Clamp01(s / (RunSpeedRef * BlendAt)); idleW = 1f - runW; }
            }
            target[0] = idleW; target[1] = runW; target[2] = sprintW; target[3] = airW;
            if (loco[3] != null && airW > 0f && loco[3].Weight < 0.05f) loco[3].Time = 0f;   // a new leap: the air clip from its start
            for (int i = 0; i < 4; i++)
            {
                if (loco[i] == null || i == 1) continue;
                loco[i].Weight = Mathf.MoveTowards(loco[i].Weight, target[i], dt * 6f);
                if (i == 2) continue;   // the sprint keeps the run's stride clock (below)
                loco[i].Time += dt;
            }
            // the run's share goes to the two directions either side of where it moves
            dirRef[0] = RunSpeedRef;
            float a = Mathf.Repeat(MoveAngle, 360f), sum = 0f;
            for (int k = 0; k < 4; k++)
            {
                dw[k] = 0f;
                if (dirRun[k]?.B == null) continue;
                dw[k] = Mathf.Max(0f, 1f - Mathf.Abs(Mathf.DeltaAngle(a, k * 90f)) / 90f);
                sum += dw[k];
            }
            if (sum < 1e-3f) { dw[0] = 1f; sum = 1f; }   // no clip for that direction: the run ahead
            float refBlend = 0f, durBlend = 0f;
            for (int k = 0; k < 4; k++)
            {
                dw[k] /= sum; DirWeight[k] = dw[k];
                if (dirRun[k]?.B == null) continue;
                refBlend += dw[k] * dirRef[k]; durBlend += dw[k] * dirRun[k].B.Clip.Duration;
            }
            float stride = Mathf.Max(0.5f, StrideScale);
            float runRate = Mathf.Clamp(LocoSpeed / Mathf.Max(0.1f, refBlend * stride), MinRate, MaxRate); lastRunRate = runRate; RunRef = refBlend * stride;
            // run and sprint share one stride clock: firing cancels a sprint, and two clocks crossed the legs at each switch
            float runStep = runRate / Mathf.Max(0.05f, durBlend), sprintStep = runStep;
            var sp = loco[2];
            if (sp?.B != null) sprintStep = Mathf.Clamp(LocoSpeed / (SprintSpeedRef * stride), 0.7f, SprintMaxRate) / Mathf.Max(0.05f, sp.B.Clip.Duration);
            float runSum = 0f; for (int k = 0; k < 4; k++) if (dirRun[k] != null) runSum += dirRun[k].Weight;
            float sprintShare = sp != null && sp.Weight + runSum > 0.001f ? sp.Weight / (sp.Weight + runSum) : 0f;
            runPhase = Mathf.Repeat(runPhase + dt * Mathf.Lerp(runStep, sprintStep, sprintShare), 1f);
            if (sp?.B != null) sp.Time = Mathf.Repeat(runPhase + SprintPhase, 1f) * sp.B.Clip.Duration;
            legsMove = Mathf.MoveTowards(legsMove, Grounded ? Mathf.Clamp01((LocoSpeed - 0.6f) / 1.6f) : 0f, dt * 5f);
            for (int k = 0; k < 4; k++)
            {
                var tr = dirRun[k]; if (tr?.B == null) continue;
                tr.Weight = Mathf.MoveTowards(tr.Weight, runW * dw[k], dt * 6f);
                tr.Time = Mathf.Repeat(runPhase + DirPhase[k], 1f) * tr.B.Clip.Duration;
            }
            if (hold != null)
            {
                hold.Weight = Mathf.MoveTowards(hold.Weight, holdOn ? 1f : 0f, dt * 5f);
                hold.Time += dt;
                if (!holdOn && hold.Weight <= 0f) hold = null;
            }
            if (aim != null)
            {
                aim.Weight = Mathf.MoveTowards(aim.Weight, Aiming ? 1f : 0f, dt * AimRate);
                if (!aimStill) aim.Time += dt;
            }
            // actions run at the hit-stop's rate while it lasts (locomotion and the aim keep time: the feet never skate)
            float adt = dt;
            if (hitStopLeft > 0f) { float h = Mathf.Min(dt, hitStopLeft); adt = dt - h + h * hitStopRate; hitStopLeft -= dt; }
            Advance(upper, adt); Advance(full, adt);
            for (int i = 0; i < fadingUpper.Count; i++) Advance(fadingUpper[i], adt);
            for (int i = 0; i < fadingFull.Count; i++) Advance(fadingFull[i], adt);
            fadingUpper.RemoveAll(f => f.Weight <= 0f); fadingFull.RemoveAll(f => f.Weight <= 0f);

            // reset to bind, then layer
            poseNo++;
            for (int k = 0; k < drivenList.Count; k++) { int i = drivenList[k]; P[i] = bindP[i]; R[i] = bindR[i]; }
            float accumulated = 0f;
            void Loco(Track tr)
            {
                if (tr?.B == null || tr.Weight <= 0.001f) return;
                accumulated += tr.Weight;
                Apply(tr, tr.Weight / accumulated, false, tr.Loop);
            }
            Loco(loco[0]);
            for (int k = 0; k < 4; k++) Loco(dirRun[k]);
            Loco(loco[2]); Loco(loco[3]);
            if (hold != null && hold.Weight > 0.001f) Apply(hold, hold.Weight, true, true);
            if (aim != null && aim.Weight > 0.001f) Apply(aim, AimEase ? aim.Weight * aim.Weight * (3f - 2f * aim.Weight) : aim.Weight, true, true);
            // the shield as the stance holds it (against the model), before any action moves the body under it
            Quaternion shieldStance = Quaternion.identity; Vector3 shieldStanceAxis = Vector3.up;
            if (shieldSocket)
            {
                Flush();
                shieldStance = Quaternion.Inverse(transform.rotation) * shieldSocket.rotation; shieldStanceAxis = shieldSocket.rotation * ShieldLongAxis;
            }
            for (int i = 0; i < fadingUpper.Count; i++) Apply(fadingUpper[i], fadingUpper[i].Weight, true, fadingUpper[i].Loop);
            if (upper != null && upper.Weight > 0f) Apply(upper, upper.Weight, true, upper.Loop);
            for (int i = 0; i < fadingFull.Count; i++) Apply(fadingFull[i], fadingFull[i].Weight, false, fadingFull[i].Loop);
            if (full != null && full.Weight > 0f) Apply(full, full.Weight, false, full.Loop);
            if (blendLeft > 0f)
            {
                blendLeft -= dt;
                float k = Mathf.Clamp01(blendLeft / Mathf.Max(0.01f, blendTotal)); k = k * k * (3f - 2f * k);   // eased: no kick at either end
                // running, the legs take the new stance's run at once (the runs share one stride clock): held to the snapshot they
                // froze mid-stride while the body ran on (the planted foot slid up to 6.5 m/s)
                float legK = k * (1f - legsMove);
                for (int j = 0; j < drivenList.Count; j++)
                {
                    int i = drivenList[j];
                    float ki = upperSet[i] ? k : legK;
                    P[i] = Vector3.Lerp(P[i], snapP[i], ki);
                    R[i] = Quaternion.Slerp(R[i], snapR[i], ki);
                }
            }
            Flush();
            if (shieldSocket)
            {
                ShieldPose(shieldStance, shieldStanceAxis);
                // the shield arm was turned on the transforms themselves: written again next frame whatever the pose
                if (shieldArmI >= 0) lastR[shieldArmI] = new Quaternion(9f, 9f, 9f, 9f);
                if (shieldForearmI >= 0) lastR[shieldForearmI] = new Quaternion(9f, 9f, 9f, 9f);
            }
            if (upper != null) EndCheck(ref upper);
            if (full != null) EndCheck(ref full);
        }

        /// <summary>The pose made so far onto the bones (only those a clip drives, only where they changed).</summary>
        void Flush()
        {
            for (int k = 0; k < drivenList.Count; k++)
            {
                int i = drivenList[k];
                Vector3 p = P[i]; Quaternion r = R[i];
                Vector3 lp = lastP[i]; Quaternion lr = lastR[i];
                if (p.x == lp.x && p.y == lp.y && p.z == lp.z && r.x == lr.x && r.y == lr.y && r.z == lr.z && r.w == lr.w) continue;
                var t = all[i]; if (!t) continue;
                t.SetLocalPositionAndRotation(p, r);
                lastP[i] = p; lastR[i] = r;
            }
        }

        void EndCheck(ref Track t)
        {
            if (t.Ending && t.Weight <= 0f)
            {
                var cb = t.OnEnd; t = null; cb?.Invoke();
            }
        }

        void Apply(Track tr, float w, bool upperOnly, bool loop)
        {
            var b = tr.B; var c = b.Clip;
            c.FrameAt(tr.Time, loop, out int f0, out int f1, out float a);
            // a whole-body action that lets the legs run: they take the action only as much as the body stands still
            float legW = !upperOnly && tr.LegsYield ? w * (1f - legsMove) : w;
            // steadied upper body: the clip's own hip turn, so its upper root can be set against the hips the legs have now
            bool steady = (upperOnly ? SteadyUpper : tr.LegsYield) && centreI >= 0 && b.UpperRootCh >= 0;
            Quaternion clipCentre = centreBind;
            if (steady && b.Centre >= 0) { Vector3 cpos = Vector3.zero; c.SampleFast(b.Centre, f0, f1, a, ref cpos, ref clipCentre, out _, out _); }
            bool shield = shieldSocketI >= 0 && shieldBranch != null;
            // the hips first: the upper root is set against them
            if (!upperOnly && b.Centre >= 0) Channel(b.Centre, legW);
            var targets = b.Target; var ups = b.Upper;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] < 0) continue;
                if (!upperOnly && i == b.Centre) continue;
                if (upperOnly && !ups[i]) continue;
                Channel(i, ups[i] ? w : legW);
            }
            void Channel(int i, float wi)
            {
                int ti = b.Target[i];
                if (ti < 0) return;
                // a held shield: its socket stays the model's shield grip, and actions leave the shield arm to the stance
                if (shield && (ti == shieldSocketI || (tr.Action && shieldBranch[ti]))) return;
                Vector3 p = P[ti]; Quaternion r = R[ti];
                Vector3 cp = p; Quaternion cr = r;
                c.SampleFast(i, f0, f1, a, ref cp, ref cr, out bool hp, out bool hr);
                if (hp && tr.LockRoot && i == b.Centre)
                {
                    // SM2 attack clips carry the body away from where the idle keeps it (the game moves the creature to match);
                    // here the base monster does the moving, so the drift between the clip's ends is taken out
                    // (a clip cut short at its hand-off, a punch of a combo: the drift is taken out up to the hand-off, so each punch
                    // starts and hands over where the idle keeps the hips; SM2's fist combo lands each punch 18-67 cm from the last)
                    float span = tr.EndAt > 0f ? tr.EndAt : c.Duration;
                    var off = Vector3.Lerp(b.First, tr.EndAt > 0f ? tr.LockEnd : b.Last, span > 0f ? Mathf.Clamp01(tr.Time / span) : 0f) - home;
                    cp.x -= off.x; cp.z -= off.z;
                }
                else if (hp && loop && i == b.Centre && PinnedHips.Count > 0 && PinnedHips.Contains(c.Name))
                {
                    // a loop whose hips jump in the clip itself: they stay where the loop starts them over the floor
                    cp.x = b.First.x; cp.z = b.First.z;
                }
                else if (hp && loop && LoopDriftFix && i == b.Centre && b.Drifts && c.Duration > 0f)
                {
                    // a loop whose hips end somewhere else than they began (SM2's pistol strafe left: 30 cm a loop) snapped
                    // back at every wrap; the game moves the body, so that drift is spread out and taken away
                    var off = (b.Last - b.First) * (Mathf.Repeat(tr.Time, c.Duration) / c.Duration);
                    cp.x -= off.x; cp.z -= off.z;
                }
                if (steady && i == b.UpperRootCh)
                {
                    // world = centre * upperRoot: keep the clip's (centre * upperRoot) whatever the legs' centre is doing
                    cr = Quaternion.Inverse(R[centreI]) * clipCentre * cr;
                    hr = true;
                }
                if (hp) P[ti] = wi >= 0.999f ? cp : Vector3.Lerp(p, cp, wi);
                if (hr) R[ti] = wi >= 0.999f ? cr : Blend(tr, ti, r, cr, wi);
            }
        }

        /// <summary>
        /// A rotation blend that keeps to the way round it started on. SM2's power sword overhead ends with the hips turned 172-180
        /// degrees from the idle's (the power fist's fourth punch 160), and its cuts end with the sword arm as far from the run's:
        /// blended across that, the shortest way round flips side from one frame to the next as the angle crosses 180, and the hips
        /// swung back through it in a frame (the head 35 cm in 13 ms, the sword arm 1.35 m). A layer coming in or going out takes the
        /// shorter way when it starts, then follows both poses on from there. Only the hips and the arms (a Lictor's two
        /// pairs) turn that far.
        /// </summary>
        Quaternion Blend(Track tr, int ti, Quaternion a, Quaternion b, float w)
        {
            int k = wayOf[ti];
            if (k < 0) return Quaternion.Slerp(a, b, w);
            if (tr.WayPose == null) { tr.WayPose = new int[ways]; tr.WayA = new Quaternion[ways]; tr.WayB = new Quaternion[ways]; }
            if (tr.WayPose[k] == poseNo - 1) { a = Near(a, tr.WayA[k]); b = Near(b, tr.WayB[k]); } else b = Near(b, a);
            tr.WayPose[k] = poseNo; tr.WayA[k] = a; tr.WayB[k] = b;
            return SlerpRaw(a, b, w, Quaternion.Dot(a, b));
        }
        int poseNo = 1;
        /// <summary>The same rotation, written on the side of the other one.</summary>
        static Quaternion Near(Quaternion q, Quaternion to) => Quaternion.Dot(q, to) < 0f ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q;

        /// <summary>Slerp along the arc these two quaternions span as given (no turning to the short way).</summary>
        static Quaternion SlerpRaw(Quaternion a, Quaternion b, float t, float d)
        {
            float th = Mathf.Acos(Mathf.Clamp(d, -1f, 1f)), s = Mathf.Sin(th);
            if (s < 1e-5f) return Quaternion.Slerp(a, b, t);
            float wa = Mathf.Sin((1f - t) * th) / s, wb = Mathf.Sin(t * th) / s;
            return new Quaternion(wa * a.x + wb * b.x, wa * a.y + wb * b.y, wa * a.z + wb * b.z, wa * a.w + wb * b.w);
        }
    }
}
