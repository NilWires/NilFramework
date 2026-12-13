"""C# -> production settings journal -> SDK doubles, CPU execution and fault cleanup."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--pads',type=int,choices=[30,48],default=48)
p.add_argument('--heap-bytes',type=int,default=65536)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--configurations',nargs='+',choices=['Debug','Release'],default=['Debug','Release'])
p.add_argument('--entries',nargs='+',default=['Values','Limits','Failure','Ownership'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if a.heap_bytes<4096 or a.heap_bytes>131072:p.error('Choose heap bytes in 4096..131072')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
sdk=out/'sdk';sdk.mkdir(exist_ok=True)
for name in ['hardware/powman.h','hardware/watchdog.h','hardware/regs/watchdog.h','hardware/structs/watchdog.h','esp_system.h','esp_task_wdt.h','freertos/FreeRTOS.h','freertos/task.h','sys/time.h','stm32f4xx_hal.h']:
    path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "system_sdk.h"\n')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
a.sanitize=True;a.native_flags=['-DHA_SETTINGS_HEAP_BYTES='+str(a.heap_bytes),'-DNILFRAMEWORK_'+a.platform+'=1','-DNILFRAMEWORK_SYSTEM_MODEL_RESET_RETURNS=1','-DNUM_BANK0_GPIOS='+str(a.pads),*['-I'+str(x) for x in [sdk,REPO/'tests/settings',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/'tests/settings/model.c',REPO/'tests/settings/bridge.c',REPO/'framework/native/settings.c']
# Map fake XIP/Flash addresses in the CPU emulator or this test process only.
import interop_models,ctypes
base,size=(0x11000000,2097152) if a.platform=='RP2354' else (0x08000000,1048576)
if a.platform!='ESP32':
 if 'host' in a.architectures:
  kernel=ctypes.WinDLL('kernel32',use_last_error=True);kernel.VirtualAlloc.restype=ctypes.c_void_p
  ptr=kernel.VirtualAlloc(ctypes.c_void_p(base),ctypes.c_size_t(size),0x3000,4)
  if ptr!=base:raise RuntimeError('Unable to reserve fake low-address Flash mapping')
 original=interop_models.ArmMachine
 class FlashArm(original):
  def __init__(self,*args):
   super().__init__(*args);self.cpu.mem_map(base,size)
 interop_models.ArmMachine=FlashArm
 import sys
 sys.path.insert(0,str(REPO/'tests'))
 import riscv_machine
 rv_original=riscv_machine.RiscvMachine
 class FlashRv(rv_original):
  def __init__(self,*args):
   super().__init__(*args);self.cpu.mem_map(base,size)
 riscv_machine.RiscvMachine=FlashRv
for name in ['hardware/flash.h','hardware/regs/addressmap.h','pico/flash.h','nvs.h','nvs_flash.h','freertos/FreeRTOS.h','freertos/task.h','stm32f4xx_hal.h']:
 path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "providers.h"\n')
a.native_flags += ['-include',str(REPO/'tests/settings/providers.h')]
native=[REPO/'tests/settings/providers.c',REPO/'tests/settings/bridge.c',REPO/'framework/native/settings.c',REPO/('platforms/'+('rp2354/devices' if a.platform=='RP2354' else a.platform.lower())+'/settings.c')]
checks=[]
for config in a.configurations:
    project=REPO/'tests/settings/Settings.csproj';references=[]
    if a.feed:
        os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
        project=out/'Binary.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+a.platform+'</NilFrameworkPlatform><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/settings/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="0.1.0-preview.30"/></ItemGroup></Project>')
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:NilFrameworkPlatform='+a.platform,'-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    name='Binary' if a.feed else 'Settings';assembly=out/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll')
    if a.feed:
        assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
        references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry in a.entries:
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Settings.ll'
            run([a.dotnet,compiler,assembly,'SettingsTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            check=model(a,folder,ir,native,entry='run_settings',arch=arch,opt='0' if config=='Debug' else '2')
            check.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True,journalFailureRecovery=True);checks.append(check);print('PASS',a.platform,config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'managedArenaBytes':a.heap_bytes,'reservationsAreMeasuredPeaks':False,'platform':a.platform,'backend':'production journal and vendor adapter with SDK doubles / fake mapped Flash','profile':'binary' if a.feed else 'source','pads':a.pads if a.platform=='RP2354' else None,'checks':checks},indent=2)+'\n')
