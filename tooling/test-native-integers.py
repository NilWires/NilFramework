"""Native integer width/identity/overflow contracts against CLR and x64/ARM/RV32 models."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',default=['Arithmetic','Conversions','Storage','Errors','ArrayAndGenerics','Collections','NativeIndices','SizeAndInterop','MinMax','Overflow'])
p.add_argument('--feed',type=Path)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/native-integers/Cases.cs')+'"/></ItemGroup></Project>')
oracle_entries=[e for e in a.entries if e!='SizeAndInterop']
(oracle/'Program.cs').write_text('System.Console.WriteLine(string.Join(":",new int[]{'+','.join('NativeIntegerTests.Cases.'+e+'()' for e in oracle_entries)+'}));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
expected=dict(zip(oracle_entries,map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':'))))
expected['SizeAndInterop']=255
assert all(e.startswith('Matrix') or v==255 for e,v in expected.items()),expected
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[];a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
if a.feed:os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config);run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/native-integers/NativeIntegers.Binary.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'));assembly=sdk/'NativeIntegersBinary.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',REPO/'tests/native-integers/NativeIntegers.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
  assembly=out/('managed/bin/NativeIntegers/'+config.lower()+'/NativeIntegers.dll')
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'NativeIntegers.ll'
   command=[a.dotnet,compiler,assembly,'NativeIntegerTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])]
   run(command+['--resolver=shadow'],folder/'aot.log')
   assert all(c['agreement'] for c in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'wrapper.c';wrapper.write_text('#include "nilframework_runtime.h"\nextern HaContext hex_app_context;extern int hex_app_run_once(void);extern volatile int hex_app_status;int run_native_integers(void){int r=hex_app_run_once();return r=='+str(expected[entry])+' && !hex_app_status && ha_collect(&hex_app_context)==HA_OK?0:1;}')
   check=model(a,folder,ir,[REPO/'sdk/app_main.c',REPO/'tests/native-integers/model.c',wrapper],entry='run_native_integers',arch=arch,opt='0' if config=='Debug' else '2');check.update(entry=entry,configuration=config,clrExpected=expected[entry]);checks.append(check);print('PASS native-integers',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'checks':checks},indent=2)+'\n')
