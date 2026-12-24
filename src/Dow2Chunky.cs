using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TitusDropsIn
{
    /// <summary>
    /// One chunk of a Relic Chunky v3 file (Dawn of War II .model, .action, .motiontree, .marker, .tmm, ...).
    /// FOLD chunks hold child chunks; DATA chunks hold DataSize bytes at DataOffset in the file's byte array.
    /// </summary>
    public sealed class Dow2Chunk
    {
        public string Type;             // "FOLD" or "DATA"
        public string Id;               // 4 chars, may end in a space ("MSD ")
        public uint Version;
        public uint Unknown;            // the u32 after nameLen: 0 on FOLDs, 0xFFFFFFFF or small numbers on DATAs (meaning unknown)
        public string Name;             // often empty; mesh/material names, e.g. "healthy:lod0"
        public int DataOffset, DataSize;
        public Dow2Chunk Parent;
        public readonly List<Dow2Chunk> Children = new List<Dow2Chunk>();

        public bool IsFolder => Type == "FOLD";
        public string Tag => Type + Id;   // e.g. "FOLDMESH", "DATADATA"

        /// <summary>True for "FOLDMESH" / "DATAMSD" style tags (trailing spaces ignored, case-insensitive).</summary>
        public bool Is(string tag) => string.Equals(Tag.TrimEnd(), tag.TrimEnd(), StringComparison.OrdinalIgnoreCase);

        /// <summary>First direct child with this tag (and name, when given).</summary>
        public Dow2Chunk Child(string tag, string name = null)
        {
            foreach (var c in Children) if (c.Is(tag) && (name == null || c.Name == name)) return c;
            return null;
        }

        public IEnumerable<Dow2Chunk> ChildrenOf(string tag)
        {
            foreach (var c in Children) if (c.Is(tag)) yield return c;
        }

        /// <summary>Follows a path of tags below this chunk, e.g. "FOLDSKEL/DATAINFO"; a segment may name the chunk: "FOLDMESH[healthy]".</summary>
        public Dow2Chunk Find(string path) => Dow2Chunky.Walk(Children, path);

        /// <summary>Every descendant (depth first, document order) with this tag.</summary>
        public List<Dow2Chunk> FindAll(string tag) { var l = new List<Dow2Chunk>(); Dow2Chunky.Collect(Children, tag, l); return l; }

        /// <summary>The DATA bytes (a copy).</summary>
        public byte[] Data(byte[] file) { var b = new byte[DataSize]; Buffer.BlockCopy(file, DataOffset, b, 0, DataSize); return b; }

        /// <summary>A little-endian reader over just this chunk's bytes (no copy).</summary>
        public BinaryReader Reader(byte[] file) => new BinaryReader(new MemoryStream(file, DataOffset, DataSize, false));

        public string Path { get { var sb = new StringBuilder(); for (var c = this; c != null; c = c.Parent) sb.Insert(0, "/" + c.Tag.TrimEnd() + (c.Name.Length > 0 ? "[" + c.Name + "]" : "")); return sb.ToString(); } }
        public override string ToString() => $"{Tag} v{Version} {DataSize}b '{Name}'";
    }

    /// <summary>
    /// Relic Chunky v3 reader: "Relic Chunky\r\n\x1a\0", u32 version (3), u32 platform (1), u32 headerSize (36),
    /// u32 chunkHeaderSize (28), u32 flags (1); then chunks: char type[4], char id[4], u32 version, u32 size,
    /// u32 nameLen, u32 unknown, u32 zero, char name[nameLen] (NUL-terminated), then size bytes. Mirrors research/dow2/chunky.py.
    /// Format-specific decoders (models, skeletons, animations) sit on top of this tree.
    /// </summary>
    public sealed class Dow2Chunky
    {
        public byte[] Bytes;
        public uint Version, Platform;
        public readonly List<Dow2Chunk> Roots = new List<Dow2Chunk>();

        static readonly byte[] Magic = Encoding.ASCII.GetBytes("Relic Chunky\r\n\x1a\0");

        public static bool IsChunky(byte[] b)
        {
            if (b == null || b.Length < 36) return false;
            for (int i = 0; i < Magic.Length; i++) if (b[i] != Magic[i]) return false;
            return true;
        }

        /// <summary>Reads a chunky file straight out of the DoW II archives.</summary>
        public static Dow2Chunky Load(string path) => Parse(Dow2Files.Read(path), path);

        public static Dow2Chunky Parse(byte[] b, string what = "chunky")
        {
            if (!IsChunky(b)) throw new InvalidDataException(what + ": not a Relic Chunky file");
            var f = new Dow2Chunky { Bytes = b, Version = BitConverter.ToUInt32(b, 16), Platform = BitConverter.ToUInt32(b, 20) };
            if (f.Version != 3) throw new InvalidDataException($"{what}: Relic Chunky version {f.Version} (only 3 is known)");
            int headerSize = BitConverter.ToInt32(b, 24), chunkHeader = BitConverter.ToInt32(b, 28);
            if (headerSize < 36 || headerSize > b.Length || chunkHeader < 20) throw new InvalidDataException(what + ": bad chunky header");
            ReadChunks(b, headerSize, b.Length, chunkHeader, null, f.Roots, what);
            return f;
        }

        static void ReadChunks(byte[] b, int p, int end, int ch, Dow2Chunk parent, List<Dow2Chunk> into, string what)
        {
            while (p + ch <= end)
            {
                string type = Encoding.ASCII.GetString(b, p, 4);
                if (type != "FOLD" && type != "DATA") throw new InvalidDataException($"{what}: bad chunk type '{type}' at {p}");
                var c = new Dow2Chunk
                {
                    Type = type,
                    Id = Encoding.ASCII.GetString(b, p + 4, 4),
                    Version = BitConverter.ToUInt32(b, p + 8),
                    DataSize = BitConverter.ToInt32(b, p + 12),
                    Unknown = ch >= 24 ? BitConverter.ToUInt32(b, p + 20) : 0,
                    Parent = parent,
                };
                int nameLen = BitConverter.ToInt32(b, p + 16);
                if (nameLen < 0 || p + ch + nameLen > end) throw new InvalidDataException($"{what}: bad chunk name at {p}");
                int n = 0; while (n < nameLen && b[p + ch + n] != 0) n++;
                var nm = new char[n]; for (int i = 0; i < n; i++) nm[i] = (char)b[p + ch + i];     // Latin-1
                c.Name = new string(nm);
                c.DataOffset = p + ch + nameLen;
                if (c.DataSize < 0 || c.DataOffset + c.DataSize > end) throw new InvalidDataException($"{what}: {c.Tag} at {p} runs past its parent");
                if (c.IsFolder) ReadChunks(b, c.DataOffset, c.DataOffset + c.DataSize, ch, c, c.Children, what);
                into.Add(c);
                p = c.DataOffset + c.DataSize;
            }
        }

        /// <summary>Path of tags from the top, e.g. "FOLDMODL/FOLDSKEL"; a segment may name the chunk: "FOLDMESH[healthy:lod0]".</summary>
        public Dow2Chunk Find(string path) => Walk(Roots, path);

        public List<Dow2Chunk> FindAll(string tag) { var l = new List<Dow2Chunk>(); Collect(Roots, tag, l); return l; }

        public BinaryReader Reader(Dow2Chunk c) => c.Reader(Bytes);
        public byte[] Data(Dow2Chunk c) => c.Data(Bytes);

        internal static Dow2Chunk Walk(List<Dow2Chunk> level, string path)
        {
            Dow2Chunk cur = null;
            foreach (var seg in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string tag = seg, name = null;
                int br = seg.IndexOf('[');
                if (br >= 0 && seg.EndsWith("]")) { tag = seg.Substring(0, br); name = seg.Substring(br + 1, seg.Length - br - 2); }
                cur = null;
                foreach (var c in level) if (c.Is(tag) && (name == null || c.Name == name)) { cur = c; break; }
                if (cur == null) return null;
                level = cur.Children;
            }
            return cur;
        }

        internal static void Collect(List<Dow2Chunk> level, string tag, List<Dow2Chunk> into)
        {
            foreach (var c in level)
            {
                if (c.Is(tag)) into.Add(c);
                if (c.Children.Count > 0) Collect(c.Children, tag, into);
            }
        }

        /// <summary>An indented outline for logs ("FOLDMODL v1 ... / FOLDMESH ..."), at most maxLines lines.</summary>
        public string Outline(int maxLines = 200)
        {
            var sb = new StringBuilder(); int lines = 0;
            void Show(List<Dow2Chunk> l, int depth)
            {
                foreach (var c in l)
                {
                    if (lines++ >= maxLines) return;
                    sb.Append(' ', depth * 2).Append(c).Append('\n');
                    Show(c.Children, depth + 1);
                }
            }
            Show(Roots, 0);
            return sb.ToString();
        }
    }
}
