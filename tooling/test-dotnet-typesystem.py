"""Build pinned upstream TypeSystem in isolation, compare CLR binding, run the existing MCU backend.

The pinned component is also a host dependency of the default compiler. No board or UI access.
"""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
from interop_models import REPO, run


def sha(path): return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ['output','llvm-bin']: p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--arm-toolchain',type=Path)
    p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
    p.add_argument('--dotnet',required=True); p.add_argument('--sources',type=Path)
    a = p.parse_args(); out = a.output.resolve()
    if 'arm' in a.architectures and a.arm_toolchain is None: p.error('--arm-toolchain is required for ARM')
    if out.is_relative_to(REPO): p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    report_path = out/'report.json'; report_path.write_text('{"result":"running","hardwareValidated":false}\n')
    # A successful experiment must leave the actual compiler, runtime and profiles unchanged.
    production = [path for folder in ['compiler','runtime','framework','sdk'] for path in (REPO/folder).rglob('*')
                  if path.is_file() and not any(part in ['bin','obj','__pycache__'] for part in path.parts)]
    production_hashes = {str(path):sha(path) for path in production}
    lock_path = REPO/'tests/typesystem/upstream.lock.json'
    lock = json.loads(lock_path.read_text(encoding='utf-8')); source_root = (a.sources or out/'sources').resolve()
    if source_root.is_relative_to(REPO): p.error('Upstream source cache must stay outside checkout')
    run([sys.executable,REPO/'tooling/prepare-compatibility-libraries.py','--output',source_root,'--manifest',lock_path],out/'sources.log')
    upstream = source_root/lock['repositories'][0]['id']
    items = lock['repositories'][0]['files']
    original = ET.parse(upstream/lock['project']).getroot()
    assert len(original.findall('.//Compile')) == len([f for f in items if f['path'].endswith('.cs')])
    project_root = ET.Element('Project',Sdk='Microsoft.NET.Sdk'); props = ET.SubElement(project_root,'PropertyGroup')
    for key,value in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false',
                      'EnableDefaultEmbeddedResourceItems':'false','AllowUnsafeBlocks':'true',
                      'DefineConstants':'DISABLE_UNMANAGED_PDB_SYMBOLS','RootNamespace':'Internal.TypeSystem',
                      'AssemblyName':'NilFramework.Upstream.TypeSystem','Nullable':'disable','LangVersion':'latest'}.items():
        ET.SubElement(props,key).text = value
    group = ET.SubElement(project_root,'ItemGroup')
    for item in items:
        path = item['path']
        if path.endswith('.cs'): ET.SubElement(group,'Compile',Include=str(upstream/path))
        elif path.endswith('.resx'):
            resource = ET.SubElement(group,'EmbeddedResource',Include=str(upstream/path))
            ET.SubElement(resource,'LogicalName').text = 'Internal.TypeSystem.Strings.resources'
    project = out/'Upstream.csproj'; ET.ElementTree(project_root).write(project,encoding='unicode')
    started = time.monotonic()
    run([a.dotnet,'build',project,'-c','Release','--nologo'],out/'upstream-build.log')
    build_seconds = time.monotonic()-started
    upstream_dll = out/'bin/Release/net10.0/NilFramework.Upstream.TypeSystem.dll'
    assets = json.loads((out/'obj/project.assets.json').read_text(encoding='utf-8'))
    assert not any(item.get('type') == 'package' for item in assets['libraries'].values()), 'Unexpected upstream NuGet dependency'
    run([a.dotnet,'build',REPO/'experiments/DotNetTypeSystem/Probe.csproj','-c','Release','--nologo',
         '-p:ArtifactsPath='+str(out/'probe'),'-p:UpstreamTypeSystemLibrary='+str(upstream_dll)],out/'probe-build.log')
    fixture = out/'fixture'
    for name in ['Application','Twin','Forwarder']:
        run([a.dotnet,'build',REPO/('tests/typesystem/'+name+'/'+name+'.csproj'),'-c','Release','--nologo',
             '-p:ArtifactsPath='+str(fixture),'-p:NilFrameworkSkipNativeBuild=true'],out/(name+'-build.log'))
    probe = out/'probe/bin/Probe/release/Probe.dll'
    app = fixture/'bin/Application/release/Application.dll'; library = fixture/'bin/Library/release/Library.dll'
    for repeat in range(3):
        run([a.dotnet,probe,app,library,out/('resolver-'+str(repeat)+'.json'),fixture/'bin/Twin/release/Twin.dll',
             fixture/'bin/Forwarder/release/Forwarder.dll'],out/('resolver-'+str(repeat)+'.log'))
    resolver = [json.loads((out/('resolver-'+str(i)+'.json')).read_text()) for i in range(3)]
    assert all(r['result']=='pass' and len(r['checks'])>=64 for r in resolver)
    assert all(r['checks']==resolver[0]['checks'] for r in resolver)
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo',
         '-p:UpstreamTypeSystemLibrary='+str(upstream_dll)],out/'compiler-build.log')
    tools = ['--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin]
    if a.arm_toolchain: tools += ['--arm-toolchain',a.arm_toolchain]
    models = []
    for config in ['Debug','Release']:
        for target in ['model-'+arch for arch in a.architectures]:
            folder = out/(target+'-'+config)
            run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/typesystem/Application/Application.csproj',
                 '--output',folder,'--configuration',config,'--target',target,'--run-model',*tools],out/(target+'-'+config+'.log'))
            result = json.loads((folder/'build-report.json').read_text()); assert result['modelExecution']['result']==255
            for input_assembly in result['managedInputs']:
                assert 'Upstream.TypeSystem' not in input_assembly['Identity']
            models.append(result)
    # Upstream parsing is not permission to execute unsupported features on a MCU.
    compiler = REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    normalized = out/('model-'+a.architectures[-1]+'-Release/Application.managed/NilFramework.Linked.dll')
    rejected = []
    for entry in ['Nullable','Rectangular']:
        output = out/(entry+'.ll')
        result = subprocess.run(list(map(str,[a.dotnet,compiler,normalized,'NilFramework.Tests.TypeSystem.Entry.'+entry,output,'--objects=arm32'])),
                                cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
        (out/(entry+'-rejected.log')).write_text(result.stdout,encoding='utf-8')
        assert result.returncode == 1 and 'HA0001' in result.stdout and not output.exists(), result.stdout
        rejected.append(entry)
    assert all(sha(path)==digest for path,digest in production_hashes.items()), 'Production sources changed during the experiment'
    source_bytes = sum(f['bytes'] for f in items if f['path'].endswith('.cs'))
    source_lines = sum(len((upstream/f['path']).read_text(encoding='utf-8-sig').splitlines()) for f in items if f['path'].endswith('.cs'))
    report = {'result':'pass','hostOnly':True,'hardwareValidated':False,'productionCompilerChanged':False,'runtimeAbiChanged':False,
              'sourceTag':lock['repositories'][0]['tag'],'sourceCommit':lock['repositories'][0]['commit'],
              'lockSha256':sha(lock_path),'sourceFiles':len([f for f in items if f['path'].endswith('.cs')]),
              'sourceBytes':source_bytes,'sourceLines':source_lines,'hostLibraryBytes':upstream_dll.stat().st_size,
              'hostLibrarySha256':sha(upstream_dll),'upstreamBuildSeconds':round(build_seconds,3),'externalNugetDependencies':[],
              'resolverComparisonsPerRun':len(resolver[0]['checks']),'resolverIndependentRuns':len(resolver),
              'resolverReports':[str(out/('resolver-'+str(i)+'.json')) for i in range(3)],'models':models,
              'unsupportedTargetFeaturesRejected':[name for name in rejected if name != 'ClosedOverloads'],
              'currentResolverGaps':[],
              'interpretation':'Standalone host oracle plus legacy backend models. Method binding integration is validated separately by test-resolver-adapter.py.',
              'remaining':['Source-profile corelib/array-interface policy','Reference-assembly profile','Broader real-library/conformance coverage']}
    report_path.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print('PASS upstream host resolver, CLR oracle,',len(models),'existing-backend models, unsupported-target rejection')
    print(json.dumps({k:report[k] for k in ['sourceFiles','sourceBytes','sourceLines','hostLibraryBytes','resolverComparisonsPerRun']},indent=2))


if __name__ == '__main__': main()
