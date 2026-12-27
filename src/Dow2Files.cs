using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Finds the player's Warhammer 40,000: Dawn of War II install (Steam app 15620) and reads files out of its
    /// GameAssets\Archives\*.sga archives (Relic SGA v5) in place. Nothing is copied out of the game folder.
    /// All archives go into one case-insensitive path index; when a path is in several archives the one the game
    /// itself mounts first wins (the archive.NN order in DOW2.module: 240_ .. 200_, then *_DELTA before each base
    /// archive). Paths use forward slashes, e.g. "art/race_ork/troops/boy/boy.model".
    /// Layout notes: research/dow2/FORMAT-runtime.md.
    /// </summary>
    public static class Dow2Files
    {
        public static string Root;          // ...\Dawn of War 2
        public static string Archives;      // ...\GameAssets\Archives
        public static string Error;         // why the last Locate/BuildIndex failed, or null
        public static int Entries { get { lock (gate) return index.Count; } }
        public static bool Indexed { get; private set; }
        /// <summary>Archive file names in mount order (first = highest priority).</summary>
        public static readonly List<string> ArchiveOrder = new List<string>();

        struct Entry { public int Archive; public long Offset; public int CSize, USize; public ushort Storage; }
        static readonly Dictionary<string, Entry> index = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly object gate = new object();
        [ThreadStatic] static Dictionary<int, FileStream> streams;

        // The mount sections of DOW2.module whose archives go into the index, in this order.
        static readonly string[] Mounts = { "data:common", "attrib:common", "sound:common" };
        // Used only when DOW2.module can't be read (same order as the Anniversary Edition's module).
        static readonly string[] DefaultOrder =
        {
            "240_data", "230_data", "220_data", "210_data", "200_data", "GameArt_DELTA", "GameArt",
            "GameArtEnvironment_DELTA", "GameArtEnvironment", "GameArtEnvironmentTextures_DELTA", "GameArtEnvironmentTextures",
            "GameMaps_DELTA", "GameMaps", "GameDefault_DELTA", "GameDefault", "GameAttrib",
            "240_sound", "230_sound", "220_sound", "210_sound", "200_sound", "GameSoundContainers", "GameSound_DELTA", "GameSound",
        };

        public static string Locate()
        {
            var candidates = new List<string>();
            // ("off" in the setting: play as if Dawn of War II were not installed)
            try { if (Plugin.CfgDow2Dir != null && string.Equals((Plugin.CfgDow2Dir.Value ?? "").Trim(), "off", StringComparison.OrdinalIgnoreCase)) return Root = null; } catch { }
            // 0. The mod's own setting (the Dawn of War II folder; empty: found by itself)
            try { var cfg = Plugin.CfgDow2Dir != null ? Plugin.CfgDow2Dir.Value : null; if (!string.IsNullOrWhiteSpace(cfg)) candidates.Add(cfg.Trim().Trim('"')); } catch { }
            // 1. An environment variable.
            string env = Environment.GetEnvironmentVariable("TITUSDROPSIN_DOW2DIR");
            if (!string.IsNullOrEmpty(env)) candidates.Add(env);
            // 2. Steam libraries next to this Risk of Rain 2 install, then every library Steam knows.
            candidates.AddRange(SteamFolders.Of("Dawn of War 2"));
            foreach (var c in candidates)
            {
                try
                {
                    if (string.IsNullOrEmpty(c)) continue;
                    string arc = Path.Combine(c, "GameAssets", "Archives");
                    if (Directory.Exists(arc) && File.Exists(Path.Combine(arc, "GameArt.sga")))
                    {
                        Root = c; Archives = arc;
                        return c;
                    }
                }
                catch { }
            }
            return Root = null;
        }

        /// <summary>
        /// Startup probe: on a worker thread, finds DoW II and indexes its archives, logging the result.
        /// Never throws; does nothing visible when the game isn't installed.
        /// </summary>
        public static void ProbeInBackground()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    if (!EnsureIndexed()) { Plugin.Log.LogInfo("Dawn of War II: " + (Error ?? "not found") + " (optional)"); return; }
                    Plugin.Log.LogInfo($"Dawn of War II: {Entries} files indexed in {sw.Elapsed.TotalSeconds:0.00} s ({ArchiveOrder.Count} archives in {Root})");
                }
                catch (Exception e) { try { Plugin.Log.LogWarning("Dawn of War II probe failed: " + e.Message); } catch { } }
            });
        }

        /// <summary>Locates the game and builds the index once (thread-safe; later callers wait for the first). False when unavailable.</summary>
        public static bool EnsureIndexed()
        {
            lock (gate)
            {
                if (Indexed) return true;
                if (Error != null) return false;
                try
                {
                    if (Root == null && Locate() == null) { Error = "Dawn of War II was not found"; return false; }
                    BuildIndex();
                    Indexed = true;
                    return true;
                }
                catch (Exception e) { Error = "Dawn of War II's archives could not be read: " + e.Message; index.Clear(); return false; }
            }
        }

        /// <summary>Archive mount order from the game's own DOW2.module; archives it doesn't name go last.</summary>
        static List<string> MountOrder()
        {
            var present = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(Archives, "*.sga")) present[Path.GetFileName(f)] = f;
            var rows = new List<(int sec, int n, string file)>();
            try
            {
                string module = Path.Combine(Root, "DOW2.module");
                string section = null;
                foreach (var raw in File.ReadAllLines(module))
                {
                    string line = raw; int sc = line.IndexOf(';'); if (sc >= 0) line = line.Substring(0, sc);
                    line = line.Trim();
                    if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant(); continue; }
                    int s = Array.IndexOf(Mounts, section);
                    if (s < 0) continue;
                    var m = Regex.Match(line, @"^archive\.(\d+)\s*=\s*(.+)$", RegexOptions.IgnoreCase);
                    if (m.Success) rows.Add((s, int.Parse(m.Groups[1].Value), Path.GetFileName(m.Groups[2].Value.Trim().Replace('\\', '/'))));
                }
            }
            catch { rows.Clear(); }
            if (rows.Count == 0)
                for (int i = 0; i < DefaultOrder.Length; i++) rows.Add((0, i, DefaultOrder[i] + ".sga"));
            rows.Sort((a, b) => a.sec != b.sec ? a.sec.CompareTo(b.sec) : a.n.CompareTo(b.n));
            var order = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
                if (present.TryGetValue(r.file, out var full) && used.Add(r.file)) order.Add(full);
            var rest = new List<string>();
            foreach (var kv in present) if (!used.Contains(kv.Key)) rest.Add(kv.Value);
            rest.Sort(StringComparer.OrdinalIgnoreCase);
            order.AddRange(rest);
            // the voices are kept by language, in archives of their own (a patch's _DELTA before what it patches): the installed one, English if there are several
            try
            {
                string locale = Path.Combine(Root, "GameAssets", "Locale");
                if (Directory.Exists(locale))
                {
                    var langs = new List<string>(Directory.GetDirectories(locale));
                    langs.Sort((a, b) => (Path.GetFileName(b).Equals("English", StringComparison.OrdinalIgnoreCase) ? 1 : 0) - (Path.GetFileName(a).Equals("English", StringComparison.OrdinalIgnoreCase) ? 1 : 0));
                    foreach (var lang in langs)
                    {
                        var speech = new List<string>(Directory.GetFiles(lang, "*.sga"));
                        if (speech.Count == 0) continue;
                        speech.Sort((a, b) =>
                        {
                            int d = (b.IndexOf("_DELTA", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0) - (a.IndexOf("_DELTA", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0);
                            return d != 0 ? d : StringComparer.OrdinalIgnoreCase.Compare(a, b);
                        });
                        order.AddRange(speech);
                        break;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Dawn of War II: its voices could not be found: " + e.Message); }
            return order;
        }

        /// <summary>Reads every archive's table of contents (all at the end of each file; ~0.1 s for the whole game).</summary>
        static void BuildIndex()
        {
            index.Clear(); ArchiveOrder.Clear();
            var order = MountOrder();
            for (int a = 0; a < order.Count; a++)
            {
                ArchiveOrder.Add(order[a]);
                try { ReadToc(a, order[a]); }
                catch (Exception e) { Plugin.Log.LogWarning($"Dawn of War II: {Path.GetFileName(order[a])} skipped: {e.Message}"); }
            }
        }

        // SGA v5 header (196 bytes) and table layout: see research/dow2/sga.py and FORMAT-runtime.md.
        static void ReadToc(int archive, string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
            {
                var h = ReadExact(f, 0, 196);
                if (h[0] != '_' || h[1] != 'A' || h[2] != 'R' || h[7] != 'E') throw new InvalidDataException("not an SGA archive");
                int version = BitConverter.ToUInt16(h, 8);
                if (version != 5) throw new InvalidDataException("SGA version " + version + " (expected 5)");
                int tsize = BitConverter.ToInt32(h, 172);
                long dataOff = BitConverter.ToUInt32(h, 176), tableOff = BitConverter.ToUInt32(h, 180);
                if (tsize <= 0 || tableOff + tsize > f.Length) throw new InvalidDataException("bad table of contents");
                var t = ReadExact(f, tableOff, tsize);
                long folderOff = BitConverter.ToUInt32(t, 6); int folderCount = BitConverter.ToUInt16(t, 10);
                long fileOff = BitConverter.ToUInt32(t, 12); int fileCount = BitConverter.ToUInt16(t, 16);
                long stringOff = BitConverter.ToUInt32(t, 18);
                // Every folder's name is its full path ("art\race_ork\troops"); its files are [firstFile, lastFile).
                for (int i = 0; i < folderCount; i++)
                {
                    int fo = (int)(folderOff + 12 * i);
                    string folder = Str(t, stringOff + BitConverter.ToUInt32(t, fo)).Replace('\\', '/').Trim('/');
                    int first = BitConverter.ToUInt16(t, fo + 8), last = BitConverter.ToUInt16(t, fo + 10);
                    for (int k = first; k < last && k < fileCount; k++)
                    {
                        int r = (int)(fileOff + 22 * k);
                        string name = Str(t, stringOff + BitConverter.ToUInt32(t, r));
                        string full = folder.Length > 0 ? folder + "/" + name : name;
                        if (index.ContainsKey(full)) continue;     // an archive mounted earlier already has it
                        index[full] = new Entry
                        {
                            Archive = archive,
                            Offset = dataOff + BitConverter.ToUInt32(t, r + 4),
                            CSize = BitConverter.ToInt32(t, r + 8),
                            USize = BitConverter.ToInt32(t, r + 12),
                            Storage = BitConverter.ToUInt16(t, r + 20),
                        };
                    }
                }
            }
        }

        static string Str(byte[] t, long off)
        {
            int p = (int)off, e = p;
            while (e < t.Length && t[e] != 0) e++;
            var c = new char[e - p];
            for (int i = 0; i < c.Length; i++) c[i] = (char)t[p + i];     // Latin-1
            return new string(c);
        }

        static byte[] ReadExact(Stream f, long pos, int n)
        {
            var b = new byte[n];
            f.Position = pos;
            int got = 0;
            while (got < n) { int k = f.Read(b, got, n - got); if (k <= 0) throw new EndOfStreamException(); got += k; }
            return b;
        }

        static string Norm(string path) => path.Replace('\\', '/').TrimStart('/');

        public static bool Exists(string path)
        {
            if (!EnsureIndexed()) return false;
            lock (gate) return index.ContainsKey(Norm(path));
        }

        /// <summary>Uncompressed size, or -1 when the file isn't there.</summary>
        public static int Size(string path)
        {
            if (!EnsureIndexed()) return -1;
            lock (gate) return index.TryGetValue(Norm(path), out var e) ? e.USize : -1;
        }

        /// <summary>Every indexed path starting with the prefix (case-insensitive), e.g. "art/race_ork/troops/boy/".</summary>
        public static List<string> List(string prefix)
        {
            var list = new List<string>();
            if (!EnsureIndexed()) return list;
            prefix = Norm(prefix ?? "");
            lock (gate)
                foreach (var k in index.Keys) if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) list.Add(k);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>
        /// The files of a sound row: prefixes separated by |. A * parts the folder from what the name must hold, as in
        /// "wav/speech/mp/ork/wb1/*_exe_die" (Dawn of War II names a voice line by who says it, when, and its number).
        /// </summary>
        public static List<List<string>> Takes(string spec)
        {
            var all = new List<List<string>>();
            foreach (var part in spec.Split('|'))
            {
                int star = part.IndexOf('*');
                var l = List(star < 0 ? part : part.Substring(0, star));
                string rest = star < 0 ? "" : part.Substring(star + 1);
                l.RemoveAll(k => !k.EndsWith(".fsb", StringComparison.OrdinalIgnoreCase) || (rest.Length > 0 && k.IndexOf(rest, star, StringComparison.OrdinalIgnoreCase) < 0));
                if (l.Count > 0) all.Add(l);
            }
            return all;
        }

        /// <summary>A whole file (unpacked ahead of time where the last start read it too: ReadAhead).</summary>
        public static byte[] Read(string path) => ReadAhead.Read('d', Norm(path));

        internal static byte[] ReadNow(string path)
        {
            if (!EnsureIndexed()) throw new FileNotFoundException((Error ?? "Dawn of War II is not available") + ": " + path);
            Entry e;
            lock (gate)
                if (!index.TryGetValue(Norm(path), out e)) throw new FileNotFoundException("not in Dawn of War II's archives: " + path);
            if (streams == null) streams = new Dictionary<int, FileStream>();
            if (!streams.TryGetValue(e.Archive, out var f))
            {
                f = new FileStream(ArchiveOrder[e.Archive], FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
                streams[e.Archive] = f;
            }
            byte[] comp = ReadExact(f, e.Offset, e.CSize);
            // storage 0x100 / 0x200 (both seen; every entry in the Anniversary Edition) = zlib; 0 = stored.
            if ((e.Storage >> 8) == 0 && e.CSize == e.USize) return comp;
            if (comp.Length < 2 || (comp[0] & 0x0F) != 8) throw new InvalidDataException($"{path}: unknown storage {e.Storage:x} (no zlib header)");
            var outBuf = new byte[e.USize];
            using (var ds = new DeflateStream(new MemoryStream(comp, 2, comp.Length - 2), CompressionMode.Decompress))
            {
                int o = 0;
                while (o < outBuf.Length) { int k = ds.Read(outBuf, o, outBuf.Length - o); if (k <= 0) break; o += k; }
                if (o != outBuf.Length) throw new InvalidDataException($"{path}: inflated {o} of {outBuf.Length} bytes");
            }
            return outBuf;
        }

        /// <summary>Closes this thread's archive streams.</summary>
        public static void CloseAll()
        {
            if (streams == null) return;
            foreach (var s in streams.Values) try { s.Dispose(); } catch { }
            streams.Clear();
        }
    }
}
