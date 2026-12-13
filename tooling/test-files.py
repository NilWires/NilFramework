"""File BCL -> production optional service -> bounded RAM volume, no host files."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--original-source',type=Path,help='Unmodified pinned BasicFileSystemExample/Program.cs')
p.add_argument('--esp-vfs',action='store_true',help='Production ESP VFS adapter over a RAM-backed POSIX double')
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Files.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/files/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.original_source:
 source=project.read_text().replace('<NoWarn>','<DefineConstants>ORIGINAL_FILES_SAMPLE</DefineConstants><NoWarn>').replace('</ItemGroup>','<Compile Include="'+str(a.original_source.resolve())+'"/></ItemGroup>')
 project.write_text(source)
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Files/'+config.lower()+'/Files.dll')
 for entry in (['Original'] if a.original_source else ['Basic','Errors','Partial','Unavailable']):
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Files.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'FileTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DFILE_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   native=[REPO/'framework/native/files.c',REPO/'tests/files/model.c']
   a.native_source_flags={}
   if a.esp_vfs:
    native=[REPO/'framework/native/files.c',REPO/'platforms/esp32/files.c',REPO/'tests/files/vfs_model.c']
    a.native_source_flags={str(s):['-isystem',str(a.arm_toolchain/'arm-none-eabi/include'),*(['-D__STDC__=1'] if arch=='host' else [])] for s in native[1:]}
   result=model(a,folder,ir,native,entry='run_files',arch=arch,opt='0' if config=='Debug' else '2')
   result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':('production ESP VFS adapter with RAM-backed POSIX double' if a.esp_vfs else 'production file service; explicit bounded RAM-volume test provider, no mounted SDK storage'),'checks':checks},indent=2)+'\n')
