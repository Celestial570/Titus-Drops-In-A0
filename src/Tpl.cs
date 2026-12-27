using System;
using System.Collections.Generic;
using System.Text;

namespace TitusDropsIn
{
    /// <summary>Little-endian cursor over a byte array.</summary>
    public sealed class Rd
    {
        public readonly byte[] B; public int P;
        public Rd(byte[] b, int p = 0) { B = b; P = p; }
        public byte U8() => B[P++];
        public ushort U16() { var v = BitConverter.ToUInt16(B, P); P += 2; return v; }
        public short I16() { var v = BitConverter.ToInt16(B, P); P += 2; return v; }
        public uint U32() { var v = BitConverter.ToUInt32(B, P); P += 4; return v; }
        public int I32() { var v = BitConverter.ToInt32(B, P); P += 4; return v; }
        public float F32() { var v = BitConverter.ToSingle(B, P); P += 4; return v; }
        public ulong U64() { var v = BitConverter.ToUInt64(B, P); P += 8; return v; }
        public string S32() { int n = I32(); var s = Encoding.ASCII.GetString(B, P, n); P += n; return s; }
        public string S16() { int n = U16(); var s = Encoding.ASCII.GetString(B, P, n); P += n; return s; }
        public float[] Mat() { var m = new float[16]; for (int i = 0; i < 16; i++) m[i] = F32(); return m; }
        public void Skip(int n) { P += n; }
        /// <summary>A bit set: count then ceil(count/8) bytes, as a 128-bit value (enough for every SM2 flag set).</summary>
        public (ulong lo, ulong hi) Bits(bool count32)
        {
            int n = count32 ? I32() : U16();
            int nb = (n + 7) / 8; ulong lo = 0, hi = 0;
            for (int i = 0; i < nb; i++) { ulong b = B[P + i]; if (i < 8) lo |= b << (8 * i); else if (i < 16) hi |= b << (8 * (i - 8)); }
            P += nb; return (lo, hi);
        }
    }

    public sealed class TplObject
    {
        public int Id, Parent = -1;
        public string Name = "";
        public string Affixes = "";
    }

    public sealed class TplStream
    {
        public ulong Fvf, FvfHi; public int Stride; public long Size, Offset;
        /// <summary>Rigs over 256 bones (the armour-customisation soldier, 656) store 4 x u16 bone indices at bytes 12-19 (FVF bit 70).</summary>
        public bool WideBones => ((FvfHi >> 6) & 1) != 0 && Stride >= 20;
        public bool Skinned => WideBones || (Fvf & (1UL << 9)) != 0 && Stride >= 16;
    }
    public sealed class TplGeom { public ulong Flags; public (int stream, int offset)[] Refs; }
    public sealed class TplSplit
    {
        public int V0, NV, F0, NF, Geom, Owner;
        public short[] PosOff = { 0, 0, 0 }, PosScale = { 1, 1, 1 };
        public int UvTile = 1;
        public Dictionary<string, object> Material;
        public string Texture => Material != null && Material.TryGetValue("shadingMtl_Tex", out var v) ? v as string ?? "" : "";
    }

    /// <summary>Space Marine 2 .tpl model: object tree, skin, geometry streams (own implementation of the format).</summary>
    public sealed class Tpl
    {
        public string Name;
        public int NBones;
        public float[][] InvBind;
        public TplObject[] Objects = Array.Empty<TplObject>();
        public float[][] MatWorld, MatLocal;     // row-vector (D3D) 4x4 bind matrices per object
        public TplStream[] Streams = Array.Empty<TplStream>();
        public TplGeom[] Geoms = Array.Empty<TplGeom>();
        public TplSplit[] Splits = Array.Empty<TplSplit>();
        byte[] data; string dataFile;             // .tpl_data: whole, or (a great one) read part by part

        const ulong HAS_XFORM = 1UL << 3, HAS_BONEIDS = 1UL << 9, HAS_UVSCALE = 1UL << 30;

