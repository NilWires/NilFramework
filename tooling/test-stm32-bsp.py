"""Real HAL types + SDK spies: native BSP init/IRQ/resources/delay on an ARM CPU model."""
import argparse,json,subprocess,sys
from pathlib import Path
from board_profiles import REPO,generate,load
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
from unicorn import UC_HOOK_MEM_READ
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','vendor-root','cmsis-core','libc-include']:p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);folder=out/'board';generate('nucleo-g491re',folder)
entry=next(x for x in load(REPO/'tooling/stm32-family-lock.json')['families'] if x['family']=='G4')
hal=a.vendor_root/entry['hal']['directory'];device=a.vendor_root/entry['device']['directory']
for key,path in [('hal',hal),('device',device)]:assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==entry[key]['commit']
(folder/'stm32g4xx_hal_conf.h').write_bytes((hal/'Inc/stm32g4xx_hal_conf_template.h').read_bytes());checks=[]
for opt in ['0','2']:
 output=out/('O'+opt);output.mkdir(exist_ok=True);objects=[]
 for i,source in enumerate([folder/'board_config.c',REPO/'tests/stm32-bsp/sdk.c',REPO/'runtime/src/memory.c',REPO/'runtime/src/arm_memory.c']):
  obj=output/(str(i)+'.o');objects.append(obj);flags=['--target=arm-none-eabi','-mcpu=cortex-m4','-mthumb','-std=c11','-ffreestanding','-fno-builtin','-ffunction-sections','-fdata-sections','-Wall','-Wextra','-Werror','-O'+opt,'-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_G4=1','-DSTM32G491xx']
  flags+=['-I'+str(d) for d in [folder,a.libc_include,hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',device/'Include',REPO/'framework/native']]
  r=subprocess.run(list(map(str,[a.llvm_bin/'clang.exe',*flags,'-c',source,'-o',obj])),capture_output=True,text=True);(output/(str(i)+'.log')).write_text(r.stdout+r.stderr);assert not r.returncode,r.stderr
 elf=link(a.llvm_bin,output,'Bsp','test_routes',objects)
 for name in ['test_routes','test_clock_failure','test_dma_failure','test_already_owned','test_delay','test_long_delay']:
  m=ArmMachine(a.llvm_bin,elf);m.cpu.mem_map(0x40000000,0x30000);m.cpu.mem_map(0x48000000,0x10000);m.cpu.mem_map(0xe0000000,0x100000)
  counter=[0xfffffff0];reads=[0];step=16000000 if name=='test_long_delay' else 16
  def dwt(cpu,access,address,size,value,user):
   reads[0]+=1;counter[0]=(counter[0]+step)&0xffffffff;cpu.mem_write(address,counter[0].to_bytes(4,'little'));cpu.mem_write(m.symbols['model_dwt_reads'],reads[0].to_bytes(4,'little'))
  m.cpu.hook_add(UC_HOOK_MEM_READ,dwt,begin=0xe0001004,end=0xe0001007)
  result=m.call(name);assert result==0,(opt,name,result)
  checks.append({'case':name,'optimization':opt,'result':'pass','syntheticCounterReads':reads[0]});print('PASS native BSP',opt,name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'realHalTypes':True,'vendorHalBodiesExecuted':False,'mmio':'mapped register sinks and synthetic DWT counter, not a peripheral emulator','checks':checks},indent=2)+'\n')
