"""Dawn of War II Havok animation reader (Havok-4.5.1-r1 packfiles, 32-bit little endian). See FORMAT-havok.md.

Usage:
  py havok.py classes <file.hkx>              list the embedded hkClass reflection (__types__)
  py havok.py objects <file.hkx>              list objects in __data__
  py havok.py hkanim <file.hkanim>            list the clips in a Relic .hkanim bundle
  py havok.py clip <file.hkx|file.hkanim> [clipName]   decode and summarise one animation
"""
import struct, sys, os

MAGIC = b'\x57\xe0\xe0\x57\x10\xc0\xc0\x10'

# hkClassMember::Type (Havok 4.5)
T_VOID, T_BOOL, T_CHAR, T_INT8, T_UINT8, T_INT16, T_UINT16, T_INT32, T_UINT32, T_INT64, T_UINT64, T_REAL, \
    T_VECTOR4, T_QUATERNION, T_MATRIX3, T_ROTATION, T_QSTRANSFORM, T_MATRIX4, T_TRANSFORM, T_ZERO, T_POINTER, \
    T_FUNCTIONPOINTER, T_ARRAY, T_INPLACEARRAY, T_ENUM, T_STRUCT, T_SIMPLEARRAY, T_HOMOGENEOUSARRAY, T_VARIANT, \
    T_CSTRING, T_ULONG, T_FLAGS = range(32)
TYPE_NAMES = ['void', 'bool', 'char', 'int8', 'uint8', 'int16', 'uint16', 'int32', 'uint32', 'int64', 'uint64', 'real',
              'vector4', 'quaternion', 'matrix3', 'rotation', 'qstransform', 'matrix4', 'transform', 'zero', 'pointer',
              'funcptr', 'array', 'inplacearray', 'enum', 'struct', 'simplearray', 'homogeneousarray', 'variant',
              'cstring', 'ulong', 'flags']


class Section:
    def __init__(self, name, data, loc, glo, virt):
        self.name, self.data, self.loc, self.glo, self.virt = name, data, loc, glo, virt


