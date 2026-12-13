"""HTTP client of a project that sets NilFrameworkHttp, over a partial-I/O TCP peer; no hardware.

The pinned client sources are downloaded (or taken from --pinned-sources), checked against
the lock, adapted and compiled into the test project the way a device project gets them.
"""
import argparse,json,sys
from pathlib import Path
from interop_models import REPO,run,model
sys.path.insert(0,str(REPO/'tooling'))
from http_client_sources import provide
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True)
p.add_argument('--pinned-sources',type=Path,help='Folder with the pinned sources; default: the NilFramework cache of the user (downloads what is missing)')
a=p.parse_args();out=a.output.resolve()
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Http.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkHttp>true</NilFrameworkHttp><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/http-client/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
# Without the sources the build stops and says how to get them.
try:run([a.dotnet,'build',project,'-c','Debug','--nologo','-p:ArtifactsPath='+str(out/'missing')],out/'missing-build.log');raise AssertionError('Built without the HTTP client sources')
except RuntimeError as error:assert 'the HTTP client sources are not prepared yet' in str(error),str(error)[-600:]
record=provide(REPO,out/'obj/nilframework-http',a.pinned_sources)
assert record['files']>=40 and len(record['adaptations'])==5,record
# A second run changes nothing: unchanged files keep their time stamps.
stamps={f.name:f.stat().st_mtime_ns for f in (out/'obj/nilframework-http').iterdir()}
assert provide(REPO,out/'obj/nilframework-http',a.pinned_sources)==record
assert stamps=={f.name:f.stat().st_mtime_ns for f in (out/'obj/nilframework-http').iterdir()}
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
a.native_flags=['-I'+str(REPO/'framework/native')];a.native_source_flags={}
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Http/'+config.lower()+'/Http.dll')
 limit=run([a.dotnet,'msbuild',project,'-nologo','-getProperty:NilFrameworkMaxMethods'],out/'limit.log').strip()
 assert limit=='2048',limit
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Http.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'HttpClientChecks.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods='+limit,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
  native=[REPO/'tests/http-client/model.c',*[REPO/'framework/native'/(n+'.c') for n in ['sockets','dns','netif','tls','x509','system']]]
  result=model(a,folder,ir,native,entry='run_http',arch=arch,opt='2')
  result.update(configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS HTTP project',config,arch,metadata['compilation']['reachableMethods'],'methods',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'hardwareAccessed':False,'runtimeAbi':5,'sources':record,'scope':'Pinned HTTP client compiled into a project through NilFrameworkHttp; partial TCP I/O; plaintext GET only'},indent=2),encoding='utf-8')
