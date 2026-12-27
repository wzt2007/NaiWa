from pathlib import Path
import urllib.request,json,hashlib,zipfile,concurrent.futures
root=Path(__file__).resolve().parent.parent
cache=root/'downloads';cache.mkdir(exist_ok=True)
engine=root/'local-engine';engine.mkdir(exist_ok=True)
def get(url,name,sha=None):
 p=cache/name
 if not p.exists():
  with urllib.request.urlopen(url,timeout=90) as src,open(str(p)+'.part','wb') as dst:
   while True:
    b=src.read(1024*1024)
    if not b:break
    dst.write(b)
  Path(str(p)+'.part').replace(p)
 if sha and hashlib.sha256(p.read_bytes()).hexdigest()!=sha:raise ValueError('Checksum '+name)
 print(name,p.stat().st_size,flush=True);return p
rev='4de13258303883538bd53b696b452bf8099f0858'
jobs=[('https://huggingface.co/Xenova/bge-m3/resolve/'+rev+'/onnx/model_quantized.onnx','model.onnx','0826f8c1ab9edf1801db86c61919d4d108e8bfc0b809ec823ad366882ff0b77d'),('https://huggingface.co/Xenova/bge-m3/resolve/'+rev+'/tokenizer.json','tokenizer.json',None),('https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip','python.zip',None)]
for package,version in [('onnxruntime','1.20.1'),('numpy','1.26.4'),('tokenizers','0.21.0')]:
 d=json.load(urllib.request.urlopen('https://pypi.org/pypi/'+package+'/'+version+'/json'))
 f=next(f for f in d['urls'] if 'win_amd64.whl' in f['filename'] and ('cp311' in f['filename'] or 'cp39-abi3' in f['filename']))
 jobs.append((f['url'],f['filename'],f['digests']['sha256']))
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:paths=list(pool.map(lambda x:get(*x),jobs))
for p in paths:
 if p.suffix in ('.whl','.zip'):
  with zipfile.ZipFile(p) as z:z.extractall(engine)
 else:
  import shutil;shutil.copy2(p,engine/p.name)
(engine/'python311._pth').write_text('python311.zip\n.\n',encoding='utf8')
manifest={p.relative_to(engine).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in engine.rglob('*') if p.is_file()}
(root/'Source'/'LocalEngineManifest.json').write_text(json.dumps(manifest),encoding='utf8')
print('Assets ready',flush=True)

import shutil
shutil.copy2(root/'Source'/'LocalEmbeddingWorker.py',engine/'LocalEmbeddingWorker.py')
shutil.copy2(root/'Source'/'LocalModelLicense.txt',engine/'MODEL-LICENSE.txt')
shutil.copy2(root/'Source'/'LocalModelNotice.txt',engine/'MODEL-NOTICE.txt')
manifest={p.relative_to(engine).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in engine.rglob('*') if p.is_file()}
(root/'Source'/'LocalEngineManifest.json').write_text(json.dumps(manifest),encoding='utf8')
with zipfile.ZipFile(root/'local-engine.zip','w',zipfile.ZIP_DEFLATED,compresslevel=1) as z:
 for p in sorted(engine.rglob('*')):
  if p.is_file():z.write(p,p.relative_to(engine).as_posix())