class Packfile:
    """Header (64 bytes): u32 magic0 0x57E0E057, u32 magic1 0x10C0C010, i32 userTag (0), i32 fileVersion (4),
    u8 layout[4] = (pointerSize 4, littleEndian 1, reusePadding 0, emptyBaseClass 1), i32 numSections (3),
    i32 contentsSectionIndex, i32 contentsSectionOffset, i32 contentsClassNameSectionIndex,
    i32 contentsClassNameSectionOffset, char contentsVersion[16] ('Havok-4.5.1-r1'), i32 flags/pad.
    Then numSections x 48-byte section headers: char name[19], u8 0xFF, u32 absoluteDataStart, then six offsets
    relative to absoluteDataStart: localFixups, globalFixups, virtualFixups, exports, imports, end."""

    def __init__(self, b, off=0):
        assert b[off:off + 8] == MAGIC, b[off:off + 8]
        h = struct.unpack_from('<4i4B5i', b, off)
        self.userTag, self.fileVersion = h[2], h[3]
        self.layout = h[4:8]
        assert self.layout[0] == 4 and self.layout[1] == 1, self.layout
        nsec = h[8]
        self.contents = (h[9], h[10]); self.contentsClassName = (h[11], h[12])
        self.version = b[off + 40:off + 56].split(b'\0')[0].decode('latin1')
        self.sections = []
        for i in range(nsec):
            o = off + 64 + 48 * i
            name = b[o:o + 19].split(b'\0')[0].decode('latin1')
            st, lf, gf, vf, ex, im, end = struct.unpack_from('<7I', b, o + 20)
            s = b[off + st:off + st + end]
            loc = {}
            for p in range(lf, gf - 7, 8):
                a, t = struct.unpack_from('<2I', s, p)
                if a != 0xFFFFFFFF: loc[a] = t
            glo = {}
            for p in range(gf, vf - 11, 12):
                a, sec, t = struct.unpack_from('<3I', s, p)
                if a != 0xFFFFFFFF: glo[a] = (sec, t)
            virt = []
            for p in range(vf, ex - 11, 12):
                a, sec, t = struct.unpack_from('<3I', s, p)
                if a != 0xFFFFFFFF: virt.append((a, sec, t))
            self.sections.append(Section(name, s[:lf], loc, glo, virt))
        self.secByName = {s.name: i for i, s in enumerate(self.sections)}
        # objects: (sectionIndex, offset) -> class name
        self.objects = {}
        for si, s in enumerate(self.sections):
            for a, csec, coff in s.virt:
                self.objects[(si, a)] = self.cstr(csec, coff)
        self._classes = None

    # --- raw access -------------------------------------------------------------------------------------------
    def cstr(self, si, off):
        d = self.sections[si].data
        return d[off:d.index(b'\0', off)].decode('latin1')

    def ptr(self, si, off):
        """Pointer stored at (si, off) -> (section, offset) or None (null)."""
        s = self.sections[si]
        if off in s.loc: return (si, s.loc[off])
        if off in s.glo: return s.glo[off]
        return None

    def u(self, fmt, si, off):
        return struct.unpack_from('<' + fmt, self.sections[si].data, off)

    def array(self, si, off):
        """hkArray: ptr, i32 size, i32 capacityAndFlags (12 bytes). Returns (target or None, size)."""
        return self.ptr(si, off), self.u('i', si, off + 4)[0]

    def find(self, cls):
        return [k for k, v in sorted(self.objects.items()) if v == cls]

    def root_variants(self):
        """hkRootLevelContainer: hkArray<NamedVariant> (NamedVariant = cstring name, cstring className, hkVariant
        {void* object, hkClass* class}) = 16 bytes."""
        si, o = self.contents
        p, n = self.array(si, o)
        out = []
        for i in range(n):
            e = p[1] + 16 * i
            name = self.cstr(*self.ptr(p[0], e)); cn = self.cstr(*self.ptr(p[0], e + 4))
            out.append((name, cn, self.ptr(p[0], e + 8)))
        return out

    # --- embedded reflection --------------------------------------------------------------------------------------
    def classes(self):
        """hkClass (48 bytes): cstring name, hkClass* parent, i32 objectSize, i32 numImplementedInterfaces,
        hkClassEnum* enums, i32 numEnums, hkClassMember* members, i32 numMembers, void* defaults,
        hkCustomAttributes* attributes, u32 flags, i32 describedVersion.
        hkClassMember (20 bytes): cstring name, hkClass* class, hkClassEnum* enum, u8 type, u8 subtype,
        i16 cArraySize, u16 flags, u16 offset."""
        if self._classes is not None: return self._classes
        out = {}
        for (si, o), cn in self.objects.items():
            if cn != 'hkClass': continue
            name = self.cstr(*self.ptr(si, o))
            par = self.ptr(si, o + 4)
            size, = self.u('i', si, o + 8)
            mp = self.ptr(si, o + 24); nm, = self.u('i', si, o + 28)
            mem = []
            for k in range(nm):
                m = mp[1] + 20 * k
                mn = self.cstr(*self.ptr(mp[0], m))
                mc = self.ptr(mp[0], m + 4)
                mcn = self.cstr(*self.ptr(*mc)) if mc else None
                t, st, ca, fl, mo = self.u('BBhHH', mp[0], m + 12)
                mem.append((mn, TYPE_NAMES[t], TYPE_NAMES[st], ca, fl, mo, mcn))
            out[name] = dict(parent=self.cstr(*self.ptr(*par)) if par else None, size=size, members=mem)
        self._classes = out
        return out


    # --- objects --------------------------------------------------------------------------------------------------
    def skeleton(self, si, o):
        """hkSkeleton (28): cstring name, SimpleArray<i16> parentIndices, SimpleArray<hkBone*> bones,
        SimpleArray<hkQsTransform> referencePose (48 bytes each: vec4 t, quat xyzw, vec4 s)."""
        name = self.cstr(*self.ptr(si, o)) if self.ptr(si, o) else ''
        pp, n = self.array(si, o + 4)
        parents = list(self.u('%dh' % n, *pp)) if n else []
        bp, nb = self.array(si, o + 12)
        bones = []
        for i in range(nb):
            bo = self.ptr(bp[0], bp[1] + 4 * i)          # hkBone (8): cstring name, bool lockTranslation
            bones.append(self.cstr(*self.ptr(*bo)))
        rp, nr = self.array(si, o + 20)
        ref = [self.u('12f', rp[0], rp[1] + 48 * i) for i in range(nr)]
        ref = [(r[0:3], r[4:8], r[8:11]) for r in ref]
        return dict(name=name, parents=parents, bones=bones, ref=ref)

    def animation_header(self, si, o):
        """hkSkeletalAnimation (32): hkReferencedObject (vtable, u16 memSizeAndFlags, i16 refCount),
        8 i32 type (1 interleaved, 2 delta, 3 wavelet), 12 f32 duration, 16 i32 numberOfTracks,
        20 hkAnimatedReferenceFrame* extractedMotion, 24 SimpleArray<hkAnnotationTrack*> annotationTracks."""
        typ, dur, ntr = self.u('ifi', si, o + 8)
        ann = []
        ap, na = self.array(si, o + 24)
        for i in range(na):
            to = self.ptr(ap[0], ap[1] + 4 * i)
            if not to: continue
            np_ = self.ptr(*to); tname = self.cstr(*np_) if np_ else ''
            lp, nl = self.array(to[0], to[1] + 4)
            for k in range(nl):   # hkAnnotationTrackAnnotation (8): f32 time, cstring text
                t, = self.u('f', lp[0], lp[1] + 8 * k)
                tp = self.ptr(lp[0], lp[1] + 8 * k + 4)
                ann.append((i, tname, t, self.cstr(*tp) if tp else ''))
        return dict(type=typ, duration=dur, tracks=ntr, extractedMotion=self.ptr(si, o + 20), annotations=ann)

    def decode(self, si, o):
        """Decode an animation object -> numpy float32 array [frames, tracks, 10] (tx ty tz, qx qy qz qw, sx sy sz)."""
        cls = self.objects[(si, o)]
        if cls == 'hkDeltaCompressedSkeletalAnimation': return decode_delta(self, si, o)
        if cls == 'hkInterleavedSkeletalAnimation': return decode_interleaved(self, si, o)
        raise NotImplementedError(cls)

    def animations(self):
        """-> list of dicts: header + 'frames' array + 'trackToBone' (from hkAnimationBinding) + skeleton."""
        out = []
        cont = self.find('hkAnimationContainer')
        skels = [self.skeleton(*k) for k in self.find('hkSkeleton')]
        binds = {}
        for si, o in self.find('hkAnimationBinding'):
            # hkAnimationBinding (16): hkSkeletalAnimation* animation, SimpleArray<i16> trackToBone, i32 blendHint
            ap = self.ptr(si, o)
            tp, n = self.array(si, o + 4)
            binds[ap] = (list(self.u('%dh' % n, *tp)) if n else None, self.u('i', si, o + 12)[0])
        for k, cls in sorted(self.objects.items()):
            if cls not in ('hkDeltaCompressedSkeletalAnimation', 'hkInterleavedSkeletalAnimation',
                           'hkWaveletCompressedSkeletalAnimation'): continue
            a = self.animation_header(*k)
            a['class'] = cls
            if cls == 'hkDeltaCompressedSkeletalAnimation': a['blockSize'] = self.u('i', k[0], k[1] + 36)[0]
            a['frames'] = self.decode(*k)
            t2b, hint = binds.get(k, (None, 0))
            a['trackToBone'] = t2b if t2b else list(range(a['tracks']))
            a['blendHint'] = hint
            a['skeleton'] = skels[0] if skels else None
            out.append(a)
        return out


