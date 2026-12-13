"""Original SSL Main with explicit model CA resource override and real TLS engines."""
import argparse,datetime,hashlib,json,os
from pathlib import Path
from interop_models import REPO,run,model
from bearssl_tls import archive,DEFINES
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','snapshot','feed','llvm-bin','arm-toolchain','bearssl','archives']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--wifi',action='store_true');p.add_argument('--reject-certificate',action='store_true');p.add_argument('--dotnet',required=True);p.add_argument('--version',default='0.1.0-preview.30.samples108');p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--http-probe',type=Path,help='Run original HttpWebRequest Main using the pinned HTTP provider from this Samples probe')
p.add_argument('--tool',type=Path);p.add_argument('--reference-pack',type=Path)
a=p.parse_args();out=a.output.resolve()
if a.http_probe and (not a.tool or not a.reference_pack):p.error('--http-probe requires --tool and --reference-pack')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/samples-ssl.lock.json').read_text())
if a.http_probe:
 inventory=json.loads((a.http_probe/'report.json').read_text());http_name='HttpWebRequest_Wifi' if a.wifi else 'HttpWebRequest';http_project=next(x for x in inventory['projects'] if x['project']=='samples/HTTP/'+http_name+'/'+http_name+'.nfproj');source_name=next(x for x in http_project['sources'] if x.endswith('/Program.cs'));record=next(x for x in inventory['files'] if x['path']==source_name);lock={'program':{'path':source_name,'sha256':record['sha256']}}
