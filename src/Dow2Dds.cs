using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Dawn of War II textures (.dds) into Unity Texture2Ds. Formats seen in the Anniversary Edition's archives
    /// (all 26 scanned): DXT5 and DXT1 (nearly all), DXT3 (22 terrain grass textures; decoded on the CPU, Unity has
    /// no DXT3), D3DFMT 113 = A16B16G16R16F (sky domes, and 300 cubemap environment maps). Also handled for safety:
    /// ATI2/BC5, ATI1/BC4 and uncompressed 32/24-bit RGB(A). Cubemaps, volumes and DX10-header files throw.
    /// Rows stay in DDS order (top row first), so a DDS texture looks upside down to Unity unless the mesh's
    /// V is flipped (v' = 1 - v); that is the cheaper fix and is the mesh builder's job.
    /// Normal maps (_nrm) are plain tangent-space XYZ in RGB (blue ~ 1), not DXT5nm; DXT5 normal maps carry
    /// something else in alpha (often 0), so a shader that unpacks normals from AG must not read them as-is.
    /// </summary>
    public static class Dow2Dds
    {
        public struct Info
        {
            public int Width, Height, Mips, DataOffset, BlockBytes, PixelBytes;
            public string FourCC;           // "DXT1", "DXT5", "q" (113) ...; null for uncompressed
            public int BitCount; public uint RMask, GMask, BMask, AMask; public bool HasAlpha;
            public bool IsCube, IsVolume, IsDx10;
            public override string ToString() => $"{Width}x{Height} {FourCC ?? (BitCount + "-bit")} mips {Mips}{(IsCube ? " cube" : "")}{(IsVolume ? " volume" : "")}";
        }

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Loads (and caches) a texture from the DoW II archives, e.g. "art/race_ork/troops/boy/boy_dif.dds".</summary>
        public static Texture2D Load(string path, int maxSize = 2048, bool linear = false)
        {
            using var lap = Lap.Of("DoW2 dds");
            string key = path + "|" + maxSize + "|" + linear;
            if (cache.TryGetValue(key, out var t) && t) return t;
            t = FromBytes(Dow2Files.Read(path), path, maxSize, linear);
            cache[key] = t;
            return t;
        }

        public static Info Probe(byte[] d, string what = "dds")
        {
            if (d == null || d.Length < 128 || d[0] != 'D' || d[1] != 'D' || d[2] != 'S' || d[3] != ' ') throw new InvalidDataException(what + ": not a DDS file");
            uint flags = U(d, 8), pfFlags = U(d, 80), caps2 = U(d, 112);
            var i = new Info
            {
                Height = (int)U(d, 12), Width = (int)U(d, 16),
                Mips = (flags & 0x20000) != 0 && U(d, 28) > 0 ? (int)U(d, 28) : 1,
                DataOffset = 128,
                IsCube = (caps2 & 0x200) != 0, IsVolume = (caps2 & 0x200000) != 0,
                BitCount = (int)U(d, 88), RMask = U(d, 92), GMask = U(d, 96), BMask = U(d, 100), AMask = U(d, 104),
                HasAlpha = (pfFlags & 0x3) != 0,      // DDPF_ALPHAPIXELS | DDPF_ALPHA
            };
            if ((pfFlags & 4) != 0)
            {
                uint four = U(d, 84);
                i.FourCC = four < 256 ? four.ToString() : new string(new[] { (char)d[84], (char)d[85], (char)d[86], (char)d[87] }).TrimEnd('\0', ' ');
                if (i.FourCC == "DX10") { i.IsDx10 = true; i.DataOffset = 148; }
                switch (i.FourCC)
                {
                    case "DXT1": case "ATI1": case "BC4U": i.BlockBytes = 8; break;
                    case "DXT3": case "DXT5": case "ATI2": case "BC5U": i.BlockBytes = 16; break;
                    case "113": i.PixelBytes = 8; break;      // A16B16G16R16F
                    case "116": i.PixelBytes = 16; break;     // A32B32G32R32F
                }
            }
            else if ((pfFlags & 0x40) != 0 && (i.BitCount == 32 || i.BitCount == 24)) i.PixelBytes = i.BitCount / 8;
            return i;
        }

        public static int MipBytes(Info i, int mip)
        {
            int w = Math.Max(1, i.Width >> mip), h = Math.Max(1, i.Height >> mip);
            return i.BlockBytes > 0 ? Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * i.BlockBytes : w * h * i.PixelBytes;
        }

        /// <summary>
        /// A DDS byte array as a Texture2D with its mip chain, dropping mips above maxSize. linear = true for data
        /// textures (normal, specular, team-colour masks); false for colour (_dif).
        /// </summary>
        public static Texture2D FromBytes(byte[] d, string name = "dds", int maxSize = 2048, bool linear = false)
        {
            var i = Probe(d, name);
            if (i.IsCube || i.IsVolume) throw new NotSupportedException($"{name}: {(i.IsCube ? "cubemap" : "volume")} DDS not supported by Dow2Dds.FromBytes");
            if (i.IsDx10) throw new NotSupportedException($"{name}: DX10-header DDS not supported");
            if (i.BlockBytes == 0 && i.PixelBytes == 0)
                throw new NotSupportedException($"{name}: DDS format {(i.FourCC != null ? "fourCC " + i.FourCC : $"{i.BitCount}-bit masks {i.RMask:x}/{i.GMask:x}/{i.BMask:x}/{i.AMask:x}")} not supported");
            if (i.Width <= 0 || i.Height <= 0) throw new InvalidDataException(name + ": bad size");

            int skip = 0;
            while (skip < i.Mips - 1 && Math.Max(i.Width >> skip, i.Height >> skip) > maxSize) skip++;
            int start = i.DataOffset;
            for (int m = 0; m < skip; m++) start += MipBytes(i, m);
            int mips = i.Mips - skip, total = 0;
            for (int m = skip; m < i.Mips; m++) total += MipBytes(i, m);
            if (start + total > d.Length) throw new InvalidDataException($"{name}: {d.Length - i.DataOffset} bytes of pixel data, {start - i.DataOffset + total} needed ({i})");
            int w = Math.Max(1, i.Width >> skip), h = Math.Max(1, i.Height >> skip);

            TextureFormat tf; byte[] raw;
            switch (i.FourCC)
            {
                case "DXT1": tf = TextureFormat.DXT1; raw = Slice(d, start, total); break;
                case "DXT5": tf = TextureFormat.DXT5; raw = Slice(d, start, total); break;
                case "ATI2": case "BC5U": tf = TextureFormat.BC5; raw = Slice(d, start, total); break;
                case "ATI1": case "BC4U": tf = TextureFormat.BC4; raw = Slice(d, start, total); break;
                case "113": tf = TextureFormat.RGBAHalf; raw = Slice(d, start, total); break;    // same R,G,B,A half order
                case "116": tf = TextureFormat.RGBAFloat; raw = Slice(d, start, total); break;
                case "DXT3": tf = TextureFormat.RGBA32; raw = Dxt3ToRgba(d, i, skip); break;
                default: raw = Uncompressed(d, i, start, skip, out tf); break;
            }
            var tex = new Texture2D(w, h, tf, mips, linear) { name = "DOW2_" + name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            tex.LoadRawTextureData(raw);
            tex.Apply(false, true);
            return tex;
        }

        static uint U(byte[] d, int o) => BitConverter.ToUInt32(d, o);

        static byte[] Slice(byte[] d, int start, int n)
        {
            var b = new byte[n];
            Buffer.BlockCopy(d, start, b, 0, n);
            return b;
        }

        /// <summary>32-bit BGRA/RGBA/BGRX and 24-bit BGR/RGB into a Unity format, swizzling only when needed.</summary>
        static byte[] Uncompressed(byte[] d, Info i, int start, int skip, out TextureFormat tf)
        {
            int total = 0;
            for (int m = skip; m < i.Mips; m++) total += MipBytes(i, m);
            var b = Slice(d, start, total);
            if (i.BitCount == 32 && i.RMask == 0xFF0000 && i.GMask == 0xFF00 && i.BMask == 0xFF)
            {
                tf = TextureFormat.BGRA32;
                if (!i.HasAlpha || i.AMask == 0) for (int p = 3; p < b.Length; p += 4) b[p] = 255;
                return b;
            }
            if (i.BitCount == 32 && i.RMask == 0xFF && i.GMask == 0xFF00 && i.BMask == 0xFF0000)
            {
                tf = TextureFormat.RGBA32;
                if (!i.HasAlpha || i.AMask == 0) for (int p = 3; p < b.Length; p += 4) b[p] = 255;
                return b;
            }
            if (i.BitCount == 24 && (i.RMask == 0xFF0000 || i.RMask == 0xFF))
            {
                tf = TextureFormat.RGB24;
                if (i.RMask == 0xFF0000) for (int p = 0; p + 2 < b.Length; p += 3) { byte t = b[p]; b[p] = b[p + 2]; b[p + 2] = t; }
                return b;
            }
            throw new NotSupportedException($"DDS {i.BitCount}-bit masks {i.RMask:x}/{i.GMask:x}/{i.BMask:x}/{i.AMask:x} not supported");
        }

        /// <summary>DXT3 (explicit 4-bit alpha) decoded to RGBA32 mip by mip, rows in DDS order.</summary>
        static byte[] Dxt3ToRgba(byte[] d, Info i, int skip)
        {
            int total = 0;
            for (int m = skip; m < i.Mips; m++) total += Math.Max(1, i.Width >> m) * Math.Max(1, i.Height >> m) * 4;
            var outBuf = new byte[total];
            int src = i.DataOffset, dst = 0;
            for (int m = 0; m < skip; m++) src += MipBytes(i, m);
            var pal = new byte[16];
            for (int m = skip; m < i.Mips; m++)
            {
                int w = Math.Max(1, i.Width >> m), h = Math.Max(1, i.Height >> m);
                int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
                for (int by = 0; by < bh; by++)
                    for (int bx = 0; bx < bw; bx++, src += 16)
                    {
                        ushort c0 = BitConverter.ToUInt16(d, src + 8), c1 = BitConverter.ToUInt16(d, src + 10);
                        Rgb565(c0, pal, 0); Rgb565(c1, pal, 4);
                        for (int k = 0; k < 3; k++)
                        {
                            pal[8 + k] = (byte)((2 * pal[k] + pal[4 + k]) / 3);
                            pal[12 + k] = (byte)((pal[k] + 2 * pal[4 + k]) / 3);
                        }
                        uint idx = BitConverter.ToUInt32(d, src + 12);
                        for (int py = 0; py < 4; py++)
                            for (int px = 0; px < 4; px++)
                            {
                                int x = bx * 4 + px, y = by * 4 + py, n = py * 4 + px;
                                if (x >= w || y >= h) continue;
                                int c = (int)(idx >> (2 * n)) & 3, o = dst + (y * w + x) * 4;
                                outBuf[o] = pal[c * 4]; outBuf[o + 1] = pal[c * 4 + 1]; outBuf[o + 2] = pal[c * 4 + 2];
                                int a = (d[src + n / 2] >> (4 * (n & 1))) & 15;
                                outBuf[o + 3] = (byte)(a * 17);
                            }
                    }
                dst += w * h * 4;
            }
            return outBuf;
        }

        static void Rgb565(ushort c, byte[] pal, int o)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            pal[o] = (byte)((r << 3) | (r >> 2)); pal[o + 1] = (byte)((g << 2) | (g >> 4)); pal[o + 2] = (byte)((b << 3) | (b >> 2)); pal[o + 3] = 255;
        }
    }
}
