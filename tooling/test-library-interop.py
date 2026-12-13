"""Four separately compiled DLLs -> canonical IL -> real ARM/x64 code, no board."""
import argparse,json,subprocess,shutil
from pathlib import Path
from interop_models import REPO,run,model
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--dotnet',required=True);p.add_argument('--native-compiler',choices=['clang','gcc'],default='clang');a=p.parse_args()
    out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    project=REPO/'samples/LibraryInterop/App/App.csproj'
    run([a.dotnet,'build',project,'-c','Debug','--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
    app=out/'managed/bin/App/debug';compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    refs=['--reference='+str(app/(name+'.dll')) for name in ['Contracts','Driver','Interop']]
    prefix=[a.dotnet,compiler,app/'App.dll','NilFramework.Samples.Libraries.Program.Main']
    checks=[];linked=out/'linked'
    for arch in ['arm','host']:
        for opt in ['0','2']:
            folder=out/(arch+'-O'+opt);folder.mkdir(exist_ok=True);ir=folder/'LibraryInterop.ll'
            command=[*prefix,ir,'--objects='+('arm32' if arch=='arm' else 'host64'),*refs,'--link-dir='+str(linked)]
            if opt=='2':command+=['--optimize']
            run(command,folder/'aot.log')
            mapping=json.loads(ir.with_suffix('.nilframework.json').read_text(encoding='utf-8'))
            assert len(mapping['inputAssemblies'])==4 and not any(n.endswith('.Unused') for n in mapping['methods'].values())
            checks.append(model(a,folder,ir,[REPO/'samples/LibraryInterop/native.c',REPO/'tests/interop/library_start.c'],arch=arch,opt=opt))
            print('PASS',arch,'O'+opt,'4 DLLs, generic/interface/static initialization/exception, C callback and export, GC and teardown',flush=True)
    # The normalized image cache is validated by content hashes, not timestamps.
    manifest=linked/'link.manifest.json';before=manifest.read_bytes();stamp=manifest.stat().st_mtime_ns
    ir=out/'cache.ll';run([*prefix,ir,'--objects=arm32',*reversed(refs),'--link-dir='+str(linked)],out/'cache.log')
    assert manifest.read_bytes()==before and manifest.stat().st_mtime_ns==stamp
    wrong=out/'wrong-version'
    run([a.dotnet,'build',REPO/'samples/LibraryInterop/Contracts/Contracts.csproj','-c','Debug','--nologo','-p:AssemblyVersion=2.0.0.0','-p:ArtifactsPath='+str(wrong)],out/'wrong-version.log')
    negatives={'missing-library':refs[1:], 'duplicate-path':[refs[0],*refs],
               'wrong-version':['--reference='+str(wrong/'bin/Contracts/debug/Contracts.dll'),*refs[1:]],
               'ambiguous-identity':[*refs,'--reference='+str(wrong/'bin/Contracts/debug/Contracts.dll')]}
    stale=out/'stale-pdb';stale.mkdir(exist_ok=True);shutil.copy2(app/'Contracts.dll',stale/'Contracts.dll');shutil.copy2(app/'Driver.pdb',stale/'Contracts.pdb')
    negatives['stale-library-pdb']=['--reference='+str(stale/'Contracts.dll'),*refs[1:]]
    for name,arguments in negatives.items():
        bad=out/(name+'.ll');x=subprocess.run(list(map(str,[*prefix,bad,'--objects=arm32',*arguments])),cwd=REPO,text=True,encoding='utf-8',errors='replace',stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
        (out/(name+'.log')).write_text(x.stdout,encoding='utf-8')
        assert x.returncode!=0 and 'HA0001' in x.stdout and not bad.exists() and not bad.with_suffix('.interop.h').exists(),(name,x.stdout)
    # Both assemblies are actually referenced, but contain different CLI types
    # with the same full name. Reject instead of silently union-merging them.
    collision=out/'collision';collision.mkdir(exist_ok=True)
    (collision/'Types.cs').write_text('namespace NilFramework.Samples.Libraries {public struct Reading {public int Other;}} namespace Extra {public static class Marker {public static int Value()=>1;}}')
    (collision/'Collision.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
    run([a.dotnet,'build',collision/'Collision.csproj','--nologo'],out/'collision-library.log')
    root=out/'collision-app';root.mkdir(exist_ok=True)
    (root/'App.cs').write_text('public static class BadCase {public static int Entry()=>new NilFramework.Samples.Libraries.Box<int>(Extra.Marker.Value()).Read();}')
    import xml.etree.ElementTree as ET
    doc=ET.Element('Project',Sdk='Microsoft.NET.Sdk');group=ET.SubElement(doc,'PropertyGroup');ET.SubElement(group,'TargetFramework').text='net10.0';group=ET.SubElement(doc,'ItemGroup')
    for name,path in [('Contracts',app/'Contracts.dll'),('Collision',collision/'bin/Debug/net10.0/Collision.dll')]:ET.SubElement(ET.SubElement(group,'Reference',Include=name),'HintPath').text=str(path)
    ET.ElementTree(doc).write(root/'Bad.csproj');run([a.dotnet,'build',root/'Bad.csproj','--nologo'],out/'collision-app.log')
    bad=out/'type-collision.ll'
    result=subprocess.run(list(map(str,[a.dotnet,compiler,root/'bin/Debug/net10.0/Bad.dll','BadCase.Entry',bad,'--objects=arm32','--reference='+str(app/'Contracts.dll'),'--reference='+str(collision/'bin/Debug/net10.0/Collision.dll')])),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
    (out/'type-collision.log').write_text(result.stdout,encoding='utf-8');assert result.returncode and 'Type name collision' in result.stdout and not bad.exists()
    negatives['type-collision']=[]
    # A syntactically valid but incomplete cache must rebuild cleanly.
    manifest.write_text('{}',encoding='utf-8');run([*prefix,out/'recovered.ll','--objects=arm32',*refs,'--link-dir='+str(linked)],out/'cache-recovery.log')
    assert len(json.loads(manifest.read_text())['inputs'])==4
    report={'result':'pass','hardwareValidated':False,'nativeArmCompiler':a.native_compiler,'assemblies':['App','Driver','Contracts','Interop'],
            'checks':checks,'negativeChecks':list(negatives),'cache':'content hashes and deterministic input ordering; cache hit without rewriting',
            'limitations':['closed-world static link; no runtime loader','assembly-scoped duplicate type names rejected','only profile-compatible IL/BCL; not arbitrary .NET/NF binary compatibility']}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
