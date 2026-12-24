"""Dawn of War II .model decoder (Relic Chunky v3, FOLDMODL). Read-only research tool; see FORMAT-model.md.

All layouts below were worked out from the game's own files and checked over every .model in gameart.sga,
the 200..240 expansion archives, the *_DELTA patches and the environment/default archives (2026-12-17).

Coordinate system: Y up, +Z forward (toes point +Z), the character's LEFT side is -X ('bip01 l thigh' sits at x<0).
Matrices are 3x3 rotation stored as 3 rows + a translation; points are ROW vectors:  p_parent = p_local @ R + T.

API:
    m = Model(bytes)                     # or load(archive, path)
    m.bones          [Bone(name, parent, rot 3x3, pos 3)]   local transforms (parent space)
    m.world()        list of (R, T) bind-pose world transforms (row-vector convention)
    m.trims          [Trim] every FOLDTRIM, with .state / .lod / .group path, decoded vertices/indices/skin
    m.materials      {name: Material(shader, vars{name: (type, value)})}
    m.markers        [Marker(name, bone, rot, pos, props)]
Usage: py model.py <archive> <path> [info|skel|verify]
       py model.py sweep            decode every .model in the art archives, report counts/failures
"""
import struct, sys, os
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import chunky

# ---------------------------------------------------------------- small readers
class R:
    def __init__(self, d, o=0): self.d = d; self.o = o
    def u32(self): v = struct.unpack_from('<I', self.d, self.o)[0]; self.o += 4; return v
    def i32(self): v = struct.unpack_from('<i', self.d, self.o)[0]; self.o += 4; return v
    def u8(self): v = self.d[self.o]; self.o += 1; return v
    def f(self, n): v = struct.unpack_from('<%df' % n, self.d, self.o); self.o += 4 * n; return v
    def raw(self, n): v = self.d[self.o:self.o + n]; self.o += n; return v
    def str(self):  # u32 length + bytes (no terminator counted; some strings carry a trailing \0 inside the length)
        n = self.u32(); s = self.d[self.o:self.o + n]; self.o += n
        return s.split(b'\0')[0].decode('latin1')
    def left(self): return len(self.d) - self.o

# ---------------------------------------------------------------- vertex declaration
# element = (semantic, stream?/version, format). Middle value is 4 in current files, 3 in a few old environment props.
# 4/5 were checked against UV derivatives over 249 trims: 5 follows +dP/du (tangent), 4 follows -dP/dv_stored (binormal)
SEMANTIC = {0: 'position', 1: 'blendindices', 2: 'blendweight', 3: 'normal', 4: 'binormal', 5: 'tangent',
            6: 'color', 8: 'uv0', 9: 'uv1'}
# format -> (byte size, kind)
FORMAT = {2: (4, 'd3dcolor'),   # 4 x u8 stored B,G,R,A (D3DCOLOR): x = byte2, y = byte1, z = byte0, w = byte3
          3: (8, 'float2'),
          4: (12, 'float3'),
          14: (4, 'ubyte4')}    # 4 x u8, no swizzle

def _d3dcolor(a):  # (n,4) u8 -> (n,4) floats 0..1 in x,y,z,w order
    return a[:, [2, 1, 0, 3]].astype(np.float32) / 255.0


