"""BitConverter hexadecimal byte formatting against desktop oracle and CPU models."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--compiler',type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/byte-formatting/Cases.cs'
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><DefineConstants>STRING_ORACLE</DefineConstants></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Console.WriteLine(ByteFormattingTests.Cases.Formats()+":"+ByteFormattingTests.Cases.Errors());')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')));assert values==[255,255]
expected=dict(zip(['Formats','Errors'],values))
project=out/'ByteFormattingProfile.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.model_instruction_limit=500000000;a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    assembly=out/('managed/bin/ByteFormattingProfile/'+config.lower()+'/ByteFormattingProfile.dll')
    for entry,value in expected.items():
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Strings.ll'
            run([a.dotnet,a.compiler,assembly,'ByteFormattingTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_strings(void){return hex_app_run_once()==(int32_t)UINT32_C('+str(value&0xffffffff)+')&&hex_app_status==0?0:1;}\n')
            result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_strings',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,expected=value);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'modelInstructionLimit':a.model_instruction_limit,'backend':'managed byte formatter vs desktop BitConverter oracle; host/ARM CPU models','scope':'uppercase hyphenated bytes and ranged overloads, null/range/error contracts','checks':checks},indent=2)+'\n')
