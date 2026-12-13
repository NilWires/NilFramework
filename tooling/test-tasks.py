"""Real Roslyn Task/await + production RP adapters with SDK doubles; never hardware."""
import argparse,json,subprocess
from pathlib import Path
from interop_models import REPO,run,model

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--arm-toolchain',type=Path)
    p.add_argument('--riscv-gcc',type=Path)
    p.add_argument('--dotnet',required=True);p.add_argument('--cases',nargs='*');p.add_argument('--configurations',nargs='+',default=['Debug','Release']);p.add_argument('--architectures',nargs='+',choices=['arm','host','riscv'],default=['arm','host'])
    p.add_argument('--skip-compiler-build',action='store_true')
    p.add_argument('--max-methods',type=int,default=256,help='Explicit reachable method budget for this test workload; compiler default stays unchanged')
    p.add_argument('--model-flash-bytes',type=int,default=0x100000,help='Explicit ARM model Flash window, not a firmware size claim')
    p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.devices')
    p.add_argument('--resolver',choices=['shadow','dotnet']);p.add_argument('--resolver-plugin',type=Path)
    a=p.parse_args();out=a.output.resolve()
    if not 1<=a.max_methods<=65536:p.error('--max-methods must be 1..65536')
    if not 4096<=a.model_flash_bytes<=16*1024*1024 or a.model_flash_bytes%4096:p.error('--model-flash-bytes must be page aligned, 4 KiB..16 MiB')
    if 'arm' in a.architectures and a.arm_toolchain is None:p.error('--arm-toolchain is required for ARM models')
    if 'riscv' in a.architectures and a.riscv_gcc is None:p.error('--riscv-gcc is required for RV32 models')
    resolver_flags=['--max-methods='+str(a.max_methods)]+(['--resolver='+a.resolver] if a.resolver else [])+(['--resolver-plugin='+str(a.resolver_plugin.resolve())] if a.resolver_plugin else [])
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True);checks=[];a.sanitize=True
    if not a.skip_compiler_build:run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    project=REPO/'tests/tasks/TasksTests.csproj';project_name='TasksTests'
    if a.feed:
        project=out/'TasksBinary.csproj';project_name='TasksBinary'
        sources=[*sorted((REPO/'tests/tasks').glob('*Cases.cs')),REPO/'samples/AsyncTasks/Program.cs']
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(source)+'"/>' for source in sources)+'<PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.framework_version+'"/></ItemGroup></Project>')
    for config in a.configurations:
        run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
        references=[]
        if a.feed:
            assets=json.loads((out/'managed/obj/TasksBinary/project.assets.json').read_text());package=next(key for key in assets['libraries'] if key.startswith('NilFramework.Framework.'))
            references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
        for case in a.cases or ['Core','Faults','Capacity','ContinuationCapacityFinally','ContinuationCapacityMixed','ContinuationCapacityFullThenAsync','Fairness','Constrained','JoinsAll','JoinsValues','JoinsAny','JoinsFaults','JoinsCapacity','JoinsOom','Devices','DeviceFailures','DeferredDeviceFailures','DeviceBackendFaults','JoinDevices','JoinDeviceCancel','JoinDeviceErrors','JoinDeviceFaults','CancellationCallbacks','CancellationFaults','CancellationLinked','CancellationTimers','CancellationCapacity','TaskCancellationIdentity','ManualEvents','AutoEvents','MultipleEvents','MultipleEventErrors','WaitingCompletion','WaitingTimeout','WaitingCancellation','WaitingFaults']:
            devices=case in ['Devices','DeviceFailures','DeferredDeviceFailures','DeviceBackendFaults','JoinDevices','JoinDeviceCancel','JoinDeviceErrors','JoinDeviceFaults']
            a.native_flags=(['-DTASK_DEVICE_MODEL=1','-DNUM_BANK0_GPIOS=48',*['-I'+str(REPO/n) for n in ['tests/pico_devices/sdk','platforms/rp2354/devices/include','framework/native']]] if devices else [])
            native=[REPO/'framework/native/async_tasks.c',REPO/'tests/tasks/model.c']
            if devices:native +=[REPO/n for n in ['tests/tasks/backend.c','tests/pico_devices/dma_model.c','platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c']]
            if case in ['DeferredDeviceFailures','DeviceBackendFaults']:native=[REPO/'tests/tasks/deferred_backend.c' if n==REPO/'platforms/rp2354/devices/async_managed.c' else n for n in native]
            for arch in a.architectures:
                folder=out/(case+'-'+arch+'-'+config);folder.mkdir(exist_ok=True);ir=folder/'Tasks.ll'
                command=[a.dotnet,compiler,out/('managed/bin/'+project_name+'/'+config.lower()+'/'+project_name+'.dll'),'NilFramework.Tests.Tasks.Cases.'+case,ir,'--objects='+('host64' if arch=='host' else 'arm32'),*references]
                if config=='Release':command+=['--optimize']
                run(command+resolver_flags,folder/'aot.log');check=model(a,folder,ir,native,entry='run_tasks',arch=arch,opt='0' if config=='Debug' else '2')
                check.update(case=case,configuration=config,profile='binary' if a.feed else 'source',sdkBoundary='Pico SDK doubles + production adapter' if devices else 'none',forcedGc=True,cUndefinedBehaviorTraps=True)
                checks.append(check);print('PASS',case,arch,config,flush=True)
    # A core-only source profile must not pull in the native device task bridge.
    for config in a.configurations:
        run([a.dotnet,'build',REPO/'tests/tasks/CoreOnly.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-core-build.log'))
        assembly=out/('managed/bin/CoreOnly/'+config.lower()+'/CoreOnly.dll');a.native_flags=[]
        for arch in a.architectures:
            folder=out/('CoreOnly-'+arch+'-'+config);folder.mkdir(exist_ok=True);ir=folder/'CoreOnly.ll'
            command=[a.dotnet,compiler,assembly,'NilFramework.Tests.Tasks.CoreOnly.Main',ir,'--objects='+('host64' if arch=='host' else 'arm32')]
            if config=='Release':command+=['--optimize']
            run(command+resolver_flags,folder/'aot.log');check=model(a,folder,ir,[REPO/'tests/tasks/model.c'],entry='run_tasks',arch=arch,opt='0' if config=='Debug' else '2')
            check.update(case='CoreOnly',configuration=config,profile='source');checks.append(check);print('PASS CoreOnly',arch,config,flush=True)
        result=subprocess.run(list(map(str,[a.dotnet,'build',REPO/'tests/tasks/CoreOnly.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'negative'),'-p:NilFrameworkAsyncVoidProbe=true'])),capture_output=True,text=True)
        (out/(config+'-async-void-rejected.log')).write_text(result.stdout+result.stderr,encoding='utf-8')
        assert result.returncode!=0 and 'AsyncVoidMethodBuilder' in result.stdout+result.stderr, 'async void must fail with a diagnostic'
    (out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'maxMethods':a.max_methods,'modelFlashBytes':a.model_flash_bytes,'managedEntriesPerCheck':6,'negativeAsyncVoidBuilds':len(a.configurations),'checks':checks},indent=2)+'\n',encoding='utf-8')
if __name__=='__main__':main()
