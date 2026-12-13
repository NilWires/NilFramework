"""Restore a local source package and execute its standalone collection sample; no publish/UI/hardware."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
import zipfile
from interop_models import REPO, run


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin']: p.add_argument('--'+name,required=True,type=Path)
    p.add_argument('--arm-toolchain',type=Path)
    p.add_argument('--dotnet',required=True); p.add_argument('--target',choices=['model-arm','model-host'],default='model-arm')
    a = p.parse_args(); out = a.output.resolve()
    if a.target == 'model-arm' and a.arm_toolchain is None: p.error('--arm-toolchain is required for ARM execution')
    if out.is_relative_to(REPO): p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    spec = importlib.util.spec_from_file_location('source_package',REPO/'tooling/package-collections.py')
    module = importlib.util.module_from_spec(spec); spec.loader.exec_module(module)
    package = module.package(out/'feed')
    second = module.package(out/'repeat-feed')
    assert package.read_bytes() == second.read_bytes(), 'Identical source packages must be deterministic'
    with zipfile.ZipFile(package) as archive:
        manifest = json.loads(archive.read('nilframework-package.json'))
        for name,digest in manifest['files'].items(): assert hashlib.sha256(archive.read(name)).hexdigest() == digest
    app = out/'application with spaces'; app.mkdir(exist_ok=True)
    (app/'Program.cs').write_bytes((REPO/'samples/CollectionLookup/Program.cs').read_bytes())
    root = ET.Element('Project',Sdk='Microsoft.NET.Sdk'); props = ET.SubElement(root,'PropertyGroup')
    for key,value in {'TargetFramework':'net10.0','Nullable':'enable','DebugType':'portable',
                      'NilFrameworkEntryPoint':'NilFramework.Samples.CollectionLookup.Program.Main','NilFrameworkExpectedResult':'255',
                      'NilFrameworkHeapBytes':'32768','NilFrameworkStressGc':'true','RestoreSources':str(out/'feed'),
                      'RestorePackagesPath':str(out/'packages'),'NuGetAudit':'false'}.items():
        ET.SubElement(props,key).text = value
    items = ET.SubElement(root,'ItemGroup'); ET.SubElement(items,'PackageReference',Include='NilFramework.Collections',Version=manifest['version'])
    ET.SubElement(root,'Import',Project=str(REPO/'sdk/NilFramework.Native.targets'))
    project = app/'Packaged.csproj'; ET.ElementTree(root).write(project,encoding='unicode')
    command = [sys.executable,REPO/'tooling/build-native-project.py','--project',project,'--configuration','Release','--target',a.target,
         '--output',out/'build','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--run-model']
    if a.arm_toolchain: command += ['--arm-toolchain',a.arm_toolchain]
    run(command,out/'build.log')
    raw = run([a.dotnet,'msbuild',project,'-p:NilFrameworkSkipNativeBuild=true','-p:Configuration=Release','-p:ArtifactsPath='+str(out/'build/managed'),'-getItem:Compile'],out/'compile-items.json')
    compilation = json.loads(raw[raw.index('{'):])['Items']['Compile']
    paths = [item['FullPath'] for item in compilation]
    assert len(paths) == len(set(paths)), 'Source package included duplicate compiler inputs'
    profile = [path for path in paths if 'contentFiles' in path]
    expected = {name for name in manifest['files'] if name.startswith('contentFiles/') and name.endswith('.cs')}
    actual = {path.replace('\\','/').split('/contentFiles/',1)[1] for path in profile}
    assert {'contentFiles/'+name for name in actual} == expected, 'Source package dependency closure differs from actual compilation'
    report = json.loads((out/'build/build-report.json').read_text())
    assert report['modelExecution'] == {'result':255,'status':0,'expected':255}
    (out/'report.json').write_text(json.dumps({'result':'pass','package':str(package),'deterministic':True,
        'sourceFiles':len(profile),'model':report,'privateValidationOnly':True,'hardwareValidated':False},indent=2)+'\n')
    print('PASS local NuGet restore, source selection, deterministic manifest, packaged model')


if __name__ == '__main__': main()