class Trim:
    """One FOLDTRIM: a vertex buffer + triangle list with one material and its skin bone palette."""
    def __init__(self, d, name=''):
        r = R(d); self.name = name
        n = r.u32()
        self.decl = [struct.unpack_from('<3I', d, r.o + 12 * i) for i in range(n)]; r.o += 12 * n
        self.vcount = r.u32(); self.stride = r.u32()
        off = 0; self.layout = []
        for sem, mid, fmt in self.decl:
            size, kind = FORMAT[fmt]
            self.layout.append((SEMANTIC.get(sem, 'sem%d' % sem), kind, off)); off += size
        assert off == self.stride, (self.decl, self.stride)
        vb = np.frombuffer(d, np.uint8, self.vcount * self.stride, r.o).reshape(self.vcount, self.stride); r.o += self.vcount * self.stride
        self.attr = {}
        for sem, kind, o in self.layout:
            col = np.ascontiguousarray(vb[:, o:o + FORMAT_SIZE[kind]])
            if kind == 'float3': v = col.view(np.float32).reshape(-1, 3)
            elif kind == 'float2': v = col.view(np.float32).reshape(-1, 2)
            elif kind == 'ubyte4': v = col.copy()
            else:
                v = _d3dcolor(col)
                if sem in ('normal', 'tangent', 'binormal'): v = v[:, :3] * (255.0 / 127.5) - 1.0
            self.attr[sem] = v
        # index buffer: u32 flag (1 in current files, 0 in old ones), u32 total, then (u32 primType=3, u32 count) runs
        self.iflag = r.u32(); total = r.u32(); self.runs = []; got = 0; idx = []
        while got < total:
            pt = r.u32(); cnt = r.u32(); assert pt == 3, pt
            idx.append(np.frombuffer(d, np.uint16, cnt, r.o)); r.o += 2 * cnt; got += cnt; self.runs.append((pt, cnt))
        assert got == total
        self.indices = np.concatenate(idx) if idx else np.zeros(0, np.uint16)
        assert len(self.indices) % 3 == 0 and (len(self.indices) == 0 or self.indices.max() < self.vcount)
        self.material = r.str()
        # skin palette: u32 count, then count x { 24 floats: bind world (3x3 rows + T), inverse bind (3x3 rows + T); string bone }
        sc = r.u32(); self.skin = []
        for _ in range(sc):
            f = np.array(r.f(24), np.float32)
            bind = (f[0:9].reshape(3, 3), f[9:12]); inv = (f[12:21].reshape(3, 3), f[21:24])
            self.skin.append((r.str(), bind, inv))
        self.tail = r.raw(r.left())   # always 8 zero bytes
        self.bvols = []

    # convenience
    @property
    def pos(self): return self.attr['position']
    def uv(self, k=0):
        a = self.attr.get('uv%d' % k)
        # stored v runs 0..-1. Verified (banshee mask eyes, marine team-mask regions, tangent frame):
        #   image row from TOP (D3D/DDS order) = 1 + v_stored;  bottom-up (OpenGL/Unity) v = -v_stored
        return None if a is None else np.stack([a[:, 0], -a[:, 1]], 1)
    def bone_weights(self):
        """(n,4) palette indices and (n,4) weights (sum 1). Rigid meshes (no blend data) -> palette 0, weight 1."""
        if 'blendindices' in self.attr:
            w = self.attr['blendweight']   # already swizzled to x,y,z,w; x pairs with index byte 0
            return self.attr['blendindices'].astype(int), w
        n = self.vcount
        return np.zeros((n, 4), int), np.tile(np.array([1, 0, 0, 0], np.float32), (n, 1))

FORMAT_SIZE = {k: s for s, k in FORMAT.values()}


def bvol(d):
    """DATABVOL v2 (61 bytes): u8 flag(1), float3 center, float3 half-extents, float 3x3 rotation (rows). Model space."""
    r = R(d); fl = r.u8(); c = np.array(r.f(3)); e = np.array(r.f(3)); rot = np.array(r.f(9)).reshape(3, 3)
    return fl, c, e, rot


class Bone:
    __slots__ = ('name', 'parent', 'rot', 'pos', 'extra')
    def __init__(self, name, d):
        # DATABONE v7, 64 bytes: i32 parent, i32 -1, float rot[3][3] (rows), float pos[3], u32 0, u32 0
        self.name = name
        self.parent, self.extra = struct.unpack_from('<ii', d, 0)
        self.rot = np.array(struct.unpack_from('<9f', d, 8), np.float64).reshape(3, 3)
        self.pos = np.array(struct.unpack_from('<3f', d, 44), np.float64)
        assert d[56:64] == b'\0' * 8 and self.extra == -1


