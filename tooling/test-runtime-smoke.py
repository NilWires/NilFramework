"""Execute the morning RuntimeSmoke C# app in .NET and Cortex-M33 models."""
import argparse,json,subprocess,sys,xml.etree.ElementTree as ET
from pathlib import Path
REPO=Path(__file__).resolve().parents[1];sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True);p.add_argument('--llvm-bin',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
out.mkdir(parents=True,exist_ok=True)
def run(command,name):
 x=subprocess.run(list(map(str,command)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True);(out/name).write_text(x.stdout,encoding='utf-8')
 if x.returncode:raise RuntimeError(x.stdout[-3000:])
source=REPO/'samples/RuntimeSmoke/Program.cs';(out/'Oracle.cs').write_text('System.Console.WriteLine(NilFramework.Samples.RuntimeSmoke.Program.Main());',encoding='utf-8')
project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','OutputType':'Exe','EnableDefaultCompileItems':'false','DebugType':'portable','Optimize':'false','Nullable':'enable'}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(project,'ItemGroup')
for path in [source,out/'Oracle.cs']:ET.SubElement(items,'Compile',Include=str(path))
ET.ElementTree(project).write(out/'Oracle.csproj');run([a.dotnet,'build',out/'Oracle.csproj','-c','Debug','--nologo'],'oracle-build.log');run([a.dotnet,out/'bin/Debug/net10.0/Oracle.dll'],'oracle.log');assert (out/'oracle.log').read_text().strip()=='255'
run([a.dotnet,'build',REPO/'samples/RuntimeSmoke','-c','Debug','--nologo'],'sample-build.log');run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],'compiler.log')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';ir=out/'RuntimeSmoke.ll'
run([a.dotnet,compiler,REPO/'samples/RuntimeSmoke/bin/Debug/net10.0/RuntimeSmoke.dll','NilFramework.Samples.RuntimeSmoke.Program.Main',ir,'--objects=arm32'],'aot.log')
harness=(REPO/'tests/debugger/model_start.c').read_text().replace('HaContext *,int32_t,int32_t','HaContext *').replace('ha_entry(&context,7,5)','ha_entry(&context)').replace('context.stress_gc=1','context.stress_gc=mode')
harness=harness.replace('static HaContext context;','''static HaContext context;
static int mode;
void model_stress(int value) { mode=value; }
int model_finish(void) { if(context.roots || context.value_roots || context.eh_frames || ha_exception_pending(&context)) return -1; context.statics=NULL; if(ha_collect(&context)!=HA_OK) return -2; HaHeapStats s; ha_heap_stats(&context,&s); return (int)(s.objects-s.literal_objects); }''')
harness += """
int model_repeat(int count) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK) return -1;
    context.stress_gc=mode; size_t steady=0;
    for(int i=0;i<count;i++) {
        if(ha_entry(&context)!=255 || ha_exception_pending(&context) || context.roots || context.value_roots || context.eh_frames || context.handles) return -2;
        if(ha_collect(&context)!=HA_OK) return -3;
        HaHeapStats s; ha_heap_stats(&context,&s); size_t live=s.objects-s.literal_objects;
        if(i==0) steady=live; else if(live!=steady) return -4;
    }
    return 255;
}
"""
(out/'start.c').write_text(harness,encoding='utf-8');results=[]
libgcc=Path.home()/'.pico-sdk/toolchain/14_2_Rel1/lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'
for opt in ['0','2']:
 objects=[]
 for source_file in [ir,out/'start.c',REPO/'platforms/rp2354/smoke/probe.c']+[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','memory','arm_memory']]:
  obj=out/(source_file.stem+'-'+opt+'.o');objects.append(obj)
  run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-O'+opt,'-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I',REPO/'runtime/include','-Wno-override-module','-c',source_file,'-o',obj],source_file.stem+'-'+opt+'.log')
 elf=link(a.llvm_bin,out,'RuntimeSmoke-'+opt,'debug_start',[*objects,libgcc]);machine=ArmMachine(a.llvm_bin,elf);minimum=[0x20082000]
 machine.cpu.hook_add(UC_HOOK_CODE,lambda cpu,address,size,data:minimum.__setitem__(0,min(minimum[0],cpu.reg_read(UC_ARM_REG_SP))))
 for stress in [0,1]:
  machine.call('model_stress',stress)
  for iteration in range(10):assert machine.call('debug_start')==255;assert machine.call('model_finish')==0
  assert machine.call('model_repeat',200)==255; assert machine.call('model_finish')==0
  results.append({'persistentContextExecutions':200,'optimization':opt,'stressGc':bool(stress),'executions':10,'peakModelStackBytes':0x20082000-minimum[0],'result':'pass'})
  assert results[-1]['peakModelStackBytes']<8192
 # Execute the actual firmware probe, including GC reclamation and context reuse.
 for iteration in range(20):
  assert machine.call('nilframework_smoke_step')==1, f'firmware GC probe O{opt} iteration {iteration}'
 assert 0x20082000-minimum[0]<8192
print('PASS RuntimeSmoke: .NET=255; 840 entry executions + 40 firmware GC probes (80 entries); Thumb O0/O2, normal/stress GC; model stack <8KiB')
(out/'runtime-smoke-report.json').write_text(json.dumps({'hardwareValidated':False,'dotnetExpected':255,'modelExecutions':920,'freshContextExecutions':40,'persistentContextExecutions':800,'firmwareProbeSteps':40,'results':results,'stackScope':'Managed entry + actual firmware GC probe + model harness; excludes physical startup and USB/native stdio'},indent=2),encoding='utf-8')
