"""Board selection: list, validate/generate, or build a selected sample in one command."""
import argparse,json,os,subprocess,sys
from pathlib import Path
from work_paths import BUILDS,TOOLS
from board_profiles import REPO,ProfileError,generate,load,resolve,require,validate

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('command',choices=['list','generate','build']);p.add_argument('--board');p.add_argument('--output',type=Path);p.add_argument('--app',choices=['cpu','runtime','devices','blink','gpio-irq-loopback','uart-loopback','spi-loopback','spi-dma-loopback','spi-dma-recovery','mixed-debug','gc','peripherals','peripheral-fixture'],default='runtime');p.add_argument('--configuration',choices=['Debug','Release'],default='Debug')
    for name in ['dotnet','llvm-bin','pico-sdk','arm-toolchain','picotool-dir','ninja','vendor-root','cmsis-core','feed','linker-cache']:p.add_argument('--'+name)
    for name in ['esp-idf','idf-python','idf-tools']:p.add_argument('--'+name)
    for name in ['zephyr-workspace','zephyr-python']:p.add_argument('--'+name)
    p.add_argument('--offline',action='store_true');p.add_argument('--run-model',action='store_true');p.add_argument('--model-repetitions',type=int);p.add_argument('--heap-bytes',type=int);p.add_argument('--stack-bytes',type=int)
    p.add_argument('--optimize-managed',action='store_true',help='Enable verified managed inlining/borrowed roots for runtime samples')
    p.add_argument('--usb-debug',action='store_true',help='Debug-only cooperative USB agent (runtime or mixed-debug app)')
    p.add_argument('--framework-version',help='Explicit STM32 framework capability package version')
    p.add_argument('--native-lto',action='store_true',help='Explicit STM32 Release native LTO')
    p.add_argument('--fixture-workload',choices=['all','devices','analog','uart','async'],default='all')
    a=p.parse_args()
    if a.app=='peripheral-fixture':
        from peripheral_board_command import execute
        execute(a);return
    if a.command=='list':
        from device_profiles import selectable,select
        for row in selectable():
            profile=select(row['id'],row['version'],row['revision'])
            print(profile['id']+' [board] '+profile['chip'])
        return
    from board_bootstrap import targets,build as build_bootstrap
    if a.board in targets() and targets()[a.board]['backend']!='native-profile':
        build_bootstrap(a);return
    require(bool(a.board),'--board is required');profile,_,_=validate(load(resolve(a.board)))
    out=(a.output or BUILDS/'boards'/profile['id']/a.app/a.configuration).resolve()
    if a.command=='generate':print(json.dumps(generate(a.board,out),indent=2));return
    if profile.get('platform')=='STM32':
        require(a.app in ['runtime','gc','peripherals'],'Selected STM32 BSP sample must be runtime, gc or peripherals')
        require(not a.usb_debug and not a.optimize_managed,'STM32 uses its selected Debug/Release profile; RP USB debug flags do not apply')
        tools=TOOLS;pico=Path.home()/'.pico-sdk'
        settings={'dotnet':a.dotnet or os.environ.get('DOTNET_HOST_PATH') or str(Path.home()/'.dotnet/dotnet.exe'),
                  'llvm-bin':a.llvm_bin or os.environ.get('NILFRAMEWORK_LLVM_BIN') or str(tools/'clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin'),
                  'arm-toolchain':a.arm_toolchain or os.environ.get('PICO_TOOLCHAIN_PATH') or str(pico/'toolchain/14_2_Rel1'),
                  'vendor-root':a.vendor_root or os.environ.get('NILFRAMEWORK_STM32_VENDOR_ROOT'),
                  'cmsis-core':a.cmsis_core or os.environ.get('NILFRAMEWORK_CMSIS_CORE') or str(tools/'CMSIS_5'),
                  'feed':a.feed or os.environ.get('NilFrameworkFrameworkFeed')}
        for key,value in settings.items():require(bool(value) and Path(value).exists(),'Supply --'+key+' or its documented environment variable')
        command=[sys.executable,str(REPO/'tooling/build-stm32-smoke.py'),'--board',str(a.board),'--workload',{'runtime':'system','gc':'gc','peripherals':'peripherals'}[a.app],'--configuration',a.configuration,'--output',str(out)]
        for key,value in settings.items():command+=['--'+key,value]
        require(a.model_repetitions is None or (a.run_model and 1<=a.model_repetitions<=10000),'--model-repetitions requires --run-model and a value from 1 to 10000')
        if a.offline:command+=['--offline']
        if a.framework_version:command+=['--framework-version',a.framework_version]
        if a.native_lto:command+=['--native-lto']
        if a.linker_cache:command+=['--linker-cache',a.linker_cache]
        if a.run_model:command+=['--run-model']
        if a.model_repetitions is not None:command+=['--model-repetitions',str(a.model_repetitions)]
        if a.heap_bytes is not None:command+=['--heap-bytes',str(a.heap_bytes)]
        if a.stack_bytes is not None:command+=['--stack-bytes',str(a.stack_bytes)]
        subprocess.run(command,check=True);print(out/'build-report.json');return
    require(a.app not in ['gc','peripherals'] and not a.offline and not a.linker_cache and not a.run_model and a.model_repetitions is None and a.heap_bytes is None and a.stack_bytes is None,'These sample/reservation/model options belong to the STM32 BSP workflow')
    if a.usb_debug:require(a.app in ('runtime','mixed-debug') and a.configuration=='Debug' and not a.optimize_managed,'USB debug requires unoptimized Debug runtime app')
    if a.app=='mixed-debug':
        require(a.usb_debug,'mixed-debug requires --usb-debug')
        require(profile['chip'] in ('RP2350','RP2354'),'mixed-debug currently supports RP2350/RP2354 ARM only')
    if a.app=='blink':require(profile['chip']=='RP2350' and profile['package']=='B' and profile['gpio'].get('Led')==25,'GpioBlink requires the Olimex RP2350B GPIO25 LED profile')
    if a.app in ('spi-loopback','spi-dma-loopback','spi-dma-recovery'):require(profile['chip']=='RP2350' and profile['package']=='B' and any((b['controller'],b['sck'],b['mosi'],b['miso'])==(0,6,7,4) for b in profile['spi']),'SPI loopback requires RP2350B SPI0 SCK6/MOSI7/MISO4')
    if a.app=='spi-dma-recovery':require(profile['gpio'].get('Led')==25,'GPIO benchmark requires LED GPIO25')
    app_config=None
    if a.app=='devices':
        from devices_demo_config import generate as generate_app
        # Application requirements are validated outside the platform/library API.
        app_config=generate_app(profile,out/'app/Application.generated.cs')
    manifest=generate(a.board,out/'board');tools=TOOLS;pico=Path.home()/'.pico-sdk'
    settings={'LlvmBin':a.llvm_bin or os.environ.get('NILFRAMEWORK_LLVM_BIN') or str(tools/'clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin'),'PicoSdk':a.pico_sdk or os.environ.get('PICO_SDK_PATH') or str(pico/'sdk/2.2.0'),'ArmToolchain':a.arm_toolchain or os.environ.get('PICO_TOOLCHAIN_PATH') or str(pico/'toolchain/14_2_Rel1'),'PicotoolDir':a.picotool_dir or os.environ.get('picotool_DIR') or str(pico/'picotool/2.2.0-a4/picotool'),'Ninja':a.ninja or str(pico/'ninja/v1.12.1/ninja.exe')}
    for key,value in settings.items():require(Path(value).exists(),'Missing '+key+': '+value+'; supply tool override')
    script={'uart-loopback':'build-runtime-smoke.ps1','gpio-irq-loopback':'build-runtime-smoke.ps1','cpu':'build.ps1','runtime':'build-runtime-smoke.ps1','blink':'build-runtime-smoke.ps1','spi-loopback':'build-runtime-smoke.ps1','spi-dma-loopback':'build-runtime-smoke.ps1','spi-dma-recovery':'build-runtime-smoke.ps1','mixed-debug':'build-runtime-smoke.ps1','devices':'build-devices-demo.ps1'}[a.app]
    command=['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(REPO/'tooling'/script),'-Output',str(out),'-Configuration',a.configuration,'-Package',profile['package'],'-BoardProfileDir',str(out/'board')]
    if app_config:command+=['-AppConfigFile',str(app_config)]
    if a.app=='mixed-debug':
        command+=['-Sample','MixedUsbDebug']
    if a.app=='uart-loopback':
        require(profile['id']=='olimex-rp2350-pico2-xl' and {4,5}.issubset(set(profile['exposed'])),'UART loopback requires Olimex GPIO4/5 profile')
        command+=['-Sample','UartHardwareLoopback']
    if a.app=='gpio-irq-loopback':
        require(profile['chip']=='RP2350' and profile['package']=='B' and {4,7}.issubset(set(profile['exposed'])),'GPIO IRQ test requires reviewed Olimex GPIO4/7')
        command+=['-Sample','GpioIrqLoopback']
    if a.app=='blink':command+=['-Sample','GpioBlink']
    if a.app=='spi-loopback':command+=['-Sample','SpiLoopback']
    if a.app=='spi-dma-loopback':command+=['-Sample','SpiDmaLoopback']
    if a.app=='spi-dma-recovery':command+=['-Sample','SpiDmaRecovery']
    if a.usb_debug:command+=['-UsbDebug']
    if a.optimize_managed:
        require(a.app in ('runtime','blink','gpio-irq-loopback','uart-loopback','spi-loopback','spi-dma-loopback','spi-dma-recovery'),'Managed optimization requires a runtime sample')
        command+=['-OptimizeManaged']
    for key,value in settings.items():
        if key!='Ninja' or a.app!='cpu':command+=['-'+key,value]
    env=os.environ.copy();env.pop('PSModulePath',None);env['PATH']=str(Path(settings['Ninja']).parent)+os.pathsep+env.get('PATH','')
    if a.dotnet:env['PATH']=str(Path(a.dotnet).resolve().parent)+os.pathsep+env['PATH']
    subprocess.run(command,env=env,check=True)
    report=load(out/'build-report.json');report['boardProfile']={'id':profile['id'],'kind':profile['kind'],'chip':profile['chip'],'package':profile['package'],'crystalHz':profile['crystalHz'],'flashBytes':profile['flashBytes'],'flashPart':profile.get('flashPart','integrated'),'sourceSha256':manifest['sourceSha256'],'manifest':str(out/'board/board.manifest.json'),'hardwareValidated':False}
    report['managedOptimizations']=a.optimize_managed
    report['usbDebug']=a.usb_debug
    (out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print('BOARD '+profile['id']+' -> '+str(out/'firmware')+' (built only; no hardware)')
if __name__=='__main__':
    try:main()
    except (ProfileError,subprocess.CalledProcessError) as e:print('HA-BOARD: '+str(e),file=sys.stderr);sys.exit(1)
