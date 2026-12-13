"""Native CustomEvent IRQ staging and cooperative dispatch; no hardware."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--original-source',type=Path,help='Unmodified pinned NativeEvents/Program.cs')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Events.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/native-events/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.original_source:project.write_text(project.read_text().replace('<NoWarn>','<DefineConstants>ORIGINAL_NATIVE_EVENTS;DEBUG</DefineConstants><NoWarn>').replace('</ItemGroup>','<Compile Include="'+str(a.original_source.resolve())+'"/></ItemGroup>'))
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Events/'+config.lower()+'/Events.dll')
 for entry in (['Original'] if a.original_source else ['Queue','Failures','Fairness','Unavailable']):
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Events.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'NativeEventTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DEVENT_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   if a.original_source:a.native_flags+=['-DEVENT_MODEL_ORIGINAL=1']
   native=[REPO/'framework/native/native_events.c',REPO/'tests/native-events/model.c']
   result=model(a,folder,ir,native,entry='run_events',arch=arch,opt='0' if config=='Debug' else '2',repeat=1 if a.original_source else 3)
   result.update(entry=entry,configuration=config,persistentEntries=1 if a.original_source else 3,forcedGc=True,originalSubscriptionRetained=bool(a.original_source));checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'production native scalar IRQ queue with lock fixture and managed scheduler; no chip emulation','checks':checks},indent=2)+'\n')
