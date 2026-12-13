"""Run unchanged Samples test methods and locked assertions with a static launcher."""
import argparse,hashlib,json,re,os
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
from sample_dependencies import prepare_sources
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','snapshot','feed']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples66');p.add_argument('--cache',type=Path);p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/nanoframework-testframework.lock.json').read_text());sources=materialize(lock,a.cache or out/'cache')
source=a.snapshot/'samples/UnitTest/NFUnitTestDemo/Test.cs';text=source.read_text(encoding='utf-8-sig');methods=re.findall(r'\[TestMethod\]\s+public void (\w+)\(\)',text)
assert len(methods)==5 and len(set(methods))==5
wrappers=[]
for i,name in enumerate(methods):wrappers.append('public static int Run'+str(i)+'(){var test=new nanoFramework.TestFramework.Test.TestOfTest();test.RunSetup();try{test.'+name+'();return 255;}catch(TestFrameworkShared.AssertFailedException){return 1;}finally{test.Cleanup();}}')
launcher=out/'Launcher.cs';launcher.write_text('public static class StaticTests {'+''.join(wrappers)+'}',encoding='utf-8')
items=''.join('<Compile Include="'+str(x)+'"/>' for x in [*sources,source,launcher]);oracle=out/'Oracle.csproj';program=out/'Program.cs';program.write_text('System.Console.WriteLine("RESULT:"+string.Join(",",new int[]{'+','.join('StaticTests.Run'+str(i)+'()' for i in range(len(methods)))+'}));')
oracle.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo></PropertyGroup><ItemGroup>'+items+'<Compile Include="'+str(program)+'"/></ItemGroup></Project>')
run([a.dotnet,'build',oracle,'-c','Release','--nologo','-p:ArtifactsPath='+str(out/'oracle-managed')],out/'oracle-build.log');result=run([a.dotnet,out/'oracle-managed/bin/Oracle/release/Oracle.dll'],out/'oracle-result.log');values=list(map(int,re.search(r'RESULT:([0-9,]+)',result)[1].split(',')));assert len(values)==5
compiled,adjustments=prepare_sources('nanoFramework.TestFramework',sources,out/'qualified-sources')
dep=out/'Assertions.csproj';dep.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo><AssemblyName>nanoFramework.TestFramework</AssemblyName><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in compiled)+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
project=out/'Tests.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [source,launcher])+'<ProjectReference Include="'+str(dep)+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Tests/'+config.lower()+'/Tests.dll');assets=json.loads((out/'managed/obj/Tests/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'),'--reference='+str(out/('managed/bin/Assertions/'+config.lower()+'/nanoFramework.TestFramework.dll'))]
 for i,(method,expected) in enumerate(zip(methods,values)):
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+method);folder.mkdir(exist_ok=True);ir=folder/'Tests.ll';run([a.dotnet,a.compiler,assembly,'StaticTests.Run'+str(i),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_tests(void){int n=hex_app_run_once();return n=='+str(expected)+'&&hex_app_status==0?0:n+1000+1000*hex_app_status;}\n')
   check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_tests',arch=arch,opt='0' if config=='Debug' else '2');check.update(method=method,configuration=config,oracle=expected,testPassed=expected==255);checks.append(check);print('PASS parity',config,arch,method,'oracle='+str(expected),flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','meaning':'parity with desktop oracle, not all upstream assertions passed','runtimeAbi':5,'hardwareAccessed':False,'source':str(source),'sha256':hashlib.sha256(source.read_bytes()).hexdigest(),'patched':False,'dependencySourceAdjustments':adjustments,'dependencies':lock,'launcher':'five explicit build-time-discovered zero-argument TestMethod calls with Setup/Cleanup; no reflection or runtime test discovery','oracle':dict(zip(methods,values)),'checks':checks},indent=2)+'\n',encoding='utf-8')
