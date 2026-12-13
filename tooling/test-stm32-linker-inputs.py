"""Pinned linker offline/cache corruption contracts; network is always mocked."""
import argparse,hashlib,io,json
from pathlib import Path
from unittest.mock import patch
from stm32_linker_inputs import obtain

p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(Path(__file__).resolve().parents[1]) or out.exists():p.error('Use a new external directory')
out.mkdir(parents=True);cache=out/'cache';cache.mkdir();data=b'checked linker bytes\n'
item={'chip':'G491RE','bytes':len(data),'sha256':hashlib.sha256(data).hexdigest(),'repository':'example/repo','commit':'pinned','path':'script.ld'};checks=[]
def refuse(name,action):
    try:action()
    except ValueError:checks.append(name);return
    raise AssertionError(name+' accepted')
with patch('stm32_linker_inputs.urllib.request.urlopen') as network:
    refuse('missing offline input',lambda:obtain(item,out/'missing.ld',cache,True))
    (cache/'G491RE.ld').write_bytes(data)
    assert obtain(item,out/'good.ld',cache,True)==data
    assert obtain(item,out/'good.ld',None,True)==data
    (cache/'G491RE.ld').write_bytes(b'corrupt')
    refuse('bad cache, no network fallback',lambda:obtain(item,out/'bad.ld',cache,False))
    (out/'good.ld').write_bytes(b'corrupt')
    refuse('bad output, no cache fallback',lambda:obtain(item,out/'good.ld',cache,False))
    network.assert_not_called()
with patch('stm32_linker_inputs.urllib.request.urlopen',return_value=io.BytesIO(data)) as network:
    assert obtain(item,out/'download.ld')==data;network.assert_called_once()
with patch('stm32_linker_inputs.urllib.request.urlopen',return_value=io.BytesIO(b'corrupt')):
    refuse('bad download',lambda:obtain(item,out/'download-bad.ld'))
    assert not (out/'download-bad.ld').exists()
(out/'report.json').write_text(json.dumps({'result':'pass','refused':checks,'cacheAndExistingOutputVerified':True,'mockedDownloadVerified':True,'networkAccessed':False},indent=2)+'\n')
print('PASS pinned linker cache/offline/download and corruption contracts')
