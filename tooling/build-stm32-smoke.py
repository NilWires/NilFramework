"""Build C# smoke/BSP workloads with pinned STM32 startup/HAL; never flash or access a board."""
import argparse,hashlib,json,os,re,subprocess,sys,xml.etree.ElementTree as ET
from stm32_linker_inputs import obtain
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
RUNTIME=[REPO/"runtime/src"/(name+".c") for name in ["heap","strings","exceptions","handles","statics","unwind","numeric","delegates","callbacks","marshalling","marshal_callbacks","callback_queue","memory","arm_memory"]]
def run(command,log):
 result=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding="utf-8",errors="replace");Path(log).parent.mkdir(parents=True,exist_ok=True);Path(log).write_text(result.stdout,encoding="utf-8")
 if result.returncode:raise RuntimeError(str(log)+": "+result.stdout[-5000:])
 return result.stdout
sys.path.insert(0,str(REPO/'tests'))
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--linker-cache',type=Path);p.add_argument('--offline',action='store_true')
p.add_argument('--framework-version',help='Explicit immutable framework package version; capability selection stays caller-owned')
p.add_argument('--native-lto',action='store_true',help='Explicit Release native link-time optimization; does not change managed ABI')
p.add_argument('--workload',choices=['system','gc','peripherals'],default='system');p.add_argument('--board')
for n in ['output','llvm-bin','arm-toolchain','vendor-root','cmsis-core','feed']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--compiler',type=Path);p.add_argument('--configuration',choices=['Debug','Release'],default='Release');p.add_argument('--chips',nargs='+',choices=['G071RB','G431RB','G491RE','H723ZG','F412ZG','F405RG']);p.add_argument('--heap-bytes',type=int);p.add_argument('--stack-bytes',type=int);p.add_argument('--run-model',action='store_true');p.add_argument('--model-repetitions',type=int);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if a.native_lto and a.configuration!='Release':p.error('--native-lto requires Release')
board=None;board_chip=None;board_folder=out/'board'
if a.board:
 from board_profiles import generate,load,resolve,validate
 board,board_chip,_=validate(load(resolve(a.board)))
 if board.get('platform')!='STM32' or board['chip']!='STM32G491RE':p.error('Selected BSP build currently requires STM32G491RE')
 if a.chips and a.chips!=['G491RE']:p.error('Board and --chips disagree')
 a.chips=['G491RE'];generate(a.board,board_folder)
