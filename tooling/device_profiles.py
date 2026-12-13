"""Data-only board registry for the build backends and for registry maintenance. No profile executes code.

Projects, locks and registries from other sources are handled by the C# device tool
(tooling/NilFramework.Device), which holds the same profile check.
"""
import hashlib,json,re,os
from pathlib import Path,PureWindowsPath
ROOT=Path(__file__).resolve().parents[1]
def canonical(value):return (json.dumps(value,sort_keys=True,separators=(',',':'),ensure_ascii=False)+'\n').encode()
def sha(value):return hashlib.sha256(canonical(value)).hexdigest()
def cache_root():return Path(os.environ.get('NILFRAMEWORK_CACHE') or Path(os.environ.get('LOCALAPPDATA',Path.home()/'.cache'))/'NilFramework')
def check(profile):
    required={'format','id','version','revision','platform','chip','memory','hardware','build','connections'}
    if set(profile)-{'pinout'}!=required or profile['format']!=1:raise ValueError('Unsupported device profile schema')
    if 'pinout' in profile:
        from device_pinout import validate_pinout
        validate_pinout(profile)
    for key in ['id','revision']:
        if not isinstance(profile[key],str) or not re.fullmatch('[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}',profile[key]):raise ValueError('Invalid '+key)
    if not re.fullmatch(r'\d+\.\d+\.\d+',profile['version']):raise ValueError('Profile version must be immutable semver')
    backends={'RP2354':'rp2350','STM32':'stm32','ESP32':'esp32c6','NRF54L15':'nrf54l15'}
    if profile['platform'] not in backends or profile['build']!={'backend':backends[profile['platform']],'sourceProfile':profile['id']}:raise ValueError('Unsupported profile backend')
    def tokens(value,key=''):
        if isinstance(value,dict):
            for k,v in value.items():tokens(v,k)
        elif isinstance(value,list):
            for v in value:tokens(v,key)
        elif isinstance(value,str) and key!='description' and not re.fullmatch(r'[A-Za-z0-9_.:/,+ -]{0,300}',value):raise ValueError('Profile contains non-data tokens')
    tokens(profile['hardware'])
    if set(profile['memory'])!={'flashBytes','ramBytes'} or any(type(x)!=int or x<=0 for x in profile['memory'].values()):raise ValueError('Invalid memory bounds')
    if profile['platform']=='STM32' or profile['platform']=='ESP32':
        from peripheral_boards import validate,profiles as known_profiles
        validate(profile['hardware'])
        if profile['hardware']['id']!=profile['id'] or profile['hardware']['platform']!=profile['platform']:raise ValueError('Hardware identity mismatch')
        known=next((x for x in known_profiles().values() if x['platform']==profile['platform'] and x['chip']==profile['chip']),None)
        if not known or profile['hardware']['chip']!=profile['chip']:raise ValueError('MCU needs an SDK backend update')
        if profile['platform']=='STM32':
            for key in ['family','define','cpu','ramBase','ramBytes','flashBytes','clockHz']:
                if profile['hardware'][key]!=known[key]:raise ValueError('Profile exceeds or changes qualified MCU capabilities: '+key)
            if profile['memory']!={'flashBytes':known['flashBytes'],'ramBytes':known['ramBytes']}:raise ValueError('Declared memory differs from qualified chip')
        elif profile['memory']['ramBytes']!=512*1024 or profile['memory']['flashBytes']!=8*1024*1024:raise ValueError('This ESP backend currently qualifies 8 MiB C6 modules')
    elif profile['platform']=='RP2354':
        from board_profiles import validate
        validate(profile['hardware'])
        if profile['memory']['flashBytes']!=profile['hardware']['flashBytes'] or profile['memory']['ramBytes']!=520*1024:raise ValueError('RP2350 memory mismatch')
    elif profile['platform']=='NRF54L15':
        if profile['chip']!='nRF54L15' or profile['hardware']!={'sourceProfile':'nrf54l15dk'} or profile['memory']!={'flashBytes':1524*1024,'ramBytes':256*1024}:raise ValueError('Unsupported nRF54 chip/Zephyr board layout')
    if not profile['connections'] or any(x.get('kind') not in ['stlink-swd','jlink-swd','uf2','usb-agent','esp-usb-jtag','esp-rom-uart'] for x in profile['connections']):raise ValueError('Unsupported connection')
    if any('externalProbe' in x and type(x['externalProbe'])!=bool for x in profile['connections']):raise ValueError('externalProbe must be a boolean')
    return profile
def registry_path(source,name):
    """Accept portable registry names and reject Windows drive/device aliases."""
    if not isinstance(name,str) or not re.fullmatch(r'[a-z0-9][a-z0-9._-]*(/[a-z0-9][a-z0-9._-]*)*\.json',name):raise ValueError('Unsafe profile path')
    rel=PureWindowsPath(name)
    if rel.drive or rel.root or any(part.endswith('.') or part.split('.')[0] in {'con','prn','aux','nul',*[f'com{i}' for i in range(1,10)],*[f'lpt{i}' for i in range(1,10)]} for part in name.split('/')):raise ValueError('Unsafe profile path')
    root=Path(source).resolve();target=root.joinpath(*name.split('/'))
    if not target.resolve().is_relative_to(root):raise ValueError('Unsafe profile path')
    return target

def index(source=ROOT/'boards/registry'):
    data=json.loads((Path(source)/'index.json').read_text(encoding='utf-8'))
    if data.get('format')!=1 or not isinstance(data.get('profiles'),list):raise ValueError('Invalid registry index')
    identities=set()
    for r in data['profiles']:
        key=(r['id'],r['version'],r['revision'])
        if key in identities or not re.fullmatch(r'[0-9a-f]{64}',r['sha256']):raise ValueError('Duplicate or invalid registry entry')
        identities.add(key)
        registry_path(source,r['path'])
    return data
def selectable(source=ROOT/'boards/registry'):
    """Latest public board revisions; historical/development profiles stay lockable."""
    data=index(source)
    allowed=data.get('selectable',index()['selectable'])
    if not isinstance(allowed,list) or any(not isinstance(v,str) for v in allowed) or len(set(allowed))!=len(allowed):raise ValueError('Invalid selectable board list')
    rows=[]
    for board in allowed:
        matches=[r for r in data['profiles'] if r['id']==board]
        if not matches:continue
        latest=max((r['version'] for r in matches),key=lambda v:tuple(map(int,v.split('.'))))
        rows.extend(r for r in matches if r['version']==latest)
    return rows

def select(board,version=None,revision=None,source=ROOT/'boards/registry'):
    matches=[r for r in index(source)['profiles'] if r['id']==board and (not version or r['version']==version) and (not revision or r['revision']==revision)]
    if matches and not version:
        latest=max((r['version'] for r in matches),key=lambda s:tuple(map(int,s.split('.'))))
        matches=[r for r in matches if r['version']==latest]
    if len(matches)!=1:raise ValueError('Choose an exact board/version/revision from the registry')
    row=matches[0];raw=registry_path(source,row['path']).read_bytes()
    if len(raw)>1024*1024:raise ValueError('Oversized profile')
    p=check(json.loads(raw))
    if sha(p)!=row['sha256'] or (p['id'],p['version'],p['revision'])!=(row['id'],row['version'],row['revision']):raise ValueError('Profile hash/identity mismatch')
    return p
