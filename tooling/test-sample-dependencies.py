"""Offline negative contracts for pinned Samples source dependency resolution."""
import argparse,hashlib,json
from pathlib import Path
from sample_dependencies import resolve,prepare_sources
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True)
a=p.parse_args();out=a.output.resolve();repo=Path(__file__).resolve().parents[1]
if out.is_relative_to(repo):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);cache=out/'cache';locks=out/'locks';locks.mkdir(exist_ok=True)
files=[]
for name,text in [('LICENSE.md','MIT fixture'),('devices/Button/Button.cs','namespace Iot.Device.Button {}')]:
    data=text.encode();target=cache/'iot'/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
    files.append({'path':name,'bytes':len(data),'sha256':hashlib.sha256(data).hexdigest()})
lock={'repositories':[{'id':'iot','repository':'test/fixture','commit':'0'*40,'licensePath':'LICENSE.md','files':files}]}
(locks/'nanoframework-events.lock.json').write_text(json.dumps(lock))
assert resolve(['Unknown.Library'],locks,cache,True)==[]
rows=resolve(['Iot.Device.Button, Version=1.0.0.0','Iot.Device.Button'],locks,cache,True)
assert len(rows)==1 and len(rows[0]['sources'])==1 and len(rows[0]['repositories'][0]['files'])==2
# Transitive driver dependencies are real separate source closures, not silently
# supplied by desktop System.*. A missing required closure must fail offline.
def fixture(filename,path):
    data=b'fixture';target=cache/'iot'/path;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
    r=json.loads(json.dumps(lock));r['repositories'][0]['files']=[files[0],{'path':path,'bytes':len(data),'sha256':hashlib.sha256(data).hexdigest()}]
    (locks/filename).write_text(json.dumps(r))
fixture('nanoframework-buzzer-am2320.lock.json','devices/Buzzer/Buzzer.cs')
try:resolve(['Iot.Device.Buzzer'],locks,cache,True)
except FileNotFoundError:pass
else:raise AssertionError('Missing transitive dependency ignored')
fixture('nanoframework-hcsr04.lock.json','devices/System.Device.Model/InterfaceAttribute.cs')
dependencies=resolve(['Iot.Device.Buzzer'],locks,cache,True)
assert {d['assembly'] for d in dependencies}=={'Iot.Device.Buzzer','System.Device.Model'}
assert next(d for d in dependencies if d['assembly']=='Iot.Device.Buzzer')['requires']==['System.Device.Model']
target=cache/'iot/devices/Button/Button.cs';target.write_bytes(b'tampered')
try:resolve(['Iot.Device.Button'],locks,cache,True)
except ValueError:pass
else:raise AssertionError('Tampered dependency accepted')
target.write_bytes(b'namespace Iot.Device.Button {}')
files[1]['path']='../escape.cs';(locks/'nanoframework-events.lock.json').write_text(json.dumps(lock))
try:resolve(['Iot.Device.Button'],locks,cache,True)
except ValueError:pass
else:raise AssertionError('Missing source closure accepted')
original=out/'original/OutputHelper.cs';original.parent.mkdir(exist_ok=True);original.write_text('System.Console.Write(message); System.Console.WriteLine(message);')
before=original.read_bytes();compiled,adjustments=prepare_sources('nanoFramework.TestFramework',[original],out/'qualified')
assert original.read_bytes()==before and len(adjustments)==1 and adjustments[0]['replacements']==2
assert Path(compiled[0]).read_text().count('global::System.Console.')==2
assert adjustments[0]['originalSha256']==hashlib.sha256(before).hexdigest()
assert prepare_sources('Another.Library',[original],out/'unused')==([str(original)],[])
original.write_text('System.Console.Write(message);')
try:prepare_sources('nanoFramework.TestFramework',[original],out/'bad-qualified')
except ValueError:pass
else:raise AssertionError('Unexpected qualification input accepted')
(out/'report.json').write_text(json.dumps({'result':'pass','checks':10,'hardwareAccessed':False})+'\n')
