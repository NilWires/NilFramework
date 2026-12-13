"""Exercise the published SDK default, missing dependency failure and pinned bootstrap."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from interop_models import REPO, run

p=argparse.ArgumentParser(description=__doc__)
for name in ['output','package','llvm-bin','arm-toolchain','sources']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
a=p.parse_args();out=a.output.resolve();package=a.package.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(package):p.error('Use external test outputs')
out.mkdir(parents=True,exist_ok=True)
compiler=package/'tools/compiler/NilFramework.Compiler.dll'
assert compiler.is_file() and (compiler.parent/'NilFramework.Upstream.TypeSystem.dll').is_file()
assert '.NET Foundation' in (compiler.parent/'THIRD-PARTY-NOTICES.txt').read_text()
project=out/'user project with spaces'
if not project.exists():run([sys.executable,package/'tooling/new-project.py','--output',project,'--name','DefaultApp'],out/'new.log')
checks=[]
for target in ['model-host','model-arm']:
    folder=out/target
    command=[sys.executable,package/'tooling/build-native-project.py','--project',project/'DefaultApp.csproj',
             '--output',folder,'--target',target,'--configuration','Release','--run-model','--dotnet',a.dotnet,
             '--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain]
    run(command,out/(target+'.log'))
    report=json.loads((folder/'build-report.json').read_text());r=report['resolver']
    assert r['mode']=='DotNet' and all(r[k]==0 for k in ['legacyMethodBindings','legacyFieldBindings','legacyDispatchBindings'])
    assert report['modelExecution']['status']==0
    run(command,out/(target+'-repeat.log'))
    assert json.loads((folder/'build-report.json').read_text())['aotCacheHit']
    checks.append(target+' packaged default and cache')
isolated=out/'missing dependency';isolated.mkdir(exist_ok=True)
for path in compiler.parent.iterdir():
    if path.is_file() and not path.name.startswith('NilFramework.Upstream.TypeSystem'):shutil.copy2(path,isolated/path.name)
assembly=out/'model-host/managed/bin/DefaultApp/release/DefaultApp.dll'
ir=out/'preserved.ll';ir.write_text('previous successful output\n')
result=subprocess.run(list(map(str,[a.dotnet,isolated/compiler.name,assembly,'NilFrameworkUserApp.Program.Main',ir,'--objects=host64'])),
                      stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
(out/'missing-dependency.log').write_text(result.stdout)
assert result.returncode!=0 and ir.read_text()=='previous successful output\n'
assert 'dependency is missing' in result.stdout,result.stdout
checks.append('missing default dependency fails without fallback or output replacement')
command=[sys.executable,REPO/'tooling/prepare-dotnet-typesystem.py','--output',out/'bootstrap','--sources',a.sources,'--dotnet',a.dotnet]
run(command,out/'bootstrap.log');dll=out/'bootstrap/bin/Release/net10.0/NilFramework.Upstream.TypeSystem.dll'
before=(hashlib.sha256(dll.read_bytes()).hexdigest(),dll.stat().st_mtime_ns)
run(command,out/'bootstrap-repeat.log')
assert before==(hashlib.sha256(dll.read_bytes()).hexdigest(),dll.stat().st_mtime_ns)
checks.append('pinned bootstrap and verified warm reuse')
lock=json.loads((REPO/'tests/typesystem/upstream.lock.json').read_text());source=lock['repositories'][0]
corrupt=out/'corrupt-sources';shutil.copytree(a.sources/source['id'],corrupt/source['id'],dirs_exist_ok=True)
bad=corrupt/source['id']/source['files'][0]['path'];bad.write_bytes(b'injected hash mismatch')
result=subprocess.run(list(map(str,[sys.executable,REPO/'tooling/prepare-dotnet-typesystem.py','--output',out/'rejected-bootstrap',
                                   '--sources',corrupt,'--dotnet',a.dotnet])),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
(out/'corrupt-source.log').write_text(result.stdout)
assert result.returncode!=0 and 'Hash/length mismatch' in result.stdout and bad.read_bytes()==b'injected hash mismatch'
checks.append('corrupt pinned source rejected and preserved')
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'checks':checks},indent=2)+'\n')
print('PASS published default resolver, fail closed, bootstrap and cache')
