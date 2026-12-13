"""Execute pinned Button/ADS1115 IRQ scenarios on host/Thumb models.

The .NET oracle runs unchanged drivers with the same cooperative time facade.
Explicit semantic expectations additionally check events, counts and deadlines;
this is not a comparison with the threaded desktop BCL Timer implementation.
"""
import argparse
import ctypes
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import struct
import sys
import xml.etree.ElementTree as ET

REPO=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('compat_models',REPO/'tooling/test-compatibility-models.py')
common=importlib.util.module_from_spec(spec); spec.loader.exec_module(common)
run=common.run


def expected(name,a,b):
    return {'RecursiveDelegate':1,'ButtonDisposeHolding':0,'AdsReadyHigh':1256,'AdsWindowQueue':2102,'TimerCapacity':11,'TimerException':2,'SchedulerFairness':1,'TimerState':1,'GpioException':2,'GpioUnmatched':1,'ClockSeparation':1,'Events':121,'EventException':1,'DelegateList':1,'GpioIrq':12,'GpioStale':0,'GpioOverflow':3208,
        'TimerOnce':1,'TimerPeriodic':3,'TimerCancel':0,'TimerSelfDispose':1,'Reentry':1,'ButtonPress':123,
        'ButtonDouble':1 if a==0 else 0,'ButtonHolding':45,'ButtonDebounce':11,'AdsReady':-1234 if a==0 else 12345,'AdsComparator':2200}[name]


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
    parser.add_argument('--output',required=True,type=Path)
    parser.add_argument('--llvm-bin',required=True,type=Path)
    parser.add_argument('--dotnet',default='dotnet')
    parser.add_argument('--libgcc',type=Path,default=Path.home()/'.pico-sdk/toolchain/14_2_Rel1/lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a')
    parser.add_argument('--resolver',choices=['shadow','dotnet'])
    parser.add_argument('--resolver-plugin',type=Path)
    args=parser.parse_args(); out=args.output.resolve(); tools=args.llvm_bin
    resolver_flags=(['--resolver='+args.resolver] if args.resolver else [])+(['--resolver-plugin='+str(args.resolver_plugin.resolve())] if args.resolver_plugin else [])
    if out.is_relative_to(REPO): parser.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    manifest=REPO/'tests/compatibility/nanoframework-events.lock.json'
    run([sys.executable,REPO/'tooling/prepare-compatibility-libraries.py','--manifest',manifest,'--output',out/'upstream'],out/'prepare.log')
    lock=json.loads(manifest.read_text(encoding='utf-8'))
    sources=[out/'upstream'/r['id']/f['path'] for r in lock['repositories'] for f in r['files'] if f['path'].endswith('.cs') and not f['path'].startswith('devices/System.Buffers.Binary.BinaryPrimitives/')]
    sources.append(REPO/'tests/compatibility/EventCases.cs')
    def project(path,exe=False):
        p=ET.Element('Project',Sdk='Microsoft.NET.Sdk'); props=ET.SubElement(p,'PropertyGroup')
        for k,v in {'NilFrameworkPlatform':args.platform,'NilFrameworkBackend':'Model','TargetFramework':'net10.0','EnableDefaultCompileItems':'false','AllowUnsafeBlocks':'true','ImplicitUsings':'enable','Nullable':'enable','Optimize':'false','OutputType':'Exe' if exe else 'Library'}.items(): ET.SubElement(props,k).text=v
        items=ET.SubElement(p,'ItemGroup')
        for source in sources+([path.parent/'Program.cs'] if exe else []): ET.SubElement(items,'Compile',Include=str(source))
        ET.SubElement(p,'Import',Project=str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props'))
        ET.ElementTree(p).write(path,encoding='utf-8',xml_declaration=True)
    project(out/'Events.csproj')
    run([args.dotnet,'build',out/'Events.csproj','-c','Release','--nologo'],out/'csharp.log')
    run([args.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    cflags=['-std=c11','-ffreestanding','-fno-builtin','-fno-stack-protector','-fno-strict-aliasing','-Wall','-Wextra','-Werror']
    oracle=out/'oracle'; oracle.mkdir(exist_ok=True)
    native=oracle/'model.obj'; dll=oracle/'model.dll'
    run([tools/'clang.exe','--target=x86_64-pc-windows-msvc',*cflags,'-O2','-c',REPO/'tests/compatibility/event_models.c','-o',native],oracle/'native.log')
    memory=oracle/'memory.obj'
    run([tools/'clang.exe','--target=x86_64-pc-windows-msvc',*cflags,'-O2','-c',REPO/'runtime/src/memory.c','-o',memory],oracle/'memory.log')
    model_exports=['hex_gpio_count','hex_gpio_open','hex_gpio_close','hex_gpio_read','hex_gpio_write','hex_gpio_mode','hex_gpio_supported','hex_gpio_irq_configure','hex_gpio_irq_poll','hex_gpio_irq_poll_timed','hex_gpio_irq_dropped','hex_clock_ticks','model_advance','model_edge','model_convert','device_simulator_reset','device_simulator_finish','model_configure','model_count','model_trace','model_elapsed','hex_i2c_open','hex_i2c_close','hex_i2c_transfer','hex_delay_microseconds']
    run([tools/'lld-link.exe','/dll','/noentry','/out:'+str(dll),*['/export:'+x for x in model_exports],native,memory],oracle/'link.log')
    cases=re.findall(r'public static int (\w+)\(int a,int b\)',(REPO/'tests/compatibility/EventCases.cs').read_text())
    vectors=[(name,a,b) for name in cases for a in [0,1] for b in [0,1]]
    vector_literal=','.join('{'+f'"name":{json.dumps(n)},"a":{a},"b":{b}'+'}' for n,a,b in vectors)
    (oracle/'Program.cs').write_text('''using System.Runtime.InteropServices; using System.Text.Json; using NilFramework.Compatibility.Models;
var native=NativeLibrary.Load("'''+str(dll).replace('\\','\\\\')+'''");
NativeLibrary.SetDllImportResolver(typeof(EventCases).Assembly,(n,a,p)=>native);
var rows=new List<object>();
foreach(var item in JsonDocument.Parse("""['''+vector_literal+''']""").RootElement.EnumerateArray()) {
 string name=item.GetProperty("name").GetString()!; int a=item.GetProperty("a").GetInt32(), b=item.GetProperty("b").GetInt32();
 Model.Reset(); Model.Configure(name.StartsWith("Bh") ? 4 : 5,a,name=="AdsTimeout" ? 1 : name=="AdsBusy" ? 2 : 0);
 int value=(int)typeof(EventCases).GetMethod(name)!.Invoke(null,new object[]{a,b})!;
 if(Model.Finish()!=0) throw new Exception("Native model leak/contract failure");
 int[] trace=new int[Model.Count()]; for(int i=0;i<trace.Length;i++) trace[i]=Model.Trace(i);
 rows.Add(new {name,a,b,value,trace,elapsed=Model.Elapsed()});
}
// The compact Console facade is intentionally not desktop stdout. Persist the
// host-only oracle through the desktop BCL so a no-op Console cannot erase it.
var hostFile=System.Reflection.Assembly.Load("System.Private.CoreLib").GetType("System.IO.File")!;
hostFile.GetMethod("WriteAllText",new[]{typeof(string),typeof(string)})!.Invoke(null,new object[]{args[0],JsonSerializer.Serialize(rows)});
static class Model {
 [DllImport("nilframework",EntryPoint="device_simulator_reset",CallingConvention=CallingConvention.Cdecl)] public static extern void Reset();
 [DllImport("nilframework",EntryPoint="device_simulator_finish",CallingConvention=CallingConvention.Cdecl)] public static extern int Finish();
 [DllImport("nilframework",EntryPoint="model_configure",CallingConvention=CallingConvention.Cdecl)] public static extern void Configure(int mode,int seed,int fault);
 [DllImport("nilframework",EntryPoint="model_count",CallingConvention=CallingConvention.Cdecl)] public static extern int Count();
 [DllImport("nilframework",EntryPoint="model_trace",CallingConvention=CallingConvention.Cdecl)] public static extern int Trace(int index);
 [DllImport("nilframework",EntryPoint="model_elapsed",CallingConvention=CallingConvention.Cdecl)] public static extern int Elapsed();
}
''',encoding='utf-8')
    project(oracle/'Oracle.csproj',True)
    run([args.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'csharp.log')
    run([args.dotnet,oracle/'bin/Release/net10.0/Oracle.dll',oracle/'values.json'],oracle/'run.log')
    rows=json.loads((oracle/'values.json').read_text()); expectations={}
    reference={}
    for row in rows:
        name,a,b=row['name'],row['a'],row['b']
        if row['value']!=expected(name,a,b): raise AssertionError(f'.NET semantic expectation failed: {name}: {row["value"]}, expected {expected(name,a,b)}')
        reference[(name,a,b)]=row
        expectations[(name,a,b)]=row['value']&0xffffffff
    print(f'PASS {len(rows)} .NET driver oracles + explicit event/time expectations',flush=True)
    (out/'event_root_bridge.c').write_text((REPO/'tests/runtime/root_bridge.c').read_text().replace('arena[4096]','arena[32768]'),encoding='utf-8')
    runtime=[REPO/'runtime/src'/(x+'.c') for x in ['heap','strings','exceptions','handles','statics','unwind','memory','arm_memory','numeric','delegates']]
    runtime += [out/'event_root_bridge.c',REPO/'tests/compatibility/event_models.c',REPO/'tests/compatibility/numeric_bridge.c']
    report={'platformFrontend':args.platform,'backend':'Model','nativePlatformValidated':False,'sourcePatches':0,'lockSha256':hashlib.sha256(manifest.read_bytes()).hexdigest(),'libgccSha256':hashlib.sha256(args.libgcc.read_bytes()).hexdigest(),'dotnetOracleComparisons':len(rows),'hardwareValidated':False,'threadedBclTimerOracle':False,'managedArenaBytes':32768,'limitations':['Explicit cooperative pump required','No electrical/hardware timing validation','No general/generic delegates or threads','ADC behavioral model covers selected non-latching modes'],'results':[]}
    exports=['ha_entry','test_context','test_finish','test_pending_kind','model_configure','model_count','model_trace','model_elapsed']
    for arch in ('host','arm'):
        target=['--target=x86_64-pc-windows-msvc'] if arch=='host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp']
        for opt in ('0','2'):
            objects=[]
            for source in runtime:
                obj=out/f'{source.stem}-{arch}-{opt}.o'; objects.append(obj)
                run([tools/'clang.exe',*target,*cflags,'-fsanitize=undefined','-fsanitize-trap=undefined','-I',REPO/'runtime/include','-O'+opt,'-c',source,'-o',obj],out/f'{source.stem}-{arch}-{opt}.log')
            for name in cases:
                stem=f'{name}-{arch}-{opt}'; ir=out/(stem+'.ll'); obj=out/(stem+'.o')
                run([args.dotnet,compiler,out/'bin/Release/net10.0/Events.dll','NilFramework.Compatibility.Models.EventCases.'+name,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*resolver_flags],out/(stem+'.aot.log'))
                run([tools/'clang.exe',*target,'-Wno-override-module','-O'+opt,'-c',ir,'-o',obj],out/(stem+'.clang.log'))
                library=None
                if arch=='host':
                    run([tools/'lld-link.exe','/dll','/noentry','/out:'+str(out/(stem+'.dll')),*['/export:'+x for x in exports],obj,*objects],out/(stem+'.link.log'))
                    library=ctypes.CDLL(str(out/(stem+'.dll'))); library.test_context.restype=ctypes.c_void_p
                    library.ha_entry.argtypes=[ctypes.c_void_p,ctypes.c_int32,ctypes.c_int32]
                    library.test_finish.argtypes=[ctypes.c_void_p]; library.test_pending_kind.argtypes=[ctypes.c_void_p]
                    call=lambda fn,*v:getattr(library,fn)(*v)
                else:
                    machine=common.ArmMachine(tools,common.link(tools,out,stem,'ha_entry',[obj,*objects,args.libgcc]))
                    # 5000 timeout polls with GC at every allocation are expensive
                    # in unoptimized IR. Keep this scenario bounded explicitly.
                    if name=='AdsTimeout': machine.instruction_limit=2_000_000_000
                    call=machine.call
                count=0
                for _,a,b in (v for v in vectors if v[0]==name):
                    context=call('test_context'); assert context
                    call('model_configure',4 if name.startswith('Bh') else 5,a,1 if name=='AdsTimeout' else 2 if name=='AdsBusy' else 0)
                    value=call('ha_entry',context,a,b)&0xffffffff; pending=call('test_pending_kind',context)
                    trace=[ctypes.c_int32(call('model_trace',i)).value for i in range(call('model_count'))]; expected_trace=reference[(name,a,b)]['trace']; elapsed=reference[(name,a,b)]['elapsed']
                    if value!=expectations[(name,a,b)] or pending or trace!=expected_trace or call('model_elapsed')!=elapsed:
                        (out/'failure.json').write_text(json.dumps({'case':stem,'a':a,'b':b,'actual':trace,'expected':expected_trace,'elapsed':call('model_elapsed'),'expectedElapsed':elapsed},indent=2))
                        raise AssertionError(f'{stem}({a},{b}): value={value}, expected={expectations[(name,a,b)]}, pending={pending}, trace match={trace==expected_trace}')
                    if call('test_finish',context): raise AssertionError(f'{stem}: leaked root/device/handle/heap')
                    count+=1
                report['results'].append({'case':name,'architecture':arch,'optimization':opt,'comparisons':count,'exactProtocolTrace':True,'virtualTimeVerified':True,'stressGc':True,'cleanupVerified':True,'result':'pass'})
                print(f'PASS {stem}: {count} oracle/trace/virtual-time/GC comparisons',flush=True)
                if library:
                    import _ctypes
                    _ctypes.FreeLibrary(library._handle)
    report['comparisons']=sum(row['comparisons'] for row in report['results'])
    (out/'event-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(f"PASS {report['comparisons']} event model comparisons; no hardware",flush=True)


if __name__=='__main__': main()
