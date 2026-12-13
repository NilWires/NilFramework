"""C# SslStream over real portable TLS engines with forced GC, CPU models only."""
import argparse,datetime,hashlib,json,os
from pathlib import Path
from interop_models import REPO,run,model
from bearssl_tls import archive,DEFINES
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','bearssl','archives']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--faults',action='store_true');p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples86');p.add_argument('--entries',nargs='+',default=['RoundTrip','Certificates','Dependencies','Tamper','TamperAvailable','Contracts']);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);generator=out/'generator';generator.mkdir(exist_ok=True)
(generator/'Generator.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/tls/FixtureGenerator.cs')+'"/></ItemGroup></Project>')
run([a.dotnet,'build',generator/'Generator.csproj','-c','Release','--nologo'],out/'generator-build.log');run([a.dotnet,generator/'bin/Release/net10.0/Generator.dll',out/'fixtures'],out/'generator.log')
def ticks(year):return (datetime.datetime(year,11,19)-datetime.datetime(1,1,1)).days*864000000000
header='#include <stdint.h>\n#define FIXTURE_UTC_TICKS INT64_C('+str(ticks(2026))+')\n#define FIXTURE_EXPIRED_TICKS INT64_C('+str(ticks(2031))+')\n'
for name in ['root','leaf','leaf-key','leaf-client-only','leaf-critical']:
 data=(out/'fixtures'/(name+'.der')).read_bytes();header+='static const uint8_t fixture_'+name.replace('-','_')+'_der[]={'+','.join(str(x) for x in data)+'};\n'
(out/'fixtures.h').write_text(header);data_source=out/'Data.cs';data_source.write_text('namespace TlsTests;public static class Data {public static byte[] Root()=>new byte[]{'+','.join(str(x) for x in (out/'fixtures/root.der').read_bytes())+'};}')
project=out/'Tls.csproj';properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NoWarn>0436</NoWarn>';items='<Compile Include="'+str(REPO/'tests/tls/Cases.cs')+';'+str(data_source)+'"/>';imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/>';imports=''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>');a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'));assembly=out/('managed/bin/Tls/'+configuration.lower()+'/Tls.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Tls/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in ['host','arm']:
   library,flags=archive(a,Path(str(a.archives)+'-'+arch),arch);a.native_libraries=[library];a.native_flags=[*flags,'-I'+str(out),'-I'+str(REPO/'framework/native'),*['-D'+d for d in DEFINES if arch=='host' or not d.startswith('__STDC__=')]];folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Tls.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'TlsTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks']);result=model(a,folder,ir,[REPO/'framework/native/sockets.c',REPO/'framework/native/tls.c',REPO/'framework/native/entropy.c',REPO/'framework/native/system.c',REPO/'framework/native/x509.c',REPO/'framework/native/x509_bearssl.c',REPO/'tests/tls'/('fault_model.c' if a.faults else 'managed_model.c')],entry='run_managed_tls',arch=arch,opt='1' if configuration=='Debug' else '2',repeat=1);result.update(configuration=configuration,entry=entry,forcedGc=True,persistentEntries=3);checks.append(result);print('PASS C# real TLS',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'externalNetworkAccess':False,'providerFaultInjection':a.faults,'backend':'actual portable BearSSL ECDHE-RSA AES128-GCM engines, real generated CA/leaf and native encrypted peer; explicit deterministic model entropy/clock only','checks':checks},indent=2)+'\n')
