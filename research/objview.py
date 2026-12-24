import sys,os,hashlib;sys.path.insert(0,os.path.dirname(__file__))
import numpy as np, tplmesh
def load(p):
    parts=[];V=[];F=[];name=None;base=0
    for line in open(p):
        if line.startswith('o '):
            if name is not None: parts.append((name,np.array(V,float).reshape(-1,3),np.array(F,int).reshape(-1,3)-1-base))
            name=line[2:].strip(); base+=len(V)//3; V=[];F=[]
        elif line.startswith('v '): V+=list(map(float,line.split()[1:4]))
        elif line.startswith('f '): F+=list(map(int,line.split()[1:4]))
    if name is not None: parts.append((name,np.array(V,float).reshape(-1,3),np.array(F,int).reshape(-1,3)-1-base))
    return parts
if __name__=='__main__':
    L=[]
    for n,v,f in load(sys.argv[1]):
        h=hashlib.md5(n.encode()).digest(); print(n,len(v),v.min(0).round(2),v.max(0).round(2))
        L.append((v,f,(80+h[0]%170,80+h[1]%170,80+h[2]%170)))
    tplmesh.render(L,sys.argv[2],W=400,H=400,view=sys.argv[3] if len(sys.argv)>3 else 'side')
