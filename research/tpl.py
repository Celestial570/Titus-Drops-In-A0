# Prototype reader for Space Marine 2 .tpl models (own implementation; format notes from
# modding field notes and reading LibSaber as reference). Reads from the paks in memory.
import struct, sys, os
sys.path.insert(0, os.path.dirname(__file__))
import sm2

class R:
    def __init__(s, b, p=0): s.b = b; s.p = p
    def u8(s): v = s.b[s.p]; s.p += 1; return v
    def u16(s): v = struct.unpack_from('<H', s.b, s.p)[0]; s.p += 2; return v
    def i16(s): v = struct.unpack_from('<h', s.b, s.p)[0]; s.p += 2; return v
    def u32(s): v = struct.unpack_from('<I', s.b, s.p)[0]; s.p += 4; return v
    def i32(s): v = struct.unpack_from('<i', s.b, s.p)[0]; s.p += 4; return v
    def f32(s): v = struct.unpack_from('<f', s.b, s.p)[0]; s.p += 4; return v
    def u64(s): v = struct.unpack_from('<Q', s.b, s.p)[0]; s.p += 8; return v
    def raw(s, n): v = s.b[s.p:s.p+n]; s.p += n; return v
    def s32(s): n = s.u32(); return s.raw(n).decode('latin1')
    def s16(s): n = s.u16(); return s.raw(n).decode('latin1')
    def mat(s): v = struct.unpack_from('<16f', s.b, s.p); s.p += 64; return v
    def vec3(s): v = struct.unpack_from('<3f', s.b, s.p); s.p += 12; return v
    def bitset32(s):
        n = s.u32(); nb = (n + 7) // 8; d = s.raw(nb); return n, int.from_bytes(d, 'little')
    def bitset16(s):
        n = s.u16(); nb = (n + 7) // 8; d = s.raw(nb); return n, int.from_bytes(d, 'little')

def bit(v, i): return (v >> i) & 1

class Tpl: pass

def parse(b, verbose=False):
    r = R(b); t = Tpl()
    assert r.raw(4) == b'1SER'
    r.raw(4); r.u64(); r.u64(); r.u64(); r.i32(); r.raw(16); r.i32()
    nstr = r.i32(); r.i32()
    for _ in range(nstr):
        r.u16(); r.u8(); r.u8(); r.u64(); r.u64(); r.s32()
    assert r.raw(4) == b'TPL1', hex(r.p)
    _, flags = r.bitset32()
    t.flags = flags
    if bit(flags, 0): t.name = r.s32()
    if bit(flags, 1): t.nameClass = r.s32()
    if bit(flags, 2): r.bitset16()
    if bit(flags, 3): t.affixes = r.s32()
    if bit(flags, 4): t.ps = r.s32()
    t.invBind = None
    if bit(flags, 5):
        nb = r.u32(); r.u16(); r.u8()
        t.nBones = nb
        while True:
            sid = r.u16(); end = r.u32()
            if sid == 0xFFFF: break
            if sid == 0: t.invBind = [r.mat() for _ in range(nb)]
            elif sid == 1:
                c = r.u32(); t.lodBones = [r.u16() for _ in range(c)]
            r.p = end
    if bit(flags, 6):
        j=b.find(b'OGM1', r.p); r.p=j; parse_ogm(r,t,verbose); return t
    if bit(flags, 8): t.bbox = (r.vec3(), r.vec3())
    if bit(flags, 9):
        c = r.i32(); pc = r.i32()
        ids = idx = last = None
        if r.u8(): ids = [r.i16() for _ in range(c)]
        if r.u8(): idx = [r.u8() for _ in range(c)]
        if r.u8(): last = [r.u8() for _ in range(c)]
        t.lodDef = list(zip(ids or [], idx or [], last or []))
    if bit(flags, 10):
        c = r.u32(); r.u16(); end = r.u32()
        t.texList = [r.s16() for _ in range(c)]
        assert r.u16() == 0xFFFF; r.u32()
    if bit(flags, 11): parse_ogm(r, t, verbose)
    return t

