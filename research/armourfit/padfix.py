import sys, numpy as np
sys.path.insert(0, '.')
from fit import titus, check
T = titus()
def normal_xy(p):
    # the dome's outward normal (least-variance axis), signed away from the body (outward and up), as an angle in the x-y plane
    c = p.mean(0); u, s, vt = np.linalg.svd(p - c, full_matrices=False); n = vt[2]
    if np.dot(n, np.array([np.sign(c[0]), 1.0, 0.0])) < 0: n = -n
    return np.arctan2(n[1], n[0]), n
def box(p):
    lo = np.percentile(p, 1, axis=0); hi = np.percentile(p, 99, axis=0); return (lo + hi) / 2, hi - lo
res = {}
for oid, slot in [(f'D2_{a}_PAD{s}', 'pauldron' + s) for a in ('COMMON', 'RARE', 'EPIC', 'COMMANDER', 'GABRIEL') for s in 'LR']:
    src = np.load(f'd2src_{oid}.npy'); tgt = T[slot][0]
    tc, ts = box(tgt)
    q = src.copy(); sc, ss = box(q)
    if abs(tc[0]) > .05 and abs(sc[0]) > .05 and np.sign(tc[0]) != np.sign(sc[0]): q[:, 0] *= -1
    a_t, nt = normal_xy(tgt); a_s, ns = normal_xy(q)
    ang = a_t - a_s
    R = np.array([[np.cos(ang), -np.sin(ang), 0], [np.sin(ang), np.cos(ang), 0], [0, 0, 1]])
    c = q.mean(0); q = (q - c) @ R.T + c
    sc, ss = box(q); s = float(np.clip(np.mean(ts / np.maximum(ss, .01)), .4, 2.5))
    out = (q - sc) * s + tc
    r = check(T, slot, out, np.tile([0, 1, 0.], (len(out), 1))); r.update(roll_deg=round(float(np.degrees(ang)), 1), scale=round(s, 2))
    print(oid, r, flush=True); np.save(f'd2out_{oid}.npy', out)
