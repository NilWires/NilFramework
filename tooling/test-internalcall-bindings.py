"""Fail-closed metadata adapter contracts; never writes original images."""
import argparse,json,hashlib,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','tool','assembly','reference']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve();out.mkdir(parents=True,exist_ok=True)
original=a.assembly.read_bytes();reference=a.reference.read_bytes();digest=hashlib.sha256(original).hexdigest()
base={'format':1,'inputSha256':digest,'nativeVersion':'1.0.0.0','bindings':[{'method':'System.Double NF.AwesomeLib.Math::NativeSuperComplicatedCalculation(System.Double)','symbol':'hex_sample_calculate'},{'method':'System.Void NF.AwesomeLib.Utilities::NativeGetHardwareSerial(System.Byte[])','symbol':'hex_sample_serial'}]}
checks=[]
def reject(name,policy,expected,image=None,output=None):
 manifest=out/(name+'.json');manifest.write_text(json.dumps(policy));target=output or out/(name+'.dll');before=target.read_bytes() if target.exists() else None
 r=subprocess.run([a.dotnet,str(a.tool),'bind-internalcalls',str(image or a.assembly),str(manifest),str(target)],stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True);(out/(name+'.log')).write_text(r.stdout)
 assert r.returncode and expected in r.stdout,(name,r.returncode,r.stdout)
 assert (target.read_bytes() if target.exists() else None)==before,name
 assert a.assembly.read_bytes()==original and a.reference.read_bytes()==reference,name
 checks.append({'case':name,'rejected':True,'inputUnchanged':True})
def clone():return json.loads(json.dumps(base))
x=clone();x['inputSha256']='0'*64;reject('wrong-hash',x,'input hash mismatch')
x=clone();x['nativeVersion']='2.0.0.0';reject('wrong-version',x,'version metadata mismatch')
x=clone();x['bindings'].pop();reject('missing-binding',x,'Every InternalCall')
x=clone();x['bindings'][1]=x['bindings'][0];reject('duplicate-binding',x,'Missing/duplicate')
x=clone();x['bindings'][0]['method']=x['bindings'][0]['method'].replace('System.Double ','System.Int32 ',1);reject('wrong-signature',x,'Missing/duplicate')
x=clone();x['bindings'][0]['symbol']='ha_entry';reject('reserved-symbol',x,'Invalid/reserved')
x=clone();x['bindings'][0]['symbol']='bad;symbol';reject('invalid-symbol',x,'Invalid/reserved')
x=clone();x['unexpected']='value';reject('unknown-policy-field',x,'Unsupported binding manifest')
x=clone();x['inputSha256']=hashlib.sha256(reference).hexdigest();reject('reference-image',x,'implementation assembly',image=a.reference)
reject('same-input-output',clone(),'must differ',output=a.assembly)
existing=out/'existing.dll';existing.write_bytes(b'owned output sentinel');reject('existing-output',clone(),'existing files',output=existing)
pdb=out/'existing-pdb.pdb';pdb.write_bytes(b'owned pdb sentinel');reject('existing-pdb',clone(),'existing files',output=out/'existing-pdb.dll');assert pdb.read_bytes()==b'owned pdb sentinel'
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareAccessed':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n');print('PASS',len(checks),'native adapter refusal contracts')
