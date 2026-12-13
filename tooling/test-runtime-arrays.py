"""Closed-world ArrayList.ToArray(Type), real typed descriptors and GC on CPU models."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','compiler','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path)
p.add_argument('--version',default='0.1.0-preview.30.samples87final')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
source=REPO/'tests/runtime-arrays/Cases.cs'
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><DefineConstants>DESKTOP_ORACLE</DefineConstants></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Console.WriteLine(RuntimeArrayTests.Cases.Run());')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
expected=int(run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip());assert expected==255
project=out/'Arrays.csproj'
profile='<ItemGroup><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/></ItemGroup>' if a.feed else '<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
restore='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath>' if a.feed else ''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'+restore+'</PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup>'+profile+'</Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=500000000
a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Arrays/'+config.lower()+'/Arrays.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Arrays/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Arrays.ll'
  run([a.dotnet,a.compiler,assembly,'RuntimeArrayTests.Cases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods=2048','--max-generic-types=512',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  assert all(c['agreement'] for c in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  wrapper=folder/'wrapper.c';wrapper.write_text('#include "nilframework_runtime.h"\nextern HaContext hex_app_context;extern int hex_app_run_once(void);extern volatile int hex_app_status;int run_arrays(void){for(int i=0;i<3;i++){if(hex_app_run_once()!=255 || hex_app_status || ha_collect(&hex_app_context)!=HA_OK)return 1;}return 0;}')
  check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_arrays',arch=arch,opt='1' if config=='Debug' else '2');check.update(configuration=config);checks.append(check);print('PASS',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
