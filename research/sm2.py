import zipfile,json,os,struct
ROOT="V:/SteamLibrary/steamapps/common/Space Marine 2/client_pc/root/paks"
_idx=None;_z={}
def idx():
  global _idx
  if _idx is None: _idx=json.load(open(os.path.join(os.path.dirname(__file__),'pak_index.json')))
  return _idx
def read(name):
  p=idx()[name][0]
  if p not in _z: _z[p]=zipfile.ZipFile(os.path.join(ROOT,p))
  return _z[p].read(name)
def find(pred): return [k for k in idx() if pred(k)]
