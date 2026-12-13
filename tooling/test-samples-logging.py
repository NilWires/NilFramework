"""Execute original Logging Main and actual pinned logger assemblies; no hardware."""
import argparse,json,hashlib,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','probe','feed','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples139');p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
report=json.loads((a.probe/'report.json').read_text());project=next(m for m in report['projects'] if m['project']=='samples/Logging/Logging.nfproj');directory=Path(project['directory']);checks=[]
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000
for config in ['Debug','Release']:
 folder=out/config;folder.mkdir(exist_ok=True);source=directory/('managed/bin/'+project['generatedName']+'/'+config.lower());app=source/(project['generatedName']+'.dll');deps=[source/(n+'.dll') for n in ['nanoFramework.Logging','nanoFramework.Logging.Serial','nanoFramework.Logging.Stream']]
 csproj=folder/'Checks.csproj';csproj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/samples-logging/Wrapper.cs')+'"/>'+''.join('<Reference Include="'+x.stem+'"><HintPath>'+str(x)+'</HintPath></Reference>' for x in [app,*deps])+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
 run([a.dotnet,'build',csproj,'-c',config,'--nologo','-p:ArtifactsPath='+str(folder/'managed')],folder/'build.log');assembly=folder/('managed/bin/Checks/'+config.lower()+'/Checks.dll');assets=json.loads((folder/'managed/obj/Checks/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in ['arm','host']:
  target=folder/arch;target.mkdir(exist_ok=True);ir=target/'Logging.ll'
  run([a.dotnet,a.compiler,assembly,'LoggingChecks.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods=512',*['--reference='+str(x) for x in [framework,app,*deps]],*(['--optimize'] if config=='Release' else [])],target/'aot.log')
  assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  result=model(a,target,ir,[REPO/'tests/samples-logging/model.c'],entry='run_logging',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config);checks.append(result);print('PASS Logging',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'upstreamSourcesModified':False,'dependencies':project['sourceDependencies'],'originalSourceHashes':{name:next(f['sha256'] for f in report['files'] if f['path']==name) for name in project['sources']},'scope':'Original default logger sample; managed bound static formatter; arbitrary reflection lookup not provided'},indent=2))
