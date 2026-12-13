"""Invariant owner context and bounded deferred set operations, CPU execution."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples83');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'CultureLinq.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>';items='<Compile Include="'+str(REPO/'tests/culture-linq/Cases.cs')+'"/>';imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>');a.sanitize=True;a.gc_sections=True;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'));assembly=out/('managed/bin/CultureLinq/'+configuration.lower()+'/CultureLinq.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/CultureLinq/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Culture','Except','Deferred','Equality']:
  for arch in ['host','arm']:
   folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'CultureLinq.ll';run([a.dotnet,a.compiler,assembly,'CultureLinqTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);result=model(a,folder,ir,[REPO/'framework/native/native_events.c',REPO/'tests/native-events/model.c'],entry='run_events',arch=arch,opt='0' if configuration=='Debug' else '2');result.update(entry=entry,configuration=configuration,forcedGc=True,persistentEntries=3);checks.append(result);print('PASS culture/LINQ',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'managedThreadCreation':False,'culture':'invariant only; rejects unsupported selection','checks':checks},indent=2)+'\n')
