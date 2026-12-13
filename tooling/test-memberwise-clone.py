"""Real shallow object cloning, precise GC references and OOM recovery on CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples151');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages');a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
project=out/'Clone.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/memberwise-clone/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Clone/'+config.lower()+'/Clone.dll');assets=json.loads((out/'managed/obj/Clone/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Clone.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'CloneCases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  checks.append(model(a,folder,ir,[REPO/'tests/memberwise-clone/model.c'],entry='run_clone',arch=arch,opt='0' if config=='Debug' else '2'));print('PASS clone',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'runtimeSourceChanged':False,'hardwareAccessed':False},indent=2))
