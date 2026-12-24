import sys, numpy as np
sys.path.insert(0, '.')
from fit import *
T = titus(); cls = sys.argv[1]
g = lambda s: f'{cls}_{s}_grp'
torso = [f'{cls}_torso_base', 'torso_chest', 'torso_chest1', 'torso_chest2', 'torso_chest3', 'torso_chest4', 'torso_chest5', 'torso_l_pauldron', 'torso_r_pauldron', 'torso_l_gauntlet', 'torso_r_gauntlet', g('cuirasse_01'), g('neck_01')]
arms = [g('arm_L_01'), g('arm_R_01')]
G = meshes('cc_sm_constructor_' + cls, lambda nm: nm if nm in torso + arms else None)
tp, tn = T['torso']; m = np.abs(tp[:, 0]) > 0.5; up, un = sample(tp[m], tn[m], 1500)
kept = np.concatenate([T[s][0] for s in T if s != 'torso']); K = Grid(kept, kept)
for label, names in [('torso', torso), ('torso+upperarms', torso + arms)]:
    ps = [G[x] for x in names if x in G]; p = np.concatenate([a for a, b in ps]); O = Grid(p, p)
    for r in (0.03, 0.06):
        cov = sum(1 for q in up if O.near(q, r)[0] is not None or K.near(q, r)[0] is not None)
        print(cls, label, 'upper-arm area covered within', r, round(cov / len(up), 3))
