"""Real pinned MQTT codecs over incremental complete frames; not a threaded client."""
import argparse,json,hashlib,os,subprocess
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
from mqtt_codec_sources import prepare
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','feed','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--snapshot',type=Path);p.add_argument('--dotnet',required=True);p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples203');p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm']);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/nanoframework-mqtt-codec.lock.json').read_text(encoding='utf-8'))
if a.snapshot:
 repo=lock['repositories'][0]
 if subprocess.check_output(['git','-C',str(a.snapshot),'rev-parse','HEAD'],text=True).strip()!=repo['commit'] or subprocess.check_output(['git','-C',str(a.snapshot),'status','--porcelain','--untracked-files=all'],text=True).strip():raise ValueError('Use the clean pinned MQTT snapshot')
 sources=[]
 for item in repo['files']:
  path=a.snapshot/item['path'];raw=path.read_bytes()
  if len(raw)!=item['bytes'] or hashlib.sha256(raw).hexdigest()!=item['sha256']:raise ValueError('Pinned MQTT source mismatch: '+str(path))
  if path.suffix=='.cs':sources.append(path)
else:sources=materialize(lock,out/'sources',False)
sources,ports=prepare(sources,out/'ports')
dependency=out/'Codec.csproj';dependency.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><AssemblyName>NilFramework.Mqtt.Codec</AssemblyName><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><DefineConstants>NANOFRAMEWORK_1_0</DefineConstants><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in sources)+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
consumer=out/'Checks.csproj';consumer.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'framework/networking/MqttFrameDecoder.cs',REPO/'tests/mqtt-framing/CodecCases.cs'])+'<ProjectReference Include="'+str(dependency)+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',consumer,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Checks/'+config.lower()+'/Checks.dll');codec=assembly.parent/'NilFramework.Mqtt.Codec.dll';assets=json.loads((out/'managed/obj/Checks/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Codec.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'MqttCodecChecks.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--reference='+str(codec),'--resolver=shadow','--max-methods=2048',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  metadata=json.loads(ir.with_suffix('.nilframework.json').read_text());assert all(x['agreement'] for x in metadata['resolver']['checks'])
  result=model(a,folder,ir,[REPO/'tests/mqtt-framing/model.c'],entry='run_mqtt_frame',arch=arch,opt='2');result.update(configuration=config,reachableMethods=metadata['compilation']['reachableMethods']);checks.append(result);print('PASS real MQTT codecs',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'sources':lock,'ports':ports,'scope':'MQTT 3.1.1 publish/ack codecs and framing only; no client workers, network, TLS or Samples blocker closure'},indent=2),encoding='utf-8')
