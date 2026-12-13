"""Execute pinned BH1750/ADS1115 + UnitsNet sources on host/Thumb models.

The .NET oracle runs the same unchanged drivers against the native model.
Independent golden protocol traces and physical conversion formulas check that
sharing a backend does not hide incorrect transactions or numeric results.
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


def golden(name,a,b):
    trace=[]; elapsed=0
    def transfer(op,write,read=()): trace.extend([3,op,len(write),len(read),*write,*read,1,len(write)+len(read)])
    if name.endswith('Null'): return trace,elapsed
    bh=name.startswith('Bh'); trace.extend([1,0,0x23 if bh else 0x48,0])
    if bh:
        transfer(0,[1]); transfer(0,[7])
        if name!='BhBounds':
            trans=[0.272,1.0,2.225,0.5][a&3]; mt=int(69/trans)
            transfer(0,[0x40|(mt>>5)]); transfer(0,[0x60|(mt&31)])
            mode=[0x10,0x11,0x13,0x20,0x21,0x23,0x23,0x23][b&7]
            if mode>=0x20: transfer(0,[1])
            transfer(0,[mode]); transfer(1,[],[(a>>8)&255,a&255])
    else:
        continuous=not(a&1); gain=min(b&7,5); mux=(a>>16)&7; rate=(b>>3)&7
        if name=='AdsTimeout': continuous=True; gain=1; mux=4; rate=4
        hi=0x81|(mux<<4)|(gain<<1); lo=(rate<<5)|3
        def wait():
            nonlocal elapsed
            loops=5000 if name=='AdsTimeout' else 2 if name=='AdsBusy' else 0
            transfer(2,[1],[hi&0x7f,lo] if loops else [hi,lo])
            for i in range(loops):
                trace.extend([7,2,1]); elapsed+=2
                transfer(2,[1],[hi&0x7f,lo] if name=='AdsTimeout' or i<loops-1 else [hi,lo])
        def config():
            transfer(0,[1,hi,lo]); wait()
            if continuous and name!='AdsTimeout': transfer(0,[1,hi,lo]); wait(); transfer(0,[1,hi&0xfe,lo])
        config()
        if name!='AdsTimeout':
            config(); transfer(0,[2,0x80,0]); transfer(0,[3,0x7f,0xff])
            if name in ('AdsRaw','AdsVoltage','AdsUnits','AdsBusy'):
                if not continuous: config()
                transfer(0,[0]); transfer(1,[],[(a>>8)&255,a&255])
            # Upstream Dispose disables ALERT/RDY and rewrites comparator defaults.
            config(); transfer(0,[2,0x80,0]); transfer(0,[3,0x7f,0xff])
    trace.append(2)
    return trace,elapsed


def hashreal(value):
    bits=struct.unpack('<Q',struct.pack('<d',value))[0]; return ((bits>>32)^bits)&0xffffffff


def main():
    parser=argparse.ArgumentParser(description=__doc__)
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
    manifest=REPO/'tests/compatibility/nanoframework-sensors.lock.json'
    run([sys.executable,REPO/'tooling/prepare-compatibility-libraries.py','--manifest',manifest,'--output',out/'upstream'],out/'prepare.log')
    lock=json.loads(manifest.read_text(encoding='utf-8'))
    sources=[out/'upstream'/r['id']/f['path'] for r in lock['repositories'] for f in r['files'] if f['path'].endswith('.cs')]
    sources.append(REPO/'tests/compatibility/SensorCases.cs')
    def project(path,exe=False):
        p=ET.Element('Project',Sdk='Microsoft.NET.Sdk'); props=ET.SubElement(p,'PropertyGroup')
        for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','AllowUnsafeBlocks':'true','ImplicitUsings':'enable','Nullable':'enable','Optimize':'false','OutputType':'Exe' if exe else 'Library'}.items(): ET.SubElement(props,k).text=v
        items=ET.SubElement(p,'ItemGroup')
        for source in sources+([path.parent/'Program.cs'] if exe else []): ET.SubElement(items,'Compile',Include=str(source))
        ET.SubElement(p,'Import',Project=str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props'))
        ET.ElementTree(p).write(path,encoding='utf-8',xml_declaration=True)
    project(out/'Sensors.csproj')
    run([args.dotnet,'build',out/'Sensors.csproj','-c','Release','--nologo'],out/'csharp.log')
    run([args.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    cflags=['-std=c11','-ffreestanding','-fno-builtin','-fno-stack-protector','-fno-strict-aliasing','-Wall','-Wextra','-Werror']
    oracle=out/'oracle'; oracle.mkdir(exist_ok=True)
    native=oracle/'model.obj'; dll=oracle/'model.dll'
    run([tools/'clang.exe','--target=x86_64-pc-windows-msvc',*cflags,'-O2','-c',REPO/'tests/compatibility/sensor_models.c','-o',native],oracle/'native.log')
    model_exports=['device_simulator_reset','device_simulator_finish','model_configure','model_count','model_trace','model_elapsed','hex_i2c_open','hex_i2c_close','hex_i2c_transfer','hex_delay_microseconds']
    run([tools/'lld-link.exe','/dll','/noentry','/out:'+str(dll),*['/export:'+x for x in model_exports],native],oracle/'link.log')
    cases=re.findall(r'public static int (\w+)\(int a,int b\)',(REPO/'tests/compatibility/SensorCases.cs').read_text())
    vectors=[(name,a,b) for name in cases for a in ([0] if name=='AdsTimeout' else [0,1,-1,32767,32768,65535,-32768,65536]) for b in ([0] if name=='AdsTimeout' else [0,1,2,3,4,5,17,-1])]
    vector_literal=','.join('{'+f'"name":{json.dumps(n)},"a":{a},"b":{b}'+'}' for n,a,b in vectors)
    (oracle/'Program.cs').write_text('''using System.Runtime.InteropServices; using System.Text.Json; using NilFramework.Compatibility.Models;
var native=NativeLibrary.Load("'''+str(dll).replace('\\','\\\\')+'''");
NativeLibrary.SetDllImportResolver(typeof(SensorCases).Assembly,(n,a,p)=>native);
var rows=new List<object>();
foreach(var item in JsonDocument.Parse("""['''+vector_literal+''']""").RootElement.EnumerateArray()) {
 string name=item.GetProperty("name").GetString()!; int a=item.GetProperty("a").GetInt32(), b=item.GetProperty("b").GetInt32();
 Model.Reset(); Model.Configure(name.StartsWith("Bh") ? 4 : 5,a,name=="AdsTimeout" ? 1 : name=="AdsBusy" ? 2 : 0);
 int value=(int)typeof(SensorCases).GetMethod(name)!.Invoke(null,new object[]{a,b})!;
 if(Model.Finish()!=0) throw new Exception("Native model leak/contract failure");
 int[] trace=new int[Model.Count()]; for(int i=0;i<trace.Length;i++) trace[i]=Model.Trace(i);
 rows.Add(new {name,a,b,value,trace,elapsed=Model.Elapsed()});
}
Console.WriteLine(JsonSerializer.Serialize(rows));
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
    run([args.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'values.json')
    rows=json.loads((oracle/'values.json').read_text()); expectations={}
    for row in rows:
        name,a,b=row['name'],row['a'],row['b']; expected_trace,elapsed=golden(name,a,b)
        if row['trace']!=expected_trace or row['elapsed']!=elapsed: raise AssertionError(f'.NET protocol/clock mismatch: {name}({a},{b})')
        if name=='BhRead':
            value=(a&65535)/(1.2*[0.272,1.0,2.225,0.5][a&3]); mode=[0x10,0x11,0x13,0x20,0x21,0x23,0x23,0x23][b&7]
            if mode in (0x11,0x21): value*=2
            if row['value'] & 0xffffffff != hashreal(value): raise AssertionError('Independent lux formula failed')
        if name in ('AdsRaw','AdsBusy') and row['value']!=((a&65535)^32768)-32768: raise AssertionError('Signed raw oracle failed')
        if name=='AdsVoltage':
            raw=((a&65535)^32768)-32768; volts=[6.144,4.096,2.048,1.024,0.512,0.256][min(b&7,5)]
            if row['value'] & 0xffffffff != hashreal(raw*(volts/32768)): raise AssertionError('Independent volts formula failed')
        expectations[(name,a,b)]=row['value']&0xffffffff
    print(f'PASS {len(rows)} .NET driver oracles + independent protocol/virtual-clock/formula checks',flush=True)
    runtime=[REPO/'runtime/src'/(x+'.c') for x in ['heap','strings','exceptions','handles','statics','unwind','memory','arm_memory','numeric','delegates']]
    runtime += [REPO/'tests/runtime/root_bridge.c',REPO/'tests/compatibility/sensor_models.c',REPO/'tests/compatibility/numeric_bridge.c']
    report={'sourcePatches':0,'lockSha256':hashlib.sha256(manifest.read_bytes()).hexdigest(),'libgccSha256':hashlib.sha256(args.libgcc.read_bytes()).hexdigest(),'dotnetOracleComparisons':len(rows),'hardwareValidated':False,'results':[]}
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
                run([args.dotnet,compiler,out/'bin/Release/net10.0/Sensors.dll','NilFramework.Compatibility.Models.SensorCases.'+name,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*resolver_flags],out/(stem+'.aot.log'))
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
                    trace=[call('model_trace',i) for i in range(call('model_count'))]; expected_trace,elapsed=golden(name,a,b)
                    if value!=expectations[(name,a,b)] or pending or trace!=expected_trace or call('model_elapsed')!=elapsed:
                        raise AssertionError(f'{stem}({a},{b}): value={value}, expected={expectations[(name,a,b)]}, pending={pending}, trace match={trace==expected_trace}')
                    if call('test_finish',context): raise AssertionError(f'{stem}: leaked root/device/handle/heap')
                    count+=1
                report['results'].append({'case':name,'architecture':arch,'optimization':opt,'comparisons':count,'exactProtocolTrace':True,'virtualTimeVerified':True,'stressGc':True,'cleanupVerified':True,'result':'pass'})
                print(f'PASS {stem}: {count} oracle/trace/virtual-time/GC comparisons',flush=True)
                if library:
                    import _ctypes
                    _ctypes.FreeLibrary(library._handle)
    report['comparisons']=sum(row['comparisons'] for row in report['results'])
    (out/'sensor-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(f"PASS {report['comparisons']} sensor model comparisons; no hardware",flush=True)


if __name__=='__main__': main()
