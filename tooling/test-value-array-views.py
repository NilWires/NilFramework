"""CLR integer/enum array cast matrix, typed views and CPU execution; no hardware."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
entries=['Bool','Byte','SByte','Char','Short','UShort','Int','UInt','Long','ULong','Float','Double','EnumByte','EnumSByte','EnumShort','EnumUShort','EnumInt','EnumUInt','Writes','Enumeration','Bounds']
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=entries,default=entries)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}\n')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/value-array-views/Cases.cs')+'" /></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int[] values={'+','.join('ValueArrayViews.Cases.'+entry+'()' for entry in a.entries)+'};System.Console.WriteLine(string.Join(":",values));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')))
expected=dict(zip(a.entries,values));assert len(values)==len(a.entries) and all(value>=0 and (entry not in ['Writes','Enumeration','Bounds'] or value==255) for entry,value in expected.items()),expected
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
if a.feed:os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config)
  run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/value-array-views/Views.Binary.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'))
  assembly=sdk/'ViewsBinary.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',REPO/'tests/value-array-views/Views.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
  assembly=out/('managed/bin/Views/'+config.lower()+'/Views.dll')
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Views.ll'
   command=[a.dotnet,compiler,assembly,'ValueArrayViews.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])]
   run(command,folder/'aot.log');shadow=folder/'Views.shadow.ll'
   run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log')
   assert all(row['agreement'] for row in json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_views(void){return hex_app_run_once()=='+str(expected[entry])+' && hex_app_status==0?0:1;}')
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_views',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(configuration=config,entry=entry,clrOracle=expected[entry],shadowBindingsVerified=True);checks.append(result);print('PASS array views',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'framework':'binary' if a.feed else 'source','clrOracles':expected,'checks':checks},indent=2)+'\n')
