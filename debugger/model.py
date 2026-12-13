"""Loopback GDB RSP target for computation-only Cortex-M33 ELF models.
No MMIO, USB, SWD, reset, flashing, or physical target access.
"""
import argparse
import json
from pathlib import Path
import select
import socket
import struct
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'tests'))
from arm_machine import ArmMachine
from unicorn import UC_HOOK_CODE,UcError
from unicorn.arm_const import *

REGS=[UC_ARM_REG_R0,UC_ARM_REG_R1,UC_ARM_REG_R2,UC_ARM_REG_R3,UC_ARM_REG_R4,UC_ARM_REG_R5,UC_ARM_REG_R6,UC_ARM_REG_R7,UC_ARM_REG_R8,UC_ARM_REG_R9,UC_ARM_REG_R10,UC_ARM_REG_R11,UC_ARM_REG_R12,UC_ARM_REG_SP,UC_ARM_REG_LR,UC_ARM_REG_PC,UC_ARM_REG_XPSR]
XML=('<?xml version="1.0"?><!DOCTYPE target SYSTEM "gdb-target.dtd"><target><architecture>arm</architecture><feature name="org.gnu.gdb.arm.m-profile">'+''.join(f'<reg name="{name}" bitsize="32" regnum="{i}"'+(' type="code_ptr"' if i in (14,15) else ' type="data_ptr"' if i==13 else '')+'/>' for i,name in enumerate([*['r'+str(i) for i in range(13)],'sp','lr','pc','xpsr']))+'</feature></target>').encode()

