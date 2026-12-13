"""Select no-application-pin bootstrap images by board identity, never flash."""
import os,subprocess,sys
from pathlib import Path
from work_paths import TOOLS
from board_profiles import REPO,load,require

def targets():
    data=load(REPO/'tooling/board-targets.json');require(data['format']==1,'Unsupported bootstrap target catalog')
    rows=data['boards'];require(len({r['id'] for r in rows})==len(rows),'Duplicate bootstrap target ID')
    return {r['id']:r for r in rows}

def build(a):
    row=targets()[a.board]
    require(a.command=='build','Use build for this SDK-owned target; standalone profile generation is not available')
    require(a.app in row['workloads'],'Unsupported workload for this bootstrap board; available: '+', '.join(row['workloads']))
    require(not a.usb_debug and not a.optimize_managed,'Bootstrap images have explicit settings; RP USB debugger/optimization flags do not apply')
    require(a.output is not None,'Supply a new external --output for bootstrap firmware')
    out=a.output.resolve();require(not out.exists() and not out.is_relative_to(REPO),'Use a new external output directory')
    tools=TOOLS;dotnet=a.dotnet or os.environ.get('DOTNET_HOST_PATH') or str(Path.home()/'.dotnet/dotnet.exe')
    llvm=a.llvm_bin or os.environ.get('NILFRAMEWORK_LLVM_BIN') or str(tools/'clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin')
    if row['platform']=='NRF54L15':
        require(a.configuration=='Release','nRF54 SDK firmware currently uses Release; Debug is tested on CPU models')
        require(not a.native_lto and not a.offline and not a.linker_cache and not a.framework_version and a.heap_bytes is None and a.stack_bytes is None and a.model_repetitions is None,'These options do not apply to the nRF54 Zephyr profile')
        values={'workspace':a.zephyr_workspace or os.environ.get('NILFRAMEWORK_ZEPHYR_WORKSPACE'),'zephyr-python':a.zephyr_python or os.environ.get('NILFRAMEWORK_ZEPHYR_PYTHON'),'arm-toolchain':a.arm_toolchain or os.environ.get('PICO_TOOLCHAIN_PATH') or str(Path.home()/'.pico-sdk/toolchain/14_2_Rel1')}
        args=[sys.executable,str(REPO/'tooling/build-nrf54l15.py'),'--output',str(out),'--dotnet',dotnet,'--llvm-bin',llvm,'--workload','peripherals' if a.app=='peripherals' else 'runtime']
        for key,value in values.items():
            require(bool(value) and Path(value).exists(),'Supply --'+('zephyr-workspace' if key=='workspace' else key)+' for this target');args+=['--'+key,str(value)]
        if a.run_model:args+=['--run-model']
        subprocess.run(args,check=True)
        report=load(out/'build-report.json');require(report.get('result')=='pass','nRF54 backend build did not pass')
        print('BUILT nrf54l15dk; no hardware accessed');return
    args=[sys.executable,str(REPO/'tooling'/('build-stm32-smoke.py' if row['platform']=='STM32' else 'build-esp32-runtime.py')),'--output',str(out),'--dotnet',dotnet,'--llvm-bin',llvm]
    if row['platform']=='STM32':
        values={'arm-toolchain':a.arm_toolchain or os.environ.get('PICO_TOOLCHAIN_PATH') or str(Path.home()/'.pico-sdk/toolchain/14_2_Rel1'),'vendor-root':a.vendor_root or os.environ.get('NILFRAMEWORK_STM32_VENDOR_ROOT'),'cmsis-core':a.cmsis_core or os.environ.get('NILFRAMEWORK_CMSIS_CORE') or str(tools/'CMSIS_5'),'feed':a.feed or os.environ.get('NilFrameworkFrameworkFeed')}
        args+=['--chips',row['chip'],'--workload',{'runtime':'system','gc':'gc'}[a.app],'--configuration',a.configuration]
        for name in ['framework_version','heap_bytes','stack_bytes','model_repetitions','linker_cache']:
            value=getattr(a,name)
            if value is not None:args+=['--'+name.replace('_','-'),str(value)]
        for name in ['run_model','offline','native_lto']:
            if getattr(a,name):args+=['--'+name.replace('_','-')]
    else:
        require(a.configuration=='Release','ESP32 runtime bootstrap currently supports Release')
        require(not a.run_model and not a.native_lto and not a.offline and not a.linker_cache and not a.framework_version and a.heap_bytes is None and a.stack_bytes is None and a.model_repetitions is None,'These STM32 options do not apply to the ESP32 runtime bootstrap')
        values={'esp-idf':a.esp_idf or os.environ.get('IDF_PATH'),'idf-python':a.idf_python,'idf-tools':a.idf_tools or os.environ.get('IDF_TOOLS_PATH')}
    for key,value in values.items():
        require(bool(value) and Path(value).exists(),'Supply --'+key+' for this target')
        args+=['--'+key,str(value)]
    subprocess.run(args,check=True)
    # Annotation preserves the distinction: these STM32 images do not implement
    # the board's GPIO/AF/DMA/console routing simply by linking an MCU startup.
    report=load(out/'report.json' if row['platform']=='STM32' else out/'build-report.json')
    require(report.get('result')=='pass','Bootstrap backend did not produce a successful completed report')
    report.update(boardId=row['id'],bootstrapBackend=row['backend'],peripheralPinProfileImplemented=False,flashed=False,hardwareValidated=False)
    (out/'build-report.json').write_text(__import__('json').dumps(report,indent=2)+'\n',encoding='utf-8')
    print('BUILT bootstrap '+row['id']+'; no hardware accessed')
