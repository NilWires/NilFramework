"""Fetch individual locked source files; never run upstream build scripts."""
import hashlib
from pathlib import PurePosixPath
import urllib.request


def materialize(lock, destination, offline=False):
    sources = []
    for repo in lock['repositories']:
        for item in repo['files']:
            path = PurePosixPath(item['path'])
            if path.is_absolute() or '..' in path.parts or '\\' in str(path):
                raise ValueError('Unsafe source path in lock')
            target = destination / repo['id'] / str(path)
            if not target.exists():
                if offline:
                    raise FileNotFoundError(target)
                url = f"https://raw.githubusercontent.com/{repo['repository']}/{repo['commit']}/{path}"
                with urllib.request.urlopen(url, timeout=60) as response:
                    data = response.read()
            else:
                data = target.read_bytes()
            if len(data) != item['bytes'] or hashlib.sha256(data).hexdigest() != item['sha256']:
                raise ValueError('Pinned source mismatch: ' + str(target))
            if not target.exists():
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(data)
            if target.suffix == '.cs' and target.name != 'AssemblyInfo.cs':
                sources.append(target.resolve())
    return sources
