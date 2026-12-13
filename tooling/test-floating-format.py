"""Invariant IEEE text oracle and CPU model checks; never accesses hardware."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
from floating_contract_checks import check_contracts
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--oracle-count',type=int,default=0,help='Deterministic evenly spaced subset; 0 runs all generated cases')
p.add_argument('--batch-size',type=int,default=6,help='Bound CPU instruction budget per entry')
p.add_argument('--entries',nargs='+',help='Select named paths or generated OracleN entries')
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}\n')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'framework/collections/FloatingFormat.cs')+'"/><Compile Include="'+str(REPO/'tooling/floating_host_oracle.cs')+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('''using System;using System.Globalization;using System.Collections.Generic;using System.Text.Json;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var rows=new List<string[]>();string[] formats={"G","R","G1","G6","G17","G40","F0","F2","F20","E0","E6","e17"};
ulong[] edges={0,0x8000000000000000,1,2,0x000fffffffffffff,0x0010000000000000,0x3ff0000000000000,0x3fefffffffffffff,0x3ff0000000000001,0x7fefffffffffffff,0x7ff0000000000000,0x7ff8000000000000,0xfff0000000000000};
uint[] singles={0,0x80000000,1,2,0x007fffff,0x00800000,0x3f800000,0x3f7fffff,0x3f800001,0x7f7fffff,0x7f800000,0x7fc00000};
foreach(ulong bits in edges)foreach(string f in formats)rows.Add(new[]{"d",bits.ToString(),f,BitConverter.UInt64BitsToDouble(bits).ToString(f)});
foreach(uint bits in singles)foreach(string f in formats)rows.Add(new[]{"f",bits.ToString(),f,BitConverter.UInt32BitsToSingle(bits).ToString(f)});
ulong state=20261117;for(int i=0;i<96;i++){state=unchecked(state*6364136223846793005UL+1442695040888963407UL);string f=formats[i%formats.Length];rows.Add(new[]{"d",state.ToString(),f,BitConverter.UInt64BitsToDouble(state).ToString(f)});uint bits=(uint)(state>>13);rows.Add(new[]{"f",bits.ToString(),f,BitConverter.UInt32BitsToSingle(bits).ToString(f)});}
Console.WriteLine(JsonSerializer.Serialize(new {rows,managedChecks=FloatingHostOracle.Run()}));''')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
oracle_result=json.loads(run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log'));rows=oracle_result['rows']
if a.batch_size<1 or a.oracle_count<0:p.error('Use positive batch size and nonnegative oracle count')
if 0<a.oracle_count<len(rows):rows=[rows[i*(len(rows)-1)//max(1,a.oracle_count-1)] for i in range(a.oracle_count)]
generated=out/'generated';generated.mkdir(exist_ok=True);methods=[];entries=['NoText','TextOnly','Paths','Errors','Oom'];case_counts={}
for start in range(0,len(rows),a.batch_size):
 entry='Oracle'+str(start//a.batch_size);entries.append(entry);lines=[]
 case_counts[entry]=len(rows[start:start+a.batch_size])
 for index,(kind,bits,fmt,expected) in enumerate(rows[start:start+a.batch_size]):
  value='BitConverter.Int64BitsToDouble(unchecked((long)'+bits+'UL))' if kind=='d' else 'BitConverter.Int32BitsToSingle(unchecked((int)'+bits+'U))'
  lines.append('if('+value+'.ToString('+json.dumps(fmt)+')!='+json.dumps(expected)+')return '+str(start+index+1)+';')
 methods.append('public static int '+entry+'(){'+''.join(lines)+'return 0;}')
if a.entries:
 if any(entry not in entries for entry in a.entries):p.error('Unknown entry')
 entries=a.entries
(generated/'OracleCases.cs').write_text('using System;namespace FloatingFormatting;public static class OracleCases{'+''.join(methods)+'}')
properties='<PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><NoWarn>CS0436</NoWarn></PropertyGroup>'
cases='<ItemGroup><Compile Include="'+str(REPO/'tests/floating-format/Cases.cs')+'"/></ItemGroup>'
if a.feed:
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
 profile='<PropertyGroup><NilFrameworkEntryPoint>FloatingFormatting.Cases.Paths</NilFrameworkEntryPoint><NilFrameworkExpectedResult>255</NilFrameworkExpectedResult><NilFrameworkHeapBytes>65536</NilFrameworkHeapBytes><NilFrameworkStressGc>true</NilFrameworkStressGc><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><PackageReference Include="NilFramework.Framework.RP2354" Version="0.1.0-preview.30"/></ItemGroup><Import Project="'+str(REPO/'sdk/NilFramework.Native.targets')+'"/>'
else:
 profile='<Import Project="'+str(REPO/'framework/collections/NilFramework.Collections.props')+'"/><ItemGroup><Compile Include="'+str(REPO/'framework/compatibility/nanoframework/Text.cs')+'"/></ItemGroup>'
(generated/'Generated.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk">'+properties+cases+profile+'</Project>')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config)
  run([sys.executable,REPO/'tooling/build-native-project.py','--project',generated/'Generated.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin],out/(config+'-sdk.log'))
  assembly=sdk/'Generated.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',generated/'Generated.csproj','-c',config,'--nologo'],out/(config+'-build.log'))
  assembly=generated/('bin/'+config+'/net10.0/Generated.dll')
 for entry in entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Formatting.ll'
   owner='Cases' if entry in ['NoText','TextOnly','Paths','Errors','Oom'] else 'OracleCases';expected=255 if owner=='Cases' else 0
   command=[a.dotnet,compiler,assembly,'FloatingFormatting.'+owner+'.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])]
   run(command,folder/'aot.log')
   if entry=='NoText':assert not any('NilFramework.CompilerServices.FloatingFormat.' in name for name in json.loads(ir.with_suffix('.nilframework.json').read_text())['methods'].values()),'Arithmetic-only entry pulled in text formatter'
   if entry=='Paths':
    shadow=folder/'Formatting.shadow.ll';run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log')
    assert all(row['agreement'] for row in json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'model.c';wrapper.write_text('#include "nilframework_runtime.h"\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;extern HaContext hex_app_context;int run_format(void){if(hex_app_run_once()!='+str(expected)+' || hex_app_status)return 1;HaHeapStats stats;if(ha_collect(&hex_app_context)!=HA_OK || ha_heap_stats(&hex_app_context,&stats)!=HA_OK)return 2;return stats.objects==stats.literal_objects?0:3;}')
   a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES='+('4096' if entry=='Oom' else '65536')]
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_format',arch=arch,opt='0' if config=='Debug' else '2')
   if arch!='host':
    sizes=run([a.llvm_bin/'llvm-size.exe',folder/'Formatting.arm.elf'],folder/'size.log').splitlines()[1].split()
    result['modelSections']={'textAndReadonlyBytes':int(sizes[0]),'dataBytes':int(sizes[1]),'bssBytes':int(sizes[2])}
   result.update(configuration=config,entry=entry,heapBytes=4096 if entry=='Oom' else 65536,fullCollectionCleanup=True);checks.append(result);print('PASS float text',config,arch,entry,flush=True)
negative=check_contracts(a,out,compiler)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'framework':'binary' if a.feed else 'source','hardwareValidated':False,'managedOracleChecks':oracle_result['managedChecks'],'generatedOracleCases':len(rows),'executedOracleCasesPerConfigurationAndArchitecture':sum(case_counts.get(entry,0) for entry in entries),'negativeContracts':negative,'checks':checks},indent=2)+'\n')
