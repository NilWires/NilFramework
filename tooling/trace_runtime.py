"""Optional ABI-5 diagnostic build overlay; never edits the baseline runtime."""
import hashlib,json
from pathlib import Path

def prepare(repo,output):
    repo=Path(repo);output=Path(output).resolve()
    if output.is_relative_to(repo):raise ValueError('Runtime overlays must stay outside the checkout')
    output.mkdir(parents=True,exist_ok=True)
    lock=json.loads((repo/'tests/compatibility/stacktrace-runtime.lock.json').read_text())
    texts={}
    for name,digest in lock.items():
        data=(repo/'runtime/src'/name).read_bytes().replace(b'\r\n',b'\n')
        if hashlib.sha256(data).hexdigest()!=digest:raise ValueError('Review trace overlay against changed runtime: '+name)
        texts[name]=data.decode('utf-8')
    def replace(name,old,new):
        if texts[name].count(old)!=1:raise ValueError('Trace overlay anchor is not unique: '+name+' '+old[:60])
        texts[name]=texts[name].replace(old,new)
    for name in ['heap.c','exceptions.c']:
        replace(name,'#include "runtime_internal.h"','#include "runtime_internal.h"\n#include "nilframework_stacktrace.h"')
    replace('heap.c','HaStatus ha_collect(HaContext *c)',
        'const uint32_t hex_trace_profile_abi5=5;\n'
        'static int trace_live(HaContext *c,HaObject *object){if(object==&c->emergency_oom.header || object==(HaObject *)&c->oom_message)return 1;HaBlock *b=find_object(c,object);return b && (b->flags & BLOCK_MARKED);}\n'
        'static void trace_keep(HaContext *c,HaObject *object){HaBlock *b=find_object(c,object);if(b)b->flags|=BLOCK_MARKED;}\n'
        'HaStatus ha_collect(HaContext *c)')
    replace('heap.c','        status = mark(c,h->object,&work); if (status != HA_OK) goto done;',
        '        if(h->object && find_object(c,h->object) && hex_trace_handle(h))continue;\n'
        '        status = mark(c,h->object,&work); if (status != HA_OK) goto done;')
    anchor='    for (HaBlock *b = c->first; b; b = b->next) {\n        if ((b->flags & BLOCK_ALLOCATED) && !(b->flags & BLOCK_MARKED))'
    replace('heap.c',anchor,'    hex_trace_collect(c,trace_live,trace_keep);\n'+anchor)
    replace('exceptions.c','    HaContext *volatile context_marker=c;',
        '    hex_trace_thrown(c,exception,phase);\n    HaContext *volatile context_marker=c;')
    texts['heap.c']+='\n#include "heap_diagnostics.inc"\n'
    for name,text in texts.items():
        path=output/name
        if not path.exists() or path.read_text(encoding='utf-8')!=text:path.write_text(text,encoding='utf-8')
    (output/'overlay.json').write_text(json.dumps({'runtimeAbi':5,'baselineModified':False,'sourceHashes':lock,'generatedHashes':{name:hashlib.sha256(text.encode('utf-8')).hexdigest() for name,text in texts.items()}},indent=2)+'\n')
    return {name:output/name for name in texts}
