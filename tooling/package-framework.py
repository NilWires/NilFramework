"""Build private binary/ref framework packages and a compile-only reference profile."""
import argparse
import hashlib
import json
import re
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile
from interop_models import REPO,run

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True)
p.add_argument('--reference-pack',type=Path,required=True)
p.add_argument('--platform',choices=['RP2354','ESP32','STM32','NRF54L15'],default='RP2354')
p.add_argument('--version',default='0.1.0-preview.30')
p.add_argument('--device-tasks',action='store_true')
a=p.parse_args();out=a.output.resolve()
if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9.-]+)?',a.version):p.error('Use an explicit NuGet version')
if a.device_tasks and not a.version.endswith('.devices'):p.error('Use a distinct capability version ending .devices, for example 0.1.0-preview.30.devices')
if out.is_relative_to(REPO):p.error('Package outputs must stay outside checkout')
out.mkdir(parents=True,exist_ok=True)
identity='NilFramework.Framework.'+a.platform
destination=out/(identity+'.'+a.version+'.nupkg')
if destination.exists():p.error('Existing packages are never replaced')
run([a.dotnet,'build',REPO/'framework/NilFramework.Framework','-c','Release','--nologo','-p:NilFrameworkPlatform='+a.platform,
     '-p:NilFrameworkDeviceTasks='+str(a.device_tasks).lower(),'-p:ArtifactsPath='+str(out/'managed')],out/'framework-build.log')
run([a.dotnet,'build',REPO/'tooling/NilFramework.ReferenceProfile','-c','Release','--nologo','-p:RestoreLockedMode=true',
     '-p:ArtifactsPath='+str(out/'tool')],out/'profile-tool-build.log')
reference=out/'managed/obj/NilFramework.Framework/release/ref/NilFramework.Framework.dll'
implementation=out/'managed/bin/NilFramework.Framework/release/NilFramework.Framework.dll'
normalized=out/'normalized';normalized.mkdir(exist_ok=True)
for kind,assembly in [('ref',reference),('lib',implementation)]:
    normalized_assembly=normalized/kind/'NilFramework.Framework.dll';normalized_assembly.parent.mkdir(exist_ok=True)
    run([a.dotnet,out/'tool/bin/NilFramework.ReferenceProfile/release/NilFramework.ReferenceProfile.dll','normalize-types',assembly,normalized_assembly],out/(kind+'-normalize.log'))
reference=normalized/'ref/NilFramework.Framework.dll';implementation=normalized/'lib/NilFramework.Framework.dll'
run([a.dotnet,out/'tool/bin/NilFramework.ReferenceProfile/release/NilFramework.ReferenceProfile.dll',reference,a.reference_pack,out/'profile'],out/'profile.log')
entries={'ref/net10.0/NilFramework.Framework.dll':(out/'profile/NilFramework.Framework.reference.dll').read_bytes(),'lib/net10.0/NilFramework.Framework.dll':implementation.read_bytes(),
         'lib/net10.0/NilFramework.Framework.pdb':implementation.with_suffix('.pdb').read_bytes(),
         'buildTransitive/NilFramework.ReferenceProfile.targets':(REPO/'framework/NilFramework.Framework/NilFramework.ReferenceProfile.targets').read_bytes(),
         'THIRD-PARTY-NOTICES.txt':(REPO/'compiler/NilFramework.Compiler/THIRD-PARTY-NOTICES.txt').read_bytes()+b'\n\nDevice framework notices:\n'+(REPO/'framework/THIRD-PARTY-NOTICES.txt').read_bytes()}
for file in (out/'profile').iterdir():
    if file.is_file() and file.name!='NilFramework.Framework.reference.dll':entries['profile/'+file.name]=file.read_bytes()
