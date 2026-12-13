"""ARM CPU debugging: actual USB agent or plain RSP, managed views and O0/O2 code. No hardware."""
import argparse,importlib.util,json,subprocess,sys,xml.etree.ElementTree as ET
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--dotnet',required=True);p.add_argument('--gdb',required=True)
    p.add_argument('--adapter',type=Path,help='Optional unpacked VSIX adapter.py; no VS Code process')
    p.add_argument('--compiler',type=Path,help='Optional compiler build for isolated validation')
    p.add_argument('--configuration',choices=['Debug','Release'],default='Debug')
    p.add_argument('--native-optimization',choices=['0','2'],default='2')
    p.add_argument('--managed-optimization',choices=['0','2'],default='0')
    p.add_argument('--transport',choices=['usb','rsp'],default='usb');a=p.parse_args();out=a.output.resolve()
    if a.transport=='usb' and a.managed_optimization!='0':p.error('USB requires managed O0; use rsp to test optimized managed code')
    usb=a.transport=='usb'
    if out.is_relative_to(REPO):p.error('Use external output')
    out.mkdir(parents=True,exist_ok=True)
    def run(command,name):
        r=subprocess.run(list(map(str,command)),cwd=REPO,capture_output=True,text=True,encoding='utf-8',errors='replace')
        (out/name).write_text(r.stdout+r.stderr,encoding='utf-8')
        if r.returncode:raise RuntimeError(name+': '+(r.stdout+r.stderr)[-4000:])
    source=REPO/'tests/debugger/UsbViews.cs';native=REPO/'tests/debugger/usb_views_native.c'
    project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','Optimize':str(a.configuration=='Release').lower(),'DebugType':'portable'}.items():ET.SubElement(props,k).text=v
    ET.SubElement(ET.SubElement(project,'ItemGroup'),'Compile',Include=str(source));ET.ElementTree(project).write(out/'UsbViews.csproj')
    run([a.dotnet,'build',out/'UsbViews.csproj','-c',a.configuration,'--nologo'],'managed.log')
    compiler=a.compiler or REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';ir=out/'UsbViews.ll'
    assembly=out/('bin/'+a.configuration+'/net10.0/UsbViews.dll')
    run([a.dotnet,compiler,assembly,'NilFramework.Debugging.UsbViews.Entry',ir,'--objects=arm32',*(['--usb-debug'] if usb else []),*(['--optimize'] if a.managed_optimization=='2' else [])],'aot.log')
    # Retain the intentional compiler gate: native O2 is not optimized managed USB support.
    rejected=subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'NilFramework.Debugging.UsbViews.Entry',out/'Rejected.ll','--objects=arm32','--usb-debug','--optimize'])),capture_output=True,text=True)
    assert rejected.returncode and 'USB debug requires the unoptimized ARM32 managed profile' in rejected.stdout+rejected.stderr
    sources=[ir,native,REPO/'tests/debugger/usb_views_start.c']
    if usb:sources += [REPO/'tests/debugger/usb_model_transport.c',REPO/'debugger/agent/agent.c',REPO/'platforms/rp2354/usb_debug/context.S']
    sources += [REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','memory','arm_memory']]
    objects=[]
    for i,s in enumerate(sources):
        obj=out/(str(i)+'.o');objects.append(obj)
        flags=['-Wno-override-module'] if s.suffix=='.ll' else ['-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'debugger/agent'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include')]
        if s==native and usb:flags+=['-DHA_USB_NATIVE_DEBUG=1']
        if s.suffix=='.c':flags+=['-std=c11','-Wall','-Wextra','-Werror']
        run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O'+(a.managed_optimization if s.suffix=='.ll' else a.native_optimization),'-g3','-fno-omit-frame-pointer','-fno-optimize-sibling-calls','-ffunction-sections','-fdata-sections',*flags,'-c',s,'-o',obj],str(i)+'-compile.log')
    script=out/'usb.ld';script.write_text('SECTIONS { . = '+('0x10000000' if usb else '0x10000')+'; .text : { *(.text*) } .rodata : { *(.rodata*) } ha_usb_native_points : { __start_ha_usb_native_points = .; KEEP(*(ha_usb_native_points)) __stop_ha_usb_native_points = .; } .ARM.exidx : { *(.ARM.exidx*) } . = 0x20000000; .data : { *(.data*) } .bss (NOLOAD) : { *(.bss*) *(COMMON) } }')
    elf=out/'UsbViews.arm.elf';libgcc=list((a.arm_toolchain/'lib/gcc/arm-none-eabi').glob('*/thumb/v8-m.main/nofp/libgcc.a'));assert len(libgcc)==1
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=debug_start','--gc-sections',*(['-u','ha_model_transport_marker'] if usb else []),'-o',elf,*objects,a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',*libgcc],'link.log')
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'UsbViews.nilframework.json','--elf',elf,'--output',out/'UsbViews.arm.nilframework.json'],'bind.log')
    spec=importlib.util.spec_from_file_location('dap',REPO/'tooling/test-debugger.py');dap=importlib.util.module_from_spec(spec);spec.loader.exec_module(dap);client=dap.Client(out,a.adapter)
    def line(f,text):return next(i for i,s in enumerate(f.read_text().splitlines(),1) if text in s)
    def children(variable,**kwargs):return {v['name']:v for v in client.send('variables',{'variablesReference':variable['variablesReference'],**kwargs})['variables']}
    def locals(frame):return children(client.send('scopes',{'frameId':frame['id']})['scopes'][0])
    def step(command):client.send(command,{'threadId':1});client.stop();return client.frames()
    try:
        client.send('initialize');client.send('launch',{'program':str(elf),'gdbPath':a.gdb,'model':True,'usbAgentModel':usb,'llvmBin':str(a.llvm_bin),'entry':'debug_start','miLog':str(out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized')
        bp=client.send('setBreakpoints',{'source':{'path':str(source)},'breakpoints':[{'line':line(source,'BREAK_USB_VIEWS')}]})['breakpoints'];assert bp[0]['verified'],bp
        client.send('configurationDone');client.stop();frames=step('continue');variables=locals(frames[0])
        unavailable=[]
        def check_alias(variable):
            assert variable['value']=='ref 15',variable
        check_alias(variables['alias'])
        point=children(variables['pointAlias']);assert point['X']['value']=='7' and point['Y']['value']=='1234567890123',point
        callback=variables['callback'];assert callback['value']=='Delegate[2]',callback
        invocations=children(callback);assert list(invocations)==['[0]','[1]'],invocations
        targets=[]
        for invocation in invocations.values():
            invocation=children(invocation);assert invocation['Arity']['value']=='1' and invocation['IsStatic']['value']=='false',invocation
            target=invocation['Target'];targets.append(target['memoryReference']);assert children(target)['Total']['value']=='0'
        assert targets==[variables['first']['memoryReference'],variables['second']['memoryReference']]
        fields=children(variables['error']);assert fields['Message']['value']=="'outer USB error'" and fields['ParamName']['value']=="'sensor'",fields
        assert children(fields['InnerException'])['Message']['value']=="'inner USB error'"
        stale=callback['variablesReference'];frames=step('stepIn');assert frames[0]['name']=='hex_debug_views_barrier',frames
        if not usb:frames=step('next') # pass the native initializer before reading its local
        assert locals(frames[0])['retained']['value']=='15'
        client.send('variables',{'variablesReference':stale},success=False)
        frames=step('stepOut');assert 'UsbViews.Entry' in frames[0]['name'],frames
        # Reach the next iteration to prove resumed multicast invocation and GC roots survived inspection.
        frames=step('continue');assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'usb_views_result'})['result']=='255'
        variables=locals(frames[0]);check_alias(variables['alias']);assert variables['callback']['value']=='Delegate[2]'
        client.send('evaluate',{'frameId':frames[0]['id'],'expression':'callback(1)'},success=False)
    finally:
        client.close();(out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2,ensure_ascii=False),encoding='utf-8')
    report={'result':'pass','runtimeAbi':5,'hardwareValidated':False,'actualArmAgent':usb,'transport':a.transport,'sdkTransportValidated':False,'managedConfiguration':a.configuration,'managedOptimization':a.managed_optimization,'nativeOptimization':a.native_optimization,'unavailableLocals':sorted(set(unavailable)),'stressGc':True,'checks':['C# source breakpoint','multicast target order and read-only expansion','nested exception fields without getters','scalar/struct byref return dereference','C# to native stepIn/stepOut','stale references rejected','resumed result 255','optimized managed USB compiler gate retained']}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
