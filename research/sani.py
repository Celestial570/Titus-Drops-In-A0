import sys,os,struct
sys.path.insert(0,os.path.dirname(__file__))
import sm2
from tpl import R
def chunks(b,p):
    r=R(b,p)
    while r.p+6<=len(b):
        cid=r.u16(); end=r.u32()
        yield cid,r.p,end
        if end<=r.p: break
        r.p=end
def find(name):
    return [k for k in sm2.idx() if k.endswith('/'+name+'.sani')][0]

import numpy as np
from tpl import R as _R
class Clip: pass
def load(name_or_key):
    k = name_or_key if name_or_key.endswith('.sani') else find(name_or_key)
    b = sm2.read(k)
    c = Clip(); c.key = k
    assert b[:4] == b'ETNA'
    hdr = None
    for cid, p, end in chunks(b, 6):
        if cid == 241:
            r = _R(b, p); c.dur = r.f32(); c.fps = r.f32(); c.nframes = r.u32(); nch = r.u32(); nfl = r.u32()
            c.names = [r.s32() for _ in range(nch)]; c.fnames = [r.s32() for _ in range(nfl)]
        elif cid in (242, 246): hdr = (cid, b[p:end])
        elif cid == 244: c.traj = b[p:end]
        elif cid == 245: c.events = b[p:end]
    cid, x = hdr
    r = _R(x, 0); comp = r.u16(); c.comp = comp
    if comp != 2: raise NotImplementedError('compression %d' % comp)
    cnt = [r.u32() for _ in range(7 if cid == 246 else 6)]
    nAP, nAR, nAS, nFP, nFR, nFl = cnt[:6]
    L = [[r.u16() for _ in range(n)] for n in (nAP, nAR, nAS, nFP, nFR, nFl)]
    c.animPos, c.animRot, c.animScl, c.fixPos, c.fixRot, c.flt = L
    nfloat = 12 + 2 + 6 * nAP + 6 * nAR + 2 * nAS
    f = np.frombuffer(x, np.float32, nfloat, r.p).astype(np.float64); r.p += nfloat * 4
    fp = np.frombuffer(x, np.uint16, nFP * 3, r.p).reshape(-1, 3).astype(np.float64); r.p += nFP * 6
    fr = np.frombuffer(x, np.uint16, nFR * 3, r.p).reshape(-1, 3).astype(np.float64); r.p += nFR * 6
    c.fixPosV = f[0:3] + fp * f[3:6]
    c.fixRotV = f[6:9] + fr * f[9:12]
    pq = f[14:14 + 6 * nAP].reshape(-1, 6); rq = f[14 + 6 * nAP:14 + 6 * nAP + 6 * nAR].reshape(-1, 6)
    if cid == 246:
        d = sm2.read(k + '_data'); cc = list(chunks(d, 0)); _, dp, de = cc[0]; data = d[dp:de]
    else:
        data = x[r.p:]
        # inline clips often carry 8 more bytes between the fixed values and the frames
        if nAS == 0 and len(data) - c.nframes * (nAP * 4 + nAR * 6) == 8: data = data[8:]
    F = c.nframes
    P = np.frombuffer(data, np.uint32, F * nAP, 0).reshape(F, nAP).astype(np.int64)
    Q = np.frombuffer(data, np.uint16, F * nAR * 3, F * nAP * 4).reshape(F, nAR, 3).astype(np.float64)
    c.dataLen = len(data); c.expected = F * (nAP * 4 + nAR * 6 + nAS * 4)
    px = P & 1023; py = (P >> 10) & 2047; pz = (P >> 21) & 2047
    c.packed = np.stack([px, py, pz], -1).astype(np.float64)
    c.pq = pq; c.rq = rq
    c.animPosV = pq[None, :, 0:3] + c.packed * pq[None, :, 3:6]
    c.animRotV = rq[None, :, 0:3] + Q * rq[None, :, 3:6]
    return c

def quat_full(v):
    # stored as modified Rodrigues parameters: axis * tan(angle/4)
    n2 = (v ** 2).sum(-1)
    d = 1 + n2
    return np.concatenate([2 * v / d[..., None], ((1 - n2) / d)[..., None]], -1)

def frame_locals(c, fi):
    """name -> (pos3, quat xyzw) for frame fi"""
    out = {}
    pos = {}; rot = {}
    for i, ch in enumerate(c.fixPos): pos[ch] = c.fixPosV[i]
    for i, ch in enumerate(c.animPos): pos[ch] = c.animPosV[fi, i]
    for i, ch in enumerate(c.fixRot): rot[ch] = quat_full(c.fixRotV[i])
    for i, ch in enumerate(c.animRot): rot[ch] = quat_full(c.animRotV[fi, i])
    for ch in range(len(c.names)): out[c.names[ch]] = (pos.get(ch), rot.get(ch))
    return out
