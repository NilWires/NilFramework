"""Installer integrity, path traversal, non-overwrite and paths with spaces."""
import argparse,hashlib,importlib.util,json
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve();repo=Path(__file__).resolve().parents[1]
if out.is_relative_to(repo) or out.exists():p.error('Use a new external directory')
out.mkdir(parents=True);spec=importlib.util.spec_from_file_location('installer',repo/'tooling/install-sdk.py');m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
source=out/'source SDK';source.mkdir();(source/'tools').mkdir();(source/'tools/test.txt').write_bytes(b'known bytes')
manifest={'format':1,'baseCommit':'test','files':{'tools/test.txt':hashlib.sha256(b'known bytes').hexdigest()}}
def write(): (source/'sdk-manifest.json').write_text(json.dumps(manifest))
def rejected(fn):
 try:fn()
 except ValueError:return
 raise AssertionError('Unsafe action accepted')
write();dest=out/'installed SDK';m.install(source,dest);assert m.verify(dest)==manifest
rejected(lambda:m.install(source,dest));assert (dest/'tools/test.txt').read_bytes()==b'known bytes'
(source/'tools/test.txt').write_bytes(b'tampered');rejected(lambda:m.install(source,out/'not created'));assert not (out/'not created').exists()
(source/'tools/test.txt').write_bytes(b'known bytes')
for name in ['../escape','/absolute','C:/absolute','tools\\escape']:
 manifest['files']={name:'0'*64};write();rejected(lambda:m.verify(source))
print('PASS installer integrity, traversal refusal, existing destination preserved, paths with spaces')
