"""Unmodified Socket.Client through production APIs and deterministic network peer."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path,required=True)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples52')
p.add_argument('--snapshot',type=Path,required=True)
p.add_argument('--wifi',action='store_true')


a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
os.environ['RestorePackagesPath']=str(out/'packages')
source=a.snapshot/'samples/Networking/Socket.Client/Program.cs'
project=out/'Client.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(REPO/'tests/samples-network/ClientWrapper.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
if a.wifi:
 project.write_text(project.read_text().replace('<TargetFramework>', '<DefineConstants>$(DefineConstants);HAS_WIFI</DefineConstants><TargetFramework>'))
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=500000000;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Client/'+config.lower()+'/Client.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Client/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Run']:
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'ClientWrapper.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native')]
   native=[REPO/'framework/native/netif.c',REPO/'framework/native/dns.c',REPO/'framework/native/sockets.c',REPO/'tests/samples-network/client_model.c']
   if a.wifi:a.native_flags+=['-DCLIENT_WIFI_MODEL=1'];native.append(REPO/'framework/native/wifi.c')
   result=model(a,folder,ir,native,entry='run_client',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=(8 if a.wifi else 3),allocatorWarmupEntries=(2 if a.wifi else 1),forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
import hashlib
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-main','runtimeAbi':5,'hardwareAccessed':False,'sourcePatches':0,'wifiConfiguration':a.wifi,'sourceSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'backend':'production managed APIs and native cores with deterministic HTTP/DNS/Ethernet peer; no MCU SDK or live network','boundary':'original infinite Sleep raises explicit NotSupported; wrapper drains original CTS timer after 60001 model milliseconds','checks':checks},indent=2)+'\n')