def _q(buf, fmt, off, n):
    import numpy as np
    return np.frombuffer(buf, fmt, n, off)


def unpack_static_mask(m):
    """Static mask, u16 per track. Bits 0-1 translation, 2-3 rotation, 4-5 scale: 1 = static (values in staticDOFs),
    2 = clear (identity: t 0, q (0,0,0,1), s 1), 0 = dynamic. Then per-DOF 'dynamic' flags, first DOF in the HIGHEST
    bit of each group: translation bits 8,7,6 = x,y,z; rotation bits 12,11,10,9 = x,y,z,w; scale bits 15,14,13 = x,y,z.
    In a dynamic component the DOFs not flagged are static (taken from staticDOFs). DOF order for both staticDOFs and
    the quantized stream is tx ty tz qx qy qz qw sx sy sz."""
    kinds = [(m >> 0) & 3, (m >> 2) & 3, (m >> 4) & 3]
    bit = [8, 7, 6, 12, 11, 10, 9, 15, 14, 13]
    comp = [0, 0, 0, 1, 1, 1, 1, 2, 2, 2]
    out = []          # per DOF: 'd' dynamic, 's' static, 'c' clear
    for dof in range(10):
        k = kinds[comp[dof]]
        if k == 1: out.append('s')
        elif k == 2 or k == 3: out.append('c')
        else: out.append('d' if (m >> bit[dof]) & 1 else 's')
    return out


IDENTITY = [0, 0, 0, 0, 0, 0, 1, 1, 1, 1]


def qmul(a, b):
    import numpy as np
    ax, ay, az, aw = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    bx, by, bz, bw = b[..., 0], b[..., 1], b[..., 2], b[..., 3]
    return np.stack([aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz], -1)


