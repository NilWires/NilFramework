"""Fetch only hash-pinned audit inputs. Preserve upstream sources and licenses.

No original project/build script is executed; existing mismatched files are refused.
"""
import argparse
import hashlib
import json
import pathlib
import re
import urllib.request
import urllib.parse

parser=argparse.ArgumentParser()
parser.add_argument('--output',required=True)
parser.add_argument('--manifest',type=pathlib.Path)
args=parser.parse_args()
repo=pathlib.Path(__file__).resolve().parents[1]
lock=json.loads((args.manifest or repo/'tests/compatibility/libraries.lock.json').read_text(encoding='utf-8'))
root=pathlib.Path(args.output).resolve()
for source in lock['repositories']:
    assert re.fullmatch(r'[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+',source['repository'])
    assert re.fullmatch(r'[0-9a-f]{40}',source['commit'])
    assert re.fullmatch(r'[a-z0-9-]+',source['id'])
    for item in source['files']:
        path=pathlib.PurePosixPath(item['path'])
        assert not path.is_absolute() and '..' not in path.parts and ':' not in str(path) and '\\' not in str(path)
        target=(root/source['id']/str(path)).resolve()
        assert target.is_relative_to(root)
        if target.exists():
            data=target.read_bytes()
        else:
            url=f"https://raw.githubusercontent.com/{source['repository']}/{source['commit']}/{urllib.parse.quote(str(path))}"
            with urllib.request.urlopen(url,timeout=30) as response:
                data=response.read()
        if len(data)!=item['bytes'] or hashlib.sha256(data).hexdigest()!=item['sha256']:
            raise SystemExit('Hash/length mismatch; existing file left intact: '+str(target))
        if not target.exists():
            target.parent.mkdir(parents=True,exist_ok=True)
            target.write_bytes(data)
    print('VERIFIED',source['repository'],source['commit'],source['license'],flush=True)
