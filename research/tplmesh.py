# Decode .tpl geometry to numpy arrays + a quick software preview (research only).
import sys, os, struct
import numpy as np
sys.path.insert(0, os.path.dirname(__file__))
import tpl, sm2

def load(name):
    t = tpl.parse(sm2.read(f'tpl/{name}.tpl/{name}.tpl'))
    t.data = sm2.read(f'tpl/{name}.tpl/{name}.tpl_data')
    names = {}
    if getattr(t, 'namedNames', None):
        for n, i in zip(t.namedNames, t.namedIds): names[i] = n
    t.names = names
    for i, o in enumerate(t.objs): o['nm'] = names.get(i, '')
    return t

def fvf_bits(v): return [i for i in range(80) if (v >> i) & 1]

def split_mesh(t, s):
    g = t.geoms[s['geom']]
    (sa, oa), (sb, ob), (si, oi) = g['refs'][:3]
    A = t.streams[sa]; B = t.streams[sb]; I = t.streams[si]
    nv, v0 = s['nv'], s['v0']
    a = np.frombuffer(t.data, np.uint8, nv * A['stride'], A['off'] + oa + v0 * A['stride']).reshape(nv, A['stride'])
    b = np.frombuffer(t.data, np.uint8, nv * B['stride'], B['off'] + ob + v0 * B['stride']).reshape(nv, B['stride'])
    q = a[:, 0:6].copy().view(np.int16).astype(np.float32)
    off = np.array(s.get('pos', [0, 0, 0]), np.float32); sc = np.array(s.get('scale', [1, 1, 1]), np.float32)
    pos = q / 32767.0 * sc + off
    idx = np.frombuffer(t.data, np.uint16, s['nf'] * 3, I['off'] + oi + s['f0'] * 6).reshape(-1, 3).astype(np.int64) - v0
    uvt = s.get('uvscale', {}).get(0, 1)
    # tangent 4 bytes, then uv u16 x2
    # FVF bit 22 puts a vertex colour between the tangent and the uvs (Lictor)
    uo = 8 if (B.get('fvf', 0) >> 22) & 1 and B['stride'] >= 12 else 4
    uv = b[:, uo:uo + 4].copy().view(np.uint16).astype(np.float32) / 32768.0 * uvt
    out = dict(pos=pos, idx=idx, uv=uv)
    fvf = A.get('fvf', 0)
    if (fvf >> 70) & 1 and A['stride'] >= 20:
        # rigs with more than 256 bones: 4 x u16 bone indices
        w3 = a[:, 8:11].astype(np.float32) / 255.0
        out['w'] = np.c_[w3, np.clip(1 - w3.sum(1), 0, 1)]
        out['j'] = a[:, 12:20].copy().view(np.uint16).astype(np.int32)
    elif A['stride'] >= 16:
        w3 = a[:, 8:11].astype(np.float32) / 255.0
        out['w'] = np.c_[w3, np.clip(1 - w3.sum(1), 0, 1)]
        out['j'] = a[:, 12:16].astype(np.int32)
    return out

def lod0_splits(t, include=lambda o: True):
    res = []
    for s in t.splits:
        o = t.objs[s['owner']] if s['owner'] < len(t.objs) else {}
        nm = o.get('nm', '')
        if '_LOD' in nm or nm.endswith('_cdt') or 'cdt' in nm.lower(): continue
        if not include(o): continue
        res.append((s, o))
    return res

def render(tris_list, path, W=600, H=900, view='front'):
    allp = np.concatenate([p for p, i, c in tris_list])
    mn, mx = allp.min(0), allp.max(0)
    print('bbox', mn, mx)
    img = np.full((H, W, 3), 40, np.uint8); zb = np.full((H, W), -1e9, np.float32)
    ax = {'front': (0, 1, 2), 'side': (2, 1, 0)}[view]
    span = max(mx[ax[0]] - mn[ax[0]], mx[1] - mn[1]) * 1.05
    cx = (mx[ax[0]] + mn[ax[0]]) / 2; cy = (mx[1] + mn[1]) / 2
    for p, idx, col in tris_list:
        x = (p[:, ax[0]] - cx) / span * H + W / 2
        y = H / 2 - (p[:, 1] - cy) / span * H
        z = p[:, ax[2]]
        T = idx[(idx >= 0).all(1) & (idx < len(p)).all(1)]
        v0, v1, v2 = p[T[:, 0]], p[T[:, 1]], p[T[:, 2]]
        n = np.cross(v1 - v0, v2 - v0); n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-12
        shade = np.abs(n @ np.array([0.3, 0.5, 0.8]) / np.linalg.norm([0.3, 0.5, 0.8]))
        for k in range(len(T)):
            a, b, c = T[k]
            xs = np.array([x[a], x[b], x[c]]); ys = np.array([y[a], y[b], y[c]]); zs = np.array([z[a], z[b], z[c]])
            x0, x1 = int(max(0, xs.min())), int(min(W - 1, xs.max() + 1)); y0, y1 = int(max(0, ys.min())), int(min(H - 1, ys.max() + 1))
            if x1 < x0 or y1 < y0: continue
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
            d = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
            if abs(d) < 1e-9: continue
            l0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / d
            l1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / d
            l2 = 1 - l0 - l1
            m = (l0 >= 0) & (l1 >= 0) & (l2 >= 0)
            if not m.any(): continue
            zz = l0 * zs[0] + l1 * zs[1] + l2 * zs[2]
            sub = zb[y0:y1 + 1, x0:x1 + 1]
            m &= zz > sub
            sub[m] = zz[m]
            img[y0:y1 + 1, x0:x1 + 1][m] = (np.array(col) * (0.25 + 0.75 * shade[k])).astype(np.uint8)
    from PIL import Image
    Image.fromarray(img).save(path)
