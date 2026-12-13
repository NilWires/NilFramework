"""Core/peripheral/SDK software acceptance; no network modules, UI or hardware.

Run in a new external directory. Each gate retains its full log and evidence.
An omitted or failed gate never counts as a completed foundation release.
"""
import argparse,hashlib,json,subprocess,sys,time
from pathlib import Path

REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True)
p.add_argument('--dotnet');p.add_argument('--llvm-bin',type=Path)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--gdb',type=Path)
p.add_argument('--feed',type=Path);p.add_argument('--framework-version')
names=['runtime','rp-adapters','port-adapters','gpio','analog','uart','tasks','boards','installer','native-workflow','debugger']
p.add_argument('--gates',nargs='+',choices=names,default=names)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new directory outside the repository')
if len(set(a.gates))!=len(a.gates):p.error('Duplicate gates are not allowed')
for gate in a.gates:
 required=[] if gate in ['boards','installer'] else ['dotnet','llvm_bin']
 if gate=='rp-adapters':required=['llvm_bin']
 if gate in ['gpio','analog','uart','tasks']:required+=['arm_toolchain','feed','framework_version']
 if gate=='native-workflow':required+=['arm_toolchain']
 if gate=='debugger':required+=['gdb']
 for key in required:
  if getattr(a,key) is None:p.error('--'+key.replace('_','-')+' is required for '+gate)
if 'tasks' in a.gates and not a.framework_version.endswith('.devices'):p.error('Task peripheral acceptance requires an explicit .devices capability package')
out.mkdir(parents=True);checks=[]
scripts={'runtime':'runtime-smoke','rp-adapters':'pico-adapter-models','port-adapters':'sdk-ports','boards':'native-board','installer':'sdk-install','native-workflow':'native-workflow','debugger':'debugger','gpio':'gpio-events','analog':'analog','uart':'uart','tasks':'tasks'}
def arg(command,key,value):command.extend(['--'+key,str(value)])
for gate in a.gates:
 script=REPO/'tooling'/('test-'+scripts[gate]+'.py');folder=out/gate
 command=[sys.executable,str(script),'--output',str(folder)]
 if gate not in ['boards','installer']:
  arg(command,'llvm-bin',a.llvm_bin)
  if gate!='rp-adapters':arg(command,'dotnet',a.dotnet)
 if gate in ['gpio','analog','uart','tasks']:
  for key,value in [('arm-toolchain',a.arm_toolchain),('feed',a.feed),('framework-version',a.framework_version)]:arg(command,key,value)
  command+=['--architectures','host','arm']
 if gate=='native-workflow':arg(command,'arm-toolchain',a.arm_toolchain)
 if gate in ['port-adapters','tasks','debugger']:command+=['--skip-compiler-build']
 if gate=='tasks':command+=['--resolver','shadow','--max-methods','512','--model-flash-bytes','2097152']
 if gate=='debugger':arg(command,'gdb',a.gdb)
 started=time.monotonic();print('RUN',gate,flush=True)
 with (out/(gate+'.log')).open('wb') as log:
  process=subprocess.run(command,cwd=REPO,stdout=log,stderr=subprocess.STDOUT)
 evidence=[]
 if folder.exists():
  for path in sorted(folder.glob('*report.json')):
   evidence.append({'path':str(path),'sha256':hashlib.sha256(path.read_bytes()).hexdigest()})
 checks.append({'gate':gate,'result':'pass' if process.returncode==0 else 'fail','exitCode':process.returncode,'seconds':round(time.monotonic()-started,2),'command':command,'scriptSha256':hashlib.sha256(script.read_bytes()).hexdigest(),'evidence':evidence})
 print(checks[-1]['result'].upper(),gate,flush=True)
 completed=len(checks)==len(a.gates)
 result='fail' if any(c['result']=='fail' for c in checks) else ('pass' if completed else 'incomplete')
 report={'format':1,'softwareResult':result,'completed':completed,'plannedGates':a.gates,'allSoftwareGatesSelected':set(a.gates)==set(names),'productionReady':False,'hardwareAccessed':False,'runtimeAbi':5,'networkStage':'frozen','checks':checks}
 (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
sys.exit(0 if report['softwareResult']=='pass' else 1)
