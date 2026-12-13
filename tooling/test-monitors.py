"""Single-owner monitor semantics and generated C# lock finally blocks on CPU models."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','compiler']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples91');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/monitors/Cases.cs';oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Console.WriteLine(MonitorTests.Cases.Syntax()+":"+MonitorTests.Cases.Errors());')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log');assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()=='255:255'
profile='<ItemGroup><PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/></ItemGroup>' if a.feed else '<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
restore='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath>' if a.feed else ''
project=out/'Monitors.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'+restore+'</PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup>'+profile+'</Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Monitors/'+config.lower()+'/Monitors.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Monitors/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Syntax','Errors','Capacity']:
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Monitors.ll'
   run([a.dotnet,a.compiler,assembly,'MonitorTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(r['agreement'] for r in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'wrapper.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_monitors(void){return hex_app_run_once()==255&&!hex_app_status?0:1;}')
   check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_monitors',arch=arch,opt='0' if config=='Debug' else '2');check.update(configuration=config,entry=entry,desktopOracle=entry!='Capacity');checks.append(check);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'scope':'Serialized managed owner only; no concurrent thread or scheduler wait/pulse semantics','checks':checks},indent=2)+'\n')
