"""Isolated project generation: source/binary ownership, pinned identity and refusal before writes."""
import argparse,json,subprocess,sys,xml.etree.ElementTree as ET,zipfile
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new external output directory')
out.mkdir(parents=True);checks=[]
def generate(name,args=(),ok=True):
 dest=out/name;r=subprocess.run([sys.executable,str(REPO/'tooling/new-project.py'),'--output',str(dest),'--name','TestApp',*map(str,args)],capture_output=True,text=True)
 assert (r.returncode==0)==ok,r.stdout+r.stderr
 if not ok:assert not dest.exists(),name
 else:checks.append(name)
 return dest
source=generate('source app');tree=ET.parse(source/'TestApp.csproj');assert len(tree.findall('.//Compile'))==2 and not tree.findall('.//PackageReference')
generate('bad version',['--framework-version','0.1.0'],False)
generate('missing package',['--framework-feed',out/'absent'],False)
for platform in ['RP2354','ESP32','STM32']:
 feed=out/(platform+' feed');feed.mkdir();identity='NilFramework.Framework.'+platform;version='0.1.0-validation.1'
 with zipfile.ZipFile(feed/(identity+'.'+version+'.nupkg'),'x') as archive:archive.writestr('nilframework-framework.json',json.dumps({'format':1,'id':identity,'platform':platform,'version':version,'runtimeAbi':5}))
 dest=generate(platform+' binary',['--framework-feed',feed,'--framework-version',version,'--platform',platform]);tree=ET.parse(dest/'TestApp.csproj')
 assert not tree.findall('.//Compile');item=tree.find('.//PackageReference');assert item.get('Include')==identity and item.get('Version')==version
 assert tree.find('.//RestoreSources').text==str(feed)
 before=(dest/'TestApp.csproj').read_bytes();r=subprocess.run([sys.executable,str(REPO/'tooling/new-project.py'),'--output',str(dest)],capture_output=True);assert r.returncode and (dest/'TestApp.csproj').read_bytes()==before
 # A file with the correct package name and wrong ABI must not create a project.
 with zipfile.ZipFile(feed/(identity+'.0.1.0-invalid.nupkg'),'x') as archive:archive.writestr('nilframework-framework.json',json.dumps({'format':1,'id':identity,'platform':platform,'version':'0.1.0-invalid','runtimeAbi':99}))
 generate(platform+' mismatch',['--framework-feed',feed,'--framework-version','0.1.0-invalid','--platform',platform],False)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'checks':checks,'machineSettingsChanged':False},indent=2)+'\n');print('PASS source/binary generation, all platform identities, ownership and non-overwrite')
