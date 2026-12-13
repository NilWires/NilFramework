"""Bound native firmware ELF loads; do not mistake reservations for physical peaks."""
import hashlib,json,struct
from pathlib import Path

def measure(path,flash_bytes,ram_bytes):
    data=Path(path).read_bytes()
    if data[:6]!=b'\x7fELF\x01\x01':raise ValueError('Expected ELF32 little endian')
    start=struct.unpack_from('<I',data,28)[0];stride,count=struct.unpack_from('<HH',data,42)
    if stride<32 or not count or start+stride*count>len(data):raise ValueError('Invalid ELF program table')
    loads=[];flash=0;ram_end=0x20000000
    for i in range(count):
        kind,offset,virtual,physical,stored,size,flags,alignment=struct.unpack_from('<8I',data,start+i*stride)
        if kind!=1:continue
        if stored>size or offset+stored>len(data):raise ValueError('Invalid ELF load size')
        if stored:
            if physical<0x08000000 or physical+stored>0x08000000+flash_bytes:raise ValueError('Load outside catalog Flash')
            flash+=stored
        if size:
            if flags&2:
                if virtual<0x20000000 or virtual+size>0x20000000+ram_bytes:raise ValueError('Writable load outside DMA-safe main SRAM')
                ram_end=max(ram_end,virtual+size)
            elif virtual<0x08000000 or virtual+size>0x08000000+flash_bytes:raise ValueError('Read-only load outside Flash')
        loads.append({'address':virtual,'loadAddress':physical,'storedBytes':stored,'memoryBytes':size})
    if not flash:raise ValueError('No Flash payload')
    section_start=struct.unpack_from('<I',data,32)[0];section_stride,section_count=struct.unpack_from('<HH',data,46)
    if section_stride<40 or section_start+section_stride*section_count>len(data):raise ValueError('Invalid ELF section table')
    payload=0
    for i in range(section_count):
        _,kind,flags,_,offset,size,*_=struct.unpack_from('<10I',data,section_start+i*section_stride)
        if flags&2 and kind!=8:
            if offset+size>len(data):raise ValueError('Invalid ELF section size')
            payload+=size
    return {'flashLoadBytes':payload,'flashStoredSegmentBytes':flash,'mainRamAddressExtentBytes':ram_end-0x20000000},loads

def check(report_path,budget_path):
    report=json.loads(Path(report_path).read_text(encoding='utf-8'));budget=json.loads(Path(budget_path).read_text(encoding='utf-8'))
    for key in ['target','boardId','workload','configuration','runtimeAbi']:
        if report.get(key)!=budget.get(key):raise ValueError('Resource scope mismatch: '+key)
    if report.get('target')!='stm32' or report.get('result')!='pass' or report.get('sdkStartupLinked') is not True:raise ValueError('Require successful STM32 SDK/startup link')
    artifact=Path(report['artifact'])
    if hashlib.sha256(artifact.read_bytes()).hexdigest()!=report.get('artifactSha256'):raise ValueError('Stale ELF evidence')
    values,loads=measure(artifact,budget['flashCapacityBytes'],budget['mainRamCapacityBytes'])
    if values['flashLoadBytes']!=report.get('flashLoadBytes'):raise ValueError('Reported Flash differs from ELF')
    # RAM address extent includes linker gaps and reserved stack. It may exceed
    # the sum from size(1); compare address extent with its own explicit budget.
    maximum=budget['maximum']
    if set(maximum)!=set(values):raise ValueError('Bound every native measurement explicitly')
    failures=[]
    for name,actual in values.items():
        limit=maximum[name]
        if type(limit) is not int or limit<0:raise ValueError('Invalid resource maximum')
        if actual>limit:failures.append({'metric':name,'actual':actual,'maximum':limit})
    return {'result':'fail' if failures else 'pass','measurements':values,'maximum':maximum,'failures':failures,'loads':loads,'hardwareValidated':False,'ramIncludesStackReservation':True,'physicalPeaksMeasured':False}