class Material:
    """FOLDMTRL (name = 'relic.material.<x>'): DATAINFO = shader name string; DATA '\\0VAR' rows:
       str name, u32 type, u32 size, size bytes of value."""
    VTYPE = {0: 'int', 1: 'float', 3: 'float2', 4: 'float3', 5: 'float4', 8: 'matrix4', 9: 'texture', 10: 'bool'}
    def __init__(self, name, kids, b):
        self.name = name; self.shader = None; self.vars = {}
        for c in kids:
            d = b[c['off']:c['off'] + c['size']]
            if c['id'] == 'INFO': self.shader = R(d).str()
            elif c['id'] == '\0VAR':
                r = R(d); nm = r.str(); ty = r.u32(); sz = r.u32(); raw = r.raw(sz); assert r.left() == 0
                if ty == 9: v = raw.split(b'\0')[0].decode('latin1')
                elif ty == 10: v = bool(raw[0]); assert sz == 1
                elif ty == 1: v = struct.unpack('<f', raw)[0]
                elif ty == 0: v = struct.unpack('<i', raw)[0]
                elif ty in (3, 4, 5, 8): v = struct.unpack('<%df' % (sz // 4), raw); assert sz == {3: 8, 4: 12, 5: 16, 8: 64}[ty]
                else: raise ValueError('material var type %d' % ty)
                self.vars[nm] = (ty, v)
    def textures(self):
        """{var: archive path} for texture vars, 'art\\x\\y_dif' -> 'art/x/y_dif.dds' (lower case)."""
        return {k: v.replace('\\', '/').lower() + '.dds' for k, (t, v) in self.vars.items() if t == 9 and v}


class Marker:
    __slots__ = ('name', 'bone', 'rot', 'pos', 'props')


def markers(d):
    """DATAMRKS v1: u32 count; count x { str name, str bone, float rot[3][3], float pos[3], u32 nprops,
       nprops x { str key, u32 type, value } }   type 11 = string value (u32 len + bytes)."""
    r = R(d); out = []
    for _ in range(r.u32()):
        m = Marker(); m.name = r.str(); m.bone = r.str()
        f = r.f(12); m.rot = np.array(f[:9]).reshape(3, 3); m.pos = np.array(f[9:])
        m.props = {}
        for _ in range(r.u32()):
            k = r.str(); ty = r.u32()
            if ty == 11: m.props[k] = r.str()
            else: raise ValueError('marker prop type %d' % ty)
        out.append(m)
    assert r.left() == 0
    return out


class Model:
    def __init__(self, b, name=''):
        self.b = b; self.tree = chunky.parse(b); self.name = name
        root = self.tree[0]; assert root['id'] == 'MODL'
        self.bones = []; self.materials = {}; self.trims = []; self.markers = []
        self.mesh_states = {}; self.texsets = {}; self.nodes = []
        for c in root['kids']:
            if c['id'] == 'SKEL':
                info = None
                for k in c['kids']:
                    d = self._b(k)
                    if k['id'] == 'INFO': info = struct.unpack('<I', d)[0]
                    elif k['id'] == 'BONE': self.bones.append(Bone(k['name'], d))
                assert info == len(self.bones), (info, len(self.bones))
            elif c['id'] == 'MTRL': self.materials[c['name']] = Material(c['name'], c['kids'], b)
            elif c['id'] == 'MRKS': self.markers = markers(self._b(c))
            elif c['id'] == 'MESH': self._mesh(c, [])
            elif c['id'] == 'TSET':   # texture set: folder name = texture path, DATADATA v3 = str source path + u32 0
                for k in c['kids']: self.texsets[c['name']] = R(self._b(k)).str()
            elif c['id'] == 'MSBP':   # mesh-state blueprint: MSD v2 = str state, u32 n, n x str visible mesh group
                for k in c['kids']:
                    if k['id'] == 'MSD ' and k['ver'] == 2:
                        r = R(self._b(k)); st = r.str(); self.mesh_states[st] = [r.str() for _ in range(r.u32())]
        for t in self.trims: assert t.material in self.materials or not self.materials or t.material == '', t.material

    def _b(self, c): return self.b[c['off']:c['off'] + c['size']]

    def _mesh(self, c, path):
        """FOLDMESH tree: MESH > MGRP > MESH '<state>' > IMDG > MESH '<state>:lod<n>' > IMOD > MESH '<piece>' > TRIM.
        Also seen: MESH > IMOD v1 directly (no IMDG). Every FOLDTRIM is collected with its folder-name path."""
        for k in c.get('kids', []):
            if k['id'] == 'TRIM':
                tr = None
                for kk in k['kids']:
                    if kk['id'] == 'DATA': tr = Trim(self._b(kk), k['name'])
                    elif kk['id'] == 'BVOL': tr.bvols.append(bvol(self._b(kk)))
                tr.path = path + [k['name']]
                names = [p for p in path if p]
                tr.state = next((p for p in names if ':' not in p and not p.startswith('merged')), '')
                lod = next((p for p in names if ':lod' in p), '')
                tr.lod = int(lod.split(':lod')[1]) if lod else 0
                self.trims.append(tr)
            elif k['id'] == 'DATA' and c['id'] == 'IMOD':   # DATADATA v9 in FOLDIMOD v4: u32 lod index
                lodi = struct.unpack('<I', self._b(k))[0]
                assert c['name'].endswith(':lod%d' % lodi), (c['name'], lodi)
            elif k['id'] == 'NODE':
                r = R(self._b(k)); self.nodes.append((r.str(), r.str()))
            elif k['type'] == 'FOLD':
                self._mesh(k, path + [k['name']])

    def bone_index(self):
        return {b.name: i for i, b in enumerate(self.bones)}

    def world(self):
        W = []
        for bn in self.bones:
            if bn.parent < 0: W.append((bn.rot.copy(), bn.pos.copy()))
            else:
                pr, pt = W[bn.parent]; W.append((bn.rot @ pr, bn.pos @ pr + pt))
        return W


def skin_to_world(trim, model_world=None):
    """Bind-pose check: v' = sum_i w_i * ((v @ invR_i + invT_i) @ R_i + T_i) using bone i's world matrix
       (from model_world {name: (R,T)} if given, else the trim's own bind matrices). Returns (n,3)."""
    idx, w = trim.bone_weights(); v = trim.pos.astype(np.float64); out = np.zeros_like(v)
    for k in range(4):
        for j, (nm, bind, inv) in enumerate(trim.skin):
            m = (idx[:, k] == j) & (w[:, k] > 0)
            if not m.any(): continue
            R_, T_ = model_world[nm] if model_world and nm in model_world else bind
            loc = v[m] @ inv[0] + inv[1]
            out[m] += w[m, k:k + 1] * (loc @ R_ + T_)
    return out


ART = ['gameart', '200_data', '210_data', '220_data', '230_data', '240_data', 'GameArt_DELTA',
       'gameartenvironment', 'GameArtEnvironment_DELTA', 'gamedefault', 'GameDefault_DELTA']

_arch = {}
def load(archive, path):
    from sga import Sga
    if archive not in _arch: _arch[archive] = Sga(archive)
    return Model(_arch[archive].read(path), path)


def sweep(archives=ART):
    import collections, traceback
    from sga import Sga
    tot = collections.Counter(); fails = []
    for an in archives:
        a = Sga(an); ok = bad = 0
        for p in sorted(a.entries):
            if not p.lower().endswith('.model'): continue
            try:
                m = Model(a.read(p), p)
                tot['trims'] += len(m.trims); tot['verts'] += sum(t.vcount for t in m.trims)
                tot['skinned_trims'] += sum(1 for t in m.trims if 'blendindices' in t.attr)
                tot['tris'] += sum(len(t.indices) // 3 for t in m.trims); tot['bones'] += len(m.bones)
                ok += 1
            except Exception as e:
                bad += 1; fails.append((an, p, repr(e)[:160]))
        print(f'{an:28s} decoded {ok:4d}  failed {bad}')
        tot['ok'] += ok; tot['bad'] += bad
    print(dict(tot))
    for f in fails[:20]: print('FAIL', *f)
    return fails


if __name__ == '__main__':
    if sys.argv[1] == 'sweep': sweep(); sys.exit()
    m = load(sys.argv[1], sys.argv[2]); cmd = sys.argv[3] if len(sys.argv) > 3 else 'info'
    if cmd == 'info':
        print(m.name, len(m.bones), 'bones', len(m.markers), 'markers', 'materials', {k: v.shader for k, v in m.materials.items()})
        for t in m.trims:
            print(f'  [{t.state}:lod{t.lod}] {t.name[:60]} v={t.vcount} stride={t.stride} tris={len(t.indices)//3} '
                  f'attrs={[s for s, _, _ in t.layout]} mat={t.material} skin={len(t.skin)} bvol={len(t.bvols)}')
        for k, v in m.mesh_states.items(): print('  state', k, v)
    elif cmd == 'skel':
        for b, (R_, T) in zip(m.bones, m.world()): print(f'{b.name:24s} {b.parent:3d}', np.round(T, 3))
