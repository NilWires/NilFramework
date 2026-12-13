"""Observe SP at every instruction of an unmodified ARM model image."""
import argparse
import hashlib
import json
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'tests'))
from arm_machine import ArmMachine
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_C1_C0_2

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--elf',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True)
p.add_argument('--output',type=Path,required=True);p.add_argument('--entry',default='hex_app_run_once')
p.add_argument('--expected',type=int,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(ROOT) or out.exists():p.error('Choose a fresh external output directory')
out.mkdir(parents=True)
machine=ArmMachine(a.llvm_bin,a.elf);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
lowest=[machine.stack_top];instructions=[0]
def sample(cpu,address,size,data):
    lowest[0]=min(lowest[0],cpu.reg_read(UC_ARM_REG_SP));instructions[0]+=1
machine.cpu.hook_add(UC_HOOK_CODE,sample)
actual=machine.call(a.entry)
assert actual==(a.expected&0xffffffff),(actual,a.expected)
report={'result':'pass','hardwareValidated':False,'imageSha256':hashlib.sha256(a.elf.read_bytes()).hexdigest(),
    'entry':a.entry,'returnValue':actual,'observedPeakStackBytes':machine.stack_top-lowest[0],
    'instructions':instructions[0],'runtimeModifiedForProfiling':False,
    'scope':'Single CPU-model call; excludes physical interrupts, vendor SDK stacks and boot before entry'}
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report))
