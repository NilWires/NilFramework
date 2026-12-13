"""Verify optional decoder inputs; no downloads or upstream build execution."""
import argparse,hashlib,json
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);a=p.parse_args()
manifest=Path(__file__).resolve().parents[1]/'tests/compatibility/bearssl-decoders.lock.json'
lock=json.loads(manifest.read_text());root=a.root.resolve()
for item in lock['files']:
 path=root/item['path'];data=path.read_bytes()
 if len(data)!=item['bytes'] or hashlib.sha256(data).hexdigest()!=item['sha256']:raise ValueError('Pinned decoder input mismatch: '+item['path'])
print('Verified optional BearSSL decoder source closure: '+lock['commit'])
