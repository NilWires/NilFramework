"""User .csproj, generated project, real C++/assembler, incremental header rebuild."""
import argparse,json,subprocess,sys
import xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True);checks=[]
    tools=['--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain]
    for config in ['Debug','Release']:
        for target in ['model-arm','model-host']:
            folder=out/(target+'-'+config)
            run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'samples/NativeProject/NativeProject.csproj','--output',folder,'--target',target,'--configuration',config,*tools,'--run-model'],out/(target+'-'+config+'.log'))
            result=json.loads((folder/'build-report.json').read_text());assert result['result']=='pass' and result['modelExecution']['result']==255 and len(result['nativeSources'])==3
            checks.append(target+' '+config+': ProjectReference, C/C++/assembler, defines/includes, actual native execution')
    template=out/'user project with spaces'
    if not template.exists():run([sys.executable,REPO/'tooling/new-project.py','--output',template,'--name','UserApp'],out/'new-project.log')
    header=template/'bias.h';header.write_text('#define BIAS 1\n',encoding='ascii')
    cpp=template/'driver.cpp';cpp.write_text('#include <stdint.h>\n#include "bias.h"\nextern "C" int32_t hex_example_bias(void) {return BIAS;}\n',encoding='ascii')
    folder=out/'user output with spaces';command=[sys.executable,REPO/'tooling/build-native-project.py','--project',template/'UserApp.csproj','--output',folder,*tools,'--run-model']
    run(command,out/'first.log');run(command,out/'unchanged.log')
    result=json.loads((folder/'build-report.json').read_text());assert result['aotCacheHit'] and not result['nativeObjectsRebuilt'],result
    header.write_text('#define BIAS 2\n',encoding='ascii')
    bad=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
    (out/'changed-header.log').write_text(bad.stdout,encoding='utf-8')
    assert bad.returncode and 'Model failed' in bad.stdout and json.loads((folder/'build-report.json').read_text())['result']=='fail',bad.stdout
    header.write_text('#define BIAS 1\n',encoding='ascii');run(command,out/'recovered.log')
    result=json.loads((folder/'build-report.json').read_text());assert result['aotCacheHit'] and result['nativeObjectsRebuilt']==[str(cpp)],result
    checks+=['new standalone project and output paths with spaces','unchanged build skips AOT and native object compilation','custom header change rebuilds dependent C++ object and changes actual behavior','failed build replaces old PASS report; restoring header recovers']
    project=template/'UserApp.csproj';original=project.read_bytes()
    tree=ET.fromstring(original);group=ET.SubElement(tree,'PropertyGroup');limit=ET.SubElement(group,'NilFrameworkMaxMethods');limit.text='512'
    project.write_bytes(ET.tostring(tree,encoding='utf-8'))
    run(command,out/'budget-changed.log');result=json.loads((folder/'build-report.json').read_text())
    assert not result['aotCacheHit'] and result['compilation']['limits']['MaxMethods']==512,result
    run(command,out/'budget-unchanged.log');assert json.loads((folder/'build-report.json').read_text())['aotCacheHit']
    limit.text='1';project.write_bytes(ET.tostring(tree,encoding='utf-8'))
    bad=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
    (out/'budget-rejected.log').write_text(bad.stdout,encoding='utf-8')
    assert bad.returncode and 'Reachable method instance budget exceeded (1)' in bad.stdout,bad.stdout
    assert json.loads((folder/'build-report.json').read_text())['result']=='fail'
    project.write_bytes(original);run(command,out/'budget-recovered.log')
    assert json.loads((folder/'build-report.json').read_text())['compilation']['limits']['MaxMethods']==256
    checks+=['MSBuild compiler limits invalidate AOT cache and appear in build report','unchanged compiler limits reuse the cache','tightened budget fails instead of using stale cached output; restoring configuration recovers']
    (out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'checks':checks},indent=2)+'\n',encoding='utf-8');print('\n'.join(checks))
if __name__=='__main__':main()
