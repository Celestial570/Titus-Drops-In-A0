"""Relic Chunky reader (Dawn of War II, version 3): 'Relic Chunky\r\n\x1a\0', u32 version, u32 platform, then chunks.
Chunk header (v3): char type[4] ('FOLD'/'DATA'), char id[4], u32 version, u32 size, u32 nameLen, name[nameLen]
(the file header also carries u32 headerSize/minVersion/flags). FOLD chunks contain child chunks.
Usage: py chunky.py <file> [tree]"""
import struct, sys

def parse(b):
    assert b[:16] == b'Relic Chunky\r\n\x1a\0', b[:16]
    ver, plat = struct.unpack_from('<II', b, 16)
    # v3 file header: u32 headerSize (36), u32 chunkHeaderSize (28), u32 flags
    hsize, csize, flags = struct.unpack_from('<III', b, 24)
    global CH; CH = csize
    return chunks(b, hsize, len(b))

CH = 28

def chunks(b, p, end):
    out = []
    while p + CH <= end:
        typ = b[p:p+4].decode('latin1'); cid = b[p+4:p+8].decode('latin1')
        ver, size, nlen = struct.unpack_from('<III', b, p + 8)
        name = b[p+CH:p+CH+nlen].split(b'\0')[0].decode('latin1', 'replace')
        d = p + CH + nlen
        c = {'type': typ, 'id': cid, 'ver': ver, 'size': size, 'name': name, 'off': d}
        if typ == 'FOLD': c['kids'] = chunks(b, d, d + size)
        elif typ != 'DATA': raise ValueError('bad chunk at %d: %r' % (p, b[p:p+8]))
        out.append(c); p = d + size
    return out

def show(cs, ind=0):
    for c in cs:
        print('  ' * ind + f"{c['type']}{c['id']} v{c['ver']} {c['size']}b {c['name']!r}")
        if 'kids' in c: show(c['kids'], ind + 1)

if __name__ == '__main__':
    show(parse(open(sys.argv[1], 'rb').read()))
