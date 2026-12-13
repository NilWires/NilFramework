"""SDK default callback compatibility and explicit registry opt-out; CPU models only."""
import argparse,json,os,subprocess,sys,xml.etree.ElementTree as ET
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
if out.is_relative_to(REPO) or out.exists():p.error('Use a new external output')
out.mkdir(parents=True);checks=[]
def run(command,name,env=None,ok=True):
 r=subprocess.run(list(map(str,command)),cwd=REPO,env=env,capture_output=True,text=True,encoding='utf-8',errors='replace');(out/name).write_text(r.stdout+r.stderr,encoding='utf-8')
 assert (r.returncode==0)==ok,(name,(r.stdout+r.stderr)[-3000:]);return r.stdout+r.stderr
def project(folder):
 run([sys.executable,REPO/'tooling/new-project.py','--output',folder],folder.name+'-generate.log');return folder/'NilFrameworkApp.csproj'
interop=project(out/'interop app');pure=project(out/'managed delegates')
tree=ET.parse(pure)
for group in tree.getroot().findall('ItemGroup'):
 for item in list(group):
  if item.tag=='NilFrameworkNativeSource':group.remove(item)
tree.write(pure,encoding='utf-8',xml_declaration=True)
(pure.parent/'Program.cs').write_text('''namespace NilFrameworkUserApp;
public delegate int Transform(int value);
public sealed class Receiver {public int Value;public int Apply(int value)=>Value+value;}
public static class Program {
 public static int Main(){Transform action=new Receiver{Value=37}.Apply;return action(5);}
}
''',encoding='utf-8')
base=[sys.executable,REPO/'tooling/build-native-project.py','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--configuration','Release','--run-model']
if a.arm_toolchain:base+=['--arm-toolchain',a.arm_toolchain]
for target in ['model-'+arch for arch in a.architectures]:
 for name,path,enabled,success in [('default',interop,None,True),('rejected',interop,'false',False),('managed-only',pure,'false',True),('invalid',interop,'guess',False)]:
  folder=out/(target+'-'+name);env=os.environ.copy();env.pop('NilFrameworkNativeCallbacks',None)
  if enabled is not None:env['NilFrameworkNativeCallbacks']=enabled
  message=run([*base,'--project',path,'--output',folder,'--target',target],folder.name+'.log',env,success)
  report=json.loads((folder/'build-report.json').read_text())
  if success:assert report['nativeCallbacks']==(enabled is None) and report['modelExecution']['result']==42
  else:assert ('NilFrameworkNativeCallbacks must be true or false' if name=='invalid' else 'conflicts with reachable native callback operations') in message and report['result']=='fail'
  checks.append({'target':target,'case':name,'result':'pass'});print('PASS',target,name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'checks':checks},indent=2)+'\n')
