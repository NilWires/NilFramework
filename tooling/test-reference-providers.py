"""Explicit reference-provider ownership fixture; not a Samples compatibility provider."""
import argparse,json,hashlib,os,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','feed','tool','reference-pack','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples148');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
provider=out/'Provider.csproj';provider.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>Profile.Provider</AssemblyName><EnableDefaultCompileItems>false</EnableDefaultCompileItems><ProduceReferenceAssembly>true</ProduceReferenceAssembly><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/reference-providers/Provider.cs')+'"/></ItemGroup></Project>')
run([a.dotnet,'build',provider,'-c','Release','--nologo','-p:ArtifactsPath='+str(out/'provider')],out/'provider.log');reference=out/'provider/obj/Provider/release/ref/Profile.Provider.dll';implementation=out/'provider/bin/Provider/release/Profile.Provider.dll'
# Restore a normal package consumer first to locate the installed canonical ref/lib pair.
consumer=out/'Consumer.csproj'
def project(profile=None):
 consumer.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>'+('<NilFrameworkReferenceProfileDirectory>'+str(profile)+'</NilFrameworkReferenceProfileDirectory>' if profile else '')+'</PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/reference-providers/Consumer.cs')+'"/><Reference Include="Profile.Provider"><HintPath>'+str(reference)+'</HintPath><Private>false</Private></Reference><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
project();run([a.dotnet,'restore',consumer,'--nologo','-p:ArtifactsPath='+str(out/'consumer')],out/'restore.log');assets=json.loads((out/'consumer/obj/Consumer/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));package=out/'packages'/assets['libraries'][key]['path'];framework=package/'lib/net10.0/NilFramework.Framework.dll';framework_ref=package/'ref/net10.0/NilFramework.Framework.dll'
baseline=subprocess.run([a.dotnet,'build',consumer,'-c','Release','--nologo','-p:ArtifactsPath='+str(out/'consumer')],capture_output=True,text=True)
(out/'baseline-ambiguity.log').write_text(baseline.stdout+baseline.stderr,encoding='utf-8')
assert baseline.returncode!=0 and 'CS0433' in baseline.stdout,'Fixture must demonstrate the original duplicate desktop type'
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
inputs={str(x):digest(x) for x in [reference,implementation,framework_ref]};manifest=out/'providers.json';manifest.write_text(json.dumps({'format':1,'assemblies':[{'path':str(reference),'sha256':digest(reference)}]}));overlay=out/'profile'
run([a.dotnet,a.tool,'with-providers',framework_ref,a.reference_pack,overlay,manifest],out/'profile.log');metadata=json.loads((overlay/'profile.json').read_text());assert metadata['providers'][0]['identity'].startswith('Profile.Provider,')
project(overlay);a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',consumer,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'consumer')],out/(config+'-build.log'));assembly=out/('consumer/bin/Consumer/'+config.lower()+'/Consumer.dll')
 for arch in ['host','arm']:
  target=out/(config+'-'+arch);target.mkdir(exist_ok=True);ir=target/'Consumer.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'Consumer.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--reference='+str(implementation),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],target/'aot.log')
  assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  result=model(a,target,ir,[REPO/'tests/reference-providers/model.c'],entry='run_provider',arch=arch,opt='0' if config=='Debug' else '2');checks.append(result);print('PASS reference provider',config,arch,flush=True)
negative=[]
for name,value in [('hash',{'format':1,'assemblies':[{'path':str(reference),'sha256':'0'*64}]}),('implementation',{'format':1,'assemblies':[{'path':str(implementation),'sha256':digest(implementation)}]}),('duplicate',{'format':1,'assemblies':[{'path':str(reference),'sha256':digest(reference)}]*2}),('framework-owner',{'format':1,'assemblies':[{'path':str(framework_ref),'sha256':digest(framework_ref)}]})]:
 policy=out/(name+'.json');policy.write_text(json.dumps(value));target=out/('refused-'+name);r=subprocess.run([a.dotnet,a.tool,'with-providers',framework_ref,a.reference_pack,target,policy],capture_output=True,text=True)
 (out/(name+'.log')).write_text(r.stdout+r.stderr);assert r.returncode!=0 and not list(target.glob('*.dll')) and not (target/'profile.json').exists(),name;negative.append(name)
assert all(digest(Path(path))==value for path,value in inputs.items())
before={str(x):digest(x) for x in overlay.iterdir() if x.is_file()}
refused=subprocess.run([a.dotnet,a.tool,'with-providers',framework_ref,a.reference_pack,overlay,manifest],capture_output=True,text=True)
assert refused.returncode!=0 and all(digest(Path(path))==value for path,value in before.items())
negative.append('nonempty-output-preserved')
(out/'report.json').write_text(json.dumps({'result':'pass','fixtureOnly':True,'sampleStatusesChanged':False,'runtimeAbi':5,'hardwareAccessed':False,'inputsPreserved':inputs,'checks':checks,'negative':negative},indent=2))
