"""Mixed C#/C UTF-8/struct callback with the actual USB agent and GDB, model only."""
import argparse,importlib.util,json,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin','arm-toolchain','assembly']:p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--library-example',action='store_true');p.add_argument('--dotnet',required=True);p.add_argument('--gdb',required=True);a=p.parse_args()
    out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    def run(command,log):
        x=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (out/log).write_text(x.stdout,encoding='utf-8')
        if x.returncode:raise RuntimeError(log+': '+x.stdout[-4000:])
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    stem='LibraryInterop' if a.library_example else 'MarshalInterop';ir=out/(stem+'.ll')
    native=REPO/('samples/LibraryInterop/native.c' if a.library_example else 'samples/MarshalInterop/native.c')
    managed=REPO/('samples/LibraryInterop/App/Program.cs' if a.library_example else 'samples/MarshalInterop/Program.cs')
    references=['--reference='+str(a.assembly.parent/(n+'.dll')) for n in ['Contracts','Driver','Interop']] if a.library_example else []
    run([a.dotnet,compiler,a.assembly,('NilFramework.Samples.Libraries.Program.Main' if a.library_example else 'NilFramework.Samples.MarshalInterop.Program.Main'),ir,'--objects=arm32','--usb-debug',*references],'aot.log')
    runtime=[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','memory','arm_memory']]
    sources=[ir,*runtime,native,REPO/'tests/debugger/marshal_model_start.c',REPO/'tests/debugger/usb_model_transport.c',REPO/'debugger/agent/agent.c',REPO/'platforms/rp2354/usb_debug/context.S'];objects=[]
    for i,source in enumerate(sources):
        obj=out/(str(i)+'.o');objects.append(obj)
        flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I'+str(out),'-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'debugger/agent'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include')]
        if source.name=='native.c':flags+=['-DHA_USB_NATIVE_DEBUG=1']
        run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O0','-g','-fno-omit-frame-pointer','-fno-optimize-sibling-calls',*flags,'-c',source,'-o',obj],str(i)+'.log')
    script=out/'usb.ld';script.write_text('''SECTIONS { . = 0x10000000; .text : { *(.text*) } .rodata : { *(.rodata*) }
ha_usb_native_points : { __start_ha_usb_native_points = .; KEEP(*(ha_usb_native_points)) __stop_ha_usb_native_points = .; }
.ARM.exidx : { *(.ARM.exidx*) } . = 0x20000000; .data : { *(.data*) } .bss (NOLOAD) : { *(.bss*) *(COMMON) } }''')
    elf=out/(stem+'.arm.elf')
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=debug_start','-o',elf,*objects,a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],'link.log')
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/(stem+'.nilframework.json'),'--elf',elf,'--output',out/(stem+'.arm.nilframework.json')],'bind.log')
    spec=importlib.util.spec_from_file_location('dap',REPO/'tooling/test-debugger.py');dap=importlib.util.module_from_spec(spec);spec.loader.exec_module(dap)
    client=dap.Client(out);native_name='hex_library_roundtrip' if a.library_example else 'hex_marshal_callback'
    def line(f,text):return next(i for i,s in enumerate(f.read_text(encoding='utf-8').splitlines(),1) if text in s)
    def bps(f,lines):
        rows=client.send('setBreakpoints',{'source':{'path':str(f)},'breakpoints':[{'line':n} for n in lines]})['breakpoints']
        assert all(b['verified'] for b in rows),rows
    def step(command):client.send(command,{'threadId':1});client.stop();return client.frames()
    def children(variable):return {v['name']:v for v in client.send('variables',{'variablesReference':variable['variablesReference']})['variables']}
    try:
        client.send('initialize');client.send('launch',{'program':str(elf),'gdbPath':a.gdb,'model':True,'usbAgentModel':True,'llvmBin':str(a.llvm_bin),'entry':'debug_start','miLog':str(out/'mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized');bps(native,[line(native,'ha_np_library_callback_before' if a.library_example else 'ha_np_marshal_callback_before')]);client.send('configurationDone');client.stop()
        frames=step('continue');assert frames[0]['name']==native_name,frames
        frames=step('stepIn');assert 'Receiver.Apply' in frames[0]['name'],frames
        assert any(f['name']==native_name for f in frames) and any('Program.Main' in f['name'] for f in frames),frames
        if a.library_example: assert any('Device.Run' in f['name'] and f.get('source',{}).get('path','').endswith('Device.cs') for f in frames),frames
        scope=client.send('scopes',{'frameId':frames[0]['id']})['scopes'][0];values=children(scope)
        assert values['suffix']['value']==repr('/driver' if a.library_example else '!'),values
        fields=children(values['reading' if a.library_example else 'value']);assert fields['Id']['value']==('8' if a.library_example else '7'),fields
        if a.library_example: assert fields['Value']['value']=='1.25' and 'μ' in fields['Name']['value'],fields
        else:
            position=children(fields['Position']);assert position['Y']['value']=='1234567890123',position
            assert 'Привет' in fields['Label']['value'],fields
        frames=step('stepOut');assert frames[0]['name']==native_name,frames
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'(*output).f_Id'})['result']==('18' if a.library_example else '17')
        frames=step('stepOut');assert ('Device.Run' if a.library_example else 'Program.Main') in frames[0]['name'],frames
        if a.library_example:
            frames=step('stepOut');assert 'Program.Main' in frames[0]['name'],frames
        bps(native,[]);bps(managed,[line(managed,'return checks;')]);frames=step('continue')
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'checks'})['result']=='255'
    finally:
        client.close();(out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2))
    report={'result':'pass','hardwareValidated':False,'transport':'DAP -> actual GDB -> actual USB agent -> model transport -> Cortex-M33',
            'checks':['C# -> C -> C# string/struct callback -> C -> C# stepping','four DLLs, original App/Driver/Contracts PDB paths and struct/string arguments' if a.library_example else 'Unicode string, nested struct, Int64 argument inspection','stress GC and final managed result 255']}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
