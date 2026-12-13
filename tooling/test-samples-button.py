"""Run original ButtonNuget handlers with an explicit finite cooperative pump.

The corpus report retains the unmodified sample's unsupported infinite parking.
Only its terminal wait is adapted, in an external copy, for a four-edge fixture.
"""
import argparse,difflib,hashlib,json,sys
from pathlib import Path
import xml.etree.ElementTree as ET
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
report=json.loads(a.report.read_text());name='samples/Beginner/ButtonNuget/3-ButtonNuget.nfproj'
m=next(m for m in report['projects'] if m['project']==name)
if report['commit']!='33488311b6c09aa7e019eba41822c57ef0939925' or not m.get('sourceDependencies'):p.error('Expected pinned dependency-enabled corpus report')
original=next(Path(item.get('Include')) for item in ET.parse(m['generatedProject']).getroot().iter('Compile') if item.get('Include').replace('\\','/').endswith('ButtonNuget/Program.cs'))
if out.is_relative_to(original.parents[3]):p.error('Output must stay outside the original snapshot')
expected=next(f['sha256'] for f in report['files'] if f['path']=='samples/Beginner/ButtonNuget/Program.cs')
if hashlib.sha256(original.read_bytes()).hexdigest()!=expected:p.error('Original source changed after corpus audit')
text=original.read_text(encoding='utf-8');before='Thread.Sleep(Timeout.Infinite);'
after='for (int i = 0; i < 4; i++) { Thread.Sleep(50); NilFramework.Scheduling.Scheduler.RunOnce(); }\nbutton.Dispose(); led.Dispose(); gpio.Dispose();'
assert text.count(before)==1
out.mkdir(parents=True,exist_ok=True);source=out/'Program.cs';source.write_text(text.replace(before,after),encoding='utf-8')
patch=REPO/'tests/compatibility/patches/samples-button-cooperative.patch'
assert patch.read_text(encoding='utf-8')==''.join(difflib.unified_diff(text.splitlines(True),source.read_text(encoding='utf-8').splitlines(True),fromfile='a/samples/Beginner/ButtonNuget/Program.cs',tofile='b/samples/Beginner/ButtonNuget/Program.cs',n=1))
tree=ET.parse(m['generatedProject'])
for item in tree.getroot().iter('Compile'):
    if Path(item.get('Include'))==original:item.set('Include',str(source))
project=out/'BoundedButton.csproj';tree.write(project,encoding='utf-8',xml_declaration=True)
checks=[]
for config in ['Debug','Release']:
    folder=out/config;folder.mkdir(exist_ok=True)
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],folder/'build.log')
    assembly=out/('managed/bin/BoundedButton/'+config.lower()+'/BoundedButton.dll')
    refs=[assembly.parent/'NilFramework.Framework.dll',*[assembly.parent/(d['assembly']+'.dll') for d in m['sourceDependencies']]]
    ir=folder/'Probe.ll'
    # Top-level entry is the same compiler-generated Main identified by the audit.
    entry=next(r['entry'] for r in report['checks'] if r['project']==name and r['configuration']==config)
    run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,entry,ir,'--objects=arm32',*['--reference='+str(r) for r in refs],*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
    run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-O2','-c',ir,'-o',folder/'Probe.o'],folder/'llvm.log')
    checks.append({'project':name,'configuration':config,'status':'arm-object-pass','log':str(folder/'llvm.log'),'sourcePatches':1,'sourceVariant':'bounded cooperative ButtonNuget'})
probe=out/'probe.json';probe.write_text(json.dumps({'result':'complete','checks':checks}))
run([sys.executable,REPO/'tooling/test-samples-execution.py','--report',probe,'--output',out/'execution','--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain,'--button-model','--instructions','20000000'],out/'execution.log')
execution=json.loads((out/'execution/report.json').read_text())
assert len(execution['checks'])==2 and all(r['status']=='pass-bounded-adapted-source' for r in execution['checks']),execution
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-adapted-source','runtimeAbi':5,'hardwareAccessed':False,'sourcePatches':1,'originalSha256':hashlib.sha256(original.read_bytes()).hexdigest(),'patchSha256':hashlib.sha256(patch.read_bytes()).hexdigest(),'dependencies':m['sourceDependencies'],'checks':execution['checks']},indent=2)+'\n')
