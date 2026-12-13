"""Validate registry data/hash contracts; no SDK, network or board access."""
import argparse,hashlib,json,re,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parent
def canonical(p):return (json.dumps(p,sort_keys=True,separators=(',',':'),ensure_ascii=False)+'\n').encode()
def validate():
    data=json.loads((ROOT/'index.json').read_text(encoding='utf-8'));assert data['format']==1
    keys=set()
    for row in data['profiles']:
        key=(row['id'],row['version'],row['revision']);assert key not in keys,'Duplicate profile';keys.add(key)
        assert re.fullmatch('[A-Za-z0-9_.-]+',row['id']) and re.fullmatch(r'\d+\.\d+\.\d+',row['version'])
        relative=Path(row['path']);assert not relative.is_absolute() and '..' not in relative.parts and '\\' not in row['path'] and ':' not in row['path']
        p=json.loads((ROOT/relative).read_text(encoding='utf-8'));assert len(canonical(p))<1024*1024
        assert p['format']==1 and (p['id'],p['version'],p['revision'])==key
        # 'pinout' (the connector map shown by the tools) is optional.
        assert set(p)-{'pinout'}==set('format id version revision platform chip memory hardware build connections'.split())
        assert hashlib.sha256(canonical(p)).hexdigest()==row['sha256'],'Profile hash mismatch'
        assert p['platform'] in ['RP2354','STM32','ESP32','NRF54L15']
        assert all(type(x)==int and x>0 for x in p['memory'].values())
        assert p['connections'] and all(x['kind'] in ['stlink-swd','jlink-swd','uf2','usb-agent','esp-usb-jtag','esp-rom-uart'] for x in p['connections'])
        def tokens(v,key=''):
            if isinstance(v,dict):
                for k,x in v.items():tokens(x,k)
            elif isinstance(v,list):
                for x in v:tokens(x,key)
            elif isinstance(v,str) and key!='description':assert re.fullmatch(r'[A-Za-z0-9_.:/,+ -]{0,300}',v),'Non-data profile content'
        tokens(p['hardware'])
    # 'selectable' names the boards offered for new projects; without it the SDK's own list applies.
    if 'selectable' in data:
        offered=data['selectable'];assert isinstance(offered,list) and all(isinstance(x,str) for x in offered) and len(set(offered))==len(offered),'Invalid selectable list'
        assert set(offered)<={row['id'] for row in data['profiles']},'A selectable board has no profile'
    return data
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--base');args=parser.parse_args();data=validate()
    if args.base and args.base!='0'*40:
        assert re.fullmatch('[0-9a-f]{40}',args.base)
        prior=json.loads(subprocess.check_output(['git','-C',str(ROOT),'show',args.base+':boards/registry/index.json']))
        current={(r['id'],r['version'],r['revision']):r for r in data['profiles']}
        for row in prior['profiles']:assert current.get((row['id'],row['version'],row['revision']))==row,'Published profile versions are immutable'
    print('PASS',len(data['profiles']),'profiles; data/hash/path/version contracts')
