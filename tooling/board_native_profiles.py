"""Native board schema: raw pins, SDK instances, clock and exclusive DMA resources.

No managed board/device classes are generated. The catalog is deliberately a
selected capability subset, not a claim to cover every MCU alternate function.
"""
import hashlib,json,re
from pathlib import Path
from board_profiles import REPO,require,obj,integer,load

def pin_number(value):
    require(isinstance(value,str) and re.fullmatch(r'P[A-K](?:[0-9]|1[0-5])',value),'Use a canonical MCU pin, such as PA5 or PB9')
    return (ord(value[1])-65)*16+int(value[2:])

def validate(raw):
    keys='schemaVersion id kind description platform chip package clock exposed reserved gpio spi i2c timeoutMs'.split();obj(raw,keys,'native board',keys)
    p=json.loads(json.dumps(raw));require(type(p['schemaVersion'])==int and p['schemaVersion']==2,'Unsupported native board schema')
    require(isinstance(p['id'],str) and re.fullmatch(r'[a-z][a-z0-9-]{0,63}',p['id']),'Invalid board ID')
    require(p['kind'] in ['board','example','generic'] and isinstance(p['description'],str) and len(p['description'])<=512,'Invalid board kind/description')
    require(p['platform']=='STM32' and p['chip']=='STM32G491RE','Native BSP catalog currently supports STM32G491RE only')
    chip=load(REPO/'boards/chips'/((p['chip'].lower())+'.json'))
    if p['id']=='nucleo-g491re':
        from board_source import hardware
        h=hardware()
        chip['i2c'][h['i2c']['instance']]['timings']['100000']=h['i2c']['timing']
    require(p['platform']==chip['platform'] and isinstance(p['package'],str) and p['package'] in chip['packages'],'MCU platform/package mismatch')
    obj(p['clock'],['source','frequencyHz'],'clock',['source','frequencyHz'])
    require(p['clock']==chip['clock'] and type(p['clock']['frequencyHz'])==int,'Unsupported board clock; this BSP uses HSI16 without PLL')
    ports=chip['packages'][p['package']]['ports']
    def pin(value):
        n=pin_number(value);require(ports.get(value[1],0)&(1<<int(value[2:])),value+' is not bonded in '+p['package']);return n
    require(isinstance(p['exposed'],list),'exposed must be an explicit pin list');exposed={pin(v) for v in p['exposed']}
    require(len(exposed)==len(p['exposed']),'Duplicate exposed pin')
    require(isinstance(p['reserved'],dict),'reserved must be an object');reserved={pin(k):v for k,v in chip['reserved'].items()}
    for name,reason in p['reserved'].items():
        n=pin(name);require(isinstance(reason,str) and bool(reason.strip()),'Reserved pin needs a reason');reserved[n]=reason
    claims={};dma_claims={}
    def claim(value,role):
        n=pin(value);require(n in exposed,role+': '+value+' is not exposed')
        require(n not in reserved,role+': '+value+' is reserved for '+str(reserved.get(n,'')))
        require(n not in claims,role+': '+value+' conflicts with '+claims.get(n,''));claims[n]=role
    require(isinstance(p['gpio'],list),'gpio must be a raw pin list')
    for value in p['gpio']:pin(value);claim(value,'gpio.'+value)
    for family,signals in [('spi',['sck','mosi','miso']),('i2c',['sda','scl'])]:
        require(isinstance(p[family],list) and len(p[family])<=1,'Only the selected '+family.upper()+'1 instance is supported by this BSP')
        slots=set();instances=set()
        for bus in p[family]:
            keys=['instance','busId','slot',*signals,'dma']+(['frequencyHz'] if family=='i2c' else []);obj(bus,keys,family,keys)
            require(isinstance(bus['instance'],str) and bus['instance'] in chip[family],'Unsupported SDK '+family+' instance')
            instance=bus['instance'];caps=chip[family][instance];slot=integer(bus['slot'],0,1,family+'.slot')
            require(type(bus['busId'])==int and bus['busId']==caps['busId'],'Use the catalog public bus ID for '+instance)
            require(slot not in slots and instance not in instances,'Declare a shared hardware bus only once');slots.add(slot);instances.add(instance)
            for signal in signals:
                value=bus[signal];pin(value);require(value in caps[signal],instance+'.'+signal+': invalid alternate function on '+value)
                claim(value,family+'.'+instance+'.'+signal)
            if family=='i2c':
                integer(bus['frequencyHz'],1,1000000,'I2C frequencyHz');require(str(bus['frequencyHz']) in caps['timings'],'No verified timing profile for this I2C clock/speed')
            obj(bus['dma'],['tx','rx'],instance+'.dma',['tx','rx'])
            for direction,channel in bus['dma'].items():
                role=instance+'.'+direction;require(isinstance(channel,str) and channel in chip['dma'],'Unsupported DMA channel')
                require(channel not in dma_claims,role+': '+channel+' conflicts with '+dma_claims.get(channel,''));dma_claims[channel]=role
    integer(p['timeoutMs'],1,2147483647,'timeoutMs')
    p['exposed'].sort(key=pin_number);p['gpio'].sort(key=pin_number)
    return p,chip,claims

def render(p,chip):
    # A family backend owns SDK init/IRQ/clock code. Common schema validation
    # owns pin/package/instance/DMA conflicts and does not invent library APIs.
    from board_stm32_g4 import render as stm32_g4
    return stm32_g4(p,chip)

def generator_hash():
    files=[REPO/'tooling/board_profiles.py',REPO/'tooling/board_source.py',Path(__file__),REPO/'tooling/board_stm32_g4.py',REPO/'platforms/stm32/boards/g4.c.in']
    return hashlib.sha256(b'\0'.join(p.read_bytes() for p in files)).hexdigest()
