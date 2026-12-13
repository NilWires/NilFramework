"""Host-side observation only: no probe calls are inserted into runtime frames."""
import struct
from unicorn import UC_HOOK_CODE,UC_HOOK_MEM_WRITE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_LR
from unicorn.riscv_const import UC_RISCV_REG_SP,UC_RISCV_REG_RA

MAIN_TOP=0x20082000
WORKER_TOP=0x20070000
STACK_BYTES=16384
def word(cpu,address):return struct.unpack('<I',cpu.mem_read(address,4))[0]
def heap(cpu,context,layout):
 first,alloc,cap,nxt,flags,header=layout
 block=word(cpu,context+first);free=payload=blocks=0;seen=set()
 while block:
  assert block not in seen and len(seen)<2048,'Invalid heap block chain'
  seen.add(block);size=word(cpu,block+cap)
  if word(cpu,block+flags)&1:payload+=size
  else:free+=size
  blocks+=1;block=word(cpu,block+nxt)
 arena=word(cpu,context+8)
 assert payload+free+blocks*header==arena,'Heap layout/accounting mismatch'
 return {'payload':payload,'overhead':blocks*header,'unavailable':arena-free}

def execute(factory,target,arena,stress,iteration,observe=True):
 machine=factory();cpu=machine.cpu
 machine.call('model_arena_limit',arena)
 spreg=UC_ARM_REG_SP if target in ('stm32','rp2354') else UC_RISCV_REG_SP
 boot_low=[MAIN_TOP]
 for top in (MAIN_TOP,WORKER_TOP):cpu.mem_write(top-STACK_BYTES,b'\xa5'*STACK_BYTES)
 def boot_sp(uc,pc,size,user):boot_low[0]=min(boot_low[0],uc.reg_read(spreg))
 boot_hook=cpu.hook_add(UC_HOOK_CODE,boot_sp) if observe else None
 context=machine.call('port_test_boot')
 if boot_hook:cpu.hook_del(boot_hook)
 if not context:return {'passed':False,'reason':'context init'}
 machine.call('model_stress',stress)
 layout=struct.unpack('<6I',cpu.mem_read(machine.symbols['model_memory_layout'],24))
 spreg=UC_ARM_REG_SP if target in ('stm32','rp2354') else UC_RISCV_REG_SP
 rareg=UC_ARM_REG_LR if target in ('stm32','rp2354') else UC_RISCV_REG_RA
 state={'kind':'main','return':None,'saved':0,'allocationsObserved':0}
 low={'main':boot_low[0],'worker':WORKER_TOP};peaks=heap(cpu,context,layout)
 allocation_start=word(cpu,context+layout[1])
 peak_pc={'main':0,'worker':0}
 def code(uc,pc,size,user):
  if state['return']==pc:
   assert uc.reg_read(spreg)==WORKER_TOP,'Worker stack not restored'
   uc.reg_write(spreg,state['saved']);state['kind']='main';state['return']=None
  if target=='esp32' and pc==machine.symbols.get('i2c_worker'):
   assert state['return'] is None
   state['saved']=uc.reg_read(spreg);state['return']=uc.reg_read(rareg);state['kind']='worker';uc.reg_write(spreg,WORKER_TOP)
  kind=state['kind'];sp=uc.reg_read(spreg);top=MAIN_TOP if kind=='main' else WORKER_TOP
  assert top-STACK_BYTES<=sp<=top,('stack guard',target,kind,hex(sp))
  if sp<low[kind]:low[kind]=sp;peak_pc[kind]=pc
 def allocation(uc,access,address,size,value,user):
  state['allocationsObserved']+=1
  current=heap(uc,context,layout)
  for key in peaks:peaks[key]=max(peaks[key],current[key])
 hooks=[]
 if observe:
  hooks.append(cpu.hook_add(UC_HOOK_CODE,code))
  hooks.append(cpu.hook_add(UC_HOOK_MEM_WRITE,allocation,begin=context+layout[1],end=context+layout[1]+3))
 try:
  value=machine.call('ha_entry',context,iteration)
  expected=(iteration&1)+sum((j+iteration)&255 for j in range(160))+sum(range(64,144))+sum(range(64,68))
  finish=machine.call('port_test_finish')
  passed=value==expected and finish==0
 finally:
  for h in hooks:cpu.hook_del(h)
 row={'target':target,'arenaBytes':arena,'stressGc':bool(stress),'iteration':iteration,'passed':passed,'result':value,'finish':finish}
 if not passed:row['exceptionKind']=machine.call('ha_exception_kind',context)
 if observe:
  assert state['allocationsObserved']==word(cpu,context+layout[1])-allocation_start,'Missed allocation event'
  assert state['return'] is None,'Worker did not exit'
  row.update(heapPeak=peaks,allocationsObserved=state['allocationsObserved'],stack={})
  for kind,top in (('main',MAIN_TOP),('worker',WORKER_TOP)):
   memory=bytes(cpu.mem_read(top-STACK_BYTES,STACK_BYTES));first=next((j for j,b in enumerate(memory) if b!=0xa5),STACK_BYTES)
   row['stack'][kind]={'spPeakBytes':top-low[kind],'writtenWatermarkBytes':STACK_BYTES-first,'peakPc':hex(peak_pc[kind])}
 return row

def profile(factory,target,arena):
 rows=[]
 for stress in (0,1):
  for iteration in (0,1,127,255):
   row=execute(factory,target,arena,stress,iteration)
   assert row['passed'],row;rows.append(row)
   print('PROFILE',target,stress,iteration,row['heapPeak'],row['stack'],flush=True)
 # Respect the target allocator's alignment, rather than imposing host alignment.
 granularity=factory().call('ha_heap_alignment')
 assert granularity in (4,8,16)
 probes={}
 def passes(size):
  if size not in probes:probes[size]=all(execute(factory,target,size,s,i,False)['passed'] for s in (0,1) for i in (0,1,127,255))
  return probes[size]
 assert passes(arena)
 lo,hi=0,arena//granularity
 while hi-lo>1:
  mid=(lo+hi)//2
  if passes(mid*granularity):hi=mid
  else:lo=mid
 minimum=hi*granularity
 # Do not assume GC/fragmentation behavior is monotonic with arena size.
 for candidate in range(granularity,minimum,granularity):
  if passes(candidate):minimum=candidate;break
 assert passes(minimum) and (minimum==granularity or not passes(minimum-granularity))
 minimum_rows=[execute(factory,target,minimum,s,i) for s in (0,1) for i in (0,1,127,255)]
 assert all(r['passed'] for r in minimum_rows)
 adjacent=[execute(factory,target,minimum-granularity,s,i,False) for s in (0,1) for i in (0,1,127,255)]
 assert not all(r['passed'] for r in adjacent)
 return {'target':target,'vectors':rows,'minimumArenaVectors':minimum_rows,'adjacentFailureVectors':adjacent,'minimumPassingArenaBytes':minimum,'failingAdjacentArenaBytes':minimum-granularity,'arenaSearchGranularity':granularity,'arenaProbeResults':probes}
