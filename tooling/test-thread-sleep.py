"""Bounded Thread.Sleep and scalar Convert on CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30');p.add_argument('--dotnet',required=True);p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--pads',type=int,choices=[30,48],default=48)
p.add_argument('--heap-bytes',type=int,default=65536)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--configurations',nargs='+',choices=['Debug','Release'],default=['Debug','Release'])
p.add_argument('--entries',nargs='+',default=['Validation','FiniteOnly','CallbackBoundary','Failures','Conversions'])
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
a.sanitize=True;a.native_flags=['-DHA_SETTINGS_HEAP_BYTES='+str(a.heap_bytes),'-DNILFRAMEWORK_'+a.platform+'=1','-DNILFRAMEWORK_SYSTEM_MODEL_RESET_RETURNS=1','-DNUM_BANK0_GPIOS='+str(a.pads),*['-I'+str(x) for x in [sdk,REPO/'tests/thread-sleep',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/'tests/thread-sleep/bridge.c',REPO/'tests/thread-sleep/model.c']
checks=[]
for config in a.configurations:
    project=REPO/'tests/thread-sleep/Sleep.csproj';references=[]
    if a.feed:
        os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
        project=out/'Binary.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+a.platform+'</NilFrameworkPlatform><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/thread-sleep/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="'+a.framework_version+'"/></ItemGroup></Project>')
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:NilFrameworkPlatform='+a.platform,'-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    name='Binary' if a.feed else 'Sleep';assembly=out/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll')
    if a.feed:
        assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
        references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry in a.entries:
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Sleep.ll'
            run([a.dotnet,compiler,assembly,'SleepTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            if entry=='FiniteOnly':assert 'hex_gpio_irq_poll_timed' not in ir.read_text(encoding='utf-8'),'Finite Thread.Sleep must not make the scheduler and its GPIO adapter reachable'
            check=model(a,folder,ir,native,entry='run_sleep',arch=arch,opt='0' if config=='Debug' else '2')
            check.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True,sleepBoundaryContracts=True);checks.append(check);print('PASS',a.platform,config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'managedArenaBytes':a.heap_bytes,'reservationsAreMeasuredPeaks':False,'platform':a.platform,'backend':'managed finite sleep / scalar conversions with native spy','profile':'binary' if a.feed else 'source','pads':a.pads if a.platform=='RP2354' else None,'checks':checks},indent=2)+'\n')
