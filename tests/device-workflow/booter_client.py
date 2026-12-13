"""Host side of the NilFramework bootloader protocol, for the firmware tests only.

The product client is the C# device tool (tooling/NilFramework.Device/Booter.cs). This
copy drives the real bootloader core compiled for the host in test_booter.py.
"""
import struct,time,json
from device_booter import layout,BooterError
FLASH_BASE=0x08000000
FLASH_WORD=8

class LoaderError(RuntimeError):pass

def elf(segments):
    """Minimal ELF32 with one PT_LOAD per (physical address, bytes)."""
    header=52;table=32*len(segments);offset=header+table;body=b'';rows=b''
    for address,data in segments:
        rows+=struct.pack('<8I',1,offset+len(body),address,address,len(data),len(data),5,4);body+=data
    ident=b'\x7fELF'+bytes([1,1,1])+bytes(9)
    return ident+struct.pack('<HHIIIIIHHHHHH',2,40,1,FLASH_BASE,header,0,0,header,32,len(segments),0,0,0)+rows+body

def elf_segments(image,flash_base=FLASH_BASE,flash_bytes=None):
    """Loadable little-endian ELF32 segments by physical (load) address."""
    if image[:4]!=b'\x7fELF' or image[4]!=1 or image[5]!=1:raise LoaderError('A little-endian ELF32 firmware image is required')
    phoff,=struct.unpack_from('<I',image,28);phentsize,phnum=struct.unpack_from('<HH',image,42);segments=[]
    for index in range(phnum):
        kind,offset,_,physical,file_size,_,_,_=struct.unpack_from('<8I',image,phoff+index*phentsize)
        if kind!=1 or not file_size:continue
        if physical<flash_base or (flash_bytes is not None and physical+file_size>flash_base+flash_bytes):raise LoaderError('Firmware segment lies outside the device Flash')
        if offset+file_size>len(image):raise LoaderError('Truncated ELF segment')
        segments.append((physical,image[offset:offset+file_size]))
    if not segments:raise LoaderError('Firmware has no Flash load segments')
    segments.sort()
    for (a,data),(b,_) in zip(segments,segments[1:]):
        if a+len(data)>b:raise LoaderError('Overlapping firmware segments')
    return segments

def flash_runs(segments,word=None):
    """Merge segments into runs of whole Flash words (64-bit unless `word` bytes are given).

    G4/L4-class Flash programs one ECC-protected 64-bit word at a time, and a
    word can be programmed only once after an erase. Two ELF segments often
    meet inside one word (.text ends, .data begins), so every word is assembled
    from all segments first and written exactly once; bytes no segment covers
    stay 0xff. Words without data are never written.
    """
    word=word or FLASH_WORD;words={}
    for address,data in segments:
        for offset,value in enumerate(data):
            position=address+offset;base=position-position%word
            words.setdefault(base,bytearray(b'\xff'*word))[position-base]=value
    runs=[]
    for base in sorted(words):
        if runs and runs[-1][0]+len(runs[-1][1])==base:runs[-1][1].extend(words[base])
        else:runs.append((base,bytearray(words[base])))
    return [(address,bytes(data)) for address,data in runs]

def crc32(data,crc=0xffffffff):
    """CRC-32/MPEG-2, the polynomial of the remote protocol's qCRC packet."""
    for byte in data:
        crc^=byte<<24
        for _ in range(8):crc=((crc<<1)^0x04c11db7 if crc&0x80000000 else crc<<1)&0xffffffff
    return crc

def packet(body):
    """Frame with the remote protocol's binary escaping."""
    if isinstance(body,str):body=body.encode()
    escaped=bytearray()
    for byte in body:
        if byte in (0x23,0x24,0x7d,0x2a):escaped+=bytes([0x7d,byte^0x20])
        else:escaped.append(byte)
    return b'$'+bytes(escaped)+b'#'+('%02x'%(sum(escaped)&255)).encode()

