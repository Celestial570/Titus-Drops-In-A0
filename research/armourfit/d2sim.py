import sys, os, json, numpy as np, pickle
sys.path.insert(0, '.'); sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'dow2'))
from fit import *
import model as d2
from sga import Sga
import glob
HERE = os.path.dirname(os.path.abspath(__file__))
rows = [r for r in json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'sheets', 'titusArmour.json')))['rows'] if r['source'] == 'dow2']
T = titus()
# Titus bones (model space) and his own helmet, cached
cache = os.path.join(HERE, 'titus_extra.pkl')
if os.path.exists(cache): bones, helm = pickle.load(open(cache, 'rb'))
else:
    import tplmesh
    t = tplmesh.load('cc_titus'); bones = {}
    for i, o in enumerate(t.objs):
        if o['nm'] in ('HEAD', 'BACKup', 'powerplant_backpack', 'shoulder_skinned_L', 'shoulder_skinned_R') and i < len(t.mModel):
            m = np.array(t.mModel[i]).reshape(4, 4); bones[o['nm']] = m
    helm = meshes('cc_titus', lambda nm: nm if nm == 'helmet_01' else None)['helmet_01']
    pickle.dump((bones, helm), open(cache, 'wb'))
for k, m in bones.items(): print('bone', k, 'row3', m[3, :3].round(3), 'col3', m[:3, 3].round(3))
idx = {}
for an in d2.ART:
    try: a = Sga(an)
    except Exception: continue
    for p in a.entries: idx.setdefault(p.lower(), an)
def box(p):
    lo = np.percentile(p, 1, axis=0); hi = np.percentile(p, 99, axis=0); return (lo + hi) / 2, hi - lo, lo, hi
res = {}
for r in rows:
    an = idx.get(r['model'].lower())
    if not an: print(r['id'], 'MISSING'); continue
    m = d2.load(an, r['model']); W = m.world(); bi = m.bone_index(); want = set(r['bones'].split(','))
    P = []; N = []; F = []; base = 0; srcBone = None
    for t in m.trims:
        if t.lod != 0 or t.state != 'healthy' or not t.skin: continue
        idx4, w = t.bone_weights(); v = d2.skin_to_world(t)
        dom = [t.skin[idx4[i, np.argmax(w[i])]][0] if idx4[i, np.argmax(w[i])] < len(t.skin) else '' for i in range(t.vcount)]
        keep = np.array([d in want for d in dom])
        f = t.indices.reshape(-1, 3); f = f[keep[f].all(1)]
        if len(f) == 0: continue
        used = np.unique(f); P.append(v[used]); remap = -np.ones(t.vcount, int); remap[used] = np.arange(len(used)) + base; F.append(remap[f]); base += len(used)
        if srcBone is None:
            nm = dom[used[0]]; srcBone = np.array(W[bi[nm]][1]) if nm in bi else None
    if not P: print(r['id'], 'NO TRIANGLES'); continue
    p = np.concatenate(P)
    # DoW II -> Unity: x mirrored.  Titus tpl -> Unity: x mirrored too, so compare both in tpl axes (= DoW II axes un-mirrored)
    sc, ss, slo, shi = box(p)
    if r['fit'] != 'bone':
        tp = helm[0] if r['fitTo'] == 'TITUS_HELMET' else T[r['slot']][0]
        tc, ts, tlo, thi = box(tp)
        mirror = abs(tc[0]) > 0.05 and abs(sc[0]) > 0.05 and np.sign(tc[0]) != np.sign(sc[0])
        q = p.copy()
        if mirror: q[:, 0] *= -1; sc = sc.copy(); sc[0] *= -1; slo, shi = slo.copy(), shi.copy(); slo[0], shi[0] = -shi[0], -slo[0]
        if r['fit'] == 'box': s = np.mean(ts / np.maximum(ss, 0.01)) * r['fitScale']
        else: s = ts[1] / max(ss[1], 0.01) * r['fitScale']
        s = float(np.clip(s, 0.4, 2.5))
        if r['fit'] == 'back':
            # Unity z is tpl z (only x mirrors); the side against the body is the max z
            out = np.c_[(q[:, 0] - sc[0]) * s + tc[0], (q[:, 1] - sc[1]) * s + tc[1], (q[:, 2] - shi[2]) * s + thi[2]]
        else: out = (q - sc) * s + tc
    else:
        tb = bones[r['bone']]; tpos = tb[3, :3] if abs(tb[3, 3] - 1) < 1e-3 and np.linalg.norm(tb[3, :3]) > 0.1 else tb[:3, 3]
        s = r['fitScale']; out = (p - srcBone) * s + tpos; mirror = False
    n = np.tile([0, 1, 0], (len(out), 1)).astype(float)
    slot = r['slot']
    if r['keepBase']:
        # an add-on: only clipping into anything of Titus
        kp = np.concatenate([T[k][0] for k in T]); kn = np.concatenate([T[k][1] for k in T]); G = Grid(kp, kn)
        ins = sum(1 for q in out if (lambda j: j[0] is not None and np.dot(q - kp[j[0]], kn[j[0]]) < -0.012)(G.near(q, 0.08)))
        r2 = dict(inside=round(ins / len(out), 3))
    else:
        r2 = check(T, slot, out, n)
    r2.update(scale=round(s, 2), mirror=bool(mirror), centre=out.mean(0).round(2).tolist(), n=len(out))
    res[r['id']] = r2; print(r['id'], r2, flush=True)
    np.save(os.path.join(HERE, 'd2out_' + r['id'] + '.npy'), out); np.save(os.path.join(HERE, 'd2src_' + r['id'] + '.npy'), p); np.save(os.path.join(HERE, 'd2tri_' + r['id'] + '.npy'), np.concatenate(F))
json.dump(res, open(os.path.join(HERE, 'fit_dow2.json'), 'w'), indent=1)
