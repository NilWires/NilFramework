"""Reconcile compact policy with actual compiled framework/ref API inventories."""
import argparse,hashlib,json,re
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','inspector','implementation','reference']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);path=REPO/'framework/compact-profile.json';manifest=json.loads(path.read_text())
abi=int(re.search(r'#define HA_RUNTIME_ABI (\d+)u',(REPO/'runtime/include/nilframework_runtime.h').read_text())[1]);assert manifest['runtimeAbi']==abi
for key in ['managedThreads','dynamicLoader','fullReflection','finalizationQueue']:assert manifest['execution'][key] is False
for group in ['language','framework','realLibraries']:
 for entry in manifest[group]:
  for file in entry.get('tests',[]):assert (REPO/file).is_file(),file
  if 'lock' in entry:assert json.loads((REPO/entry['lock']).read_text())['schemaVersion']==1
surfaces={name:json.loads(run([a.dotnet,a.inspector,'surface',dll],out/(name+'.json'))) for name,dll in [('implementation',a.implementation),('reference',a.reference)]}
assert surfaces['implementation']['identity']==surfaces['reference']['identity']
types={t['name']:t for t in surfaces['implementation']['types']}
reference={t['name']:t for t in surfaces['reference']['types']}
canonical=set(surfaces['implementation']['canonicalCompilerContracts'])
# Canonical CLR compiler contracts (array interfaces, Nullable, Type, delegates)
# intentionally come from the compile-only core profile. They remain target
# implementations in lib/. All other exposed APIs must match exactly.
assert set(types)-set(reference)==canonical and not set(reference)-set(types),'Unexpected reference type ownership difference'
assert all(types[name]==reference[name] for name in reference),'Reference/implementation API surface mismatch'
for type_name,signature in [('System.Threading.Thread','System.Void System.Threading.Thread::Sleep(System.Int32)'),('System.Convert','System.Byte System.Convert::ToByte(System.Boolean)'),('System.GC','System.Void System.GC::Collect()'),('nanoFramework.Runtime.Native.GC','System.UInt32 nanoFramework.Runtime.Native.GC::Run(System.Boolean)')]:
 assert any(m['signature']==signature for m in types[type_name]['methods']),(type_name,signature)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':abi,'hardwareValidated':False,'wholeSystemReady':False,'manifestSha256':hashlib.sha256(path.read_bytes()).hexdigest(),'publicTypeCount':len(types),'frameworkIdentity':surfaces['implementation']['identity']},indent=2)+'\n')
print('PASS compact manifest and canonical-aware framework/reference API:',len(types),'types')
