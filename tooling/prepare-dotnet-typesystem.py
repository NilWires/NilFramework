"""Build the hash-pinned host dependency outside the checkout, reusing verified inputs."""
import argparse
import hashlib
import json
import subprocess
import sys
import os
import time
from pathlib import Path
import xml.etree.ElementTree as ET

repo = Path(__file__).resolve().parents[1]
p = argparse.ArgumentParser(description=__doc__)
p.add_argument('--output', type=Path, required=True)
p.add_argument('--sources', type=Path)
p.add_argument('--dotnet', default='dotnet')
a = p.parse_args(); out = a.output.resolve()
if out.is_relative_to(repo): p.error('Dependency outputs must stay outside checkout')
out.mkdir(parents=True, exist_ok=True)
# Serialize independent MSBuild processes sharing a cold dependency cache.
cache_lock = (out/'.build.lock').open('a+b')
cache_lock.seek(0); cache_lock.write(b'0'); cache_lock.flush()
if os.name == 'nt':
    import msvcrt
    deadline = time.monotonic() + 600
    while True:
        try:
            cache_lock.seek(0); msvcrt.locking(cache_lock.fileno(), msvcrt.LK_NBLCK, 1); break
        except OSError:
            if time.monotonic() >= deadline: raise RuntimeError('Timed out waiting for dependency cache lock')
            time.sleep(0.1)
else:
    import fcntl
    fcntl.flock(cache_lock.fileno(), fcntl.LOCK_EX)
sources = (a.sources or out/'sources').resolve()
if sources.is_relative_to(repo): p.error('Source cache must stay outside checkout')
lock_path = repo/'tests/typesystem/upstream.lock.json'
subprocess.run([sys.executable, str(repo/'tooling/prepare-compatibility-libraries.py'), '--output', str(sources), '--manifest', str(lock_path)], check=True)
lock = json.loads(lock_path.read_text()); upstream = sources/lock['repositories'][0]['id']
items = lock['repositories'][0]['files']
assert len(ET.parse(upstream/lock['project']).getroot().findall('.//Compile')) == sum(f['path'].endswith('.cs') for f in items)
project = ET.Element('Project', Sdk='Microsoft.NET.Sdk'); props = ET.SubElement(project, 'PropertyGroup')
for key,value in {'TargetFramework':'net10.0','EnableDefaultItems':'false','AllowUnsafeBlocks':'true',
                  'DefineConstants':'DISABLE_UNMANAGED_PDB_SYMBOLS','RootNamespace':'Internal.TypeSystem',
                  'AssemblyName':'NilFramework.Upstream.TypeSystem','Nullable':'disable','LangVersion':'latest','DebugType':'none'}.items():
    ET.SubElement(props,key).text=value
group = ET.SubElement(project,'ItemGroup')
for item in items:
    path=item['path']
    if path.endswith('.cs'): ET.SubElement(group,'Compile',Include=str(upstream/path))
    elif path.endswith('.resx'):
        resource=ET.SubElement(group,'EmbeddedResource',Include=str(upstream/path))
        ET.SubElement(resource,'LogicalName').text='Internal.TypeSystem.Strings.resources'
text=ET.tostring(project,encoding='unicode'); csproj=out/'Upstream.csproj'
if not csproj.exists() or csproj.read_text()!=text: csproj.write_text(text)
def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()
dll=out/'bin/Release/net10.0/NilFramework.Upstream.TypeSystem.dll'; state=out/'verified-build.json'
key=hashlib.sha256((sha(lock_path)+sha(Path(__file__))+text+subprocess.check_output([a.dotnet,'--version'],text=True)).encode()).hexdigest()
cached=json.loads(state.read_text()) if state.exists() else {}
if not dll.exists() or cached.get('key')!=key or cached.get('sha256')!=sha(dll):
    subprocess.run([a.dotnet,'build',str(csproj),'-c','Release','--nologo'],check=True)
    assets=json.loads((out/'obj/project.assets.json').read_text())
    assert not any(item.get('type')=='package' for item in assets['libraries'].values())
    state.write_text(json.dumps({'key':key,'sha256':sha(dll),'license':str(upstream/'LICENSE.TXT')},indent=2)+'\n')
print('VERIFIED HOST DEPENDENCY',dll)
