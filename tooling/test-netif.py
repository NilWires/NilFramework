"""Network-interface API and optional provider CPU models; no hardware I/O."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path)
p.add_argument('--netif-sdk',type=Path)
p.add_argument('--helper',action='store_true')
p.add_argument('--idf',type=Path)
p.add_argument('--libc-include',type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples50')


a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Netif.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkTasks>true</NilFrameworkTasks><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/('tests/netif/HelperCases.cs' if a.helper else 'tests/netif/Cases.cs'))+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages')
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/('tests/netif/HelperCases.cs' if a.helper else 'tests/netif/Cases.cs'))+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Netif/'+config.lower()+'/Netif.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Netif/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in (['Blocking','Monitoring'] if a.helper else ['Read','SdkFailure'] if a.netif_sdk else ['Read','Configure','Unavailable']):
  for arch in ['host','arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,('NetifTests.HelperCases.' if a.helper else 'NetifTests.Cases.')+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DNETIF_UNAVAILABLE=1'] if entry=='Unavailable' else [])]
   native=[REPO/'framework/native/netif.c',REPO/'framework/native/dns.c',REPO/'tests/netif/model.c']
   if a.netif_sdk:
    native.append(REPO/'platforms/esp32/netif.c')
    sdk=folder/'sdk';sdk.mkdir(exist_ok=True);(sdk/'sdkconfig.h').write_text('#define CONFIG_IDF_TARGET_ESP32C6 1\n')
    a.native_flags+=['-DNETIF_SDK=1','-I'+str(REPO/'platforms/esp32')]
    flags=['-I'+str(sdk),'-I'+str(a.netif_sdk/'components/esp_netif/include'),'-I'+str(a.netif_sdk/'components/esp_event/include'),'-I'+str(a.idf/'components/esp_common/include'),'-isystem',str(a.libc_include),*(['-D__STDC__=1'] if arch=='host' else [])]
    a.native_source_flags={str(source):flags for source in native if source.name in ['model.c','netif.c']}
   result=model(a,folder,ir,native,entry='run_netif',arch=arch,opt='0' if config=='Debug' else '2',repeat=3)
   result.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':('production ESP-IDF adapter with actual SDK declarations and deterministic SDK doubles' if a.netif_sdk else 'network-interface core and deterministic BSP provider; no SDK execution'),'checks':checks},indent=2)+'\n')
