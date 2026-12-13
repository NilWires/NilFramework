"""Run every pinned URI DataRow and original URL tests; CPU models only."""
import argparse,hashlib,json,os,re
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
from sample_dependencies import prepare_sources
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','snapshot','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples88')
p.add_argument('--groups',nargs='+',type=int)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/http-source.lock.json').read_text())
for item in lock['files']:
 data=(a.snapshot/item['path']).read_bytes()
 if len(data)!=item['bytes'] or hashlib.sha256(data).hexdigest()!=item['sha256']:raise ValueError('Pinned HTTP source mismatch: '+item['path'])
sources=[a.snapshot/'Tests/HttpUnitTests'/name for name in ['UriUnitTests.cs','HttpUtilityTest.cs']]
groups=[]
for source,owner,host_only in zip(sources,['UriUnitTests','HttpUtilityTest'],[False,True]):
 calls=[];rows=[];test=False
 for line in source.read_text(encoding='utf-8-sig').splitlines():
  if re.match(r'^\s*\[TestMethod\]',line):test=True
  row=re.match(r'^\s*\[DataRow\((.*)\)\]',line)
  if row:rows.append(row[1])
  method=re.match(r'^\s*public void (\w+)\(([^)]*)\)',line)
  if method:
   if test or rows:
    if method[2] and not rows:raise ValueError('Missing explicit DataRows: '+method[1])
    calls.extend([method[1]+'('+row+')' for row in rows] if rows else [method[1]+'()'])
   rows=[];test=False
 for start in range(0,len(calls),8):groups.append({'owner':owner,'calls':calls[start:start+8],'hostOnly':host_only})
assert len(groups)>10
launcher=out/'Launcher.cs';wrappers=[]
for i,group in enumerate(groups):
 body='var test=new HttpUnitTests.'+group['owner']+'();int bits='+str(255^((1<<len(group['calls']))-1))+';'
 for j,call in enumerate(group['calls']):body+='try{test.'+call+';bits|='+str(1<<j)+';}catch(System.Exception){}'
 wrappers.append('public static int Run'+str(i)+'(){'+body+'return bits;}')
launcher.write_text('using System;public static class HttpOriginalTests {'+''.join(wrappers)+'}')
tf=json.loads((REPO/'tests/compatibility/nanoframework-testframework.lock.json').read_text());originals=materialize(tf,out/'cache');compiled,adjustments=prepare_sources('nanoFramework.TestFramework',originals,out/'qualified-sources')
def includes(paths):return ''.join('<Compile Include="'+str(x)+'"/>' for x in paths)
program=out/'Program.cs';program.write_text('System.Console.WriteLine("RESULT:"+string.Join(",",new int[]{'+','.join('HttpOriginalTests.Run'+str(i)+'()' for i in range(len(groups)))+'}));')
upstream=[a.snapshot/'nanoFramework.System.Net.Http/Http'/name for name in ['System.Uri.cs','System.Net.HttpUtility.cs']]
oracle=out/'Oracle.csproj';oracle.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup>'+includes([*originals,*upstream,*sources,launcher,program])+'</ItemGroup></Project>')
run([a.dotnet,'build',oracle,'-c','Release','--nologo','-p:ArtifactsPath='+str(out/'oracle-managed')],out/'oracle-build.log')
raw=run([a.dotnet,out/'oracle-managed/bin/Oracle/release/Oracle.dll'],out/'oracle.log');expected=list(map(int,re.search(r'RESULT:([0-9,]+)',raw)[1].split(',')));assert len(expected)==len(groups)
profile='<ItemGroup><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/></ItemGroup>' if a.feed else '<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
restore='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>' if a.feed else ''
project=out/'HttpTests.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NoWarn>0436</NoWarn>'+restore+'</PropertyGroup><ItemGroup>'+includes([*compiled,*sources,launcher])+'</ItemGroup>'+profile+'</Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=131072'];checks=[]
selected=a.groups if a.groups is not None else range(len(groups))
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/HttpTests/'+config.lower()+'/HttpTests.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/HttpTests/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for i in selected:
  group=groups[i]
  for arch in ['host'] if group['hostOnly'] else ['host','arm']:
   folder=out/(config+'-'+arch+'-'+str(i));folder.mkdir(exist_ok=True);ir=folder/'Http.ll'
   run([a.dotnet,a.compiler,assembly,'HttpOriginalTests.Run'+str(i),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods=1024',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'wrapper.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_tests(void){return hex_app_run_once()=='+str(expected[i])+'&&!hex_app_status?0:1;}')
   check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_tests',arch=arch,opt='1' if config=='Debug' else '2',repeat=1 if group['hostOnly'] else 3);check.update(group=i,configuration=config,expectedMask=expected[i],**group);checks.append(check);print('PASS',config,arch,i,expected[i],flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'sourceCommit':lock['commit'],'oracleMasks':expected,'groups':groups,'adjustments':adjustments,'checks':checks},indent=2)+'\n')
