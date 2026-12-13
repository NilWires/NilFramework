"""MQTT 3.1.1 client of a project that sets NilFrameworkMqtt, against a scripted broker; no network I/O."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True)
p.add_argument('--entries',nargs='+',choices=['Session','Refusals','Recovery'],default=['Session','Refusals','Recovery'])
a=p.parse_args();out=a.output.resolve()
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Mqtt.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkMqtt>true</NilFrameworkMqtt><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/mqtt/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;a.model_flash_bytes=0x200000;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Mqtt/'+config.lower()+'/Mqtt.dll')
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Mqtt.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'MqttTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--max-methods=512',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native')];a.native_source_flags={}
   native=[REPO/'framework/native'/(n+'.c') for n in ['sockets','dns','netif','tls','x509']]+[REPO/'tests/mqtt/model.c']
   result=model(a,folder,ir,native,entry='run_mqtt',arch=arch,opt='0' if config=='Debug' else '2',repeat=1)
   result.update(entry=entry,configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS',config,arch,entry,metadata['compilation']['reachableMethods'],'methods',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'MQTT client over the production native socket service with a scripted broker that fragments both directions; no TLS, no external connection','checks':checks},indent=2)+'\n')
