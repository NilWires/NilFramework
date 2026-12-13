"""Validate generated board inputs before the project SDK builds any C code."""
import hashlib
from pathlib import Path
from board_profiles import REPO,load,validate,render,require,obj,generator_hash

def validated_directory(directory):
    directory=Path(directory).resolve();manifest=load(directory/'board.manifest.json')
    keys='schemaVersion generatorSha256 boardId profile hardwareValidated sourceSha256 chipSha256 claims files'.split()
    obj(manifest,keys,'generated board manifest',keys)
    require(type(manifest['schemaVersion'])==int and manifest['schemaVersion'] in [1,2],'Unsupported generated board schema')
    profile,chip,claims=validate(manifest['profile']);expected=render(profile,chip)
    require(manifest['schemaVersion']==profile['schemaVersion'],'Generated board schema/profile mismatch')
    require(manifest['generatorSha256']==generator_hash(profile),'Generated board uses a different generator; regenerate the profile')
    require(manifest['chipSha256']==hashlib.sha256((REPO/'boards/chips'/(profile['chip'].lower()+'.json')).read_bytes()).hexdigest(),'Generated board uses different chip data; regenerate the profile')
    require(manifest['claims']=={str(n):role for n,role in sorted(claims.items())},'Generated board pin claims mismatch')
    require(manifest.get('boardId')==profile['id'],'Generated board ID mismatch')
    require(manifest.get('files',{}).keys()==expected.keys(),'Generated board file set mismatch')
    for name,text in expected.items():
        data=text.encode('utf-8');digest=hashlib.sha256(data).hexdigest()
        require(manifest['files'][name]==digest and (directory/name).is_file() and (directory/name).read_bytes()==data,'Generated board content mismatch: '+name+'; regenerate the profile')
    return {'directory':str(directory),'id':profile['id'],'chip':profile['chip'],'package':profile['package'],'platform':profile.get('platform','RP2354'),'sourceSha256':manifest['sourceSha256'],'manifestSha256':hashlib.sha256((directory/'board.manifest.json').read_bytes()).hexdigest()}
