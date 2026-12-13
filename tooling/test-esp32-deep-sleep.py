"""Observe C# -> production sleep adapter -> nonreturning SDK boundary on ARM."""
import argparse,hashlib,json,os,struct,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from sleep_sdk import prepare
from arm_machine import ArmMachine,link
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','idf','libc-include']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--snapshot',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples61');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Deep.csproj';sources=[REPO/'tests/esp32-sleep/Cases.cs']
if a.snapshot:sources+=[a.snapshot/'samples/Hardware.Esp32/Program.cs',REPO/'tests/esp32-sleep/OriginalWrapper.cs']
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(source)+'"/>' for source in sources)+'</ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>',encoding='utf-8');checks=[]
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');tree=ET.parse(project);root=tree.getroot();root.remove(root.find('Import'));props=root.find('PropertyGroup');ET.SubElement(props,'RestoreSources').text=str(a.feed.resolve());ET.SubElement(props,'NuGetAudit').text='false';ET.SubElement(root.find('ItemGroup'),'PackageReference',Include='NilFramework.Framework.ESP32',Version=a.framework_version);tree.write(project,encoding='utf-8')
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Deep/'+config.lower()+'/Deep.dll');folder=out/config;folder.mkdir(exist_ok=True);ir=folder/'Deep.ll'
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Deep/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'OriginalSleepWrapper.Run' if a.snapshot else 'SleepTests.Cases.DeepBoundary',ir,'--objects=arm32','--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
 sdkflags=prepare(folder/'sdk',a.idf,a.libc_include);flags=['-DNILFRAMEWORK_ESP32=1','-I'+str(REPO/'platforms/esp32'),'-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'framework/native')];objects=[];native=[REPO/'platforms/esp32/sleep.c',REPO/'tests/esp32-sleep/model.c']
 if a.snapshot:
  sdk=folder/'ports-sdk';sdk.mkdir(exist_ok=True)
  for name in ['driver/gpio.h','driver/uart.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h','freertos/queue.h']:
   path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "uart_sdk.h"\n',encoding='ascii')
  flags+=['-I'+str(sdk),'-I'+str(REPO/'tests/uart'),'-I'+str(REPO/'tests/ports')];native+=[REPO/'tests/esp32-sleep/original-board.c',REPO/'framework/native/uart.c',REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/devices.c',REPO/'platforms/esp32/uart.c',REPO/'tests/ports/sdk_model.c']
 for i,source in enumerate([ir,*RUNTIME,*native]):
  extra=list(sdkflags) if source in [REPO/'platforms/esp32/sleep.c',REPO/'tests/esp32-sleep/model.c'] else []
  if a.snapshot and source==REPO/'tests/esp32-sleep/model.c':extra+=[ '-DSLEEP_ORIGINAL=1']
  obj=folder/(str(i)+'.o');objects.append(obj);cflags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-fsanitize=undefined','-fsanitize-trap=undefined',*flags,*extra]
  run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O'+('0' if config=='Debug' else '2'),'-g','-ffunction-sections','-fdata-sections',*cflags,'-c',source,'-o',obj],folder/(str(i)+'.log'))
 elf=link(a.llvm_bin,folder,'Deep','run_deep_sleep',[*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],gc_sections=True);machine=ArmMachine(a.llvm_bin,elf);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);observed=[];throws=[]
 def stop(cpu,address,size,data):observed.append(address);cpu.emu_stop()
 point=machine.symbols['sleep_model_boundary']&~1;machine.cpu.hook_add(UC_HOOK_CODE,stop,begin=point,end=point)
 for name in ['ha_exception_raise','ha_exception_throw']:
  if name in machine.symbols:
   point=machine.symbols[name]&~1;machine.cpu.hook_add(UC_HOOK_CODE,lambda cpu,address,size,data:throws.append(address),begin=point,end=point)
 try:machine.call('run_deep_sleep')
 except AssertionError:
  if not observed:raise
 def read(name):return struct.unpack('<i',machine.cpu.mem_read(machine.symbols[name],4))[0]
 assert len(observed)==1 and not throws and read('sleep_model_deep')==1 and read('sleep_model_error')==0 and read('sleep_model_finished')==0
 checks.append({'configuration':config,'architecture':'arm','result':'pass-nonreturning-boundary','timerMicroseconds':10000000,'managedThrows':0});print('PASS',config,'nonreturning SDK deep-sleep boundary',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-nonreturning-boundary','runtimeAbi':5,'hardwareAccessed':False,'originalMainSourcePatches':0 if a.snapshot else None,'originalMainSha256':hashlib.sha256((a.snapshot/'samples/Hardware.Esp32/Program.cs').read_bytes()).hexdigest() if a.snapshot else None,'boardModel':'explicit classic ESP32 40-pin/two-UART configuration; not an ESP32-C6 pinout' if a.snapshot else None,'backend':'production sleep adapter and actual ESP-IDF C6 declarations; original scenario also uses production device/UART cores and adapters with SDK doubles; no full SDK, power transition or reset','boundary':'CPU stops inside the nonreturning deep-sleep SDK double; no normal completion, reset persistence or cleanup claim','checks':checks},indent=2)+'\n',encoding='utf-8')
