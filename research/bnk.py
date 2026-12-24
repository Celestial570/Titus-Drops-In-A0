import sys,os,struct,collections;sys.path.insert(0,os.path.dirname(__file__))
import sm2
def fnv(s):
    h=2166136261
    for c in s.lower().encode(): h=(h*16777619)&0xffffffff; h^=c
    return h
def sections(b):
    p=0; out={}
    while p+8<=len(b):
        tag=b[p:p+4].decode('latin1'); n=struct.unpack_from('<I',b,p+4)[0]; out[tag]=(p+8,n); p+=8+n
    return out
def hirc(b):
    s=sections(b); p,n=s['HIRC']; cnt=struct.unpack_from('<I',b,p)[0]; q=p+4; objs={}
    for _ in range(cnt):
        t=b[q]; sz=struct.unpack_from('<I',b,q+1)[0]; oid=struct.unpack_from('<I',b,q+5)[0]
        objs[oid]=(t,b[q+5:q+5+sz]); q+=5+sz
    return objs
def load(name): return sm2.read(f'sounds/desktop/{name}.bnk')

def node_base_off(t, d):
    # returns offset (in d) where NodeBaseParams starts
    if t == 2:  # sound: id + AkBankSourceData (plugin u32, stream u8, sourceID u32, memsize u32, bits u8)
        o = 4 + 14
        plugin = struct.unpack_from('<I', d, 4)[0]
        if (plugin & 0xF) == 2:  # source plugin with params
            sz = struct.unpack_from('<I', d, o)[0]; o += 4 + sz
        return o
    return 4

def parent_of(t, d):
    o = node_base_off(t, d)
    o += 1; nfx = d[o]; o += 1
    if nfx: o += 1 + nfx * 7
    o += 1; nmeta = d[o]; o += 1  # bIsOverrideParentMetadata, uNumFx (metadata)
    if nmeta: o += nmeta * 6
    o += 4  # OverrideBusId
    return struct.unpack_from('<I', d, o)[0]

def media_of(d): return struct.unpack_from('<I', d, 9)[0]

def resolve(objs, event_name):
    e = fnv(event_name)
    if e not in objs: return None
    t, d = objs[e]; n = d[4]; acts = struct.unpack_from('<%dI' % n, d, 5)
    targets = []
    for a in acts:
        if a not in objs: continue
        at, ad = objs[a]
        atype = struct.unpack_from('<H', ad, 4)[0]
        tgt = struct.unpack_from('<I', ad, 6)[0]
        if atype == 0x0403: targets.append(tgt)
    children = collections.defaultdict(list)
    for oid, (ot, od) in objs.items():
        if ot in (2, 5, 6, 7, 9):
            try: children[parent_of(ot, od)].append(oid)
            except Exception: pass
    out = []
    def walk(x):
        if x not in objs: return
        ot, od = objs[x]
        if ot == 2: out.append(media_of(od)); return
        for c in children.get(x, []): walk(c)
    for tg in targets: walk(tg)
    return out
