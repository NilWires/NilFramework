"""Framework backlog: CLR oracles and forced-GC CPU models; no hardware."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=['Sort','ArrayLists','Table','TableErrors','TableSemantics','ReadOnlyRefs','ConstrainedObjects','BooleanFormatting','NullableBoxing','CultureNumerics','Variance','PairSort','PredicateRanges','SearchValues','SearchRanges'],default=['Sort','ArrayLists','Table','TableErrors','TableSemantics','ReadOnlyRefs','ConstrainedObjects','BooleanFormatting','NullableBoxing','CultureNumerics','Variance','PairSort','PredicateRanges','SearchValues','SearchRanges'])
p.add_argument('--feed',type=Path,help='Validate binary NuGet framework instead of source imports')
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain is required for ARM models')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RISC-V models')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text(json.dumps({'result':'running','hardwareValidated':False})+'\n')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/framework-backlog/Cases.cs')+'" /></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int[] results={'+','.join('FrameworkBacklog.Cases.'+entry+'()' for entry in a.entries)+'};System.Console.WriteLine(string.Join(":",results));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')))
expected=dict(zip(a.entries,values));assert len(values)==len(a.entries) and all(entry=='SearchRanges' or value==255 for entry,value in expected.items()),expected
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
if a.feed:
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config)
  run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/framework-backlog/Backlog.Binary.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'))
  assembly=sdk/'BacklogBinary.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',REPO/'tests/framework-backlog/Backlog.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-managed.log'))
  assembly=out/('managed/bin/Backlog/'+config.lower()+'/Backlog.dll')
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Backlog.ll'
   command=[a.dotnet,compiler,assembly,'FrameworkBacklog.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])]
   run(command,folder/'aot.log')
   shadow=folder/'Backlog.shadow.ll';run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log')
   audit=json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver'];assert all(row['agreement'] for row in audit['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_backlog(void){return hex_app_run_once()=='+str(expected[entry])+' && hex_app_status==0?0:1;}\n')
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_backlog',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(configuration=config,entry=entry,clrOracle=expected[entry],shadowBindingsVerified=True);checks.append(result);print('PASS backlog',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'framework':'binary' if a.feed else 'source','hardwareValidated':False,'checks':checks},indent=2)+'\n')
