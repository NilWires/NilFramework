"""FROZEN experimental client probe: known AOT Queue blocker, not a supported gate."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
from mqtt_client_sources import prepare
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--experimental-client',action='store_true',help='Explicitly run the frozen incomplete MQTT client probe')
for key in ['output','feed','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--snapshot',type=Path,required=True);p.add_argument('--layout-tool',type=Path,required=True);p.add_argument('--dotnet',required=True);p.add_argument('--arm-toolchain',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples203')
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm']);a=p.parse_args();out=a.output.resolve()
if not a.experimental_client:p.error('Frozen unfinished client; pass --experimental-client only for deliberate research')
if out.is_relative_to(REPO):p.error('Use external output')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
sources,ports=prepare(a.snapshot,out/'ports',a.dotnet,a.layout_tool)
project=out/'Client.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'framework/networking/MqttFrameDecoder.cs',REPO/'framework/networking/MqttFrameReceiver.cs',REPO/'framework/networking/CooperativeMqttWorker.cs',REPO/'framework/networking/MqttClientCooperative.cs',REPO/'tests/mqtt-framing/ClientCases.cs'])+''.join('<Compile Include="'+str(x)+'"/>' for x in sources)+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Client/'+config.lower()+'/Client.dll');assets=json.loads((out/'managed/obj/Client/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Client.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'MqttClientChecks.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--resolver=shadow','--max-methods=2048',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
  # Repeated stress collection and 40 cancel/restart cycles run with native O2
  # in both C# configurations; retain the default model instruction budget.
  result=model(a,folder,ir,[REPO/'framework/native/sockets.c',REPO/'framework/native/dns.c',REPO/'framework/native/netif.c',REPO/'tests/mqtt-framing/client_model.c'],entry='run_mqtt_client',arch=arch,opt='2');result.update(configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS actual MQTT client',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'externalNetworkAccess':False,'ports':ports,'scope':'Cooperative client plaintext frame receive through real socket service and deterministic TCP peer; not a full MQTT client or TLS receiver'},indent=2),encoding='utf-8')
