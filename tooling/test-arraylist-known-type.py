"""Known typeof ArrayList specialization; preserve merged branches and overrides."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages');a.sanitize=True;a.gc_sections=True;checks=[]
for name in ['Known','Generic','Join','Override','Base']:
 folder=out/name;folder.mkdir(exist_ok=True);project=folder/(name+'.csproj');project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/('tests/arraylist-known-type/'+name+'.cs'))+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="0.1.0-preview.30.samples159"/></ItemGroup></Project>')
 for config in ['Debug','Release']:
  run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(folder/'managed')],folder/(config+'-build.log'));assembly=folder/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll');assets=json.loads((folder/('managed/obj/'+name+'/project.assets.json')).read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
  for arch in ['host','arm']:
   target=folder/(config+'-'+arch);target.mkdir(exist_ok=True);ir=target/'ArrayList.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,name+'.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--resolver=shadow','--max-methods=512',*(['--optimize'] if config=='Release' else [])],target/'aot.log')
   meta=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in meta['resolver']['checks']);reached=list(meta['methods'].values());specialized=any('ToArrayKnown' in m for m in reached);assert specialized==(name in ['Known','Generic','Base']),(name,specialized)
   if specialized:assert not any('TypeMetadata.CreateArray' in m for m in reached),'Known copy pulled dynamic allocation'
   result=model(a,target,ir,[REPO/'tests/arraylist-known-type/model.c'],entry='run_arraylist',arch=arch,opt='0' if config=='Debug' else '2');result.update(name=name,configuration=config,specialized=specialized);checks.append(result);print('PASS known array',name,config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2))
