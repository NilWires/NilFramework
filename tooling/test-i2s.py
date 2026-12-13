"""I2S lifecycle/PCM buffer contract and USB debugger attachment query, CPU only."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples84');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Audio.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>';items='<Compile Include="'+str(REPO/'tests/i2s/Cases.cs')+'"/>';imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>');a.sanitize=True;a.gc_sections=True;checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'));assembly=out/('managed/bin/Audio/'+configuration.lower()+'/Audio.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Audio/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Transfer','Errors','Routes','DebuggerState','DebuggerAbsent','Unavailable']:
  for arch in ['host','arm']:
   folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Audio.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'AudioTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DI2S_MODEL_NO_AGENT=1'] if entry=='DebuggerAbsent' else []),*(['-DI2S_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else [])];result=model(a,folder,ir,[REPO/'framework/native/native_events.c',REPO/'framework/native/i2s.c',REPO/'framework/native/debugger.c',REPO/'tests/i2s/model.c'],entry='run_i2s',arch=arch,opt='0' if configuration=='Debug' else '2');result.update(entry=entry,configuration=configuration,forcedGc=True,persistentEntries=3);checks.append(result);print('PASS I2S',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'production I2S lifecycle core with deterministic PCM BSP fixture, no I2S peripheral/PIO/DMA or complete SDK emulation; optional existing USB agent query','checks':checks},indent=2)+'\n')
