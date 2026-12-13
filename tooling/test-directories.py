"""Managed directory API through optional native cursor provider, CPU models only."""
import argparse,json,os,hashlib
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--entries',nargs='+',choices=['Basic','Errors','Oom','Limits','VfsOwnership','Storage','StorageErrors','OriginalStorage','Recursive','RecursivePreflight'],default=['Basic','Errors','Oom','Limits']);p.add_argument('--feed',type=Path);p.add_argument('--esp-vfs',type=Path);p.add_argument('--storage-samples',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples72');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Directories.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/directories/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>',encoding='utf-8');a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=500000000;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/directories/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
if any(e in a.entries for e in ['VfsOwnership','Storage','StorageErrors','OriginalStorage']) and not a.esp_vfs:p.error('VfsOwnership requires --esp-vfs')
if a.esp_vfs:
 project.write_text(project.read_text().replace('<TargetFramework>','<DefineConstants>DIRECTORY_VFS_MODEL</DefineConstants><TargetFramework>'))
 header=a.esp_vfs/'components/newlib/platform_include/sys/dirent.h';overlay=out/'sdk/sys/dirent.h';overlay.parent.mkdir(parents=True,exist_ok=True);overlay.write_bytes(header.read_bytes())
if 'OriginalStorage' in a.entries:
 if not a.storage_samples:p.error('OriginalStorage requires --storage-samples')
 original=sorted(x for x in a.storage_samples.glob('Scenario*.cs') if x.name[8:9] in '12356789')
 if len(original)!=8:p.error('Expected eight original finite storage scenarios')
 text=project.read_text().replace('DIRECTORY_VFS_MODEL</DefineConstants>','DIRECTORY_VFS_MODEL;ORIGINAL_STORAGE_SAMPLE</DefineConstants>')
 text=text.replace('</ItemGroup>',''.join('<Compile Include="'+str(x.resolve())+'"/>' for x in original)+'</ItemGroup>');project.write_text(text)
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Directories/'+config.lower()+'/Directories.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Directories/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Directories.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'DirectoryTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);a.native_flags=['-I'+str(REPO/'framework/native'),'-DDIRECTORY_STRESS_GC='+('0' if entry in ('Limits','OriginalStorage') else '1'),'-DDIRECTORY_ENTRY_REPEAT='+('1' if entry=='Limits' else '3')];native=[REPO/'framework/native/files.c',REPO/'framework/native/directories.c',REPO/'tests/directories/model.c'];a.native_source_flags={}
   if a.esp_vfs:
    a.native_flags+=['-DDIRECTORY_VFS_MODEL=1'];native=native[:2]+[REPO/'platforms/esp32/files.c',REPO/'platforms/esp32/directories.c',REPO/'tests/directories/vfs_model.c'];a.native_source_flags={str(x):['-I'+str(out/'sdk'),'-isystem',str(a.arm_toolchain/'arm-none-eabi/include'),*(['-D__STDC__=1'] if arch=='host' else [])] for x in native[2:]}
   check=model(a,folder,ir,native,entry='run_directories',arch=arch,opt='0' if config=='Debug' else '2');check.update(entry=entry,configuration=config,forcedGc=entry not in ('Limits','OriginalStorage'),persistentEntries=1 if entry=='Limits' else 3);checks.append(check);print('PASS directories',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'managed API + production ESP VFS file/directory adapters with POSIX doubles' if a.esp_vfs else 'managed API + production directory/file service cores + deterministic in-memory BSP tree; no OS filesystem callbacks','realDirectoryHeader':{'path':str(header),'sha256':hashlib.sha256(header.read_bytes()).hexdigest()} if a.esp_vfs else None,'scope':'enumeration, create parents, empty delete, no-overwrite move, failure cleanup and allocation failure after cursor acquisition','checks':checks},indent=2)+'\n',encoding='utf-8')
