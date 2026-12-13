"""Actual pinned nanoFramework JSON parser/converters with explicit class schemas."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
from json_sources import prepare
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','feed','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--sources-cache',type=Path)
p.add_argument('--configuration-sample',type=Path,help='Pinned clean Samples snapshot; execute original JSON Main with explicit read-stream disposal')
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples203');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/nanoframework-json.lock.json').read_text(encoding='utf-8'));sources=materialize(lock,a.sources_cache or out/'sources',False);compiled,ports=prepare(sources,out/'ports',REPO)
(out/'ports.json').write_text(json.dumps(ports,indent=2),encoding='utf-8')
dependency=out/'Json.csproj';dependency.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><AssemblyName>nanoFramework.Json</AssemblyName><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><DefineConstants>NANOFRAMEWORK_1_0</DefineConstants><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in compiled)+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
fixture_sources=[REPO/'tests/json-contracts/Cases.cs'];sample_port=None
if a.configuration_sample:
 import hashlib,subprocess
 if subprocess.check_output(['git','-C',str(a.configuration_sample),'rev-parse','HEAD'],text=True).strip()!='33488311b6c09aa7e019eba41822c57ef0939925' or subprocess.check_output(['git','-C',str(a.configuration_sample),'status','--porcelain','--untracked-files=all'],text=True).strip():raise ValueError('Use the clean pinned Samples snapshot')
 sample_root=a.configuration_sample/'samples/Json/JsonConfigurationStore';original=sample_root/'ConfigurationStore.cs';text=original.read_text(encoding='utf-8-sig');needle='var json = new FileStream(_configFile, FileMode.Open);'
 if text.count(needle)!=1:raise ValueError('Unexpected configuration sample stream ownership')
 target=out/'ConfigurationStore.cs';target.write_text(text.replace(needle,'using var json = new FileStream(_configFile, FileMode.Open);'),encoding='utf-8');sample_port={'original':str(original),'originalSha256':hashlib.sha256(original.read_bytes()).hexdigest(),'compiled':str(target),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'change':'explicitly dispose GetConfig read stream; no automatic finalization fallback'}
 fixture_sources=[sample_root/'Program.cs',sample_root/'Configuration.cs',target,REPO/'tests/json-contracts/ConfigurationWrapper.cs']
consumer=out/'Checks.csproj';consumer.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in fixture_sources)+'<ProjectReference Include="'+str(dependency)+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',consumer,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Checks/'+config.lower()+'/Checks.dll');dependency_dll=assembly.parent/'nanoFramework.Json.dll';assets=json.loads((out/'managed/obj/Checks/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Json.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,('JsonConfigurationChecks.Run' if a.configuration_sample else 'JsonChecks.Run'),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--reference='+str(dependency_dll),'--resolver=shadow','--max-methods=2048',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
  a.native_flags=['-I'+str(REPO/'framework/native')]
  native=[REPO/'framework/native/files.c',REPO/'tests/json-contracts/configuration_model.c'] if a.configuration_sample else [REPO/'tests/json-contracts/model.c']
  result=model(a,folder,ir,native,entry='run_json_configuration' if a.configuration_sample else 'run_json',arch=arch,opt='2');result.update(configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS JSON contracts',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'sourceLock':lock,'ports':ports,'samplePort':sample_port,'originalMainUnchanged':bool(a.configuration_sample),'scope':'Actual parser/converters with explicitly registered class members; no general reflection or loader'},indent=2),encoding='utf-8')
