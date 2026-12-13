"""Relink the tested H723 BSP with an invalid DMA window and require refusal."""
import argparse,json,subprocess,sys
from pathlib import Path
from peripheral_boards import ROOT
from interop_models import run
sys.path.insert(0,str(ROOT/'tests'))
from arm_machine import ArmMachine
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','model-directory','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args();out=a.output.resolve();source=a.model_directory.resolve()
if out.exists() or out.is_relative_to(ROOT):p.error('Use new external output')
out.mkdir(parents=True)
probe=out/'probe.c';probe.write_text('''#include "nilframework_port.h"
extern int hex_board_init(void),hex_board_deinit(void);
int reject_dma_window(void){
 if(hex_board_init())return 1;int h=hex_spi_open(1,4,1000000,0,0,8,0,0);if(h<0)return 2;
 uint8_t tx[4]={1,2,3,4},rx[4];int ticket=hex_port_spi_start(h,tx,0,4,rx,0,4,2,8);
 if(ticket!=HX_UNSUPPORTED)return 3;if(hex_spi_close(h) || hex_board_deinit())return 4;return 0;
}
''',encoding='utf-8')
ld=out/'invalid-window.ld';text=(source/'model.ld').read_text(encoding='utf-8');text=text.replace('__hex_dma_end = 0x20050000','__hex_dma_end = 0x20000001');assert text!=(source/'model.ld').read_text(encoding='utf-8');ld.write_text(text,encoding='utf-8')
gcc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe';obj=out/'probe.o';flags=['-mcpu=cortex-m7','-mthumb','-mfloat-abi=soft']
run([gcc,*flags,'-std=c11','-O2','-ffreestanding','-DNILFRAMEWORK_STM32=1','-I'+str(ROOT/'framework/native'),'-c',probe,'-o',obj],out/'compile.log')
objects=[source/'managed.o',*sorted(source.glob('[0-9]*.o')),obj];elf=out/'reject.elf'
run([gcc,*flags,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,-e,reject_dma_window','-T',ld,*objects,'-Wl,--start-group','-lc','-lm','-lgcc','-lnosys','-Wl,--end-group','-o',elf],out/'link.log')
m=ArmMachine(a.llvm_bin,elf)
for base,size in [(0x40000000,0x30000),(0x48000000,0x10000),(0x50000000,0x10000),(0x58000000,0x30000),(0xe0000000,0x100000)]:m.cpu.mem_map(base,size)
assert m.call('reject_dma_window')==0
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'productionObjectsReused':True,'invalidDmaWindowRefused':True},indent=2)+'\n',encoding='utf-8');print('PASS H723 refuses DMA outside its linker-owned SRAM window')
