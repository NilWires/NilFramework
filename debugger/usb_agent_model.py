"""Execute the actual ARM USB agent in Unicorn; model transport calls only.

Loopback TCP replaces USB CDC. No host RSP implementation, MMIO or hardware.
Only ELFs explicitly linked with ha_model_transport_marker are accepted.
"""
import argparse,json,select,socket,struct,subprocess
from pathlib import Path
from unicorn import Uc,UC_ARCH_ARM,UC_MODE_THUMB,UC_MODE_MCLASS,UC_HOOK_CODE
from unicorn.arm_const import *

class AgentModel:
    def __init__(self,a):
        image=Path(a.program).read_bytes()
        if image[:6]!=b'\x7fELF\x01\x01':raise ValueError('Expected ELF32 little-endian')
        self.cpu=Uc(UC_ARCH_ARM,UC_MODE_THUMB|UC_MODE_MCLASS)
        self.cpu.mem_map(0x10000000,0x200000);self.cpu.mem_map(0x20000000,0x82000)
        off=struct.unpack_from('<I',image,28)[0];stride,count=struct.unpack_from('<HH',image,42)
        for i in range(count):
            kind,pos,addr,physical,size,total,flags,align=struct.unpack_from('<8I',image,off+i*stride)
            if kind!=1 or not total:continue
            if not ((0x10000000<=addr and addr+total<=0x10200000) or (0x20000000<=addr and addr+total<=0x20082000)):
                raise ValueError('Model segment outside Flash/RAM')
            if size:self.cpu.mem_write(addr,image[pos:pos+size])
        nm=subprocess.check_output([str(Path(a.llvm_bin)/'llvm-nm.exe'),'--defined-only',a.program],text=True)
        symbols={r[-1]:int(r[0],16)&~1 for line in nm.splitlines() if len(r:=line.split())==3}
        if 'ha_model_transport_marker' not in symbols:raise ValueError('Not a USB-agent model fixture; SDK firmware is not executable in this model')
        self.hooks={symbols[n]:n for n in ['ha_usb_read','ha_usb_write','ha_usb_connected','ha_usb_can_stop','ha_usb_idle']}
        self.cpu.reg_write(UC_ARM_REG_SP,0x20080000)
        self.cpu.reg_write(UC_ARM_REG_XPSR,0x01000000)
        self.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000) # CPACR: context saves FP registers.
        self.cpu.reg_write(UC_ARM_REG_PC,symbols[a.entry])
        self.cpu.hook_add(UC_HOOK_CODE,self.hook)
        self.connection=None;self.connected=True;self.instructions=0
    def hook(self,cpu,address,size,data):
        self.instructions+=1
        if self.instructions>100_000_000:raise RuntimeError('USB agent model instruction budget exhausted')
        name=self.hooks.get(address)
        if not name:return
        value=0
        if name=='ha_usb_read':
            value=0xffffffff
            if select.select([self.connection],[],[],0)[0]:
                b=self.connection.recv(1)
                if b:value=b[0]
                else:self.connected=False
        elif name=='ha_usb_write':
            ptr=cpu.reg_read(UC_ARM_REG_R0);n=cpu.reg_read(UC_ARM_REG_R1)
            if n>2048:raise RuntimeError('Unbounded model write')
            self.connection.sendall(bytes(cpu.mem_read(ptr,n)))
        elif name in ('ha_usb_connected','ha_usb_can_stop'):value=int(self.connected)
        elif name=='ha_usb_idle':select.select([self.connection],[],[],.002)
        cpu.reg_write(UC_ARM_REG_R0,value)
        cpu.reg_write(UC_ARM_REG_PC,cpu.reg_read(UC_ARM_REG_LR))
        if not self.connected:cpu.emu_stop()
    def serve(self,connection):
        self.connection=connection
        self.cpu.emu_start(self.cpu.reg_read(UC_ARM_REG_PC)|1,0,count=100_000_001)

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--program',required=True);p.add_argument('--llvm-bin',required=True);p.add_argument('--entry',default='debug_start');a=p.parse_args()
    model=AgentModel(a)
    with socket.socket() as server:
        server.bind(('127.0.0.1',0));server.listen(1);print(json.dumps({'port':server.getsockname()[1],'hardwareValidated':False}),flush=True)
        with server.accept()[0] as connection:model.serve(connection)
