"""DDS header reader for Dawn of War II textures (read-only research tool; see FORMAT-model.md).

DDS file: 'DDS ' magic, then the standard 124-byte DDS_HEADER (no DX10 extension seen in DoW II):
  +4  u32 size (124)       +8  u32 flags         +12 u32 height        +16 u32 width
  +20 u32 pitchOrLinear    +24 u32 depth         +28 u32 mipMapCount   +32 u32 reserved[11]
  +76 DDS_PIXELFORMAT: u32 size(32), u32 flags, char fourCC[4], u32 rgbBitCount, u32 R,G,B,A masks
  +108 u32 caps, +112 u32 caps2 (0x200 = cubemap, 0x200000 = volume), caps3, caps4, reserved2
Usage: py dds.py <archive> <path>          header of one texture
       py dds.py survey [archive ...]      format/size/mip statistics by texture suffix (_dif, _nrm, ...)
"""
import struct, sys, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

DDPF_ALPHAPIXELS, DDPF_FOURCC, DDPF_RGB, DDPF_LUMINANCE = 0x1, 0x4, 0x40, 0x20000


def header(b):
    assert b[:4] == b'DDS ', b[:4]
    h = {}
    (_, h['flags'], h['height'], h['width'], h['pitch'], h['depth'], mips) = struct.unpack_from('<7I', b, 4)
    h['mips'] = max(mips, 1)
    pf_size, pf_flags = struct.unpack_from('<II', b, 76)
    four = b[84:88]
    bits, rm, gm, bm, am = struct.unpack_from('<5I', b, 88)
    caps, caps2 = struct.unpack_from('<II', b, 108)
    h['cube'] = bool(caps2 & 0x200); h['volume'] = bool(caps2 & 0x200000)
    if pf_flags & DDPF_FOURCC:
        f = four.decode('latin1')
        if f == 'DX10': raise ValueError('DX10 header not handled')
        h['format'] = {'DXT1': 'DXT1', 'DXT3': 'DXT3', 'DXT5': 'DXT5', 'ATI2': 'ATI2(BC5)', 'ATI1': 'ATI1(BC4)'}.get(f, 'fourcc:' + f)
        if four[1:] == b'\0\0\0' or f.isdigit():   # D3DFMT numeric code in fourCC slot
            h['format'] = 'd3dfmt:%d' % struct.unpack('<I', four)[0]
    elif pf_flags & DDPF_RGB:
        masks = (rm, gm, bm, am if pf_flags & DDPF_ALPHAPIXELS else 0)
        names = {(0xff0000, 0xff00, 0xff, 0xff000000): 'BGRA8', (0xff0000, 0xff00, 0xff, 0): 'BGRX8' if bits == 32 else 'BGR8',
                 (0xff, 0xff00, 0xff0000, 0xff000000): 'RGBA8', (0xf800, 0x7e0, 0x1f, 0): 'B5G6R5',
                 (0x7c00, 0x3e0, 0x1f, 0x8000): 'B5G5R5A1', (0xf00, 0xf0, 0xf, 0xf000): 'B4G4R4A4'}
        h['format'] = names.get(masks, 'rgb%d:%x/%x/%x/%x' % ((bits,) + masks))
    elif pf_flags & DDPF_LUMINANCE:
        h['format'] = 'L%d' % bits + ('A' if pf_flags & DDPF_ALPHAPIXELS else '')
    elif pf_flags & DDPF_ALPHAPIXELS and not pf_flags & ~DDPF_ALPHAPIXELS:
        h['format'] = 'A%d' % bits
    else:
        h['format'] = 'pf:%x' % pf_flags
    h['bits'] = bits
    return h


def data_size(h):
    """Bytes of pixel data expected for the top-level surface chain (one face)."""
    w, ht, tot = h['width'], h['height'], 0
    blk = {'DXT1': 8, 'ATI1(BC4)': 8, 'DXT3': 16, 'DXT5': 16, 'ATI2(BC5)': 16}.get(h['format'])
    for _ in range(h['mips']):
        if blk: tot += max(1, (w + 3) // 4) * max(1, (ht + 3) // 4) * blk
        else: tot += w * ht * h['bits'] // 8
        w, ht = max(1, w // 2), max(1, ht // 2)
    return tot


def suffix(p):
    n = os.path.splitext(os.path.basename(p))[0].lower()
    return n.rsplit('_', 1)[1] if '_' in n else '(none)'


def survey(archives):
    from sga import Sga
    by_suffix = collections.defaultdict(collections.Counter); fmts = collections.Counter(); sizes = collections.Counter()
    bad = []; n = 0; mipfull = collections.Counter()
    for an in archives:
        a = Sga(an)
        for p in sorted(a.entries):
            if not p.lower().endswith('.dds'): continue
            try:
                b = a.read(p); h = header(b)
            except Exception as e:
                bad.append((an, p, repr(e)[:80])); continue
            n += 1; fmts[h['format']] += 1; by_suffix[suffix(p)][h['format']] += 1
            sizes[(h['width'], h['height'])] += 1
            full = 1 + max(h['width'], h['height']).bit_length() - 1
            mipfull['full chain' if h['mips'] == full else 'mips=1' if h['mips'] == 1 else 'partial'] += 1
            faces = 6 if h['cube'] else 1
            if len(b) - 128 < data_size(h) * faces: bad.append((an, p, 'short data %d < %d' % (len(b) - 128, data_size(h) * faces)))
            if h['cube']: fmts['(cubemaps)'] += 1
            if h['volume']: fmts['(volume)'] += 1
    print(n, 'textures;', 'formats', dict(fmts.most_common()))
    print('mips', dict(mipfull)); print('sizes', sizes.most_common(8))
    for s, c in sorted(by_suffix.items(), key=lambda x: -sum(x[1].values()))[:25]: print(f'  _{s:10s} {dict(c.most_common())}')
    print('bad', len(bad)); [print('  ', *x) for x in bad[:10]]


if __name__ == '__main__':
    if sys.argv[1] == 'survey':
        survey(sys.argv[2:] or ['gameart', '200_data', '210_data', '220_data', '230_data', '240_data', 'GameArt_DELTA'])
    else:
        from sga import Sga
        b = Sga(sys.argv[1]).read(sys.argv[2]); h = header(b); print(h, 'data', len(b) - 128, 'expected', data_size(h))
