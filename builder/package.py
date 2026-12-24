"""preflight -> generate -> build -> zip.
  release/TitusDropsIn-<version>.zip   (BepInEx/plugins/TitusDropsIn/..., with a mod manager's manifest and icon)
Prints the archive's entries, size and sha256.  Usage: python -I builder/package.py [Space Marine 2 folder]"""
import os, sys, subprocess, zipfile, hashlib, json
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.abspath(os.path.join(HERE, '..')); PY = sys.executable
def run(args, **kw): print('>', ' '.join(args)); subprocess.run(args, check=True, **kw)
version = json.load(open(os.path.join(ROOT, 'release', 'mod.json')))['version']
run([PY, '-I', os.path.join(HERE, 'preflight.py')] + sys.argv[1:2])
run([PY, '-I', os.path.join(HERE, 'gen.py')])
dotnet = os.path.join(os.environ['LOCALAPPDATA'], 'Microsoft', 'dotnet-sdk', 'dotnet.exe')
env = dict(os.environ, DOTNET_ROOT=os.path.dirname(dotnet), DOTNET_CLI_TELEMETRY_OPTOUT='1')
run([dotnet, 'build', '-c', 'Release', '-nologo', '-v', 'q'], cwd=os.path.join(ROOT, 'src'), env=env)
dll = os.path.join(ROOT, 'src', 'bin', 'Release', 'netstandard2.1', 'TitusDropsIn.dll')
vgm = os.path.abspath(os.path.join(ROOT, '..', 'tools', 'vgmstream'))
name = 'TitusDropsIn-%s.zip' % version
mp = os.path.join(ROOT, 'release', 'manifest.json'); manifest = json.load(open(mp, encoding='utf-8'))
if manifest['version_number'] != version:
    manifest['version_number'] = version; open(mp, 'w', encoding='utf-8', newline='\n').write(json.dumps(manifest, indent=2) + '\n')
out = os.path.join(ROOT, 'release', name)
base = 'BepInEx/plugins/TitusDropsIn/'
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    z.write(mp, 'manifest.json'); z.write(os.path.join(ROOT, 'release', 'icon.png'), 'icon.png')   # (mod managers read these)
    z.write(os.path.join(ROOT, 'README.md'), 'README.md'); z.write(os.path.join(ROOT, 'CHANGELOG.md'), 'CHANGELOG.md')
    z.write(dll, base + 'TitusDropsIn.dll')
    z.write(os.path.join(ROOT, 'THIRD_PARTY.md'), base + 'THIRD_PARTY.md')
    for f in sorted(os.listdir(vgm)):
        if f.endswith(('.exe', '.dll')) or f in ('COPYING', 'README.md'):
            z.write(os.path.join(vgm, f), base + 'vgmstream/' + f)
data = open(out, 'rb').read()
print(json.dumps({'file': out, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest(),
                  'entries': [{'path': i.filename, 'size': i.file_size} for i in zipfile.ZipFile(out).infolist()]}, indent=1))
