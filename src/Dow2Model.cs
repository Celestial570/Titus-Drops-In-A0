using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TitusDropsIn
{
    /// <summary>
    /// A bone/marker/bind transform as Dawn of War II stores it: a 3x3 rotation given as rows plus a translation, for ROW
    /// vectors: p_parent = p_local · R + T. Composition "this, then parent" is <see cref="Then"/>.
    /// </summary>
    public struct Dow2Xform
    {
        public double[] R;      // 9, row-major rows
        public double[] T;      // 3

        public static Dow2Xform Identity => new Dow2Xform { R = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, T = new double[3] };

        public static Dow2Xform FromFloats(float[] f, int o)
        {
            var x = new Dow2Xform { R = new double[9], T = new double[3] };
            for (int i = 0; i < 9; i++) x.R[i] = f[o + i];
            for (int i = 0; i < 3; i++) x.T[i] = f[o + 9 + i];
            return x;
        }

        /// <summary>This transform followed by <paramref name="parent"/>: R·Rp, T·Rp + Tp (the world of a child).</summary>
        public Dow2Xform Then(Dow2Xform parent)
        {
            var r = new double[9]; var t = new double[3];
            var a = R; var b = parent.R;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
            for (int j = 0; j < 3; j++) t[j] = T[0] * b[j] + T[1] * b[3 + j] + T[2] * b[6 + j] + parent.T[j];
            return new Dow2Xform { R = r, T = t };
        }

        public double[] Apply(double x, double y, double z) => new[]
        {
            x * R[0] + y * R[3] + z * R[6] + T[0],
            x * R[1] + y * R[4] + z * R[7] + T[1],
            x * R[2] + y * R[5] + z * R[8] + T[2],
        };

        /// <summary>Inverse (general 3x3; a few bones carry a scale on local X, so R is not always orthonormal).</summary>
        public Dow2Xform Inverse()
        {
            var a = R; var r = new double[9];
            r[0] = a[4] * a[8] - a[5] * a[7]; r[1] = a[2] * a[7] - a[1] * a[8]; r[2] = a[1] * a[5] - a[2] * a[4];
            r[3] = a[5] * a[6] - a[3] * a[8]; r[4] = a[0] * a[8] - a[2] * a[6]; r[5] = a[2] * a[3] - a[0] * a[5];
            r[6] = a[3] * a[7] - a[4] * a[6]; r[7] = a[1] * a[6] - a[0] * a[7]; r[8] = a[0] * a[4] - a[1] * a[3];
            double det = a[0] * r[0] + a[1] * r[3] + a[2] * r[6];
            for (int i = 0; i < 9; i++) r[i] /= det;
            var t = new double[3];
            for (int j = 0; j < 3; j++) t[j] = -(T[0] * r[j] + T[1] * r[3 + j] + T[2] * r[6 + j]);
            return new Dow2Xform { R = r, T = t };
        }
    }

    public sealed class Dow2Bone
    {
        public string Name;
        public int Parent;              // -1 for the root (skeleton_root); parents always come before children
        public Dow2Xform Local;         // parent space
        public Dow2Xform World;         // model space, bind pose
        public int Extra;               // always -1 (DATABONE v7 bytes 4..7)
        public override string ToString() => Name;
    }

    public sealed class Dow2Marker
    {
        public string Name, Bone;       // Bone "" = model space
        public Dow2Xform Local;         // relative to Bone
        public readonly Dictionary<string, string> Props = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public sealed class Dow2MaterialVar
    {
        public string Name;
        public int Type;                // 0 int, 1 float, 3 float2, 4 float3, 5 float4, 8 matrix, 9 texture, 10 bool
        public int Int; public bool Bool; public float[] Floats; public string Text;
        public override string ToString() => Type == 9 ? Text : Type == 0 ? Int.ToString() : Type == 10 ? Bool.ToString() : Floats != null ? string.Join(",", Floats) : "";
    }

    public sealed class Dow2Material
    {
        public string Name;             // 'relic.material.<x>' = the FOLDMTRL name a trim names
        public string Shader;           // dow2_unit, dow2_wargear, dow2_building_brick, ...
        public readonly Dictionary<string, Dow2MaterialVar> Vars = new Dictionary<string, Dow2MaterialVar>(StringComparer.Ordinal);

        /// <summary>Texture vars as archive paths: "art\x\y_dif" -> "art/x/y_dif.dds" (lower case). Empty values are left out.</summary>
        public Dictionary<string, string> Textures()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var v in Vars.Values) if (v.Type == 9 && !string.IsNullOrEmpty(v.Text)) d[v.Name] = Dow2Model.TexturePath(v.Text);
            return d;
        }

        /// <summary>The archive path of a texture var (diffuseTex, normalMap, teamTex, ...), or null.</summary>
        public string Texture(string var) => Vars.TryGetValue(var, out var v) && v.Type == 9 && !string.IsNullOrEmpty(v.Text) ? Dow2Model.TexturePath(v.Text) : null;

        /// <summary>Like <see cref="Texture"/>, but checked against the archives; a missing file falls back to
        /// art/defaults/defaulttexture_&lt;suffix&gt;.dds (and null if that is missing too).</summary>
        public string ResolveTexture(string var)
        {
            string p = Texture(var);
            if (p == null) return null;
            if (Dow2Files.Exists(p)) return p;
            int us = p.LastIndexOf('_');
            if (us < 0) return null;
            string def = "art/defaults/defaulttexture" + p.Substring(us);
            return Dow2Files.Exists(def) ? def : null;
        }
    }

    public sealed class Dow2SkinBone
    {
        public string Name;
        public Dow2Xform Bind;          // the bone's model-space bind world
        public Dow2Xform InverseBind;   // its inverse; use this one for skinning (some wargear was authored on a slightly different skeleton)
    }

    public struct Dow2Box { public float[] Center, HalfExtents, Rotation; public byte Flag; }

    /// <summary>One FOLDTRIM: one material's vertices and triangles, with its own skin palette.</summary>
    public sealed class Dow2Trim
    {
        public string Name;             // usually "merged material-[<model>,<material>]"
        public string State;            // healthy, light_damage, heavy_damage, wreck ("" when the tree has no state folder)
        public int Lod;
        public List<string> FolderPath; // the folder names from the mesh root down to the trim's FOLDMESH
        public string Material;         // the FOLDMTRL name
        public int VertexCount, Stride, IndexFlag;
        public readonly List<int[]> Declaration = new List<int[]>();      // {semantic, middle (4; 3 old), format}
        // Vertex data exactly as stored (DoW II space: Y up, +Z forward, character's left = -X). Arrays are null when absent.
        public float[] Positions;       // 3 per vertex
        public float[] Normals, Binormals, Tangents;   // 3 per vertex; binormal follows -dP/dv_stored, tangent +dP/du
        public float[] Uv0, Uv1;        // 2 per vertex, AS STORED (v runs 0..-1); see Dow2Model.UnityUv
        public byte[] Colors;           // 4 per vertex, R,G,B,A (D3DCOLOR unswizzled), old props only
        public byte[] BoneIndices;      // 4 per vertex, indices into Skin (the palette), not into the skeleton
        public float[] Weights;         // 4 per vertex, byte/255, sum 1; weight k pairs with BoneIndices k
        public int[] Indices;           // triangle list, D3D winding (cross(v1-v0, v2-v0) is along the normal)
        public readonly List<Dow2SkinBone> Skin = new List<Dow2SkinBone>();
        public readonly List<Dow2Box> Boxes = new List<Dow2Box>();         // [0] = whole trim, [k+1] = vertices weighted to Skin[k]

        public bool Skinned => BoneIndices != null && Weights != null && Skin.Count > 0;
        public int Triangles => Indices.Length / 3;

        /// <summary>The skeleton bone name behind blend slot k (0..3) of vertex v, or null (rigid, or out of range).</summary>
        public string BoneName(int v, int k)
        {
            if (!Skinned) return null;
            int i = BoneIndices[v * 4 + k];
            return i < Skin.Count ? Skin[i].Name : null;
        }

        public override string ToString() => $"[{State}:lod{Lod}] {Name} v={VertexCount} stride={Stride} tris={Triangles} mat={Material} skin={Skin.Count}";
    }

    /// <summary>
    /// Dawn of War II .model (Relic Chunky FOLDMODL) decoded into plain data, plus a Unity builder. A C# port of
    /// research/dow2/model.py; layout in research/dow2/FORMAT-model.md, API and Unity rules in FORMAT-modelport.md.
    /// Base unit models carry the skeleton and markers; wargear models (armour, heads, weapons) carry the meshes, each
    /// skinned to the bones it names, and their own copy of the skeleton.
    /// </summary>
    public sealed class Dow2Model
    {
        public string Name;
        public readonly List<Dow2Bone> Bones = new List<Dow2Bone>();
        public readonly Dictionary<string, int> BoneIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<Dow2Marker> Markers = new List<Dow2Marker>();
        public readonly Dictionary<string, Dow2Material> Materials = new Dictionary<string, Dow2Material>(StringComparer.Ordinal);
        public readonly List<Dow2Trim> Trims = new List<Dow2Trim>();
        public readonly Dictionary<string, List<string>> MeshStates = new Dictionary<string, List<string>>(StringComparer.Ordinal);  // FOLDMSBP: state -> visible mesh groups
        public readonly List<string[]> Nodes = new List<string[]>();          // DATANODE string pairs
        public readonly Dictionary<string, string> TextureSets = new Dictionary<string, string>(StringComparer.Ordinal);

        static readonly Dictionary<string, Dow2Model> cache = new Dictionary<string, Dow2Model>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Reads (and caches) a model from the DoW II archives, e.g. "art/race_ork/troops/boy/boy.model".</summary>
        public static Dow2Model Load(string path)
        {
            lock (cache)
                if (cache.TryGetValue(path, out var m)) return m;
            var model = Parse(Dow2Files.Read(path), path);
            lock (cache) cache[path] = model;
            return model;
        }

        public static string TexturePath(string var) => var.Replace('\\', '/').ToLowerInvariant() + ".dds";

        // ------------------------------------------------------------------ parsing
        public static Dow2Model Parse(byte[] b, string name = "model")
        {
            var ck = Dow2Chunky.Parse(b, name);
            if (ck.Roots.Count == 0 || !ck.Roots[0].Is("FOLDMODL")) throw new InvalidDataException(name + ": not a FOLDMODL model");
            var m = new Dow2Model { Name = name };
            foreach (var c in ck.Roots[0].Children)
            {
                switch (c.Id)
                {
                    case "SKEL": m.ReadSkeleton(b, c); break;
                    case "MTRL": m.Materials[c.Name] = ReadMaterial(b, c); break;
                    case "MRKS": ReadMarkers(new Cur(b, c), m.Markers, name); break;
                    case "MESH": m.ReadMesh(b, c, new List<string>()); break;
                    case "TSET":
                        foreach (var k in c.Children) if (!k.IsFolder) m.TextureSets[c.Name] = new Cur(b, k).Str();
                        break;
                    case "MSBP":
                        foreach (var k in c.Children)
                            if (k.Id == "MSD " && k.Version == 2)
                            {
                                var r = new Cur(b, k); string st = r.Str(); int n = r.I32(); var l = new List<string>();
                                for (int i = 0; i < n; i++) l.Add(r.Str());
                                m.MeshStates[st] = l;
                            }
                        break;
                }
            }
            return m;
        }

        void ReadSkeleton(byte[] b, Dow2Chunk skel)
        {
            int info = -1;
            foreach (var k in skel.Children)
            {
                if (k.Id == "INFO") info = BitConverter.ToInt32(b, k.DataOffset);
                else if (k.Id == "BONE")
                {
                    if (k.DataSize < 56) throw new InvalidDataException($"{Name}: DATABONE '{k.Name}' is {k.DataSize} bytes");
                    var f = new float[12];
                    for (int i = 0; i < 12; i++) f[i] = BitConverter.ToSingle(b, k.DataOffset + 8 + 4 * i);
                    var bone = new Dow2Bone
                    {
                        Name = k.Name, Parent = BitConverter.ToInt32(b, k.DataOffset), Extra = BitConverter.ToInt32(b, k.DataOffset + 4),
                        Local = Dow2Xform.FromFloats(f, 0),
                    };
                    if (bone.Parent >= Bones.Count) throw new InvalidDataException($"{Name}: bone '{bone.Name}' has parent {bone.Parent} after it");
                    bone.World = bone.Parent < 0 ? bone.Local : bone.Local.Then(Bones[bone.Parent].World);
                    if (!BoneIndex.ContainsKey(bone.Name)) BoneIndex[bone.Name] = Bones.Count;
                    Bones.Add(bone);
                }
            }
            if (info >= 0 && info != Bones.Count) throw new InvalidDataException($"{Name}: skeleton says {info} bones, has {Bones.Count}");
        }

        static Dow2Material ReadMaterial(byte[] b, Dow2Chunk c)
        {
            var mat = new Dow2Material { Name = c.Name };
            foreach (var k in c.Children)
            {
                if (k.IsFolder) continue;
                if (k.Id == "INFO") mat.Shader = new Cur(b, k).Str();
                else if (k.Id == "\0VAR")
                {
                    var r = new Cur(b, k);
                    var v = new Dow2MaterialVar { Name = r.Str(), Type = r.I32() };
                    int size = r.I32(), at = r.O; r.O += size;
                    switch (v.Type)
                    {
                        case 9: v.Text = Latin1(b, at, size); break;
                        case 10: v.Bool = b[at] != 0; break;
                        case 0: v.Int = BitConverter.ToInt32(b, at); break;
                        case 1: case 3: case 4: case 5: case 8:
                            v.Floats = new float[size / 4];
                            for (int i = 0; i < v.Floats.Length; i++) v.Floats[i] = BitConverter.ToSingle(b, at + 4 * i);
                            break;
                        default: throw new InvalidDataException($"{c.Name}: material var '{v.Name}' has type {v.Type}");
                    }
                    mat.Vars[v.Name] = v;
                }
            }
            return mat;
        }

        static void ReadMarkers(Cur r, List<Dow2Marker> into, string name)
        {
            int n = r.I32();
            for (int i = 0; i < n; i++)
            {
                var mk = new Dow2Marker { Name = r.Str(), Bone = r.Str() };
                mk.Local = Dow2Xform.FromFloats(r.Floats(12), 0);
                int np = r.I32();
                for (int p = 0; p < np; p++)
                {
                    string key = r.Str(); int ty = r.I32();
                    if (ty != 11) throw new InvalidDataException($"{name}: marker prop type {ty}");
                    mk.Props[key] = r.Str();
                }
                into.Add(mk);
            }
        }

        // FOLDMESH tree: MESH > MGRP > MESH '<state>' > IMDG > MESH '<state>:lod<n>' > IMOD > MESH '<piece>' > TRIM
        // (also MESH > IMOD v1 directly). Every FOLDTRIM is taken, with the folder names above it (same rule as model.py).
        void ReadMesh(byte[] b, Dow2Chunk c, List<string> path)
        {
            foreach (var k in c.Children)
            {
                if (k.Is("FOLDTRIM"))
                {
                    Dow2Trim tr = null;
                    foreach (var kk in k.Children)
                    {
                        if (kk.Id == "DATA") tr = ReadTrim(b, kk, k.Name, Name);
                        else if (kk.Id == "BVOL" && tr != null) tr.Boxes.Add(ReadBox(b, kk));
                    }
                    if (tr == null) continue;
                    tr.FolderPath = new List<string>(path);
                    tr.State = "";
                    string lod = "";
                    foreach (var p in path)
                    {
                        if (p.Length == 0) continue;
                        if (tr.State.Length == 0 && p.IndexOf(':') < 0 && !p.StartsWith("merged", StringComparison.Ordinal)) tr.State = p;
                        if (lod.Length == 0 && p.Contains(":lod")) lod = p;
                    }
                    tr.Lod = lod.Length > 0 && int.TryParse(lod.Substring(lod.IndexOf(":lod", StringComparison.Ordinal) + 4), out int li) ? li : 0;
                    Trims.Add(tr);
                }
                else if (k.Id == "NODE" && !k.IsFolder)
                {
                    var r = new Cur(b, k); Nodes.Add(new[] { r.Str(), r.Str() });
                }
                else if (k.IsFolder)
                {
                    var p2 = new List<string>(path) { k.Name };
                    ReadMesh(b, k, p2);
                }
            }
        }

        static Dow2Box ReadBox(byte[] b, Dow2Chunk k)
        {
            var r = new Cur(b, k);
            var box = new Dow2Box { Flag = b[r.O] }; r.O++;
            box.Center = r.Floats(3); box.HalfExtents = r.Floats(3); box.Rotation = r.Floats(9);
            return box;
        }

        static Dow2Trim ReadTrim(byte[] b, Dow2Chunk k, string trimName, string model)
        {
            var r = new Cur(b, k);
            var t = new Dow2Trim { Name = trimName };
            int ne = r.I32();
            for (int i = 0; i < ne; i++) t.Declaration.Add(new[] { r.I32(), r.I32(), r.I32() });
            t.VertexCount = r.I32(); t.Stride = r.I32();
            int n = t.VertexCount, vb = r.O, off = 0;
            foreach (var e in t.Declaration)
            {
                int sem = e[0], fmt = e[2], size;
                switch (fmt) { case 2: case 14: size = 4; break; case 3: size = 8; break; case 4: size = 12; break; default: throw new InvalidDataException($"{model}: vertex format {fmt}"); }
                switch (sem)
                {
                    case 0: t.Positions = ReadF(b, vb, off, t.Stride, n, 3, fmt, false); break;
                    case 1:
                        if (fmt != 14) throw new InvalidDataException($"{model}: blend indices format {fmt}");
                        t.BoneIndices = new byte[n * 4];
                        for (int v = 0; v < n; v++) Buffer.BlockCopy(b, vb + v * t.Stride + off, t.BoneIndices, v * 4, 4);   // no swizzle
                        break;
                    case 2: t.Weights = ReadF(b, vb, off, t.Stride, n, 4, fmt, false); break;
                    case 3: t.Normals = ReadF(b, vb, off, t.Stride, n, 3, fmt, true); break;
                    case 4: t.Binormals = ReadF(b, vb, off, t.Stride, n, 3, fmt, true); break;
                    case 5: t.Tangents = ReadF(b, vb, off, t.Stride, n, 3, fmt, true); break;
                    case 6:
                        t.Colors = new byte[n * 4];
                        for (int v = 0; v < n; v++)
                        {
                            int o = vb + v * t.Stride + off;   // D3DCOLOR: bytes B,G,R,A
                            t.Colors[v * 4] = b[o + 2]; t.Colors[v * 4 + 1] = b[o + 1]; t.Colors[v * 4 + 2] = b[o]; t.Colors[v * 4 + 3] = b[o + 3];
                        }
                        break;
                    case 8: t.Uv0 = ReadF(b, vb, off, t.Stride, n, 2, fmt, false); break;
                    case 9: t.Uv1 = ReadF(b, vb, off, t.Stride, n, 2, fmt, false); break;
                    default: break;   // never seen; skipped by its size
                }
                off += size;
            }
            if (off != t.Stride) throw new InvalidDataException($"{model}: trim '{trimName}' declares {off} bytes per vertex, stride {t.Stride}");
            r.O = vb + n * t.Stride;
            // index buffer: u32 flag, u32 total, then runs of { u32 primType (3 = triangle list), u32 count, count x u16 }
            t.IndexFlag = r.I32(); int total = r.I32(), got = 0;
            t.Indices = new int[total];
            while (got < total)
            {
                int pt = r.I32(), cnt = r.I32();
                if (pt != 3) throw new InvalidDataException($"{model}: primitive type {pt}");
                if (cnt < 0 || got + cnt > total) throw new InvalidDataException($"{model}: index run overflows");
                for (int i = 0; i < cnt; i++) t.Indices[got + i] = BitConverter.ToUInt16(b, r.O + 2 * i);
                r.O += 2 * cnt; got += cnt;
            }
            if (total % 3 != 0) throw new InvalidDataException($"{model}: {total} indices");
            foreach (int i in t.Indices) if (i >= n) throw new InvalidDataException($"{model}: index {i} >= {n} vertices");
            t.Material = r.Str();
            int sc = r.I32();
            for (int i = 0; i < sc; i++)
            {
                var f = r.Floats(24);
                t.Skin.Add(new Dow2SkinBone { Bind = Dow2Xform.FromFloats(f, 0), InverseBind = Dow2Xform.FromFloats(f, 12), Name = r.Str() });
            }
            return t;
        }

        // fmt 4 float3 / 3 float2: as stored. fmt 2 D3DCOLOR: bytes B,G,R,A -> x = byte2, y = byte1, z = byte0, w = byte3;
        // signed (normal/tangent/binormal) = byte/127.5 - 1, else byte/255.
        static float[] ReadF(byte[] b, int vb, int off, int stride, int n, int comps, int fmt, bool signed)
        {
            var a = new float[n * comps];
            for (int v = 0; v < n; v++)
            {
                int o = vb + v * stride + off;
                if (fmt == 2)
                {
                    for (int c = 0; c < comps; c++)
                    {
                        int byteAt = c < 3 ? 2 - c : 3;
                        float x = b[o + byteAt] / 255f;
                        a[v * comps + c] = signed ? x * (255f / 127.5f) - 1f : x;
                    }
                }
                else for (int c = 0; c < comps; c++) a[v * comps + c] = c < (fmt == 3 ? 2 : 3) ? BitConverter.ToSingle(b, o + 4 * c) : 0f;
            }
            return a;
        }

        sealed class Cur
        {
            public readonly byte[] B; public int O;
            public Cur(byte[] b, Dow2Chunk c) { B = b; O = c.DataOffset; }
            public int I32() { int v = BitConverter.ToInt32(B, O); O += 4; return v; }
            public float[] Floats(int n) { var f = new float[n]; for (int i = 0; i < n; i++) f[i] = BitConverter.ToSingle(B, O + 4 * i); O += 4 * n; return f; }
            // u32 length + bytes; a few strings count a trailing \0 inside the length, so cut at the first \0
            public string Str() { int n = I32(); var s = Latin1(B, O, n); O += n; return s; }
        }

        static string Latin1(byte[] b, int at, int n)
        {
            int len = 0; while (len < n && b[at + len] != 0) len++;
            var c = new char[len]; for (int i = 0; i < len; i++) c[i] = (char)b[at + i];
            return new string(c);
        }

        // ------------------------------------------------------------------ queries
        public Dow2Bone Bone(string name) => BoneIndex.TryGetValue(name, out int i) ? Bones[i] : null;

        /// <summary>Distinct damage states in file order (healthy, light_damage, heavy_damage, wreck; "" for stateless trees).</summary>
        public List<string> States()
        {
            var l = new List<string>();
            foreach (var t in Trims) if (!l.Contains(t.State)) l.Add(t.State);
            return l;
        }

        /// <summary>
        /// The trims to draw for a state and LOD. Falls back to the stateless trims, then the first state, when the model
        /// has no such state; and to the lowest LOD the state has when it lacks the one asked for.
        /// </summary>
        public List<Dow2Trim> Pieces(string state = "healthy", int lod = 0)
        {
            var states = States();
            if (!states.Contains(state)) state = states.Contains("") ? "" : states.Count > 0 ? states[0] : "";
            int best = int.MaxValue; bool exact = false;
            foreach (var t in Trims) if (t.State == state) { if (t.Lod == lod) exact = true; if (t.Lod < best) best = t.Lod; }
            int want = exact ? lod : best;
            var l = new List<Dow2Trim>();
            foreach (var t in Trims) if (t.State == state && t.Lod == want) l.Add(t);
            return l;
        }

        /// <summary>A marker's model-space transform (its local transform followed by its bone's bind world).</summary>
        public Dow2Xform MarkerWorld(Dow2Marker mk)
        {
            var b = string.IsNullOrEmpty(mk.Bone) ? null : Bone(mk.Bone);
            return b == null ? mk.Local : mk.Local.Then(b.World);
        }

        // ------------------------------------------------------------------ DoW II -> Unity conversions (pure math)
        // DoW II's data is left-handed like Unity's (Y up, +Z forward, the character's left at -X), with row vectors. This loader
        // nevertheless mirrors X on the way in, as Dow2Havok does for the clips: points (x,y,z) -> (-x,y,z); a transform (R,T)
        // becomes the column matrix S·Rᵀ·S with translation S·T, S = diag(-1,1,1); triangle winding is reversed. Whoever shows
        // the model undoes it: a scale of (-1,1,1) on the rig's root (Dow2Unit), or the vertices mirrored back (TitusArmour).

        /// <summary>Unity column-major-indexed 4x4 (m[row + 4*col], as Matrix4x4's indexer) of a DoW II transform.</summary>
        public static float[] UnityMatrix(Dow2Xform x)
        {
            var m = new float[16];
            for (int i = 0; i < 3; i++)
            {
                double si = i == 0 ? -1 : 1;
                for (int j = 0; j < 3; j++) m[i + 4 * j] = (float)(si * x.R[j * 3 + i] * (j == 0 ? -1 : 1));
                m[i + 12] = (float)(si * x.T[i]);
            }
            m[15] = 1f;
            return m;
        }

        /// <summary>
        /// Unity local scale of a DoW II transform: the lengths of R's rows (1,1,1 for nearly every bone). 355 of 45118 bones
        /// in the game carry a scale, all on row 0 (local X), e.g. the terminator power fist's fingers (1.23) and rubble pieces.
        /// </summary>
        public static float[] UnityScale(Dow2Xform x)
        {
            var s = new float[3];
            for (int i = 0; i < 3; i++) s[i] = (float)Math.Sqrt(x.R[i * 3] * x.R[i * 3] + x.R[i * 3 + 1] * x.R[i * 3 + 1] + x.R[i * 3 + 2] * x.R[i * 3 + 2]);
            return s;
        }

        /// <summary>
        /// Unity quaternion (x, y, z, w) of a DoW II rotation (rows), after the X mirror. Scaled rows are normalised first
        /// (see <see cref="UnityScale"/>); the few with a slight shear are squared up keeping Z, then Y (a Transform has no shear).
        /// </summary>
        public static float[] UnityRotation(Dow2Xform x)
        {
            // column matrix c = S·Rᵀ·S (column j = row j of R, mirrored), then orthonormalised: z, y ⟂ z, x = y × z
            var c = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) c[i, j] = (i == 0 ? -1 : 1) * x.R[j * 3 + i] * (j == 0 ? -1 : 1);
            void Norm(int j) { double l = Math.Sqrt(c[0, j] * c[0, j] + c[1, j] * c[1, j] + c[2, j] * c[2, j]); if (l > 1e-12) for (int i = 0; i < 3; i++) c[i, j] /= l; }
            Norm(2);
            double d = c[0, 1] * c[0, 2] + c[1, 1] * c[1, 2] + c[2, 1] * c[2, 2];
            for (int i = 0; i < 3; i++) c[i, 1] -= d * c[i, 2];
            Norm(1);
            c[0, 0] = c[1, 1] * c[2, 2] - c[2, 1] * c[1, 2]; c[1, 0] = c[2, 1] * c[0, 2] - c[0, 1] * c[2, 2]; c[2, 0] = c[0, 1] * c[1, 2] - c[1, 1] * c[0, 2];
            double C(int i, int j) => c[i, j];
            double m00 = C(0, 0), m11 = C(1, 1), m22 = C(2, 2), tr = m00 + m11 + m22;
            double qx, qy, qz, qw;
            if (tr > 0)
            {
                double s = Math.Sqrt(tr + 1.0) * 2;
                qw = 0.25 * s; qx = (C(2, 1) - C(1, 2)) / s; qy = (C(0, 2) - C(2, 0)) / s; qz = (C(1, 0) - C(0, 1)) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2;
                qw = (C(2, 1) - C(1, 2)) / s; qx = 0.25 * s; qy = (C(0, 1) + C(1, 0)) / s; qz = (C(0, 2) + C(2, 0)) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2;
                qw = (C(0, 2) - C(2, 0)) / s; qx = (C(0, 1) + C(1, 0)) / s; qy = 0.25 * s; qz = (C(1, 2) + C(2, 1)) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2;
                qw = (C(1, 0) - C(0, 1)) / s; qx = (C(0, 2) + C(2, 0)) / s; qy = (C(1, 2) + C(2, 1)) / s; qz = 0.25 * s;
            }
            double len = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            return new[] { (float)(qx / len), (float)(qy / len), (float)(qz / len), (float)(qw / len) };
        }

        /// <summary>Unity position of a DoW II point or direction (X mirrored).</summary>
        public static float[] UnityVector(float[] a, int i) => new[] { -a[i * 3], a[i * 3 + 1], a[i * 3 + 2] };

        /// <summary>
        /// Unity UV of stored DoW II uv i: (u, 1 + v_stored). Dow2Dds uploads the DDS rows in file order (top row first),
        /// which Unity puts at v = 0, so the D3D convention (v from the top) is kept and only the stored 0..-1 range is
        /// shifted to 0..1. (Were the image flipped to Unity's bottom-up order, the rule would be (u, -v_stored).)
        /// </summary>
        public static float[] UnityUv(float[] uv, int i) => new[] { uv[i * 2], 1f + uv[i * 2 + 1] };

        /// <summary>Unity triangle list: each triangle (a, b, c) becomes (a, c, b) because X is mirrored.</summary>
        public static int[] UnityTriangles(int[] idx)
        {
            var t = new int[idx.Length];
            for (int i = 0; i + 2 < idx.Length; i += 3) { t[i] = idx[i]; t[i + 1] = idx[i + 2]; t[i + 2] = idx[i + 1]; }
            return t;
        }

        /// <summary>Unity tangent (x, y, z, w) of vertex i: the mirrored stored tangent, with w = sign(dot(cross(N, T), B))
        /// taken in Unity space so the normal map's green follows the game's binormal (mirrored UVs make w vary).</summary>
        public static float[] UnityTangent(Dow2Trim t, int i)
        {
            var T = UnityVector(t.Tangents, i);
            float w = 1f;
            if (t.Normals != null && t.Binormals != null)
            {
                var N = UnityVector(t.Normals, i); var B = UnityVector(t.Binormals, i);
                float cx = N[1] * T[2] - N[2] * T[1], cy = N[2] * T[0] - N[0] * T[2], cz = N[0] * T[1] - N[1] * T[0];
                w = cx * B[0] + cy * B[1] + cz * B[2] < 0 ? -1f : 1f;
            }
            return new[] { T[0], T[1], T[2], w };
        }

        // ------------------------------------------------------------------ Unity builder
        public sealed class BuildOptions
        {
            public string State = "healthy";
            public int Lod = 0;
            public int TextureMax = 1024;
            public bool NormalMaps = true;      // _nrm as _BumpMap when it is DXT1 (see MakeMaterial)
            public bool Rigid = true;           // draw unskinned trims (props, fx) on the root
            public Material Template;           // when set, copied for each material instead of a new Standard-shader one
            public bool Textures = true;        // false: the materials carry only their texture paths (the caller makes its own)
        }

        /// <summary>What Build made: the root, every bone by name, and each Unity material with its source.</summary>
        public sealed class Built
        {
            public GameObject Root;
            public readonly Dictionary<string, Transform> Bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly List<BuiltMaterial> Materials = new List<BuiltMaterial>();
            public readonly List<string> Missing = new List<string>();
            public int Triangles;
        }

        public sealed class BuiltMaterial
        {
            public Dow2Material Source;
            public Material Unity;
            public string Diffuse, Normal, Team, Specular;   // resolved archive paths (null when absent)
            /// <summary>The team-colour mask (_tem: R primary, G secondary, B trim, A badge), loaded on first use (linear).</summary>
            public Texture2D TeamTexture(int max = 1024) => Team == null ? null : Dow2Dds.Load(Team, max, true);
        }

        /// <summary>
        /// Builds a Unity object for a skeleton model (e.g. art/race_ork/troops/boy/boy.model) wearing any number of wargear
        /// models. Bones become Transforms at bind pose under the root (named like the game's bones); bones a wargear piece
        /// needs that the skeleton lacks are added from that piece's own skeleton under their parent (or at their bind pose
        /// on the root when even that lacks them). Each trim becomes a SkinnedMeshRenderer whose bones are its palette and
        /// whose bindposes are the trim's own inverse binds; rigid trims become MeshRenderers on the root. The skeleton
        /// model's own trims are drawn too (vehicles carry their hull there).
        /// The result faces +Z like Risk of Rain 2 characters; turn or scale it only from a parent above the root.
        /// </summary>
        public static Built Build(Dow2Model skeleton, IList<Dow2Model> wargear = null, BuildOptions opt = null)
        {
            opt = opt ?? new BuildOptions();
            var res = new Built { Root = new GameObject("DOW2_" + Path.GetFileNameWithoutExtension(skeleton.Name)) };
            var root = res.Root.transform;
            var dowWorld = new Dictionary<string, Dow2Xform>(StringComparer.Ordinal);   // each bone's model-space bind as the game has it

            Transform MakeBone(Dow2Model src, int i)
            {
                var bn = src.Bones[i];
                if (res.Bones.TryGetValue(bn.Name, out var have)) return have;
                var parent = bn.Parent >= 0 ? MakeBone(src, bn.Parent) : root;
                var go = new GameObject(bn.Name);
                go.transform.SetParent(parent, false);
                SetLocal(go.transform, bn.Local);
                res.Bones[bn.Name] = go.transform;
                // (on the unit's own bones: a choppa's or chainsword's file holds the weapon in another pose than the unit's, and its teeth,
                // corrected by that one, hung in the air beside the blade)
                dowWorld[bn.Name] = bn.Parent >= 0 ? bn.Local.Then(dowWorld[src.Bones[bn.Parent].Name]) : bn.World;
                return go.transform;
            }
            for (int i = 0; i < skeleton.Bones.Count; i++) MakeBone(skeleton, i);

            var models = new List<Dow2Model> { skeleton };
            if (wargear != null) foreach (var w in wargear) if (w != null && w != skeleton) models.Add(w);
            var mats = new Dictionary<string, BuiltMaterial>(StringComparer.Ordinal);
            foreach (var m in models)
            {
                foreach (var t in m.Pieces(opt.State, opt.Lod))
                {
                    if (t.VertexCount == 0 || t.Indices.Length == 0) continue;
                    if (!t.Skinned && !opt.Rigid) continue;
                    BuiltMaterial bm = null;
                    if (m.Materials.TryGetValue(t.Material, out var src))
                    {
                        string key = m.Name + "|" + src.Name;
                        if (!mats.TryGetValue(key, out bm)) { mats[key] = bm = MakeMaterial(src, opt, res.Missing); res.Materials.Add(bm); }
                    }
                    else res.Missing.Add($"{m.Name}: material '{t.Material}' not in the model");

                    var mesh = MakeMesh(t, Path.GetFileNameWithoutExtension(m.Name));
                    var go = new GameObject("mesh_" + Path.GetFileNameWithoutExtension(m.Name) + "_" + Short(t.Material));
                    go.transform.SetParent(root, false);
                    Renderer r;
                    if (t.Skinned)
                    {
                        var bones = new Transform[t.Skin.Count];
                        var bind = new Matrix4x4[t.Skin.Count];
                        for (int k = 0; k < t.Skin.Count; k++)
                        {
                            var sb = t.Skin[k];
                            if (!res.Bones.TryGetValue(sb.Name, out var tr))
                            {
                                if (m.BoneIndex.TryGetValue(sb.Name, out int bi)) tr = MakeBone(m, bi);
                                else
                                {
                                    var bg = new GameObject(sb.Name);   // not in any skeleton: placed at its bind pose
                                    bg.transform.SetParent(root, false);
                                    SetLocal(bg.transform, sb.Bind);
                                    res.Bones[sb.Name] = tr = bg.transform;
                                    dowWorld[sb.Name] = sb.Bind;
                                    res.Missing.Add($"{m.Name}: bone '{sb.Name}' only in the skin palette");
                                }
                            }
                            bones[k] = tr;
                            // the trim's own inverse bind, corrected for what the Transform could not hold: a few bones
                            // (power fist fingers, rubble) have a sheared local matrix, which a Transform squares up. Folding
                            // (Unity bone world)^-1 · (game bone world) in keeps the bind pose exact; it is identity otherwise.
                            var ib = ToMatrix(UnityMatrix(sb.InverseBind));
                            if (dowWorld.TryGetValue(sb.Name, out var gw))
                                ib = (root.worldToLocalMatrix * tr.localToWorldMatrix).inverse * ToMatrix(UnityMatrix(gw)) * ib;
                            bind[k] = ib;
                        }
                        mesh.bindposes = bind;
                        var smr = go.AddComponent<SkinnedMeshRenderer>();
                        smr.sharedMesh = mesh;
                        smr.bones = bones;
                        smr.rootBone = bones.Length > 0 && res.Bones.TryGetValue(skeleton.Bones.Count > 0 ? skeleton.Bones[0].Name : "", out var rb) ? rb : null;
                        // bounds in the root bone's space at bind, grown for reach: skinning skips the mesh only when this is off screen
                        var mb = mesh.bounds;
                        var toRoot = smr.rootBone ? smr.rootBone.worldToLocalMatrix * root.localToWorldMatrix : Matrix4x4.identity;
                        var lb = new Bounds(toRoot.MultiplyPoint3x4(mb.center), Vector3.zero);
                        for (int c = 0; c < 8; c++)
                            lb.Encapsulate(toRoot.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1))));
                        lb.Expand(Mathf.Max(lb.size.x, lb.size.y, lb.size.z) * 0.5f + 0.5f);
                        smr.localBounds = lb;
                        smr.updateWhenOffscreen = false;
                        r = smr;
                    }
                    else
                    {
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        r = go.AddComponent<MeshRenderer>();
                    }
                    r.sharedMaterial = bm?.Unity;
                    res.Renderers.Add(r);
                    res.Triangles += t.Triangles;
                }
            }
            return res;
        }

        static string Short(string material) => material.StartsWith("relic.material.", StringComparison.Ordinal) ? material.Substring(15) : material;

        /// <summary>One trim as a Unity mesh (X mirrored, winding reversed, UVs per <see cref="UnityUv"/>).</summary>
        public static Mesh MakeMesh(Dow2Trim t, string owner = "dow2")
        {
            int n = t.VertexCount;
            var mesh = new Mesh { name = owner + "_" + Short(t.Material ?? ""), indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            var v = new Vector3[n];
            for (int i = 0; i < n; i++) v[i] = new Vector3(-t.Positions[i * 3], t.Positions[i * 3 + 1], t.Positions[i * 3 + 2]);
            mesh.vertices = v;
            if (t.Normals != null)
            {
                var nn = new Vector3[n];
                for (int i = 0; i < n; i++) nn[i] = new Vector3(-t.Normals[i * 3], t.Normals[i * 3 + 1], t.Normals[i * 3 + 2]).normalized;
                mesh.normals = nn;
            }
            if (t.Tangents != null)
            {
                var tg = new Vector4[n];
                for (int i = 0; i < n; i++) { var q = UnityTangent(t, i); var d = new Vector3(q[0], q[1], q[2]).normalized; tg[i] = new Vector4(d.x, d.y, d.z, q[3]); }
                mesh.tangents = tg;
            }
            if (t.Uv0 != null) mesh.uv = Uvs(t.Uv0, n);
            if (t.Uv1 != null) mesh.uv2 = Uvs(t.Uv1, n);
            // t.Colors stays out: some armours carry a colour of (0,0,0,0) on every vertex, which RoR2's shader reads as transparent
            // (Sergeant Avitus was a head, a backpack and a gun)
            if (t.Skinned)
            {
                var bw = new BoneWeight[n];
                var idx = new int[4]; var w = new float[4];
                for (int i = 0; i < n; i++)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        idx[k] = t.BoneIndices[i * 4 + k]; w[k] = t.Weights[i * 4 + k];
                        if (idx[k] >= t.Skin.Count || w[k] <= 0f) { idx[k] = 0; w[k] = 0f; }
                    }
                    // Unity wants the heaviest first
                    for (int a = 1; a < 4; a++)
                        for (int b = a; b > 0 && w[b] > w[b - 1]; b--) { (w[b], w[b - 1]) = (w[b - 1], w[b]); (idx[b], idx[b - 1]) = (idx[b - 1], idx[b]); }
                    float sum = w[0] + w[1] + w[2] + w[3];
                    if (sum <= 0f) { w[0] = 1f; sum = 1f; }
                    bw[i] = new BoneWeight
                    {
                        boneIndex0 = idx[0], weight0 = w[0] / sum, boneIndex1 = idx[1], weight1 = w[1] / sum,
                        boneIndex2 = idx[2], weight2 = w[2] / sum, boneIndex3 = idx[3], weight3 = w[3] / sum,
                    };
                }
                mesh.boneWeights = bw;
            }
            mesh.triangles = UnityTriangles(t.Indices);
            if (t.Normals == null) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector2[] Uvs(float[] uv, int n)
        {
            var a = new Vector2[n];
            for (int i = 0; i < n; i++) a[i] = new Vector2(uv[i * 2], 1f + uv[i * 2 + 1]);
            return a;
        }

        /// <summary>
        /// A simple Unity material for a DoW II material: Standard shader (or a copy of <see cref="BuildOptions.Template"/>)
        /// with the _dif as main texture and, when it is DXT1, the _nrm as normal map. DoW II normal maps are plain RGB
        /// (not DXT5nm); Unity's UnpackNormal reads x from R·A, which is right for DXT1 (A = 1) but wrong for the DXT5
        /// ones whose alpha holds something else, so those are left out. Team colour (_tem) is only recorded.
        /// </summary>
        public static BuiltMaterial MakeMaterial(Dow2Material src, BuildOptions opt, List<string> missing = null)
        {
            var bm = new BuiltMaterial
            {
                Source = src,
                Diffuse = src.ResolveTexture("diffuseTex"),
                Normal = src.ResolveTexture("normalMap"),
                Team = src.ResolveTexture("teamTex"),
                Specular = src.ResolveTexture("specularTex"),
            };
            if (!opt.Textures)
            {
                bm.Unity = opt.Template ? new Material(opt.Template) : null;
                if (bm.Unity) bm.Unity.name = "DOW2_" + Short(src.Name);
                return bm;
            }
            Material m;
            if (opt.Template) m = new Material(opt.Template);
            else
            {
                var sh = Shader.Find("Standard");
                if (sh)
                {
                    m = new Material(sh);
                    m.SetFloat("_Glossiness", 0.25f);
                    m.SetFloat("_Metallic", 0f);
                }
                else if (Sm2Model.Template) { m = new Material(Sm2Model.Template); missing?.Add("Standard shader not available: used the SM2 template"); }
                else { missing?.Add("Standard shader not available"); return bm; }
            }
            m.name = "DOW2_" + Short(src.Name);
            m.color = Color.white;
            try { if (bm.Diffuse != null) m.mainTexture = Dow2Dds.Load(bm.Diffuse, opt.TextureMax, false); else missing?.Add(src.Name + ": no diffuse"); }
            catch (Exception e) { missing?.Add(bm.Diffuse + ": " + e.Message); }
            if (opt.NormalMaps && bm.Normal != null && m.HasProperty("_BumpMap"))
            {
                try
                {
                    var info = Dow2Dds.Probe(Dow2Files.Read(bm.Normal), bm.Normal);
                    if (info.FourCC == "DXT1")
                    {
                        m.SetTexture("_BumpMap", Dow2Dds.Load(bm.Normal, opt.TextureMax, true));
                        m.SetFloat("_BumpScale", 1f);
                        m.EnableKeyword("_NORMALMAP");
                    }
                }
                catch (Exception e) { missing?.Add(bm.Normal + ": " + e.Message); }
            }
            bm.Unity = m;
            return bm;
        }

        /// <summary>Sets a Transform's local position, rotation and scale from a DoW II local transform (X mirrored).</summary>
        public static void SetLocal(Transform t, Dow2Xform x)
        {
            t.localPosition = new Vector3((float)-x.T[0], (float)x.T[1], (float)x.T[2]);
            var q = UnityRotation(x);
            t.localRotation = new Quaternion(q[0], q[1], q[2], q[3]);
            var s = UnityScale(x);
            t.localScale = new Vector3(s[0], s[1], s[2]);
        }

        public static Matrix4x4 ToMatrix(float[] m)
        {
            var r = new Matrix4x4();
            for (int i = 0; i < 16; i++) r[i] = m[i];
            return r;
        }
    }
}
