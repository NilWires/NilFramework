"""Direct C -> C# callbacks through real AOT/runtime on host and Cortex-M33 models."""
import argparse,ctypes,importlib.util,json,subprocess,sys,xml.etree.ElementTree as ET
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn.arm_const import UC_ARM_REG_C1_C0_2

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--dotnet',required=True);p.add_argument('--gdb',required=True)
    p.add_argument('--native-compiler',choices=['clang','gcc'],default='clang')
    a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    def run(command,log):
        x=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (out/log).write_text(x.stdout,encoding='utf-8')
        if x.returncode:raise RuntimeError(log+': '+x.stdout[-4000:])
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],'compiler.log')
    project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','Optimize':'false','DebugType':'portable','Nullable':'enable'}.items():ET.SubElement(props,k).text=v
    items=ET.SubElement(project,'ItemGroup')
    for f in ['framework/interop/NativeCallback.cs','samples/NativeCallbacks/Program.cs','tests/interop/CallbackCases.cs']:
        ET.SubElement(items,'Compile',Include=str(REPO/f))
    ET.ElementTree(project).write(out/'Callbacks.csproj')
    run([a.dotnet,'build',out/'Callbacks.csproj','-c','Debug','--nologo'],'managed.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    runtime=[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','memory','arm_memory']]
    native=[REPO/f for f in ['samples/NativeCallbacks/native.c','tests/interop/callback_bridge.c','tests/interop/callback_start.c']]
    checks=[]
    for arch in ['arm','host']:
        profile='arm32' if arch=='arm' else 'host64'
        for optimization in ['0','2']:
            folder=out/(arch+'-O'+optimization);folder.mkdir(exist_ok=True)
            ir=folder/'Callbacks.ll'
            command=[a.dotnet,compiler,out/'bin/Debug/net10.0/Callbacks.dll','NilFramework.Tests.CallbackCases.Entry',ir,'--objects='+profile]
            if optimization=='2':command+=['--optimize']
            run(command,arch+'-O'+optimization+'-aot.log')
            objects=[]
            for i,source in enumerate([ir,*runtime,*native]):
                obj=folder/(str(i)+'.o');objects.append(obj)
                target=['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16'] if arch=='arm' else ['--target=x86_64-pc-windows-msvc']
                flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-I'+str(REPO/'runtime/include')]
                cc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe' if a.native_compiler=='gcc' and arch=='arm' and source.suffix=='.c' else a.llvm_bin/'clang.exe'
                if cc.name=='arm-none-eabi-gcc.exe':target=target[1:]
                run([cc,*target,'-O'+optimization,'-g','-ffunction-sections','-fdata-sections',*flags,'-c',source,'-o',obj],arch+'-O'+optimization+'-'+str(i)+'.log')
            if arch=='arm':
                objects.append(a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a')
                elf=link(a.llvm_bin,folder,'Callbacks','run_callbacks',objects)
                machine=ArmMachine(a.llvm_bin,elf);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
                results=[machine.call('run_callbacks') for _ in range(3)]
            else:
                dll=folder/'Callbacks.dll'
                run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/opt:ref','/export:run_callbacks','/out:'+str(dll),*objects],arch+'-O'+optimization+'-link.log')
                library=ctypes.CDLL(str(dll));results=[library.run_callbacks() for _ in range(3)]
            assert results==[0,0,0],(arch,optimization,results)
            checks.append(arch+' O'+optimization+': numeric ABI, root lifetime/GC, multicast, exception boundary/filter, unsubscribe, capacity, guard, stale token')
            print('PASS '+checks[-1],flush=True)
    # Actual USB agent + GDB: step from C into the managed callback and back.
    spec=importlib.util.spec_from_file_location('dap',REPO/'tooling/test-debugger.py');dap=importlib.util.module_from_spec(spec);spec.loader.exec_module(dap)
    folder=out/'usb-model';folder.mkdir(exist_ok=True);ir=folder/'CallbackDebug.ll'
    run([a.dotnet,compiler,out/'bin/Debug/net10.0/Callbacks.dll','NilFramework.Samples.NativeCallbacks.Program.Main',ir,'--objects=arm32','--usb-debug'],'usb-aot.log')
    sources=[ir,*runtime,REPO/'samples/NativeCallbacks/native.c',REPO/'tests/debugger/callback_model_start.c',REPO/'tests/debugger/usb_model_transport.c',REPO/'debugger/agent/agent.c',REPO/'platforms/rp2354/usb_debug/context.S']
    objects=[]
    for i,source in enumerate(sources):
        obj=folder/(str(i)+'.o');objects.append(obj)
        flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'debugger/agent'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include')]
        if source.name=='native.c':flags+=['-DHA_USB_NATIVE_DEBUG=1']
        cc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe' if a.native_compiler=='gcc' and source.suffix=='.c' else a.llvm_bin/'clang.exe'
        target=['--target=arm-none-eabi'] if cc.name=='clang.exe' else []
        run([cc,*target,'-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O0','-g','-fno-omit-frame-pointer','-fno-optimize-sibling-calls',*flags,'-c',source,'-o',obj],'usb-'+str(i)+'.log')
    script=folder/'usb.ld';script.write_text('''SECTIONS { . = 0x10000000; .text : { *(.text*) } .rodata : { *(.rodata*) }
ha_usb_native_points : { __start_ha_usb_native_points = .; KEEP(*(ha_usb_native_points)) __stop_ha_usb_native_points = .; }
.ARM.exidx : { *(.ARM.exidx*) } . = 0x20000000; .data : { *(.data*) } .bss (NOLOAD) : { *(.bss*) *(COMMON) } }''')
    elf=folder/'CallbackDebug.arm.elf'
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=debug_start','-o',elf,*objects,a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],'usb-link.log')
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',folder/'CallbackDebug.nilframework.json','--elf',elf,'--output',folder/'CallbackDebug.arm.nilframework.json'],'usb-bind.log')
    client=dap.Client(folder);native=REPO/'samples/NativeCallbacks/native.c';source=REPO/'samples/NativeCallbacks/Program.cs'
    def line(f,text):return next(i for i,s in enumerate(f.read_text().splitlines(),1) if text in s)
    def bps(f,lines):
        result=client.send('setBreakpoints',{'source':{'path':str(f)},'breakpoints':[{'line':n} for n in lines]})['breakpoints']
        assert all(b['verified'] for b in result),result
    def step(command):client.send(command,{'threadId':1});client.stop();return client.frames()
    try:
        client.send('initialize');client.send('launch',{'program':str(elf),'gdbPath':a.gdb,'model':True,'usbAgentModel':True,'llvmBin':str(a.llvm_bin),'entry':'debug_start','miLog':str(folder/'mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized');bps(native,[line(native,'ha_np_callback_before')]);client.send('configurationDone');client.stop()
        frames=step('continue');assert frames[0]['name']=='hex_callback_transform',frames
        frames=step('stepIn');assert 'Receiver.Add' in frames[0]['name'],frames
        assert any(f['name']=='hex_callback_transform' for f in frames),frames
        assert any('Program.Main' in f['name'] for f in frames),frames
        scope=client.send('scopes',{'frameId':frames[0]['id']})['scopes'][0]
        values={v['name']:v['value'] for v in client.send('variables',{'variablesReference':scope['variablesReference']})['variables']}
        assert values['left']=='7' and values['right']=='5',values
        frames=step('stepOut');assert frames[0]['name']=='hex_callback_transform',frames
        value=client.send('evaluate',{'frameId':frames[0]['id'],'expression':'value.i32'})['result'];assert value=='12',value
        frames=step('stepOut');assert 'Program.Main' in frames[0]['name'],frames
        bps(native,[]);bps(source,[line(source,'return checks;')]);frames=step('continue')
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'checks'})['result']=='31'
        checks.append('actual ARM USB agent/GDB: C# -> C -> C# callback -> C -> C#, mixed frames/arguments, result=31')
    finally:
        client.close();(folder/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2))
    # Unsupported signatures must fail before writing any partial LLVM module.
    # IntPtr is now supported by the bounded native-integer profile; retain it
    # as a positive ARM-width ABI check rather than a stale rejection oracle.
    negative=out/'rejected';negative.mkdir(exist_ok=True)
    prefix='using System; using System.Runtime.InteropServices; using NilFramework.Interop; '
    cases={
        'callback-string':'public delegate void Bad(string x); public static class BadCase { static void Handler(string x) {} public static int Entry() { NativeCallback.Register<Bad>(new Bad(Handler));return 0;} }',
        'callback-byref':'public delegate void Bad(ref int x); public static class BadCase { static void Handler(ref int x) {} public static int Entry() { NativeCallback.Register<Bad>(new Bad(Handler));return 0;} }',
        'callback-bool':'public delegate bool Bad(int x); public static class BadCase { static bool Handler(int x)=>true; public static int Entry() { NativeCallback.Register<Bad>(new Bad(Handler));return 0;} }',
        'callback-five-arguments':'public delegate int Bad(int a,int b,int c,int d,int e); public static class BadCase { static int Handler(int a,int b,int c,int d,int e)=>a; public static int Entry() { NativeCallback.Register<Bad>(new Bad(Handler));return 0;} }',
    }
    for name,ctype,value,extra in [
        ('string','string','"x"',''),('bool','bool','true',''),('struct','Pair','new Pair()','public struct Pair {public int X;}'),
        ('pointer','IntPtr','IntPtr.Zero',''),('delegate','Action','new Action(Handler)',''),
        ('reference-array','string[]','new string[1]',''),('struct-array','Pair[]','new Pair[1]','public struct Pair {public int X;}')]:
        cases['import-'+name]=extra+' public static class BadCase { '+('static void Handler() {}' if name=='delegate' else '')+' [DllImport("nilframework",EntryPoint="hex_bad",CallingConvention=CallingConvention.Cdecl)] static extern int Import('+ctype+' value); public static int Entry()=>Import('+value+'); }'
    nproject=ET.Element('Project',Sdk='Microsoft.NET.Sdk');np=ET.SubElement(nproject,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false'}.items():ET.SubElement(np,k).text=v
    ni=ET.SubElement(nproject,'ItemGroup')
    ET.SubElement(ni,'Compile',Include=str(REPO/'framework/interop/NativeCallback.cs'))
    ET.SubElement(ni,'Compile',Include=str(negative/'Bad.cs'))
    ET.ElementTree(nproject).write(negative/'Bad.csproj')
    rejected=[]
    for name,body in cases.items():
        (negative/'Bad.cs').write_text(prefix+body)
        run([a.dotnet,'build',negative/'Bad.csproj','-c','Release','--nologo'],'rejected-'+name+'-build.log')
        ir=negative/(name+'.ll')
        x=subprocess.run(list(map(str,[a.dotnet,compiler,negative/'bin/Release/net10.0/Bad.dll','BadCase.Entry',ir,'--objects=arm32'])),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (negative/(name+'.log')).write_text(x.stdout)
        if name=='import-pointer':
            assert x.returncode==0 and 'declare i32 @hex_bad(i32)' in ir.read_text(),(name,x.stdout)
            checks.append('IntPtr import accepted with 32-bit ARM native-integer ABI')
        else:
            assert x.returncode!=0 and 'HA0001' in x.stdout and not ir.exists(),(name,x.stdout)
            rejected.append(name)
    checks.append('unsupported callback/import signatures rejected without partial IR: '+', '.join(rejected))
    report={'result':'pass','hardwareValidated':False,'sdkTransportValidated':False,'nativeArmCompiler':a.native_compiler,'checks':checks,'callbackArgumentTypes':['Int32','UInt32','Int64','UInt64','Single','Double'],'maxArguments':4}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))

if __name__=='__main__':main()
