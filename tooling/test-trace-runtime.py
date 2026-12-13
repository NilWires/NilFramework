"""Fail-closed diagnostic overlay and cache contracts; no hardware."""
import argparse,json,shutil
from pathlib import Path
from interop_models import REPO
from trace_runtime import prepare
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
sources={name:(REPO/'runtime/src'/name).read_bytes() for name in ['heap.c','exceptions.c','runtime_internal.h']}
paths=prepare(REPO,out/'overlay');stamps={name:path.stat().st_mtime_ns for name,path in paths.items()}
prepare(REPO,out/'overlay')
assert all(path.stat().st_mtime_ns==stamps[name] for name,path in paths.items())
assert all((REPO/'runtime/src'/name).read_bytes()==value for name,value in sources.items())
assert 'hex_trace_collect(c,trace_live,trace_keep)' in paths['heap.c'].read_text()
assert 'hex_trace_thrown(c,exception,phase)' in paths['exceptions.c'].read_text()
fake=out/'stale-input';(fake/'runtime/src').mkdir(parents=True,exist_ok=True);(fake/'tests/compatibility').mkdir(parents=True,exist_ok=True)
for name,value in sources.items():(fake/'runtime/src'/name).write_bytes(value)
shutil.copy2(REPO/'tests/compatibility/stacktrace-runtime.lock.json',fake/'tests/compatibility/stacktrace-runtime.lock.json')
(fake/'runtime/src/heap.c').write_bytes(sources['heap.c']+b'/* changed input */')
try:prepare(fake,out/'refused-overlay')
except ValueError as error:assert 'changed runtime' in str(error)
else:raise AssertionError('stale runtime accepted')
assert not (out/'refused-overlay/heap.c').exists()
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'baselineUnchanged':True,'stableCacheInputs':True,'staleInputRejected':True,'hardwareAccessed':False},indent=2)+'\n')
print('PASS trace overlay baseline/cache/stale-input contracts')
