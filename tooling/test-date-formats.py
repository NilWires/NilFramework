"""Invariant standard/custom DateTime formatting and default-only trimming against desktop .NET."""
import argparse,json,hashlib
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--dotnet',required=True);p.add_argument('--entries',nargs='+',default=['Values','Errors','Standard','Custom','Info','CustomErrors','NumberInfo','DefaultOnly']);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples92');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required for ARM')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/date-formats/Cases.cs'
port=json.loads((REPO/'tests/compatibility/nanoframework-date-format-port.lock.json').read_text())
for item in port['files']:
    if hashlib.sha256((REPO/item['target']).read_bytes().replace(b'\r\n',b'\n')).hexdigest()!=item['compiledSha256']:raise ValueError('Reviewed formatting port hash mismatch: '+item['target'])
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;System.Console.WriteLine(string.Join(":",new int[]{'+','.join('DateFormatTests.Cases.'+e+'()' for e in a.entries)+'}));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')))
expected=dict(zip(a.entries,values))
project=out/'DateFormatProfile.csproj'
profile='<ItemGroup><PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/></ItemGroup>' if a.feed else '<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
restore='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath>' if a.feed else ''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'+restore+'</PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup>'+profile+'</Project>')
a.model_instruction_limit=2000000000;a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    assembly=out/('managed/bin/DateFormatProfile/'+config.lower()+'/DateFormatProfile.dll')
    references=[]
    if a.feed:
        assets=json.loads((out/'managed/obj/DateFormatProfile/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry,value in expected.items():
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Base64.ll'
            run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'DateFormatTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            if entry=='DefaultOnly':
                names=json.loads(ir.with_suffix('.nilframework.json').read_text())['methods'].values()
                assert not any('System.Globalization.DateTimeFormat.' in name or 'System.Text.StringBuilder.' in name for name in names),'Default DateTime formatting retained the custom formatter'
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int64_t hex_clock_ticks(void){return 0;}int run_base64(void){return hex_app_run_once()==(int32_t)UINT32_C('+str(value&0xffffffff)+')&&hex_app_status==0?0:1;}\n')
            result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_base64',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,expected=value);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'modelInstructionLimit':a.model_instruction_limit,'scope':'Invariant u/s DateTime formats','checks':checks},indent=2)+'\n')
