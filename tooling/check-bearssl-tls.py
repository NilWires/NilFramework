"""Verify pinned optional TLS source/archive inputs without loading native code."""
import argparse,hashlib,json
from pathlib import Path
from bearssl_tls import DEFINES,REPO
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--root',type=Path,required=True);p.add_argument('--archive',type=Path,required=True);p.add_argument('--target',choices=['model-host','model-arm','rp2350'],required=True);a=p.parse_args()
lock=json.loads((REPO/'tests/compatibility/bearssl-tls.lock.json').read_text())
for item in lock['files']:
 if hashlib.sha256((a.root/item['path']).read_bytes()).hexdigest()!=item['sha256']:raise ValueError('Pinned TLS source mismatch: '+item['path'])
report=json.loads((a.archive.parent/'report.json').read_text());expected='host' if a.target=='model-host' else 'arm'
if report['result']!='pass' or report['architecture']!=expected or report['sourceCommit']!=lock['commit'] or report['portableDefines']!=DEFINES or report['archiveSha256']!=hashlib.sha256(a.archive.read_bytes()).hexdigest():raise ValueError('TLS archive/profile/hash mismatch; rebuild with tooling/build-bearssl-tls.py')
print('Verified optional portable TLS source/archive: '+expected)
