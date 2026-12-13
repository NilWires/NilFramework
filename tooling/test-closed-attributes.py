"""Closed attribute/member projection for original Samples; explicit host lowering."""
import argparse,json,hashlib,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','snapshot','feed','llvm-bin','arm-toolchain','tool']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354');p.add_argument('--framework-version',default='0.1.0-preview.30.samples108');p.add_argument('--dotnet',required=True);p.add_argument('--desktop',action='store_true');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
shared=a.snapshot/'samples/Reflection/CustomAttributes.Shared';program=a.snapshot/('samples/Reflection/CustomAttributes.Desktop/Program.cs' if a.desktop else 'samples/Reflection/CustomAttributes/Program.cs')
sources=[program,*shared.glob('*.cs'),REPO/'tests/closed-attributes/Wrapper.cs']
lock=json.loads((REPO/'tests/closed-attributes/sources.json').read_text())
for name,digest in lock['files'].items():
 if hashlib.sha256((a.snapshot/name).read_bytes()).hexdigest()!=digest:raise ValueError('Original source hash mismatch: '+name)
props='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+a.platform+'</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>'
package='<PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="'+a.framework_version+'"/>'
raw=out/'Raw.csproj';raw.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+props+'</PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in sources)+package+'</ItemGroup></Project>')
# Independent desktop CLR metadata oracle, compiled from the same unchanged shared sources.
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'tests/closed-attributes/Oracle.cs',*shared.glob('*.cs')])+'</ItemGroup></Project>')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(oracle/'managed')],oracle/'build.log')
run([a.dotnet,oracle/'managed/bin/Oracle/release/Oracle.dll'],oracle/'result.json')
expected=json.loads((oracle/'result.json').read_text())
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',raw,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Raw/'+config.lower()+'/Raw.dll');folder=out/config;folder.mkdir(exist_ok=True);policy=folder/'policy.json';policy.write_text(json.dumps({'format':1,'inputSha256':hashlib.sha256(assembly.read_bytes()).hexdigest(),'types':['Reflection.CustomAttributes.MyClass1','MetadataOnly']}));generated=folder/'Generated.cs'
 run([a.dotnet,a.tool,'generate-closed-attributes',assembly,policy,generated],folder/'generate.log')
 metadata=json.loads(Path(str(generated)+'.json').read_text())['members']
 for item in expected['members']:
  assert item in metadata,('CLR oracle mismatch',item)
 actual_names=sorted(m['Name'] for m in metadata[1:9])
 assert actual_names==expected['methodNames'],('CLR method enumeration mismatch',actual_names,expected['methodNames'])
 helper=folder/'Support.csproj';helper.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+props+'</PropertyGroup><ItemGroup><Compile Include="'+str(generated)+'"/><Reference Include="Raw"><HintPath>'+str(assembly)+'</HintPath></Reference>'+package+'</ItemGroup></Project>')
 run([a.dotnet,'build',helper,'-c',config,'--nologo','-p:ArtifactsPath='+str(folder/'managed')],folder/'support-build.log');support=folder/('managed/bin/Support/'+config.lower()+'/Support.dll');adapted=folder/'lowered/Raw.dll'
 run([a.dotnet,a.tool,'lower-closed-attributes',assembly,support,adapted],folder/'lower.log')
 assets=json.loads((out/'managed/obj/Raw/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in ['host','arm']:
  path=folder/arch;path.mkdir(exist_ok=True);ir=path/'Attributes.ll'
  run([a.dotnet,a.compiler,adapted,'AttributeWrapper.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--reference='+str(support),'--resolver=shadow','--max-methods=512',*(['--optimize'] if config=='Release' else [])],path/'aot.log')
  result=model(a,path,ir,[REPO/'tests/closed-attributes/model.c'],entry='run_attributes',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config);checks.append(result);print('PASS attributes',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-explicit-closed-reflection-projection','runtimeAbi':5,'hardwareAccessed':False,'sourcesModified':False,'sourceHashes':{str(x):hashlib.sha256(x.read_bytes()).hexdigest() for x in sources},'checks':checks},indent=2)+'\n')
