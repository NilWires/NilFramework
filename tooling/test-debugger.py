"""End-to-end DAP -> actual GDB/MI -> RSP -> Unicorn -> C# AOT tests."""
import argparse
import importlib.util
import json
from pathlib import Path
import queue
import subprocess
import sys
import threading
import xml.etree.ElementTree as ET
REPO=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import link

class Client:
    def __init__(self,out,adapter=None):
        self.process=subprocess.Popen([sys.executable,adapter or REPO/'debugger/adapter.py'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=open(out/'adapter-stderr.log','wb'))
        self.seq=0; self.messages=queue.Queue(); self.backlog=[]; self.transcript=[]
        threading.Thread(target=self.read,daemon=True).start()
    def read(self):
        try:
            while True:
                headers={}
                while True:
                    line=self.process.stdout.readline()
                    if not line: return
                    if line==b'\r\n': break
                    k,v=line.decode().split(':',1); headers[k.lower()]=v.strip()
                message=json.loads(self.process.stdout.read(int(headers['content-length']))); self.messages.put(message)
        finally: self.messages.put({'type':'eof'})
    def wait(self,predicate,timeout=30):
        for i,m in enumerate(self.backlog):
            if predicate(m): return self.backlog.pop(i)
        while True:
            m=self.messages.get(timeout=timeout); self.transcript.append(m)
            if m.get('type')=='eof': raise AssertionError('Adapter exited')
            if predicate(m): return m
            self.backlog.append(m)
    def send(self,command,arguments=None,success=True):
        self.seq+=1; seq=self.seq; message={'seq':seq,'type':'request','command':command,'arguments':arguments or {}}
        self.transcript.append(message); data=json.dumps(message).encode(); self.process.stdin.write(f'Content-Length: {len(data)}\r\n\r\n'.encode()+data); self.process.stdin.flush()
        response=self.wait(lambda m:m.get('type')=='response' and m.get('request_seq')==seq)
        if response['success']!=success: raise AssertionError(response)
        return response.get('body',{})
    def stop(self): return self.wait(lambda m:m.get('event')=='stopped')['body']
    def frames(self): return self.send('stackTrace',{'threadId':1})['stackFrames']
    def close(self):
        try: self.send('disconnect')
        finally:
            self.process.stdin.close()
            try: self.process.wait(timeout=5)
            except subprocess.TimeoutExpired: self.process.kill(); self.process.wait()

def main():
    p=argparse.ArgumentParser(description=__doc__); p.add_argument('--output',type=Path,required=True); p.add_argument('--dotnet',default='dotnet'); p.add_argument('--llvm-bin',type=Path,required=True); p.add_argument('--gdb',required=True); p.add_argument('--runtime-optimization',choices=['0','2'],default='0'); p.add_argument('--skip-compiler-build',action='store_true'); p.add_argument('--compiler',type=Path); args=p.parse_args()
    compiler=args.compiler or REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    out=args.output.resolve(); out.mkdir(parents=True,exist_ok=True)
    if out.is_relative_to(REPO): p.error('Build/test outputs must stay outside checkout')
    def run(command,name):
        x=subprocess.run(list(map(str,command)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True); (out/name).write_text(x.stdout,encoding='utf-8')
        if x.returncode: raise AssertionError(x.stdout[-3000:])
    project=ET.Element('Project',Sdk='Microsoft.NET.Sdk'); props=ET.SubElement(project,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','Optimize':'false','DebugType':'portable'}.items(): ET.SubElement(props,k).text=v
    ET.SubElement(ET.SubElement(project,'ItemGroup'),'Compile',Include=str(REPO/'tests/debugger/Debuggee.cs'))
    ET.ElementTree(project).write(out/'Debuggee.csproj')
    run([args.dotnet,'build',out/'Debuggee.csproj','-c','Debug','--nologo'],'build.log')
    if not args.skip_compiler_build and not args.compiler:run([args.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],'compiler.log')
    run([args.dotnet,compiler,out/'bin/Debug/net10.0/Debuggee.dll','NilFramework.Debugging.Debuggee.Entry',out/'Debuggee.ll'],'aot.log')
    run([args.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-O0','-g','-c',out/'Debuggee.ll','-o',out/'Debuggee.o'],'clang.log')
    elf=link(args.llvm_bin,out,'Debuggee','ha_entry',[out/'Debuggee.o'])
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Debuggee.nilframework.json','--elf',elf,'--output',out/'Debuggee.arm.nilframework.json'],'bind.log')
    client=Client(out)
    try:
        client.send('configurationDone',success=False); client.send('pause',success=False)
        caps=client.send('initialize',{'adapterID':'nilframework'}); assert caps['supportsConfigurationDoneRequest']
        client.send('launch',{'program':str(elf),'gdbPath':args.gdb,'debugMap':str(out/'Debuggee.arm.nilframework.json'),'model':True,'llvmBin':str(args.llvm_bin),'miLog':str(out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized')
        source={'path':str(REPO/'tests/debugger/Debuggee.cs')}
        bps=client.send('setBreakpoints',{'source':source,'breakpoints':[{'line':7}]})['breakpoints']; assert bps[0]['verified'],bps
        client.send('configurationDone'); assert client.stop()['reason']=='entry'; client.send('continue',{'threadId':1}); assert client.stop()['reason']=='breakpoint'
        frames=client.frames(); assert frames[0]['line']==7,frames
        fid=frames[0]['id']; scopes=client.send('scopes',{'frameId':fid})['scopes']; ref=scopes[0]['variablesReference']
        variables=client.send('variables',{'variablesReference':ref})['variables']; values={v['name']:v['value'] for v in variables}
        assert values['left']=='7' and values['right']=='5' and values['sum']=='12',values
        assert client.send('evaluate',{'frameId':fid,'expression':'sum + right'})['result']=='17'
        client.send('evaluate',{'frameId':fid,'expression':'sum = 123'},success=False)
        assert client.send('readMemory',{'memoryReference':frames[0]['instructionPointerReference'],'count':4})['data']
        client.send('setExceptionBreakpoints',{'filters':[]})
        client.send('setExceptionBreakpoints',{'filters':['all']},success=False)
        client.send('stepIn',{'threadId':1}); client.stop(); frames=client.frames(); assert 'Twice' in frames[0]['name'],frames
        assert len(frames)>=2,frames
        client.send('variables',{'variablesReference':ref},success=False)
        client.send('stepOut',{'threadId':1}); client.stop(); frames=client.frames(); assert 'Entry' in frames[0]['name'],frames
        client.send('next',{'threadId':1}); client.stop(); frames=client.frames(); assert frames[0]['line']>=8,frames
        fid=frames[0]['id']; result=client.send('evaluate',{'frameId':fid,'expression':'doubled'})['result']; assert result=='24',result
        client.send('setBreakpoints',{'source':source,'breakpoints':[{'line':9,'condition':'sum == 12'}]}); client.send('continue',{'threadId':1}); assert client.stop()['reason']=='breakpoint'
        client.send('setBreakpoints',{'source':source,'breakpoints':[]}); client.send('continue',{'threadId':1}); client.wait(lambda m:m.get('event')=='terminated')
        print('PASS actual GDB + Cortex-M33 model: source breakpoint, arguments/locals/watch, C# stepIn/stepOut/next, stale handles, read-only evaluation, termination',flush=True)
    finally:
        client.close(); (out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2),encoding='utf-8')
    # Running target interruption through actual GDB/RSP, then owned-process shutdown.
    run([args.dotnet,compiler,out/'bin/Debug/net10.0/Debuggee.dll','NilFramework.Debugging.Debuggee.Spin',out/'Spin.ll'],'spin-aot.log')
    run([args.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-O0','-c',out/'Spin.ll','-o',out/'Spin.o'],'spin-clang.log')
    spin_elf=link(args.llvm_bin,out,'Spin','ha_entry',[out/'Spin.o'])
    spin_out=out/'spin-session'; spin_out.mkdir(exist_ok=True); client=Client(spin_out)
    try:
        client.send('initialize'); client.send('launch',{'program':str(spin_elf),'gdbPath':args.gdb,'model':True,'llvmBin':str(args.llvm_bin),'miLog':str(spin_out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized'); client.send('configurationDone'); client.stop()
        client.send('continue',{'threadId':1}); client.wait(lambda m:m.get('event')=='continued')
        client.send('pause',{'threadId':1}); assert client.stop()['reason']=='pause'
        assert client.frames()[0]['source']['path'].endswith('Debuggee.cs')
        print('PASS actual GDB/RSP pause while Cortex-M33 model is running',flush=True)
    finally:
        client.close(); (spin_out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2),encoding='utf-8')
    # Managed ABI-5 fixture with a real initialized/stress-GC context.
    source=REPO/'tests/debugger/ManagedDebuggee.cs'
    for element in project.iter('Compile'): element.set('Include',str(source))
    ET.ElementTree(project).write(out/'ManagedDebuggee.csproj')
    run([args.dotnet,'build',out/'ManagedDebuggee.csproj','-c','Debug','--nologo'],'managed-build.log')
    run([args.dotnet,compiler,out/'bin/Debug/net10.0/ManagedDebuggee.dll','NilFramework.Debugging.ManagedDebuggee.Entry',out/'ManagedDebuggee.ll','--objects=arm32'],'managed-aot.log')
    objects=[]
    sources=[out/'ManagedDebuggee.ll',REPO/'tests/debugger/model_start.c']+[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','memory','arm_memory']]
    for source_file in sources:
        obj=out/('managed-'+source_file.stem+'.o'); objects.append(obj)
        flags=['-Wno-override-module'] if source_file.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I',REPO/'runtime/include']
        run([args.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-O'+('0' if source_file.suffix=='.ll' else args.runtime_optimization),*flags,'-c',source_file,'-o',obj],source_file.stem+'.managed.log')
    libgcc=Path.home()/'.pico-sdk/toolchain/14_2_Rel1/lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'
    managed_elf=link(args.llvm_bin,out,'ManagedDebuggee','debug_start',[*objects,libgcc])
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'ManagedDebuggee.nilframework.json','--elf',managed_elf,'--output',out/'ManagedDebuggee.arm.nilframework.json'],'managed-bind.log')
    managed_out=out/'managed-session'; managed_out.mkdir(exist_ok=True); client=Client(managed_out)
    try:
        client.send('initialize')
        client.send('launch',{'program':str(managed_elf),'gdbPath':args.gdb,'model':True,'llvmBin':str(args.llvm_bin),'entry':'debug_start','modelArguments':[],'stopOnEntry':False,'miLog':str(managed_out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized')
        line=next(i for i,l in enumerate(source.read_text(encoding='utf-8').splitlines(),1) if 'BREAK_MANAGED' in l)
        bp=client.send('setBreakpoints',{'source':{'path':str(source)},'breakpoints':[{'line':line}]})['breakpoints']; assert bp[0]['verified'],bp
        client.send('configurationDone'); assert client.stop()['reason']=='breakpoint'
        frames=client.frames(); fid=frames[0]['id']; scope=client.send('scopes',{'frameId':fid})['scopes'][0]
        rows=client.send('variables',{'variablesReference':scope['variablesReference']})['variables']; variables={v['name']:v for v in rows}
        assert variables['voltage']['value']=='1.25',variables
        assert variables['counter']['value']=='18446744073709551610',variables
        assert variables['nativeSigned']['value']=='-42' and variables['nativeUnsigned']['value']=='4294967295',variables
        assert 'Привет, NilFramework!' in variables['message']['value'],variables
        def expand(variable,**kwargs): return {v['name']:v for v in client.send('variables',{'variablesReference':variable['variablesReference'],**kwargs})['variables']}
        point=expand(variables['point']); assert point['X']['value']=='7' and point['Y']['value']=='1234567890123',point
        node=expand(variables['node']); assert node['Tag']['value']=='99' and node['Value']['value']=='42' and node['Next']['memoryReference']==variables['node']['memoryReference'],node
        location=expand(node['Location']); assert location['Y']['value']=='1234567890123',location
        samples=expand(variables['samples']); assert [samples['['+str(i)+']']['value'] for i in range(3)]==['7','15','12'],samples
        words=expand(variables['nativeWords']);assert words['[0]']['value']=='-42' and words['[1]']['value']=='7',words
        points=expand(variables['points'],start=1,count=1); assert list(points)==['[1]'],points
        assert expand(points['[1]'])['Y']['value']=='1234567890123'
        assert expand(variables['root'])['Value']['value']=='42'
        refs=expand(variables['references']); assert refs['[0]']['memoryReference']==variables['node']['memoryReference'] and refs['[1]']['value']=='null'
        assert expand(variables['wide'])['[1]']['value']=='18446744073709551609'
        assert expand(variables['reals'])['[1]']['value']=='2.25'
        assert variables['preview']['value'].count('ж')==256 and variables['preview']['value'].endswith(' …')
        client.send('variables',{'variablesReference':variables['samples']['variablesReference'],'start':-1},success=False)
        assert expand(variables['pointAlias'])['Y']['value']=='1234567890123'
        assert variables['alias']['value']=='ref 15',variables['alias']
        boxed=expand(variables['boxedWide']); assert boxed['Value']['value']=='18446744073709551610',boxed
        assert expand(expand(variables['boxedPoint'])['Value'])['Y']['value']=='1234567890123'
        all_scopes=client.send('scopes',{'frameId':fid})['scopes']; statics=expand({'variablesReference':all_scopes[1]['variablesReference']})
        static_type=next(iter(statics.values())); static_fields=expand(static_type)
        assert static_fields['SharedCounter']['value']=='123' and static_fields['SharedNode']['memoryReference']==variables['node']['memoryReference'],static_fields
        print('PASS managed ABI-5 + stress GC: scalar/UInt64/double, UTF-16 string, object/cycle/nested struct, array and paged struct array views',flush=True)
    finally:
        client.close(); (managed_out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2,ensure_ascii=False),encoding='utf-8')
    run([args.dotnet,compiler,out/'bin/Debug/net10.0/ManagedDebuggee.dll','NilFramework.Debugging.ManagedDebuggee.Exceptions',out/'Exceptions.ll','--objects=arm32'],'exceptions-aot.log')
    run([args.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-O0','-c',out/'Exceptions.ll','-o',out/'Exceptions.o'],'exceptions-clang.log')
    exception_elf=link(args.llvm_bin,out,'Exceptions','debug_start',[out/'Exceptions.o',*objects[1:],libgcc])
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Exceptions.nilframework.json','--elf',exception_elf,'--output',out/'Exceptions.arm.nilframework.json'],'exceptions-bind.log')
    for filters,expected in [(['all','uncaught'],[('InvalidOperationException','always','caught'),('ArgumentException','always','uncaught'),('ArgumentException','unhandled','uncaught')]),(['uncaught'],[('ArgumentException','unhandled','uncaught')])]:
        session_out=out/('exceptions-'+str(len(filters))); session_out.mkdir(exist_ok=True); client=Client(session_out)
        try:
            client.send('initialize'); client.send('launch',{'program':str(exception_elf),'gdbPath':args.gdb,'model':True,'llvmBin':str(args.llvm_bin),'entry':'debug_start','modelArguments':[],'stopOnEntry':False,'miLog':str(session_out/'gdb-mi.jsonl')})
            client.wait(lambda m:m.get('event')=='initialized'); client.send('setExceptionBreakpoints',{'filters':filters}); client.send('configurationDone')
            for kind,mode,message in expected:
                assert client.stop()['reason']=='exception'
                info=client.send('exceptionInfo',{'threadId':1}); assert info['exceptionId']=='System.'+kind and info['breakMode']==mode and message in info['description'],info
                assert any('Exceptions' in f['name'] for f in client.frames())
                client.send('continue',{'threadId':1})
            client.wait(lambda m:m.get('event')=='terminated')
        finally:
            client.close(); (session_out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2),encoding='utf-8')
    print('PASS first-chance/uncaught exception filters, exceptionInfo/message and managed caller stack',flush=True)
    run([args.dotnet,compiler,out/'bin/Debug/net10.0/ManagedDebuggee.dll','NilFramework.Debugging.ManagedDebuggee.Scopes',out/'Scopes.ll','--objects=arm32'],'scopes-aot.log')
    run([args.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-O0','-c',out/'Scopes.ll','-o',out/'Scopes.o'],'scopes-clang.log')
    scope_elf=link(args.llvm_bin,out,'Scopes','debug_start',[out/'Scopes.o',*objects[1:],libgcc])
    run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Scopes.nilframework.json','--elf',scope_elf,'--output',out/'Scopes.arm.nilframework.json'],'scopes-bind.log')
    scope_out=out/'scopes-session'; scope_out.mkdir(exist_ok=True); client=Client(scope_out)
    try:
        client.send('initialize'); client.send('launch',{'program':str(scope_elf),'gdbPath':args.gdb,'model':True,'llvmBin':str(args.llvm_bin),'entry':'debug_start','modelArguments':[],'stopOnEntry':False,'miLog':str(scope_out/'gdb-mi.jsonl')})
        client.wait(lambda m:m.get('event')=='initialized')
        lines=[i for i,line in enumerate(source.read_text(encoding='utf-8').splitlines(),1) if 'BREAK_SCOPE_' in line]
        client.send('setBreakpoints',{'source':{'path':str(source)},'breakpoints':[{'line':line} for line in lines]}); client.send('configurationDone')
        for index in range(3):
            assert client.stop()['reason']=='breakpoint'; frames=client.frames(); scopes=client.send('scopes',{'frameId':frames[0]['id']})['scopes']
            values={v['name']:v for v in client.send('variables',{'variablesReference':scopes[0]['variablesReference']})['variables']}
            if index<2:
                value=values['value']; assert value['value']==('Int32[2]' if index==0 else 'Double[2]'),value
                elements=client.send('variables',{'variablesReference':value['variablesReference']})['variables']; assert elements[0]['value']==('7' if index==0 else '7.0'),elements
            else: assert 'value' not in values,values
            client.send('continue',{'threadId':1})
        client.wait(lambda m:m.get('event')=='terminated')
    finally:
        client.close(); (scope_out/'dap-transcript.json').write_text(json.dumps(client.transcript,indent=2),encoding='utf-8')
    print('PASS PDB lexical scopes and same-name int[]/double[] locals with correct typed views',flush=True)
    # A stale sidecar fails before starting a target.
    stale=json.loads((out/'Debuggee.arm.nilframework.json').read_text()); stale['elfSha256']='0'*64
    (out/'stale.nilframework.json').write_text(json.dumps(stale),encoding='utf-8')
    fail_out=out/'failure-session'; fail_out.mkdir(exist_ok=True); client=Client(fail_out)
    try:
        client.send('initialize')
        client.send('launch',{'program':str(elf),'debugMap':str(out/'stale.nilframework.json'),'gdbPath':args.gdb,'model':True,'llvmBin':str(args.llvm_bin)},success=False)
        client.wait(lambda m:m.get('event')=='terminated')
    finally: client.close()
    (out/'debugger-report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'transport':'DAP -> actual GDB/MI -> loopback RSP -> Unicorn Cortex-M33','source':'tests/debugger/Debuggee.cs','optimization':'O0','managedStressGc':True,'runtimeOptimization':args.runtime_optimization,'nightChecks':['first-chance and uncaught exceptions','exceptionInfo/message','initialized statics','boxed struct and UInt64','byref local dereference','PDB lexical scopes and typed shadowed arrays'],'managedViews':['object fields','cyclic reference','nested structs','numeric arrays','paged struct arrays','UTF-16 strings','Int64/UInt64/double'],'validated':['C# source breakpoint','C# step in/out/over','arguments and locals','watch arithmetic','stale handles rejected','unsafe evaluation rejected','termination/disconnect cleanup','pause while running','conditional breakpoint replacement','memory reads','stale ELF debug map rejected']},indent=2),encoding='utf-8')

if __name__=='__main__': main()