        public static Tpl Load(string name)
        {
            using var lap = Lap.Of("SM2 models");
            // the skins and armour pieces open the same few great models again and again: kept for as long as there is memory to spare
            lock (kept) if (kept.TryGetValue(name, out var weak) && weak.TryGetTarget(out var had)) return latest = had;
            var t = Parse(Sm2Files.Read($"tpl/{name}.tpl/{name}.tpl"));
            // the armour-customisation models hold half a gigabyte each, of which one look wears a few megabytes: only those are read
            string file = $"tpl/{name}.tpl/{name}.tpl_data";
            if (Sm2Files.StoredLength(file) > 32L << 20) t.dataFile = file; else t.data = Sm2Files.Read(file);
            lock (kept) kept[name] = new WeakReference<Tpl>(t);
            return latest = t;
        }
        /// <summary>A run of the geometry's bytes: an array, and where in it the run begins.</summary>
        byte[] Bytes(long at, long count, out int from)
        {
            if (dataFile == null) { from = (int)at; return data; }
            from = 0;
            return Sm2Files.ReadRange(dataFile, at, count);
        }
        static Tpl latest;   // (this one is held on to until the next is opened)
        /// <summary>Loading is over: no model file stays in memory.</summary>
        public static void Forget() { lock (kept) { latest = null; kept.Clear(); } }
        static readonly Dictionary<string, WeakReference<Tpl>> kept = new Dictionary<string, WeakReference<Tpl>>(StringComparer.Ordinal);

        public static Tpl Parse(byte[] b)
        {
            var r = new Rd(b); var t = new Tpl();
            if (Encoding.ASCII.GetString(b, 0, 4) != "1SER") throw new FormatException("not a 1SER file");
            r.P = 4; r.Skip(4); r.U64(); r.U64(); r.U64(); r.I32(); r.Skip(16); r.I32();
            int nstr = r.I32(); r.I32();
            for (int i = 0; i < nstr; i++) { r.U16(); r.U8(); r.U8(); r.U64(); r.U64(); r.S32(); }
            if (Encoding.ASCII.GetString(b, r.P, 4) != "TPL1") throw new FormatException("TPL1 missing");
            r.P += 4;
            var (flags, _) = r.Bits(true);
            bool F(int i) => ((flags >> i) & 1) != 0;
            if (F(0)) t.Name = r.S32();
            if (F(1)) r.S32();
            if (F(2)) r.Bits(false);
            if (F(3)) r.S32();
            if (F(4)) r.S32();
            if (F(5))
            {
                int nb = r.I32(); r.U16(); r.U8(); t.NBones = nb;
                while (true)
                {
                    int sid = r.U16(); int end = r.I32();
                    if (sid == 0xFFFF) break;
                    if (sid == 0) { t.InvBind = new float[nb][]; for (int i = 0; i < nb; i++) t.InvBind[i] = r.Mat(); }
                    r.P = end;
                }
            }
            if (F(6))
            {
                // tpl-baked animation tracks (weapons): not needed here, skip to the geometry manager
                int j = IndexOf(b, Encoding.ASCII.GetBytes("OGM1"), r.P);
                if (j < 0) throw new FormatException("OGM1 missing after track animation");
                r.P = j; ParseOgm(r, t); return t;
            }
            if (F(8)) r.Skip(24);
            if (F(9))
            {
                int c = r.I32(); r.I32();
                if (r.U8() != 0) r.Skip(2 * c);
                if (r.U8() != 0) r.Skip(c);
                if (r.U8() != 0) r.Skip(c);
            }
            if (F(10))
            {
                int c = r.I32(); r.U16(); r.I32();
                for (int i = 0; i < c; i++) r.S16();
                r.U16(); r.I32();
            }
            if (F(11)) ParseOgm(r, t);
            return t;
        }

