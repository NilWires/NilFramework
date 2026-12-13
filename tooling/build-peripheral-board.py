"""Build real SDK peripheral fixtures; hardware is never enumerated or opened."""
import argparse,atexit,hashlib,json,os,re,subprocess,sys
from pathlib import Path
from peripheral_boards import ROOT,profiles,selected,render
from stm32_linker_inputs import obtain
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','vendor-root','cmsis-core','arm-toolchain','llvm-bin','linker-cache','esp-idf','idf-python','idf-tools']:p.add_argument('--'+n,type=Path,required=n in ['output','llvm-bin'])
p.add_argument('--profile-json',type=Path);p.add_argument('--aot-report',type=Path);p.add_argument('--network',action='store_true',help='ESP32 application builds: start the Wi-Fi station and the socket providers')
p.add_argument('--tls',action='store_true',help='ESP32 application builds with --network: add the TLS client; needs --bearssl');p.add_argument('--bearssl',type=Path,help='Checkout of the pinned BearSSL sources')
p.add_argument('--board',required=True);p.add_argument('--dotnet',required=True);p.add_argument('--workload',choices=['all','devices','analog','uart','async'],default='all');p.add_argument('--configuration',choices=['Debug','Release'],default='Release');p.add_argument('--offline',action='store_true');p.add_argument('--debug-agent',action='store_true');p.add_argument('--device-identity',type=Path);p.add_argument('--bootloader',action='store_true',help='Link the application behind the NilFramework bootloader');p.add_argument('--run-model',action='store_true');p.add_argument('--resume',action='store_true');a=p.parse_args()
if a.profile_json:
 from device_profiles import check
 pinned=check(json.loads(a.profile_json.read_text(encoding='utf-8')));row=pinned['hardware']
 if pinned['id']!=a.board or pinned['platform'] not in ['STM32','ESP32']:p.error('Pinned hardware profile mismatch')
else:row=selected(a.board)
out=a.output.resolve()
for key in (['vendor_root','cmsis_core','arm_toolchain'] if row['platform']=='STM32' else ['esp_idf','idf_python','idf_tools']):
 if getattr(a,key) is None:p.error('Supply --'+key.replace('_','-')+' for '+row['platform'])
if out.is_relative_to(ROOT):p.error('Use external outputs')
if out.exists() and (not a.resume or not (out/'board/profile.json').is_file() or json.loads((out/'board/profile.json').read_text(encoding='utf-8'))['board']!=a.board):p.error('Use a fresh output or explicitly resume this board build')
out.mkdir(parents=True,exist_ok=True);board=out/'board'
if a.profile_json:
 from peripheral_stm32 import render as stm_render
 from peripheral_esp32 import render as esp_render
 board.mkdir(exist_ok=True);generated=(stm_render if row['platform']=='STM32' else esp_render)(row)
 for name,value in generated.items():(board/name).write_text(value,encoding='utf-8')
 (board/'profile.json').write_text(json.dumps({'board':a.board,'profile':row,'files':{k:hashlib.sha256(v.encode()).hexdigest() for k,v in generated.items()},'hardwareValidated':False},indent=2)+'\n',encoding='utf-8')
else:render(a.board,board)
def run(command,name,env=None):
 with (out/name).open('w',encoding='utf-8') as stream:r=subprocess.run(list(map(str,command)),cwd=ROOT,env=env,stdout=stream,stderr=subprocess.STDOUT)
 if r.returncode:raise RuntimeError(name+': '+(out/name).read_text(encoding='utf-8')[-5000:])
 return (out/name).read_text(encoding='utf-8')
(out/'report.json').write_text('{"result":"building","hardwareValidated":false}',encoding='utf-8')
def finalize_failed_report():
 path=out/'report.json';data=json.loads(path.read_text(encoding='utf-8'))
 if data.get('result')=='building':data['result']='fail';path.write_text(json.dumps(data,indent=2)+'\n',encoding='utf-8')