source=a.snapshot/lock['program']['path'];assert hashlib.sha256(source.read_bytes()).hexdigest()==lock['program']['sha256']
generator=out/'generator';generator.mkdir(exist_ok=True)
(generator/'Generator.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/tls/FixtureGenerator.cs')+'"/></ItemGroup></Project>')
run([a.dotnet,'build',generator/'Generator.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'generator-managed')],out/'generator-build.log')
run([a.dotnet,out/'generator-managed/bin/Generator/release/Generator.dll',out/'fixtures','global-root-ca.chain-demos.digicert.com'],out/'generator.log')
def ticks(year):return (datetime.datetime(year,11,19)-datetime.datetime(1,1,1)).days*864000000000
header='#include <stdint.h>\n#define FIXTURE_UTC_TICKS INT64_C('+str(ticks(2026))+')\n#define FIXTURE_EXPIRED_TICKS INT64_C('+str(ticks(2031))+')\n'
for name in ['root','leaf','leaf-key','leaf-client-only','leaf-critical']:
 data=(out/'fixtures'/(name+'.der')).read_bytes();header+='static const uint8_t fixture_'+name.replace('-','_')+'_der[]={'+','.join(str(x) for x in data)+'};\n'
(out/'fixtures.h').write_text(header)
resources=out/'Resources.cs';root_bytes=(out/'fixtures/root.der').read_bytes()
if a.http_probe:
 resources.write_text('namespace HttpWebRequestSample;internal static class Resources {internal enum BinaryResources:short {DigiCertGlobalRootCA=1766}internal static byte[] GetBytes(BinaryResources id){if(id!=BinaryResources.DigiCertGlobalRootCA)throw new System.ArgumentException();return new byte[]{'+','.join(str(x) for x in root_bytes)+'};}}')
else:
 other=(source.parent/'Resources/DigiCert_Global_G2_Azure.cer').read_bytes()
 resources.write_text('namespace SecureClient;internal static class Resources {internal enum BinaryResources:short {DigiCert_Global_G2_Azure=-5408,DigiCertGlobalRootCA=1766}internal static byte[] GetBytes(BinaryResources id){if(id==BinaryResources.DigiCertGlobalRootCA)return new byte[]{'+','.join(str(x) for x in root_bytes)+'};if(id==BinaryResources.DigiCert_Global_G2_Azure)return new byte[]{'+','.join(str(x) for x in other)+'};throw new System.ArgumentException();}}')
project=out/'SslSample.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><DefineConstants>$(DefineConstants);'+('HAS_WIFI;' if a.wifi else '')+('SSL_SAMPLE_REJECT_CERT;' if a.reject_certificate else '')+'</DefineConstants><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [source,resources,REPO/('tests/samples-http/Wrapper.cs' if a.http_probe else 'tests/samples-ssl/Wrapper.cs')])+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
if a.http_probe:a.model_flash_bytes=0x200000 # Explicit 2 MiB computation model, not a board memory measurement.
for config in ['Debug','Release']:
 run([a.dotnet,('restore' if a.http_probe else 'build'),project,*(['-c',config] if not a.http_probe else []),'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assets=json.loads((out/'managed/obj/SslSample/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));refs=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 if a.http_probe:
  import xml.etree.ElementTree as ET
  provider_directory=Path(http_project['directory']);http=provider_directory/('managed/bin/'+http_project['generatedName']+'/'+config.lower()+'/NilFramework.Net.Http.dll');reference=provider_directory/('managed/obj/NilFramework.Net.Http/'+config.lower()+'/ref/NilFramework.Net.Http.dll')
  manifest=out/(config+'-providers.json');manifest.write_text(json.dumps({'format':1,'assemblies':[{'path':str(reference),'sha256':hashlib.sha256(reference.read_bytes()).hexdigest()}]}));overlay=out/(config+'-profile');package=out/'packages'/assets['libraries'][key]['path']
  run([a.dotnet,a.tool,'with-providers',package/'ref/net10.0/NilFramework.Framework.dll',a.reference_pack,overlay,manifest],out/(config+'-profile.log'))
  tree=ET.parse(project);root=tree.getroot();props=root.find('PropertyGroup');field=props.find('NilFrameworkReferenceProfileDirectory')
  if field is None:field=ET.SubElement(props,'NilFrameworkReferenceProfileDirectory')
  field.text=str(overlay);item=next((x for g in root.findall('ItemGroup') for x in g.findall('Reference') if x.get('Include')=='NilFramework.Net.Http'),None)
  if item is None:
   items=ET.SubElement(root,'ItemGroup');item=ET.SubElement(items,'Reference',Include='NilFramework.Net.Http');ET.SubElement(item,'HintPath');ET.SubElement(item,'Private').text='false'
  item.find('HintPath').text=str(reference);tree.write(project,encoding='utf-8',xml_declaration=True)
  run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-provider-build.log'));refs.append('--reference='+str(http))
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Ssl.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',out/('managed/bin/SslSample/'+config.lower()+'/SslSample.dll'),('HttpSampleWrapper.Run' if a.http_probe else 'SslSampleWrapper.Run'),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods='+('1024' if a.http_probe else '512'),*refs,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  library,flags=archive(a,Path(str(a.archives)+'-'+arch),arch);a.native_libraries=[library];a.native_flags=[*flags,'-I'+str(out),'-I'+str(REPO/'framework/native'),*['-D'+d for d in DEFINES if arch=='host' or not d.startswith('__STDC__=')],*(['-DSSL_SAMPLE_WIFI_MODEL=1'] if a.wifi else []),*(['-DSSL_SAMPLE_REJECT_CERT=1'] if a.reject_certificate else [])]
  native=[REPO/'framework/native'/name for name in ['sockets.c','tls.c','entropy.c','system.c','x509.c','x509_bearssl.c','dns.c','netif.c']]+[REPO/('tests/samples-http/model.c' if a.http_probe else 'tests/samples-ssl/model.c')]
  if a.wifi:native.append(REPO/'framework/native/wifi.c')
  result=model(a,folder,ir,native,entry='run_ssl_sample',arch=arch,opt='2' if a.http_probe else ('1' if config=='Debug' else '2'),repeat=1);result.update(configuration=config,reachableMethods=json.loads(ir.with_suffix('.nilframework.json').read_text())['compilation']['reachableMethods']);checks.append(result);print('PASS SSL Sample',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-main-with-model-ca','runtimeAbi':5,'hardwareAccessed':False,'externalNetworkAccess':False,'programModified':False,'source':lock,'resourceOverride':'DigiCertGlobalRootCA replaced by ephemeral model CA; server DNS leaf signed by it, validation enabled','parkingBoundary':'expected certificate rejection, wrapper drains CTS timer' if a.http_probe and a.reject_certificate else 'original infinite sleep explicitly refused, wrapper drains CTS timer','maxMethods':1024 if a.http_probe else 512,'httpClient':bool(a.http_probe),'wifiConfiguration':a.wifi,'certificateSignatureCorrupted':a.reject_certificate,'checks':checks},indent=2)+'\n')
