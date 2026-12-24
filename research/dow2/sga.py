"""Dawn of War II SGA v5 archive reader (read-only, from the player's own Steam install).

Layout (worked out from gameart.sga, 2026-12-17):
  0    "_ARCHIVE", u16 version (5), u16 product (0)
  12   16-byte file hash
  28   wchar name[64]
  156  16-byte header hash
  172  u32 table size, u32 data offset (196), u32 table offset (the table is at the END of the file), u32 platform (1), u32 0, u32 ?
  table (offsets relative to its start):
       u32 tocOff, u16 tocCount, u32 folderOff, u16 folderCount, u32 fileOff, u16 fileCount, u32 stringOff, u16 stringCount
  toc    : char alias[64], char name[64], u16 firstFolder, lastFolder, firstFile, lastFile, rootFolder   (138 bytes)
  folder : u32 nameOff, u16 firstSub, lastSub, firstFile, lastFile                                        (12 bytes)
  file   : u32 nameOff, u32 dataOff (from the data offset), u32 compressed, u32 size, u32 time, u16 storage (22 bytes)
Usage: py sga.py <archive name or path> [list|stats|extract <path> <out>|find <substring>]"""
import struct, sys, zlib, os
DOW2 = r'C:/Program Files (x86)/Steam/steamapps/common/Dawn of War 2/GameAssets/Archives'


class Sga:
    def __init__(self, path):
        if not os.path.exists(path): path = os.path.join(DOW2, path if path.endswith('.sga') else path + '.sga')
        self.path = path; f = open(path, 'rb'); self.f = f
        h = f.read(196)
        assert h[:8] == b'_ARCHIVE', h[:8]
        self.version, self.product = struct.unpack_from('<HH', h, 8)
        assert self.version == 5, self.version
        self.name = h[28:156].decode('utf-16le').rstrip('\0')
        self.tsize, self.doff, self.toff = struct.unpack_from('<III', h, 172)
        f.seek(self.toff); t = f.read(self.tsize); self.t = t
        to, tc, fo, fc, fio, fic, so, sc = struct.unpack_from('<IHIHIHIH', t, 0)
        def s(off):
            p = so + off; e = t.index(b'\0', p); return t[p:e].decode('latin1')
        self.folders = [struct.unpack_from('<IHHHH', t, fo + 12 * i) for i in range(fc)]
        self.files = [struct.unpack_from('<IIIIIH', t, fio + 22 * i) for i in range(fic)]
        self.tocs = []
        for i in range(tc):
            alias = t[to + 138 * i:to + 138 * i + 64].split(b'\0')[0].decode('latin1')
            ff, lf, fi, li, root = struct.unpack_from('<HHHHH', t, to + 138 * i + 128)
            self.tocs.append((alias, root))
        self.entries = {}   # full path -> file record
        def walk(fi, prefix):
            nm, fs, fe, ffs, ffe = self.folders[fi]
            name = s(nm)
            path = name.replace('\\', '/').strip('/')
            for k in range(ffs, ffe):
                rec = self.files[k]
                self.entries[(path + '/' if path else '') + s(rec[0])] = rec
            for k in range(fs, fe):
                if k != fi: walk(k, path)
        for alias, root in self.tocs: walk(root, '')

    def read(self, path):
        nm, off, csize, size, tm, st = self.entries[path]
        self.f.seek(self.doff + off); b = self.f.read(csize)
        if st == 0 or csize == size: return b
        return zlib.decompress(b)


if __name__ == '__main__':
    a = Sga(sys.argv[1]); cmd = sys.argv[2] if len(sys.argv) > 2 else 'stats'
    if cmd == 'list':
        for p in sorted(a.entries): print(p)
    elif cmd == 'find':
        for p in sorted(a.entries):
            if sys.argv[3].lower() in p.lower(): print(p, a.entries[p][3])
    elif cmd == 'extract':
        open(sys.argv[4], 'wb').write(a.read(sys.argv[3]))
    else:
        import collections
        ext = collections.Counter(os.path.splitext(p)[1].lower() for p in a.entries)
        top = collections.Counter('/'.join(p.split('/')[:3]) for p in a.entries)
        print(a.name, len(a.entries), 'files'); print(ext.most_common(15)); print(top.most_common(25))
