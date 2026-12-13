"""Provide the HTTP client sources to a project that sets NilFrameworkHttp.

The client is the pinned nanoFramework System.Net.Http client (MIT). Its files are
downloaded one by one at the locked commit into a cache of the user, checked against the
hashes of the lock on every build, adapted by http_sources.py and written to the folder
the project compiles from. Nothing of it is part of the repository or of the SDK.
"""
import hashlib,json,os
from pathlib import Path

LOCK='tests/compatibility/nanoframework-http-client.lock.json'

def cache_root():
    """The same folder the device tool uses for what it downloads."""
    cache=os.environ.get('NILFRAMEWORK_CACHE')
    if cache:return Path(cache)
    local=os.environ.get('LOCALAPPDATA')
    return (Path(local) if local else Path.home()/'.cache')/'NilFramework'

def provide(root,destination,pinned=None):
    from http_sources import prepare
    from pinned_sources import materialize
    lock=json.loads((Path(root)/LOCK).read_text(encoding='utf-8'))
    pinned=Path(pinned) if pinned else cache_root()/'sources'/'pinned'
    try:sources=materialize(lock,pinned)
    except OSError as error:
        raise RuntimeError('NilFrameworkHttp: the pinned HTTP client sources could not be downloaded to '+str(pinned)+' ('+str(error)+'). They come from github.com/'+lock['repositories'][0]['repository']+' at commit '+lock['repositories'][0]['commit']) from error
    destination=Path(destination);staging=destination/'.adapted';destination.mkdir(parents=True,exist_ok=True)
    compiled,changes=prepare(sources,staging)
    names=set();files=[]
    for source in map(Path,compiled):
        if source.name in names:raise RuntimeError('Two HTTP client sources share the name '+source.name)
        names.add(source.name);data=source.read_bytes();target=destination/source.name
        # Unchanged files keep their time stamp, so an incremental C# build stays incremental.
        if not target.exists() or target.read_bytes()!=data:target.write_bytes(data)
        files.append({'name':source.name,'sha256':hashlib.sha256(data).hexdigest()})
    for stale in destination.glob('*.cs'):
        if stale.name not in names:stale.unlink()
    for adapted in staging.glob('*'):adapted.unlink()
    staging.rmdir()
    repository=lock['repositories'][0]
    notice=destination/'NOTICE.txt'
    text='HTTP client sources of '+repository['repository']+' at commit '+repository['commit']+' ('+repository['license']+' license, see '+repository['licensePath']+' of that repository).\nPrepared by the NilFramework build; changes are listed in adaptations.json. Do not edit: the build rewrites this folder.\n'
    if not notice.exists() or notice.read_text(encoding='utf-8')!=text:notice.write_text(text,encoding='utf-8')
    record={'repository':repository['repository'],'commit':repository['commit'],'license':repository['license'],'files':len(files),
            'adaptations':[{'file':Path(c['original']).name,'originalSha256':c['originalSha256'],'compiledSha256':c['compiledSha256'],'changes':c['changes']} for c in changes]}
    text=json.dumps(record,indent=2)+'\n';listing=destination/'adaptations.json'
    if not listing.exists() or listing.read_text(encoding='utf-8')!=text:listing.write_text(text,encoding='utf-8')
    return record
