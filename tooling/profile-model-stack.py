"""Passive instruction-level stack observation in a freestanding CPU model."""
import argparse,json,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tests'))
from arm_machine import ArmMachine
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_C1_C0_2
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--image',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--entry',default='hex_app_run_once');p.add_argument('--expected',type=int,default=255);a=p.parse_args()
    machine=ArmMachine(a.llvm_bin,a.image);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);data=[0x20082000,0]
    def sample(cpu,address,size,state):data[0]=min(data[0],cpu.reg_read(UC_ARM_REG_SP));data[1]+=1
    machine.cpu.hook_add(UC_HOOK_CODE,sample);value=machine.call(a.entry)
    assert value==a.expected,value
    if 'hex_app_status' in machine.symbols:assert not int.from_bytes(machine.cpu.mem_read(machine.symbols['hex_app_status'],4),'little')
    report={'result':'pass','hardwareValidated':False,'image':str(a.image.resolve()),'observedPeakStackBytes':0x20082000-data[0],'instructions':data[1],'runtimeModifiedForProfiling':False,'notWorstCase':True}
    a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
