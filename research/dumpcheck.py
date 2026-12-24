import sys,os;sys.path.insert(0,os.path.dirname(__file__))
import numpy as np, tplmesh, csim
def quat(x,y,z,w):
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def nodes(path):
    N={}
    for line in open(path):
        p=line.rstrip('\n').split('\t')
        if len(p)<5: continue
        lp=list(map(float,p[2].split())); lr=list(map(float,p[3].split())); rp=list(map(float,p[4].split()))
        if p[0] not in N: N[p[0]]=(p[1],np.array(lp),quat(*lr),np.array(rp))
    return N
model,dump=sys.argv[1],sys.argv[2]
N=nodes(dump)
t=tplmesh.load(model)
# bone world (root space) from dumped locals
cache={}
def W(name):
    if name in cache: return cache[name]
    par,lp,R,rp=N[name]
    L=np.eye(4); L[:3,:3]=R; L[:3,3]=lp
    M=(W(par)@L) if par in N else L
    cache[name]=M; return M
far=[]
for i in range(t.nBones):
    nm=t.objs[i]['nm']
    if nm not in N: far.append((nm,'missing')); continue
    rp=N[nm][3]; mine=W(nm)[:3,3]
    if np.linalg.norm(rp-mine)>0.01: far.append((nm,'chain mismatch',rp,mine))
    if np.linalg.norm(rp)>4: far.append((nm,'far',rp))
print('bones',t.nBones,'issues',len(far)); print(far[:20])
import objview, hashlib
# bind (C#: hierarchy at MatLocal under SM2Facing = 180 deg about y)
def bindW(i, memo={}):
    if i in memo: return memo[i]
    p,R=csim.local_bind(t.mModel[i]); L=np.eye(4); L[:3,:3]=R; L[:3,3]=p
    par=t.objs[i].get('parent',-1)
    if 0<=par<len(t.objs) and t.objs[par]['nm'] in N: M=bindW(par)@L
    else: M=np.diag([-1.,1,-1,1])@L
    memo[i]=M; return M
facing=np.diag([-1.,1,-1,1])
def posedW(i):
    nm=t.objs[i]['nm']; return W(nm)
Mskin=[posedW(b)@np.linalg.inv(bindW(b)) for b in range(t.nBones)]
dumped={n:v for n,v,f in objview.load(sys.argv[3])}
L=[]
for s,o in tplmesh.lod0_splits(t, lambda o: not any(x in o['nm'] for x in ['gore','gibs','_02','_03','_04','whip','caps','parasite','addition'])):
    m=tplmesh.split_mesh(t,s)
    if 'w' not in m: continue
    v=m['pos']*np.array([-1,1,1]); vh=np.c_[v,np.ones(len(v))]
    out=np.zeros((len(v),3))
    for k in range(4):
        j=np.clip(m['j'][:,k],0,t.nBones-1)
        out+=m['w'][:,k:k+1]*np.einsum('nij,nj->ni',np.stack(Mskin)[j],vh)[:,:3]
    h=hashlib.md5(o['nm'].encode()).digest()
    L.append((out,m['idx'],(80+h[0]%170,80+h[1]%170,80+h[2]%170)))
    print(o['nm'], s['mtl'].get('shadingMtl_Tex'), 'mine bbox', out.min(0).round(2), out.max(0).round(2))
tplmesh.render(L, sys.argv[4], W=400,H=400,view='side')
