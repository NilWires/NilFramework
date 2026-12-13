"""Pin events, debounce capture-time boundaries, lifetime and rollback; no hardware."""
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run,model

p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed','compiler']:p.add_argument('--'+name,type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30')
p.add_argument('--dotnet',required=True)
p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--entries',nargs='+',default=['Events','Debounce','MixedAndPins','Rollback','Lifetime','ExceptionsAndReentry','DebounceLimits','TimerSpans'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
compiler=a.compiler or REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
checks=[];a.sanitize=True;a.native_flags=[]
for configuration in ['Debug','Release']:
    if a.feed:
        os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
        project=out/'Binary.csproj'
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+a.platform+'</NilFrameworkPlatform><RestoreSources>$(NilFrameworkFrameworkFeed)</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/gpio-events/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="'+a.framework_version+'"/></ItemGroup></Project>')
    else:project=REPO/'tests/gpio-events/Events.csproj'
    run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:NilFrameworkPlatform='+a.platform,'-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'))
    assembly=out/('managed/bin/'+('Binary' if a.feed else 'Events')+'/'+configuration.lower()+'/'+('Binary' if a.feed else 'Events')+'.dll')
    references=[]
    if a.feed:
        assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text())
        package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
        references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
    for entry in a.entries:
        for arch in a.architectures:
            folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Events.ll'
            run([a.dotnet,compiler,assembly,'GpioEventTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
            assert all(row['agreement'] for row in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            result=model(a,folder,ir,[REPO/'tests/gpio-events/model.c'],entry='run_gpio_events',arch=arch,opt='0' if configuration=='Debug' else '2')
            result.update(entry=entry,configuration=configuration,forcedGc=True,persistentEntries=3);checks.append(result)
            print('PASS GPIO',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'platformFrontend':a.platform,'profile':'binary' if a.feed else 'source','checks':checks},indent=2)+'\n')
