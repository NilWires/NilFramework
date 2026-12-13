"""Execute valid code across the former in-code emulator return sentinel."""
import argparse,json,sys
from pathlib import Path
from interop_models import REPO,run
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine
from riscv_machine import RiscvMachine

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
script=out/'high.ld';script.write_text('SECTIONS { . = 0x7fffc; .text : { *(.text*) } }')
for arch,flags,source,machine_type in [
    ('arm',['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb'],'.syntax unified\n.thumb\n.text\n.global high_entry\n.type high_entry,%function\n.thumb_func\nhigh_entry:\n movs r0,#0\n adds r0,#1\n adds r0,#2\n bx lr\n',ArmMachine),
    ('riscv',['--target=riscv32-unknown-elf','-march=rv32imac'],'.option norvc\n.text\n.global high_entry\n.type high_entry,@function\nhigh_entry:\n li a0,1\n addi a0,a0,2\n ret\n',RiscvMachine),
]:
    asm=out/(arch+'.S');obj=out/(arch+'.o');elf=out/(arch+'.elf');asm.write_text(source)
    run([a.llvm_bin/'clang.exe',*flags,'-c',asm,'-o',obj],out/(arch+'-compile.log'))
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=high_entry',obj,'-o',elf],out/(arch+'-link.log'))
    machine=machine_type(a.llvm_bin,elf)
    values=[machine.call('high_entry') for _ in range(3)]
    assert values==[3,3,3],(arch,values)
    checks.append({'architecture':arch,'values':values,'result':'pass'})
    if arch=='arm':
        from unicorn.arm_const import UC_ARM_REG_SP
        limited=ArmMachine(a.llvm_bin,elf,stack_top=0x20018000)
        limited.cpu.mem_unmap(0x20018000,0x6a000)
        assert limited.call('high_entry')==3
        assert limited.cpu.reg_read(UC_ARM_REG_SP)==0x20018000
        for invalid in [0x20000000,0x20018001,0x20082008,True,0x20018000+0.5]:
            try:ArmMachine(a.llvm_bin,elf,stack_top=invalid)
            except ValueError:pass
            else:raise AssertionError('Invalid stack accepted: '+str(invalid))
        checks.append({'case':'bounded ARM RAM/stack and invalid reservations','result':'pass'})

(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'checks':checks},indent=2)+'\n')
print('PASS ARM/RV32 execute through 0x80000 and return outside the ELF region')
