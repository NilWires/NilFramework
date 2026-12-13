"""Build and test actual C#/C + ARM USB agent through DAP/GDB/Unicorn. No hardware."""
import argparse,importlib.util,json,socket,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('dap_tests',REPO/'tooling/test-debugger.py')
module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
Client=module.Client

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',required=True,type=Path);p.add_argument('--llvm-bin',required=True,type=Path)
    p.add_argument('--dotnet',required=True);p.add_argument('--arm-toolchain',required=True,type=Path);p.add_argument('--gdb',required=True)
    p.add_argument('--native-compiler',choices=['clang','gcc'],default='clang')
    p.add_argument('--adapter',type=Path,help='Optional unpacked VSIX adapter.py for packaged-adapter validation')
    a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    def run(command,name):
        result=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (out/name).write_text(result.stdout,encoding='utf-8')
        if result.returncode:raise RuntimeError(name+': '+result.stdout[-4000:])
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],'compiler.log')
    run([a.dotnet,'build',REPO/'samples/MixedUsbDebug/MixedUsbDebug.csproj','-c','Debug','--nologo',
         '-p:BaseOutputPath='+str(out/'managed/bin/')+'/', '-p:BaseIntermediateOutputPath='+str(out/'managed/obj/')+'/'],'managed.log')
    run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',
         out/'managed/bin/Debug/net10.0/MixedUsbDebug.dll','NilFramework.Samples.MixedUsbDebug.Program.Main',out/'Mixed.ll','--objects=arm32','--usb-debug'],'aot.log')
    sources=[out/'Mixed.ll',REPO/'samples/MixedUsbDebug/native.c',REPO/'tests/debugger/mixed_model_start.c',
         REPO/'tests/debugger/usb_model_transport.c',REPO/'debugger/agent/agent.c',REPO/'platforms/rp2354/usb_debug/context.S',
         REPO/'platforms/rp2354/devices/devices.c',REPO/'platforms/rp2354/devices/async.c',REPO/'platforms/rp2354/devices/async_managed.c',
         REPO/'tests/pico_devices/adapter_tests.c',REPO/'tests/pico_devices/dma_model.c']
    sources += [REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','memory','arm_memory']]
    objects=[]
    base=['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O0','-g3',
          '-ffunction-sections','-fdata-sections','-fno-omit-frame-pointer','-fno-optimize-sibling-calls']
    includes=['-I'+str(REPO/d) for d in ['runtime/include','debugger/agent','tests/pico_devices/sdk','platforms/rp2354/devices/include','framework/native']]
    includes+=['-isystem',str(a.arm_toolchain/'arm-none-eabi/include')]
    for i,source in enumerate(sources):
        obj=out/(str(i)+'-'+source.stem+'.o');objects.append(obj)
        flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-ffreestanding','-fno-builtin','-fno-strict-aliasing',*includes]
        if source.suffix=='.c':flags+=['-std=c11','-Wall','-Wextra','-Werror','-DNUM_BANK0_GPIOS=48']
        if source.name in ('native.c','devices.c'):flags+=['-DHA_USB_NATIVE_DEBUG=1']
        compiler=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe' if a.native_compiler=='gcc' and source.suffix=='.c' else a.llvm_bin/'clang.exe'
        compile_base=base[1:] if compiler.name=='arm-none-eabi-gcc.exe' else base
        run([compiler,*compile_base,*flags,'-c',source,'-o',obj],str(i)+'-compile.log')
    script=out/'model.ld'
    script.write_text('''SECTIONS {
 . = 0x10000000;
 .text : { *(.text*) }
 .rodata : { *(.rodata*) }
 ha_usb_native_points : { __start_ha_usb_native_points = .; KEEP(*(ha_usb_native_points)) __stop_ha_usb_native_points = .; }
 .ARM.exidx : { *(.ARM.exidx*) }
 . = 0x20000000;
 .data : { *(.data*) }
 .bss (NOLOAD) : { *(.bss*) *(COMMON) }
}''')
    elf=out/'Mixed.arm.elf'
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=debug_start','--gc-sections','-u','ha_model_transport_marker','-o',elf,*objects,
         a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',
         a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],'link.log')
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Mixed.nilframework.json','--elf',elf,'--output',out/'Mixed.arm.nilframework.json'],'bind.log')
    # Point records must identify actual BL instructions, not approximate line
    # addresses. Validate every linked managed/native point against disassembly.
    mapping=json.loads((out/'Mixed.arm.nilframework.json').read_text())
    disassembly=subprocess.check_output([str(a.llvm_bin/'llvm-objdump.exe'),'-d',str(elf)],text=True)
    import re
    calls={int(m[1],16) for m in re.finditer(r'^\s*([0-9a-f]+):.*\bbl\s+.*<ha_usb_debug_point>',disassembly,re.M)}
    assert all(pt['address'] in calls for pt in mapping['usbPoints'])
    # Explicit markers compile away entirely when the opt-in macro is absent.
    for name in ('devices','native'):
        file=REPO/('platforms/rp2354/devices/devices.c' if name=='devices' else 'samples/MixedUsbDebug/native.c')
        obj=out/(name+'-release.o')
        run([a.llvm_bin/'clang.exe',*base,'-O2',*includes,'-std=c11','-DNUM_BANK0_GPIOS=48','-c',file,'-o',obj],name+'-release.log')
        names=subprocess.check_output([str(a.llvm_bin/'llvm-nm.exe'),str(obj)],text=True)
        assert 'ha_np_' not in names and 'ha_usb_debug_point' not in names and 'ha_record_' not in names
    managed_script=out/'managed-only.ld'
    managed_script.write_text('\n'.join(s for s in script.read_text().splitlines() if 'ha_usb_native_points' not in s))
    managed_objects=objects.copy();managed_objects[1]=out/'native-release.o';managed_objects[6]=out/'devices-release.o'
    managed_elf=out/'ManagedOnly.arm.elf'
    run([a.llvm_bin/'ld.lld.exe','-T',managed_script,'--entry=debug_start','--gc-sections','-u','ha_model_transport_marker','-o',managed_elf,*managed_objects,
         a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',
         a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],'managed-only-link.log')
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Mixed.nilframework.json','--elf',managed_elf,'--output',out/'ManagedOnly.arm.nilframework.json'],'managed-only-bind.log')
    assert not json.loads((out/'ManagedOnly.arm.nilframework.json').read_text())['nativeMethods']
    source=REPO/'samples/MixedUsbDebug/Program.cs';native=REPO/'samples/MixedUsbDebug/native.c';adapter=REPO/'platforms/rp2354/devices/devices.c'
    def line(file,text):return next(i for i,s in enumerate(file.read_text().splitlines(),1) if text in s)
    client=Client(out,a.adapter)
    def bps(file,lines):
        result=client.send('setBreakpoints',{'source':{'path':str(file)},'breakpoints':[{'line':n} for n in lines]})['breakpoints']
        assert all(b['verified'] for b in result),result
        return result
    def step(command):
        client.send(command,{'threadId':1});client.stop();return client.frames()
    def values(frame):
        scope=client.send('scopes',{'frameId':frame['id']})['scopes'][0]
        return {v['name']:v['value'] for v in client.send('variables',{'variablesReference':scope['variablesReference']})['variables']}
    checks=['all linked points are real calls to agent','Release native objects contain no debug points or agent references']
    compatibility=out/'managed-only-session';compatibility.mkdir(exist_ok=True)
    old=Client(compatibility,a.adapter)
    try:
        old.send('initialize');old.send('launch',{'program':str(managed_elf),'gdbPath':a.gdb,'model':True,'usbAgentModel':True,
            'llvmBin':str(a.llvm_bin),'entry':'debug_start'})
        old.wait(lambda m:m.get('event')=='initialized')
        bp=old.send('setBreakpoints',{'source':{'path':str(source)},'breakpoints':[{'line':line(source,'BREAK_NATIVE_CALL')}]})['breakpoints']
        assert bp[0]['verified'];old.send('configurationDone');old.stop();old.send('continue',{'threadId':1});old.stop()
        assert 'Program.Main' in old.frames()[0]['name']
        old.send('stepIn',{'threadId':1});old.stop();assert 'Program.Main' in old.frames()[0]['name']
        checks.append('managed-only agent remains functional without native section boundaries')
    finally:
        old.close();(compatibility/'transcript.json').write_text(json.dumps(old.transcript,indent=2))
    try:
        client.send('initialize');client.send('launch',{'program':str(elf),'gdbPath':a.gdb,'model':True,'usbAgentModel':True,
            'llvmBin':str(a.llvm_bin),'entry':'debug_start','miLog':str(out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized')
        bps(source,[line(source,'BREAK_ADAPTER_CALL')]);client.send('configurationDone');client.stop()
        frames=step('continue');assert frames[0]['line']==line(source,'BREAK_ADAPTER_CALL'),frames
        frames=step('stepIn');assert frames[0]['name']=='hex_gpio_count',frames
        assert values(frames[0])['result']=='0';checks.append('C# stepIn into actual GPIO adapter')
        frames=step('stepOut');assert 'Program.Main' in frames[0]['name'],frames
        bps(source,[line(source,'BREAK_NATIVE_CALL')]);frames=step('continue')
        frames=step('stepIn');assert frames[0]['name']=='hex_mixed_transform',frames
        v=values(frames[0]);assert v['left']=='7' and v['right']=='5' and v['sum']=='12',v
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'point.voltage'})['result']=='1.25'
        assert any('Program.Main' in f['name'] for f in frames[1:]),frames
        checks.append('mixed stack + native arguments and sum=12')
        frames=step('stepIn');assert frames[0]['name']=='twice',frames
        v=values(frames[0]);assert v['value']=='12' and v['doubled']=='24',v
        checks.append('native -> native stepIn and locals')
        frames=step('stepOut');assert frames[0]['name']=='hex_mixed_transform',frames
        assert values(frames[0])['result']=='24';checks.append('native stepOut to native caller')
        frames=step('stepOut');assert 'Program.Main' in frames[0]['name'],frames
        # Depending on IL point placement, the result assignment follows return.
        for i in range(4):
            if frames[0]['line']>=line(source,'BREAK_MANAGED_RETURN'):break
            frames=step('next')
        assert values(frames[0])['result']=='24',values(frames[0]);checks.append('native return to C# result=24')
        bps(source,[line(source,'BREAK_RESULT')]);frames=step('continue')
        assert values(frames[0])['final']=='25',values(frames[0])
        bps(source,[line(source,'BREAK_NATIVE_CALL')]);frames=step('continue')
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'mixed_model_result'})['result']=='255'
        frames=step('next');assert 'Program.Main' in frames[0]['name'],frames
        checks.append('next skips native calls; resumed iteration result=255')
        # Set native breakpoints by file/line and ensure uninstrumented files fail.
        bps(source,[]);bps(native,[line(native,'ha_np_mixed_sum')]);frames=step('continue')
        assert frames[0]['name']=='hex_mixed_transform' and values(frames[0])['sum']=='12',frames
        bps(native,[]);bps(adapter,[line(adapter,'ha_np_hex_gpio_count_ready')]);frames=step('continue')
        assert frames[0]['name']=='hex_gpio_count',frames
        rejected=client.send('setBreakpoints',{'source':{'path':str(REPO/'debugger/agent/agent.c')},'breakpoints':[{'line':30}]})['breakpoints']
        assert not rejected[0]['verified'];checks.append('native source breakpoints; agent breakpoints rejected')
        client.send('stepIn',{'threadId':1,'granularity':'instruction'},success=False)
        for expression in ['result = 99','hex_gpio_count()']:
            client.send('evaluate',{'frameId':frames[0]['id'],'expression':expression},success=False)
        checks.append('instruction stepping and side effects rejected')
        bps(adapter,[line(adapter,'ha_np_hex_gpio_write_validated')]);frames=step('continue')
        assert frames[0]['name']=='hex_gpio_write' and values(frames[0])['pin']=='25',frames
        assert values(frames[0])['value']=='1'
        bps(adapter,[line(adapter,'ha_np_hex_spi_transfer_ready')]);frames=step('continue')
        v=values(frames[0]);assert frames[0]['name']=='hex_spi_transfer' and v['wc']=='3' and v['rc']=='3',frames
        bps(adapter,[line(adapter,'ha_np_hex_i2c_transfer_ready')]);frames=step('continue')
        v=values(frames[0]);assert frames[0]['name']=='hex_i2c_transfer' and v['wc']=='3',frames
        bps(adapter,[]);bps(source,[line(source,'BREAK_NATIVE_CALL')]);frames=step('continue')
        assert client.send('evaluate',{'frameId':frames[0]['id'],'expression':'mixed_adapter_result'})['result']=='0'
        checks.append('actual GPIO write/read, SPI loopback and I2C adapters resume correctly with SDK models')
        client.send('readMemory',{'memoryReference':'0x40000000','count':4},success=False)
        checks.append('actual agent rejects MMIO reads')
    finally:
        client.close();(out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2))
    # The same binary's actual bounded parser, rather than a host RSP stand-in.
    model=subprocess.Popen([sys.executable,REPO/'debugger/usb_agent_model.py','--program',elf,'--llvm-bin',a.llvm_bin],
                           stdout=subprocess.PIPE,stderr=open(out/'parser-model-stderr.log','wb'))
    transcript=[]
    try:
        port=json.loads(model.stdout.readline())['port']
        with socket.create_connection(('127.0.0.1',port),timeout=10) as connection:
            def receive(n):
                data=bytearray()
                while len(data)<n:
                    chunk=connection.recv(n-len(data))
                    assert chunk,'Model disconnected';data+=chunk
                return bytes(data)
            def packet(text):
                data=text.encode('ascii');return b'$'+data+b'#'+f'{sum(data)&255:02x}'.encode()
            def response():
                while receive(1)!=b'$':pass
                data=bytearray()
                while (c:=receive(1))!=b'#':
                    assert c;data+=c;assert len(data)<=1024
                crc=receive(2)
                assert len(crc)==2 and int(crc,16)==sum(data)&255
                return data.decode('ascii')
            def query(text):
                connection.sendall(packet(text));reply=response();transcript.append({'request':text,'response':reply});return reply
            assert 'PacketSize=400' in query('qSupported')
            assert len(query('g'))==400
            before=query('m20000000,4')
            for text in ['m40000000,4','mfffffffc,8','m20081fff,2','m20000000,201','p100']:
                assert query(text)=='E01',text
            for text in ['M20000000,4:deadbeef','X20000000,4:abcd','P0=00000000','G00000000']:
                assert query(text)=='E22',text
            assert query('m20000000,4')==before
            assert query('Z0,10000000,2')=='E01'
            addresses=list(dict.fromkeys(pt['address'] for pt in mapping['usbPoints']))
            assert len(addresses)>=33
            for address in addresses[:32]:assert query(f'Z0,{address:x},2')=='OK'
            assert query(f'Z0,{addresses[32]:x},2')=='E22'
            for address in addresses[:32]:assert query(f'z0,{address:x},2')=='OK'
            assert query('qRcmd,'+b'reset'.hex())=='E01'
            connection.sendall(b'$m20000000,4#00');assert receive(1)==b'-'
            assert query('qC')=='QC1'
            assert query('D')=='OK'
        checks.append('actual agent parser: 32-breakpoint limit, invalid addresses, MMIO, writes, checksum and recovery')
    finally:
        model.terminate();model.wait(timeout=5)
        (out/'parser-transcript.json').write_text(json.dumps(transcript,indent=2))
    report={'result':'pass','hardwareValidated':False,'sdkTransportValidated':False,'actualArmAgent':True,'nativeCompiler':a.native_compiler,
            'transport':'loopback model of USB read/write only','checks':checks}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))

if __name__=='__main__':main()
