"""Real NuGet ref/lib selection, shared System identities and AOT CPU models; no hardware."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
from interop_models import REPO,run,model

p=argparse.ArgumentParser(description=__doc__)
for name in ['output','feed','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--framework-version',default='0.1.0-preview.30')
p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--dotnet',required=True);p.add_argument('--skip-compiler-build',action='store_true');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
if 'arm' in a.architectures and a.arm_toolchain is None:p.error('--arm-toolchain is required for ARM')
if 'riscv' in a.architectures and a.riscv_gcc is None:p.error('--riscv-gcc is required for RV32')
out.mkdir(parents=True,exist_ok=True)
os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
os.environ['NilFrameworkPlatform']=a.platform
os.environ['NilFrameworkFrameworkVersion']=a.framework_version
if not a.skip_compiler_build:run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler-build.log')
run([a.dotnet,'build',REPO/'tooling/NilFramework.ReferenceProfile','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'tools')],out/'inspection-tool.log')
inspector=out/'tools/bin/NilFramework.ReferenceProfile/release/NilFramework.ReferenceProfile.dll'
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
def inspect(path,log):return json.loads(run([a.dotnet,inspector,'inspect',path],log))
checks=[];negative=[];a.sanitize=True
for config in ['Debug','Release']:
    sdk=out/('sdk-'+config)
    command=[sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/framework-assemblies/App/App.csproj',
             '--output',sdk,'--configuration',config,'--target','model-arm' if 'arm' in a.architectures else 'model-host','--run-model','--dotnet',a.dotnet,
             '--llvm-bin',a.llvm_bin]
    if a.arm_toolchain:command+=['--arm-toolchain',a.arm_toolchain]
    run(command,out/(config+'-sdk.log'));report=json.loads((sdk/'build-report.json').read_text())
    assert report['modelExecution']['result']==255 and report['resolver']['mode']=='DotNet'
    assert len(report['managedInputs'])==4,report['managedInputs']
    framework=[x for x in report['managedInputs'] if x['Identity'].startswith('NilFramework.Framework,')]
    assert len(framework)==1 and '/lib/net10.0/' in framework[0]['Path'].replace('\\','/'),framework
    for name in ['App','LibraryA','LibraryB']:
        path=sdk/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll')
        info=inspect(path,out/(config+'-'+name+'-metadata.json'))
        assert not any(t.startswith('System.') for t in info['types']),(name,info['types'])
        assert not info['referenceAssembly']
    implementation=Path(framework[0]['Path']);reference=implementation.parents[2]/'ref/net10.0/NilFramework.Framework.dll'
    assert inspect(reference,out/(config+'-ref.json'))['referenceAssembly']
    assert not inspect(implementation,out/(config+'-implementation.json'))['referenceAssembly']
    ir=sdk/'App.ll'
    for arch in a.architectures:
        folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);target=folder/'App.ll'
        flags=['--objects='+('host64' if arch=='host' else 'arm32'),'--max-methods=320']
        if config=='Release':flags.append('--optimize')
        run([a.dotnet,compiler,sdk/'App.managed/NilFramework.Linked.dll','FrameworkConsumer.Program.Run',target,*flags],folder/'aot.log')
        assert not any(symbol in target.read_text() for symbol in ['@hex_sdcard_','@hex_volume_','@hex_storage_event_','@hex_x509_']), 'Unused storage capability leaked into integration app'
        wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void); extern volatile int32_t hex_app_status; int run_framework(void){return hex_app_run_once()==255 && hex_app_status==0 ? 0 : 1;}\n')
        a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
        result=model(a,folder,target,[REPO/'sdk/app_main.c',REPO/'tests/framework-assemblies/App/Model.c',wrapper],entry='run_framework',arch=arch,opt='0' if config=='Debug' else '2')
        result.update(configuration=config,frameworkCopies=1,systemDefinitionsInConsumers=0);checks.append(result)
        print('PASS shared framework',config,arch,flush=True)
    run(command,out/(config+'-cached.log'));assert json.loads((sdk/'build-report.json').read_text())['aotCacheHit']
    app=sdk/'managed/bin/App'/config.lower()/'App.dll'
    coreReference=implementation.parents[2]/'profile/System.Runtime.dll'
    for label,assembly,refs in [('reference-root',reference,[]),('reference-core',coreReference,[]),('reference-input',app,[reference])]:
        output=out/(config+'-'+label+'.ll');output.write_text('previous successful output\n')
        result=subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'FrameworkConsumer.Program.Run',output,'--objects=arm32',*['--reference='+str(r) for r in refs]])),capture_output=True,text=True,encoding='utf-8')
        (out/(config+'-'+label+'.log')).write_text(result.stdout+result.stderr)
        assert result.returncode==1 and 'Reference assembly cannot' in result.stderr and output.read_text()=='previous successful output\n'
        negative.append(config+' '+label)
    if config=='Release':
        for label,platform,source in [('wrong-platform','STM32' if a.platform!='STM32' else 'RP2354',False),('source-mix',a.platform,True)]:
            folder=out/label;folder.mkdir(exist_ok=True)
            imports='<Import Project="'+str(REPO/'framework/collections/NilFramework.Collections.props')+'" />' if source else ''
            (folder/'Probe.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NilFrameworkPlatform>'+platform+'</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><PackageReference Include="NilFramework.Framework.'+a.platform+'" Version="'+a.framework_version+'" /></ItemGroup>'+imports+'</Project>')
            result=subprocess.run(list(map(str,[a.dotnet,'build',folder/'Probe.csproj','--nologo'])),capture_output=True,text=True,encoding='utf-8')
            (folder/'build.log').write_text(result.stdout+result.stderr)
            assert result.returncode!=0 and ('platform mismatch' if not source else 'Do not mix source') in result.stdout,(label,result.stdout)
            negative.append(label)
        profile=implementation.parents[2]/'profile/profile.json';original=profile.read_bytes()
        try:
            profile.write_bytes(original+b' ')
            result=subprocess.run(list(map(str,[a.dotnet,'build',REPO/'tests/framework-assemblies/App/App.csproj','--no-restore','--nologo','-c',config,'-p:NilFrameworkSkipNativeBuild=true','-p:ArtifactsPath='+str(sdk/'managed')])),capture_output=True,text=True,encoding='utf-8')
            (out/'corrupt-profile.log').write_text(result.stdout+result.stderr)
            assert result.returncode!=0 and 'package file hash mismatch' in result.stdout,result.stdout
            negative.append('corrupt-profile')
        finally:profile.write_bytes(original)
(out/'report.json').write_text(json.dumps({'result':'pass','platformFrontend':a.platform,'frameworkVersion':a.framework_version,'hardwareValidated':False,'runtimeAbi':5,'checks':checks,'negativeChecks':negative,'singleFrameworkImplementation':True,'noSystemDefinitionsInConsumers':True},indent=2)+'\n')
print('PASS reference/implementation separation, transitive package identity, models and rejection')
