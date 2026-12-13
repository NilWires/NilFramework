"""Build an offline VSIX without installing npm packages or publishing."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile
import subprocess,sys,shutil
REPO=Path(__file__).resolve().parents[1]

def main():
    p=argparse.ArgumentParser(description=__doc__); p.add_argument('--output',required=True,type=Path);p.add_argument('--sdk',type=Path);p.add_argument('--dotnet');p.add_argument('--without-sdk',action='store_true',help='Developer contract package only; not a standalone user installation'); a=p.parse_args(); out=a.output.resolve()
    if out.is_relative_to(REPO): p.error('Packages must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True); package=json.loads((REPO/'editors/vscode/package.json').read_text()); version=package['version']; vsix=out/f'nilframework-debug-{version}.vsix'
    if vsix.exists():p.error('Existing VSIX packages are never replaced')
    manifest=f'''<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
 <Metadata><Identity Language="en-US" Id="nilframework-debug" Version="{version}" Publisher="nilframework"/><DisplayName>NilFramework Debug</DisplayName><Description xml:space="preserve">C# AOT GDB/MI debugger and Cortex-M33 model</Description><Tags>debugger,csharp,embedded</Tags><Categories>Debuggers</Categories><Properties><Property Id="Microsoft.VisualStudio.Code.Engine" Value="^1.90.0"/><Property Id="Microsoft.VisualStudio.Code.ExtensionDependencies" Value=""/></Properties></Metadata>
 <Installation><InstallationTarget Id="Microsoft.VisualStudio.Code"/></Installation><Dependencies/>
 <Assets><Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true"/></Assets>
</PackageManifest>'''
    contents='''<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="json" ContentType="application/json"/><Default Extension="js" ContentType="application/javascript"/><Default Extension="svg" ContentType="image/svg+xml"/><Default Extension="dll" ContentType="application/octet-stream"/><Default Extension="c" ContentType="text/plain"/><Default Extension="h" ContentType="text/plain"/><Default Extension="inc" ContentType="text/plain"/><Default Extension="cs" ContentType="text/plain"/><Default Extension="csproj" ContentType="text/plain"/><Default Extension="props" ContentType="text/plain"/><Default Extension="targets" ContentType="text/plain"/><Default Extension="py" ContentType="text/plain"/><Default Extension="ps1" ContentType="text/plain"/><Default Extension="md" ContentType="text/markdown"/><Default Extension="txt" ContentType="text/plain"/><Default Extension="vsixmanifest" ContentType="text/xml"/></Types>'''
    files={f'extension/{name}':REPO/'editors/vscode'/name for name in ['package.json','extension.js','project.js','devices.js','workflow.js','pinout.js','process.js','README.md','resources/device.svg']}
    if not a.without_sdk:
        sdk=a.sdk or out/'sdk-payload'
        if not a.sdk:
            dotnet=a.dotnet or shutil.which('dotnet') or str(Path.home()/'.dotnet/dotnet.exe')
            subprocess.run([sys.executable,REPO/'tooling/package-native-sdk.py','--output',sdk,'--dotnet',dotnet],check=True)
        sys.path.insert(0,str(REPO/'tooling'));import importlib.util
        spec=importlib.util.spec_from_file_location('sdk_installer',REPO/'tooling/install-sdk.py');installer=importlib.util.module_from_spec(spec);spec.loader.exec_module(installer);m=installer.verify(sdk)
        for name in [*m['files'],'sdk-manifest.json']:files['extension/sdk/'+name]=sdk/name
    files.update({f'extension/adapter/{p.name}':p for p in (REPO/'debugger').glob('*.py')})
    files['extension/LICENSE']=REPO/'LICENSE'
    files['extension/adapter/requirements-usb.txt']=REPO/'debugger/requirements-usb.txt'
    files['extension/adapter/arm_machine.py']=REPO/'tests/arm_machine.py'
    for document in (REPO/'docs').rglob('*.md'):
        files['extension/docs/'+document.relative_to(REPO/'docs').as_posix()]=document
    import xml.etree.ElementTree as ET
    ns='http://schemas.openxmlformats.org/package/2006/content-types';ET.register_namespace('',ns);types=ET.fromstring(contents);known={x.get('Extension') for x in types}
    for name in files:
        extension=Path(name).suffix.lstrip('.')
        if extension and extension not in known:ET.SubElement(types,'{'+ns+'}Default',Extension=extension,ContentType='application/octet-stream');known.add(extension)
        elif not extension:ET.SubElement(types,'{'+ns+'}Override',PartName='/'+name,ContentType='application/octet-stream')
    contents=ET.tostring(types,encoding='unicode')
    with zipfile.ZipFile(vsix,'x',zipfile.ZIP_DEFLATED) as z:
        z.writestr('extension.vsixmanifest',manifest); z.writestr('[Content_Types].xml',contents)
        for name,source in files.items():
            if name=='extension/README.md': z.writestr(name,source.read_text(encoding='utf-8').replace('../../docs/','docs/'))
            else: z.write(source,name)
    print(json.dumps({'path':str(vsix),'sha256':hashlib.sha256(vsix.read_bytes()).hexdigest(),'files':len(files)+2,'published':False}))
if __name__=='__main__': main()
