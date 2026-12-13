"""Pinned nanoFramework HTTP client over a partial-I/O TCP peer, no hardware.

Consumes the separately owned HTTP module built by the Samples probe. Both C#
configurations execute with native O2; this test is not a firmware size claim.
"""
import argparse, hashlib, json, os
from pathlib import Path
from interop_models import REPO, run, model

p=argparse.ArgumentParser(description=__doc__)
for name in ['output','probe','feed','tool','reference-pack','llvm-bin','arm-toolchain']:
 p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--framework-version',required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
inventory=json.loads((a.probe/'report.json').read_text())
project=next(x for x in inventory['projects'] if x['project']=='samples/HTTP/HttpWebRequest/HttpWebRequest.nfproj')
directory=Path(project['directory']);checks=[]
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000
a.native_flags=['-I'+str(REPO/'framework/native')]
for config in ['Debug','Release']:
 folder=out/config;folder.mkdir(exist_ok=True)
 http=directory/('managed/bin/'+project['generatedName']+'/'+config.lower()+'/NilFramework.Net.Http.dll')
 reference=directory/('managed/obj/NilFramework.Net.Http/'+config.lower()+'/ref/NilFramework.Net.Http.dll')
 csproj=folder/'Checks.csproj'
 def write_project(profile=None):
  csproj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>'+('<NilFrameworkReferenceProfileDirectory>'+str(profile)+'</NilFrameworkReferenceProfileDirectory>' if profile else '')+'</PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/http-client/Cases.cs')+'"/><Reference Include="NilFramework.Net.Http"><HintPath>'+str(reference)+'</HintPath><Private>false</Private></Reference><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
 write_project();run([a.dotnet,'restore',csproj,'--nologo','-p:ArtifactsPath='+str(folder/'managed')],folder/'restore.log')
 assets=json.loads((folder/'managed/obj/Checks/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));package=out/'packages'/assets['libraries'][key]['path'];framework=package/'lib/net10.0/NilFramework.Framework.dll'
 manifest=folder/'providers.json';manifest.write_text(json.dumps({'format':1,'assemblies':[{'path':str(reference),'sha256':hashlib.sha256(reference.read_bytes()).hexdigest()}]}))
 overlay=folder/'profile';run([a.dotnet,a.tool,'with-providers',package/'ref/net10.0/NilFramework.Framework.dll',a.reference_pack,overlay,manifest],folder/'profile.log')
 write_project(overlay);run([a.dotnet,'build',csproj,'-c',config,'--nologo','-p:ArtifactsPath='+str(folder/'managed')],folder/'build.log')
 assembly=folder/('managed/bin/Checks/'+config.lower()+'/Checks.dll')
 for arch in ['arm','host']:
  target=folder/arch;target.mkdir(exist_ok=True);ir=target/'Http.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'HttpClientChecks.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods=1024','--reference='+str(framework),'--reference='+str(http),*(['--optimize'] if config=='Release' else [])],target/'aot.log')
  metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
  native=[REPO/'tests/http-client/model.c',*[REPO/'framework/native'/(n+'.c') for n in ['sockets','dns','netif','tls']]]
  result=model(a,target,ir,native,entry='run_http',arch=arch,opt='2')
  result.update(configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS HTTP client',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'hardwareAccessed':False,'runtimeAbi':5,'scope':'Actual pinned HTTP client; partial TCP I/O; explicit disposal; plaintext GET only, no TLS/server acceptance','sourceDependencies':project['sourceDependencies']},indent=2),encoding='utf-8')
