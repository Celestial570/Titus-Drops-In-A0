import sys, numpy as np
sys.path.insert(0, '.')
from fit import *
T = titus(); cls = sys.argv[1]
g = lambda s: f'{cls}_{s}_grp'
legs = [g('knee_L_01'), g('knee_R_01'), g('shin_L_01'), g('shin_R_01'), g('boot_L_01'), g('boot_R_01'), 'torso_r_greave', 'torso_l_greaver', 'torso_l_greave', g('belt_base'), g('side_plate_L_01'), g('side_plate_R_01')]
core = [f'{cls}_torso_base']
want = set(legs + core)
G = meshes('cc_sm_constructor_' + cls, lambda nm: nm if nm in want else None)
kp = np.concatenate([T[s][0] for s in T if s != 'legs']); K = Grid(kp, kp, 0.05)
dp, dn = sample(*T['legs'], k=1500, seed=2)
for label, names in [('legs', legs), ('legs+core', legs + core)]:
    ps = [G[n] for n in names if n in G]; p = np.concatenate([a for a, b in ps]); O = Grid(p, p, 0.05)
    for r in (0.04, 0.08, 0.12):
        # a removed vertex is a hole if nothing (new or kept) lies within r of it, looking inward (behind the old surface)
        holes = 0
        for q, nq in zip(dp, dn):
            ok = False
            for Gd in (O, K):
                j, d = Gd.near(q - nq * r * 0.5, r)
                if j is not None: ok = True; break
            if not ok: holes += 1
        print(cls, label, 'r', r, 'holes', round(holes / len(dp), 3))
