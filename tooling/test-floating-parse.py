"""Invariant IEEE Parse/TryParse against CLR, executed on CPU models only."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--rows',type=int,default=0);p.add_argument('--offset',type=int,default=0);p.add_argument('--batch-size',type=int,default=2);p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('ARM toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('RV32 GCC required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
includes=''.join('<Compile Include="'+str(REPO/path)+'"/>' for path in ['framework/collections/FloatingFormat.cs','framework/collections/FloatingParse.cs','tooling/floating_parse_oracle.cs'])
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup>'+includes+'</ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(ParseOracle.Run()));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
lines=run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').splitlines();rows=json.loads(lines[-1]);managed_checks=int(lines[0].split('=')[-1])
if a.offset<0 or a.rows<0 or a.batch_size<1:p.error('Use nonnegative offset/rows and positive batch size')
rows=rows[a.offset:]
if a.rows:rows=rows[:a.rows]
generated=out/'generated';generated.mkdir(exist_ok=True);methods=[];entries=['Errors','Oom']
for start in range(0,len(rows),a.batch_size):
 name='Parse'+str(start//a.batch_size);entries.append(name);body=[]
 for i,(text,okd,bitsd,okf,bitsf) in enumerate(rows[start:start+a.batch_size]):
  value='(string?)null' if text is None else json.dumps(text)
  body.append('{bool d=double.TryParse('+value+',out double x);bool f=float.TryParse('+value+',out float y);if(d!='+('true' if okd=='1' else 'false')+' || f!='+('true' if okf=='1' else 'false')+' || BitConverter.DoubleToInt64Bits(x)!=unchecked((long)'+bitsd+'UL) || BitConverter.SingleToInt32Bits(y)!=unchecked((int)'+bitsf+'U))return '+str(start+i+1)+';'+('if(BitConverter.DoubleToInt64Bits(double.Parse('+value+'!))!=unchecked((long)'+bitsd+'UL))return 999;' if okd=='1' else '')+('if(BitConverter.SingleToInt32Bits(float.Parse('+value+'!))!=unchecked((int)'+bitsf+'U))return 998;' if okf=='1' else '')+'}')
 methods.append('public static int '+name+'(){'+''.join(body)+'return 0;}')
methods.append('public static int Errors(){int flags=0;try{double.Parse(null!);}catch(ArgumentNullException e){if(e.ParamName=="s")flags|=1;}try{float.Parse("x");}catch(FormatException){flags|=2;}try{double.Parse("1e");}catch(FormatException){flags|=4;}return flags==7?0:1;}')
methods.append('public static int Oom(){string? text=null;bool entered=false,failed=false;try{text=new string(\'1\',900);entered=true;double.Parse(text);}catch(OutOfMemoryException){failed=true;}text=null;return entered && failed && double.TryParse("1.25",out double value) && value==1.25?0:1;}')
(generated/'Cases.cs').write_text('using System;namespace FloatParsing;public static class Cases{'+''.join(methods)+'}')
properties='<PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><NoWarn>CS0436</NoWarn></PropertyGroup>'
if a.feed:
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
 profile='<PropertyGroup><NilFrameworkEntryPoint>FloatParsing.Cases.Errors</NilFrameworkEntryPoint><NilFrameworkExpectedResult>0</NilFrameworkExpectedResult><NilFrameworkHeapBytes>65536</NilFrameworkHeapBytes><NilFrameworkStressGc>true</NilFrameworkStressGc><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><PackageReference Include="NilFramework.Framework.RP2354" Version="0.1.0-preview.30"/></ItemGroup><Import Project="'+str(REPO/'sdk/NilFramework.Native.targets')+'"/>'
else:profile='<Import Project="'+str(REPO/'framework/collections/NilFramework.Collections.props')+'"/>'
(generated/'Generated.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk">'+properties+profile+'</Project>')
a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536'];a.sanitize=True;checks=[];compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config);run([sys.executable,REPO/'tooling/build-native-project.py','--project',generated/'Generated.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'));assembly=sdk/'Generated.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',generated/'Generated.csproj','-c',config,'--nologo'],out/(config+'-build.log'));assembly=generated/('bin/'+config+'/net10.0/Generated.dll')
 for entry in entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Parsing.ll'
   command=[a.dotnet,compiler,assembly,'FloatParsing.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])];run(command,folder/'aot.log')
   if entry=='Errors':
    shadow=folder/'Parsing.shadow.ll';run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log');assert all(row['agreement'] for row in json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'wrapper.c';wrapper.write_text('#include "nilframework_runtime.h"\nextern HaContext hex_app_context;extern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_parse(void){int result=hex_app_run_once();if(result || hex_app_status)return result?result:997;HaHeapStats stats;if(ha_collect(&hex_app_context)!=HA_OK || ha_heap_stats(&hex_app_context,&stats)!=HA_OK)return 996;return stats.objects==stats.literal_objects?0:995;}')
   a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES='+('2048' if entry=='Oom' else '65536')]
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_parse',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config,entry=entry,fullGcCleanup=True,heapBytes=2048 if entry=='Oom' else 65536);checks.append(result);print('PASS parse',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'managedClrComparisons':managed_checks,'aotInputStrings':len(rows),'oracleOffset':a.offset,'framework':'binary' if a.feed else 'source','checks':checks},indent=2)+'\n')
