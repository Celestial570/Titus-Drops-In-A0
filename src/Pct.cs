using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>Space Marine 2 textures: pct/&lt;name&gt;.pct.resource header + pct/&lt;name&gt;_N.pct_mip files (N=1 largest).</summary>
    public static class Pct
    {
        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        public static int Loaded => cache.Count;

        public static int Format(string name) => Int(Encoding.UTF8.GetString(Sm2Files.Read($"pct/{name}.pct.resource")), "format");

        /// <summary>The colour masks (_cc) are only ever read while painting: their textures are let go.</summary>
        public static void ForgetMasks()
        {
            foreach (var k in cache.Keys.Where(k => k.IndexOf("_cc|", StringComparison.OrdinalIgnoreCase) >= 0).ToList()) { if (cache[k]) UnityEngine.Object.Destroy(cache[k]); cache.Remove(k); }
        }

        public static bool Exists(string name) => Sm2Files.Exists($"pct/{name}.pct.resource");

        /// <summary>Loads a texture, dropping mips above maxSize to keep memory sensible.</summary>
        public static Texture2D Load(string name, int maxSize, bool linear)
        {
            using var lap = Lap.Of("SM2 textures");
            string key = name + "|" + maxSize + "|" + linear;
            if (cache.TryGetValue(key, out var cached)) return cached;
            string hdr = Encoding.UTF8.GetString(Sm2Files.Read($"pct/{name}.pct.resource"));
            int format = Int(hdr, "format"), sx = Int(hdr, "sx"), sy = Int(hdr, "sy"), nmip = Int(hdr, "nMipMap");
            TextureFormat tf;
            switch (format)
            {
                case 51: case 52: tf = TextureFormat.BC7; break;
                case 36: tf = TextureFormat.BC5; break;
                case 17: tf = TextureFormat.DXT5; break;
                case 13: case 12: tf = TextureFormat.DXT1; break;
                default: throw new NotSupportedException($"{name}: pct format {format}");
            }
            int skip = 0;
            while ((sx >> skip) > maxSize && skip < nmip - 1) skip++;
            int w = Math.Max(4, sx >> skip), h = Math.Max(4, sy >> skip);
            // mips smaller than one 4x4 block still occupy one block; Unity wants the full chain down to 1x1
            var parts = new List<byte[]>(); int total = 0;
            int unityMips = 0;
            // the header names each mip's file (some sets start at _0, others at _1)
            var listed = new List<string>();
            foreach (Match mm in Regex.Matches(hdr, @"^\s*-\s*(\S+\.pct_mip)\s*$", RegexOptions.Multiline)) listed.Add("pct/" + mm.Groups[1].Value);
            for (int m = skip; m < nmip; m++)
            {
                string mip = m < listed.Count ? listed[m] : $"pct/{name}_{m + 1}.pct_mip";
                if (!Sm2Files.Exists(mip)) break;
                var b = Sm2Files.Read(mip);
                parts.Add(b); total += b.Length; unityMips++;
            }
            if (unityMips == 0) throw new System.IO.FileNotFoundException(name + ": no mips");
            var tex = new Texture2D(w, h, tf, unityMips, linear) { name = "SM2_" + name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            // (straight into the texture's own memory: joined in an array first, every texture was held twice over)
            var raw = tex.GetRawTextureData<byte>(); int o = 0;
            if (raw.Length != total) throw new System.IO.InvalidDataException($"{name}: {total} bytes of mips for a texture of {raw.Length}");
            foreach (var p in parts) { Unity.Collections.NativeArray<byte>.Copy(p, 0, raw, o, p.Length); o += p.Length; }
            tex.Apply(false, true);
            cache[key] = tex;
            return tex;
        }

        /// <summary>
        /// A Space Marine 2 UI texture as CPU pixels, top row first: textures/ui/&lt;...&gt;/&lt;name&gt;.asset/&lt;name&gt;.pct.resource with its one mip
        /// beside it. Format 0 is plain RGBA8; block-compressed ones are drawn on the GPU and read back.
        /// </summary>
        public static Color32[] UiPixels(string basePath, out int w, out int h)
        {
            string name = basePath.Substring(basePath.LastIndexOf('/') + 1), dir = basePath + ".asset/";
            string hdr = Encoding.UTF8.GetString(Sm2Files.Read(dir + name + ".pct.resource"));
            int format = Int(hdr, "format"); w = Int(hdr, "sx"); h = Int(hdr, "sy");
            var mm = Regex.Match(hdr, @"^\s*-\s*(\S+\.pct_mip)\s*$", RegexOptions.Multiline);
            var bytes = Sm2Files.Read(dir + (mm.Success ? mm.Groups[1].Value : name + "_0.pct_mip"));
            if (format == 0)
            {
                var px = new Color32[w * h];
                for (int i = 0; i < px.Length && i * 4 + 3 < bytes.Length; i++) px[i] = new Color32(bytes[i * 4], bytes[i * 4 + 1], bytes[i * 4 + 2], bytes[i * 4 + 3]);
                return px;
            }
            TextureFormat tf; int blockBytes;
            switch (format)
            {
                case 51: case 52: tf = TextureFormat.BC7; blockBytes = 16; break;
                case 17: tf = TextureFormat.DXT5; blockBytes = 16; break;
                case 13: case 12: tf = TextureFormat.DXT1; blockBytes = 8; break;
                default: throw new NotSupportedException($"{name}: UI pct format {format}");
            }
            int need = ((w + 3) / 4) * ((h + 3) / 4) * blockBytes;
            if (bytes.Length < need) throw new System.IO.InvalidDataException($"{name}: {bytes.Length} bytes for {need}");
            if (bytes.Length > need) { var cut = new byte[need]; Buffer.BlockCopy(bytes, 0, cut, 0, need); bytes = cut; }
            var tex = new Texture2D(w, h, tf, false, false);
            tex.LoadRawTextureData(bytes); tex.Apply(false, false);
            try { return Skins.Readback(tex, w, h, false); }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        static int Int(string text, string key)
        {
            var m = Regex.Match(text, @"(^|\s)" + key + @":\s*(-?\d+)", RegexOptions.Multiline);
            if (!m.Success) throw new FormatException("pct header missing " + key);
            return int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }
    }
}
