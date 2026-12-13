"""Persistent-context system sample: passive heap/SP observations, no runtime edits."""
import argparse,json,struct,sys,time
from pathlib import Path
from interop_models import REPO,RUNTIME,run
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from target_memory import heap,word,MAIN_TOP
from unicorn import UC_HOOK_CODE,UC_HOOK_MEM_WRITE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','build','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--iterations',type=int,default=100);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
build=json.loads((a.build/'build-report.json').read_text());assert build['result']=='pass' and build['target']=='model-arm'
ir=a.build/'SystemCompletion.ll';assert ir.is_file()
# Export the existing private layout for host-side observation only. The
# allocator/collector bodies and all target execution paths remain unchanged.
source=(REPO/'runtime/src/heap.c').read_text()
(out/'heap_layout.c').write_text(source+'\nconst unsigned model_memory_layout[]={offsetof(HaContext,first),offsetof(HaContext,allocations),offsetof(HaBlock,capacity),offsetof(HaBlock,next),offsetof(HaBlock,flags),(sizeof(HaBlock)+alignof(max_align_t)-1)&~(alignof(max_align_t)-1)};\n')
sources=[ir,*[out/'heap_layout.c' if s.name=='heap.c' else s for s in RUNTIME],REPO/'samples/SystemCompletion/model.c',REPO/'tests/resources/system_soak.c'];objects=[]
for i,s in enumerate(sources):
 obj=out/(str(i)+'.o');objects.append(obj);flags=['-Wno-override-module'] if s.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'runtime/src')]
 run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O2',*flags,'-c',s,'-o',obj],out/(str(i)+'.log'))
elf=link(a.llvm_bin,out,'SystemResources','system_step',[*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'])
def machine():
 m=ArmMachine(a.llvm_bin,elf);m.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);return m
rows=[]
for stress in [0,1]:
 m=machine();c=m.call('system_boot',65536,stress);assert c
 layout=struct.unpack('<6I',m.cpu.mem_read(m.symbols['model_memory_layout'],24));peaks=heap(m.cpu,c,layout);low=[MAIN_TOP];observed=[0]
 def allocation(cpu,access,address,size,value,user):
  observed[0]+=1;current=heap(cpu,c,layout)
  for k in peaks:peaks[k]=max(peaks[k],current[k])
 def stack(cpu,pc,size,user):low[0]=min(low[0],cpu.reg_read(UC_ARM_REG_SP))
 h=m.cpu.hook_add(UC_HOOK_MEM_WRITE,allocation,begin=c+layout[1],end=c+layout[1]+3)
 sh=m.cpu.hook_add(UC_HOOK_CODE,stack);begin=time.monotonic()
 for i in range(a.iterations):
  assert m.call('system_step')==0,(stress,i)
  if i==2:m.cpu.hook_del(sh);sh=None
  if i and i%25==0:print('PASS persistent system',stress,i,'entries',flush=True)
 if sh:m.cpu.hook_del(sh)
 m.cpu.hook_del(h);assert observed[0]==word(m.cpu,c+layout[1]),'Missed allocator events'
 steady=heap(m.cpu,c,layout);assert m.call('system_finish')==0
 rows.append({'stressGc':bool(stress),'iterations':a.iterations,'allocationEventsObserved':observed[0],'peakHeap':peaks,'steadyHeap':steady,'observedPeakStackBytes':MAIN_TOP-low[0],'stackObservedEntries':min(3,a.iterations),'seconds':time.monotonic()-begin})
# Verify practical smaller reservations, not an unsubstantiated mathematical minimum.
probes=[]
for arena in [4096,8192,16384]:
 for stress in [0,1]:
  m=machine();c=m.call('system_boot',arena,stress);status=99 if not c else 0
  for i in range(5):
   if not status:status=m.call('system_step')
  probes.append({'arenaBytes':arena,'stressGc':bool(stress),'fiveEntriesPassed':status==0})
  if not status:assert m.call('system_finish')==0
report={'result':'pass','hardwareValidated':False,'runtimeAbi':5,'runtimeBodiesModified':False,'workloads':rows,'arenaProbes':probes,'scope':'CPU model, public binary framework sample; excludes SDK/startup/USB/IRQ stack and RAM'}
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2),flush=True)
