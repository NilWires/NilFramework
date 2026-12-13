"""Ordinal string algorithms, desktop oracle and forced-GC CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--compiler',type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples71');p.add_argument('--entries',nargs='+');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/string-algorithms/Cases.cs'
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><DefineConstants>STRING_ORACLE</DefineConstants></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;System.Console.WriteLine(StringAlgorithmTests.Cases.Searches()+":"+StringAlgorithmTests.Cases.Replacements()+":"+StringAlgorithmTests.Cases.Errors()+":"+StringAlgorithmTests.Cases.Characters()+":"+StringAlgorithmTests.Cases.Comparisons()+":"+StringAlgorithmTests.Cases.ValueBase()+":"+StringAlgorithmTests.Cases.Splits()+":"+StringAlgorithmTests.Cases.Trimming()+":"+StringAlgorithmTests.Cases.Casing()+":"+StringAlgorithmTests.Cases.CasingBmp()+":"+StringAlgorithmTests.Cases.LastSearches()+":"+StringAlgorithmTests.Cases.SplitOptions());')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')));assert values[2]==255
assert values[3]==255
assert values[5]==255
expected=dict(zip(['Searches','Replacements','Errors','Characters','Comparisons','ValueBase','Splits','Trimming','Casing','CasingBmp','LastSearches','SplitOptions'],values))
if not a.feed:expected.pop('SplitOptions')
if a.entries:
 if any(x not in expected for x in a.entries):p.error('Unknown string entry')
 expected={k:v for k,v in expected.items() if k in a.entries}
project=out/'StringAlgorithmProfile.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><DefineConstants>BINARY_STRING_PROFILE</DefineConstants><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.model_instruction_limit=500000000;a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    assembly=out/('managed/bin/StringAlgorithmProfile/'+config.lower()+'/StringAlgorithmProfile.dll')
    references=[]
    if a.feed:
        assets=json.loads((out/'managed/obj/StringAlgorithmProfile/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry,value in expected.items():
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Strings.ll'
            run([a.dotnet,a.compiler,assembly,'StringAlgorithmTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_strings(void){return hex_app_run_once()==(int32_t)UINT32_C('+str(value&0xffffffff)+')&&hex_app_status==0?0:1;}\n')
            result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_strings',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,expected=value);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'modelInstructionLimit':a.model_instruction_limit,'backend':'managed string helpers vs desktop ordinal oracle; host/ARM CPU models','scope':'UTF-16 ordinal search/replacement/CompareTo, nanoFramework Split(char[][,count]) and whitespace/custom trimming; no culture or split-option overloads','checks':checks},indent=2)+'\n')
