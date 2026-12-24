import sys, numpy as np
sys.path.insert(0, '.')
from fit import titus, Grid
T = titus()
def box(p):
    lo = np.percentile(p, 1, axis=0); hi = np.percentile(p, 99, axis=0); return (lo + hi) / 2, hi - lo, lo, hi
bp = np.load('d2src_D2_BACKPACK.npy'); sc, ss, slo, shi = box(bp); tc, ts, tlo, thi = box(T['backpack'][0])
s = float(np.clip(ts[1] / ss[1], .4, 2.5))
M = lambda q: np.c_[(q[:, 0] - sc[0]) * s + tc[0], (q[:, 1] - sc[1]) * s + tc[1], (q[:, 2] - shi[2]) * s + thi[2]]
kp = np.concatenate([T[k][0] for k in T]); kn = np.concatenate([T[k][1] for k in T]); G = Grid(kp, kn)
head = T['helmet'][0]
print('titus head y', head[:, 1].min().round(2), head[:, 1].max().round(2), 'z', head[:, 2].min().round(2), head[:, 2].max().round(2), '; backpack', tlo.round(2), thi.round(2))
for oid in ('D2_IRON_HALO', 'D2_HALO_HADRIAN', 'D2_HALO_SKULL'):
    out = M(np.load(f'd2src_{oid}.npy'))
    ins = sum(1 for q in out if (lambda j: j[0] is not None and np.dot(q - kp[j[0]], kn[j[0]]) < -0.012)(G.near(q, 0.08)))
    print(oid, 'y', out[:, 1].min().round(2), out[:, 1].max().round(2), 'z', out[:, 2].min().round(2), out[:, 2].max().round(2), 'x', out[:, 0].min().round(2), out[:, 0].max().round(2), 'inside', round(ins / len(out), 3))
    np.save(f'd2out_{oid}.npy', out)
