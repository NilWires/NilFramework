"""Enum identity/boxing/generic specialization against CLR and CPU models."""
import argparse,json,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
for n in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+n,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--dotnet',required=True);p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
if 'arm' in a.architectures and a.arm_toolchain is None:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and a.riscv_gcc is None:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True);checks=[];a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/enum-identity/Cases.cs')+'" /></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int result=EnumIdentity.Cases.Run();System.Console.WriteLine(result);return result==255?0:1;')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()=='255'
compiler=a.compiler
for config in ['Debug','Release']:
 run([a.dotnet,'build',REPO/'tests/enum-identity/Enums.csproj','-c',config,'--nologo','-p:NilFrameworkSkipNativeBuild=true','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 for arch in a.architectures:
  for mode in ['dotnet','shadow']:
   folder=out/(config+'-'+arch+'-'+mode);folder.mkdir(exist_ok=True);ir=folder/'Enums.ll'
   command=[a.dotnet,compiler,out/('managed/bin/Enums/'+config.lower()+'/Enums.dll'),'EnumIdentity.Cases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32')]
   if config=='Release':command.append('--optimize')
   if mode=='shadow':command.append('--resolver=shadow')
   run(command,folder/'aot.log')
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_enums(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
   r=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_enums',arch=arch,opt='0' if config=='Debug' else '2')
   audit=json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']
   if mode=='shadow':assert all(row['agreement'] for row in audit['checks'])
   r.update(configuration=config,resolver=mode);checks.append(r);print('PASS enums',config,arch,mode,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'runtimeAbi':5,'clrOracle':255,'checks':checks},indent=2)+'\n')