class Target:
    def __init__(self,args):
        self.machine=ArmMachine(Path(args.llvm_bin),Path(args.program)); self.cpu=self.machine.cpu
        self.return_address=self.machine.return_address
        self.cpu.reg_write(UC_ARM_REG_SP,0x20082000); self.cpu.reg_write(UC_ARM_REG_LR,self.return_address|1)
        self.cpu.reg_write(UC_ARM_REG_PC,self.machine.symbols[args.entry]&~1); self.cpu.reg_write(UC_ARM_REG_XPSR,0x01000000)
        for reg,value in zip(REGS,args.arguments): self.cpu.reg_write(reg,value&0xffffffff)
        self.breakpoints=set(); self.stop=False; self.reason='S05'; self.connection=None
        self.cpu.hook_add(UC_HOOK_CODE,self.hook)
    def hook(self,cpu,address,size,data):
        if address==self.return_address: self.reason='W00'; cpu.emu_stop(); return
        if address in self.breakpoints: self.reason='T05thread:1;'; cpu.emu_stop(); return
        if select.select([self.connection],[],[],0)[0]:
            # Interrupt byte only; other requests are sent while stopped.
            data=self.connection.recv(1,socket.MSG_PEEK)
            if data==b'\x03': self.connection.recv(1); self.reason='T02thread:1;'; cpu.emu_stop()
    def run(self,step):
        pc=self.cpu.reg_read(UC_ARM_REG_PC)&~1; self.reason='T05thread:1;'
        # Execute current instruction once so continuing from a breakpoint progresses.
        saved=self.breakpoints; self.breakpoints=set()
        try:
            self.cpu.emu_start(pc|1,self.return_address,count=1)
            self.breakpoints=saved
            if not step and self.cpu.reg_read(UC_ARM_REG_PC)!=self.return_address:
                self.reason='T18thread:1;'  # SIGXCPU on instruction budget exhaustion
                self.cpu.emu_start(self.cpu.reg_read(UC_ARM_REG_PC)|1,self.return_address,count=5_000_000)
            if self.cpu.reg_read(UC_ARM_REG_PC)==self.return_address: self.reason='W00'
        except UcError: self.reason='T0bthread:1;'
        finally: self.breakpoints=saved
        return self.reason
    def request(self,p):
        if p=='?': return self.reason
        if p.startswith('qSupported'): return 'PacketSize=4000;qXfer:features:read+;swbreak+;hwbreak+'
        if p.startswith('qXfer:features:read:target.xml:'):
            offset,length=[int(x,16) for x in p.rsplit(':',1)[1].split(',')]; data=XML[offset:offset+length]
            return ('l' if offset+length>=len(XML) else 'm')+data.decode()
        if p=='qAttached': return '1'
        if p=='qC': return 'QC1'
        if p=='qfThreadInfo': return 'm1'
        if p=='qsThreadInfo': return 'l'
        if p.startswith('qThreadExtraInfo'): return '436f72652d30206d6f64656c'
        if p.startswith(('H','T','!')): return 'OK'
        if p.startswith('qSymbol'): return 'OK'
        if p=='g': return b''.join(struct.pack('<I',self.cpu.reg_read(r)) for r in REGS).hex()
        if p.startswith('p'):
            i=int(p[1:],16); return struct.pack('<I',self.cpu.reg_read(REGS[i])).hex() if i<len(REGS) else 'E01'
        if p.startswith('P'):
            index,data=p[1:].split('='); self.cpu.reg_write(REGS[int(index,16)],int.from_bytes(bytes.fromhex(data),'little')); return 'OK'
        if p.startswith('G'):
            data=bytes.fromhex(p[1:]);
            for i,r in enumerate(REGS): self.cpu.reg_write(r,struct.unpack_from('<I',data,4*i)[0])
            return 'OK'
        if p.startswith('m'):
            address,length=[int(x,16) for x in p[1:].split(',')]
            if length>16384: return 'E01'
            try: return bytes(self.cpu.mem_read(address,length)).hex()
            except UcError: return 'E01'
        if p.startswith('M'):
            span,data=p[1:].split(':'); address,length=[int(x,16) for x in span.split(',')]; data=bytes.fromhex(data)
            if len(data)!=length or length>16384: return 'E01'
            try: self.cpu.mem_write(address,data); return 'OK'
            except UcError: return 'E01'
        if p.startswith(('Z0,','Z1,','z0,','z1,')):
            addr=int(p.split(',')[1],16)&~1
            if p[0]=='Z': self.breakpoints.add(addr)
            else: self.breakpoints.discard(addr)
            return 'OK'
        if p=='vCont?': return 'vCont;c;s'
        if p.startswith(('c','s','vCont;c','vCont;s')): return self.run(p.startswith(('s','vCont;s')))
        if p.startswith(('D','k')): self.stop=True; return 'OK'
        return ''
    def receive(self,count):
        data=bytearray()
        while len(data)<count:
            chunk=self.connection.recv(count-len(data))
            if not chunk: break
            data+=chunk
        return bytes(data)
    def serve(self,connection):
        self.connection=connection
        while not self.stop:
            first=connection.recv(1)
            if not first: break
            if first in (b'+',b'-'): continue
            if first==b'\x03': self.send('T02thread:1;'); continue
            if first!=b'$': continue
            data=bytearray()
            while True:
                ch=connection.recv(1)
                if not ch: return
                if ch==b'#': break
                if len(data)>65536: return
                data+=ch
            checksum=self.receive(2)
            if len(checksum)!=2 or int(checksum,16)!=(sum(data)&255): connection.sendall(b'-'); continue
            connection.sendall(b'+')
            try: reply=self.request(data.decode('ascii'))
            except (ValueError,IndexError,UcError): reply='E01'
            self.send(reply)
    def send(self,value):
        data=value.encode('ascii'); self.connection.sendall(b'$'+data+b'#'+f'{sum(data)&255:02x}'.encode())

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__); p.add_argument('--program',required=True); p.add_argument('--llvm-bin',required=True); p.add_argument('--entry',default='ha_entry'); p.add_argument('--arguments',nargs='*',type=int,default=[7,5]); p.add_argument('--port',type=int,default=0)
    args=p.parse_args(); target=Target(args)
    with socket.socket() as server:
        server.bind(('127.0.0.1',args.port)); server.listen(1); print(json.dumps({'port':server.getsockname()[1]}),flush=True)
        with server.accept()[0] as connection: target.serve(connection)