def qrot(q, v):
    import numpy as np
    u = q[..., :3]; w = q[..., 3:4]
    t = 2 * np.cross(u, v)
    return v + w * t + np.cross(u, t)


def pose_world(frames, trackToBone, skel):
    """Forward kinematics (hkQsTransform: local = T * R * S, world = parentWorld * local). Bones without a track
    keep the skeleton reference pose. Returns world positions [frames, bones, 3] and rotations [frames, bones, 4]."""
    import numpy as np
    nb = len(skel['parents']); F = frames.shape[0]
    loc = np.zeros((F, nb, 10), np.float32)
    for b, (t, r, s) in enumerate(skel['ref']): loc[:, b] = list(t) + list(r) + list(s)
    for tr, b in enumerate(trackToBone):
        if 0 <= b < nb and tr < frames.shape[1]: loc[:, b] = frames[:, tr]
    rq = loc[:, :, 3:7] / np.linalg.norm(loc[:, :, 3:7], axis=2, keepdims=True)
    wp = np.zeros((F, nb, 3), np.float32); wq = np.zeros((F, nb, 4), np.float32); ws = np.ones((F, nb, 3), np.float32)
    for b in range(nb):
        p = skel['parents'][b]
        if p < 0:
            wp[:, b] = loc[:, b, 0:3]; wq[:, b] = rq[:, b]; ws[:, b] = loc[:, b, 7:10]
        else:
            wp[:, b] = wp[:, p] + qrot(wq[:, p], ws[:, p] * loc[:, b, 0:3])
            wq[:, b] = qmul(wq[:, p], rq[:, b]); ws[:, b] = ws[:, p] * loc[:, b, 7:10]
    return wp, wq