entries['native/async_tasks_owner.inc']=(REPO/'framework/native/async_tasks_owner.inc').read_bytes()
entries['native/async_tasks.c']=(REPO/'framework/native/async_tasks.c').read_bytes()
entries['native/entropy.c']=(REPO/'framework/native/entropy.c').read_bytes()
entries['native/nilframework_entropy.h']=(REPO/'framework/native/nilframework_entropy.h').read_bytes()
entries['buildTransitive/'+identity+'.props']=f'''<Project><PropertyGroup>
<NilFrameworkFrameworkBinaryProfile>true</NilFrameworkFrameworkBinaryProfile>
<NilFrameworkPlatform Condition="'$(NilFrameworkPlatform)' == ''">{a.platform}</NilFrameworkPlatform>
<NilFrameworkFrameworkDeviceTasks>{str(a.device_tasks).lower()}</NilFrameworkFrameworkDeviceTasks>
</PropertyGroup></Project>'''.encode()
entries['buildTransitive/'+identity+'.targets']=f'''<Project>
<Import Project="$(MSBuildThisFileDirectory)NilFramework.ReferenceProfile.targets" />
<Import Project="$(MSBuildThisFileDirectory)NilFramework.Framework.Hashes.targets" />
<Target Name="NilFrameworkValidatePackagePlatform" BeforeTargets="CoreCompile"><Error Condition="'$(NilFrameworkPlatform)' != '{a.platform}'" Text="Framework package platform mismatch: expected {a.platform}." /></Target>
<ItemGroup Condition="'$(NilFrameworkFrameworkDeviceTasks)' == 'true'"><NilFrameworkNativeSource Include="$(MSBuildThisFileDirectory)../native/async_tasks.c" /><NilFrameworkNativeDefine Include="HA_APP_DEVICE_TASKS=1" /></ItemGroup>
</Project>'''.encode()
hashes=ET.Element('Project');items=ET.SubElement(hashes,'ItemGroup')
for name,data in sorted(entries.items()):
    if name.startswith(('profile/','ref/','lib/')):
        item=ET.SubElement(items,'NilFrameworkFrameworkFile',Include='$(MSBuildThisFileDirectory)../'+name)
        ET.SubElement(item,'ExpectedHash').text=hashlib.sha256(data).hexdigest().upper()
entries['buildTransitive/NilFramework.Framework.Hashes.targets']=ET.tostring(hashes,encoding='utf-8',xml_declaration=True)
root=ET.Element('package');metadata=ET.SubElement(root,'metadata')
for key,value in {'id':identity,'version':a.version,'authors':'NilFramework contributors','description':'Private validation binary/reference framework profile. Compile-only desktop references are not firmware inputs.','requireLicenseAcceptance':'false'}.items():ET.SubElement(metadata,key).text=value
ET.SubElement(metadata,'license',type='expression').text='MIT'
entries[identity+'.nuspec']=ET.tostring(root,encoding='utf-8',xml_declaration=True)
entries['[Content_Types].xml']=b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="dll" ContentType="application/octet-stream"/><Default Extension="pdb" ContentType="application/octet-stream"/><Default Extension="props" ContentType="application/octet-stream"/><Default Extension="targets" ContentType="application/octet-stream"/><Default Extension="txt" ContentType="text/plain"/><Default Extension="json" ContentType="application/json"/><Default Extension="c" ContentType="text/plain"/><Default Extension="nuspec" ContentType="application/octet-stream"/></Types>'
entries['[Content_Types].xml']=entries['[Content_Types].xml'].replace(b'</Types>',b'<Default Extension="inc" ContentType="text/plain"/></Types>')
manifest={'format':1,'id':identity,'version':a.version,'platform':a.platform,'deviceTasks':a.device_tasks,'runtimeAbi':5,'privateValidationOnly':True,
          'referencePack':a.reference_pack.parent.parent.name,'files':{name:hashlib.sha256(data).hexdigest() for name,data in sorted(entries.items())}}
entries['nilframework-framework.json']=(json.dumps(manifest,indent=2)+'\n').encode()
with zipfile.ZipFile(destination,'x',compression=zipfile.ZIP_DEFLATED) as archive:
    for name,data in sorted(entries.items()):
        info=zipfile.ZipInfo(name,date_time=(2020,1,1,0,0,0));info.compress_type=zipfile.ZIP_DEFLATED;info.external_attr=0o100644<<16
        archive.writestr(info,data)
print(destination)