def parse_ogm(r, t, verbose):
    assert r.raw(4) == b'OGM1', hex(r.p)
    u = r.u32(); nvars = u & 0xFFFF; ver = r.u16()
    pf = r.u8() if nvars <= 8 else r.u16()
    if verbose: print('OGM vars', nvars, 'ver', ver, 'flags', bin(pf), hex(r.p))
    objs = []
    if bit(pf, 0):
        n = r.i16(); r.u16(); pc = r.u16(); r.u16()
        objs = [dict() for _ in range(n)]
        if verbose: print('objects', n, 'props', pc)
        def each(key, fn):
            if r.u8():
                for o in objs: o[key] = fn()
        if pc > 0: each('id', r.i16)
        if pc > 1: each('name', r.s32)
        if pc > 2:
            if r.u8():
                for o in objs: o['state'] = r.bitset16()[1]
        if pc > 3: each('parent', r.i16)
        if pc > 4: each('next', r.i16)
        if pc > 5: each('prev', r.i16)
        if pc > 6: each('child', r.i16)
        if pc > 7: each('animNmb', r.i16)
        if pc > 8: each('affixes', r.s32)
        if pc > 9: each('mLT', r.mat)
        if pc > 10: each('mModel', r.mat)
        if pc > 11:
            if r.u8():
                nb = (len(objs) + 7) // 8
                fl = int.from_bytes(r.raw(nb), 'little')
                for i, o in enumerate(objs):
                    if not bit(fl, i): continue
                    r.i32(); gf = r.u8(); g = {}
                    if gf & 1: g['split'] = r.u32()
                    if gf & 2: g['nsplit'] = r.u32()
                    if gf & 4: g['bbox'] = (r.vec3(), r.vec3())
                    if gf & 8: r.raw(60)
                    o['geom'] = g
        if pc > 12: each('sourceId', r.s32)
        if pc > 13:
            if r.u8():
                for o in objs: r.raw(60)
        if pc > 14: each('roName', r.s16)
        if pc > 15:
            if r.u8(): raise NotImplementedError('roAffixes')
        if pc > 16: each('roObjName', r.s32)
        if pc > 17: each('affixes2', r.s32)
    t.objs = objs
    if bit(pf, 1):
        c = r.i32()
        if r.u8():
            for _ in range(c): r.i16(); r.u64(); r.i32(); r.i16()
    if bit(pf, 2):
        c = r.i32()
        if r.u8():
            for _ in range(c):
                oid = r.i32(); objs[oid]['ps'] = r.s32()
    if bit(pf, 3):
        c = r.u32(); pc = r.u32(); roots = [dict() for _ in range(c)]
        if pc > 0 and r.u8():
            for x in roots: x['objIds'] = [r.u32() for _ in range(r.i32())]
        if pc > 1 and r.u8():
            for x in roots: x['maxLod'] = [r.u32() for _ in range(r.i32())]
        if pc > 2 and r.u8():
            for x in roots: x['dists'] = read_lod_dists(r)
        if pc > 3 and r.u8():
            for x in roots: x['bbox'] = (r.vec3(), r.vec3())
        if pc > 4 and r.u8():
            for x in roots: r.f32()
        if pc > 5 and r.u8():
            for x in roots: r.u8()
        t.lodRoots = roots
    t.vbmap = None
    if bit(pf, 4):
        r.i32(); f = r.u8(); m = {}
        if f & 1:
            c = r.i32(); pc = r.i32(); s2v = [[0, 0] for _ in range(c)]
            if pc > 0 and r.u8():
                for x in s2v: x[0] = r.i32()
            if pc > 1 and r.u8():
                for x in s2v: x[1] = r.i32()
            m['s2v'] = s2v
            c = r.i32(); pc = r.i32(); info = [dict() for _ in range(c)]
            if pc > 0 and r.u8():
                for x in info: x['size'] = r.i32()
            if pc > 1 and r.u8():
                for x in info: r.i32()
            if pc > 2 and r.u8(): raise NotImplementedError('old flags')
            if pc > 3 and r.u8():
                for x in info:
                    if r.u8(): x['flags'] = r.u16()
            m['info'] = info
        t.vbmap = m
    if bit(pf, 5):
        c = r.i32()
        if r.u8(): t.namedNames = [r.s32() for _ in range(c)]
    if bit(pf, 6):
        c = r.i32(); t.namedIds = [r.u16() for _ in range(c)]
    t.mLT = t.mModel = None
    if bit(pf, 7):
        c = r.i32(); t.mLT = [r.mat() for _ in range(c)]
    if bit(pf, 8):
        c = r.i32(); t.mModel = [r.mat() for _ in range(c)]
    t.splitRanges = None
    if bit(pf, 9):
        c = r.i32(); pc = r.i32(); sr = [[0, 0] for _ in range(c)]
        if pc > 0 and r.u8():
            for x in sr: x[0] = r.i16()
        if pc > 1 and r.u8():
            for x in sr: x[1] = r.i16()
        t.splitRanges = sr
    if verbose: print('data at', hex(r.p))
    parse_data(r, t, verbose)

def read_lod_dists(r):
    c = r.i32(); pc = r.i32(); out = [dict() for _ in range(c)]
    # objLOD_DIST: unknown property layout; assume (f32 dist?) guarded by flags
    for k in range(pc):
        if r.u8():
            for x in out: x[k] = r.f32()
    return out