def decode_delta(pf, si, o):
    """hkDeltaCompressedSkeletalAnimation (100 bytes; hkSkeletalAnimation base 0..31):
    32 i32 numberOfPoses, 36 i32 blockSize,
    40 qFormat (20): u8 maxBitWidth, u8 preserved, pad2, u32 numD, u32 offsetIdx, u32 scaleIdx, u32 bitWidthIdx,
    60 u32 quantizedDataIdx, 64 u32 quantizedDataSize, 68 u32 staticMaskIdx, 72 u32 staticMaskSize (garbage in files),
    76 u32 staticDOFsIdx, 80 u32 staticDOFsSize (garbage in files), 84 u32 totalBlockSize, 88 u32 lastBlockSize,
    92 SimpleArray<u8> dataBuffer. All *Idx are byte offsets into dataBuffer."""
    import numpy as np
    ntr, = pf.u('i', si, o + 16)
    npos, bs = pf.u('2i', si, o + 32)
    mbw, pres, numD, offI, scI, bwI = pf.u('BBxxIIII', si, o + 40)
    qI, qS, smI, _smS, sdI, _sdS, tbs, lbs = pf.u('8I', si, o + 60)
    (bsec, boff), n = pf.array(si, o + 92)
    buf = pf.sections[bsec].data[boff:boff + n]
    masks = _q(buf, '<u2', smI, ntr)
    offs = _q(buf, '<f4', offI, numD); scales = _q(buf, '<f4', scI, numD); bws = _q(buf, 'u1', bwI, numD)
    out = np.tile(np.array(IDENTITY, np.float32), (npos, ntr, 1))
    sp = sdI; dyn = []
    for t in range(ntr):
        for dof, k in enumerate(unpack_static_mask(int(masks[t]))):
            if k == 's':
                out[:, t, dof], = struct.unpack_from('<f', buf, sp); sp += 4
            elif k == 'd': dyn.append((t, dof))
    assert len(dyn) == numD, (len(dyn), numD)
    assert sp <= offI, (sp, offI)
    nblocks = (npos + bs - 1) // bs
    q = buf[qI:qI + qS]
    for b in range(nblocks):
        f0 = b * bs; nf = min(bs, npos - f0)
        p = b * tbs
        for d, (t, dof) in enumerate(dyn):
            vals = list(struct.unpack_from('<%df' % pres, q, p)); p += 4 * pres
            w = int(bws[d]); mx = (1 << w) - 1 if w else 1
            nbits = w * (nf - pres); acc = int.from_bytes(q[p:p + (nbits + 7) // 8], 'little'); p += (nbits + 7) // 8
            for i in range(nf - pres):
                qv = (acc >> (i * w)) & mx if w else 0
                vals.append(vals[-1] + float(offs[d]) + float(scales[d]) * qv / mx)
            out[f0:f0 + nf, t, dof] = vals[:nf]
        assert p == (b + 1) * tbs or (b == nblocks - 1 and p == qS), (b, p, tbs, lbs, npos, bs, numD, qS)
    return out


def decode_interleaved(pf, si, o):
    """hkInterleavedSkeletalAnimation (40): hkSkeletalAnimation base, 32 SimpleArray<hkQsTransform> transforms,
    frame-major (frame * numberOfTracks + track), 48 bytes each: f32 t[4], q[4] (xyzw), s[4]."""
    import numpy as np
    ntr, = pf.u('i', si, o + 16)
    (ts, to), n = pf.array(si, o + 32)
    a = np.frombuffer(pf.sections[ts].data, '<f4', n * 12, to).reshape(n // ntr, ntr, 12)
    return np.ascontiguousarray(a[:, :, [0, 1, 2, 4, 5, 6, 7, 8, 9, 10]])


def hkanim_entries(b):
    """.hkanim = Relic Chunky; FOLDHAAS v1 holds DATAHAWS v1 chunks (one per weapon stance, chunk name = stance).
    DATAHAWS body: u32 count, count x (u32 len, char name[len]) ('stance\\clip'), then count x (u32 size,
    byte packfile[size]) in the same order (size 0 = no clip, e.g. '\\ragdoll')."""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import chunky
    out = []
    for fold in chunky.parse(b):
        for c in fold.get('kids', []):
            if c['id'] != 'HAWS': continue
            p = c['off']; n, = struct.unpack_from('<I', b, p); p += 4
            names = []
            for i in range(n):
                l, = struct.unpack_from('<I', b, p); names.append(b[p + 4:p + 4 + l].decode('latin1')); p += 4 + l
            for nm in names:
                sz, = struct.unpack_from('<I', b, p); p += 4
                out.append((c['name'], nm, p, sz)); p += sz
            assert p <= c['off'] + c['size'] and not b[p:c['off'] + c['size']].strip(b'\0'), (c['name'], p)
    return out


def load(path):
    """Bytes of a local file, or 'archive:path/in/archive' read through sga.py (e.g. gameart:art/race_ork/...)."""
    if ':' in path and not os.path.exists(path):
        arch, inner = path.split(':', 1)
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        from sga import Sga
        return Sga(arch).read(inner)
    return open(path, 'rb').read()


def clip_packfile(b, name=None):
    """Packfile for a .hkx, or for clip `name` ('stance/clip'; backslash form also accepted) inside a .hkanim."""
    if b[:8] == MAGIC: return Packfile(b)
    for st, nm, off, sz in hkanim_entries(b):
        if sz and (name is None or nm.lower() == name.replace('/', chr(92)).lower()): return Packfile(b, off)
    raise KeyError(name)


if __name__ == '__main__':
    cmd, path = sys.argv[1], sys.argv[2]
    b = load(path)
    if cmd == 'classes':
        pf = Packfile(b)
        for n, c in sorted(pf.classes().items()):
            print(n, ':', c['parent'], c['size'])
            for m in c['members']: print('   ', m)
    elif cmd == 'objects':
        pf = clip_packfile(b, sys.argv[3] if len(sys.argv) > 3 else None); print(pf.version, pf.layout)
        import collections
        print(collections.Counter(pf.objects.values()))
        print(pf.root_variants())
    elif cmd == 'hkanim':
        for st, nm, p, sz in hkanim_entries(b): print(st, nm, sz)
    elif cmd == 'clip':
        import numpy as np
        pf = clip_packfile(b, sys.argv[3] if len(sys.argv) > 3 else None)
        for a in pf.animations():
            f = a['frames']; s = a['skeleton']; F = f.shape[0]
            print(a['class'], 'duration %.3f' % a['duration'], 'frames', F,
                  'fps %.2f' % ((F - 1) / a['duration']) if a['duration'] else '', 'tracks', a['tracks'],
                  'blockSize', a.get('blockSize'), 'extractedMotion', a['extractedMotion'])
            qn = np.linalg.norm(f[:, :, 3:7], axis=2)
            print('  |q| range %.4f..%.4f' % (qn.min(), qn.max()), 'loop |f0-fN| max %.4f' % np.abs(f[0] - f[-1]).max())
            if s:
                wp, wq = pose_world(f, a['trackToBone'], s)
                print('  skeleton', len(s['bones']), 'bones; world Y range %.2f..%.2f' % (wp[..., 1].min(), wp[..., 1].max()))
                for i, n in enumerate(s['bones']):
                    if 'toe' in n.lower() or 'foot' in n.lower():
                        print('   %-20s y %.2f..%.2f' % (n, wp[:, i, 1].min(), wp[:, i, 1].max()))
