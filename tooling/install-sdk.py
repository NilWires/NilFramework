"""Verify/install a private SDK directory without modifying PATH or machine settings."""
import argparse,hashlib,json,os,re,shutil
from pathlib import Path,PurePosixPath

def verify(source):
    source=source.resolve()
    manifest=json.loads((source/'sdk-manifest.json').read_text(encoding='utf-8'))
    if manifest.get('format')!=1 or not isinstance(manifest.get('files'),dict):raise ValueError('Unsupported SDK manifest')
    for name,digest in manifest['files'].items():
        path=PurePosixPath(name)
        if not name or path.is_absolute() or any(x in ('..','.') for x in path.parts) or '\\' in name or ':' in name:raise ValueError('Unsafe manifest path: '+name)
        target=source.joinpath(*path.parts)
        if not target.resolve().is_relative_to(source) or any(p.is_symlink() for p in [target,*target.parents] if p!=source.parent):raise ValueError('Linked SDK input: '+name)
        if not re.fullmatch('[0-9a-f]{64}',digest) or hashlib.sha256(target.read_bytes()).hexdigest()!=digest:raise ValueError('SDK hash mismatch: '+name)
    return manifest

def install(source,destination):
    source=source.resolve();destination=destination.resolve();manifest=verify(source)
    if destination==source or destination.is_relative_to(source) or source.is_relative_to(destination):raise ValueError('SDK source and destination overlap')
    if destination.exists() and (not destination.is_dir() or any(destination.iterdir())):raise ValueError('Installation destination must be new or empty')
    # Build the installation beside the destination and move it into place when it
    # is complete and verified, so an interrupted install leaves nothing behind.
    staging=destination.with_name(destination.name+'.partial')
    if staging.exists():shutil.rmtree(staging)
    try:
        staging.mkdir(parents=True)
        for name in [*manifest['files'],'sdk-manifest.json']:
            target=staging/name;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source/name,target)
        verify(staging)
        (staging/'nilframework-install.json').write_text(json.dumps({'format':1,'baseCommit':manifest['baseCommit'],'machineSettingsChanged':False,'manifestSha256':hashlib.sha256((staging/'sdk-manifest.json').read_bytes()).hexdigest()},indent=2)+'\n',encoding='utf-8')
        if destination.exists():destination.rmdir()
        os.replace(staging,destination)
    except BaseException:
        shutil.rmtree(staging,ignore_errors=True);raise
    return destination

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('action',choices=['verify','install']);p.add_argument('--source',type=Path,required=True);p.add_argument('--destination',type=Path);a=p.parse_args()
    if a.action=='install':
        if not a.destination:p.error('--destination required')
        print(install(a.source,a.destination))
    else:print('PASS SDK manifest:',len(verify(a.source)['files']),'files')
if __name__=='__main__':main()
