"""Profile RP2354 DevicesDemo target object with real adapters and Pico SDK doubles."""
import argparse,json,subprocess,sys
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ('build','output','llvm-bin'):p.add_argument('--'+n,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];sys.path.insert(0,str(repo/'tests'))
from arm_machine import ArmMachine,link
from target_memory import profile
out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
def run(cmd):
 r=subprocess.run(list(map(str,cmd)),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr;return r
size=json.loads((a.build/'build-report.json').read_text());arena=size['managedArenaBytesAlreadyInStaticRam']
bridge=(repo/'tests/pico_devices/demo_bridge.c').read_text().replace('pico_test_mask(0xa5)','pico_test_mask(0)')
bridge+='''
extern unsigned model_arena_bytes;
HaContext *port_test_boot(void){return demo_test_boot(0);}
int port_test_finish(void){return demo_test_finish();}
void model_arena_limit(unsigned n){model_arena_bytes=n;}
void model_stress(unsigned s){hex_demo_context.stress_gc=s;}
'''
(out/'bridge.c').write_text(bridge,encoding='utf-8')
prof=(repo/'platforms/rp2354/demo/profile.c').read_text().replace('sizeof(hex_demo_arena)','model_arena_bytes')
prof='unsigned model_arena_bytes='+str(arena)+';\n'+prof
(out/'profile.c').write_text(prof,encoding='utf-8')
heap=(repo/'runtime/src/heap.c').read_text()+'''\nconst unsigned model_memory_layout[]={offsetof(HaContext,first),offsetof(HaContext,allocations),offsetof(HaBlock,capacity),offsetof(HaBlock,next),offsetof(HaBlock,flags),(sizeof(HaBlock)+alignof(max_align_t)-1)&~(alignof(max_align_t)-1)};\n'''
(out/'heap.c').write_text(heap,encoding='utf-8')
sources=[repo/p for p in ('platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/adapter_tests.c','tests/pico_devices/dma_model.c')]+[repo/('runtime/src/'+s+'.c') for s in ('strings','exceptions','handles','statics','unwind','delegates','arm_memory','memory')]+[out/'heap.c',out/'profile.c',out/'bridge.c']
objects=[a.build/'DevicesDemo.o']
for j,source in enumerate(sources):
 obj=out/(str(j)+'.o');run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-std=c11','-Os','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-fsanitize=undefined','-fsanitize-trap=undefined','-DNUM_BANK0_GPIOS=48','-DHEX_DEMO_HEAP_BYTES='+str(arena),*sum((['-I',str(x)] for x in (repo/'tests/pico_devices',repo/'tests/pico_devices/sdk',repo/'platforms/rp2354/devices/include',repo/'platforms/rp2354/demo',repo/'framework/native',repo/'runtime/include',repo/'runtime/src')),[]),'-c',source,'-o',obj]);objects.append(obj)
elf=link(a.llvm_bin,out,'pico-memory','ha_entry',objects)
result=profile(lambda:ArmMachine(a.llvm_bin,elf),'rp2354',arena)
(out/'report.json').write_text(json.dumps({'hardwareValidated':False,'fullSdkBooted':False,'actualFirmwareAotObject':True,'spiFixture':'echo, XOR mask 0 to match STM/ESP fixtures','profile':result},indent=2)+'\n',encoding='utf-8')
print('RP2354 profiling complete',flush=True)
