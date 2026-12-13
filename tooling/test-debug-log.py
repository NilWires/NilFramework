"""Bounded Debug capture, wrap/drop/GC/validation and erased Release side effects; no hardware."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM models')
out.mkdir(parents=True,exist_ok=True)
project=out/'DebugLog.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/debug-log/Cases.cs')+'"/><Compile Include="'+str(REPO/'framework/compatibility/nanoframework/Debug.cs')+'"/><Compile Include="'+str(REPO/'framework/compatibility/nanoframework/GC.cs')+'"/><Compile Include="'+str(REPO/'framework/compatibility/nanoframework/Console.cs')+'"/><Compile Include="'+str(REPO/'framework/compatibility/nanoframework/StringBuilder.cs')+'"/></ItemGroup></Project>')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=8192'];checks=[]
for configuration in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'))
    assembly=out/('managed/bin/DebugLog/'+configuration.lower()+'/DebugLog.dll')
    for arch in a.architectures:
        folder=out/(configuration+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'DebugLog.ll'
        run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'DebugLogTests.Cases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
        wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_debug_log(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
        check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_debug_log',arch=arch,opt='0' if configuration=='Debug' else '2')
        check.update(configuration=configuration);checks.append(check);print('PASS',configuration,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