        static int IndexOf(byte[] b, byte[] pat, int from)
        {
            for (int i = from; i + pat.Length <= b.Length; i++)
            {
                int k = 0; while (k < pat.Length && b[i + k] == pat[k]) k++;
                if (k == pat.Length) return i;
            }
            return -1;
        }

        static void ParseOgm(Rd r, Tpl t)
        {
            if (Encoding.ASCII.GetString(r.B, r.P, 4) != "OGM1") throw new FormatException("OGM1 missing");
            r.P += 4;
            uint u = r.U32(); int nvars = (int)(u & 0xFFFF); r.U16();
            int pf = nvars <= 8 ? r.U8() : r.U16();
            bool F(int i) => ((pf >> i) & 1) != 0;
            var objs = new List<TplObject>();
            if (F(0))
            {
                int n = r.I16(); r.U16(); int pc = r.U16(); r.U16();
                for (int i = 0; i < n; i++) objs.Add(new TplObject { Id = i });
                bool Has() => r.U8() != 0;
                if (pc > 0 && Has()) foreach (var o in objs) o.Id = r.I16();
                if (pc > 1 && Has()) foreach (var o in objs) o.Name = r.S32();
                if (pc > 2 && Has()) foreach (var o in objs) r.Bits(false);
                if (pc > 3 && Has()) foreach (var o in objs) o.Parent = r.I16();
                if (pc > 4 && Has()) foreach (var o in objs) r.I16();
                if (pc > 5 && Has()) foreach (var o in objs) r.I16();
                if (pc > 6 && Has()) foreach (var o in objs) r.I16();
                if (pc > 7 && Has()) foreach (var o in objs) r.I16();
                if (pc > 8 && Has()) foreach (var o in objs) o.Affixes = r.S32();
                if (pc > 9 && Has()) foreach (var o in objs) r.Mat();
                if (pc > 10 && Has()) foreach (var o in objs) r.Mat();
                if (pc > 11 && Has())
                {
                    int nb = (objs.Count + 7) / 8; var bits = new byte[nb]; Array.Copy(r.B, r.P, bits, 0, nb); r.P += nb;
                    for (int i = 0; i < objs.Count; i++)
                    {
                        if ((bits[i >> 3] & (1 << (i & 7))) == 0) continue;
                        r.I32(); int gf = r.U8();
                        if ((gf & 1) != 0) r.U32();
                        if ((gf & 2) != 0) r.U32();
                        if ((gf & 4) != 0) r.Skip(24);
                        if ((gf & 8) != 0) r.Skip(60);
                    }
                }
                if (pc > 12 && Has()) foreach (var o in objs) r.S32();
                if (pc > 13 && Has()) foreach (var o in objs) r.Skip(60);
                if (pc > 14 && Has()) foreach (var o in objs) r.S16();
                if (pc > 15 && Has()) throw new NotSupportedException("roAffixes");
                if (pc > 16 && Has()) foreach (var o in objs) r.S32();
                if (pc > 17 && Has()) foreach (var o in objs) { var a = r.S32(); if (string.IsNullOrEmpty(o.Affixes)) o.Affixes = a; }
            }
            t.Objects = objs.ToArray();
            if (F(1)) { int c = r.I32(); if (r.U8() != 0) for (int i = 0; i < c; i++) { r.I16(); r.U64(); r.I32(); r.I16(); } }
            if (F(2)) { int c = r.I32(); if (r.U8() != 0) for (int i = 0; i < c; i++) { r.I32(); r.S32(); } }
            if (F(3))
            {
                int c = r.I32(); int pc = r.I32();
                if (pc > 0 && r.U8() != 0) for (int i = 0; i < c; i++) { int k = r.I32(); r.Skip(4 * k); }
                if (pc > 1 && r.U8() != 0) for (int i = 0; i < c; i++) { int k = r.I32(); r.Skip(4 * k); }
                if (pc > 2 && r.U8() != 0) for (int i = 0; i < c; i++)
                    {
                        int k = r.I32(); int kp = r.I32();
                        for (int q = 0; q < kp; q++) if (r.U8() != 0) r.Skip(4 * k);
                    }
                if (pc > 3 && r.U8() != 0) r.Skip(24 * c);
                if (pc > 4 && r.U8() != 0) r.Skip(4 * c);
                if (pc > 5 && r.U8() != 0) r.Skip(c);
            }
            if (F(4))
            {
                r.I32(); int f = r.U8();
                if ((f & 1) != 0)
                {
                    int c = r.I32(); int pc = r.I32();
                    if (pc > 0 && r.U8() != 0) r.Skip(4 * c);
                    if (pc > 1 && r.U8() != 0) r.Skip(4 * c);
                    c = r.I32(); pc = r.I32();
                    if (pc > 0 && r.U8() != 0) r.Skip(4 * c);
                    if (pc > 1 && r.U8() != 0) r.Skip(4 * c);
                    if (pc > 2 && r.U8() != 0) throw new NotSupportedException("vbuffer old flags");
                    if (pc > 3 && r.U8() != 0) for (int i = 0; i < c; i++) if (r.U8() != 0) r.U16();
                }
            }
            string[] names = null;
            if (F(5)) { int c = r.I32(); if (r.U8() != 0) { names = new string[c]; for (int i = 0; i < c; i++) names[i] = r.S32(); } }
            if (F(6))
            {
                int c = r.I32(); var ids = new int[c];
                for (int i = 0; i < c; i++) ids[i] = r.U16();
                if (names != null) for (int i = 0; i < c; i++) if (ids[i] < t.Objects.Length) t.Objects[ids[i]].Name = names[i];
            }
            if (F(7)) { int c = r.I32(); t.MatWorld = new float[c][]; for (int i = 0; i < c; i++) t.MatWorld[i] = r.Mat(); }
            if (F(8)) { int c = r.I32(); t.MatLocal = new float[c][]; for (int i = 0; i < c; i++) t.MatLocal[i] = r.Mat(); }
            if (F(9)) { int c = r.I32(); int pc = r.I32(); if (pc > 0 && r.U8() != 0) r.Skip(2 * c); if (pc > 1 && r.U8() != 0) r.Skip(2 * c); }
            ParseData(r, t);
        }

