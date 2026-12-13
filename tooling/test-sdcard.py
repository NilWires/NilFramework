"""Optional SD-card lifecycle through the legacy nanoFramework API."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples79');p.add_argument('--entries',nargs='+');p.add_argument('--original',type=Path);p.add_argument('--file-access',type=Path);p.add_argument('--esp-vfs',type=Path);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
entries=a.entries or ['Legacy','Errors','Modern','ModernErrors','Unavailable']
if 'Original' in entries and not a.original:p.error('Original requires --original')
if 'FileAccess' in entries and not a.file_access:p.error('FileAccess requires --file-access')
out.mkdir(parents=True,exist_ok=True);project=out/'SdCard.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>';defines=[];items='<Compile Include="'+str(REPO/'tests/sdcard/Cases.cs')+'"/>';imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.original:items+='<Compile Include="'+str(REPO/'tests/sdcard/Original.cs')+'"/><Compile Include="'+str(a.original.resolve())+'"/>'
if a.file_access:
 if not a.esp_vfs:p.error('FileAccess requires --esp-vfs for the production VFS adapters')
 properties+='<NilFrameworkPlatform>ESP32</NilFrameworkPlatform><DefineConstants>DIRECTORY_VFS_MODEL</DefineConstants>'
 original_files=sorted(a.file_access.glob('*.cs'));items+=''.join('<Compile Include="'+str(x.resolve())+'"/>' for x in [REPO/'tests/sdcard/FileAccess.cs',*original_files])
 header=a.esp_vfs/'components/newlib/platform_include/sys/dirent.h';overlay=out/'sdk/sys/dirent.h';overlay.parent.mkdir(parents=True,exist_ok=True);overlay.write_bytes(header.read_bytes())
if a.feed:os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'<DefineConstants>'+(';'.join(defines))+'</DefineConstants></PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/SdCard/'+config.lower()+'/SdCard.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/SdCard/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in entries:
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'SdCard.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,('SdCardTests.Original.Run' if entry=='Original' else 'SdCardTests.FileAccessOriginal.Run' if entry=='FileAccess' else 'SdCardTests.Cases.'+entry),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DSD_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else [])];a.native_source_flags={};native=[REPO/'framework/native/sdcard.c',*([REPO/'framework/native/files.c',REPO/'framework/native/directories.c',REPO/'tests/sdcard/original_model.c'] if entry in ('Original','FileAccess') else [REPO/'framework/native/native_events.c',REPO/'tests/sdcard/model.c'])]
   if entry=='FileAccess':
    a.native_flags+=['-DSD_MODEL_FILE_ACCESS=1','-DDIRECTORY_VFS_MODEL=1','-DDIRECTORY_STRESS_GC=0'];native += [REPO/'platforms/esp32/files.c',REPO/'platforms/esp32/directories.c'];a.native_source_flags={str(x):['-I'+str(out/'sdk'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include'),*(['-D__STDC__=1'] if arch=='host' else [])] for x in [REPO/'tests/sdcard/original_model.c',*native[-2:]]}
   result=model(a,folder,ir,native,entry='run_sd_mount' if entry in ('Original','FileAccess') else 'run_sdcard',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,forcedGc=entry!='FileAccess',persistentEntries=3);checks.append(result);print('PASS SD card',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'fileAccessSources':[{'path':str(x),'sha256':__import__('hashlib').sha256(x.read_bytes()).hexdigest()} for x in original_files] if a.file_access else [],'originalSha256':__import__('hashlib').sha256(a.original.read_bytes()).hexdigest() if a.original else None,'backend':'production SD lifecycle core with deterministic BSP fixture; no physical media or SDK emulation','checks':checks},indent=2)+'\n')
