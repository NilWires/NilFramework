"""Logical removable-volume events through native IRQ staging and fair scheduler sources."""
import argparse,json,os,hashlib
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples78');p.add_argument('--original',type=Path);p.add_argument('--entries',nargs='+');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
entries=a.entries or ['Retention','Fairness','Errors','Overflow','Oom','Unavailable']+([] if a.feed else ['RegistryCapacity'])+(['Original'] if a.original else [])
if a.feed and 'RegistryCapacity' in entries:p.error('RegistryCapacity is a framework-internal source check')
if 'Original' in entries and not a.original:p.error('Original requires --original')
out.mkdir(parents=True,exist_ok=True);project=out/'StorageEvents.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>';defines=[];items='<Compile Include="'+str(REPO/'tests/storage-events/Cases.cs')+'"/>';imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:defines+=['BINARY_STORAGE_EVENTS'];os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
if a.original:defines+=['ORIGINAL_STORAGE_EVENTS'];items+='<Compile Include="'+str(a.original.resolve())+'"/>'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'<DefineConstants>'+(';'.join(defines))+'</DefineConstants></PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/StorageEvents/'+config.lower()+'/StorageEvents.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/StorageEvents/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in entries:
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'StorageEvents.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'StorageEventTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DSTORAGE_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else []),*(['-DSTORAGE_MODEL_ORIGINAL=1'] if entry=='Original' else [])];a.native_source_flags={str(REPO/'framework/native/storage_events.c'):['-Dhex_storage_event_open=storage_model_core_open','-Dhex_storage_event_poll=storage_model_core_poll']};result=model(a,folder,ir,[REPO/'framework/native/native_events.c',REPO/'framework/native/storage_events.c',REPO/'tests/storage-events/model.c'],entry='run_storage_events',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,forcedGc=True,persistentEntries=1 if entry=='Original' else 3);checks.append(result);print('PASS storage events',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'production scalar storage/custom IRQ queues with lock fixture and managed scheduler, no mounted media or chip emulation','original':{'path':str(a.original),'sha256':hashlib.sha256(a.original.read_bytes()).hexdigest(),'patched':False,'scope':'subscriptions before infinite-sleep boundary, followed by explicit modeled insertion/removal; captured native token cleaned by harness before clearing statics'} if a.original else None,'checks':checks},indent=2)+'\n')
