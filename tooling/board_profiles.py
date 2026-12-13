"""Strict board validation and deterministic C/C# generation; no dependencies."""
import hashlib,json,re
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
KEYWORDS=set('abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while record required file global var dynamic nint nuint'.split())
class ProfileError(ValueError): pass
def require(test,message):
    if not test: raise ProfileError(message)
def obj(value,allowed,where,required=()):
    require(isinstance(value,dict),where+': expected object')
    require(not set(value)-set(allowed),where+': unknown keys '+', '.join(sorted(set(value)-set(allowed))))
    require(not set(required)-set(value),where+': missing '+', '.join(sorted(set(required)-set(value))))
def integer(value,low,high,where):
    require(type(value)==int and low<=value<=high,where+f': expected integer {low}..{high}');return value
def identifier(value,where):
    require(isinstance(value,str) and len(value)<=64 and re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*',value) and value not in KEYWORDS,where+': invalid C/C# identifier');return value
def unique_names(names,where,forbidden=()):
    seen=set()
    for name in names:
        identifier(name,where);key=name.casefold();require(key not in seen and key not in {x.casefold() for x in forbidden},where+': duplicate/reserved name '+name);seen.add(key)
def pairs(rows):
    result={}
    for k,v in rows: require(k not in result,'Duplicate JSON key: '+k);result[k]=v
    return result
def load(path):
    path=Path(path)
    if not path.exists() and path.parent.resolve()==(REPO/'boards').resolve():path=REPO/'boards/development'/path.name
    try:
        value=json.loads(Path(path).read_text(encoding='utf-8-sig'),object_pairs_hook=pairs)
        if value.get('format')==1 and value.get('id')=='nucleo-g491re' and 'hardware' in value:
            from board_source import native_view
            return native_view(value)
        return value
    except (json.JSONDecodeError,OSError) as e:raise ProfileError(str(e)) from e
def resolve(board):
    path=Path(board)
    if path.suffix=='.json' or path.is_absolute():path=path.resolve()
    else:
        require(bool(re.fullmatch(r'[a-z][a-z0-9-]*',board)),'Invalid board ID');path=REPO/'boards'/(board+'.json')
    if not path.exists() and path.parent.resolve()==(REPO/'boards').resolve():path=REPO/'boards/development'/path.name
    return path
def validate(raw):
    if isinstance(raw,dict) and type(raw.get('schemaVersion'))==int and raw['schemaVersion']==2:
        from board_native_profiles import validate as native_validate
        return native_validate(raw)
    keys='schemaVersion id kind description chip package crystalHz flashBytes exposed reserved gpio aliases spi i2c timeouts'.split();obj(raw,[*keys,'flashPart'],'board',keys)
    p=json.loads(json.dumps(raw));require(type(p['schemaVersion'])==int and p['schemaVersion']==1,'Unsupported schemaVersion')
    require(isinstance(p['id'],str) and re.fullmatch(r'[a-z][a-z0-9-]{0,63}',p['id']),'Invalid board ID')
    require(p['kind'] in ('generic','example','board'),'Invalid kind');require(isinstance(p['description'],str) and len(p['description'])<=512,'Invalid description')
    require(p['chip'] in ('RP2354','RP2350'),'Unsupported chip');chip=load(REPO/'boards/chips'/(p['chip'].lower()+'.json'))
    require(isinstance(p['package'],str) and p['package'] in chip['packages'],'Unsupported package');count=chip['packages'][p['package']]['gpioCount']
    require(type(p['crystalHz'])==int and p['crystalHz'] in chip['crystalHz'],'Unsupported crystalHz (current backend: 12MHz)')
    require(type(p['flashBytes'])==int and p['flashBytes'] in chip['flashBytes'],'Unsupported flashBytes for selected chip')
    if 'flashParts' in chip:
        part=p.get('flashPart')
        require(isinstance(part,str) and part in chip['flashParts'],'RP2350 requires a supported external flashPart')
        require(p['flashBytes']==chip['flashParts'][part]['bytes'],'flashPart and flashBytes disagree')
    else:require('flashPart' not in p,'flashPart is only supported for external-flash RP2350 profiles')
    def pin(value,where):
        if isinstance(value,str) and re.fullmatch(r'GPIO[0-9]+',value):value=int(value[4:])
        return integer(value,0,count-1,where)
    require(isinstance(p['exposed'],list),'exposed must be explicit array');p['exposed']=[pin(v,'exposed') for v in p['exposed']];exposed=set(p['exposed'])
    require(len(exposed)==len(p['exposed']),'Duplicate exposed GPIO');require(isinstance(p['reserved'],dict),'reserved must be object');reserved={}
    for key,reason in p['reserved'].items():
        n=pin(key if key.startswith('GPIO') else int(key) if key.isdigit() else key,'reserved')
        require(n not in reserved,'Duplicate reserved GPIO');require(isinstance(reason,str) and bool(reason.strip()),'Reserved GPIO needs owner/reason');reserved[n]=reason
    p['reserved']={str(k):v for k,v in sorted(reserved.items())};claims={}
    def claim(value,role):
        n=pin(value,role);require(n in exposed,role+f': GPIO{n} not exposed');require(n not in reserved,role+f': GPIO{n} reserved for '+reserved.get(n,''))
        require(n not in claims,role+f': GPIO{n} conflicts with '+claims.get(n,''));claims[n]=role;return n
    require(isinstance(p['gpio'],dict) and isinstance(p['aliases'],dict),'gpio/aliases must be objects');unique_names([*p['gpio'],*p['aliases']],'pins',('Pins',))
    p['gpio']={name:claim(value,'gpio.'+name) for name,value in p['gpio'].items()}
    for family in ['spi','i2c']:
        require(isinstance(p[family],list),family+': expected array');unique_names([bus.get('name') for bus in p[family] if isinstance(bus,dict)],family,('Spi' if family=='spi' else 'I2c','BusId','Sck','Mosi','Miso','Sda','Scl','FrequencyHz','Speed'));controllers=set()
        for bus in p[family]:
            keys='name controller sck mosi miso devices'.split() if family=='spi' else 'name controller sda scl frequencyHz internalPullups devices'.split();obj(bus,keys,family,keys)
            name=identifier(bus['name'],family);controller=integer(bus['controller'],0,1,family+'.controller');require(controller not in controllers,family+': duplicate controller; declare shared bus once');controllers.add(controller)
            roles={'sck':2,'mosi':3,'miso':0} if family=='spi' else {'sda':0,'scl':1}
            for signal,function in roles.items():
                if family=='spi' and signal=='miso' and bus[signal] is None:continue
                n=claim(bus[signal],family+'.'+name+'.'+signal);bus[signal]=n
                actual=(n>>3)&1 if family=='spi' else (n>>1)&1
                require(actual==controller and (n&3 if family=='spi' else n&1)==function,family+'.'+name+'.'+signal+f': GPIO{n} cannot perform selected controller/function')
            if family=='i2c':
                require(type(bus['frequencyHz'])==int and bus['frequencyHz'] in (100000,400000),'I2C frequencyHz must be 100000/400000');require(type(bus['internalPullups'])==bool,'internalPullups must be boolean')
            require(isinstance(bus['devices'],list),family+'.devices must be array');unique_names([d.get('name') for d in bus['devices'] if isinstance(d,dict)],family+'.devices',(name,'ChipSelect','ClockFrequency','Mode','DataBitLength','Address','BusId','FrequencyHz','Speed','Sck','Mosi','Miso','Sda','Scl','InternalPullups'));addresses=set()
            for device in bus['devices']:
                keys='name cs clockHz mode bits'.split() if family=='spi' else ['name','address'];obj(device,keys,family+'.device',keys)
                if family=='spi':
                    if type(device['cs'])==int and device['cs']==-1:require(len(bus['devices'])==1,'No-CS device cannot share SPI bus')
                    else:device['cs']=claim(device['cs'],'spi.'+name+'.'+device['name']+'.cs')
                    integer(device['clockHz'],1,50000000,'SPI clockHz');integer(device['mode'],0,3,'SPI mode');require(type(device['bits'])==int and device['bits'] in (8,16),'SPI bits must be 8/16')
                else:
                    address=integer(device['address'],8,119,'I2C 7-bit address');require(address not in addresses,'Duplicate I2C address on '+name);addresses.add(address)
    for name,target in p['aliases'].items():require(isinstance(target,str) and (target in p['gpio'] or target in claims.values()),'Alias must name a gpio or declared signal role: '+name)
    obj(p['timeouts'],['spiUs','i2cUs'],'timeouts',['spiUs','i2cUs'])
    for value in p['timeouts'].values():integer(value,1,2147483647,'timeout')
    p['exposed'].sort();return p,chip,claims

def render(p,chip):
    if p['schemaVersion']==2:
        from board_native_profiles import render as native_render
        return native_render(p,chip)
    count=chip['packages'][p['package']]['gpioCount'];mask=sum(1<<n for n in p['exposed'] if str(n) not in p['reserved'])
    h=['/* Generated. Logical GPIO IDs, not package pin numbers. */','#ifndef NILFRAMEWORK_BOARD_GENERATED_H','#define NILFRAMEWORK_BOARD_GENERATED_H','#include "nilframework_rp2354_devices.h"','extern const HexRpDevicesConfig hex_board_devices_config;',f'#define HEX_BOARD_GPIO_COUNT {count}',f'#define HEX_BOARD_ID \"{p["id"]}\"',f'#define HEX_BOARD_CRYSTAL_HZ {p["crystalHz"]}',f'#define HEX_BOARD_FLASH_BYTES {p["flashBytes"]}']
    h.append(f'#define HEX_BOARD_ALLOWED_PINS UINT64_C({mask})')
    claims={role:pin for pin,role in validate(p)[2].items()}
    for name,value in {**p['gpio'],**{name:p['gpio'][target] if target in p['gpio'] else claims[target] for name,target in p['aliases'].items()}}.items():h.append(f'#define HEX_BOARD_PIN_{name} {value}')
    spis=['{-1,-1,-1}']*2;i2cs=['{-1,-1,false}']*2
    for bus in p['spi']:
        rx=-1 if bus['miso'] is None else bus['miso'];spis[bus['controller']]='{'+f'{bus["sck"]},{bus["mosi"]},{rx}'+'}'
    for bus in p['i2c']:i2cs[bus['controller']]='{'+f'{bus["sda"]},{bus["scl"]},{str(bus["internalPullups"]).lower()}'+'}'
    h.append('#endif')
    native='#include "board_config.h"\nconst HexRpDevicesConfig hex_board_devices_config = {\n'+f' .allowed_pins=UINT64_C({mask}),\n .spi={{'+','.join(spis)+'},\n .i2c={'+','.join(i2cs)+f'}},\n .spi_timeout_us={p["timeouts"]["spiUs"]}, .i2c_timeout_us={p["timeouts"]["i2cUs"]}\n'+'};\n'
    header=f'''#ifndef NILFRAMEWORK_GENERATED_BOARD_H
#define NILFRAMEWORK_GENERATED_BOARD_H
// pico_cmake_set PICO_PLATFORM=rp2350
pico_board_cmake_set(PICO_PLATFORM, rp2350)
pico_board_cmake_set_default(PICO_FLASH_SIZE_BYTES, {p['flashBytes']})
#ifndef PICO_FLASH_SIZE_BYTES
#define PICO_FLASH_SIZE_BYTES {p['flashBytes']}
#endif
#define PICO_RP2350_A2_SUPPORTED 1
#define XOSC_HZ {p['crystalHz']}
#endif
'''
    if 'flashPart' in p:
        flash=chip['flashParts'][p['flashPart']]
        header=header.replace('#define PICO_RP2350_A2_SUPPORTED 1',f'#define PICO_BOOT_STAGE2_CHOOSE_{flash["bootStage2"]} 1\n#define PICO_FLASH_SPI_CLKDIV {flash["spiClkDiv"]}\n#define PICO_RP2350_A2_SUPPORTED 1')
    cmake=f'''set(PICO_BOARD nilframework_generated CACHE STRING "" FORCE)
set(PICO_BOARD_HEADER_DIRS "${{NILFRAMEWORK_BOARD_DIR}}")
set(PICO_RP2350A {1 if p['package']=='A' else 0} CACHE STRING "" FORCE)
set(NILFRAMEWORK_BOARD_ID {p['id']})
'''
    props='''<Project><PropertyGroup><NilFrameworkPlatform Condition="'$(NilFrameworkPlatform)' == ''">RP2354</NilFrameworkPlatform></PropertyGroup><Target Name="ValidateBoardPlatform" BeforeTargets="PrepareForBuild"><Error Condition="'$(NilFrameworkPlatform)' != 'RP2354'" Text="Selected RP2354 board conflicts with NilFrameworkPlatform" /></Target></Project>\n'''
    return {'board_config.h':'\n'.join(h)+'\n','board_config.c':native,'nilframework_generated.h':header,'board.cmake':cmake,'Board.props':props}

def generator_hash(profile):
    if profile['schemaVersion']==2:
        from board_native_profiles import generator_hash as native_hash
        return native_hash()
    return hashlib.sha256(Path(__file__).read_bytes()).hexdigest()

def generate(board,output):
    source=resolve(board);p,chip,claims=validate(load(source));files=render(p,chip);out=Path(output).resolve();require(not out.is_relative_to(REPO),'Generated outputs must stay outside checkout')
    manifest={'schemaVersion':p['schemaVersion'],'generatorSha256':generator_hash(p),'boardId':p['id'],'profile':p,'hardwareValidated':False,'sourceSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'chipSha256':hashlib.sha256((REPO/'boards/chips'/(p['chip'].lower()+'.json')).read_bytes()).hexdigest(),'claims':{str(n):role for n,role in sorted(claims.items())},'files':{n:hashlib.sha256(data.encode()).hexdigest() for n,data in files.items()}}
    legacy=out/'Board.cs';old_manifest=out/'board.manifest.json'
    if legacy.exists() and old_manifest.exists():
        old=load(old_manifest).get('files',{}).get('Board.cs')
        require(old==hashlib.sha256(legacy.read_bytes()).hexdigest(),'Legacy Board.cs was modified; use a clean generated output directory')
        legacy.unlink()  # Only the manifest-owned generated file, never a directory.
    files['board.manifest.json']=json.dumps(manifest,indent=2,sort_keys=True)+'\n';out.mkdir(parents=True,exist_ok=True)
    for name,data in files.items():
        path=out/name;encoded=data.encode('utf-8')
        if not path.exists() or path.read_bytes()!=encoded:path.write_bytes(encoded)
    return manifest
