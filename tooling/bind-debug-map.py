"""Bind compiler debug metadata to one final ELF (host-only sidecar)."""
import argparse,hashlib,json,struct
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__); p.add_argument('--map',type=Path,required=True); p.add_argument('--elf',type=Path,required=True); p.add_argument('--output',type=Path,required=True); a=p.parse_args()
m=json.loads(a.map.read_text(encoding='utf-8-sig'))
if m.get('schemaVersion')!=1: p.error('Unsupported debug map schema')
image=a.elf.read_bytes()
if image[:6]!=b'\x7fELF\x01\x01': p.error('Expected little-endian ELF32 Cortex-M33 image')
offset=struct.unpack_from('<I',image,32)[0]; stride,count=struct.unpack_from('<HH',image,46)
sections=[struct.unpack_from('<10I',image,offset+i*stride) for i in range(count)]
symbols={}
for section in sections:
    if section[1]!=2: continue
    strings=sections[section[6]]; text=image[strings[4]:strings[4]+strings[5]]
    for index in range(section[4],section[4]+section[5],section[9]):
        name,value,size,info,other,shndx=struct.unpack_from('<IIIBBH',image,index)
        if shndx and name<len(text): symbols[text[name:].split(b'\0',1)[0].decode('utf-8','replace')]=value
m['typeAddresses']={name:symbols.get(name,symbols.get('.L'+name)) for name in sorted(set(m.get('types',{}))|set(m.get('boxes',{}))|set(m.get('staticTypes',{}))) if name in symbols or '.L'+name in symbols}
for point in m.get('usbPoints',[]):
    if point['symbol'] not in symbols: p.error('Missing USB point '+point['symbol'])
    point['address']=symbols[point['symbol']]&~1
if m.get('usbDebug'):
    # Native records are emitted by explicit Debug-only statement markers. Read
    # their linked addresses/strings from ELF, never from a hand-maintained map.
    def at(address,size):
        for section in sections:
            if section[1]!=8 and section[3]<=address and address+size<=section[3]+section[5]:
                start=section[4]+address-section[3];return image[start:start+size]
        p.error('Native USB metadata points outside ELF contents')
    def string(address):
        data=bytearray()
        for i in range(4096):
            c=at(address+i,1)
            if c==b'\0':return data.decode('utf-8')
            data+=c
        p.error('Unterminated native USB metadata string')
    start=symbols.get('__start_ha_usb_native_points',0);end=symbols.get('__stop_ha_usb_native_points',0)
    if bool(start)!=bool(end) or end<start or (end-start)%20:p.error('Invalid native USB metadata bounds')
    native=[]
    for address in range(start,end,20):
        pc,line,method,file,name=struct.unpack('<5I',at(address,20))
        if pc&1 or not line or method!=name:p.error('Invalid native USB statement record')
        names=[s for s,v in symbols.items() if v==pc and s.startswith('ha_np_')]
        if len(names)!=1:p.error('Native USB point must have one unique ha_np_ symbol')
        native.append({'symbol':names[0],'address':pc,'file':str(Path(string(file)).resolve()),'line':line,'method':string(name),'kind':'native'})
    # Binding a previously bound map is idempotent.
    m['usbPoints']=[pt for pt in m.get('usbPoints',[]) if pt.get('kind')!='native']+native
    m['nativeMethods']=sorted({pt['method'] for pt in native})
    phoff=struct.unpack_from('<I',image,28)[0];phsize,phcount=struct.unpack_from('<HH',image,42)
    checks=[]
    for n in range(phcount):
        kind,off,vaddr,physical,size,memsize,flags,align=struct.unpack_from('<8I',image,phoff+n*phsize)
        # RP2350 XIP Flash, or STM32 main Flash; each agent restricts reads to its own device.
        if kind==1 and size and (0x10000000<=physical and physical+size<=0x10200000 or 0x08000000<=physical and physical+size<=0x08200000):
            checks.append({'address':physical,'size':size,'sha256':hashlib.sha256(image[off:off+size]).hexdigest()})
    if not checks:p.error('USB image has no Flash load segments')
    m['usbFlashChecks']=checks
m['elfSha256']=hashlib.sha256(image).hexdigest(); a.output.write_text(json.dumps(m,indent=2)+'\n',encoding='utf-8')
