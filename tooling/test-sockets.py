"""Native socket service with deterministic protocol peers; no network I/O."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True)
p.add_argument('--lwip',type=Path,help='Pinned ESP lwIP headers; enables production SDK adapter over deterministic peers')
p.add_argument('--idf-port',type=Path);p.add_argument('--libc-include',type=Path)
p.add_argument('--disable-multicast',action='store_true')
p.add_argument('--entries',nargs='+',choices=['Options','OptionsUnavailable','Poll','PollUnavailable','Connect','MulticastUnavailable','Constructors','Multicast','Tcp','Udp6','Failures','Streams','Server','Capacity','Unavailable'],default=['Options','Poll','Connect','Constructors','Multicast','Tcp','Udp6','Failures','Streams','Server','Capacity','Unavailable'])
p.add_argument('--feed',type=Path,help='Use binary framework/reference assemblies instead of source imports')
p.add_argument('--framework-version',default='0.1.0-preview.30.samples49')
a=p.parse_args();out=a.output.resolve()
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if a.lwip and (not a.idf_port or not a.libc_include):p.error('--idf-port and --libc-include required with --lwip')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Sockets.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/sockets/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages')
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/sockets/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Sockets/'+config.lower()+'/Sockets.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Sockets/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Sockets.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'SocketTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DSOCKET_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else []),*(['-DSOCKET_MULTICAST_DISABLED=1'] if a.disable_multicast else []),*(['-DSOCKET_POLL_DISABLED=1'] if entry=='PollUnavailable' else []),*(['-DSOCKET_OPTIONS_DISABLED=1'] if entry=='OptionsUnavailable' else [])]
   native=[REPO/'framework/native/sockets.c',REPO/'tests/sockets/model.c']
   a.native_source_flags={}
   if a.lwip:
    from socket_sdk import prepare
    flags=prepare(folder/'sdk',a.lwip,a.idf_port,a.libc_include,host=arch=='host',multicast=not a.disable_multicast,poll=entry!='PollUnavailable')
    native=[REPO/'framework/native/sockets.c',REPO/'platforms/esp32/sockets.c',REPO/'tests/sockets/lwip_model.c',a.lwip/'src/core/def.c']
    a.native_source_flags={str(s):flags for s in native[1:]}
   native += [REPO/'framework/native/dns.c',REPO/'framework/native/netif.c']
   result=model(a,folder,ir,native,entry='run_sockets',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':('production ESP lwIP adapter with actual vendor socket declarations and deterministic protocol peers; no live network' if a.lwip else 'production native socket service with deterministic TCP/UDP peer; no SDK backend or external connection'),'checks':checks},indent=2)+'\n')
