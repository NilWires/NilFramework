"""Bounded Type identities and relationships against CLR on CPU models."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',choices=['TypeCodes','Instances','Identity','Related','Errors','Assignability','Builtins','ProfileLimits','EnumTypes','EnumErrors','EnumValuesOnly','ObjectTypes','ObjectTypeEdges','KnownTypeOnly','TypeWithoutTokens','EnumObjectNames','EnumDefinedObjects','EnumParseObjects','EnumObjectErrors','EnumObjectOom','MatrixByte','MatrixSByte','MatrixShort','MatrixUShort','MatrixInt','MatrixUInt','MatrixLong','MatrixULong','EnumTryParse','EnumTryErrors','EnumUnicode','EnumUnicodeEdges','EnumTryOom','EnumAstral','MatrixTryByte','MatrixTrySByte','MatrixTryShort','MatrixTryUShort','MatrixTryInt','MatrixTryUInt','MatrixTryLong','MatrixTryULong'])
p.add_argument('--dotnet',required=True);p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll');p.add_argument('--framework-version',default='0.1.0-preview.30');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('ARM toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('RV32 GCC required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
entries=a.entries or ['TypeCodes','Instances','Identity','Related','Errors','Assignability','Builtins','ProfileLimits','EnumTypes','EnumErrors','EnumValuesOnly','ObjectTypes','ObjectTypeEdges','KnownTypeOnly','TypeWithoutTokens','EnumObjectNames','EnumDefinedObjects','EnumParseObjects','EnumObjectErrors','EnumObjectOom','MatrixByte','MatrixSByte','MatrixShort','MatrixUShort','MatrixInt','MatrixUInt','MatrixLong','MatrixULong','EnumTryParse','EnumTryErrors','EnumUnicode','EnumUnicodeEdges','EnumTryOom','EnumAstral','MatrixTryByte','MatrixTrySByte','MatrixTryShort','MatrixTryUShort','MatrixTryInt','MatrixTryUInt','MatrixTryLong','MatrixTryULong'];oracle_entries=[entry for entry in entries if entry not in ['ProfileLimits','EnumObjectOom','EnumTryOom']];oracle=out/'oracle';oracle.mkdir(exist_ok=True)
patch=None
if 'EnumAstral' in entries:
 from unicode_enum_fixture import prepare
 patch=prepare(a,out)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable><DefineConstants>'+('BINARY_TYPE_PROFILE' if a.feed else '')+'</DefineConstants></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/type-metadata/Cases.cs')+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('int[] values={'+','.join('TypeMetadataTests.Cases.'+entry+'()' for entry in oracle_entries)+'};System.Console.WriteLine(string.Join(":",values));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
oracle_assembly=oracle/'bin/Release/net10.0/Oracle.dll'
if patch:oracle_assembly=patch(oracle_assembly)
oracle_values=list(map(int,run([a.dotnet,'exec','--runtimeconfig',oracle/'bin/Release/net10.0/Oracle.runtimeconfig.json',oracle_assembly],oracle/'result.log').strip().split(':'))) if oracle_entries else []
assert len(oracle_values)==len(oracle_entries);expected=dict(zip(oracle_entries,oracle_values));assert all(entry.startswith('Matrix') or entry=='Instances' or value==255 for entry,value in expected.items()),expected;expected['ProfileLimits']=255;expected['EnumObjectOom']=255;expected['EnumTryOom']=255
if a.feed:os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages');os.environ['NilFrameworkFrameworkVersion']=a.framework_version
compiler=a.compiler;a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536'];checks=[]
for config in ['Debug','Release']:
 if a.feed:
  sdk=out/('sdk-'+config);run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/type-metadata/Types.Binary.csproj','--output',sdk,'--configuration',config,'--target','model-host','--run-model','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--compiler',a.compiler],out/(config+'-sdk.log'));assembly=sdk/'TypesBinary.managed/NilFramework.Linked.dll'
 else:
  run([a.dotnet,'build',REPO/'tests/type-metadata/Types.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Types/'+config.lower()+'/Types.dll')
 if patch:assembly=patch(assembly)
 for entry in entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Types.ll';command=[a.dotnet,compiler,assembly,'TypeMetadataTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if config=='Release' else [])];run(command,folder/'aot.log')
   shadow=folder/'Types.shadow.ll';run([*command[:4],shadow,*command[5:],'--resolver=shadow'],folder/'shadow.log');assert all(row['agreement'] for row in json.loads(shadow.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   if entry=='EnumValuesOnly':
    reached=list(json.loads(ir.with_suffix('.nilframework.json').read_text())['methods'].values())
    assert not any('EnumFormatting' in name or 'EnumMetadata' in name and 'GetNames' in name for name in reached),'Values-only root pulled in enum text or names helpers'
   if entry=='KnownTypeOnly':assert not any('OfObject' in name for name in json.loads(ir.with_suffix('.nilframework.json').read_text())['methods'].values()),'Known value GetType pulled in dynamic object dispatch'
   if entry in ['EnumValuesOnly','KnownTypeOnly']:assert 'define private i32 @ha_enum_fold_' not in ir.read_text(),'Metadata-only root pulled in Unicode case folding'
   wrapper=folder/'wrapper.c';wrapper.write_text('#include "nilframework_runtime.h"\nextern HaContext hex_app_context;extern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_types(void){int value=hex_app_run_once();if(value!='+str(expected[entry])+' || hex_app_status)return value?value:999;return ha_collect(&hex_app_context)==HA_OK?0:998;}')
   a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES='+('4096' if entry in ['EnumObjectOom','EnumTryOom'] else '65536')]
   # The instance matrix performs 448 queries with forced GC at native O0.
   # Keep that exhaustive workload bounded without weakening its GC coverage.
   a.model_instruction_limit=2000000000 if entry=='Instances' else 500000000
   result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_types',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config,entry=entry,shadowBindingsVerified=True,clrOracle=entry not in ['ProfileLimits','EnumObjectOom','EnumTryOom'],expectedResult=expected[entry],heapBytes=4096 if entry in ['EnumObjectOom','EnumTryOom'] else 65536);checks.append(result);print('PASS type metadata',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'framework':'binary' if a.feed else 'source','checks':checks},indent=2)+'\n')
