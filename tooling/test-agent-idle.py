"""Check production agent idle lookup cost on an ARM CPU model, no hardware."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'tests'))
from arm_machine import ArmMachine,link

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True)
p.add_argument('--llvm-bin',type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(ROOT):p.error('Outputs must stay outside checkout')
out.mkdir(parents=True,exist_ok=True)
objects=[]
for i,source in enumerate([ROOT/'tests/debugger/agent_idle.c',ROOT/'runtime/src/memory.c',ROOT/'runtime/src/arm_memory.c']):
    obj=out/(str(i)+'.o');objects.append(obj)
    subprocess.run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-O2',
                    '-ffreestanding','-fno-builtin','-ffunction-sections','-fdata-sections',
                    '-I'+str(ROOT/'debugger/agent'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include'),
                    '-c',source,'-o',obj],check=True)
elf=link(a.llvm_bin,out,'Idle','check_idle',objects,gc_sections=True)
machine=ArmMachine(a.llvm_bin,elf)
reads=[machine.call('check_idle',i) for i in range(4)]
report={'result':'pass' if reads[0]==0 and all(n>0 for n in reads[1:]) else 'fail',
        'tableReads':dict(zip(['idle','breakpoint','step','incomingPacket'],reads)),
        'hardwareValidated':False}
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n')
print(json.dumps(report));raise SystemExit(0 if report['result']=='pass' else 1)
