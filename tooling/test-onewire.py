"""1-Wire ROM search and optional bus ownership/error CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples60final');p.add_argument('--snapshot',type=Path);p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm']);p.add_argument('--riscv-gcc',type=Path)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
project=out/'OneWire.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkTasks>true</NilFrameworkTasks><NoWarn>0436</NoWarn>'
items='<Compile Include="'+str(REPO/'tests/onewire/Cases.cs')+'"/>'
if a.snapshot:items+='<Compile Include="'+str(a.snapshot/'samples/1-Wire/Program.cs')+'"/><Compile Include="'+str(REPO/'tests/onewire/OriginalWrapper.cs')+'"/>'
if a.feed:
 properties+='<NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
else:imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/OneWire/'+config.lower()+'/OneWire.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/OneWire/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Discovery','Failures','Oom','Unavailable']+(['Original'] if a.snapshot else []):
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'OneWire.ll'
   method='OneWireTests.OriginalWrapper.Run' if entry=='Original' else 'OneWireTests.Cases.'+entry
   run([a.dotnet,a.compiler,assembly,method,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DOW_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   result=model(a,folder,ir,[REPO/'framework/native/onewire.c',REPO/'tests/onewire/model.c'],entry='run_onewire',arch=arch,opt='0' if config=='Debug' else '2',repeat=3);result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'optional 1-Wire core and deterministic wired-AND multi-ROM peer; no MCU SDK or electrical timing','checks':checks},indent=2)+'\n',encoding='utf-8')
