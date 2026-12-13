"""Execute SDK-built clones and verify optional native helper selection."""
import argparse,json,sys,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new external output')
out.mkdir(parents=True);checks=[]
for cloning in [False,True]:
 folder=out/('clone-project' if cloning else 'plain-project')
 run([sys.executable,REPO/'tooling/new-project.py','--output',folder],out/(folder.name+'.log'))
 project=folder/'NilFrameworkApp.csproj';tree=ET.parse(project)
 for group in tree.getroot().findall('ItemGroup'):
  for item in list(group):
   if item.tag=='NilFrameworkNativeSource':group.remove(item)
 tree.write(project,encoding='utf-8',xml_declaration=True)
 (folder/'Program.cs').write_text('namespace NilFrameworkUserApp;public sealed class Value {public int Number=42;public object Copy()=>MemberwiseClone();}public static class Program {public static int Main(){var original=new Value();'+('var copy=(Value)original.Copy();original.Number=1;return copy.Number;' if cloning else 'return original.Number;')+'}}',encoding='utf-8')
 for arch in ['host','arm']:
  target=out/(folder.name+'-'+arch)
  run([sys.executable,REPO/'tooling/build-native-project.py','--project',project,'--output',target,'--target','model-'+arch,'--configuration','Release','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain],out/(target.name+'.log'))
  result=json.loads((target/'build-report.json').read_text());assert result['modelExecution']['result']==42
  helpers=[x for x in result['nativeSources'] if Path(x).name=='object_clone.c'];assert len(helpers)==int(cloning)
  checks.append({'cloning':cloning,'architecture':arch,'helperCount':len(helpers),'result':'pass'});print('PASS SDK clone selection',cloning,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2),encoding='utf-8')
