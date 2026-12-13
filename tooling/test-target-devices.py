"""Execute target AOT objects with real adapter sources and SDK models, not MMIO."""
import argparse,json,subprocess,sys,struct
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for name in ('build','output','llvm-bin','riscv-gcc'):p.add_argument('--'+name,type=Path,required=True)
p.add_argument("--profile-memory",action="store_true")
p.add_argument("--target",choices=["all","esp32","stm32"],default="all")
a=p.parse_args();repo=Path(__file__).resolve().parents[1];sys.path.insert(0,str(repo/'tests'))
from arm_machine import ArmMachine,link,LINKER_SCRIPT
from unicorn import Uc,UC_ARCH_RISCV,UC_MODE_RISCV32
from unicorn.riscv_const import UC_RISCV_REG_SP,UC_RISCV_REG_RA,UC_RISCV_REG_A0,UC_RISCV_REG_A1,UC_RISCV_REG_PC
out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
def run(cmd):
 r=subprocess.run(list(map(str,cmd)),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr;return r.stdout
class RiscvMachine:
 def __init__(self,elf):
  self.cpu=Uc(UC_ARCH_RISCV,UC_MODE_RISCV32);self.cpu.mem_map(0x10000,0x80000);self.cpu.mem_map(0x20000000,0x82000)
  b=elf.read_bytes();off=struct.unpack_from('<I',b,28)[0];size,n=struct.unpack_from('<HH',b,42)
  for j in range(n):
   kind,o,addr,_,fs,ms,_,_=struct.unpack_from('<8I',b,off+j*size)
   if kind==1 and fs:self.cpu.mem_write(addr,b[o:o+fs])
  self.symbols={s.split()[-1]:int(s.split()[0],16) for s in run([a.llvm_bin/'llvm-nm.exe','--defined-only',elf]).splitlines() if len(s.split())==3}
 def call(self,name,*args):
  self.cpu.reg_write(UC_RISCV_REG_SP,0x20082000);self.cpu.reg_write(UC_RISCV_REG_RA,0x80000)
  for reg,v in zip((UC_RISCV_REG_A0,UC_RISCV_REG_A1),args):self.cpu.reg_write(reg,v)
  self.cpu.emu_start(self.symbols[name],0x80000,count=50000000);assert self.cpu.reg_read(UC_RISCV_REG_PC)==0x80000
  return self.cpu.reg_read(UC_RISCV_REG_A0)
results=[];memory_results=[]
for target in (('stm32','esp32') if a.target=='all' else [a.target]):
 folder=out/target;folder.mkdir(exist_ok=True);sdk=folder/'sdk';sdk.mkdir(exist_ok=True);(sdk/'driver').mkdir(exist_ok=True);(sdk/'freertos').mkdir(exist_ok=True)
 for h in ('driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','stm32f4xx_hal.h','freertos/task.h','freertos/FreeRTOS.h'):(sdk/h).write_text('#include "sdk_model.h"\n',encoding='utf-8')
 info=json.loads((a.build/target/'size.json').read_text());arena=info['managedArenaBytesIncluded']
 bridge=(repo/'tests/ports/managed_bridge.c').read_text().replace('.timeout_ms = 10','.timeout_ms = 1000').replace('arena[16384]','arena['+str(arena)+']')
 if target=='stm32':bridge=bridge.replace('.sck = 4','.sck = 5').replace('.mosi = 5','.mosi = 7').replace('.sda = 8, .scl = 9','.sda = 24, .scl = 25')
 if target=='esp32':
  c6=info['target']=='ESP32-C6';bridge=bridge.replace('.pin_count = 32','.pin_count = '+('31' if c6 else '22')).replace('.allowed = {UINT32_MAX}', '.allowed = {'+('0x003000fc' if c6 else '0x000007fc')+'}')
  if c6:bridge=bridge.replace('.sda = 8, .scl = 9','.sda = 20, .scl = 21')
 bridge+='\nunsigned model_peak; void hex_demo_checkpoint(int phase){(void)phase;HaHeapStats s;ha_heap_stats(&context,&s);unsigned used=s.arena_bytes-s.free_payload_bytes;if(used>model_peak)model_peak=used;} void hex_demo_service(void){model_step();} unsigned model_heap_peak(void){return model_peak;}\n'
 bridge+='\nunsigned model_arena_bytes='+str(arena)+';void model_arena_limit(unsigned n){model_arena_bytes=n;}\n'
 bridge=bridge.replace('arena, sizeof(arena)', 'arena, model_arena_bytes')
 bridge='extern unsigned model_arena_bytes;\n'+bridge
 bridge+='\nvoid model_stress(unsigned s){context.stress_gc=s;model_peak=0;}\n'
 (folder/'bridge.c').write_text(bridge,encoding='utf-8')
 flags=['--target=arm-none-eabi','-mcpu=cortex-m4','-mthumb','-mfloat-abi=soft'] if target=='stm32' else ['--target=riscv32-unknown-elf','-march=rv32imc_zicsr_zifencei','-mabi=ilp32']
 heap_source=folder/'heap_probe.c';heap_source.write_text((repo/'runtime/src/heap.c').read_text()+'\nconst unsigned model_memory_layout[]={offsetof(HaContext,first),offsetof(HaContext,allocations),offsetof(HaBlock,capacity),offsetof(HaBlock,next),offsetof(HaBlock,flags), (sizeof(HaBlock)+alignof(max_align_t)-1)&~(alignof(max_align_t)-1)};\n',encoding='utf-8')
 sources=[repo/'framework/native/port_devices.c',repo/'framework/native/port_async_managed.c',repo/f'platforms/{target}/devices.c',repo/'tests/ports/sdk_model.c',folder/'bridge.c',*[repo/('runtime/src/'+s+'.c') for s in ('heap','strings','exceptions','handles','statics','unwind','delegates','arm_memory','memory')]];objects=[a.build/target/'Demo.o']
 sources=[heap_source if s==repo/'runtime/src/heap.c' else s for s in sources]
 for j,source in enumerate(sources):
  obj=folder/(str(j)+'.o');run([a.llvm_bin/'clang.exe',*flags,'-Os','-ffreestanding','-fno-builtin','-DNILFRAMEWORK_'+('STM32' if target=='stm32' else 'ESP32')+'=1',*sum((['-I',str(p)] for p in (sdk,repo/'tests/ports',repo/'runtime/include',repo/'runtime/src',repo/'framework/native')),[]),'-c',source,'-o',obj]);objects.append(obj)
 if target=='stm32':
  elf=link(a.llvm_bin,folder,'demo','ha_entry',objects);factory=lambda:ArmMachine(a.llvm_bin,elf);machine=factory()
 else:
  (folder/'target.ld').write_text(LINKER_SCRIPT)
  lib=run([a.riscv_gcc,'-march=rv32imc_zicsr_zifencei','-mabi=ilp32','-print-libgcc-file-name']).strip();elf=folder/'demo.elf';run([a.llvm_bin/'ld.lld.exe','-T',folder/'target.ld','-o',elf,*objects,lib]);factory=lambda:RiscvMachine(elf);machine=factory()
 if a.profile_memory:
  from target_memory import profile
  memory_results.append(profile(factory,target,arena));continue
 for stress in (0,1):
  for iteration in (0,1,127,255):
   context=machine.call('port_test_boot');assert context
   machine.call('model_stress',stress)
   value=machine.call('ha_entry',context,iteration);expected=(iteration&1)+sum((j+iteration)&255 for j in range(160))+sum(range(64,144))+sum(range(64,68));assert value==expected,(target,iteration,value,expected)
   assert machine.call('port_test_finish')==0
   results.append({'target':target,'iteration':iteration,'checksum':value,'heapUnavailablePeakBytes':machine.call('model_heap_peak'),'stressGc':bool(stress),'arenaBytes':arena});print('PASS target code',target,iteration,value,flush=True)
(out/'report.json').write_text(json.dumps({'hardwareValidated':False,'sdkModels':True,'actualTargetAotObjects':True,'results':results,'memoryProfiles':memory_results},indent=2)+'\n',encoding='utf-8')
