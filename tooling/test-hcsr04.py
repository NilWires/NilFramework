"""C# -> production pinned HCSR04 drivers through adapters -> SDK doubles, CPU execution and fault cleanup."""
import argparse,json,os
import xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run,model
from pinned_sources import materialize
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','feed']:p.add_argument('--'+name,type=Path)
p.add_argument('--framework-source-root',type=Path)
p.add_argument('--framework-version',default='0.1.0-preview.30');p.add_argument('--source-cache',type=Path);p.add_argument('--offline',action='store_true')
p.add_argument('--dotnet',required=True);p.add_argument('--platform',choices=['RP2354'],default='RP2354')
p.add_argument('--pads',type=int,choices=[30,48],default=48)
p.add_argument('--heap-bytes',type=int,default=65536)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--configurations',nargs='+',choices=['Debug','Release'],default=['Debug','Release'])
p.add_argument('--entries',nargs='+',default=['Measurements','SinglePin','Timeouts','Retries','ApiContracts','Stopwatch'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if a.feed and a.framework_source_root:p.error('Choose binary feed or source framework override, not both')
if a.heap_bytes<4096 or a.heap_bytes>131072:p.error('Choose heap bytes in 4096..131072')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
sdk=out/'sdk';sdk.mkdir(exist_ok=True)
for name in ['hardware/adc.h','hardware/pwm.h','esp_adc/adc_oneshot.h','driver/ledc.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h','stm32f4xx_hal.h']:
    path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "analog_sdk.h"\n')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
lock=json.loads((REPO/'tests/compatibility/nanoframework-hcsr04.lock.json').read_text())
sources=materialize(lock,(a.source_cache or out/'upstream').resolve(),a.offline)
project=out/('Binary.csproj' if a.feed else 'Driver.csproj')
root=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(root,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','Nullable':'enable','DefineConstants':'HCSR_MODEL','NoWarn':'0436','AllowUnsafeBlocks':'true','NilFrameworkCollections':'true','NilFrameworkTasks':'true','EnableDefaultCompileItems':'false','NilFrameworkPlatform':a.platform}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(root,'ItemGroup')
for file in ([REPO/'tests/hcsr04/Cases.cs'] if a.feed else [*sources,REPO/'tests/hcsr04/Cases.cs']):ET.SubElement(items,'Compile',Include=str(file))
if a.feed:
    os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());os.environ['RestorePackagesPath']=str(out/'packages')
    ET.SubElement(props,'RestoreSources').text=str(a.feed.resolve());ET.SubElement(props,'NuGetAudit').text='false'
    ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.'+a.platform,Version=a.framework_version)
    library=out/'HcsrDrivers.csproj';libroot=ET.Element('Project',Sdk='Microsoft.NET.Sdk');libprops=ET.SubElement(libroot,'PropertyGroup')
    for prop in props:ET.SubElement(libprops,prop.tag).text=prop.text
    libitems=ET.SubElement(libroot,'ItemGroup')
    model_sources=[file for file in sources if '/devices/System.Device.Model/' in file.as_posix()]
    dependency=out/'DeviceModel.csproj';dependency_root=ET.Element('Project',Sdk='Microsoft.NET.Sdk');dependency_props=ET.SubElement(dependency_root,'PropertyGroup')
    for prop in props:ET.SubElement(dependency_props,prop.tag).text=prop.text
    dependency_items=ET.SubElement(dependency_root,'ItemGroup')
    for file in model_sources:ET.SubElement(dependency_items,'Compile',Include=str(file))
    ET.SubElement(dependency_items,'PackageReference',Include='NilFramework.Framework.'+a.platform,Version=a.framework_version)
    ET.ElementTree(dependency_root).write(dependency,encoding='utf-8',xml_declaration=True)
    for file in sources:
        if file not in model_sources:ET.SubElement(libitems,'Compile',Include=str(file))
    ET.SubElement(libitems,'ProjectReference',Include=str(dependency))
    ET.SubElement(libitems,'PackageReference',Include='NilFramework.Framework.'+a.platform,Version=a.framework_version)
    ET.ElementTree(libroot).write(library,encoding='utf-8',xml_declaration=True)
    ET.SubElement(items,'ProjectReference',Include=str(library))
else:ET.SubElement(root,'Import',Project=str((a.framework_source_root or REPO/'framework')/'compatibility/nanoframework/NilFramework.nanoFramework.props'))
ET.SubElement(items,'Compile',Include=str(REPO/'tests/hcsr04/StopwatchVectors.cs'))
ET.ElementTree(root).write(project,encoding='utf-8',xml_declaration=True)
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_ANALOG_HEAP_BYTES='+str(a.heap_bytes),'-DNILFRAMEWORK_'+a.platform+'=1','-DNUM_BANK0_GPIOS='+str(a.pads),*['-I'+str(x) for x in [sdk,REPO/'tests/analog',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/'tests/hcsr04/board.c',REPO/'tests/bmp280/sdk.c',REPO/'tests/hcsr04/bridge.c']+[REPO/'framework/native/analog.c']
if a.platform=='RP2354':native += [REPO/('platforms/rp2354/devices/'+s+'.c') for s in ['devices','analog','async','async_managed']]+[REPO/'tests/pico_devices/dma_model.c']
else:native += [REPO/'framework/native/port_devices.c',REPO/('platforms/'+a.platform.lower()+'/devices.c'),REPO/('platforms/'+a.platform.lower()+'/analog.c'),REPO/'tests/ports/sdk_model.c']
checks=[];ownership=[]
if a.feed:
    run([a.dotnet,'build',REPO/'tooling/NilFramework.ReferenceProfile','-c','Release','--nologo','-p:RestoreLockedMode=true','-p:ArtifactsPath='+str(out/'inspection-tool')],out/'inspection-build.log')
    inspector=out/'inspection-tool/bin/NilFramework.ReferenceProfile/release/NilFramework.ReferenceProfile.dll'
for config in a.configurations:
    references=[]
    run([a.dotnet,'build',project,'-c',config,'--nologo','-p:NilFrameworkPlatform='+a.platform,'-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
    name='Binary' if a.feed else project.stem;assembly=out/('managed/bin/'+name+'/'+config.lower()+'/'+name+'.dll')
    if a.feed:
        assets=json.loads((out/'managed/obj/Binary/project.assets.json').read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
        references=['--reference='+str(out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll')]
        references+=['--reference='+str(out/('managed/bin/HcsrDrivers/'+config.lower()+'/HcsrDrivers.dll')),'--reference='+str(out/('managed/bin/DeviceModel/'+config.lower()+'/DeviceModel.dll'))]
    if a.feed:
        from library_ownership import verify
        ownership.append(verify(a.dotnet,inspector,assembly,out/('managed/bin/HcsrDrivers/'+config.lower()+'/HcsrDrivers.dll'),out/('managed/bin/DeviceModel/'+config.lower()+'/DeviceModel.dll'),out/('ownership-'+config)))
    oracle=out/('oracle-'+config);oracle.mkdir(exist_ok=True)
    oracle_project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');oracle_props=ET.SubElement(oracle_project,'PropertyGroup')
    for key,value in {'TargetFramework':'net10.0','OutputType':'Exe','Nullable':'enable','EnableDefaultCompileItems':'false'}.items():ET.SubElement(oracle_props,key).text=value
    oracle_items=ET.SubElement(oracle_project,'ItemGroup');ET.SubElement(oracle_items,'Compile',Include=str(REPO/'tests/hcsr04/Oracle.cs'));ET.SubElement(oracle_items,'Compile',Include=str(REPO/'tests/hcsr04/StopwatchVectors.cs'))
    ET.ElementTree(oracle_project).write(oracle/'Oracle.csproj',encoding='utf-8',xml_declaration=True)
    run([a.dotnet,'build',oracle/'Oracle.csproj','-c',config,'--nologo'],oracle/'build.log')
    run([a.dotnet,oracle/('bin/'+config+'/net10.0/Oracle.dll'),references[0].split('=',1)[1] if a.feed else assembly],oracle/'result.log')
    print('PASS CLR finite-sleep validation and PinValue contract oracle',config,flush=True)
    for entry in a.entries:
        for arch in a.architectures:
            folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Hcsr04.ll'
            run([a.dotnet,compiler,assembly,('HcsrTests.StopwatchVectors.Run' if entry=='Stopwatch' else 'HcsrTests.Cases.'+entry),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
            assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            check=model(a,folder,ir,native,entry='run_hcsr04',arch=arch,opt='0' if config=='Debug' else '2')
            check.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True,linkerGarbageCollection=True);checks.append(check);print('PASS',a.platform,config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'managedArenaBytes':a.heap_bytes,'reservationsAreMeasuredPeaks':False,'platform':a.platform,'backend':'production Pico GPIO/clock/sleep adapter with SDK doubles and a synthetic echo waveform','upstreamSourcesModified':False,'deviceModelAttributeOwner':'separate DeviceModel assembly' if a.feed else 'source closure','oracle':'desktop CLR finite-sleep validation and PinValue reflection vectors','scope':'synthetic echo timing, timeout/retry/recovery, pin equality and finite TimeSpan sleep; no physical ranging accuracy or timing claim','profile':'pinned upstream drivers + binary' if a.feed else 'pinned upstream drivers + source','pads':a.pads if a.platform=='RP2354' else None,'checks':checks,'ownership':ownership},indent=2)+'\n')
