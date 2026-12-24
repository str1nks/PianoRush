"""Build the single-file distribution with Python 3.11 x64 on Windows."""
import pathlib, shutil, sys, zipfile, subprocess, hashlib, os
P = pathlib.Path
assert sys.version_info[:2] == (3,11)
py = P(sys.base_prefix)
ff = P(shutil.which('ffmpeg')).parent
dest = P('tests/release')
dest.mkdir(parents=True,exist_ok=True)
payload = dest/'package.zip'
with zipfile.ZipFile(payload,'w',zipfile.ZIP_DEFLATED,compresslevel=2) as z:
    for root,dirs,target in [(P('analysis'),['runtime','models'],'analysis'),(py,['DLLs','Lib'],'python')]:
        for d in dirs:
            for f in (root/d).rglob('*'):
                rel=f.relative_to(root)
                if set(rel.parts)&{'__pycache__','site-packages','bin','idlelib','tkinter','test','tests','ensurepip'}: continue
                if f.is_file() and f.suffix not in {'.pyc','.whl','.pdb'}:
                    z.write(f,P(target)/rel)
    for f in ['separate.py','transcribe.py','requirements.txt']:
        z.write('analysis/'+f)
    for f in ['python.exe','python3.dll','python311.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt']:
        z.write(py/f,'python/'+f)
    for f in ['ffmpeg.exe','ffprobe.exe']:
        z.write(ff/f,f)
    for f in ['LICENSE','README.txt']:
        z.write(ff.parent/f,'ffmpeg-'+f)
    for f in ['LICENSE','README.md']: z.write(f)
print(payload.stat().st_size,flush=True)
with payload.open('rb') as stream:
    key=hashlib.file_digest(stream,'sha256').hexdigest()[:20]
subprocess.run([os.environ['WINDIR']+r'\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64','/unsafe+','/optimize+','/target:winexe','/win32manifest:app.manifest','/codepage:65001','/define:PORTABLE','/r:System.IO.Compression.dll','/resource:assets/hit.wav,Hit.wav',f'/resource:{payload},Bundle-{key}', '/out:tests/release/PianoRush.exe',*map(str,P('src').glob('*.cs'))], check=True)
