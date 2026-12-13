"""ESP-IDF v2 slave adapter: IRQ RX lifetime, timeouts, leases and failed cleanup."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--dotnet',required=True)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
p.add_argument('--sdk-v1',action='store_true',help='Verify explicit provider absence with the SDK v1 configuration')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('ARM toolchain required')
out.mkdir(parents=True,exist_ok=True);(out/'report.json').write_text('{"result":"running","hardwareAccessed":false}')
sdk=out/'sdk'
for name in ['esp_adc/adc_oneshot.h','driver/ledc.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
 f=sdk/name;f.parent.mkdir(parents=True,exist_ok=True);f.write_text('#include "analog_sdk.h"\n')
project=out/'Slave.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/i2c-slave/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DNILFRAMEWORK_ESP32=1','-DNILFRAMEWORK_BOARD_BUS_MAP=1',*['-I'+str(x) for x in [sdk,REPO/'tests/analog',REPO/'tests/ports',REPO/'framework/native']]]
if a.sdk_v1:a.native_flags+=['-DCONFIG_I2C_ENABLE_SLAVE_DRIVER_VERSION_2=0']
native=[REPO/'tests/analog/sdk.c',REPO/'tests/i2c-slave/bridge.c',REPO/'tests/i2c-slave/sdk.c',REPO/'framework/native/analog.c',REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/analog.c',REPO/'platforms/esp32/devices.c',REPO/'platforms/esp32/i2c_slave.c'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Slave/'+config.lower()+'/Slave.dll')
 for entry in (['Unavailable'] if a.sdk_v1 else ['Api','Failures']):
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Slave.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'I2cSlaveTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   check=model(a,folder,ir,native,entry='run_slave',arch=arch,opt='0' if config=='Debug' else '2');check.update(entry=entry,configuration=config,persistentEntries=3,forcedGc=True);checks.append(check);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'sdkSlaveVersion':1 if a.sdk_v1 else 2,'providerInstalled':not a.sdk_v1,'backend':('explicit unsupported provider with SDK v1 configuration' if a.sdk_v1 else 'production ESP-IDF v2 slave/port/analog adapters with SDK doubles; CPU model, not a chip emulator'),'checks':checks},indent=2)+'\n')
