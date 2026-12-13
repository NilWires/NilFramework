"""Pinned Base64 example with explicit byte-comparison adaptation, correct NF symbol and identity-hash negative control."""
import argparse,difflib,hashlib,json,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['snapshot','output','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples35');a=p.parse_args();out=a.output.resolve();snapshot=a.snapshot.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(snapshot):p.error('Use external outputs')
if subprocess.check_output(['git','-C',str(snapshot),'rev-parse','HEAD'],text=True).strip()!='33488311b6c09aa7e019eba41822c57ef0939925':p.error('Wrong snapshot')
if subprocess.check_output(['git','-C',str(snapshot),'status','--porcelain'],text=True).strip():p.error('Use clean original snapshot')
out.mkdir(parents=True,exist_ok=True);original=snapshot/'samples/Converter.Base64/Base64TestingShared/TestCode.cs';text=original.read_text(encoding='utf-8')
old='base64DecodeConvertionResult.GetHashCode() != base64TestDecode.GetHashCode()';new='!Base64SamplePort.Check.Equal(base64DecodeConvertionResult, base64TestDecode)';assert text.count(old)==1
patch=REPO/'tests/compatibility/patches/samples-base64-byte-comparison.patch'
assert patch.read_text()==''.join(difflib.unified_diff(text.splitlines(True),text.replace(old,new).splitlines(True),fromfile='a/samples/Converter.Base64/Base64TestingShared/TestCode.cs',tofile='b/samples/Converter.Base64/Base64TestingShared/TestCode.cs',n=1))
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for variant in ['original','adapted']:
    root=out/variant;root.mkdir(exist_ok=True);source=root/'TestCode.cs';source.write_text(text if variant=='original' else text.replace(old,new),encoding='utf-8');project=root/'Base64Sample.csproj'
    project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><DefineConstants>$(DefineConstants);NANOFRAMEWORK_1_0</DefineConstants><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(REPO/'tests/base64/SamplePort.cs')+'"/><PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.framework_version+'"/></ItemGroup></Project>')
    for config in (['Debug'] if variant=='original' else ['Debug','Release']):
        run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(root/'managed')],root/(config+'-build.log'))
        assets=json.loads((root/'managed/obj/Base64Sample/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
        assembly=root/('managed/bin/Base64Sample/'+config.lower()+'/Base64Sample.dll')
        for arch in ['host','arm']:
            folder=root/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Base64Sample.ll';entry='Original' if variant=='original' else 'Run'
            run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'Base64SamplePort.Check.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_base64_sample(void){return hex_app_run_once()==255&&hex_app_status==0?0:1;}\n')
            check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_base64_sample',arch=arch,opt='0' if config=='Debug' else '2');check.update(project='samples/Converter.Base64/Base64Test/Base64Test.nfproj',configuration=config,sourcePatches=0 if variant=='original' else 1,variant=variant,backend='production managed Base64, synthetic app lifecycle, CPU model',result='verified identity-hash comparison incompatibility' if variant=='original' else 'pass actual encode/decode and content comparison');checks.append(check);print('PASS',variant,config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-selected-oracles','runtimeAbi':5,'hardwareAccessed':False,'originalSourcesModified':False,'symbol':'NANOFRAMEWORK_1_0','originalSha256':hashlib.sha256(original.read_bytes()).hexdigest(),'patchSha256':hashlib.sha256(patch.read_bytes()).hexdigest(),'checks':checks},indent=2)+'\n')
