"""Resolve pinned linker bytes without modifying a caller-owned SDK cache."""
import hashlib
from pathlib import Path
import urllib.request

def checked(data,item):
    if len(data)!=item['bytes'] or hashlib.sha256(data).hexdigest()!=item['sha256']:
        raise ValueError('Pinned linker content mismatch: '+item['chip'])
    return data

def obtain(item,output,cache=None,offline=False):
    output=Path(output)
    if output.exists():return checked(output.read_bytes(),item)
    if cache is not None:
        source=Path(cache)/(item['chip']+'.ld')
        if source.exists():
            data=checked(source.read_bytes(),item)
            output.parent.mkdir(parents=True,exist_ok=True);output.write_bytes(data)
            return data
    if offline:raise ValueError('Offline linker input missing: '+item['chip']+'.ld; supply --linker-cache')
    url=f"https://raw.githubusercontent.com/{item['repository']}/{item['commit']}/{item['path']}"
    with urllib.request.urlopen(url,timeout=60) as response:data=checked(response.read(),item)
    output.parent.mkdir(parents=True,exist_ok=True);output.write_bytes(data)
    return data
