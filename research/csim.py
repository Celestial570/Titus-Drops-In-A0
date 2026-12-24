# Replays the C# (Unity-side) conversion in numpy: mirrored x, column-vector matrices.
import sys,os,hashlib;sys.path.insert(0,os.path.dirname(__file__))
import numpy as np, sani, tplmesh, pose
S=np.diag([-1.,1,1])
def qmat(q): return pose.qmat(q)
def lookrot(fwd,up):
    f=fwd/np.linalg.norm(fwd); r=np.cross(up,f); r/=np.linalg.norm(r); u=np.cross(f,r)
    return np.stack([r,u,f],1)  # columns right, up, forward (Unity)
def local_bind(m):
    m=np.array(m)
    p=np.array([-m[12],m[13],m[14]])
    R=lookrot(np.array([-m[8],m[9],m[10]]),np.array([-m[4],m[5],m[6]]))
    return p,R
def mrp(v):
    n2=(v**2).sum(); d=1+n2; q=np.array([2*v[0]/d,2*v[1]/d,2*v[2]/d,(1-n2)/d])
    return np.array([q[0],-q[1],-q[2],q[3]])
def run(model,clip,frame,flip=True):
    t=tplmesh.load(model); c=sani.load(clip)
    n=len(t.objs)
    # clip locals in unity convention (as Sani.cs)
    fixP={c.names[ch]:np.array([-v[0],v[1],v[2]]) for ch,v in zip(c.fixPos,c.fixPosV)}
    fixR={c.names[ch]:qmat(mrp(v)) for ch,v in zip(c.fixRot,c.fixRotV)}
    for i,ch in enumerate(c.animPos): v=c.animPosV[frame,i]; fixP[c.names[ch]]=np.array([-v[0],v[1],v[2]])
    for i,ch in enumerate(c.animRot): fixR[c.names[ch]]=qmat(mrp(c.animRotV[frame,i]))
    def world(anim):
        W=[None]*n
        def get(i):
            if W[i] is not None: return W[i]
            o=t.objs[i]; p,R=local_bind(t.mModel[i])
            nm=o['nm']
            if anim and nm not in ('ROOT','Trajectory','CharacterWorldSpaceTM'):
                if nm in fixP: p=fixP[nm]
                if nm in fixR: R=fixR[nm]
            L=np.eye(4); L[:3,:3]=R; L[:3,3]=p
            par=o.get('parent',-1)
            Wp=get(par) if 0<=par<n else (np.diag([1.,1,1,1]) if not flip else np.diag([-1.,1,-1,1]))
            W[i]=Wp@L; return W[i]
        for i in range(n): get(i)
        return W
    Wb=world(False); Wa=world(True)
    L=[]
    for s,o in tplmesh.lod0_splits(t, lambda o: not any(x in o['nm'] for x in ['gore','gibs','helmet','_02','_03','_04','whip','caps'])):
        m=tplmesh.split_mesh(t,s)
        if 'w' not in m: continue
        v=m['pos']*np.array([-1,1,1]); vh=np.c_[v,np.ones(len(v))]
        out=np.zeros((len(v),3))
        for k in range(4):
            j=m["j"][:,k]
            M=np.stack([Wa[b]@np.linalg.inv(Wb[b]) for b in range(n)])
            out+=m['w'][:,k:k+1]*np.einsum('nij,nj->ni',M[j],vh)[:,:3]
        h=hashlib.md5(o['nm'].encode()).digest()
        L.append((out*np.array([-1,1,1]),m['idx'],(80+h[0]%170,80+h[1]%170,80+h[2]%170)))
    return L
if __name__=='__main__':
    model,clip,fr,out=sys.argv[1],sys.argv[2],int(sys.argv[3]),sys.argv[4]
    tplmesh.render(run(model,clip,fr,False),out,W=300,H=300,view='side')
