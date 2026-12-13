"""Array covariance and copy conversions against CLR and CPU models."""
import argparse,json,os,subprocess
from pathlib import Path
from interop_models import REPO,run,model
from array_contract_checks import check_contracts
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=['Covariance','CopyReferences','Boxing','Numbers','Errors','CopyOom'],default=['Covariance','CopyReferences','Boxing','Numbers','Errors','CopyOom'])
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
if 'arm' in a.architectures and a.arm_toolchain is None:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and a.riscv_gcc is None:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text(json.dumps({'result':'running','runtimeAbi':5,'hardwareValidated':False})+'\n')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/array-conversions/Cases.cs')+'" /></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int[] results={ArrayConversions.Cases.Covariance(),ArrayConversions.Cases.CopyReferences(),ArrayConversions.Cases.Boxing(),ArrayConversions.Cases.Numbers(),ArrayConversions.Cases.Errors()};System.Console.WriteLine(string.Join(":",results));foreach(int r in results)if(r!=255)return 1;return 0;')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()=='255:255:255:255:255'
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',REPO/'tests/array-conversions/Arrays.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-managed.log'))
 assembly=out/('managed/bin/Arrays/'+config.lower()+'/Arrays.dll')
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Values.ll'
   run([a.dotnet,compiler,assembly,'ArrayConversions.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   shadow=folder/'Values.shadow.ll'
   run([a.dotnet,compiler,assembly,'ArrayConversions.Cases.'+entry,shadow,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'shadow.log')
   audit=json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']
   assert audit['mode']=='Shadow' and all(row['agreement'] for row in audit['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_values(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
   a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES='+('8192' if entry=='CopyOom' else '65536')]
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_values',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(configuration=config,entry=entry,shadowBindingsVerified=True,heapBytes=8192 if entry=='CopyOom' else 65536);checks.append(result);print('PASS array conversions',config,arch,entry,flush=True)
negative=[]
for option,diagnostic in [('--max-methods=2','method instance budget'),('--max-generic-types=1','Generic type instance budget')]:
 target=out/('rejected-'+option.split('=')[0][2:]+'.ll');target.write_text('previous output\n')
 result=subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'ArrayConversions.Cases.Numbers',target,'--objects=arm32',option])),capture_output=True,text=True,encoding='utf-8')
 assert result.returncode==1 and diagnostic.lower() in result.stderr.lower() and target.read_text()=='previous output\n',(option,result.stderr)
 negative.append(option)
negative+=check_contracts(a.dotnet,compiler,out/'contracts')
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'clrOracle':255,'checks':checks,'negativeChecks':negative},indent=2)+'\n')
