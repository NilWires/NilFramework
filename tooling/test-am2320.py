"""Pinned AM2320 data, CRC/header errors, retry/cache and original sign decoding."""
import argparse,json,sys
from pathlib import Path
import xml.etree.ElementTree as ET
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('External output required')
r=json.loads(a.report.read_text());name='samples/Beginner/TempHumI2c/8-TempHumI2c.nfproj'
if r['result']!='complete' or r.get('platform')!='ESP32':p.error('Complete ESP32 corpus required')
m=next(m for m in r['projects'] if m['project']==name);out.mkdir(parents=True,exist_ok=True)
tree=ET.parse(m['generatedProject'])
for group in tree.getroot().findall('ItemGroup'):
 for item in list(group):
  if item.tag=='Compile':group.remove(item)
for item in tree.getroot().iter('OutputType'):item.text='Library'
ET.SubElement(ET.SubElement(tree.getroot(),'ItemGroup'),'Compile',Include=str(REPO/'tests/am2320/Cases.cs'))
project=out/'AmComponent.csproj';tree.write(project,encoding='utf-8',xml_declaration=True);checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/AmComponent/'+config.lower()+'/AmComponent.dll')
 assets=json.loads((out/'managed/obj/AmComponent/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
 framework=Path(next(iter(assets['packageFolders'])))/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll'
 references=[framework,*[assembly.parent/(d['assembly']+'.dll') for d in m['sourceDependencies']]]
 for entry in ['ReadRetry','InformationErrors','UpstreamNegative']:
  folder=out/(config+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Probe.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'Am2320Tests.Cases.'+entry,ir,'--objects=arm32','--resolver=shadow',*['--reference='+str(p) for p in references],*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-O2','-c',ir,'-o',folder/'Probe.o'],folder/'llvm.log')
  checks.append({'project':name,'configuration':config,'component':entry,'status':'arm-object-pass','log':str(folder/'llvm.log')})
probe=out/'probe.json';probe.write_text(json.dumps({'result':'complete','platform':'ESP32','componentModel':True,'checks':checks}))
run([sys.executable,REPO/'tooling/test-samples-esp-analog.py','--report',probe,'--output',out/'execution','--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain,'--projects',name],out/'execution.log')
result=json.loads((out/'execution/report.json').read_text());result['scope']='pinned driver components; negative sign/magnitude defect remains upstream, original driver unmodified'
(out/'report.json').write_text(json.dumps(result,indent=2)+'\n')
