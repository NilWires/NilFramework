"""Incremental MQTT framing and allocation-failure recovery on CPU models."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm']);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);checks=[]
project=out/'Framing.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'framework/networking/MqttFrameDecoder.cs',REPO/'tests/mqtt-framing/Cases.cs'])+'</ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Framing/'+config.lower()+'/Framing.dll')
 for entry in ['Run','Oom']:
  for arch in a.architectures:
   folder=out/(config+'-'+entry+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Framing.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'MqttFramingChecks.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   result=model(a,folder,ir,[REPO/'tests/mqtt-framing/model.c'],entry='run_mqtt_frame',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config,case=entry);checks.append(result);print('PASS MQTT framing',config,entry,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'scope':'Framing and bounded managed allocation only; not an MQTT client or a compatibility blocker closure'},indent=2),encoding='utf-8')
