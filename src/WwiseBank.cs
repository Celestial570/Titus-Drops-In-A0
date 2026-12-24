using System;
using System.Collections.Generic;
using System.Text;

namespace TitusDropsIn
{
    /// <summary>
    /// Reads a Space Marine 2 Wwise bank (v150) from the player's install and resolves an event name to the
    /// media it plays: a list of layers, each a list of random variants (media ids).
    /// </summary>
    public sealed class WwiseBank
    {
        struct Obj { public byte Type; public int Off, Len; }
        readonly byte[] b;
        readonly Dictionary<uint, Obj> objs = new Dictionary<uint, Obj>();
        readonly Dictionary<uint, List<uint>> children = new Dictionary<uint, List<uint>>();
        public readonly Dictionary<uint, (int off, int len)> Inline = new Dictionary<uint, (int, int)>();
        public string Name;
        public byte[] Bytes => b;

        public static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s.ToLowerInvariant()) { h *= 16777619; h ^= (byte)ch; }
            return h;
        }

        public WwiseBank(string name)
        {
            Name = name;
            b = Sm2Files.Read($"sounds/desktop/{name}.bnk");
            int p = 0, didx = -1, didxLen = 0, data = -1;
            while (p + 8 <= b.Length)
            {
                string tag = Encoding.ASCII.GetString(b, p, 4); int n = BitConverter.ToInt32(b, p + 4);
                if (tag == "HIRC") ReadHirc(p + 8);
                else if (tag == "DIDX") { didx = p + 8; didxLen = n; }
                else if (tag == "DATA") data = p + 8;
                p += 8 + n;
            }
            if (didx >= 0 && data >= 0)
                for (int q = didx; q + 12 <= didx + didxLen; q += 12)
                    Inline[BitConverter.ToUInt32(b, q)] = (data + BitConverter.ToInt32(b, q + 4), BitConverter.ToInt32(b, q + 8));
            foreach (var kv in objs)
            {
                var o = kv.Value;
                if (o.Type != 2 && o.Type != 5 && o.Type != 6 && o.Type != 7 && o.Type != 9) continue;
                uint parent;
                try { parent = ParentOf(o); } catch { continue; }
                if (!children.TryGetValue(parent, out var l)) children[parent] = l = new List<uint>();
                l.Add(kv.Key);
            }
        }

        void ReadHirc(int p)
        {
            int cnt = BitConverter.ToInt32(b, p); int q = p + 4;
            for (int i = 0; i < cnt; i++)
            {
                byte t = b[q]; int sz = BitConverter.ToInt32(b, q + 1); uint id = BitConverter.ToUInt32(b, q + 5);
                objs[id] = new Obj { Type = t, Off = q + 5, Len = sz };
                q += 5 + sz;
            }
        }

        uint ParentOf(Obj o)
        {
            int d = o.Off, end = o.Off + o.Len;
            int x = d + 4;
            if (o.Type == 2)
            {
                uint plugin = BitConverter.ToUInt32(b, d + 4);
                x = d + 18;
                if ((plugin & 0xF) == 2) { int sz = BitConverter.ToInt32(b, x); x += 4 + sz; }
            }
            x += 1; int nfx = b[x]; x += 1;
            if (nfx > 0) x += 1 + nfx * 7;
            x += 1; int nmeta = b[x]; x += 1;
            if (nmeta > 0) x += nmeta * 6;
            x += 4;
            if (x + 4 > end) throw new IndexOutOfRangeException();
            return BitConverter.ToUInt32(b, x);
        }

        uint MediaOf(Obj o) => BitConverter.ToUInt32(b, o.Off + 9);

        public bool HasEvent(string name) => objs.TryGetValue(Fnv(name), out var o) && o.Type == 4;

        /// <summary>Layers of variants for an event: each Play action is a layer; switches take their first non-empty branch.</summary>
        public List<List<uint>> Resolve(string evName)
        {
            var layers = new List<List<uint>>();
            if (!objs.TryGetValue(Fnv(evName), out var ev) || ev.Type != 4) return layers;
            int n = b[ev.Off + 4];
            for (int i = 0; i < n; i++)
            {
                uint aid = BitConverter.ToUInt32(b, ev.Off + 5 + 4 * i);
                if (!objs.TryGetValue(aid, out var act) || act.Type != 3) continue;
                ushort atype = BitConverter.ToUInt16(b, act.Off + 4);
                if (atype != 0x0403) continue;
                uint target = BitConverter.ToUInt32(b, act.Off + 6);
                Collect(target, layers, 0);
            }
            layers.RemoveAll(l => l.Count == 0);
            return layers;
        }

        void Collect(uint id, List<List<uint>> layers, int depth)
        {
            if (depth > 12 || !objs.TryGetValue(id, out var o)) return;
            children.TryGetValue(id, out var ch);
            switch (o.Type)
            {
                case 2: layers.Add(new List<uint> { MediaOf(o) }); return;
                case 5: // random/sequence: its sound children are variants of one layer
                    {
                        var v = new List<uint>();
                        if (ch != null) foreach (var c in ch) Variants(c, v, depth + 1);
                        layers.Add(v); return;
                    }
                case 6: // switch: first branch that holds sound
                    if (ch != null)
                        foreach (var c in ch)
                        {
                            var tmp = new List<List<uint>>();
                            Collect(c, tmp, depth + 1);
                            tmp.RemoveAll(l => l.Count == 0);
                            if (tmp.Count > 0) { layers.AddRange(tmp); return; }
                        }
                    return;
                default: // layer container / actor-mixer: every child plays
                    if (ch != null) foreach (var c in ch) Collect(c, layers, depth + 1);
                    return;
            }
        }

        void Variants(uint id, List<uint> into, int depth)
        {
            if (depth > 12 || !objs.TryGetValue(id, out var o)) return;
            if (o.Type == 2) { into.Add(MediaOf(o)); return; }
            if (children.TryGetValue(id, out var ch))
            {
                if (o.Type == 6) { foreach (var c in ch) { int before = into.Count; Variants(c, into, depth + 1); if (into.Count > before) return; } return; }
                foreach (var c in ch) Variants(c, into, depth + 1);
            }
        }
    }
}
