import sys, numpy as np
sys.path.insert(0, '.')
from fit import *
T = titus(); cls = sys.argv[1]; slot = sys.argv[2]
g = lambda s: f'{cls}_{s}_grp'
sets = {
 'torso': [f'{cls}_torso_base', 'torso_chest', 'torso_chest1', 'torso_chest2', 'torso_chest3', 'torso_chest4', 'torso_chest5', 'torso_l_pauldron', 'torso_r_pauldron', 'torso_l_gauntlet', 'torso_r_gauntlet', g('cuirasse_01'), g('neck_01')],
 'arms': [g('arm_L_01'), g('arm_R_01'), g('hand_L_01'), g('hand_R_01')],
}
names = sets[slot]
if cls == 'titus': p, n = T[slot]
else:
    G = meshes('cc_sm_constructor_' + cls, lambda nm: nm if nm in names else None)
    ps = [G[x] for x in names if x in G]; p = np.concatenate([a for a, b in ps]); n = np.concatenate([b for a, b in ps])
qp, qn = sample(p, n, 3000)
for other in [s for s in T if s != slot]:
    K = Grid(*T[other]); over = inside = 0
    for q in qp:
        j, d = K.near(q, 0.03)
        if j is None: continue
        s = np.dot(q - K.p[j], K.n[j])
        if s > 0.004: over += 1
        elif s < -0.004: inside += 1
    if over + inside: print(cls, slot, 'vs', other, 'over', round(over / len(qp), 3), 'inside', round(inside / len(qp), 3))
# height profile of the option below Titus's torso bottom (1.13)
print(cls, 'share of vertices below y 1.13:', round(float((p[:, 1] < 1.13).mean()), 3))
