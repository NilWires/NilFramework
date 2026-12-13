"""Run pinned original CoreLibrary BitConverter tests and DataRows without reflection."""
import argparse,hashlib,json,os,re
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
from sample_dependencies import prepare_sources
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','core-snapshot','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--version',default='0.1.0-preview.30.samples84');p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
snapshot=a.core_snapshot;source=snapshot/'Tests/NFUnitTestBitConverter/BitConverter.cs';helper=source.with_name('Helpers.cs');text=source.read_text(encoding='utf-8-sig');calls=[]
for match in re.finditer(r'((?:\s*\[[^\n]+\])+)\s*public void (\w+)\(([^)]*)\)',text):
 attrs,name,args=match.groups()
 if '[TestMethod]' not in attrs:continue
 rows=re.findall(r'\[DataRow\((.*)\)\]',attrs)
 if args and not rows:raise ValueError('Parameterized test without explicit DataRows: '+name)
 calls.extend([name+'('+row+')' for row in rows] if rows else [name+'()'])
assert len(calls)>30
groups=[calls[i:i+8] for i in range(0,len(calls),8)];launcher=out/'Launcher.cs';wrappers=[]
for i,group in enumerate(groups):
 body='var test=new NFUnitTestBitConverter.Test1();test.Initialize();int current=0;try{'
 for j,call in enumerate(group):body+='current='+str(i*8+j+1)+';test.'+call+';'
 body+='return 255;}catch(System.Exception){return 1000+current;}finally{test.CleanUp();}'
 wrappers.append('public static int Run'+str(i)+'(){'+body+'}')
launcher.write_text('public static class CoreTests {'+''.join(wrappers)+'}',encoding='utf-8')
lock=json.loads((REPO/'tests/compatibility/nanoframework-testframework.lock.json').read_text());sources=materialize(lock,out/'cache');compiled,adjustments=prepare_sources('nanoFramework.TestFramework',sources,out/'qualified-sources')
def includes(paths):return ''.join('<Compile Include="'+str(x)+'"/>' for x in paths)
program=out/'Program.cs';program.write_text('System.Console.WriteLine("RESULT:"+string.Join(",",new int[]{'+','.join('CoreTests.Run'+str(i)+'()' for i in range(len(groups)))+'}));')
oracle=out/'Oracle.csproj';oracle.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo></PropertyGroup><ItemGroup>'+includes([*sources,source,helper,launcher,program])+'</ItemGroup></Project>')
run([a.dotnet,'build',oracle,'-c','Release','--nologo','-p:ArtifactsPath='+str(out/'oracle-managed')],out/'oracle-build.log');raw=run([a.dotnet,out/'oracle-managed/bin/Oracle/release/Oracle.dll'],out/'oracle.log');expected=list(map(int,re.search(r'RESULT:([0-9,]+)',raw)[1].split(',')));assert len(expected)==len(groups)
properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>'
package='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/>'
dep=out/'Assertions.csproj';dep.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'<AssemblyName>nanoFramework.TestFramework</AssemblyName></PropertyGroup><ItemGroup>'+includes(compiled)+package+'</ItemGroup></Project>')
project=out/'CoreTests.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+includes([source,helper,launcher])+'<ProjectReference Include="'+str(dep)+'"/>'+package+'</ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=131072'];checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'));assembly=out/('managed/bin/CoreTests/'+configuration.lower()+'/CoreTests.dll');assets=json.loads((out/'managed/obj/CoreTests/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'),'--reference='+str(out/('managed/bin/Assertions/'+configuration.lower()+'/nanoFramework.TestFramework.dll'))]
 for i,group in enumerate(groups):
  for arch in ['host','arm']:
   folder=out/(configuration+'-'+arch+'-'+str(i));folder.mkdir(exist_ok=True);ir=folder/'CoreTests.ll';run([a.dotnet,a.compiler,assembly,'CoreTests.Run'+str(i),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_tests(void){int n=hex_app_run_once();return n=='+str(expected[i])+'&&hex_app_status==0?0:n+10000*hex_app_status;}\n')
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',REPO/'framework/native/bitconverter.c',wrapper],entry='run_tests',arch=arch,opt='1' if configuration=='Debug' else '2');result.update(configuration=configuration,calls=group,forcedGc=True,oracle=expected[i],allAssertionsPassed=expected[i]==255);checks.append(result);print('PASS original CoreLibrary BitConverter',configuration,arch,i,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'sourcePatches':0,'meaning':'desktop parity; not all upstream assertions pass on desktop .NET; original ToStringThrow expects ArgumentOutOfRangeException for empty/0/1, desktop and NilFramework use ArgumentException','sources':[{'path':str(x),'sha256':hashlib.sha256(x.read_bytes()).hexdigest()} for x in [source,helper]],'testCalls':calls,'dependencySourceAdjustments':adjustments,'checks':checks},indent=2)+'\n')
