"""Execute C# -> unchanged services -> nRF54 Zephyr adapters with SDK doubles."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--feed',type=Path);p.add_argument('--framework-version')
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM execution')
out.mkdir(parents=True,exist_ok=True)
a.sanitize=True
a.native_flags=['-DNILFRAMEWORK_NRF54L15=1',*['-I'+str(x) for x in [REPO/'tests/nrf54/include',REPO/'tests/nrf54',REPO/'framework/native',REPO/'platforms/nrf54l15']]]
native=[*[REPO/'tests/nrf54'/(x+'.c') for x in ['sdk','bridge','contracts']],REPO/'platforms/nrf54l15/zephyr/board.c',*[REPO/'platforms/nrf54l15'/(x+'.c') for x in ['devices','async','analog','uart']],*[REPO/'framework/native'/(x+'.c') for x in ['port_devices','analog','uart']]]
compiler=REPO/'tools/compiler/NilFramework.Compiler.dll' if (REPO/'tools/compiler/NilFramework.Compiler.dll').is_file() else REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
project=REPO/'samples/Nrf54Peripherals';assembly_name='Nrf54Peripherals';references=[]
if a.feed:
 if not a.framework_version:p.error('--framework-version required for binary profile')
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
 assembly_name='Binary';project=out/'Binary.csproj'
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>NRF54L15</NilFrameworkPlatform><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'samples/Nrf54Peripherals/Program.cs')+'"/><PackageReference Include="NilFramework.Framework.NRF54L15" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-managed.log'))
 if a.feed:
  assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text(encoding='utf-8'));package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for arch in a.architectures:
  folder=out/(configuration+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Nrf54.ll'
  run([a.dotnet,compiler,out/('managed/bin/'+assembly_name+'/'+configuration.lower()+'/'+assembly_name+'.dll'),'NilFramework.Samples.Nrf54Peripherals.Program.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
  checks.append(model(a,folder,ir,native,entry='run_nrf',arch=arch,opt='0' if configuration=='Debug' else '2',repeat=3));print('PASS',configuration,arch,flush=True)
 if 'arm' not in a.architectures:continue
 run([a.dotnet,'build',REPO/'samples/RuntimeSmoke','-c',configuration,'--nologo','-p:NilFrameworkPlatform=NRF54L15','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-gc-managed.log'))
 folder=out/(configuration+'-gc');folder.mkdir(exist_ok=True);ir=folder/'RuntimeSmoke.ll'
 run([a.dotnet,compiler,out/('managed/bin/RuntimeSmoke/'+configuration.lower()+'/RuntimeSmoke.dll'),'NilFramework.Samples.RuntimeSmoke.Program.Main',ir,'--objects=arm32',*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
 a.native_flags+=['-I'+str(REPO/'platforms/rp2354/smoke')]
 checks.append(model(a,folder,ir,[REPO/'tests/nrf54/gc.c',REPO/'platforms/rp2354/smoke/probe.c'],entry='run_gc',arch='arm',opt='0' if configuration=='Debug' else '2',repeat=1));print('PASS',configuration,'C#/GC',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'backend':'Production Zephyr adapters with SDK doubles; not nRF54 register emulation','stressGc':True,'managedPeripheralEntries':120*len(a.architectures),'runtimeGcEntries':160 if 'arm' in a.architectures else 0,'nativeContractRuns':6*len(a.architectures),'checks':checks},indent=2)+'\n',encoding='utf-8')
