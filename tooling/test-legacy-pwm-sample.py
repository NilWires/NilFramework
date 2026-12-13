"""Execute a checked 40-update prefix of the unchanged archived STM32 PWM sample."""
import argparse,json,hashlib,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','original']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples76');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>STM32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>';items=''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'tests/legacy-pwm/Wrapper.cs',a.original.resolve()]);imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.STM32" Version="'+a.framework_version+'"/>';imports=''
project=out/'LegacyPwm.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>',encoding='utf-8');sdk=out/'sdk';sdk.mkdir(exist_ok=True);(sdk/'stm32f4xx_hal.h').write_text('#include "analog_sdk.h"\n')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DNILFRAMEWORK_STM32=1',*['-I'+str(x) for x in [sdk,REPO/'framework/native',REPO/'tests/ports',REPO/'tests/analog']]]
a.native_source_flags={str(REPO/'framework/native/analog.c'):['-Dhex_pwm_controller_open=legacy_pwm_core_open'],str(REPO/'platforms/stm32/devices.c'):['-Dhex_thread_sleep_ms=legacy_pwm_core_sleep']};checks=[]
native=[REPO/'tests/legacy-pwm/model.c',REPO/'framework/native/analog.c',REPO/'framework/native/port_devices.c',REPO/'platforms/stm32/analog.c',REPO/'platforms/stm32/devices.c',REPO/'tests/ports/sdk_model.c',REPO/'tests/analog/sdk.c']
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/LegacyPwm/'+config.lower()+'/LegacyPwm.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/LegacyPwm/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'LegacyPwm.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'LegacyPwmSample.Wrapper.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);result=model(a,folder,ir,native,entry='run_legacy_pwm',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config,forcedGc=True,observedDutyUpdates=40);checks.append(result);print('PASS original PWM',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'production STM32 GPIO/PWM adapters and port core with HAL boundary doubles, not a chip emulator','original':{'path':str(a.original.resolve()),'sha256':hashlib.sha256(a.original.read_bytes()).hexdigest(),'patched':False},'scope':'40 checked duty updates in both directions then explicit sleep boundary; infinite Main is not completed; captured native tokens cleaned by harness before clearing statics','checks':checks},indent=2)+'\n')
