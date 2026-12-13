"""Explicit one-line Random sample adaptation; the pinned original stays unchanged."""
import argparse,difflib,hashlib,json,subprocess
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
for key in ['snapshot','output','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples33')
a=p.parse_args();out=a.output.resolve();snapshot=a.snapshot.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(snapshot):p.error('Use external outputs')
if subprocess.check_output(['git','-C',str(snapshot),'rev-parse','HEAD'],text=True).strip()!='33488311b6c09aa7e019eba41822c57ef0939925':p.error('Wrong source snapshot')
if subprocess.check_output(['git','-C',str(snapshot),'status','--porcelain'],text=True).strip():p.error('Use a clean original snapshot')
out.mkdir(parents=True,exist_ok=True);original=snapshot/'samples/System.Random/Program.cs';text=original.read_text(encoding='utf-8')
before='Debug.WriteLine(buffer[counter++].ToString());';after='Debug.WriteLine(buffer[counter].ToString()); counter++;'
assert text.count(before)==1
patch=REPO/'tests/compatibility/patches/samples-random-release-counter.patch'
assert patch.read_text()==''.join(difflib.unified_diff(text.splitlines(True),text.replace(before,after).splitlines(True),fromfile='a/samples/System.Random/Program.cs',tofile='b/samples/System.Random/Program.cs',n=1))
source=out/'Program.cs';source.write_text(text.replace(before,after),encoding='utf-8')
project=out/'AdaptedRandom.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.framework_version+'"/></ItemGroup></Project>')
checks=[]
for configuration in ['Debug','Release']:
    folder=out/configuration;folder.mkdir(exist_ok=True)
    run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],folder/'build.log')
    assets=json.loads((out/'managed/obj/AdaptedRandom/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
    framework=out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll'
    assembly=out/('managed/bin/AdaptedRandom/'+configuration.lower()+'/AdaptedRandom.dll');ir=folder/'Probe.ll'
    run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'SystemRandom.Sample.Program.Main',ir,'--objects=arm32','--reference='+str(framework),*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
    run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-O2','-c',ir,'-o',folder/'Probe.o'],folder/'llvm.log')
    checks.append({'project':'samples/System.Random/System.Random.nfproj','configuration':configuration,'status':'arm-object-pass','log':str(folder/'llvm.log'),'sourcePatches':1,'sourceVariant':'explicit counter increment outside Conditional argument'})
probe=out/'probe-report.json';probe.write_text(json.dumps({'result':'complete','checks':checks},indent=2)+'\n')
run([__import__('sys').executable,REPO/'tooling/test-samples-execution.py','--report',probe,'--output',out/'execution','--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain,'--normal-gc','--random-cycles','3','--instructions','100000000'],out/'execution.log')
execution=json.loads((out/'execution/report.json').read_text());assert len(execution['checks'])==2 and all(c['status']=='observation-boundary' for c in execution['checks']),execution
for row in execution['checks']:row['result']='pass-bounded-adapted-source'
patch=REPO/'tests/compatibility/patches/samples-random-release-counter.patch'
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-adapted-source','runtimeAbi':5,'hardwareAccessed':False,'originalSourcesModified':False,'originalSha256':hashlib.sha256(original.read_bytes()).hexdigest(),'adaptedSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'patchSha256':hashlib.sha256(patch.read_bytes()).hexdigest(),'checks':execution['checks']},indent=2)+'\n')
