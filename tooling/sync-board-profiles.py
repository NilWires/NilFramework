"""Generate/check the immutable registry view of the unified G491 source."""
import argparse,json
from board_source import ROOT,profile
from device_profiles import canonical,sha,check

def sync(write=False):
    p=check(profile());target=ROOT/'boards/registry/profiles/nucleo-g491re.json'
    index_file=ROOT/'boards/registry/index.json';index=json.loads(index_file.read_text())
    rows=[dict(row) for row in index['profiles']]
    for row in rows:
        if row['id']=='nucleo-g491re' and row['version']=='1.0.0':row['path']='profiles/nucleo-g491re-1.0.0.json'
    existing=next((r for r in rows if r['id']==p['id'] and r['version']==p['version'] and r['revision']==p['revision']),None)
    if existing and existing['sha256']!=sha(p):raise ValueError('Published profile versions are immutable; bump the canonical profile version.')
    row={'id':p['id'],'version':p['version'],'revision':p['revision'],'path':f"profiles/nucleo-g491re-{p['version']}.json",'sha256':sha(p)}
    rows=[r for r in rows if not (r['id']==p['id'] and r['version']==p['version'] and r['revision']==p['revision'])]+[row]
    index['profiles']=rows
    expected={target:canonical(p),ROOT/'boards/registry'/row['path']:canonical(p),index_file:(json.dumps(index,indent=2)+'\n').encode()}
    stale=[str(path.relative_to(ROOT)) for path,data in expected.items() if not path.exists() or path.read_bytes()!=data]
    if write:
        for path,data in expected.items():path.write_bytes(data)
    elif stale:raise ValueError('Generated board snapshots are stale: '+', '.join(stale)+'. Run tooling/sync-board-profiles.py --write.')
    return {'result':'pass','source':'boards/nucleo-g491re.json','version':p['version'],'profileSha256':sha(p),'hardwareAccessed':False}

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--write',action='store_true');args=parser.parse_args()
    print(json.dumps(sync(args.write),indent=2))
