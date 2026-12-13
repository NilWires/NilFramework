"""Create an isolated C#/C/C++ NilFramework project without changing machine settings."""
import argparse,json,re,shutil,xml.etree.ElementTree as ET,zipfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--name',default='NilFrameworkApp');p.add_argument('--sdk-root',type=Path,default=ROOT)
    p.add_argument('--framework-feed',type=Path,help='Local private binary/reference framework feed; sources remain the default')
    p.add_argument('--framework-version',help='Immutable package version; defaults to the SDK compact profile')
    p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354');a=p.parse_args()
    if not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*',a.name):p.error('Project name must be an identifier')
    dest=a.output.resolve();sdk=a.sdk_root.resolve()
    if dest.is_relative_to(ROOT) or dest.is_relative_to(sdk):p.error('Create user projects outside the SDK checkout')
    if dest.exists() and any(dest.iterdir()):p.error('Destination must be new or empty; existing files are never replaced')
    if a.framework_version and not a.framework_feed:p.error('--framework-version requires --framework-feed')
    version=None;feed=None
    if a.framework_feed:
        feed=a.framework_feed.resolve()
        if ';' in str(feed):p.error('Local feed path cannot contain a NuGet source separator')
        version=a.framework_version or json.loads((sdk/'framework/compact-profile.json').read_text())['frameworkVersion']
        if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9.-]+)?',version):p.error('Use an explicit immutable NuGet version')
        identity='NilFramework.Framework.'+a.platform;package=feed/(identity+'.'+version+'.nupkg')
        if not package.is_file():p.error('Missing local framework package: '+str(package))
        with zipfile.ZipFile(package) as archive:manifest=json.loads(archive.read('nilframework-framework.json'))
        if any(manifest.get(k)!=v for k,v in {'format':1,'id':identity,'version':version,'platform':a.platform,'runtimeAbi':5}.items()):p.error('Framework package identity/platform/ABI mismatch')
    shutil.copytree(sdk/'sdk/templates/InteropApp',dest,dirs_exist_ok=True)
    if a.name!='NilFrameworkApp':(dest/(a.name+'.csproj')).write_bytes((dest/'NilFrameworkApp.csproj').read_bytes());(dest/'NilFrameworkApp.csproj').unlink()
    if feed:
        path=dest/(a.name+'.csproj');tree=ET.parse(path);root=tree.getroot()
        # Shared framework owns these contracts. Never compile a second copy in
        # the application just because it started from the interop template.
        for group in root.findall('ItemGroup'):
            for item in list(group):
                if item.tag=='Compile' and item.get('Include') in ['$(NilFrameworkRoot)/framework/interop/NativeCallback.cs','$(NilFrameworkRoot)/framework/interop/NativeMarshalling.cs']:group.remove(item)
        props=root.find('PropertyGroup')
        for key,value in {'NilFrameworkPlatform':a.platform,'RestoreSources':str(feed),'NuGetAudit':'false'}.items():ET.SubElement(props,key).text=value
        ET.SubElement(ET.SubElement(root,'ItemGroup'),'PackageReference',Include='NilFramework.Framework.'+a.platform,Version=version)
        ET.indent(tree);tree.write(path,encoding='utf-8',xml_declaration=True)
    project=ET.Element('Project');group=ET.SubElement(project,'PropertyGroup');ET.SubElement(group,'NilFrameworkRoot').text=str(sdk)
    ET.ElementTree(project).write(dest/'nilframework.local.props',encoding='utf-8',xml_declaration=True)
    print(dest/(a.name+'.csproj'))
if __name__=='__main__':main()
