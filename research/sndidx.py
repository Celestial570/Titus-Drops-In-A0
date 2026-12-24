import sys,os,struct,re;sys.path.insert(0,os.path.dirname(__file__))
import sm2
def header(name):
    b=sm2.read(f'sounds/desktop/{name}.header'); p=0
    n=struct.unpack_from('<I',b,0)[0]; p=4; out=[]
    for _ in range(n):
        l=struct.unpack_from('<I',b,p)[0]; p+=4; nm=b[p:p+l].decode('latin1'); p+=l
        off,sz=struct.unpack_from('<QQ',b,p); p+=16; out.append((nm,off,sz))
    return out
