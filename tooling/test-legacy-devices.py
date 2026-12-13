"""Legacy Windows GPIO/I2C/SPI facade over production ESP32 adapters/SDK doubles."""
import argparse,json,os,hashlib
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm']);p.add_argument('--entries',nargs='+',default=['Gpio','I2c','Spi','Cleanup']);p.add_argument('--snapshot',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples65');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages');project=out/'Legacy.csproj'
properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'
items='<Compile Include="'+str(REPO/'tests/legacy-devices/Cases.cs')+'"/>';originals=[]
if a.snapshot:
 originals=[a.snapshot/'Archive/Windows.Devices.Spi/L3GD20.Driver/L3GD20.cs',a.snapshot/'Archive/Windows.Devices.I2c/GPS/nanoframework.Samples.GPS/Drivers/GPS/IesShieldGps.cs']
 items+=''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'tests/legacy-devices/Drivers.cs',*originals])
elif any(x in ['Gyro','Gps'] for x in a.entries):p.error('Driver entries require --snapshot')
if a.feed:
 properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
else:imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>',encoding='utf-8');sdk=out/'sdk'
for name in ['driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
 path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "sdk_model.h"\n',encoding='ascii')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DNILFRAMEWORK_ESP32=1','-DNILFRAMEWORK_BOARD_BUS_MAP=1',*['-I'+str(x) for x in [sdk,REPO/'tests/ports',REPO/'framework/native']]];a.native_source_flags={str(REPO/'platforms/esp32/devices.c'):['-Dspi_device_transmit=legacy_spi_transmit']};checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Legacy/'+config.lower()+'/Legacy.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Legacy/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Legacy.ll';kind='Drivers' if entry in ['Gyro','Gps'] else 'Cases';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'LegacyDeviceTests.'+kind+'.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=[x for x in a.native_flags if not x.startswith('-DLEGACY_DRIVER=')]
   if kind=='Drivers':a.native_flags+=['-DLEGACY_DRIVER='+('1' if entry=='Gyro' else '2')]
   a.native_source_flags[str(REPO/'framework/native/port_devices.c')]=['-Dhex_spi_open=legacy_core_spi_open','-Dhex_i2c_open=legacy_core_i2c_open']
   a.native_source_flags[str(REPO/'platforms/esp32/devices.c')]=['-Dspi_device_transmit=legacy_spi_transmit','-Di2c_master_transmit=legacy_i2c_transmit','-Di2c_master_receive=legacy_i2c_receive']
   result=model(a,folder,ir,[REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/devices.c',REPO/'tests/ports/sdk_model.c',REPO/'tests/legacy-devices/model.c'],entry='run_legacy',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config,entry=entry,forcedGc=True);checks.append(result);print('PASS legacy',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'legacy managed facades through production modern APIs/port core/ESP32 adapter with SDK doubles and one-transaction SPI spy; driver registers are deterministic peers, not full MCU emulation','originalDrivers':[{'path':str(x),'sha256':hashlib.sha256(x.read_bytes()).hexdigest(),'patched':False} for x in originals],'driverLifetime':'Upstream drivers lack IDisposable; retained across calls, known native tokens closed explicitly by harness after all managed execution, not by a finalizer','checks':checks},indent=2)+'\n',encoding='utf-8')
