"""Execute the pinned, unmodified ToStringTest.Output and compare bounded output with .NET."""
import argparse,hashlib,json,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['snapshot','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve();snapshot=a.snapshot.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(snapshot):p.error('External outputs required')
if subprocess.check_output(['git','-C',str(snapshot),'rev-parse','HEAD'],text=True).strip()!='33488311b6c09aa7e019eba41822c57ef0939925':p.error('Wrong snapshot')
if subprocess.check_output(['git','-C',str(snapshot),'status','--porcelain'],text=True).strip():p.error('Clean snapshot required')
source=snapshot/'samples/ToStringTest/ToStringTestingShared/TestCode.cs';out.mkdir(parents=True,exist_ok=True)
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('''System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
var capture=new System.IO.StringWriter();capture.NewLine="\\r\\n";var stdout=System.Console.Out;System.Console.SetOut(capture);ToStringTest.TestCode.Output();System.Console.SetOut(stdout);
string text=capture.ToString();uint h=2166136261;for(int i=0;i<System.Math.Min(512,text.Length);i++)h=unchecked((h^text[i])*16777619);h=unchecked((h^(uint)System.Math.Max(0,text.Length-512))*16777619);System.Console.WriteLine(unchecked((int)h));
''')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
expected=int(run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip())
wrapper=out/'Cases.cs';wrapper.write_text('''using System;using NilFramework.Diagnostics;
public static class ToStringSampleModel {public static int Run(){DebugLog.Clear();ToStringTest.TestCode.Output();char[] text=new char[512];int count=DebugLog.Read(text,0,text.Length);uint h=2166136261;for(int i=0;i<count;i++)h=unchecked((h^text[i])*16777619);h=unchecked((h^(uint)DebugLog.DroppedCharacters)*16777619);return unchecked((int)h);}}
''')
project=out/'ToStringModel.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(wrapper)+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=500000000;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/ToStringModel/'+config.lower()+'/ToStringModel.dll')
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'ToString.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'ToStringSampleModel.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  assert all(r['agreement'] for r in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  native=folder/'model.c';native.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_tostring(void){return hex_app_run_once()==(int32_t)UINT32_C('+str(expected&0xffffffff)+')&&hex_app_status==0?0:1;}')
  check=model(a,folder,ir,[REPO/'sdk/app_main.c',native],entry='run_tostring',arch=arch,opt='0' if config=='Debug' else '2');check.update(project='samples/ToStringTest/ToStringTest/ToStringTesting.nfproj',configuration=config,sourcePatches=0,backend='production managed formatting and bounded DebugLog; CPU model, no SDK',scope='original Output method returns; original infinite Main not completed',expected=expected);checks.append(check);print('PASS',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-original-output-component','runtimeAbi':5,'hardwareAccessed':False,'originalSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'checks':checks},indent=2)+'\n')
