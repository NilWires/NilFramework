"""Observe an explicitly selected board's already flashed system smoke image."""
import argparse,json,re,time
from pathlib import Path
import serial
from serial.tools import list_ports
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--port',required=True);p.add_argument('--serial',required=True);p.add_argument('--output',required=True,type=Path);p.add_argument('--duration',type=int,default=120)
a=p.parse_args();out=a.output.resolve();repo=Path(__file__).resolve().parents[1]
if out.is_relative_to(repo) or out.exists():p.error('Use a fresh external evidence directory')
if a.duration<20 or a.duration>43200:p.error('Duration must be 20..43200 seconds')
ports=[v for v in list_ports.comports() if v.device.lower()==a.port.lower() and (v.serial_number or '').lower()==a.serial.lower()]
if len(ports)!=1:p.error('Selected port does not match the explicitly supplied serial')
out.mkdir(parents=True);rows=[];started=time.time();report={'result':'running','hardwareValidated':False,'port':a.port,'serial':a.serial}
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n')
pattern=re.compile(r'^NILFRAMEWORK_SYSTEM result=(-?\d+) status=(\d+) gc=(\d+) before=(\d+) live=(\d+) objects=(\d+) allocations=(\d+) collections=(\d+)$')
try:
 with serial.Serial(a.port,115200,timeout=.3,write_timeout=2) as port,(out/'usb.log').open('w',encoding='utf-8') as log:
  until=time.monotonic()+a.duration;progress=time.monotonic()+30
  while time.monotonic()<until:
   line=port.readline().decode('utf-8',errors='replace').strip()
   if line:
    log.write(line+'\n');log.flush();match=pattern.fullmatch(line)
    if match:
     result,status,gc,before,live,objects,allocations,collections=map(int,match.groups())
     assert result==255 and status==0 and gc==0,(line,'application/GC failure')
     assert before>live and collections>0 and allocations>0,(line,'GC did not reclaim garbage')
     row={'utc':time.time(),'result':result,'status':status,'beforePayload':before,'livePayload':live,'objects':objects,'allocations':allocations,'collections':collections};rows.append(row)
     if len(rows)>1:assert all(row[k]==rows[0][k] for k in ['livePayload','objects','allocations','collections']),'Non-steady resources between fresh contexts'
    elif rows:raise AssertionError('Unexpected USB output: '+line)
   if time.monotonic()>=progress:print('USB system smoke:',len(rows),'successful entries',flush=True);progress+=30
 assert len(rows)>=a.duration//2,('Too few reports',len(rows))
 report.update(result='pass',hardwareValidated=True,durationSeconds=time.time()-started,entries=len(rows),resources=rows[-1],scope='Fresh contexts; real C# calendar/UTF-8/native integers/enum/cancellation/Task and full GC; GPIO signals not exercised; no heap/stack peak claim')
except Exception as error:
 report.update(result='fail',hardwareValidated=True,error=str(error),entries=len(rows));raise
finally:
 (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');(out/'records.json').write_text(json.dumps(rows,indent=2)+'\n')
print('PASS real USB system smoke',len(rows),'entries',flush=True)