if a.model_repetitions is not None and (not a.run_model or not 1<=a.model_repetitions<=10000):p.error('Model repetitions require --run-model and a value from 1 to 10000')
if a.workload=='peripherals' and (not board or not board['spi'] or not board['i2c'] or 'PA5' not in board['gpio']):p.error('Peripheral sample needs a validated SPI1/I2C1 BSP and application GPIO PA5')
if not a.chips:a.chips=['G071RB','G431RB','G491RE','H723ZG']
if a.heap_bytes is None:a.heap_bytes=32768 if a.workload=='peripherals' else 8192
if a.stack_bytes is None:a.stack_bytes=16384 if a.workload=='peripherals' else 8192
if a.heap_bytes<4096 or a.heap_bytes%16 or a.stack_bytes<4096 or a.stack_bytes%8:p.error('Invalid heap/stack reservation')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
(out/'report.json').write_text('{"result":"building","hardwareValidated":false}',encoding='utf-8')
if board:(out/'build-report.json').write_text('{"result":"building","hardwareValidated":false,"flashed":false}',encoding='utf-8')
sample={'system':'SystemCompletion','gc':'GcCollection','peripherals':'AsyncTasks'}[a.workload]
version=json.loads((REPO/'framework/compact-profile.json').read_text())['frameworkVersion']
if a.workload=='peripherals':version+='.devices'
if a.framework_version:version=a.framework_version
project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','Nullable':'enable','EnableDefaultCompileItems':'false','NilFrameworkPlatform':'STM32','RestoreSources':str(a.feed.resolve()),'NuGetAudit':'false'}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(project,'ItemGroup');ET.SubElement(items,'Compile',Include=str(REPO/'samples'/sample/'Program.cs'));ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.STM32',Version=version)
if board:ET.SubElement(project,'Import',Project=str(board_folder/'Board.props'))
if a.workload=='peripherals':ET.SubElement(items,'Compile',Include=str(REPO/'samples/AsyncTasks/BoardBootstrap.cs'))
proj=out/'Smoke.csproj';ET.ElementTree(project).write(proj,encoding='utf-8',xml_declaration=True)
run([a.dotnet,'build',proj,'-c',a.configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
assets=json.loads((out/'managed/obj/Smoke/project.assets.json').read_text());pkg=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));package=out/'packages'/assets['libraries'][pkg]['path'];framework=package/'lib/net10.0/NilFramework.Framework.dll'
entrypoint='NilFramework.Samples.AsyncTasks.BoardBootstrap.Main' if a.workload=='peripherals' else 'NilFramework.Samples.'+sample+'.Program.Main'
compiler=a.compiler or (REPO/'tools/compiler/NilFramework.Compiler.dll' if (REPO/'tools/compiler/NilFramework.Compiler.dll').is_file() else REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
ir=out/'Smoke.ll';run([a.dotnet,compiler,out/('managed/bin/Smoke/'+a.configuration.lower()+'/Smoke.dll'),entrypoint,ir,'--objects=arm32',*(['--optimize'] if a.configuration=='Release' else []),'--max-methods=2048','--reference='+str(framework)],out/'aot.log')
families=json.loads((REPO/'tooling/stm32-family-lock.json').read_text())['families'];linkers=json.loads((REPO/'tooling/stm32-linker-lock.json').read_text());rows=[]
for chip in a.chips:
 folder=out/chip;folder.mkdir(exist_ok=True);item=next(x for x in linkers if x['chip']==chip);family=item['family'];cpu={'G0':'cortex-m0plus','G4':'cortex-m4','H7':'cortex-m7','F4':'cortex-m4'}[family];macro=item.get('define','STM32'+chip[:4]+'xx')
 entry=next(x for x in families if x['family']==family);hal=a.vendor_root/entry['hal']['directory'];device=a.vendor_root/entry['device']['directory'];stem='stm32'+family.lower()+'xx'
 for key,path in [('hal',hal),('device',device)]:
  assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==entry[key]['commit']
  if board and subprocess.check_output(['git','-C',str(path),'status','--porcelain'],text=True).strip():raise ValueError('BSP vendor input has local changes; use a clean matched checkout: '+str(path))
 raw=folder/'upstream.ld'
 data=obtain(item,raw,a.linker_cache,a.offline)
 # Keep pinned memory/section layout, replace only reservations and the vendor
 # library discard (software double/integer helpers are needed by C#).
 text=data.decode();text=re.sub(r'_Min_Heap_Size\s*=\s*[^;]+;','_Min_Heap_Size = 0;',text);text=re.sub(r'_Min_Stack_Size\s*=\s*[^;]+;',f'_Min_Stack_Size = {a.stack_bytes};',text);text=re.sub(r'/DISCARD/\s*:\s*\{[^}]*\}', '',text)
 if board:
  # Keep DMA buffers out of CCM. The board uses only its explicit main SRAM;
  # never infer DMA reachability from a combined CPU-RAM marketing figure.
  text,count=re.subn(r'(RAM\s*\([^)]*\)\s*:\s*ORIGIN\s*=\s*0x20000000\s*,\s*LENGTH\s*=\s*)[0-9]+[KkMm]?',lambda m:m[1]+str(board_chip['memory']['mainRamBytes']),text)
  if count!=1:raise ValueError('Could not constrain BSP RAM to its catalog DMA-safe main SRAM')
 text+='\nASSERT(_ebss + '+str(a.stack_bytes)+' <= _estack, "NilFramework RAM/stack overlap")\n'
 linker=folder/'firmware.ld';linker.write_text(text)
 (folder/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes())
 flags=['-mcpu='+cpu,'-mthumb','-mfloat-abi=soft','-Os' if a.configuration=='Release' else '-O0','-g3','-ffunction-sections','-fdata-sections','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+macro,'-DHEX_SMOKE_HEAP='+str(a.heap_bytes)]
 flags+=['-I'+str(x) for x in [folder,hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include',REPO/'framework/native',REPO/'runtime/include']]
 if a.native_lto:flags+=['-flto']
 if board:flags+=['-I'+str(board_folder),'-DHX_BOARD_DEVICE_TASKS='+str(int(a.workload=='peripherals')),'-DNILFRAMEWORK_BOARD_BUS_MAP=1']
 gcc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe';obj=folder/'managed.o';run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu='+cpu,'-mthumb','-mfloat-abi=soft','-Oz' if a.configuration=='Release' else '-O0','-g3','-ffunction-sections','-fdata-sections','-Wno-override-module','-c',ir,'-o',obj],folder/'llvm.log');objects=[obj]
 native=[*RUNTIME,REPO/('platforms/stm32/boards/app.c' if board else 'samples/SystemCompletion/stm32.c'),REPO/'framework/native/port_devices.c',REPO/'platforms/stm32/devices.c',device/'Source/Templates'/('system_'+stem+'.c'),device/'Source/Templates/gcc'/item.get('startup','startup_'+macro.lower()+'.s')]
 if board:native.append(board_folder/'board_config.c')
 if a.workload=='peripherals':native += [REPO/'framework/native/port_async_managed.c',package/'native/async_tasks.c']
 for module in ['','cortex','gpio','spi','i2c','i2c_ex','dma','dma_ex','rcc','rcc_ex','flash','flash_ex','pwr','pwr_ex']:
  source=hal/'Src'/(stem+'_hal'+('_'+module if module else '')+'.c')
  if source.exists():native.append(source)
 model_objects=[objects[0]]
 for i,source in enumerate(native):
  # LTO can synthesize memset/memcpy after its symbol-resolution phase. Keep
  # freestanding support definitions as ordinary objects so late libcalls have
  # a real link target; runtime sources and ABI themselves remain unchanged.
  support_flags=['-fno-lto'] if a.native_lto and source.name in ['memory.c','arm_memory.c'] else []
  obj=folder/(str(i)+'.o');objects.append(obj);run([gcc,*flags,*support_flags,'-c',source,'-o',obj],folder/(str(i)+'.log'))
  if board and not source.is_relative_to(hal) and not source.is_relative_to(device):model_objects.append(obj)
 elf=folder/'smoke.elf';run([gcc,*flags,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,-Map='+str(folder/'smoke.map'),'-T',linker,*objects,'-Wl,--start-group','-lc','-lm','-lgcc','-lnosys','-Wl,--end-group','-o',elf],folder/'link.log')
 run([a.arm_toolchain/'bin/arm-none-eabi-objcopy.exe','-O','binary',elf,folder/'smoke.bin'],folder/'objcopy.log')
 run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',out/'Smoke.nilframework.json','--elf',elf,'--output',elf.with_suffix('.nilframework.json')],folder/'debug-map.log')
 sizes=run([a.arm_toolchain/'bin/arm-none-eabi-size.exe',elf],folder/'size.log').splitlines()[-1].split();code,data,bss=map(int,sizes[:3])
 layout=run([a.arm_toolchain/'bin/arm-none-eabi-size.exe','-A',elf],folder/'sections.log').splitlines();reserved=next(int(x.split()[1]) for x in layout if x.split() and x.split()[0]=='._user_heap_stack');assert a.stack_bytes<=reserved<a.stack_bytes+16
 row={'chip':chip,'family':family,'cpu':cpu,'flashLoadBytes':code+data,'staticRamBytes':data+bss-a.stack_bytes,'stackSectionBytesIncludingAlignment':reserved,'ramReservationBytesIncludingStack':data+bss,'managedArenaBytesIncluded':a.heap_bytes,'stackReservationBytes':a.stack_bytes,'firmwareBinBytes':(folder/'smoke.bin').stat().st_size,'hardwareValidated':False,'sdkStartupLinked':True,'peripheralsConfigured':False}
 row.update(artifact=str(elf),artifactSha256=hashlib.sha256(elf.read_bytes()).hexdigest(),debugMap=str(elf.with_suffix('.nilframework.json')))
 row['nativeLto']=a.native_lto
 if board:row.update(boardId=board['id'],peripheralsConfigured=bool(board['spi'] or board['i2c']),mainRamLimitBytes=board_chip['memory']['mainRamBytes'],ccmUsed=False)
 if a.run_model:
  # Same native objects/ISA, standalone ELF placement; bypass vendor startup,
  # clocks and IRQ. HAL_GetTick stays zero: no physical timing is claimed.
  ld=folder/'model.ld';ld.write_text('SECTIONS {. = 0x10000; .text : {*(.text*)} .rodata : {*(.rodata*)} .ARM.exidx : {__exidx_start = .;*(.ARM.exidx*) __exidx_end = .;} .preinit_array : {__preinit_array_start = .;*(.preinit_array*) __preinit_array_end = .;} .init_array : {__init_array_start = .;*(.init_array*) __init_array_end = .;} . = 0x20000000; .data : {*(.data*)} .bss (NOLOAD) : {*(.bss*) *(COMMON)} }')
  if board:
   for index,source in enumerate([REPO/'tests/stm32-bsp/sdk.c',REPO/'tests/stm32-bsp/ports_sdk.c']):
    obj=folder/('sdk-spy-'+str(index)+'.o');run([gcc,*flags,'-DHX_BSP_INTEGRATION=1','-Wall','-Wextra','-Werror','-c',source,'-o',obj],folder/('sdk-spy-'+str(index)+'.log'));model_objects.append(obj)
  model=folder/'model.elf';run([gcc,*flags,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,-e,hex_stm32_smoke_run','-T',ld,*(model_objects if board else objects),'-Wl,--start-group','-lc','-lm','-lgcc','-lnosys','-Wl,--end-group','-o',model],folder/'model-link.log')
  from arm_machine import ArmMachine
  stack_top=0x20000000+board_chip['memory']['mainRamBytes'] if board else 0x20082000
  m=ArmMachine(a.llvm_bin,model,stack_top=stack_top)
  if board:
   m.cpu.mem_unmap(stack_top,0x20082000-stack_top);m.cpu.mem_map(0x40000000,0x30000);m.cpu.mem_map(0x48000000,0x10000);m.cpu.mem_map(0xe0000000,0x100000)
  from unicorn import UC_HOOK_CODE
  from unicorn.arm_const import UC_ARM_REG_SP
  low=[stack_top]
  def observe(cpu,address,size,user):low[0]=min(low[0],cpu.reg_read(UC_ARM_REG_SP))
  hook=m.cpu.hook_add(UC_HOOK_CODE,observe) if board else None
  repetitions=a.model_repetitions if a.model_repetitions is not None else (3 if board else 1)
  for iteration in range(repetitions):
   value=m.call('hex_stm32_smoke_run');status=int.from_bytes(m.cpu.mem_read(m.symbols['hex_stm32_smoke_status'],4),'little');assert value==255 and status==0,(iteration,value,status)
   if hook:m.cpu.hook_del(hook);hook=None
   if repetitions>3 and (iteration+1)%10==0:print('MODEL',chip,iteration+1,'/',repetitions,'clean invocations',flush=True)
  row.update(managedCpuModelPassed=True,modelExecutions=repetitions,modelSdkDoubles=bool(board),vendorHalBodiesExecuted=False)
  if board:
   row.update(observedModelStackBytes=stack_top-low[0],modelStackObservedInvocations=1,modelStackIncludesHardwareIrqFrames=False)
   assert row['observedModelStackBytes']<=a.stack_bytes,'Model workload already exceeds the firmware stack reservation'
 rows.append(row);print('PASS',json.dumps(row),flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'workload':a.workload,'hardwareValidated':False,'scope':'real HAL/startup firmware link; model uses SDK doubles for configured BSPs, or bypasses startup/peripherals for pure managed smoke','checks':rows},indent=2)+'\n')
if board:
 report={'result':'pass','target':'stm32','configuration':a.configuration,'runtimeAbi':5,'boardId':board['id'],'workload':a.workload,'flashed':False,'hardwareValidated':False,'linkerOffline':a.offline,'linkerInputSha256':item['sha256'],**rows[0]}
 report.update(compilerSha256=hashlib.sha256(compiler.read_bytes()).hexdigest(),frameworkSha256=hashlib.sha256(framework.read_bytes()).hexdigest(),boardManifestSha256=hashlib.sha256((board_folder/'board.manifest.json').read_bytes()).hexdigest())
 (out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n')

 if a.workload=='peripherals' and a.heap_bytes==32768 and a.stack_bytes==16384:
  from stm32_resource_gate import check
  budget=REPO/'tests/resources'/('nucleo-g491re-peripherals-'+a.configuration.lower()+'.json')
  gate=check(out/'build-report.json',budget)
  (out/'resource-gate.json').write_text(json.dumps(gate,indent=2)+'\n')
  report['resourceGate']=str(out/'resource-gate.json');report['result']=gate['result']
  (out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n')
  summary=json.loads((out/'report.json').read_text());summary['result']=gate['result'];summary['resourceGate']=str(out/'resource-gate.json');(out/'report.json').write_text(json.dumps(summary,indent=2)+'\n')
  if gate['result']!='pass':raise RuntimeError('Native BSP exceeds its explicit resource regression budget')