atexit.register(finalize_failed_report)
project=out/'Fixture.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn><NilFrameworkTasks>true</NilFrameworkTasks><NilFrameworkDeviceTasks>true</NilFrameworkDeviceTasks><NilFrameworkPlatform>'+row['platform']+'</NilFrameworkPlatform></PropertyGroup><Import Project="'+(ROOT/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props').as_posix()+'"/><ItemGroup><Compile Include="'+(ROOT/'samples/PeripheralFixture/Program.cs').as_posix()+'"/><Compile Include="'+(board/'Fixture.cs').as_posix()+'"/></ItemGroup></Project>',encoding='utf-8')
if row['platform']=='ESP32':project.write_text(project.read_text(encoding='utf-8').replace('</PropertyGroup>','<NilFrameworkEspTarget>esp32c6</NilFrameworkEspTarget></PropertyGroup>'),encoding='utf-8')
if not a.aot_report:run([a.dotnet,'build',project,'-c',a.configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],'managed.log')
compiler=ROOT/'tools/compiler/NilFramework.Compiler.dll' if (ROOT/'tools/compiler/NilFramework.Compiler.dll').is_file() else ROOT/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
entry={'all':'Run','devices':'Devices','analog':'Analog','uart':'Serial','async':'Async'}[a.workload];ir=out/'Fixture.ll'
application=None
if a.aot_report:
 import shutil
 application=json.loads(a.aot_report.read_text(encoding='utf-8'))
 if application.get('result')!='pass' or application.get('phase')!='aot' or application.get('entryReturnKind') not in ['Int32','Void']:raise ValueError('Vendor backend requires a successful int/void entry AOT report')
 source=Path(application['artifact'])
 if hashlib.sha256(source.read_bytes()).hexdigest()!=application['artifactSha256']:raise ValueError('Stale AOT artifact')
 shutil.copy2(source,ir);shutil.copy2(application['debugMap'],ir.with_suffix('.nilframework.json'))
 a.application=application
else:run([a.dotnet,compiler,out/('managed/bin/Fixture/'+a.configuration.lower()+'/Fixture.dll'),'NilFramework.Samples.PeripheralFixture.Program.'+entry,ir,'--objects=arm32',*(['--optimize'] if a.configuration=='Release' else [])],'aot.log')
if row['platform']=='ESP32':
 from peripheral_esp32 import build
 build(a,row,out,board,ir,run)
 sys.exit(0)
family=row['family'];lock=json.loads((ROOT/'tooling/stm32-family-lock.json').read_text(encoding='utf-8'));vendor=next(x for x in lock['families'] if x['family']==family);hal=a.vendor_root/vendor['hal']['directory'];device=a.vendor_root/vendor['device']['directory'];stem='stm32'+family.lower()+'xx'
for kind,path in [('hal',hal),('device',device)]:
 if subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()!=vendor[kind]['commit']:raise ValueError('SDK revision mismatch '+kind)
 if subprocess.check_output(['git','-C',str(path),'status','--porcelain','--untracked-files=no'],text=True).strip():raise ValueError('SDK has local changes '+kind)
(board/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes())
linker_row=next(x for x in json.loads((ROOT/'tooling/stm32-linker-lock.json').read_text(encoding='utf-8')) if x['chip']==row['chip'])
raw=obtain(linker_row,out/'vendor.ld',a.linker_cache,a.offline).decode()
stack=(10240 if row['family']=='G0' else 12288) if a.configuration=='Debug' else 8192;heap=8192
if application:stack=application['stackBytes'];heap=application['heapBytes']
raw=re.sub(r'_Min_Heap_Size\s*=\s*[^;]+;','_Min_Heap_Size = 0;',raw);raw=re.sub(r'_Min_Stack_Size\s*=\s*[^;]+;',f'_Min_Stack_Size = {stack};',raw);raw=re.sub(r'/DISCARD/\s*:\s*\{[^}]*\}','',raw)
raw,n=re.subn(r'(RAM\s*\([^)]*\)\s*:\s*ORIGIN\s*=\s*)0x20000000\s*,\s*LENGTH\s*=\s*[0-9]+[KkMm]?',lambda m:m[1]+hex(row['ramBase'])+', LENGTH = '+str(row['ramBytes']-8),raw)
if n!=1:raise RuntimeError('Unexpected vendor main RAM layout')
booter_layout=None
if a.bootloader:
 import device_booter
 booter_layout=device_booter.layout({'platform':'STM32','id':a.board,'hardware':row})
 raw,n=re.subn(r'(FLASH\s*\([^)]*\)\s*:\s*ORIGIN\s*=\s*)0x0?8000000\s*,\s*LENGTH\s*=\s*[0-9]+[KkMm]?',lambda m:m[1]+hex(booter_layout['appBase'])+', LENGTH = '+str(booter_layout['flashEnd']-booter_layout['appBase']),raw)
 if n!=1:raise RuntimeError('Unexpected vendor Flash layout')
# The last 8 bytes of RAM are kept out of the linked image and above the stack top. The first
# of them carries the restart-into-loader request across a system reset: nothing in the
# startup code, the C library heap or the stack reaches it.
raw+='\nPROVIDE(hex_loader_request = ORIGIN(RAM)+LENGTH(RAM));'
raw+='\nPROVIDE(__hex_dma_start = ORIGIN(RAM));\nPROVIDE(__hex_dma_end = ORIGIN(RAM)+LENGTH(RAM));\nASSERT(_ebss + '+str(stack)+' <= _estack,"RAM/stack overlap")\n'
ld=out/'firmware.ld';ld.write_text(raw,encoding='utf-8')
flags=['-mcpu='+row['cpu'],'-mthumb','-mfloat-abi=soft','-std=c11','-Os' if a.configuration=='Release' else '-O0','-g','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-ffunction-sections','-fdata-sections','-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+row['define'],'-DNILFRAMEWORK_BOARD_BUS_MAP=1','-DHX_BOARD_DEVICE_TASKS=1','-DHEX_SMOKE_HEAP='+str(heap),'-include',board/'board_config.h',*['-I'+str(x) for x in [board,ROOT/'runtime/include',ROOT/'framework/native',hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include']]]
if a.configuration=='Release':flags+=['-flto']
if booter_layout:flags+=['-DNILFRAMEWORK_BOOTER=1']
if application:flags+=['-DHX_DEVICE_APPLICATION=1','-I'+str(Path(application['artifact']).parent),*['-I'+str(x) for x in application['includes']],*['-D'+str(x) for x in application['defines']]]
if application and application['entryReturnKind']=='Void':flags+=['-DHX_DEVICE_ENTRY_VOID=1']
# Console text of a running application goes to the ST-LINK serial port only on a Nucleo board whose profile keeps both pins of that port away from the application.
console_pins={'G0':{'PA2','PA3'},'G4':{'PA2','PA3'},'H7':{'PD8','PD9'},'F4':{'PD8','PD9'}}.get(family,set())
if application and a.board.startswith('nucleo-') and console_pins and console_pins<=set(row.get('reserved',[])):flags+=['-DHX_BOARD_CONSOLE_VCOM=1']
runtime=[ROOT/'runtime/src'/(x+'.c') for x in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','memory','arm_memory']]
if application and application.get('runtimeSources'):runtime=list(map(Path,application['runtimeSources']))
native=[*runtime,ROOT/'platforms/stm32/boards/app.c',board/'board_config.c',*[ROOT/'framework/native'/(x+'.c') for x in ['port_devices','port_async_managed','analog','uart','async_tasks']],*[ROOT/'platforms/stm32'/(x+'.c') for x in ['devices','analog','uart']],device/'Source/Templates'/('system_'+stem+'.c'),device/'Source/Templates/gcc'/linker_row.get('startup','startup_'+row['define'].lower()+'.s')]
if a.debug_agent:
 # Cooperative debug agent on the console UART or the chip's USB port; Debug firmware of supported boards only.
 import stm32_agent
 agent_transport=stm32_agent.transport(a.board,row)
 if not application or not application.get('debugAgent') or a.configuration!='Debug' or not agent_transport:raise RuntimeError('The debug agent needs a Debug application built with --debug-agent on a supported STM32 board (G4 over UART, listed F4 boards over USB)')
 flags+=['-DHA_USB_DEBUG=1','-DHEX_AGENT_FLASH_BYTES='+str(row['flashBytes']),'-DHEX_AGENT_RAM_BASE='+str(row['ramBase']),'-DHEX_AGENT_RAM_BYTES='+str(row['ramBytes']),'-I'+str(ROOT/'debugger/agent')]
 native+=[ROOT/'debugger/agent/agent.c',ROOT/'platforms/stm32/debug_agent/context.s',ROOT/'platforms/stm32/debug_agent'/('usb_cdc.c' if agent_transport=='usb' else 'transport.c')]
 if agent_transport=='usb':flags+=['-D'+x for x in stm32_agent.build_defines(a.board)];native+=[hal/'Src'/(stem+'_hal_pcd.c'),hal/'Src'/(stem+'_hal_pcd_ex.c'),hal/'Src'/(stem+'_ll_usb.c')]
 if a.device_identity:
  # The agent reports this to the host so a load can refuse a different board.
  identity_source=out/'device_identity.c';identity_source.write_text('const char *ha_usb_device_identity(void){return '+json.dumps(json.dumps(json.loads(a.device_identity.read_text(encoding='utf-8')),separators=(',',':'),sort_keys=True))+';}'+chr(10),encoding='utf-8');native.append(identity_source)
elif application and application.get('debugAgent'):raise RuntimeError('The application was instrumented for the debug agent; build the backend with --debug-agent')
if application:native+=[ROOT/'platforms/stm32/boards/console.c',*list(dict.fromkeys(Path(x) for x in application['sources'] if Path(x) not in native))]
for module in ['','cortex','gpio','spi','i2c','i2c_ex','uart','uart_ex','adc','adc_ex','tim','tim_ex','dma','dma_ex','rcc','rcc_ex','pwr','pwr_ex','flash','flash_ex']:
 source=hal/'Src'/(stem+'_hal'+('_'+module if module else '')+'.c')
 if source.exists():native.append(source)
gcc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe';obj=out/'managed.o'
run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu='+row['cpu'],'-mthumb','-mfloat-abi=soft','-Oz' if a.configuration=='Release' else '-O0','-g','-ffunction-sections','-fdata-sections','-Wno-override-module','-Wa,-L','-c',ir,'-o',obj],'llvm.log');objects=[obj]
for j,source in enumerate(native):
 # libgcc may introduce divide-by-zero hooks after LTO symbol resolution.
 # Keep the startup hooks and memory helpers as ordinary, resolvable objects.
 obj=out/('native-'+str(j)+'.o');objects.append(obj);extra=['-fno-lto'] if source.name in ['memory.c','arm_memory.c','app.c'] else []
 compiler_flags=flags
 if source.suffix in ['.cpp','.cc','.cxx']:compiler_flags=[x for x in flags if x!='-std=c11']+['-std=c++17','-fno-exceptions','-fno-rtti'];extra+=['-x','c++']
 run([gcc,*compiler_flags,*extra,'-MMD','-MF',obj.with_suffix('.d'),'-c',source,'-o',obj],'native-'+str(j)+'.log')
elf=out/'firmware.elf';run([gcc,*flags,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,--discard-none','-Wl,-Map='+str(out/'firmware.map'),'-T',ld,*objects,*([Path(x) for x in application['archives']] if application else []),'-Wl,--start-group','-lc','-lm','-lgcc','-lnosys','-Wl,--end-group','-o',elf],'link.log')
if application:run([sys.executable,ROOT/'tooling/bind-debug-map.py','--map',ir.with_suffix('.nilframework.json'),'--elf',elf,'--output',elf.with_suffix('.nilframework.json')],'bind-map.log')
run([a.arm_toolchain/'bin/arm-none-eabi-objcopy.exe','-O','binary',elf,out/'firmware.bin'],'objcopy.log')
numbers=run([a.arm_toolchain/'bin/arm-none-eabi-size.exe',elf],'size.log').splitlines()[-1].split();text,data,bss=map(int,numbers[:3])
report={'bootloader':booter_layout,'compilerWorkingDirectory':str(ROOT),'debugAgent':bool(a.debug_agent),'agentTransport':agent_transport if a.debug_agent else None,'result':'pass','runtimeAbi':5,'board':a.board,'workload':a.workload,'realSdkLinked':True,'hardwareValidated':False,'flashed':False,'flashLoadBytes':text+data,'ramReservationBytesIncludingStack':data+bss,'heapBytesIncluded':heap,'stackBytesIncluded':stack,'ramBase':row['ramBase'],'dmaRamLimit':row['ramBase']+row['ramBytes'],'firmwareSha256':hashlib.sha256(elf.read_bytes()).hexdigest(),'nativeSources':[str(x) for x in native]}
if a.run_model:
 run([sys.executable,ROOT/'tooling/test-peripheral-boards.py','--boards',a.board,'--configurations',a.configuration,'--output',out/'models','--vendor-root',a.vendor_root,'--cmsis-core',a.cmsis_core,'--arm-toolchain',a.arm_toolchain,'--llvm-bin',a.llvm_bin,'--dotnet',a.dotnet],'models.log')
 report['models']=str(out/'models/report.json')
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
