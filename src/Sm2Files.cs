using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Finds the player's Warhammer 40,000: Space Marine 2 install and reads files out of its .pak archives
    /// (plain zip files) in place. Nothing is copied out of the game folder; an index of entry names is kept
    /// in the mod's own data folder so later starts don't rescan 150 archives.
    /// </summary>
    public static class Sm2Files
    {
        public static string Root;      // ...\Space Marine 2
        public static string Paks;      // ...\client_pc\root\paks
        public static int Entries => index.Count;
        struct Entry { public int Pak; public long LocalHeader; public long CSize, USize; public ushort Method; }
        static readonly Dictionary<string, Entry> index = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly List<string> pakFiles = new List<string>();
        [ThreadStatic] static Dictionary<int, FileStream> streams;
        [ThreadStatic] static byte[] packed;

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitusDropsIn");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string Locate()
        {
            var candidates = new List<string>();
            // ("off" in the setting: start as if Space Marine 2 were not installed, to see what a player without it sees)
            if (string.Equals((Plugin.CfgSm2Dir?.Value ?? "").Trim(), "off", StringComparison.OrdinalIgnoreCase)) return Root = null;
            // 1. The mod's own setting, then an environment variable.
            if (!string.IsNullOrWhiteSpace(Plugin.CfgSm2Dir?.Value)) candidates.Add(Plugin.CfgSm2Dir.Value.Trim().Trim('"'));
            string env = Environment.GetEnvironmentVariable("TITUSDROPSIN_SM2DIR");
            if (!string.IsNullOrEmpty(env)) candidates.Add(env);
            // 2. Steam libraries next to this Risk of Rain 2 install, then every library Steam knows.
            candidates.AddRange(SteamFolders.Of("Space Marine 2"));
            foreach (var c in candidates)
            {
                try
                {
                    if (string.IsNullOrEmpty(c)) continue;
                    string paks = Path.Combine(c, "client_pc", "root", "paks");
                    if (Directory.Exists(paks) && File.Exists(Path.Combine(paks, "client", "resources.pak")))
                    {
                        Root = c; Paks = paks;
                        return c;
                    }
                }
                catch { }
            }
            return Root = null;
        }

        /// <summary>Reads every pak's zip central directory (or the cached index when no pak changed).</summary>
        public static void BuildIndex()
        {
            index.Clear(); pakFiles.Clear();
            var files = new List<string>(Directory.GetFiles(Paks, "*.pak", SearchOption.AllDirectories));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            var sig = new StringBuilder();
            foreach (var f in files) { var fi = new FileInfo(f); sig.Append(f.Substring(Paks.Length)).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n'); }
            string cache = Path.Combine(DataDir, "sm2-index.bin");
            string key = sig.ToString();
            if (TryLoadCache(cache, key, files)) return;
            pakFiles.AddRange(files);
            for (int p = 0; p < files.Count; p++) ReadCentralDirectory(p, files[p]);
            try { SaveCache(cache, key); } catch (Exception e) { Plugin.Log.LogWarning("SM2 index cache not saved: " + e.Message); }
        }

        static void ReadCentralDirectory(int pak, string path)
        {
            using (var f = File.OpenRead(path))
            using (var r = new BinaryReader(f))
            {
                long len = f.Length;
                int tail = (int)Math.Min(len, 65536 + 22);
                f.Position = len - tail;
                var buf = r.ReadBytes(tail);
                int eocd = -1;
                for (int i = buf.Length - 22; i >= 0; i--)
                    if (buf[i] == 0x50 && buf[i + 1] == 0x4b && buf[i + 2] == 5 && buf[i + 3] == 6) { eocd = i; break; }
                if (eocd < 0) return;
                long cdCount = BitConverter.ToUInt16(buf, eocd + 10);
                long cdSize = BitConverter.ToUInt32(buf, eocd + 12);
                long cdOff = BitConverter.ToUInt32(buf, eocd + 16);
                if (cdOff == 0xFFFFFFFF || cdCount == 0xFFFF)
                {
                    // zip64: locator sits 20 bytes before the EOCD
                    int loc = eocd - 20;
                    if (loc >= 0 && BitConverter.ToUInt32(buf, loc) == 0x07064b50)
                    {
                        long z64 = BitConverter.ToInt64(buf, loc + 8);
                        f.Position = z64;
                        if (r.ReadUInt32() == 0x06064b50)
                        {
                            r.ReadInt64(); r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32(); r.ReadUInt32();
                            r.ReadInt64(); cdCount = r.ReadInt64(); cdSize = r.ReadInt64(); cdOff = r.ReadInt64();
                        }
                    }
                }
                f.Position = cdOff;
                var cd = r.ReadBytes((int)cdSize);
                int p = 0;
                for (long n = 0; n < cdCount && p + 46 <= cd.Length; n++)
                {
                    if (BitConverter.ToUInt32(cd, p) != 0x02014b50) break;
                    ushort method = BitConverter.ToUInt16(cd, p + 10);
                    long csize = BitConverter.ToUInt32(cd, p + 20), usize = BitConverter.ToUInt32(cd, p + 24);
                    int nlen = BitConverter.ToUInt16(cd, p + 28), xlen = BitConverter.ToUInt16(cd, p + 30), clen = BitConverter.ToUInt16(cd, p + 32);
                    long lho = BitConverter.ToUInt32(cd, p + 42);
                    string name = Encoding.UTF8.GetString(cd, p + 46, nlen);
                    // zip64 extra field
                    int x = p + 46 + nlen, xe = x + xlen;
                    while (x + 4 <= xe)
                    {
                        ushort id = BitConverter.ToUInt16(cd, x), sz = BitConverter.ToUInt16(cd, x + 2);
                        if (id == 1)
                        {
                            int q = x + 4;
                            if (usize == 0xFFFFFFFF) { usize = BitConverter.ToInt64(cd, q); q += 8; }
                            if (csize == 0xFFFFFFFF) { csize = BitConverter.ToInt64(cd, q); q += 8; }
                            if (lho == 0xFFFFFFFF) { lho = BitConverter.ToInt64(cd, q); }
                        }
                        x += 4 + sz;
                    }
                    if (Wanted(name)) index[name] = new Entry { Pak = pak, LocalHeader = lho, CSize = csize, USize = usize, Method = method };
                    p += 46 + nlen + xlen + clen;
                }
            }
        }

        /// <summary>Half of the game's half a million entries are its levels, scripts, shaders and tools' files: not kept in memory.</summary>
        static bool Wanted(string n)
        {
            foreach (var top in unwantedTops) if (n.StartsWith(top, StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var end in unwantedEnds) if (n.EndsWith(end, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
        static readonly string[] unwantedTops = { "ssl/", "td/", "scenes/", "shader_cache/", "presets/" }, unwantedEnds = { ".geom_dbg", ".lods_base", ".cdt", ".tpl_markup", ".tpl_markup.resource", ".sani.resource", ".tpl.resource" };

        const int CacheVersion = 2;
        static bool TryLoadCache(string path, string key, List<string> files)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using (var r = new BinaryReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress)))
                {
                    if (r.ReadInt32() != CacheVersion || r.ReadString() != key) return false;
                    int np = r.ReadInt32();
                    for (int i = 0; i < np; i++) pakFiles.Add(Path.Combine(Paks, r.ReadString()));
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        string name = r.ReadString();
                        index[name] = new Entry { Pak = r.ReadInt32(), LocalHeader = r.ReadInt64(), CSize = r.ReadInt64(), USize = r.ReadInt64(), Method = r.ReadUInt16() };
                    }
                }
                return true;
            }
            catch { index.Clear(); pakFiles.Clear(); return false; }
        }

        static void SaveCache(string path, string key)
        {
            using (var w = new BinaryWriter(new GZipStream(File.Create(path), CompressionLevel.Fastest)))
            {
                w.Write(CacheVersion); w.Write(key);
                w.Write(pakFiles.Count);
                foreach (var p in pakFiles) w.Write(p.Substring(Paks.Length).TrimStart('\\', '/'));
                w.Write(index.Count);
                foreach (var kv in index)
                {
                    w.Write(kv.Key); w.Write(kv.Value.Pak); w.Write(kv.Value.LocalHeader); w.Write(kv.Value.CSize); w.Write(kv.Value.USize); w.Write(kv.Value.Method);
                }
            }
        }

        public static bool Exists(string name) => index.ContainsKey(name);
        /// <summary>A file stored as it is, so any part of it can be read alone: how long it is (0: packed, or not there).</summary>
        public static long StoredLength(string name) => index.TryGetValue(name, out var e) && e.Method == 0 ? e.USize : 0;

        public static IEnumerable<string> Names(Func<string, bool> pred)
        {
            foreach (var k in index.Keys) if (pred(k)) yield return k;
        }

        /// <summary>A whole file (unpacked ahead of time where the last start read it too: ReadAhead).</summary>
        public static byte[] Read(string name) => ReadAhead.Read('s', name);

        internal static byte[] ReadNow(string name)
        {
            if (!index.TryGetValue(name, out var e)) throw new FileNotFoundException("not in Space Marine 2's archives: " + name);
            return ReadRange(name, 0, -1);
        }

        /// <summary>Reads part of a STORED entry (sound bundles are hundreds of MB), or a whole deflated one.</summary>
        public static byte[] ReadRange(string name, long offset, long count)
        {
            var e = index[name];
            if (streams == null) streams = new Dictionary<int, FileStream>();
            if (!streams.TryGetValue(e.Pak, out var f))
            {
                f = new FileStream(pakFiles[e.Pak], FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
                streams[e.Pak] = f;
            }
            lock (f)
            {
                f.Position = e.LocalHeader;
                var hdr = new byte[30];
                f.Read(hdr, 0, 30);
                int nlen = BitConverter.ToUInt16(hdr, 26), xlen = BitConverter.ToUInt16(hdr, 28);
                long dataStart = e.LocalHeader + 30 + nlen + xlen;
                if (e.Method == 0)
                {
                    long n = count < 0 ? e.USize - offset : count;
                    var buf = new byte[n];
                    f.Position = dataStart + offset;
                    int got = 0;
                    while (got < n) { int k = f.Read(buf, got, (int)Math.Min(n - got, 1 << 20)); if (k <= 0) break; got += k; }
                    return buf;
                }
                if (e.Method != 8) throw new IOException($"{name}: zip method {e.Method} not supported");
                f.Position = dataStart;
                // (one packed buffer per thread, grown as needed: a new one for each of ten thousand files was most of the rubbish)
                if (packed == null || packed.Length < e.CSize) packed = new byte[Math.Max(e.CSize, 1 << 20)];
                var comp = packed; int size = (int)e.CSize;
                int g = 0;
                while (g < size) { int k = f.Read(comp, g, size - g); if (k <= 0) break; g += k; }
                var outBuf = new byte[e.USize];
                using (var ds = new DeflateStream(new MemoryStream(comp, 0, size), CompressionMode.Decompress))
                {
                    int o = 0;
                    while (o < outBuf.Length) { int k = ds.Read(outBuf, o, outBuf.Length - o); if (k <= 0) break; o += k; }
                }
                if (offset == 0 && count < 0) return outBuf;
                long m = count < 0 ? outBuf.Length - offset : count;
                var part = new byte[m];
                Buffer.BlockCopy(outBuf, (int)offset, part, 0, (int)m);
                return part;
            }
        }

        public static void CloseAll()
        {
            packed = null;
            if (streams == null) return;
            foreach (var s in streams.Values) try { s.Dispose(); } catch { }
            streams.Clear();
        }
    }
}
