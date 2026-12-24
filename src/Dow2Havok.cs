using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// The skeleton embedded in a DoW II Havok clip packfile (every clip carries its own; bone counts can differ
    /// between clips of one unit). Names match the model's FOLDSKEL/DATABONE names case-insensitively.
    /// </summary>
    public sealed class Dow2HavokSkeleton
    {
        public string Name;
        public string[] Bones;
        public short[] Parents;         // -1 = root; parents come before children
        public float[] RefPose;         // [bone * 10 + dof], Havok space: tx ty tz qx qy qz qw sx sy sz

        public int IndexOf(string bone)
        {
            for (int i = 0; i < Bones.Length; i++) if (string.Equals(Bones[i], bone, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public Vector3 RefTranslation(int bone, bool unity = true) => Dow2HavokClip.T(RefPose, bone * 10, unity);
        public Quaternion RefRotation(int bone, bool unity = true) => Dow2HavokClip.R(RefPose, bone * 10, unity);
        public Vector3 RefScale(int bone) => new Vector3(RefPose[bone * 10 + 7], RefPose[bone * 10 + 8], RefPose[bone * 10 + 9]);
    }

    /// <summary>
    /// One decoded DoW II animation (Havok 4.5.1 hkDeltaCompressedSkeletalAnimation or hkInterleavedSkeletalAnimation):
    /// per-frame local transforms (T * R * S, Y up, metres) for each track, plus the bone each track drives.
    /// Data is kept exactly as decoded, in Havok space; the accessors normalise rotations and, by default
    /// (unity = true), convert to Unity space by negating X, the same rule the model port uses:
    /// position (x, y, z) -> (-x, y, z), rotation (x, y, z, w) -> (x, -y, -z, w), scale unchanged.
    /// Clips are immutable once decoded, so one instance can be shared between threads.
    /// </summary>
    public sealed class Dow2HavokClip
    {
        public string Unit;             // the .hkanim (or .hkx) path it came from
        public string Key;              // "stance\clip"
        public string Class;            // Havok class name
        public float Duration, Fps;     // Fps = (Frames - 1) / Duration (15 or 30 for most clips)
        public int Frames, Tracks;
        public int BlockSize;           // delta clips only
        public int BlendHint;           // hkAnimationBinding: 0 normal, 1 additive
        public bool Additive => BlendHint == 1;
        public int[] TrackToBone;       // track -> embedded skeleton bone index (-1 when out of range)
        public string[] TrackBone;      // track -> bone name (null when out of range)
        public Dow2HavokSkeleton Skeleton;
        public float[] Data;            // [(frame * Tracks + track) * 10 + dof], tx ty tz qx qy qz qw sx sy sz, raw

        public bool IsDelta => Class == "hkDeltaCompressedSkeletalAnimation";

        /// <summary>Track driving this bone (case-insensitive), or -1.</summary>
        public int TrackOf(string bone)
        {
            for (int i = 0; i < TrackBone.Length; i++) if (string.Equals(TrackBone[i], bone, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public Vector3 Translation(int frame, int track, bool unity = true) => T(Data, (frame * Tracks + track) * 10, unity);
        public Quaternion Rotation(int frame, int track, bool unity = true) => R(Data, (frame * Tracks + track) * 10, unity);
        public Vector3 Scale(int frame, int track) { int o = (frame * Tracks + track) * 10; return new Vector3(Data[o + 7], Data[o + 8], Data[o + 9]); }

        /// <summary>
        /// Frames around a time. loop: time wraps over [0, Duration) (the last frame repeats the first, so it never
        /// blends back to frame 0); otherwise time is clamped to [0, Duration].
        /// </summary>
        public void FrameAt(float time, bool loop, out int f0, out int f1, out float a)
        {
            if (Frames <= 1 || !(Duration > 0)) { f0 = f1 = 0; a = 0; return; }
            double t = time;
            if (loop) { t %= Duration; if (t < 0) t += Duration; }
            else t = t < 0 ? 0 : t > Duration ? Duration : t;
            double ft = t / Duration * (Frames - 1);
            f0 = (int)Math.Floor(ft);
            if (f0 >= Frames - 1) { f0 = f1 = Frames - 1; a = 0; return; }
            if (f0 < 0) f0 = 0;
            f1 = f0 + 1;
            a = (float)(ft - f0);
        }

        /// <summary>Local transform of a track at a time: translation/scale lerp, rotation slerp (shortest path).</summary>
        public void Sample(int track, float time, bool loop, out Vector3 translation, out Quaternion rotation, out Vector3 scale, bool unity = true)
        {
            FrameAt(time, loop, out int f0, out int f1, out float a);
            int o0 = (f0 * Tracks + track) * 10, o1 = (f1 * Tracks + track) * 10;
            var d = Data;
            float Lerp(int k) => d[o0 + k] + (d[o1 + k] - d[o0 + k]) * a;
            float sx = unity ? -1f : 1f;
            translation = new Vector3(sx * Lerp(0), Lerp(1), Lerp(2));
            scale = new Vector3(Lerp(7), Lerp(8), Lerp(9));
            Slerp(d, o0 + 3, o1 + 3, a, out double x, out double y, out double z, out double w);
            rotation = unity ? new Quaternion((float)x, (float)-y, (float)-z, (float)w) : new Quaternion((float)x, (float)y, (float)z, (float)w);
        }

        internal static Vector3 T(float[] d, int o, bool unity) => new Vector3(unity ? -d[o] : d[o], d[o + 1], d[o + 2]);

        internal static Quaternion R(float[] d, int o, bool unity)
        {
            double x = d[o + 3], y = d[o + 4], z = d[o + 5], w = d[o + 6];
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (n > 1e-12) { x /= n; y /= n; z /= n; w /= n; } else { x = y = z = 0; w = 1; }
            return unity ? new Quaternion((float)x, (float)-y, (float)-z, (float)w) : new Quaternion((float)x, (float)y, (float)z, (float)w);
        }

        static void Slerp(float[] d, int i0, int i1, float a, out double x, out double y, out double z, out double w)
        {
            double ax = d[i0], ay = d[i0 + 1], az = d[i0 + 2], aw = d[i0 + 3];
            double bx = d[i1], by = d[i1 + 1], bz = d[i1 + 2], bw = d[i1 + 3];
            double na = Math.Sqrt(ax * ax + ay * ay + az * az + aw * aw), nb = Math.Sqrt(bx * bx + by * by + bz * bz + bw * bw);
            if (na < 1e-12) { ax = ay = az = 0; aw = 1; na = 1; }
            if (nb < 1e-12) { bx = by = bz = 0; bw = 1; nb = 1; }
            ax /= na; ay /= na; az /= na; aw /= na; bx /= nb; by /= nb; bz /= nb; bw /= nb;
            double dot = ax * bx + ay * by + az * bz + aw * bw;
            if (dot < 0) { dot = -dot; bx = -bx; by = -by; bz = -bz; bw = -bw; }
            double k0, k1;
            if (dot > 0.9995) { k0 = 1 - a; k1 = a; }
            else
            {
                double th = Math.Acos(dot), s = Math.Sin(th);
                k0 = Math.Sin((1 - a) * th) / s; k1 = Math.Sin(a * th) / s;
            }
            x = k0 * ax + k1 * bx; y = k0 * ay + k1 * by; z = k0 * az + k1 * bz; w = k0 * aw + k1 * bw;
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            x /= n; y /= n; z /= n; w /= n;
        }

        public override string ToString() => $"{Key}: {Class} {Frames} frames {Duration:0.###}s {Fps:0.#}fps {Tracks} tracks on {Skeleton?.Bones.Length ?? 0} bones";
    }

    /// <summary>
    /// Dawn of War II Havok animation reader. A unit's clips are in "&lt;unit&gt;.hkanim" next to its .model
    /// (Relic Chunky: FOLDHAAS > DATAHAWS per stance, each a bundle of "stance\clip" packfiles), and some also as
    /// loose "&lt;unit dir&gt;/animations/&lt;stance&gt;/&lt;clip&gt;.hkx" (byte-identical). Packfiles are Havok-4.5.1-r1,
    /// version 4, 32-bit little endian; member offsets are hard-coded from the files' own hkClass reflection.
    /// Format: research/dow2/FORMAT-havok.md; API and axes: research/dow2/FORMAT-animport.md.
    /// Parsed bundles and decoded clips are cached; every public method is thread-safe.
    /// </summary>
    public static class Dow2Havok
    {
        public sealed class Entry { public string Stance, Key; public int Offset, Size; }

        public sealed class Bundle
        {
            public string Path;
            public byte[] Bytes;
            public readonly List<Entry> Entries = new List<Entry>();
            internal readonly Dictionary<string, Entry> ByKey = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            public Entry Find(string key) => ByKey.TryGetValue(NormKey(key), out var e) ? e : null;
        }

        static readonly object gate = new object();
        static readonly Dictionary<string, Lazy<Bundle>> bundles = new Dictionary<string, Lazy<Bundle>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Lazy<List<Dow2HavokClip>>> clips = new Dictionary<string, Lazy<List<Dow2HavokClip>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>"stance/clip" or "stance\clip" -> "stance\clip".</summary>
        public static string NormKey(string key) => (key ?? "").Replace('/', '\\').Trim('\\');

        /// <summary>
        /// Unit folder and .hkanim path from "art/race_ork/troops/boy", ".../boy/boy.model" or ".../boy/boy.hkanim".
        /// A bare folder uses "&lt;folder&gt;/&lt;last folder name&gt;.hkanim".
        /// </summary>
        public static void ResolveUnit(string unit, out string dir, out string hkanim)
        {
            string u = (unit ?? "").Replace('\\', '/').Trim('/');
            string file = u.Substring(u.LastIndexOf('/') + 1);
            int dot = file.LastIndexOf('.');
            if (dot > 0 && (file.EndsWith(".model", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".hkanim", StringComparison.OrdinalIgnoreCase)))
            {
                dir = u.Substring(0, Math.Max(0, u.Length - file.Length)).TrimEnd('/');
                hkanim = (dir.Length > 0 ? dir + "/" : "") + file.Substring(0, dot) + ".hkanim";
            }
            else { dir = u; hkanim = u + "/" + file + ".hkanim"; }
        }

        static string LoosePath(string dir, string key) => dir + "/animations/" + NormKey(key).Replace('\\', '/') + ".hkx";

        /// <summary>The unit's parsed .hkanim (cached), or null when it has none.</summary>
        public static Bundle GetBundle(string unit)
        {
            ResolveUnit(unit, out _, out string path);
            if (!Dow2Files.Exists(path)) return null;
            Lazy<Bundle> lz;
            lock (gate)
                if (!bundles.TryGetValue(path, out lz)) bundles[path] = lz = new Lazy<Bundle>(() => ParseBundle(Dow2Files.Read(path), path));
            try { return lz.Value; }
            catch { lock (gate) if (bundles.TryGetValue(path, out var cur) && cur == lz) bundles.Remove(path); throw; }
        }

        /// <summary>
        /// .hkanim body: Relic Chunky; each DATAHAWS (chunk name = stance) holds u32 count, count x (u32 len, name),
        /// then count x (u32 size, packfile[size]) in the same order (size 0 = no clip, e.g. "\ragdoll").
        /// </summary>
        public static Bundle ParseBundle(byte[] b, string what = "hkanim")
        {
            var ck = Dow2Chunky.Parse(b, what);
            var bu = new Bundle { Path = what, Bytes = b };
            foreach (var fold in ck.Roots)
                foreach (var c in fold.Children)
                {
                    if (c.Id != "HAWS") continue;
                    int p = c.DataOffset, end = c.DataOffset + c.DataSize;
                    int n = I32(b, p, end); p += 4;
                    var names = new string[n];
                    for (int i = 0; i < n; i++)
                    {
                        int l = I32(b, p, end);
                        if (l < 0 || p + 4 + l > end) throw new InvalidDataException($"{what}: bad clip name in {c.Name}");
                        names[i] = Latin1(b, p + 4, l); p += 4 + l;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        int sz = I32(b, p, end); p += 4;
                        if (sz < 0 || p + sz > end) throw new InvalidDataException($"{what}: clip {names[i]} runs past its chunk");
                        var e = new Entry { Stance = c.Name, Key = NormKey(names[i]), Offset = p, Size = sz };
                        bu.Entries.Add(e);
                        if (sz > 0 && !bu.ByKey.ContainsKey(e.Key)) bu.ByKey[e.Key] = e;
                        p += sz;
                    }
                }
            return bu;
        }

        /// <summary>
        /// Every clip key ("stance\clip") the unit has, from its .hkanim and loose .hkx files, sorted. By default only
        /// packfiles that hold an animation are listed: "...\ragdoll" entries (hkRagdollInstance/hkPhysicsData) and a
        /// few empty containers (2 chaos chainsword clips) are left out; includeNonAnimation lists them too.
        /// </summary>
        public static List<string> ClipKeys(string unit, bool includeNonAnimation = false)
        {
            ResolveUnit(unit, out string dir, out _);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bu = GetBundle(unit);
            if (bu != null)
                foreach (var kv in bu.ByKey)
                    if (includeNonAnimation || HasAnimation(bu.Bytes, kv.Value.Offset, kv.Value.Size)) set.Add(kv.Key);
            string pre = dir + "/animations/";
            foreach (var p in Dow2Files.List(pre))
            {
                if (!p.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)) continue;
                string k = NormKey(p.Substring(pre.Length, p.Length - pre.Length - 4));
                if (set.Contains(k) || (bu != null && bu.Find(k) != null)) continue;
                if (!includeNonAnimation) { try { var b = Dow2Files.Read(p); if (!HasAnimation(b, 0, b.Length)) continue; } catch { continue; } }
                set.Add(k);
            }
            var l = new List<string>(set);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        public static bool Has(string unit, string key)
        {
            ResolveUnit(unit, out string dir, out _);
            var bu = GetBundle(unit);
            return (bu != null && bu.Find(key) != null) || Dow2Files.Exists(LoosePath(dir, key));
        }

        /// <summary>First animation of a clip (cached). Reads the .hkanim, else the loose .hkx. Throws when missing.</summary>
        public static Dow2HavokClip Load(string unit, string key)
        {
            var l = LoadAll(unit, key);
            if (l.Count == 0) throw new InvalidDataException($"{unit} {key}: packfile holds no animation");
            return l[0];
        }

        public static Dow2HavokClip TryLoad(string unit, string key)
        {
            try { return Has(unit, key) ? Load(unit, key) : null; } catch { return null; }
        }

        /// <summary>Every animation in a clip's packfile (almost always one; a few structures hold up to 13). Cached.</summary>
        public static List<Dow2HavokClip> LoadAll(string unit, string key)
        {
            ResolveUnit(unit, out string dir, out string hk);
            key = NormKey(key);
            string ck = hk + "|" + key;
            Lazy<List<Dow2HavokClip>> lz;
            lock (gate)
                if (!clips.TryGetValue(ck, out lz))
                    clips[ck] = lz = new Lazy<List<Dow2HavokClip>>(() =>
                    {
                        var bu = GetBundle(unit);
                        var e = bu?.Find(key);
                        if (e != null) return Decode(bu.Bytes, e.Offset, e.Size, hk, key);
                        string loose = LoosePath(dir, key);
                        if (Dow2Files.Exists(loose)) { var b = Dow2Files.Read(loose); return Decode(b, 0, b.Length, loose, key); }
                        throw new FileNotFoundException($"no clip {key} for {hk}");
                    });
            try { return lz.Value; }
            catch { lock (gate) if (clips.TryGetValue(ck, out var cur) && cur == lz) clips.Remove(ck); throw; }
        }

        /// <summary>Decodes a loose .hkx straight from the archives (not cached).</summary>
        public static List<Dow2HavokClip> LoadHkx(string path)
        {
            var b = Dow2Files.Read(path);
            string key = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            int a = path.Replace('\\', '/').IndexOf("/animations/", StringComparison.OrdinalIgnoreCase);
            if (a >= 0) key = NormKey(path.Replace('\\', '/').Substring(a + 12, path.Length - a - 12 - 4));
            return Decode(b, 0, b.Length, path, key);
        }

        /// <summary>Drops every cached bundle and clip.</summary>
        public static void ClearCache() { lock (gate) { bundles.Clear(); clips.Clear(); } }

        /// <summary>True when the packfile at b[off .. off+size) holds a skeletal animation (reads only its fixup tables).</summary>
        public static bool HasAnimation(byte[] b, int off, int size)
        {
            try { return size > 0 && new Packfile(b, off, size, "packfile").HasAnimation; } catch { return false; }
        }

        /// <summary>Decodes every animation in the packfile at b[off .. off+size).</summary>
        public static List<Dow2HavokClip> Decode(byte[] b, int off, int size, string unit = null, string key = null)
        {
            var pf = new Packfile(b, off, size, key ?? unit ?? "packfile");
            return pf.Animations(unit, key);
        }

        // ---------------------------------------------------------------------------------------------------------
        static int I32(byte[] b, int p, int end)
        {
            if (p < 0 || p + 4 > end) throw new InvalidDataException("read past the end");
            return BitConverter.ToInt32(b, p);
        }

        static string Latin1(byte[] b, int p, int n)
        {
            var c = new char[n];
            for (int i = 0; i < n; i++) c[i] = (char)b[p + i];
            return new string(c);
        }

        /// <summary>A Havok-4.5.1-r1 packfile (fileVersion 4, 32-bit pointers) inside a byte array.</summary>
        sealed class Packfile
        {
            struct Sec
            {
                public string Name; public int Start, Size;        // absolute in b; Size = object data [0, localFixups)
                public Dictionary<int, int> Loc; public Dictionary<int, (int sec, int off)> Glo;
            }

            readonly byte[] b; readonly string what;
            readonly Sec[] secs;
            readonly List<(int sec, int off, string cls)> objects = new List<(int, int, string)>();   // sorted by (sec, off)
            static readonly byte[] Magic = { 0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10 };

            public Packfile(byte[] b, int off, int size, string what)
            {
                this.b = b; this.what = what;
                if (size < 64 || off < 0 || off + size > b.Length) throw new InvalidDataException(what + ": packfile too small");
                for (int i = 0; i < 8; i++) if (b[off + i] != Magic[i]) throw new InvalidDataException(what + ": not a Havok packfile");
                int ver = BitConverter.ToInt32(b, off + 12);
                if (b[off + 16] != 4 || b[off + 17] != 1) throw new InvalidDataException($"{what}: packfile layout {b[off + 16]}/{b[off + 17]} (only 32-bit little endian is known)");
                string cv = Encoding.ASCII.GetString(b, off + 40, 16).TrimEnd('\0');
                int z = cv.IndexOf('\0'); if (z >= 0) cv = cv.Substring(0, z);
                if (ver != 4 || !cv.StartsWith("Havok-4.5")) throw new InvalidDataException($"{what}: {cv} v{ver} (only Havok-4.5.1 v4 is known)");
                int nsec = BitConverter.ToInt32(b, off + 20);
                if (nsec <= 0 || nsec > 16 || 64 + 48 * nsec > size) throw new InvalidDataException(what + ": bad section count");
                secs = new Sec[nsec];
                for (int i = 0; i < nsec; i++)
                {
                    int o = off + 64 + 48 * i;
                    int n = 0; while (n < 19 && b[o + n] != 0) n++;
                    int st = BitConverter.ToInt32(b, o + 20);
                    int lf = BitConverter.ToInt32(b, o + 24), gf = BitConverter.ToInt32(b, o + 28), vf = BitConverter.ToInt32(b, o + 32);
                    int ex = BitConverter.ToInt32(b, o + 36), end = BitConverter.ToInt32(b, o + 44);
                    if (st < 0 || end < 0 || st + end > size || lf < 0 || lf > gf || gf > vf || vf > ex || ex > end)
                        throw new InvalidDataException($"{what}: bad section {i}");
                    int s = off + st;
                    var sec = new Sec { Name = Latin1(b, o, n), Start = s, Size = lf, Loc = new Dictionary<int, int>(), Glo = new Dictionary<int, (int, int)>() };
                    for (int p = lf; p + 8 <= gf; p += 8)
                    {
                        uint a = BitConverter.ToUInt32(b, s + p);
                        if (a != 0xFFFFFFFF) sec.Loc[(int)a] = BitConverter.ToInt32(b, s + p + 4);
                    }
                    for (int p = gf; p + 12 <= vf; p += 12)
                    {
                        uint a = BitConverter.ToUInt32(b, s + p);
                        if (a != 0xFFFFFFFF) sec.Glo[(int)a] = (BitConverter.ToInt32(b, s + p + 4), BitConverter.ToInt32(b, s + p + 8));
                    }
                    secs[i] = sec;
                }
                // Virtual fixups: one per object, (u32 objOffset, u32 classNameSection, u32 classNameOffset).
                for (int i = 0; i < nsec; i++)
                {
                    int o = off + 64 + 48 * i, s = secs[i].Start;
                    int vf = BitConverter.ToInt32(b, o + 32), ex = BitConverter.ToInt32(b, o + 36);
                    for (int p = vf; p + 12 <= ex; p += 12)
                    {
                        uint a = BitConverter.ToUInt32(b, s + p);
                        if (a == 0xFFFFFFFF) continue;
                        objects.Add((i, (int)a, Cstr(BitConverter.ToInt32(b, s + p + 4), BitConverter.ToInt32(b, s + p + 8))));
                    }
                }
                objects.Sort((x, y) => x.sec != y.sec ? x.sec.CompareTo(y.sec) : x.off.CompareTo(y.off));
            }

            public bool HasAnimation
            {
                get { foreach (var ob in objects) if (ob.cls.EndsWith("SkeletalAnimation", StringComparison.Ordinal)) return true; return false; }
            }

            int Abs(int si, int o, int n)
            {
                if ((uint)si >= (uint)secs.Length || o < 0 || o + n > secs[si].Size) throw new InvalidDataException($"{what}: read outside section {si} at {o}");
                return secs[si].Start + o;
            }
            int I32(int si, int o) => BitConverter.ToInt32(b, Abs(si, o, 4));
            uint U32(int si, int o) => BitConverter.ToUInt32(b, Abs(si, o, 4));
            float F32(int si, int o) => BitConverter.ToSingle(b, Abs(si, o, 4));

            string Cstr(int si, int o)
            {
                int p = Abs(si, o, 0), e = p, lim = secs[si].Start + secs[si].Size;
                while (e < lim && b[e] != 0) e++;
                return Latin1(b, p, e - p);
            }

            /// <summary>Pointer field at (si, o) resolved through the local/global fixups; false = null.</summary>
            bool Ptr(int si, int o, out int tsi, out int toff)
            {
                if (secs[si].Loc.TryGetValue(o, out toff)) { tsi = si; return true; }
                if (secs[si].Glo.TryGetValue(o, out var g)) { tsi = g.sec; toff = g.off; return true; }
                tsi = -1; toff = 0; return false;
            }

            string CstrAt(int si, int o) => Ptr(si, o, out int s, out int p) ? Cstr(s, p) : null;

            /// <summary>SimpleArray&lt;T&gt; = {T* data, i32 size}.</summary>
            int Array(int si, int o, out int dsi, out int doff)
            {
                int n = I32(si, o + 4);
                if (!Ptr(si, o, out dsi, out doff)) return 0;
                return n;
            }

            Dow2HavokSkeleton Skeleton(int si, int o)
            {
                // hkSkeleton (28): cstring name, SimpleArray<i16> parentIndices, SimpleArray<hkBone*> bones, SimpleArray<hkQsTransform> referencePose
                var sk = new Dow2HavokSkeleton { Name = CstrAt(si, o) ?? "" };
                int np = Array(si, o + 4, out int ps, out int po);
                sk.Parents = new short[np];
                for (int i = 0; i < np; i++) sk.Parents[i] = BitConverter.ToInt16(b, Abs(ps, po + 2 * i, 2));
                int nb = Array(si, o + 12, out int bs, out int bo);
                sk.Bones = new string[nb];
                for (int i = 0; i < nb; i++)      // hkBone (8): cstring name, bool lockTranslation
                    sk.Bones[i] = Ptr(bs, bo + 4 * i, out int s, out int p) ? (CstrAt(s, p) ?? "") : "";
                int nr = Array(si, o + 20, out int rs, out int ro);
                sk.RefPose = new float[nr * 10];
                for (int i = 0; i < nr; i++) ReadQs(rs, ro + 48 * i, sk.RefPose, i * 10);
                return sk;
            }

            /// <summary>hkQsTransform (48): f32 t[4], q[4] (x,y,z,w), s[4] -> 10 floats.</summary>
            void ReadQs(int si, int o, float[] dst, int d)
            {
                int a = Abs(si, o, 48);
                for (int k = 0; k < 3; k++) dst[d + k] = BitConverter.ToSingle(b, a + 4 * k);
                for (int k = 0; k < 4; k++) dst[d + 3 + k] = BitConverter.ToSingle(b, a + 16 + 4 * k);
                for (int k = 0; k < 3; k++) dst[d + 7 + k] = BitConverter.ToSingle(b, a + 32 + 4 * k);
            }

            public List<Dow2HavokClip> Animations(string unit, string key)
            {
                Dow2HavokSkeleton skel = null;
                foreach (var ob in objects) if (ob.cls == "hkSkeleton") { skel = Skeleton(ob.sec, ob.off); break; }
                // hkAnimationBinding (16): hkSkeletalAnimation* animation, SimpleArray<i16> trackToBone, i32 blendHint
                var binds = new Dictionary<(int, int), (short[] t2b, int hint)>();
                foreach (var ob in objects)
                {
                    if (ob.cls != "hkAnimationBinding") continue;
                    if (!Ptr(ob.sec, ob.off, out int asi, out int ao)) continue;
                    int n = Array(ob.sec, ob.off + 4, out int ts, out int to);
                    var t2b = new short[n];
                    for (int i = 0; i < n; i++) t2b[i] = BitConverter.ToInt16(b, Abs(ts, to + 2 * i, 2));
                    binds[(asi, ao)] = (t2b, I32(ob.sec, ob.off + 12));
                }
                var list = new List<Dow2HavokClip>();
                foreach (var ob in objects)
                {
                    bool delta = ob.cls == "hkDeltaCompressedSkeletalAnimation", inter = ob.cls == "hkInterleavedSkeletalAnimation";
                    if (!delta && !inter)
                    {
                        if (ob.cls.EndsWith("SkeletalAnimation", StringComparison.Ordinal)) throw new NotSupportedException($"{what}: {ob.cls} is not supported");
                        continue;
                    }
                    // hkSkeletalAnimation (32): vtable, u16, i16, 8 i32 type, 12 f32 duration, 16 i32 numberOfTracks, 20 extractedMotion*, 24 annotations
                    var c = new Dow2HavokClip
                    {
                        Unit = unit, Key = key, Class = ob.cls, Skeleton = skel,
                        Duration = F32(ob.sec, ob.off + 12), Tracks = I32(ob.sec, ob.off + 16),
                    };
                    if (delta) DecodeDelta(c, ob.sec, ob.off); else DecodeInterleaved(c, ob.sec, ob.off);
                    c.Fps = c.Duration > 0 && c.Frames > 1 ? (c.Frames - 1) / c.Duration : 0;
                    short[] t2b = null;
                    if (binds.TryGetValue((ob.sec, ob.off), out var bd)) { t2b = bd.t2b; c.BlendHint = bd.hint; }
                    c.TrackToBone = new int[c.Tracks]; c.TrackBone = new string[c.Tracks];
                    int nb = skel?.Bones.Length ?? 0;
                    for (int t = 0; t < c.Tracks; t++)
                    {
                        int bone = t2b != null && t2b.Length > 0 ? (t < t2b.Length ? t2b[t] : -1) : t;
                        if (bone < 0 || bone >= nb) bone = -1;
                        c.TrackToBone[t] = bone; c.TrackBone[t] = bone >= 0 ? skel.Bones[bone] : null;
                    }
                    list.Add(c);
                }
                return list;
            }

            static readonly float[] Identity = { 0, 0, 0, 0, 0, 0, 1, 1, 1, 1 };
            static readonly int[] DofBit = { 8, 7, 6, 12, 11, 10, 9, 15, 14, 13 };   // first DOF in the HIGH bit of each group
            static readonly int[] DofComp = { 0, 0, 0, 1, 1, 1, 1, 2, 2, 2 };

            void DecodeDelta(Dow2HavokClip c, int si, int o)
            {
                int ntr = c.Tracks;
                int npos = I32(si, o + 32), bs = I32(si, o + 36);
                int a40 = Abs(si, o + 40, 20);
                int pres = b[a40 + 1];
                int numD = (int)U32(si, o + 44), offI = (int)U32(si, o + 48), scI = (int)U32(si, o + 52), bwI = (int)U32(si, o + 56);
                int qI = (int)U32(si, o + 60), qS = (int)U32(si, o + 64), smI = (int)U32(si, o + 68), sdI = (int)U32(si, o + 76);
                int tbs = (int)U32(si, o + 84);
                // staticMaskSize (72), staticDOFsSize (80) and lastBlockSize (88) are unreliable in these files: ignored.
                int n = Array(si, o + 92, out int bsi, out int boff);
                if (npos <= 0 || bs <= 0 || ntr < 0 || numD < 0) throw new InvalidDataException($"{what}: bad delta header ({npos} poses, block {bs})");
                int buf = Abs(bsi, boff, n);
                void Need(int at, int len) { if (at < 0 || len < 0 || at + len > n) throw new InvalidDataException($"{what}: delta data out of range ({at}+{len} > {n})"); }
                c.Frames = npos; c.BlockSize = bs;
                var data = new float[npos * ntr * 10];
                for (int i = 0; i < npos * ntr; i++) System.Array.Copy(Identity, 0, data, i * 10, 10);
                Need(smI, 2 * ntr);
                int sp = sdI;
                var dynT = new int[Math.Max(numD, 0)]; var dynD = new int[dynT.Length]; int nd = 0;
                for (int t = 0; t < ntr; t++)
                {
                    int m = BitConverter.ToUInt16(b, buf + smI + 2 * t);
                    for (int dof = 0; dof < 10; dof++)
                    {
                        int kind = (m >> (2 * DofComp[dof])) & 3;      // 1 static, 2/3 clear, 0 dynamic per DOF
                        bool stat = kind == 1 || (kind == 0 && ((m >> DofBit[dof]) & 1) == 0);
                        if (kind >= 2) continue;
                        if (stat)
                        {
                            Need(sp, 4);
                            float v = BitConverter.ToSingle(b, buf + sp); sp += 4;
                            for (int f = 0; f < npos; f++) data[(f * ntr + t) * 10 + dof] = v;
                        }
                        else
                        {
                            if (nd >= numD) throw new InvalidDataException($"{what}: more dynamic DOFs than numD {numD}");
                            dynT[nd] = t; dynD[nd] = dof; nd++;
                        }
                    }
                }
                if (nd != numD) throw new InvalidDataException($"{what}: {nd} dynamic DOFs, header says {numD}");
                Need(offI, 4 * numD); Need(scI, 4 * numD); Need(bwI, numD); Need(qI, qS);
                int nblocks = (npos + bs - 1) / bs;
                int q = buf + qI;
                for (int blk = 0; blk < nblocks; blk++)
                {
                    int f0 = blk * bs, nf = Math.Min(bs, npos - f0);
                    int p = blk * tbs;
                    for (int d = 0; d < numD; d++)
                    {
                        float off = BitConverter.ToSingle(b, buf + offI + 4 * d), scale = BitConverter.ToSingle(b, buf + scI + 4 * d);
                        int w = b[buf + bwI + d];
                        int slot = dynT[d] * 10 + dynD[d], stride = ntr * 10;
                        double v = 0;
                        for (int i = 0; i < pres; i++)
                        {
                            if (p + 4 > qS) throw new InvalidDataException($"{what}: quantized data overrun");
                            v = BitConverter.ToSingle(b, q + p); p += 4;
                            if (i < nf) data[(f0 + i) * stride + slot] = (float)v;
                        }
                        int cnt = Math.Max(0, nf - pres);
                        int nbytes = (w * cnt + 7) / 8;
                        if (p + nbytes > qS) throw new InvalidDataException($"{what}: quantized data overrun");
                        double mx = w > 0 ? (double)((1L << w) - 1) : 1;
                        for (int i = 0; i < cnt; i++)
                        {
                            long qv = 0;
                            if (w == 8) qv = b[q + p + i];
                            else if (w > 0)
                            {
                                int bit0 = i * w;
                                for (int k = 0; k < w; k++) { int bit = bit0 + k; if (((b[q + p + (bit >> 3)] >> (bit & 7)) & 1) != 0) qv |= 1L << k; }
                            }
                            v = v + off + (double)scale * qv / mx;      // accumulated in double, as the reference does
                            data[(f0 + pres + i) * stride + slot] = (float)v;
                        }
                        p += nbytes;
                    }
                    if (!(p == (blk + 1) * tbs || (blk == nblocks - 1 && p == qS)))
                        throw new InvalidDataException($"{what}: block {blk} ends at {p}, expected {(blk + 1) * tbs} (or {qS} for the last)");
                }
                c.Data = data;
            }

            void DecodeInterleaved(Dow2HavokClip c, int si, int o)
            {
                // hkInterleavedSkeletalAnimation (40): 32 SimpleArray<hkQsTransform> transforms, frame-major
                int ntr = c.Tracks;
                int n = Array(si, o + 32, out int ts, out int to);
                if (ntr <= 0) { c.Frames = 0; c.Data = new float[0]; return; }
                if (n % ntr != 0) throw new InvalidDataException($"{what}: {n} transforms for {ntr} tracks");
                c.Frames = n / ntr;
                var data = new float[n * 10];
                for (int i = 0; i < n; i++) ReadQs(ts, to + 48 * i, data, i * 10);
                c.Data = data;
            }
        }
    }
}
