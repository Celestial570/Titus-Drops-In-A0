import os, sys, collections
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import tplmesh
name = sys.argv[1]
t = tplmesh.load(name)
objs = t.objs; n = len(objs)
par = [o.get('parent') if isinstance(o.get('parent'), int) and 0 <= o.get('parent') < n and o.get('parent') != i else None for i, o in enumerate(objs)]
kids = collections.defaultdict(list)
for i, p in enumerate(par): kids[p].append(i)
tri = collections.Counter()
for s, o in tplmesh.lod0_splits(t):
    i = s['owner']; k = 0
    while i is not None and k < 64: tri[i] += s['nf']; i = par[i]; k += 1
def walk(i, d):
    o = objs[i]; show = tri[i] > 0 and o['nm']
    if show: print('  ' * d + f"{o['nm']} [{tri[i]}]")
    for c in kids[i]:
        if tri[c] > 0: walk(c, d + (1 if show else 0))
for r in kids[None]: walk(r, 0)
