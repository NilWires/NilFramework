"""Run the unmodified GC probe from the final Pico SDK ELF in a Thumb CPU model.

Loads ELF segments at their runtime addresses (including initialized RAM), and
calls the computation-only probe. Does not emulate boot ROM, USB, clocks or IRQs.
No firmware bytes, runtime functions or SDK calls are replaced.
"""
import argparse, hashlib, json, struct, subprocess
from pathlib import Path
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_THUMB, UC_MODE_MCLASS, UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_PC, UC_ARM_REG_R0

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--build',type=Path,required=True)
p.add_argument('--llvm-bin',type=Path,required=True)
p.add_argument('--output',type=Path,required=True)
a=p.parse_args()
repo=Path(__file__).resolve().parents[1]
assert not a.output.resolve().is_relative_to(repo),'Evidence must stay outside checkout'
elf=a.build/'firmware/nilframework_runtime_smoke.elf'
image=elf.read_bytes()
assert image[:6]==b'\x7fELF\x01\x01'
uf2=(elf.with_suffix('.uf2')).read_bytes()
binary=(elf.with_suffix('.bin')).read_bytes()
assert len(uf2)%512==0 and uf2,'invalid UF2 length'
payload=bytearray()
for n in range(len(uf2)//512):
    block=uf2[n*512:(n+1)*512]
    magic0,magic1,flags,address,size,index,count,family=struct.unpack_from('<8I',block)
    assert (magic0,magic1,struct.unpack_from('<I',block,508)[0])==(0x0a324655,0x9e5d5157,0x0ab16f30)
    assert flags==0x2000 and family==0xe48bff59,'not an RP2350 ARM Secure UF2'
    assert size==256 and index==n and count==len(uf2)//512
    assert address==0x10000000+n*256 and address+size<=0x10200000,'UF2 exceeds XL Flash'
    payload.extend(block[32:32+size])
assert payload[:len(binary)]==binary and len(payload)-len(binary)<256,'UF2 payload differs from BIN'
nm=subprocess.check_output([str(a.llvm_bin/'llvm-nm.exe'),'--defined-only','--print-size',str(elf)],text=True)
symbols={line.split()[-1]:int(line.split()[0],16) for line in nm.splitlines() if len(line.split()) in (3,4)}
cpu=Uc(UC_ARCH_ARM,UC_MODE_THUMB|UC_MODE_MCLASS)
cpu.mem_map(0x10000000,2*1024*1024)
cpu.mem_map(0x20000000,532480)
stop=0x10000000+2*1024*1024-2
phoff=struct.unpack_from('<I',image,28)[0]
phsize,phnum=struct.unpack_from('<HH',image,42)
for i in range(phnum):
    kind,offset,address,physical,filesize,memsize,_,_=struct.unpack_from('<8I',image,phoff+i*phsize)
    if kind!=1 or not memsize:continue
    assert (0x10000000<=address and address+memsize<=0x10200000) or (0x20000000<=address and address+memsize<=0x20082000)
    if filesize:
        assert 0x10000000<=physical and physical+filesize<=0x10000000+len(binary),'ELF load segment outside BIN'
        assert binary[physical-0x10000000:physical-0x10000000+filesize]==image[offset:offset+filesize],'BIN differs from ELF load image'
        cpu.mem_write(address,image[offset:offset+filesize])
top=symbols['__StackTop'];bottom=symbols['__StackBottom'];low=[top]
def observe(uc,pc,size,user):
    sp=uc.reg_read(UC_ARM_REG_SP)
    assert bottom<=sp<=top, f'stack exceeded reservation at {pc:x}: {sp:x}'
    low[0]=min(low[0],sp)
cpu.hook_add(UC_HOOK_CODE,observe)
steps=[]
for i in range(40):
    cpu.reg_write(UC_ARM_REG_SP,top)
    cpu.reg_write(UC_ARM_REG_LR,stop|1)
    cpu.emu_start(symbols['nilframework_smoke_step']|1,stop,count=5_000_000)
    assert cpu.reg_read(UC_ARM_REG_PC)==stop,'instruction limit exceeded'
    r=dict(zip(('iteration','stress','allocations','collections','reclaimed','live','checks','exception','gc_ok'),
               struct.unpack('<9I',cpu.mem_read(symbols['nilframework_smoke_report'],36))))
    assert cpu.reg_read(UC_ARM_REG_R0)==1,r
    assert r['iteration']==i and r['stress']==(i&1) and r['checks']==255 and r['gc_ok']==1 and not r['exception'],r
    steps.append(r)
report={'elfSha256':hashlib.sha256(image).hexdigest(),'hardwareValidated':False,'fullSdkBooted':False,
        'uf2Sha256':hashlib.sha256(uf2).hexdigest(),'uf2Blocks':len(uf2)//512,'uf2PayloadMatchesBin':True,'uf2PayloadMatchesElfLoadImage':True,
        'unmodifiedLinkedFirmwareProbe':True,'sdkDoublesUsed':False,'probeSteps':len(steps),'managedEntryExecutions':2*len(steps),
        'probeModelStackBytes':top-low[0],'stackReservationBytes':top-bottom,
        'scope':'Final linked C# AOT + native runtime/GC probe. ELF RAM initialized by loader; no boot ROM, USB, clocks or IRQ execution.',
        'normalExample':steps[0],'stressExample':steps[1]}
a.output.parent.mkdir(parents=True,exist_ok=True)
a.output.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
print(json.dumps(report,indent=2))
