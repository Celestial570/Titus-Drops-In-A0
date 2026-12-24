import sys,os,collections;sys.path.insert(0,os.path.dirname(__file__))
import numpy as np, tplmesh, csim, sani
def analyse(model,clip,fr):
    t=tplmesh.load(model); c=sani.load(clip); n=len(t.objs)
    fixP={c.names[ch]:np.array([-v[0],v[1],v[2]]) for ch,v in zip(c.fixPos,c.fixPosV)}
    fixR={c.names[ch]:csim.qmat(csim.mrp(v)) for ch,v in zip(c.fixRot,c.fixRotV)}
    for i,ch in enumerate(c.animPos): v=c.animPosV[fr,i]; fixP[c.names[ch]]=np.array([-v[0],v[1],v[2]])
    for i,ch in enumerate(c.animRot): fixR[c.names[ch]]=csim.qmat(csim.mrp(c.animRotV[fr,i]))
    def chain(anim):
        W={}
        def get(i):
            if i in W: return W[i]
            o=t.objs[i]; p,R=csim.local_bind(t.mModel[i]); nm=o['nm']
            if anim and nm not in('ROOT','Trajectory'):
                if nm in fixP: p=fixP[nm]
                if nm in fixR: R=fixR[nm]
            L=np.eye(4); L[:3,:3]=R; L[:3,3]=p; par=o.get('parent',-1)
            W[i]=(get(par) if 0<=par<n else np.eye(4))@L; return W[i]
        return [get(i) for i in range(n)]
    Wa=chain(True); Wb=chain(False); M=np.stack([a@np.linalg.inv(b) for a,b in zip(Wa,Wb)])
    cnt=collections.Counter()
    for s,o in tplmesh.lod0_splits(t):
        m=tplmesh.split_mesh(t,s)
        if 'w' not in m: continue
        v=m['pos']*np.array([-1,1,1]); vh=np.c_[v,np.ones(len(v))]
        out=sum(m['w'][:,k:k+1]*np.einsum('nij,nj->ni',M[m['j'][:,k]],vh)[:,:3] for k in range(4))
        f=m['idx']; ok=(f>=0).all(1)&(f<len(v)).all(1); f=f[ok]
        e=np.linalg.norm(out[f]-out[np.roll(f,1,axis=1)],axis=2).max(1)
        for tri in f[e>0.3]:
            for vi in tri:
                b=m['j'][vi][np.argmax(m['w'][vi])]; cnt[t.objs[b]['nm']]+=1
    return cnt, fixR, t
if __name__=='__main__':
    cnt,_,_=analyse(sys.argv[1],sys.argv[2],int(sys.argv[3]))
    print(cnt.most_common(15))
