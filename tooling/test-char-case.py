"""Exhaustive four-operation BMP char casing against desktop .NET invariant culture."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);checks=[]
(out/'Oracle.cs').write_text('System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;System.Console.WriteLine(CharChecks.Digest());',encoding='utf-8')
project=out/'Chars.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/char-case/Cases.cs')+'"/><Compile Include="'+str(out/'Oracle.cs')+'"/></ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Chars/'+config.lower()+'/Chars.dll')
 expected=int(run([a.dotnet,assembly],out/(config+'-oracle.log')).strip())
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Chars.ll';(folder/'expected.h').write_text('#define EXPECTED_DIGEST UINT32_C('+str(expected)+')\n')
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'CharChecks.Digest',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  result=model(a,folder,ir,[REPO/'tests/char-case/model.c'],entry='run_char_case',arch=arch,opt='0' if config=='Debug' else '2',repeat=1);result.update(configuration=config,expectedDigest=expected,comparisons=65536*4);checks.append(result);print('PASS exhaustive char casing',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'runtimeAbi':5,'hardwareAccessed':False,'scope':'Four char casing operations, invariant culture, all 65536 UTF-16 code units including surrogates'},indent=2),encoding='utf-8')
