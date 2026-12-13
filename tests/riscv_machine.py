"""Bounded freestanding RV32 CPU harness. No peripherals or hardware ports."""
import struct,subprocess
from unicorn import Uc,UC_ARCH_RISCV,UC_MODE_RISCV32
from unicorn.riscv_const import UC_RISCV_REG_SP,UC_RISCV_REG_RA,UC_RISCV_REG_A0,UC_RISCV_REG_A1,UC_RISCV_REG_A2,UC_RISCV_REG_A3,UC_RISCV_REG_PC
class RiscvMachine:
    return_address=0x10000000
    def __init__(self,tools,elf,flash_bytes=0x80000):
        if type(flash_bytes) is not int or not 0x1000<=flash_bytes<=0x1000000 or flash_bytes%0x1000:
            raise ValueError('Model flash must be page aligned, 4 KiB through 16 MiB')
        self.cpu=Uc(UC_ARCH_RISCV,UC_MODE_RISCV32);self.cpu.mem_map(0x10000,flash_bytes);self.cpu.mem_map(0x20000000,0x82000)
        self.cpu.mem_map(self.return_address,0x1000)
        self.instruction_limit=500_000_000
        b=elf.read_bytes();off=struct.unpack_from('<I',b,28)[0];size,n=struct.unpack_from('<HH',b,42)
        for j in range(n):
            kind,o,addr,_,fs,ms,_,_=struct.unpack_from('<8I',b,off+j*size)
            if kind!=1:continue
            if ms and not (0x10000<=addr and addr+ms<=0x10000+flash_bytes) and not (0x20000000<=addr and addr+ms<=0x20082000):raise AssertionError('ELF exceeds model regions')
            if fs:self.cpu.mem_write(addr,b[o:o+fs])
        output=subprocess.check_output([str(tools/'llvm-nm.exe'),'--defined-only',str(elf)],text=True)
        self.symbols={s.split()[-1]:int(s.split()[0],16) for s in output.splitlines() if len(s.split())==3}
    def call(self,name,*args):
        self.cpu.reg_write(UC_RISCV_REG_SP,0x20082000);self.cpu.reg_write(UC_RISCV_REG_RA,self.return_address)
        for reg,value in zip((UC_RISCV_REG_A0,UC_RISCV_REG_A1,UC_RISCV_REG_A2,UC_RISCV_REG_A3),args):self.cpu.reg_write(reg,value&0xffffffff)
        self.cpu.emu_start(self.symbols[name],self.return_address,count=self.instruction_limit)
        assert self.cpu.reg_read(UC_RISCV_REG_PC)==self.return_address,'RV32 instruction budget exceeded'
        return self.cpu.reg_read(UC_RISCV_REG_A0)
