using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// A Space Marine 2 animation clip (.sani, "ETNA"), decoded to per-frame local transforms in Unity axes.
    /// Own implementation: chunk 241 = names, 242 (inline) / 246 (+ .sani_data) = QuantizationTo16 data.
    /// Positions: u32 packed x10|y11|z11 with per-channel min/step; rotations: 3 x u16 modified Rodrigues
    /// parameters (axis * tan(angle/4)). SM2 is right-handed: x is mirrored for Unity.
    /// </summary>
    public sealed class Sani
    {
        public string Name;
        public float Duration, Fps;
        public int Frames;
        public string[] Channels;
        // per channel: either a constant or an animated track
        public Vector3[] ConstPos; public bool[] HasConstPos;
        public Quaternion[] ConstRot; public bool[] HasConstRot;
        public int[] AnimPosChannel, AnimRotChannel;
        public Vector3[] AnimPos;       // [frame * nAP + i]
        public Quaternion[] AnimRot;    // [frame * nAR + i]
        public int NAP, NAR;
        public Dictionary<string, int> ChannelIndex = new Dictionary<string, int>();

        static readonly Dictionary<string, string> keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Find(string clip)
        {
            lock (keys)
            {
                if (keys.Count == 0)
                    foreach (var k in Sm2Files.Names(n => n.StartsWith("animation/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".sani", StringComparison.OrdinalIgnoreCase)))
                    {
                        int s = k.LastIndexOf('/');
                        keys[k.Substring(s + 1, k.Length - s - 6)] = k;
                    }
                return keys.TryGetValue(clip, out var key) ? key : null;
            }
        }

        public static Sani Load(string clip)
        {
            using var lap = Lap.Of("SM2 clips");
            string key = Find(clip) ?? throw new System.IO.FileNotFoundException("animation not in Space Marine 2: " + clip);
            var b = Sm2Files.Read(key);
            if (Encoding.ASCII.GetString(b, 0, 4) != "ETNA") throw new FormatException(clip + ": not ETNA");
            var c = new Sani { Name = clip };
            int hdrId = 0; int hdrP = 0, hdrEnd = 0;
            var r = new Rd(b, 6);
            while (r.P + 6 <= b.Length)
            {
                int cid = r.U16(); int end = r.I32(); int p = r.P;
                if (cid == 241)
                {
                    c.Duration = r.F32(); c.Fps = r.F32(); c.Frames = r.I32(); int nch = r.I32(); int nfl = r.I32();
                    c.Channels = new string[nch];
                    for (int i = 0; i < nch; i++) { c.Channels[i] = r.S32(); c.ChannelIndex[c.Channels[i]] = i; }
                }
                else if (cid == 242 || cid == 246) { hdrId = cid; hdrP = p; hdrEnd = end; }
                if (end <= p) break;
                r.P = end;
            }
            if (hdrId == 0) throw new FormatException(clip + ": no animation data");
            var h = new Rd(b, hdrP);
            int comp = h.U16();
            if (comp != 2) throw new NotSupportedException($"{clip}: compression {comp}");
            int ncount = hdrId == 246 ? 7 : 6;
            var cnt = new int[ncount];
            for (int i = 0; i < ncount; i++) cnt[i] = h.I32();
            int nAP = cnt[0], nAR = cnt[1], nAS = cnt[2], nFP = cnt[3], nFR = cnt[4], nFl = cnt[5];
            int[] Lst(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = h.U16(); return a; }
            var lAP = Lst(nAP); var lAR = Lst(nAR); Lst(nAS); var lFP = Lst(nFP); var lFR = Lst(nFR); Lst(nFl);
            int nfloat = 12 + 2 + 6 * nAP + 6 * nAR + 2 * nAS; // an animated scale channel is one value: min + step
            var f = new float[nfloat];
            for (int i = 0; i < nfloat; i++) f[i] = h.F32();
            int nch2 = c.Channels.Length;
            c.ConstPos = new Vector3[nch2]; c.HasConstPos = new bool[nch2];
            c.ConstRot = new Quaternion[nch2]; c.HasConstRot = new bool[nch2];
            for (int i = 0; i < nFP; i++)
            {
                float x = f[0] + h.U16() * f[3], y = f[1] + h.U16() * f[4], z = f[2] + h.U16() * f[5];
                c.ConstPos[lFP[i]] = new Vector3(-x, y, z); c.HasConstPos[lFP[i]] = true;
            }
            for (int i = 0; i < nFR; i++)
            {
                float x = f[6] + h.U16() * f[9], y = f[7] + h.U16() * f[10], z = f[8] + h.U16() * f[11];
                c.ConstRot[lFR[i]] = Mrp(x, y, z); c.HasConstRot[lFR[i]] = true;
            }
            byte[] data; int dp;
            if (hdrId == 246)
            {
                var d = Sm2Files.Read(key + "_data");
                var dr = new Rd(d, 0); dr.U16(); dr.I32();
                data = d; dp = 6;
            }
            else { data = b; dp = h.P; }
            int F = c.Frames;
            // inline clips (242) often carry 8 more bytes between the fixed values and the frames
            // (e.g. Titus's run and sprint): without skipping them every track reads 8 bytes early.
            if (hdrId == 242 && nAS == 0 && hdrEnd - dp - F * (nAP * 4 + nAR * 6) == 8) dp += 8;
            c.NAP = nAP; c.NAR = nAR; c.AnimPosChannel = lAP; c.AnimRotChannel = lAR;
            c.AnimPos = new Vector3[F * nAP]; c.AnimRot = new Quaternion[F * nAR];
            int po = 14, ro = 14 + 6 * nAP;
            for (int fr = 0; fr < F; fr++)
                for (int i = 0; i < nAP; i++)
                {
                    uint v = BitConverter.ToUInt32(data, dp + (fr * nAP + i) * 4);
                    float x = f[po + 6 * i] + (v & 1023) * f[po + 6 * i + 3];
                    float y = f[po + 6 * i + 1] + ((v >> 10) & 2047) * f[po + 6 * i + 4];
                    float z = f[po + 6 * i + 2] + ((v >> 21) & 2047) * f[po + 6 * i + 5];
                    c.AnimPos[fr * nAP + i] = new Vector3(-x, y, z);
                }
            int qd = dp + F * nAP * 4;
            for (int fr = 0; fr < F; fr++)
                for (int i = 0; i < nAR; i++)
                {
                    int o = qd + ((fr * nAR + i) * 3) * 2;
                    float x = f[ro + 6 * i] + BitConverter.ToUInt16(data, o) * f[ro + 6 * i + 3];
                    float y = f[ro + 6 * i + 1] + BitConverter.ToUInt16(data, o + 2) * f[ro + 6 * i + 4];
                    float z = f[ro + 6 * i + 2] + BitConverter.ToUInt16(data, o + 4) * f[ro + 6 * i + 5];
                    c.AnimRot[fr * nAR + i] = Mrp(x, y, z);
                }
            return c;
        }

        /// <summary>Modified Rodrigues parameters -> quaternion, mirrored on x for Unity (x,y,z,w) -> (x,-y,-z,w).</summary>
        static Quaternion Mrp(float x, float y, float z)
        {
            float n2 = x * x + y * y + z * z, d = 1f + n2;
            float qx = 2 * x / d, qy = 2 * y / d, qz = 2 * z / d, qw = (1 - n2) / d;
            return new Quaternion(qx, -qy, -qz, qw);
        }

        /// <summary>Channel's local pose at time t (seconds), looping or clamped.</summary>
        public void Sample(int ch, float t, bool loop, ref Vector3 pos, ref Quaternion rot, out bool hasPos, out bool hasRot)
        {
            float ft = t * Fps; int last = Math.Max(0, Frames - 1);
            if (loop && Frames > 1) { ft %= last; if (ft < 0) ft += last; } else ft = Mathf.Clamp(ft, 0, last);
            int f0 = (int)ft, f1 = Math.Min(f0 + 1, last); float a = ft - f0;
            hasPos = HasConstPos[ch]; hasRot = HasConstRot[ch];
            if (hasPos) pos = ConstPos[ch];
            if (hasRot) rot = ConstRot[ch];
            int ip = Array.IndexOf(AnimPosChannel, ch);
            if (ip >= 0) { pos = Vector3.LerpUnclamped(AnimPos[f0 * NAP + ip], AnimPos[f1 * NAP + ip], a); hasPos = true; }
            int ir = Array.IndexOf(AnimRotChannel, ch);
            if (ir >= 0) { rot = Quaternion.Slerp(AnimRot[f0 * NAR + ir], AnimRot[f1 * NAR + ir], a); hasRot = true; }
        }

        /// <summary>Precomputed lookups so sampling a bound skeleton is cheap every frame.</summary>
        public int[] PosSlot, RotSlot;
        public void Prepare()
        {
            PosSlot = new int[Channels.Length]; RotSlot = new int[Channels.Length];
            for (int i = 0; i < Channels.Length; i++) { PosSlot[i] = -1; RotSlot[i] = -1; }
            for (int i = 0; i < NAP; i++) PosSlot[AnimPosChannel[i]] = i;
            for (int i = 0; i < NAR; i++) RotSlot[AnimRotChannel[i]] = i;
        }

        public void SampleFast(int ch, int f0, int f1, float a, ref Vector3 pos, ref Quaternion rot, out bool hasPos, out bool hasRot)
        {
            hasPos = HasConstPos[ch]; hasRot = HasConstRot[ch];
            if (hasPos) pos = ConstPos[ch];
            if (hasRot) rot = ConstRot[ch];
            int ip = PosSlot[ch];
            if (ip >= 0) { pos = Vector3.LerpUnclamped(AnimPos[f0 * NAP + ip], AnimPos[f1 * NAP + ip], a); hasPos = true; }
            int ir = RotSlot[ch];
            if (ir >= 0) { rot = Quaternion.Slerp(AnimRot[f0 * NAR + ir], AnimRot[f1 * NAR + ir], a); hasRot = true; }
        }

        public void FrameAt(float t, bool loop, out int f0, out int f1, out float a)
        {
            float ft = t * Fps; int last = Math.Max(0, Frames - 1);
            if (loop && last > 0) { ft %= last; if (ft < 0) ft += last; } else ft = Mathf.Clamp(ft, 0, last);
            f0 = (int)ft; f1 = Math.Min(f0 + 1, last); a = ft - f0;
        }
    }
}