def parse_data(r, t, verbose):
    t.streams = []; t.geoms = []; t.splits = []
    while True:
        sid = r.u16(); end = r.u32()
        if verbose: print(' chunk', sid, hex(r.p), '->', hex(end))
        if sid == 0xFFFF: break
        if sid == 0:
            t.root = r.i16(); t.nObj = r.i32(); t.nStream = r.i32(); t.nGeom = r.i32(); t.nSplit = r.i32()
            if verbose: print('  info root', t.root, 'obj', t.nObj, 'streams', t.nStream, 'geoms', t.nGeom, 'splits', t.nSplit)
        elif sid == 2: parse_streams(r, t, end, verbose)
        elif sid == 3: parse_geoms(r, t, end, verbose)
        elif sid == 4: parse_splits(r, t, end, verbose)
        r.p = end

def subchunks(r, end):
    while r.p < end:
        sid = r.u16(); send = r.u32()
        yield sid, send
        r.p = send

def parse_streams(r, t, end, verbose):
    t.streams = [dict() for _ in range(t.nStream)]
    for sid, send in subchunks(r, end):
        if sid == 0:
            for s in t.streams: s['fvf'] = r.bitset16()[1]
        elif sid == 1:
            for s in t.streams: s['stride'] = r.u16()
        elif sid == 2:
            for s in t.streams: s['size'] = r.u32()
        elif verbose: print('  stream sub', sid)
    off = 0
    for s in t.streams: s['off'] = off; off += s['size']

def parse_geoms(r, t, end, verbose):
    t.geoms = [dict() for _ in range(t.nGeom)]
    for sid, send in subchunks(r, end):
        if sid == 0:
            for g in t.geoms: g['flags'] = r.bitset16()[1]
        elif sid == 2:
            for g in t.geoms:
                n = r.u8(); g['refs'] = [(r.i32(), r.i32()) for _ in range(n)]
        elif verbose: print('  geom sub', sid)

def skip_uvdens(r, flags):
    for i in range(32):
        if flags & 1: r.f32(); r.f32()
        flags = ((flags << 1) | (flags >> 31)) & 0xFFFFFFFF

def parse_splits(r, t, end, verbose):
    sp = t.splits = [dict() for _ in range(t.nSplit)]
    for sid, send in subchunks(r, end):
        if sid == 0:
            el = (send - r.p) // max(1, len(sp))
            for s in sp:
                s['v0'] = r.u16(); s['nv'] = r.u16(); s['f0'] = r.u16(); s['nf'] = r.u16()
                s['node'] = r.i16(); s['compound'] = r.i16()
                if el > 12:
                    m = r.u32(); skip_uvdens(r, m)
        elif sid == 1:
            for s in sp: s['geom'] = r.i32()
        elif sid == 3:
            for s in sp:
                if t.geoms[s['geom']]['flags'] & HAS_BONEIDS:
                    n = r.u8(); s['bones'] = [r.i16() for _ in range(n)]
        elif sid == 4:
            for s in sp:
                if t.geoms[s['geom']]['flags'] & HAS_UVSCALE:
                    n = r.u8(); s['uvscale'] = {r.u8(): r.i16() for _ in range(n)}
        elif sid == 5:
            for s in sp:
                if t.geoms[s['geom']]['flags'] & HAS_XFORM:
                    s['pos'] = [r.i16() for _ in range(3)]; s['scale'] = [r.i16() for _ in range(3)]
        elif sid == 8:
            for s in sp:
                s['owner'] = r.u16(); s['mtl'] = read_dyn_dict(r, top=True)
        elif verbose: print('  split sub', sid, hex(r.p), hex(send))
        if r.p != send and verbose and sid in (0, 1, 3, 4, 5, 8):
            print('  !! split sub', sid, 'ended at', hex(r.p), 'expected', hex(send))

def read_dyn_val(r, ty):
    if ty == 1: return r.i32()
    if ty == 2: return r.f32()
    if ty == 3: return bool(r.u8())
    if ty == 4: return r.s32()
    if ty == 6:
        n = r.u32(); return [read_dyn_val(r, r.u32()) for _ in range(n)]
    if ty == 7: return read_dyn_dict(r)
    raise ValueError('dyn type %d at %x' % (ty, r.p))

def read_dyn_dict(r, top=False):
    n = r.u32(); d = {}
    for _ in range(n):
        k = r.s32(); ty = r.u32(); d[k] = read_dyn_val(r, ty)
    return d

# geom flag bits (GeometryMeshFlags in LibSaber) - filled in after inspection
HAS_BONEIDS = 1 << 9; HAS_UVSCALE = 1 << 30; HAS_XFORM = 1 << 3

if __name__ == '__main__':
    name = sys.argv[1]
    b = sm2.read(f'tpl/{name}.tpl/{name}.tpl')
    t = parse(b, verbose=True)
