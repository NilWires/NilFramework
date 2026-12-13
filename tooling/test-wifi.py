"""Wi-Fi service lifecycle, scan callbacks and credential/status CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path)
p.add_argument('--entries',nargs='+')
p.add_argument('--sdk',action='store_true')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--riscv-gcc',type=Path)
for key in ['idf','wifi','netif','libc-include']:p.add_argument('--'+key,type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples55')


a=p.parse_args();out=a.output.resolve()
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RV32')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if a.sdk and any(getattr(a,key) is None for key in ['idf','wifi','netif','libc_include']):p.error('--sdk requires --idf/--wifi/--netif/--libc-include')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Wifi.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkTasks>true</NilFrameworkTasks><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/('tests/wifi/SdkCases.cs' if a.sdk else 'tests/wifi/Cases.cs'))+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages')
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/('tests/wifi/SdkCases.cs' if a.sdk else 'tests/wifi/Cases.cs'))+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Wifi/'+config.lower()+'/Wifi.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Wifi/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries or (['Connect','Scan','Cleanup','Unavailable'] if a.sdk else ['Connect','Scan','Failures','Helper','Oom','Unavailable']):
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,('WifiSdkTests.Cases.' if a.sdk else 'WifiTests.Cases.')+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DWIFI_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   native=[REPO/'framework/native/wifi.c',REPO/'framework/native/netif.c',REPO/'tests/wifi/model.c']
   if a.sdk:
    from wifi_sdk import prepare
    native=[REPO/'framework/native/wifi.c',REPO/'framework/native/netif.c',REPO/'platforms/esp32/wifi.c',REPO/'tests/wifi/sdk_model.c']
    a.native_flags+=['-I'+str(REPO/'platforms/esp32')]
    flags=prepare(folder/'sdk',a.idf,a.wifi,a.netif,a.libc_include,host=arch=='host')
    a.native_source_flags={str(source):flags for source in native[2:]}
   result=model(a,folder,ir,native,entry='run_wifi',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':('production ESP-IDF Wi-Fi adapter with actual SDK declarations and deterministic deferred worker/SDK doubles; no RTOS or radio execution' if a.sdk else 'optional Wi-Fi native core with deterministic BSP radio; no MCU SDK or radio execution'),'checks':checks},indent=2)+'\n')
