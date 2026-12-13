"""Shared freestanding ARM/x64 execution helpers; never opens hardware ports."""
import ctypes,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
RUNTIME=[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','memory','arm_memory']]
def run(command,log):
    x=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace')
    Path(log).parent.mkdir(parents=True,exist_ok=True);Path(log).write_text(x.stdout,encoding='utf-8')
    if x.returncode:raise RuntimeError(str(log)+': '+x.stdout[-5000:])
    return x.stdout
def model(a,folder,ir,native,entry='run_marshalling',arch='arm',opt='0',repeat=3):
    folder.mkdir(parents=True,exist_ok=True);objects=[]
    runtime=RUNTIME
    profile_ir=ir.read_text(encoding='utf-8')
    if '@hex_object_clone(' in profile_ir:
        clone_source=REPO/'framework/native/object_clone.c'
        if clone_source not in native:native=[*native,clone_source]
        clone_include='-I'+str(REPO/'framework/native')
        if clone_include not in getattr(a,'native_flags',[]):a.native_flags=[*getattr(a,'native_flags',[]),clone_include]
    trace_profile=getattr(a,'trace_profile',False) or '@hex_stack_trace(' in profile_ir or '@hex_weak_' in profile_ir
    if trace_profile:
        from trace_runtime import prepare
        overlay=prepare(REPO,folder/'trace-runtime')
        runtime=[overlay.get(source.name,source) for source in RUNTIME]
        native=[*native,REPO/'framework/native/stacktrace.c']
    if getattr(a,'native_math',False):
        # Standard C prototypes; implementations are actual host CRT/newlib,
        # not math doubles. Firmware builds use their SDK's own math.h.
        (folder/'math.h').write_text('double exp(double); double log(double); double sqrt(double); double pow(double,double);\n')
        native=[*native,REPO/'framework/native/math.c']
        if arch=='riscv':
            # ESP newlib expects RTOS-owned errno storage. This standalone
            # single-owner CPU harness has no RTOS; only replace that storage,
            # never the libm implementation or its IEEE results.
            errno=folder/'errno-model.c';errno.write_text('int *__errno(void){static int value;return &value;}\n')
            native.append(errno)
    for i,source in enumerate([ir,*runtime,*native]):
        obj=folder/(str(i)+'.o');objects.append(obj)
        target=['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16'] if arch=='arm' else ['--target=x86_64-pc-windows-msvc']
        if arch=='riscv':target=['--target=riscv32-unknown-elf','-march=rv32imac_zicsr_zifencei','-mabi=ilp32']
        flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-I'+str(REPO/'runtime/include'),'-I'+str(ir.parent)]
        if source.suffix!='.ll':flags+=getattr(a,'native_flags',[])
        if trace_profile and source.suffix!='.ll':flags+=['-I'+str(REPO/'framework/native')]
        if source.suffix!='.ll':flags+=getattr(a,'native_source_flags',{}).get(str(source),[])
        if getattr(a,'sanitize',False) and source.suffix=='.c' and not (getattr(a,'native_compiler','clang')=='gcc' and arch=='arm'):flags+=['-fsanitize=undefined','-fsanitize-trap=undefined']
        cc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe' if getattr(a,'native_compiler','clang')=='gcc' and arch=='arm' and source.suffix=='.c' else a.llvm_bin/'clang.exe'
        if cc.name=='arm-none-eabi-gcc.exe':target=target[1:]
        run([cc,*target,'-O'+opt,'-g','-ffunction-sections','-fdata-sections',*flags,'-c',source,'-o',obj],folder/(str(i)+'.log'))
    if arch=='riscv':
        lib=run([a.riscv_gcc,'-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-print-libgcc-file-name'],folder/'libgcc.log').strip()
        libraries=[lib]
        if getattr(a,'native_math',False):
            libraries=['--start-group',lib,*[run([a.riscv_gcc,'-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-print-file-name='+name],folder/(name+'.log')).strip() for name in ['libm.a','libc.a']],'--end-group']
        elf=link(a.llvm_bin,folder,ir.stem,entry,[*objects,*getattr(a,'native_libraries',[]),*libraries],gc_sections=getattr(a,'gc_sections',False))
        from riscv_machine import RiscvMachine
        machine=RiscvMachine(a.llvm_bin,elf,flash_bytes=getattr(a,'model_flash_bytes',0x80000));values=[machine.call(entry) for _ in range(repeat)]
    elif arch=='arm':
        libraries=[a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a']
        if getattr(a,'native_math',False):
            libraries=['--start-group',*libraries,*[run([a.arm_toolchain/'bin/arm-none-eabi-gcc.exe','-mcpu=cortex-m33','-mthumb','-mfloat-abi=soft','-print-file-name='+name],folder/(name+'.log')).strip() for name in ['libm.a','libc.a']],'--end-group']
        elf=link(a.llvm_bin,folder,ir.stem,entry,[*objects,*getattr(a,'native_libraries',[]),*libraries],gc_sections=getattr(a,'gc_sections',False))
        machine=ArmMachine(a.llvm_bin,elf,flash_bytes=getattr(a,'model_flash_bytes',0x80000))
        for address,size in getattr(a,'model_memory_regions',[]):machine.cpu.mem_map(address,size)
        setup=getattr(a,'model_setup',None)
        if setup:setup(machine)
        machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
        machine.instruction_limit=getattr(a,'model_instruction_limit',machine.instruction_limit)
        values=[machine.call(entry) for _ in range(repeat)]
    else:
        (folder/'ntdll.def').write_text('LIBRARY ntdll.dll\nEXPORTS\n__chkstk\n',encoding='ascii')
        run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',folder/'ntdll.def','-l',folder/'ntdll.lib'],folder/'stack-probe.log')
        (folder/'kernel32.def').write_text('LIBRARY kernel32.dll\nEXPORTS\nCreateThread\nWaitForSingleObject\nCloseHandle\nSwitchToThread\nGetTickCount64\n',encoding='ascii')
        run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',folder/'kernel32.def','-l',folder/'kernel32.lib'],folder/'kernel32.log')
        libraries=[]
        if getattr(a,'native_math',False):
            (folder/'ucrtbase.def').write_text('LIBRARY ucrtbase.dll\nEXPORTS\nexp\nlog\npow\nsqrt\n',encoding='ascii')
            run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',folder/'ucrtbase.def','-l',folder/'ucrtbase.lib'],folder/'ucrtbase.log');libraries=[folder/'ucrtbase.lib']
        diagnostic_symbol=getattr(a,'model_diagnostic_symbol',None)
        dll=folder/(ir.stem+'.dll');run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/opt:ref','/export:'+entry,*(['/export:'+diagnostic_symbol] if diagnostic_symbol else []),'/out:'+str(dll),*objects,folder/'ntdll.lib',folder/'kernel32.lib',*getattr(a,'native_libraries',[]),*libraries],folder/'link.log')
        library=ctypes.CDLL(str(dll));values=[getattr(library,entry)() for _ in range(repeat)]
    diagnostic=None
    if arch=='host' and any(values) and getattr(a,'model_diagnostic_symbol',None):
        diagnostic=bytes((ctypes.c_uint16*128).in_dll(library,a.model_diagnostic_symbol)).decode('utf-16-le').rstrip('\0')
    if arch!='host' and any(values) and 'task_test_error' in machine.symbols:
        diagnostic=bytes(machine.cpu.mem_read(machine.symbols['task_test_error'],256)).decode('utf-16-le').rstrip('\0')
    assert values==[0]*repeat,(arch,opt,values,diagnostic)
    report={'architecture':arch,'optimization':opt,'repeat':repeat,'result':'pass'}
    if arch=='arm':report.update(modelFlashBytes=machine.flash_bytes,modelRamBytes=0x82000)
    if getattr(a,'native_math',False):
        report.update(mathProvider='host ucrtbase' if arch=='host' else 'target newlib libm',errnoStorage='single-owner CPU-model shim' if arch=='riscv' else 'host/target libc')
    return report
