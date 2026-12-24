import zipfile,os,sys,json
root=sys.argv[1]; out={}
for dp,dn,fn in os.walk(root):
  for f in fn:
    if f.endswith('.pak'):
      p=os.path.join(dp,f)
      try:
        z=zipfile.ZipFile(p)
        for i in z.infolist(): out[i.filename]=[os.path.relpath(p,root),i.file_size,i.compress_type]
      except Exception as e: print('ERR',p,e)
json.dump(out,open('pak_index.json','w'))
print(len(out))
