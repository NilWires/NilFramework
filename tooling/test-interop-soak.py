"""Repeated real AOT interop/GC/error workloads, heap stability and model stack."""
import argparse,ctypes,json,struct,sys,time
from pathlib import Path
from interop_models import REPO,run,RUNTIME
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_C1_C0_2
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--stack-image',type=Path);p.add_argument('--dotnet',required=True);p.add_argument('--host-iterations',type=int,default=10000);p.add_argument('--arm-iterations',type=int,default=100);a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    run([a.dotnet,'build',REPO/'samples/MarshalInterop/MarshalInterop.csproj','-c','Debug','--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    source=(REPO/'runtime/src/heap.c').read_text(encoding='utf-8');marker='HaStatus ha_collect(HaContext *c)';assert source.count(marker)==1
    profiled=out/'heap_profiled.c';profiled.write_text(source.replace(marker,'HaStatus ha_collect_impl(HaContext *c)'),encoding='utf-8')
    reports=[]
    for arch in ['host','arm']:
        for opt in ['0','2']:
            folder=out/(arch+'-O'+opt);folder.mkdir(exist_ok=True);ir=folder/'MarshalInterop.ll'
            command=[a.dotnet,compiler,out/'managed/bin/MarshalInterop/debug/MarshalInterop.dll','NilFramework.Samples.MarshalInterop.Program.Main',ir,'--objects='+('host64' if arch=='host' else 'arm32')]
            if opt=='2':command+=['--optimize']
            run(command,folder/'aot.log');objects=[]
            for i,s in enumerate([ir,*[profiled if x.name=='heap.c' else x for x in RUNTIME],REPO/'samples/MarshalInterop/native.c',REPO/'tests/interop/soak_start.c']):
                obj=folder/(str(i)+'.o');objects.append(obj)
                target=['--target=x86_64-pc-windows-msvc'] if arch=='host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16']
                flags=['-Wno-override-module'] if s.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-I'+str(folder),'-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'runtime/src')]
                run([a.llvm_bin/'clang.exe',*target,'-O'+opt,'-g',*flags,'-c',s,'-o',obj],folder/(str(i)+'.log'))
            count=a.host_iterations if arch=='host' else a.arm_iterations;start=time.perf_counter()
            if arch=='host':
                (folder/'ntdll.def').write_text('LIBRARY ntdll.dll\nEXPORTS\n__chkstk\n');(folder/'kernel32.def').write_text('LIBRARY kernel32.dll\nEXPORTS\nQueryPerformanceCounter\nQueryPerformanceFrequency\n')
                for n in ['ntdll','kernel32']:run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',folder/(n+'.def'),'-l',folder/(n+'.lib')],folder/(n+'.log'))
                dll=folder/'Soak.dll';run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/opt:ref','/export:run_soak','/export:hex_soak_report','/out:'+str(dll),*objects,folder/'ntdll.lib',folder/'kernel32.lib'],folder/'link.log')
                lib=ctypes.CDLL(str(dll));value=lib.run_soak(count);raw=list((ctypes.c_uint64*14).in_dll(lib,'hex_soak_report'))
            else:
                elf=link(a.llvm_bin,folder,'Soak','run_soak',[*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'])
                machine=ArmMachine(a.llvm_bin,elf);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);value=machine.call('init_soak');assert not value
                for index in range(count):
                    value=machine.call('step_soak');assert not value,(arch,opt,index,value)
                value=machine.call('end_soak')
                raw=list(struct.unpack('<14Q',machine.cpu.mem_read(machine.symbols['hex_soak_report'],112)))
            assert value==0 and raw[0]==count and raw[6]==raw[7],(arch,opt,value,raw)
            row={'architecture':arch,'optimization':opt,'iterations':count,'collections':raw[1],'allocations':raw[2],'observedPeakPayloadBytes':raw[3],'observedPeakObjects':raw[4],
                 'stableLargestFreeBlockBytes':raw[5],'stableLivePayloadBytes':raw[6],'observedPeakOccupiedArenaBytes':raw[12],'peakAllocatorBlockOverheadBytes':raw[13],'wallSeconds':round(time.perf_counter()-start,3),'noRemainingRootsHandlesOrNonliteralObjects':True}
            if raw[10]:row['hostMaximumGcMicroseconds']=raw[8]*1000000/raw[10];row['hostTotalGcMilliseconds']=raw[9]*1000/raw[10]
            reports.append(row);print('PASS soak',json.dumps(row),flush=True)
    # Passive instruction-level SP tracing of the unmodified production startup
    # and runtime, separate from the GC wrapper's profiling stack overhead.
    stack=None
    if a.stack_image:
        machine=ArmMachine(a.llvm_bin,a.stack_image);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);watermark=[0x20082000,0]
        def sample(cpu,address,size,data):watermark[0]=min(watermark[0],cpu.reg_read(UC_ARM_REG_SP));watermark[1]+=1
        machine.cpu.hook_add(UC_HOOK_CODE,sample)
        assert machine.call('hex_app_run_once')==255
        assert int.from_bytes(machine.cpu.mem_read(machine.symbols['hex_app_status'],4),'little')==0
        stack={'image':str(a.stack_image),'observedPeakStackBytes':0x20082000-watermark[0],'instructions':watermark[1],'runtimeModifiedForProfiling':False}
    report={'result':'pass','hardwareValidated':False,'workloads':reports,'stack':stack,'notes':['collector body unchanged; test-only wrapper observes each GC','host QPC GC times include host scheduling and are not MCU pause estimates','stable free block/payload checked after every complete iteration','stack measured separately on the ordinary native-project image']}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
if __name__=='__main__':main()
