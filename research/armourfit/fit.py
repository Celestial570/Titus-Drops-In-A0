# Offline fit check: SM2 option pieces against Titus's kept armour, bind pose (tpl space).
import sys, json, collections, pickle, os, numpy as np
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import tplmesh
HERE = os.path.dirname(os.path.abspath(__file__))
EXC = ['helmet', 'pre_order', 'stamp_R_01_SIM', 'stamp_R_02_SIM', 'stamp_R_03_SIM', 'cloth_stamp_leg_SIM']
TITUS_SLOT = {'head_01': 'helmet', 'titus_torso_01': 'torso', 'titus_sholder_armor_L_01': 'pauldronL', 'titus_sholder_armor_R_01': 'pauldronR',
              'titus_hand_L_01': 'arms', 'titus_hand_R_01': 'arms', 'backpack': 'backpack', 'titus_legs_01': 'legs', 'cloth_stamp_leg': 'legs',
              'tbrd_01_bck_REND': 'tabard', 'tbrd_01_bck_SIM_02': 'tabard', 'tbrd_01_frnt_REND': 'tabard', 'tbrd_01_frnt_SIM_02': 'tabard',
              'stamp_R_01_REND': 'pauldronR', 'stamp_R_02_REND': 'pauldronR', 'stamp_R_03_REND': 'pauldronR'}

def meshes(name, keyfn):
    t = tplmesh.load(name); objs = t.objs; n = len(objs)
    par = [o.get('parent') if isinstance(o.get('parent'), int) and 0 <= o.get('parent') < n and o.get('parent') != i else None for i, o in enumerate(objs)]
    out = collections.defaultdict(list)
    for s, o in tplmesh.lod0_splits(t):
        i = s['owner']; key = None; k = 0
        while i is not None and k < 64:
            key = keyfn(objs[i]['nm'])
            if key: break
            i = par[i]; k += 1
        if not key: continue
        m = tplmesh.split_mesh(t, s)
        p = m['pos'].astype(np.float64); f = m['idx']
        f = f[(f >= 0).all(1) & (f < len(p)).all(1)]
        nrm = np.zeros_like(p)
        fn = np.cross(p[f[:, 1]] - p[f[:, 0]], p[f[:, 2]] - p[f[:, 0]])
        for c in range(3): np.add.at(nrm, f[:, c], fn)
        nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-12)
        out[key].append((p, nrm))
    return {k: (np.concatenate([a for a, b in v]), np.concatenate([b for a, b in v])) for k, v in out.items()}

def titus():
    cache = os.path.join(HERE, 'titus.pkl')
    if os.path.exists(cache): return pickle.load(open(cache, 'rb'))
    def key(nm):
        if not nm or any(e in nm for e in EXC): return None
        return TITUS_SLOT.get(nm)
    d = meshes('cc_titus', key)
    pickle.dump(d, open(cache, 'wb')); return d

class Grid:
    def __init__(self, p, n, cell=0.03):
        self.p, self.n, self.c = p, n, cell
        k = np.floor(p / cell).astype(np.int64)
        self.d = collections.defaultdict(list)
        for i, kk in enumerate(map(tuple, k)): self.d[kk].append(i)
        self.d = {kk: np.array(v) for kk, v in self.d.items()}
    def near(self, q, r=0.06):
        k = tuple(np.floor(q / self.c).astype(np.int64)); best = None; bd = r
        R = int(np.ceil(r / self.c))
        for dx in range(-R, R + 1):
            for dy in range(-R, R + 1):
                for dz in range(-R, R + 1):
                    ids = self.d.get((k[0] + dx, k[1] + dy, k[2] + dz))
                    if ids is None: continue
                    dd = np.linalg.norm(self.p[ids] - q, axis=1); j = dd.argmin()
                    if dd[j] < bd: bd, best = dd[j], ids[j]
        return best, bd

def sample(p, n, k=2500, seed=1):
    if len(p) <= k: return p, n
    i = np.random.default_rng(seed).choice(len(p), k, replace=False); return p[i], n[i]

def check(T, slot, opt_p, opt_n):
    kept = [T[s] for s in T if s != slot]
    kp = np.concatenate([a for a, b in kept]); kn = np.concatenate([b for a, b in kept])
    G = Grid(kp, kn)
    qp, qn = sample(opt_p, opt_n)
    inside = 0; near = 0
    for q in qp:
        j, d = G.near(q, 0.08)
        if j is None: continue
        near += 1
        if np.dot(q - kp[j], kn[j]) < -0.012: inside += 1
    # coverage of the removed piece: default vertices with an option or kept vertex within 3 cm
    dp, dn = sample(*T[slot], k=1500, seed=2)
    O = Grid(opt_p, opt_n)
    cov = 0
    for q in dp:
        j, d = O.near(q, 0.04)
        if j is not None: cov += 1; continue
        j, d = G.near(q, 0.03)
        if j is not None: cov += 1
    return dict(inside=round(inside / max(1, len(qp)), 3), touching=round(near / max(1, len(qp)), 3), covered=round(cov / max(1, len(dp)), 3), n=len(opt_p))

if __name__ == '__main__':
    model = sys.argv[1]; cands = json.load(open(os.path.join(HERE, "cands.json"))).get(model, {})
    T = titus()
    if model == 'titus_self':
        print(json.dumps({s: check(T, s, *T[s]) for s in T})); sys.exit()
    want = {}
    for oid, (slot, roots, excl) in cands.items():
        for r in roots: want.setdefault(r, []).append(oid)
    groups = meshes(model, lambda nm: nm if nm in want else None)
    res = {}
    for oid, (slot, roots, excl) in cands.items():
        parts = []
        for r in roots:
            if r in groups: parts.append(groups[r])
        if not parts: res[oid] = dict(slot=slot, missing=True); continue
        p = np.concatenate([a for a, b in parts]); n = np.concatenate([b for a, b in parts])
        r = check(T, slot, p, n); r['slot'] = slot; res[oid] = r
        print(oid, r, flush=True)
    json.dump(res, open(os.path.join(HERE, 'fit_' + model + '.json'), 'w'), indent=1)
