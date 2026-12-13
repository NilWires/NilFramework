"""Composite string layout against desktop oracle and CPU models."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--compiler',type=Path,required=True)
p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples77');p.add_argument('--entries',nargs='+');p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/composite-formatting/Cases.cs'
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><DefineConstants>STRING_ORACLE</DefineConstants></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;System.Console.WriteLine(CompositeFormattingTests.Cases.Layout()+":"+CompositeFormattingTests.Cases.Errors()+":"+CompositeFormattingTests.Cases.Numbers()+":"+CompositeFormattingTests.Cases.StringOnly()+":"+CompositeFormattingTests.Cases.IntegerOnly()+":"+CompositeFormattingTests.Cases.NativeNumbers());')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')));assert values==[255]*6
expected=dict(zip(['Layout','Errors','Numbers','StringOnly','IntegerOnly','NativeNumbers'],values))
project=out/'CompositeFormattingProfile.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
expected['ProfileLimits']=255
if a.entries:
 if any(e not in expected for e in a.entries):p.error('Unknown composite entry')
 expected={k:v for k,v in expected.items() if k in a.entries}
a.model_instruction_limit=500000000;a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    assembly=out/('managed/bin/CompositeFormattingProfile/'+config.lower()+'/CompositeFormattingProfile.dll')
    references=[]
    if a.feed:
        assets=json.loads((out/'managed/obj/CompositeFormattingProfile/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry,value in expected.items():
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Strings.ll'
            run([a.dotnet,a.compiler,assembly,'CompositeFormattingTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            if entry in ['StringOnly','IntegerOnly','NativeNumbers']:assert not any('NilFramework.CompilerServices.FloatingFormat.' in method for method in json.loads(ir.with_suffix('.nilframework.json').read_text())['methods'].values()),'Non-floating composite entry pulled a floating formatter'
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_strings(void){int n=hex_app_run_once();return n==(int32_t)UINT32_C('+str(value&0xffffffff)+')&&hex_app_status==0?0:n+1000+1000*hex_app_status;}\n')
            result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_strings',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,expected=value);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'modelInstructionLimit':a.model_instruction_limit,'backend':'managed composite layout vs desktop String.Format oracle; host/ARM CPU models','scope':'indexed/default ToString values, alignment, escaped braces and explicit compact limits','checks':checks},indent=2)+'\n')
