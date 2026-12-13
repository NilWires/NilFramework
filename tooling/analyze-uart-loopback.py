"""Validate consecutive physical UART/SerialPort loopback USB results."""
import argparse,json,re
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--capture',type=Path,required=True);a=p.parse_args()
status=json.loads((a.capture/'capture-status.json').read_text(encoding='utf-8-sig'))
records=json.loads((a.capture/'timestamps.json').read_text(encoding='utf-8-sig'))
pattern=re.compile(r'^NilFramework UartHardwareLoopback iteration=(\d+) checks=255/255 stress=([01]) exception=0 roots=1 gc=0 heap=(\d+) objects=(\d+) largest=(\d+) stable=1 uart_init=0 cleanup=0 PASS$')
errors=list(status['errors']);rows=[]
for record in records:
 match=pattern.fullmatch(record['line'])
 if not match:errors.append('Unexpected/failed output: '+record['line']);continue
 iteration,stress,heap,objects,largest=map(int,match.groups())
 if stress!=iteration%2:errors.append('GC mode/iteration mismatch')
 rows.append(dict(iteration=iteration,stress=stress,heap=heap,objects=objects,largest=largest,seconds=record['seconds']))
span=rows[-1]['seconds']-rows[0]['seconds'] if len(rows)>1 else 0
required_span=max(60,status['durationSeconds']-5)
max_gap=max((rows[i]['seconds']-rows[i-1]['seconds'] for i in range(1,len(rows))),default=0)
if len(rows)<30 or span<required_span:errors.append('Require consecutive PASS coverage of the requested capture, with at most five seconds total margin')
if rows and (rows[0]['seconds']>5 or status['durationSeconds']-rows[-1]['seconds']>5):errors.append('Missing results at the start or end of capture')
if max_gap>5:errors.append('USB result arrival gap exceeded five seconds; inspect host/device timing')
if rows and [r['iteration'] for r in rows]!=list(range(rows[0]['iteration'],rows[-1]['iteration']+1)):errors.append('Iteration gap/reset')
if {r['stress'] for r in rows}!={0,1}:errors.append('Both GC modes are required')
heaps={(r['heap'],r['objects'],r['largest']) for r in rows}
if len(heaps)!=1:errors.append('Post-GC heap drift')
report=dict(hardwareValidated=not errors,scope='Physical UART1 TX4 to RX5 via managed COM1: 115200 8N1, binary bytes, UTF8 line, DataReceived, unsubscribe, read timeout, stale stream and reopen, UART deinit; normal/stress GC',port=status['port'],captureDurationSeconds=status['durationSeconds'],observedSpanSeconds=span,rounds=len(rows),firstIteration=rows[0]['iteration'] if rows else None,lastIteration=rows[-1]['iteration'] if rows else None,normalGcRounds=sum(r['stress']==0 for r in rows),stressGcRounds=sum(r['stress']==1 for r in rows),stableHeap=dict(zip(['allocatedPayloadBytes','objects','largestFreePayloadBytes'],next(iter(heaps)))) if len(heaps)==1 else None,errors=errors)
report.update(requiredObservedSpanSeconds=required_span,maxArrivalGapSeconds=max_gap,firstRecordSeconds=rows[0]['seconds'] if rows else None,lastRecordSeconds=rows[-1]['seconds'] if rows else None)
(a.capture/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2));raise SystemExit(0 if not errors else 1)
