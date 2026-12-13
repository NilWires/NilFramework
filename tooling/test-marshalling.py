"""UTF-8/struct marshalling in real AOT code on Cortex-M33 and x64, no hardware."""
import argparse,ctypes,json,subprocess,sys,xml.etree.ElementTree as ET
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--dotnet',required=True);p.add_argument('--native-compiler',choices=['clang','gcc'],default='clang');a=p.parse_args()
    out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    def run(command,log):
        x=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (out/log).write_text(x.stdout,encoding='utf-8')
        if x.returncode:raise RuntimeError(log+': '+x.stdout[-4000:])
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],'compiler.log')
    run([a.dotnet,'build',REPO/'samples/MarshalInterop/MarshalInterop.csproj','-c','Debug','--nologo',
         '-p:BaseOutputPath='+str(out/'managed/bin')+'/', '-p:BaseIntermediateOutputPath='+str(out/'managed/obj')+'/'],'managed.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
    (out/'ntdll.def').write_text('LIBRARY ntdll.dll\nEXPORTS\n__chkstk\n',encoding='ascii')
    run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',out/'ntdll.def','-l',out/'ntdll.lib'],'stack-probe.log')
    runtime=[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','memory','arm_memory']]
    for arch in ['arm','host']:
        for opt in ['0','2']:
            folder=out/(arch+'-O'+opt);folder.mkdir(exist_ok=True);ir=folder/'MarshalInterop.ll'
            command=[a.dotnet,compiler,out/'managed/bin/Debug/net10.0/MarshalInterop.dll','NilFramework.Samples.MarshalInterop.Program.Main',ir,'--objects='+('arm32' if arch=='arm' else 'host64')]
            if opt=='2':command+=['--optimize']
            run(command,arch+'-'+opt+'-aot.log');objects=[]
            for i,source in enumerate([ir,*runtime,REPO/'samples/MarshalInterop/native.c',REPO/'tests/interop/marshal_start.c']):
                obj=folder/(str(i)+'.o');objects.append(obj)
                target=['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16'] if arch=='arm' else ['--target=x86_64-pc-windows-msvc']
                flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-I'+str(REPO/'runtime/include'),'-I'+str(folder)]
                cc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe' if a.native_compiler=='gcc' and arch=='arm' and source.suffix=='.c' else a.llvm_bin/'clang.exe'
                if cc.name=='arm-none-eabi-gcc.exe':target=target[1:]
                run([cc,*target,'-O'+opt,'-g','-ffunction-sections','-fdata-sections',*flags,'-c',source,'-o',obj],arch+'-'+opt+'-'+str(i)+'.log')
            if arch=='arm':
                elf=link(a.llvm_bin,folder,'MarshalInterop','run_marshalling',[*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'])
                machine=ArmMachine(a.llvm_bin,elf);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
                values=[machine.call('run_marshalling') for _ in range(3)]
            else:
                dll=folder/'MarshalInterop.dll';run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/opt:ref','/export:run_marshalling','/out:'+str(dll),*objects,out/'ntdll.lib'],arch+'-'+opt+'-link.log')
                library=ctypes.CDLL(str(dll));values=[library.run_marshalling() for _ in range(3)]
            diagnostic=int.from_bytes(machine.cpu.mem_read(machine.symbols['hex_marshal_contract_line'],4),'little') if arch=='arm' else None
            assert values==[0,0,0],(arch,opt,values,diagnostic)
            checks.append(arch+' O'+opt+': UTF-8/null/NUL/emoji, nested structs/all numeric field widths, ref/out, callbacks, named exports, GC, exception/filter and transactional copyback')
            print('PASS '+checks[-1],flush=True)
    negative=out/'rejected';negative.mkdir(exist_ok=True)
    project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
    for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','Nullable':'enable'}.items():ET.SubElement(props,k).text=v
    items=ET.SubElement(project,'ItemGroup')
    for f in [REPO/'framework/interop/NativeCallback.cs',REPO/'framework/interop/NativeMarshalling.cs',negative/'Bad.cs']:ET.SubElement(items,'Compile',Include=str(f))
    ET.ElementTree(project).write(negative/'Bad.csproj')
    prefix='using System;using System.Runtime.InteropServices;using NilFramework.Interop; '
    def imported(struct,parameter,expression,attrs='[NativeMarshalling]',decorator=''):
        return struct+' public static class BadCase { '+attrs+' [DllImport("nilframework",EntryPoint="hex_bad",CallingConvention=CallingConvention.Cdecl)] static extern int Import('+decorator+parameter+' x); public static int Entry()=>Import('+expression+'); }'
    cases={
        'unannotated-string':imported('','string','"x"',''),
        'packed-struct':imported('[StructLayout(LayoutKind.Sequential,Pack=1)] public struct Data {public int X;}','Data','new Data()'),
        'explicit-struct':imported('[StructLayout(LayoutKind.Explicit)] public struct Data {[FieldOffset(0)]public int X;}','Data','new Data()'),
        'sized-struct':imported('[StructLayout(LayoutKind.Sequential,Size=32)] public struct Data {public int X;}','Data','new Data()'),
        'object-field':imported('public struct Data {public object? X;}','Data','new Data()'),
        'array-field':imported('public struct Data {public int[]? X;}','Data','new Data()'),
        'generic-struct':imported('public struct Data<T> {public T X;}','Data<int>','new Data<int>()'),
        'marshalas-field':imported('public struct Data {[MarshalAs(UnmanagedType.LPStr)]public string X;}','Data','new Data()'),
        'marshalas-argument':imported('','string','"x"',decorator='[MarshalAs(UnmanagedType.LPStr)] '),
        'field-budget':imported('public struct Data {'+''.join('public int X'+str(i)+';' for i in range(33))+'}','Data','new Data()'),
        'size-budget':imported('public struct Leaf {'+''.join('public long X'+str(i)+';' for i in range(16))+'} public struct Data {'+''.join('public Leaf X'+str(i)+';' for i in range(9))+'}','Data','new Data()'),
        'callback-byref':'public delegate string Bad(ref int x);public static class BadCase {static string Handler(ref int x)=>"x";public static int Entry(){NativeCallback.RegisterMarshalled<Bad>(new Bad(Handler));return 0;}}',
        'callback-class':'public class Data {public int X;}public delegate Data Bad(Data x);public static class BadCase {static Data Handler(Data x)=>x;public static int Entry(){NativeCallback.RegisterMarshalled<Bad>(new Bad(Handler));return 0;}}',
        'managed-marker':'public static class BadCase {[NativeMarshalling]static int Method()=>1;public static int Entry()=>Method();}',
        'callback-marshalas':'public delegate string Bad([MarshalAs(UnmanagedType.LPStr)] string x);public static class BadCase {static string Handler(string x)=>x;public static int Entry(){NativeCallback.RegisterMarshalled<Bad>(new Bad(Handler));return 0;}}',
        'export-byref':'public static class BadCase {[NativeExport("hex_bad")]static void Export(ref int x){}public static int Entry()=>0;}',
        'export-instance':'public class BadCase {[NativeExport("hex_bad")]int Export(int x)=>x;public static int Entry()=>0;}',
        'export-reserved':'public static class BadCase {[NativeExport("ha_bad")]static int Export()=>0;public static int Entry()=>0;}',
        'export-duplicate':'public static class BadCase {[NativeExport("hex_bad")]static int A()=>0;[NativeExport("hex_bad")]static int B()=>0;public static int Entry()=>0;}',
        'export-marshalas':'public static class BadCase {[NativeExport("hex_bad")][return:MarshalAs(UnmanagedType.LPStr)]static string Export()=>"x";public static int Entry()=>0;}',
        'export-import-collision':'public static class BadCase {[NativeExport("hex_bad")]static int Export()=>0;[DllImport("nilframework",EntryPoint="hex_bad",CallingConvention=CallingConvention.Cdecl)]static extern int Import();public static int Entry()=>Import();}',
        'conflicting-signatures':'public struct Data {public int X;}public static class BadCase {[NativeMarshalling,DllImport("nilframework",EntryPoint="hex_bad",CallingConvention=CallingConvention.Cdecl)]static extern string A(string x);[NativeMarshalling,DllImport("nilframework",EntryPoint="hex_bad",CallingConvention=CallingConvention.Cdecl)]static extern Data B(Data x);public static int Entry(){A("x");B(new Data());return 0;}}'
    }
    rejected=[]
    for name,body in cases.items():
        (negative/'Bad.cs').write_text(prefix+body)
        run([a.dotnet,'build',negative/'Bad.csproj','-c','Release','--nologo'],'negative-'+name+'-build.log')
        ir=negative/(name+'.ll')
        x=subprocess.run(list(map(str,[a.dotnet,compiler,negative/'bin/Release/net10.0/Bad.dll','BadCase.Entry',ir,'--objects=arm32'])),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        (negative/(name+'.log')).write_text(x.stdout)
        assert x.returncode!=0 and 'HA0001' in x.stdout and not ir.exists() and not ir.with_suffix('.interop.h').exists(),(name,x.stdout)
        rejected.append(name)
    checks.append('encoding/capacity/ownership/ABI rejection, callback rollback/recovery, ref alias rejection and no remaining roots/handles/objects')
    checks.append('unsupported signatures rejected before IR/header output: '+', '.join(rejected))
    report={'result':'pass','hardwareValidated':False,'nativeArmCompiler':a.native_compiler,'runtimeAbi':5,'callbackAbi':2,'marshalAbi':1,'scratchBytes':2048,'checks':checks}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