class Client:
    def __init__(self,stream,seconds=5):self.stream=stream;self.seconds=seconds
    def command(self,body,seconds=None):
        self.stream.write(packet(body));self.stream.flush()
        deadline=time.monotonic()+(seconds or self.seconds);reply=bytearray();active=False
        while time.monotonic()<deadline:
            byte=self.stream.read(1)
            if not byte:continue
            if byte==b'-' and not active:raise BooterError('The bootloader received a damaged packet')
            if byte==b'$':reply.clear();active=True
            elif active and byte==b'#':
                checksum=self.stream.read(2)
                if len(checksum)!=2 or int(checksum,16)!=(sum(reply)&255):raise BooterError('Corrupted reply from the bootloader')
                return bytes(reply).decode('ascii','replace')
            elif active:reply+=byte
        raise BooterError('The bootloader did not answer')
    def expect(self,body,what,seconds=None):
        reply=self.command(body,seconds)
        if reply!='OK':raise BooterError(what+' failed'+(' ('+reply+')' if reply else ': the device does not understand the request'))
    def info(self):
        try:found=json.loads(bytes.fromhex(self.command('qNilFrameworkInfo')).decode())
        except ValueError as error:raise BooterError('The device did not answer with a bootloader identity') from error
        if not isinstance(found,dict) or found.get('mode')!='booter':raise BooterError('The device on this port is not in the NilFramework bootloader')
        return found

def image_of(image,rows):
    """Flash words to write and the contiguous bytes the record will describe."""
    segments=elf_segments(image,rows['appBase'],rows['flashEnd']-rows['appBase']);runs=flash_runs(segments)
    end=runs[-1][0]+len(runs[-1][1]);whole=bytearray(b'\xff'*(end-rows['appBase']))
    for address,data in runs:whole[address-rows['appBase']:address-rows['appBase']+len(data)]=data
    if runs[0][0]!=rows['appBase']:raise BooterError('The firmware is not linked at the application base of this bootloader')
    return runs,bytes(whole)

def program(stream,image,profile,build_id,progress=None,run=True):
    """Check the board, erase, write, let the bootloader verify and record, then start."""
    rows=layout(profile);client=Client(stream);found=client.info()
    for key,expected in [('boardId',profile['id']),('revision',profile['revision']),('chip',rows['chip']),('appBase',rows['appBase']),('flashEnd',rows['flashEnd']),('pageBytes',rows['pageBytes'])]:
        if found.get(key)!=expected:raise BooterError('The bootloader reports '+key+' '+str(found.get(key))+', the project needs '+str(expected)+'; nothing was erased')
    if found.get('protocol')!=1:raise BooterError('Unsupported bootloader protocol '+str(found.get('protocol'))+'; nothing was erased')
    runs,whole=image_of(image,rows);page=rows['pageBytes'];total=-(-len(whole)//page)*page
    for offset in range(0,total,16*page):
        client.expect('vFlashErase:%x,%x'%(rows['appBase']+offset,min(16*page,total-offset)),'Erase',seconds=15)
    written=0
    for address,data in runs:
        for offset in range(0,len(data),512):
            part=data[offset:offset+512];client.expect(b'vFlashWrite:%x:'%(address+offset)+part,'Write at 0x%08x'%(address+offset));written+=len(part)
            if progress:progress(written)
    crc=crc32(whole);reply=client.command('qCRC:%x,%x'%(rows['appBase'],len(whole)),seconds=15)
    if reply!='C%08x'%crc:raise BooterError('The device does not hold the built image (checksum '+reply+'); the old application was already removed and nothing will be started')
    client.expect('vNfCommit:%x,%x,%s'%(len(whole),crc,build_id),'Recording the image',seconds=15)
    if run:client.expect('vNfRun','Starting the application')
    return {'loader':'nilframework-booter','protocol':found['protocol'],'erasedPages':total//page,'bytes':len(whole),'crc32':'%08x'%crc,'verifiedByDevice':True,'started':bool(run),'previousApp':found.get('app'),'previousBuildId':found.get('buildId') or None}