        static void ParseData(Rd r, Tpl t)
        {
            int nObj = 0, nStream = 0, nGeom = 0, nSplit = 0;
            while (true)
            {
                int sid = r.U16(); int end = r.I32();
                if (sid == 0xFFFF) break;
                if (sid == 0) { r.I16(); nObj = r.I32(); nStream = r.I32(); nGeom = r.I32(); nSplit = r.I32(); }
                else if (sid == 2) ParseStreams(r, t, end, nStream);
                else if (sid == 3) ParseGeoms(r, t, end, nGeom);
                else if (sid == 4) ParseSplits(r, t, end, nSplit);
                r.P = end;
            }
        }

        static IEnumerable<(int id, int end)> Sub(Rd r, int end)
        {
            while (r.P < end)
            {
                int sid = r.U16(); int send = r.I32();
                yield return (sid, send);
                r.P = send;
            }
        }

        static void ParseStreams(Rd r, Tpl t, int end, int n)
        {
            t.Streams = new TplStream[n];
            for (int i = 0; i < n; i++) t.Streams[i] = new TplStream();
            foreach (var (sid, _) in Sub(r, end))
            {
                if (sid == 0) foreach (var s in t.Streams) { var (lo, hi) = r.Bits(false); s.Fvf = lo; s.FvfHi = hi; }
                else if (sid == 1) foreach (var s in t.Streams) s.Stride = r.U16();
                else if (sid == 2) foreach (var s in t.Streams) s.Size = r.U32();
            }
            long off = 0;
            foreach (var s in t.Streams) { s.Offset = off; off += s.Size; }
        }

