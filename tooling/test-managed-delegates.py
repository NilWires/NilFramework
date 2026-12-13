"""Managed generic delegates: CLR oracles, GC and CPU models; no hardware."""
import argparse,json,os,sys,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=['Basic','Multicast','Variance','Collections','Equality','Additional','VirtualMethods','NativeInterop'],default=['Basic','Multicast','Variance','Collections','Equality','Additional','VirtualMethods','NativeInterop'])
p.add_argument('--feed',type=Path,help='Validate binary NuGet framework instead of source imports')
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain is required for ARM models')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RISC-V models')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text(json.dumps({'result':'running','hardwareValidated':False})+'\n')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/managed-delegates/Cases.cs')+'" /></ItemGroup></Project>')
oracle_entries=[entry for entry in a.entries if entry!='NativeInterop']
(oracle/'Program.cs').write_text('int[] results={'+','.join('ManagedDelegates.Cases.'+entry+'()' for entry in oracle_entries)+'};System.Console.WriteLine(string.Join(":",results));foreach(int r in results)if(r!=255)return 1;return 0;')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()==':'.join('255' for _ in oracle_entries)
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
if a.feed:
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config)
  run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/managed-delegates/Delegates.Binary.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'))
  assembly=sdk/'DelegatesBinary.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',REPO/'tests/managed-delegates/Delegates.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-managed.log'))
  assembly=out/('managed/bin/Delegates/'+config.lower()+'/Delegates.dll')
 if not a.feed:
  for entry,diagnostic in [('RefArgument','byref/ref-like'),('RefReturn','byref/ref-like'),('TooMany','at most four')]:
   target=out/(config+'-negative-'+entry+'.ll');sentinel=b'; previous successful module\n';target.write_bytes(sentinel)
   rejected=subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'ManagedDelegates.Negative.'+entry,target,'--objects=arm32'])),capture_output=True,text=True,encoding='utf-8')
   (out/(config+'-negative-'+entry+'.log')).write_text(rejected.stdout+rejected.stderr)
   assert rejected.returncode==1 and diagnostic in rejected.stderr and target.read_bytes()==sentinel,(entry,rejected.stderr)
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Delegates.ll'
   command=[a.dotnet,compiler,assembly,'ManagedDelegates.NativeCases.Run' if entry=='NativeInterop' else 'ManagedDelegates.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])]
   run(command,folder/'aot.log')
   shadow=folder/'Delegates.shadow.ll';run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log')
   audit=json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver'];assert all(row['agreement'] for row in audit['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_delegates(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',REPO/'tests/managed-delegates/Native.c',wrapper],entry='run_delegates',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(configuration=config,entry=entry,shadowBindingsVerified=True);checks.append(result);print('PASS managed delegates',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'framework':'binary' if a.feed else 'source','hardwareValidated':False,'checks':checks},indent=2)+'\n')
