"""Actual STM32F4 DAC/GPIO HAL source on an ARM register-storage CPU model."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path)
p.add_argument('--entries',nargs='+')
for key in ['hal','cmsis-core','cmsis-device']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--riscv-gcc',type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples57')


a=p.parse_args();out=a.output.resolve()
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RV32')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Dac.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkTasks>true</NilFrameworkTasks><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/dac/HalCases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages')
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/dac/HalCases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Dac/'+config.lower()+'/Dac.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Dac/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries or ['Registers','PinLeases','PartialOpen']:
  for arch in ['arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'DacHalTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DDAC_UNAVAILABLE=1'] if entry=='Unavailable' else []),*(['-DDAC_MANY_CHANNELS=1'] if entry=='Capacity' else [])]
   native=[REPO/'framework/native/dac.c',REPO/'tests/dac/model.c']
   sdk=folder/'sdk';sdk.mkdir(exist_ok=True);(sdk/'stm32f4xx_hal_conf.h').write_bytes((a.hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes())
   a.native_flags+=['-DNILFRAMEWORK_STM32=1','-DSTM32F407xx','-I'+str(REPO/'platforms/stm32')]
   flags=['-I'+str(p) for p in [sdk,a.hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',a.cmsis_device/'Include']]
   native=[REPO/'framework/native/dac.c',REPO/'framework/native/port_devices.c',REPO/'platforms/stm32/dac.c',a.hal/'Src/stm32f4xx_hal_dac.c',a.hal/'Src/stm32f4xx_hal_gpio.c',REPO/'tests/dac/stm32_hal_model.c']
   a.native_source_flags={str(source):flags for source in native}
   a.model_memory_regions=[(0x40000000,0x40000)]
   result=model(a,folder,ir,native,entry='run_dac_hal',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'production DAC adapter, port lease core and actual F4 HAL DAC/GPIO sources; register storage only, BSP clocks/IRQ/other peripheral hooks are fixtures; no full HAL startup, DAC electrical output or hardware','checks':checks},indent=2)+'\n')
