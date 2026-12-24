import sys, os, json, numpy as np
sys.path.insert(0, '.')
from fit import meshes, titus
from PIL import Image, ImageDraw
HERE = os.path.dirname(os.path.abspath(__file__)); os.makedirs(os.path.join(HERE, 'th'), exist_ok=True)
L = np.array([0.3, 0.5, 0.8]); L /= np.linalg.norm(L)
def splat(p, n, view, S=150):
    ax = {'front': (0, 2), 'side': (2, 0)}[view]; flip = view == 'front'
    img = np.full((S, S), 35, np.float32); zb = np.full(S * S, -1e9)
    mn, mx = p.min(0), p.max(0); span = max(mx[ax[0]] - mn[ax[0]], mx[1] - mn[1]) * 1.1 + 1e-6
    cx = (mx[ax[0]] + mn[ax[0]]) / 2; cy = (mx[1] + mn[1]) / 2
    x = ((p[:, ax[0]] - cx) / span * S + S / 2).astype(int); y = (S / 2 - (p[:, 1] - cy) / span * S).astype(int)
    if flip: x = S - 1 - x
    z = p[:, ax[1]] * (1 if view == 'front' else -1)
    sh = 40 + 200 * np.abs(n @ L)
    ok = (x >= 0) & (x < S) & (y >= 0) & (y < S)
    for dx, dy in ((0, 0), (1, 0), (0, 1), (1, 1)):
        xi = np.clip(x + dx, 0, S - 1); yi = np.clip(y + dy, 0, S - 1); idx = yi * S + xi
        o = np.lexsort((z,)); o = o[ok[o]]
        flat = img.reshape(-1); zb[idx[o]] = z[o]; flat[idx[o]] = sh[o]   # later (nearer) overwrite
    return img.astype(np.uint8)
def tile(label, p, n):
    a = splat(p, n, 'front'); b = splat(p, n, 'side')
    im = Image.fromarray(np.hstack([a, b])).convert('RGB'); d = ImageDraw.Draw(im); d.text((3, 3), label, fill=(255, 220, 90)); return im
model = sys.argv[1]; cands = json.load(open(os.path.join(HERE, 'cands.json'))).get(model, {})
if model == 'cc_titus':
    T = titus()
    for s, (p, n) in T.items(): tile('titus ' + s, p, n).save(os.path.join(HERE, 'th', f'titus__{s}.png'))
    import tplmesh
    G = meshes('cc_titus', lambda nm: nm if nm == 'helmet_01' else None)
    tile('titus helmet_01', *G['helmet_01']).save(os.path.join(HERE, 'th', 'titus__helmet_own.png')); sys.exit()
want = {}
for oid, (slot, roots, _) in cands.items():
    for r in roots: want[r] = 1
G = meshes(model, lambda nm: nm if nm in want and not any(k in nm for k in ('glass', 'vanity', '_SIM', 'hair')) else None)
for oid, (slot, roots, _) in cands.items():
    ps = [G[r] for r in roots if r in G]
    if not ps: continue
    p = np.concatenate([a for a, b in ps]); n = np.concatenate([b for a, b in ps])
    tile(oid, p, n).save(os.path.join(HERE, 'th', f'{slot}__{oid}.png'))
