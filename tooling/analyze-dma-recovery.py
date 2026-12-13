"""Validate real USB recovery evidence and summarize on-device DWT benchmarks."""
import argparse,json,re,statistics
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--capture',required=True,type=Path);a=p.parse_args()
folder=a.capture;status=json.loads((folder/'capture-status.json').read_text(encoding='utf-8-sig'))
records=json.loads((folder/'timestamps.json').read_text(encoding='utf-8-sig'))
recovery=re.compile(r'^NilFramework SpiDmaRecovery iteration=(\d+) result=0 cancel=1 timeout=1 dispose=1 restart=3 releases=6 dma_tx=1 dma_rx=1 handles=0 stopped=1 heap=(\d+) objects=(\d+) largest=(\d+) stable=1 stress=([01]) exception=0 gc=0 errors=0 PASS$')
perf=re.compile(r'^NilFramework Perf iteration=(\d+) kind=([0-7]) n=(\d+) cycles=(\d+) value=(\d+) cpu_hz=(\d+) PASS$')
errors=list(status['errors']);rows=[];groups={}
for record in records:
    line=record['line'];m=recovery.fullmatch(line)
    if m:
        i,heap,objects,largest,stress=map(int,m.groups())
        if stress!=(i&1):errors.append('stress mismatch '+str(i))
        rows.append({'iteration':i,'heap':heap,'objects':objects,'largest':largest,'stress':stress,'seconds':record['seconds']})
        continue
    m=perf.fullmatch(line)
    if m:
        i,kind,n,cycles,value,hz=map(int,m.groups());group=groups.setdefault(i,{})
        if kind in group or n!=(200000 if kind<3 else 10000) or not cycles or hz!=150000000:errors.append('invalid benchmark '+line)
        group[kind]={'n':n,'cycles':cycles,'value':value,'hz':hz}
        continue
    errors.append('unexpected/failed line '+line)
span=rows[-1]['seconds']-rows[0]['seconds'] if len(rows)>1 else 0
if len(rows)<60 or span<60:errors.append('need >=60s of consecutive recovery PASS')
if rows and [r['iteration'] for r in rows]!=list(range(rows[0]['iteration'],rows[-1]['iteration']+1)):errors.append('iteration gap/reset')
heaps={(r['heap'],r['objects'],r['largest']) for r in rows}
if len(heaps)!=1:errors.append('managed heap is not stable')
if {r['stress'] for r in rows}!={0,1}:errors.append('both GC modes required')
complete=[g for g in groups.values() if set(g)==set(range(8))]
for i,g in groups.items():
    if rows and rows[0]['iteration']<i<rows[-1]['iteration'] and len(g)!=8:errors.append('incomplete interior benchmark group '+str(i))
if len(complete)<3:errors.append('need >=3 complete benchmark groups')
for g in complete:
    if len({g[k]['value'] for k in range(3)})!=1 or any(g[k]['value']!=1 for k in range(3,8)):errors.append('benchmark checksum/readback mismatch')
names=['compute_csharp_llvm_o2','compute_c_clang_o2','compute_c_gcc_o3','gpio_csharp_api','gpio_c_clang_adapter','gpio_c_gcc_adapter','gpio_c_sdk_raw','gpio_csharp_pinvoke']
bench={}
for kind,name in enumerate(names):
    values=[g[kind]['cycles']/g[kind]['n'] for g in complete]
    if not values:continue
    median=statistics.median(values)
    bench[name]={'samples':len(values),'medianCyclesPerOperation':median,'minCyclesPerOperation':min(values),'maxCyclesPerOperation':max(values),'operationsPerSecond':150000000/median}
    if kind>=3:bench[name]['estimatedSquareWaveHz']=75000000/median
report={'hardwareValidated':not errors,'scope':'Real SPI DMA cancel/timeout/dispose/restart and heap/channel/handle stability; DWT CPU kernel and GPIO comparison','port':status['port'],'captureDurationSeconds':status['durationSeconds'],'observedSpanSeconds':span,'rounds':len(rows),'firstIteration':rows[0]['iteration'] if rows else None,'lastIteration':rows[-1]['iteration'] if rows else None,'explicitCancels':len(rows),'implicitDisposeCancels':len(rows),'timeouts':len(rows),'successfulRestarts':3*len(rows),'comparedBytes':3075*len(rows),'releasedOperations':6*len(rows),'normalGcRounds':sum(r['stress']==0 for r in rows),'stressGcRounds':sum(r['stress']==1 for r in rows),'stableHeap':dict(zip(('allocatedPayloadBytes','objects','largestFreePayloadBytes'),next(iter(heaps)))) if len(heaps)==1 else None,'benchmark':bench,'benchmarkScope':'DWT cycles at SDK-reported 150MHz; IRQs masked only in each timed kernel, DMA idle, no allocations/GC inside timed loops; C# LLVM20 O2, same C Clang20 O2 and GCC14 O3; GPIO SDK raw is a lower-level baseline; rates are cycle estimates, not oscilloscope measurements','errors':errors}
(folder/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
print(json.dumps(report,indent=2))
raise SystemExit(0 if not errors else 1)