        static void ParseGeoms(Rd r, Tpl t, int end, int n)
        {
            t.Geoms = new TplGeom[n];
            for (int i = 0; i < n; i++) t.Geoms[i] = new TplGeom();
            foreach (var (sid, _) in Sub(r, end))
            {
                if (sid == 0) foreach (var g in t.Geoms) g.Flags = r.Bits(false).lo;
                else if (sid == 2) foreach (var g in t.Geoms)
                    {
                        int k = r.U8(); g.Refs = new (int, int)[k];
                        for (int i = 0; i < k; i++) g.Refs[i] = (r.I32(), r.I32());
                    }
            }
        }

        static void ParseSplits(Rd r, Tpl t, int end, int n)
        {
            var sp = t.Splits = new TplSplit[n];
            for (int i = 0; i < n; i++) sp[i] = new TplSplit();
            foreach (var (sid, send) in Sub(r, end))
            {
                if (sid == 0)
                {
                    int el = n > 0 ? (send - r.P) / n : 0;
                    foreach (var s in sp)
                    {
                        s.V0 = r.U16(); s.NV = r.U16(); s.F0 = r.U16(); s.NF = r.U16(); r.I16(); r.I16();
                        if (el > 12)
                        {
                            uint m = r.U32();
                            for (int i = 0; i < 32; i++) { if ((m & 1) != 0) r.Skip(8); m = (m << 1) | (m >> 31); }
                        }
                    }
                }
                else if (sid == 1) foreach (var s in sp) s.Geom = r.I32();
                else if (sid == 3) foreach (var s in sp) { if ((t.Geoms[s.Geom].Flags & HAS_BONEIDS) != 0) { int k = r.U8(); r.Skip(2 * k); } }
                else if (sid == 4) foreach (var s in sp)
                    {
                        if ((t.Geoms[s.Geom].Flags & HAS_UVSCALE) == 0) continue;
                        int k = r.U8();
                        for (int i = 0; i < k; i++) { int set = r.U8(); short tile = r.I16(); if (set == 0) s.UvTile = tile; }
                    }
                else if (sid == 5) foreach (var s in sp)
                    {
                        if ((t.Geoms[s.Geom].Flags & HAS_XFORM) == 0) continue;
                        s.PosOff = new[] { r.I16(), r.I16(), r.I16() }; s.PosScale = new[] { r.I16(), r.I16(), r.I16() };
                    }
                else if (sid == 8) foreach (var s in sp) { s.Owner = r.U16(); s.Material = ReadDict(r); }
            }
        }

        static object ReadVal(Rd r, uint ty)
        {
            switch (ty)
            {
                case 1: return r.I32();
                case 2: return r.F32();
                case 3: return r.U8() != 0;
                case 4: return r.S32();
                case 6: { uint n = r.U32(); var l = new List<object>((int)n); for (int i = 0; i < n; i++) l.Add(ReadVal(r, r.U32())); return l; }
                case 7: return ReadDict(r);
                default: throw new FormatException($"material value type {ty} at {r.P}");
            }
        }

        static Dictionary<string, object> ReadDict(Rd r)
        {
            uint n = r.U32(); var d = new Dictionary<string, object>();
            for (int i = 0; i < n; i++) { string k = r.S32(); d[k] = ReadVal(r, r.U32()); }
            return d;
        }

        /// <summary>Every object index a split's skinned vertices reference.</summary>
        public IEnumerable<int> BoneRefs(TplSplit s)
        {
            var g = Geoms[s.Geom]; var A = Streams[g.Refs[0].stream];
            if (!A.Skinned) yield break;
            bool wide = A.WideBones;
            var seen = new bool[65536];
            long ao = A.Offset + g.Refs[0].offset + (long)s.V0 * A.Stride;
            var D = Bytes(ao, (long)s.NV * A.Stride, out int from);
            for (int v = 0; v < s.NV; v++)
                for (int k = 0; k < 4; k++)
                {
                    int at = from + v * A.Stride + 12;
                    int b = wide ? BitConverter.ToUInt16(D, at + 2 * k) : D[at + k];
                    if (!seen[b]) { seen[b] = true; yield return b; }
                }
        }

