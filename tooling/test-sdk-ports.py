"""Compile actual ESP-IDF/STM32 adapter sources against SDK doubles and execute contracts."""
import argparse,ctypes,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True);p.add_argument('--dotnet',required=True);p.add_argument('--skip-compiler-build',action='store_true');a=p.parse_args()
repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
sdk=out/'sdk';sdk.mkdir(exist_ok=True);(sdk/'driver').mkdir(exist_ok=True)
for header in ('driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','stm32f4xx_hal.h'):
 (sdk/header).write_text('#include "sdk_model.h"\n',encoding='utf-8')
(sdk/'freertos').mkdir(exist_ok=True)
(sdk/'freertos/FreeRTOS.h').write_text('#include "sdk_model.h"\n',encoding='utf-8')
(sdk/'freertos/task.h').write_text('#include "sdk_model.h"\n',encoding='utf-8')
results=[]
def run(cmd):
 r=subprocess.run(list(map(str,cmd)),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr;return r
if not a.skip_compiler_build:run([a.dotnet,'build',repo/'compiler/NilFramework.Compiler','-c','Release','--nologo'])
for platform in ('ESP32','STM32'):
 managed=out/platform;managed.mkdir(exist_ok=True)
 (managed/'Probe.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NilFrameworkPlatform>{platform}</NilFrameworkPlatform><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn></PropertyGroup><Import Project="{(repo/"framework/compatibility/nanoframework/NilFramework.nanoFramework.props").as_posix()}"/><ItemGroup><Compile Include="{(repo/"tests/ports/ManagedProbe.cs").as_posix()}"/><Compile Include="{(repo/"tests/ports/ManagedAsyncProbe.cs").as_posix()}"/></ItemGroup></Project>',encoding='utf-8')
 run([a.dotnet,'build',managed/'Probe.csproj','-c','Release','--nologo'])
 run([a.dotnet,repo/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',managed/'bin/Release/net10.0/Probe.dll','ManagedProbe.Run',managed/'Probe.ll','--objects=host64'])
 run([a.dotnet,repo/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',managed/'bin/Release/net10.0/Probe.dll','ManagedAsyncProbe.Run',managed/'AsyncProbe.ll','--objects=host64'])
 for opt in ('0','2'):
  folder=out/(platform+opt);folder.mkdir(exist_ok=True);objects=[]
  for source in ('framework/native/port_devices.c',f'platforms/{platform.lower()}/devices.c','tests/ports/sdk_model.c','tests/ports/contracts.c','tests/ports/async_contracts.c','runtime/src/memory.c'):
   obj=folder/(Path(source).stem+str(len(objects))+'.obj');objects.append(obj)
   cmd=[a.llvm_bin/'clang.exe','--target=x86_64-pc-windows-msvc','-std=c11','-ffreestanding','-fno-builtin','-Wall','-Wextra','-Werror','-Wno-misleading-indentation','-O'+opt,'-fsanitize=undefined','-fsanitize-trap=undefined','-DNILFRAMEWORK_'+platform+'=1',*sum((['-I',str(x)] for x in (sdk,repo/'tests/ports',repo/'framework/native')),[]),'-c',repo/source,'-o',obj]
   r=subprocess.run(list(map(str,cmd)),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr
  dll=folder/'contracts.dll';r=subprocess.run(list(map(str,[a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:run_port_contracts','/export:run_async_contracts','/out:'+str(dll),*objects])),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr
  lib=ctypes.CDLL(str(dll));result=lib.run_port_contracts();assert result==0,(platform,opt,'contract line',result)
  result=lib.run_async_contracts();assert result==0,(platform,opt,'async contract line',result)
  results.append({'platform':platform,'optimization':opt,'passed':True});print('PASS',platform,'O'+opt,'actual adapter / SDK doubles / UBSan')
  for source in [repo/'tests/ports/managed_bridge.c',repo/'framework/native/port_async_managed.c',*[repo/('runtime/src/'+s+'.c') for s in ('heap','strings','exceptions','handles','statics','unwind','arm_memory','delegates')],managed/'Probe.ll']:
   obj=folder/(source.stem+'-managed.obj');objects.append(obj)
   run([a.llvm_bin/'clang.exe','--target=x86_64-pc-windows-msvc','-ffreestanding','-fno-builtin','-O'+opt,'-Wno-override-module','-DNILFRAMEWORK_'+platform+'=1',*sum((['-I',str(x)] for x in (sdk,repo/'tests/ports',repo/'framework/native',repo/'runtime/include')),[]),'-c',source,'-o',obj])
  dll=folder/'managed.dll';run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:port_test_boot','/export:port_test_finish','/export:ha_entry','/out:'+str(dll),*objects])
  lib=ctypes.CDLL(str(dll));lib.port_test_boot.restype=ctypes.c_void_p;lib.ha_entry.argtypes=[ctypes.c_void_p,ctypes.c_int32]
  for value in (0,1,127,255,-1,-2147483648,2147483647):
   context=lib.port_test_boot();assert context
   actual=lib.ha_entry(context,value);expected=1644+(value&255)
   assert actual==expected,(platform,opt,value,actual,expected)
   assert lib.port_test_finish()==0,'Exception/root/resource leak'
  results[-1]['managedStressGcVectors']=7;print('PASS C# -> AOT ->',platform,'O'+opt,'7 vectors / stress GC / cleanup')
  async_obj=folder/'AsyncProbe.obj';run([a.llvm_bin/'clang.exe','--target=x86_64-pc-windows-msvc','-Wno-override-module','-O'+opt,'-c',managed/'AsyncProbe.ll','-o',async_obj])
  async_dll=folder/'managed-async.dll';run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:port_test_boot','/export:port_test_finish','/export:ha_entry','/out:'+str(async_dll),*objects[:-1],async_obj])
  lib=ctypes.CDLL(str(async_dll));lib.port_test_boot.restype=ctypes.c_void_p;lib.ha_entry.argtypes=[ctypes.c_void_p,ctypes.c_int32]
  for value in (0,1,127,255,-1,-2147483648,2147483647):
   context=lib.port_test_boot();assert context
   actual=lib.ha_entry(context,value);expected=1946+(value&255)
   assert actual==expected,(platform,opt,'async',value,actual,expected)
   assert lib.port_test_finish()==0,'Async exception/root/resource leak'
  results[-1]['asyncManagedStressGcVectors']=7;results[-1]['gpioIrqAndAsyncContracts']=True;print('PASS IRQ + async C# -> AOT ->',platform,'O'+opt,'7 vectors / explicit GC / cleanup')

(out/'report.json').write_text(json.dumps({'hardwareValidated':False,'sdkModels':True,'results':results},indent=2)+'\n',encoding='utf-8')
