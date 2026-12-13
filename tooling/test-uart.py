"""C# -> production UART adapters -> SDK doubles, CPU execution and fault cleanup."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--pads',type=int,choices=[30,48],default=48)
p.add_argument('--rp-uart-source',type=Path,help='Explicit RP adapter source override for regression mutation checks')
p.add_argument('--heap-bytes',type=int,default=65536)
p.add_argument('--framework-version',default='0.1.0-preview.30')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--configurations',nargs='+',choices=['Debug','Release'],default=['Debug','Release'])
p.add_argument('--entries',nargs='+',default=['Bytes','Text','Events','Lifecycle','Timeouts','Validation','Failures','DelayedReceive','SampleProgram','Burst'])
a=p.parse_args();out=a.output.resolve()
a.native_source_flags={str(REPO/'tests/ports/sdk_model.c'):['-DHEX_UART_SDK_WAIT=1']}
if a.platform=='RP2354':a.native_source_flags[str(REPO/'tests/uart/board.c')]=['-DHEX_UART_SDK_WAIT=1']
if out.is_relative_to(REPO):p.error('Use external outputs')
if a.rp_uart_source and (a.platform!='RP2354' or not a.rp_uart_source.is_file()):p.error('--rp-uart-source requires RP2354 and an existing source')
if a.heap_bytes<4096 or a.heap_bytes>131072:p.error('Choose heap bytes in 4096..131072')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
sdk=out/'sdk';sdk.mkdir(exist_ok=True)
for name in ['hardware/uart.h','hardware/irq.h','driver/uart.h','freertos/queue.h','pico/time.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h','stm32f4xx_hal.h']:
    path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "uart_sdk.h"\n')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
a.sanitize=True;a.native_flags=['-DHA_UART_HEAP_BYTES='+str(a.heap_bytes),'-DNILFRAMEWORK_'+a.platform+'=1','-DNUM_BANK0_GPIOS='+str(a.pads),*['-I'+str(x) for x in [sdk,REPO/'tests/uart',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/('tests/uart/'+s+'.c') for s in ['board','sdk','bridge','contracts']]+[REPO/'framework/native/uart.c']
if a.platform=='RP2354':native += [REPO/('platforms/rp2354/devices/'+s+'.c') for s in ['devices','uart','async','async_managed']]+[REPO/'tests/pico_devices/dma_model.c']
else:native += [REPO/'framework/native/port_devices.c',REPO/('platforms/'+a.platform.lower()+'/devices.c'),REPO/('platforms/'+a.platform.lower()+'/uart.c'),REPO/'tests/ports/sdk_model.c']
if a.rp_uart_source:native=[a.rp_uart_source.resolve() if x==REPO/'platforms/rp2354/devices/uart.c' else x for x in native]
checks=[]
for config in a.configurations:
    project=REPO/'tests/uart/Uart.csproj';references=[]
    if a.feed:
        os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
        project=out/'Binary.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+a.platform+'</NilFrameworkPlatform><DefineConstants>$(DefineConstants);NILFRAMEWORK_'+a.platform+'</DefineConstants><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/uart/Cases.cs')+'"/><Compile Include="'+str(REPO/'samples/UartLoopback/Program.cs')+'"/><PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="'+a.framework_version+'"/></ItemGroup></Project>')
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:NilFrameworkPlatform='+a.platform,'-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    name='Binary' if a.feed else 'Uart';assembly=out/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll')
    if a.feed:
        assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
        references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry in a.entries:
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Uart.ll'
            run([a.dotnet,compiler,assembly,'UartTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            check=model(a,folder,ir,native,entry='run_uart',arch=arch,opt='0' if config=='Debug' else '2')
            check.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True,nativeFaultContracts=True);checks.append(check);print('PASS',a.platform,config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'managedArenaBytes':a.heap_bytes,'reservationsAreMeasuredPeaks':False,'platform':a.platform,'backend':'production adapter with SDK doubles','profile':'binary' if a.feed else 'source','pads':a.pads if a.platform=='RP2354' else None,'checks':checks},indent=2)+'\n')
