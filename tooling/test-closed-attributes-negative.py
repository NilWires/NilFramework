"""Refusals must preserve originals and leave no partial generated artifacts."""
import argparse,hashlib,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ['input','helper','tool','output']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();a.output.mkdir(parents=True,exist_ok=True)
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
original={str(x):digest(x) for x in [a.input,a.helper]};checks=[]
base={'format':1,'inputSha256':digest(a.input),'types':['Reflection.CustomAttributes.MyClass1']}
def reject(name,cmd,outputs=()):
 r=subprocess.run([a.dotnet,a.tool,*map(str,cmd)],capture_output=True,text=True)
 (a.output/(name+'.log')).write_text(r.stdout+r.stderr)
 assert r.returncode!=0,name
 assert all(not x.exists() for x in outputs),name+' partial output'
 assert all(digest(Path(x))==v for x,v in original.items()),name+' mutated input'
 checks.append(name)
for name,change in [('hash',{'inputSha256':'0'*64}),('format',{'format':2}),('null-root',{'types':[None]}),('non-object-root',{'types':['CountingAttribute']}),('schema',{'unknown':True}),('empty',{'types':[]}),('duplicate',{'types':base['types']*2}),('unknown-root',{'types':['Missing.Type']}),('root-limit',{'types':['T'+str(i) for i in range(33)]})]:
 policy=a.output/(name+'.json');policy.write_text(json.dumps(dict(base,**change)));target=a.output/(name+'.cs')
 reject(name,['generate-closed-attributes',a.input,policy,target],[target,Path(str(target)+'.json')])
policy=a.output/'duplicate-key.json';policy.write_text(json.dumps(base)[:-1]+',"format":1}');target=a.output/'duplicate-key.cs'
reject('duplicate-key',['generate-closed-attributes',a.input,policy,target],[target,Path(str(target)+'.json')])
policy=a.output/'valid.json';policy.write_text(json.dumps(base))
for suffix in ['', '.json']:
 target=a.output/('exists'+str(len(checks))+'.cs');sentinel=Path(str(target)+suffix);sentinel.write_text('sentinel')
 reject('generate-existing-'+str(len(checks)),['generate-closed-attributes',a.input,policy,target]);assert sentinel.read_text()=='sentinel'
for suffix in ['', '.pdb', '.dll.reflection.json']:
 target=a.output/('lower-existing'+str(len(checks))+'.dll');sentinel=target if not suffix else target.with_suffix(suffix);sentinel.write_text('sentinel')
 reject('lower-existing-'+str(len(checks)),['lower-closed-attributes',a.input,a.helper,target]);assert sentinel.read_text()=='sentinel'
reject('helper-mismatch',['lower-closed-attributes',a.helper,a.helper,a.output/'mismatch.dll'],[a.output/'mismatch.dll'])
(a.output/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'inputHashes':original,'hardwareAccessed':False},indent=2))
print('PASS',len(checks),'closed metadata refusal cases')
