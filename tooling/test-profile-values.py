"""Nullable and canonical array contracts: real NuGet profile, CLR oracle, CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','feed','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=['Run','Formatting','Bridges','EnumEdges','NullableComparisons','NullableOom'],default=['Run','Formatting','Bridges','EnumEdges','NullableComparisons','NullableOom'])
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
if 'arm' in a.architectures and a.arm_toolchain is None:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and a.riscv_gcc is None:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text(json.dumps({'result':'running','runtimeAbi':5,'hardwareValidated':False})+'\n')
os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/profile-values/Cases.cs')+'" /></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int r=ProfileValues.Cases.Run(),f=ProfileValues.Cases.Formatting(),b=ProfileValues.Cases.Bridges(),e=ProfileValues.Cases.EnumEdges(),n=ProfileValues.Cases.NullableComparisons();System.Console.WriteLine(r+":"+f+":"+b+":"+e+":"+n);return r==255 && f==255 && b==255 && e==255 && n==255?0:1;')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()=='255:255:255:255:255'
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
checks=[]
for config in ['Debug','Release']:
 sdk=out/('sdk-'+config)
 command=[os.sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/profile-values/Values.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin]
 run(command,out/(config+'-sdk.log'))
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Values.ll'
   run([a.dotnet,compiler,sdk/'Values.managed/NilFramework.Linked.dll','ProfileValues.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   shadow=folder/'Values.shadow.ll'
   run([a.dotnet,compiler,sdk/'Values.managed/NilFramework.Linked.dll','ProfileValues.Cases.'+entry,shadow,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'shadow.log')
   audit=json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']
   assert audit['mode']=='Shadow' and all(row['agreement'] for row in audit['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_values(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
   a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES='+('4096' if entry=='NullableOom' else '65536')]
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_values',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(configuration=config,entry=entry,shadowBindingsVerified=True,heapBytes=4096 if entry=='NullableOom' else 65536);checks.append(result);print('PASS profile values',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'clrOracle':255,'checks':checks},indent=2)+'\n')