        /// <summary>One split decoded: model-space positions (SM2 axes), uv, skin.</summary>
        public void Decode(TplSplit s, out float[] pos, out float[] uv, out int[] tris, out byte[] w3, out int[] bones)
        {
            var g = Geoms[s.Geom];
            var A = Streams[g.Refs[0].stream]; var B = Streams[g.Refs[1].stream]; var I = Streams[g.Refs[2].stream];
            long ao = A.Offset + g.Refs[0].offset + (long)s.V0 * A.Stride;
            long bo = B.Offset + g.Refs[1].offset + (long)s.V0 * B.Stride;
            // UV0 follows the compressed tangents (bits 12-16) and vertex colours (bits 22-24), 4 bytes each
            int uvOff = 0;
            for (int bit = 12; bit <= 16; bit++) if (((B.Fvf >> bit) & 1) != 0) uvOff += 4;
            for (int bit = 22; bit <= 24; bit++) if (((B.Fvf >> bit) & 1) != 0) uvOff += 4;
            long io = I.Offset + g.Refs[2].offset + (long)s.F0 * 6;
            pos = new float[s.NV * 3]; uv = new float[s.NV * 2];
            bool skinned = A.Skinned, wide = A.WideBones;
            float[] W = !skinned && MatWorld != null && s.Owner < MatWorld.Length ? MatWorld[s.Owner] : null;
            w3 = skinned ? new byte[s.NV * 3] : null; bones = skinned ? new int[s.NV * 4] : null;
            byte[] Da = Bytes(ao, (long)s.NV * A.Stride, out int a0), Db = Bytes(bo, (long)s.NV * B.Stride, out int b0), Di = Bytes(io, s.NF * 6L, out int i0);
            for (int v = 0; v < s.NV; v++)
            {
                int a = a0 + v * A.Stride;
                for (int k = 0; k < 3; k++)
                    pos[v * 3 + k] = BitConverter.ToInt16(Da, a + 2 * k) / 32767f * s.PosScale[k] + s.PosOff[k];
                if (W != null)
                {
                    // rigid parts are stored in their object's own space: row-vector bind transform to model space
                    float x = pos[v * 3], y = pos[v * 3 + 1], z = pos[v * 3 + 2];
                    pos[v * 3] = x * W[0] + y * W[4] + z * W[8] + W[12];
                    pos[v * 3 + 1] = x * W[1] + y * W[5] + z * W[9] + W[13];
                    pos[v * 3 + 2] = x * W[2] + y * W[6] + z * W[10] + W[14];
                }
                if (skinned)
                {
                    w3[v * 3] = Da[a + 8]; w3[v * 3 + 1] = Da[a + 9]; w3[v * 3 + 2] = Da[a + 10];
                    for (int k = 0; k < 4; k++) bones[v * 4 + k] = wide ? BitConverter.ToUInt16(Da, a + 12 + 2 * k) : Da[a + 12 + k];
                }
                int bb = b0 + v * B.Stride;
                if (uvOff + 4 <= B.Stride)
                {
                    uv[v * 2] = BitConverter.ToUInt16(Db, bb + uvOff) / 32768f * s.UvTile;
                    uv[v * 2 + 1] = BitConverter.ToUInt16(Db, bb + uvOff + 2) / 32768f * s.UvTile;
                }
            }
            tris = new int[s.NF * 3];
            for (int f = 0; f < s.NF * 3; f++) tris[f] = BitConverter.ToUInt16(Di, i0 + 2 * f) - s.V0;
        }
    }
}
