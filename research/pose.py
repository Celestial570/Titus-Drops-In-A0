import sys,os;sys.path.insert(0,os.path.dirname(__file__))
import sani,tplmesh,numpy as np
def qmat(q):
    x,y,z,w=q
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def world_mats(t,fl,conv):
    n=len(t.objs); W=[None]*n
    def get(i):
        if W[i] is not None: return W[i]
        o=t.objs[i]; nm=o['nm']; p=o.get('parent',-1)
        if i>=t.nBones or nm not in fl:
            L=np.array(t.mModel[i]).reshape(4,4)
        else:
            L=np.array(t.mModel[i]).reshape(4,4).copy()
            pos,q=fl[nm]
            if q is not None:
                q=np.array(q)*np.array(conv['sign']+[1])
                m=qmat(q); L[:3,:3]=m.T if conv['tr'] else m
            if pos is not None: L[3,:3]=pos
        W[i]= L if p<0 or p>=n else L@get(p)
        return W[i]
    for i in range(n): get(i)
    return W
def skin(t,W,s,m):
    pos=np.c_[m['pos'],np.ones(len(m['pos']))]
    out=np.zeros((len(pos),3))
    for k in range(4):
        j=m['j'][:,k]; w=m['w'][:,k]
        S=np.stack([np.array(t.invBind[jj]).reshape(4,4)@W[jj] if jj<t.nBones else np.eye(4) for jj in range(t.nBones)])
        out+= w[:,None]*np.einsum('ni,nij->nj',pos,S[np.clip(j,0,t.nBones-1)])[:,:3]
    return out
