"""Pulse-counter signed 64-bit snapshot and optional BSP ownership CPU models."""
import argparse,json,os,hashlib,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
p.add_argument('--feed',type=Path)
p.add_argument('--entries',nargs='+')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--riscv-gcc',type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples64')
p.add_argument('--snapshot',type=Path)
p.add_argument('--legacy',action='store_true')
p.add_argument('--legacy-sample',type=Path)


a=p.parse_args();out=a.output.resolve()
if a.legacy_sample and not a.legacy:p.error('--legacy-sample requires --legacy')
if 'LegacyOriginal' in (a.entries or []) and not a.legacy_sample:p.error('LegacyOriginal requires --legacy-sample')
if a.legacy and (not a.entries or a.snapshot or any(not x.startswith('Legacy') for x in (a.entries or []))):p.error('--legacy uses explicit Legacy entries without --snapshot')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RV32')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Pulse.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkTasks>true</NilFrameworkTasks><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/pulse/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages')
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/pulse/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
if a.legacy:
 project.write_text(project.read_text().replace('</ItemGroup>','<Compile Include="'+str(REPO/'tests/pulse/LegacyCases.cs')+'"/></ItemGroup>'))
if a.legacy_sample:
 project.write_text(project.read_text().replace('</ItemGroup>',''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'tests/pulse/LegacyOriginal.cs',a.legacy_sample.resolve()])+'</ItemGroup>'))
if a.snapshot:
 tree=ET.parse(project);root=tree.getroot();props=root.find('PropertyGroup');platform=props.find('NilFrameworkPlatform')
 if platform is None:platform=ET.SubElement(props,'NilFrameworkPlatform')
 platform.text='ESP32'
 for source in [REPO/'tests/pulse/OriginalWrapper.cs',a.snapshot/'samples/Gpio/Esp32PulseCounter/Program.cs']:ET.SubElement(root.find('ItemGroup'),'Compile',Include=str(source))
 tree.write(project,encoding='utf-8')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Pulse/'+config.lower()+'/Pulse.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Pulse/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries or ['Values','Failures','Capacity','Oom','Unavailable']+(['Original'] if a.snapshot else []):
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   method='PulseTests.OriginalWrapper.Run' if entry=='Original' else 'PulseTests.'+('LegacyCases' if entry.startswith('Legacy') else 'Cases')+'.'+entry
   run([a.dotnet,a.compiler,assembly,method,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DPULSE_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   native=[REPO/'framework/native/pulse.c',REPO/'tests/pulse/model.c']
   if a.legacy:
    sdk=folder/'sdk';sdk.mkdir(exist_ok=True)
    for name in ['driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
     path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "'+('analog_sdk.h' if entry=='LegacyOriginal' else 'sdk_model.h')+'"\n',encoding='ascii')
    a.native_flags+=['-DPULSE_LEGACY=1','-DNILFRAMEWORK_ESP32=1',*(['-DPULSE_BORROW_UNAVAILABLE=1'] if entry=='LegacyUnavailable' else []),'-I'+str(sdk),'-I'+str(REPO/'tests/ports')]
    native += [REPO/'tests/pulse/legacy-board.c',REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/devices.c',REPO/'tests/ports/sdk_model.c']
   a.native_source_flags={}
   if entry=='LegacyOriginal':
    a.native_flags+=['-DPULSE_LEGACY_ORIGINAL=1','-I'+str(REPO/'tests/analog')]
    path=sdk/'esp_adc/adc_oneshot.h';path.parent.mkdir(exist_ok=True);path.write_text('#include "analog_sdk.h"\n')
    path=sdk/'driver/ledc.h';path.write_text('#include "analog_sdk.h"\n')
    native += [REPO/'framework/native/analog.c',REPO/'platforms/esp32/analog.c',REPO/'tests/analog/sdk.c']
    a.native_source_flags={str(REPO/'framework/native/pulse.c'):['-Dhex_pulse_open_gpio=pulse_legacy_core_open_gpio'],str(REPO/'framework/native/analog.c'):['-Dhex_pwm_controller_open=pulse_legacy_core_pwm_open','-Dhex_pwm_run=pulse_legacy_core_pwm_run'],str(REPO/'platforms/esp32/devices.c'):['-Dhex_thread_sleep_ms=pulse_legacy_core_sleep']}
   if entry=='Original':
    sdk=folder/'sdk';sdk.mkdir(exist_ok=True)
    for name in ['esp_adc/adc_oneshot.h','driver/ledc.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
     path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "analog_sdk.h"\n',encoding='ascii')
    a.native_flags+=['-DPULSE_ORIGINAL=1','-DNILFRAMEWORK_ESP32=1',*['-I'+str(p) for p in [sdk,REPO/'tests/analog',REPO/'tests/ports']]]
    native+=[REPO/'tests/pulse/original-board.c',REPO/'framework/native/analog.c',REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/analog.c',REPO/'platforms/esp32/devices.c',REPO/'tests/analog/sdk.c',REPO/'tests/ports/sdk_model.c']
   result=model(a,folder,ir,native,entry='run_pulse',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=1 if entry=='LegacyOriginal' else 3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':('production ESP GPIO/PWM adapters with SDK doubles and deterministic borrowed-input pulse BSP' if a.legacy else 'optional pulse-counter native core with deterministic atomic snapshot BSP; no PCNT/PIO/TIM driver, physical edges or overflow IRQ emulation'),'originalLegacySample':{'path':str(a.legacy_sample.resolve()),'sha256':hashlib.sha256(a.legacy_sample.read_bytes()).hexdigest(),'patched':False,'scope':'three finite PWM/count intervals including the F6 loop body; explicit boundary at fourth sleep, not completion of infinite Main; captured native tokens cleaned by harness before clearing managed statics'} if a.legacy_sample else None,'checks':checks},indent=2)+'\n')
