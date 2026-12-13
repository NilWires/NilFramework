"""C# fixtures with production BSPs/adapters and real-HAL-type SDK spies."""
import argparse,json,subprocess,sys
from pathlib import Path
from peripheral_boards import ROOT,profiles,selected,render,pin
from interop_models import run,RUNTIME,model
sys.path.insert(0,str(ROOT/'tests'))
from arm_machine import ArmMachine
from unicorn import UC_HOOK_MEM_WRITE,UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin','arm-toolchain','vendor-root','cmsis-core','riscv-gcc']:p.add_argument('--'+n,type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--boards',nargs='+');p.add_argument('--configurations',nargs='+',default=['Debug','Release']);p.add_argument('--entries',nargs='+',choices=['Run','Async','Events','Coexistence','ExtraPins'],default=['Run','Async','Events']);p.add_argument('--managed-repeats',type=int,default=10);p.add_argument('--max-methods',type=int,default=256);p.add_argument('--model-flash-bytes',type=int,default=0x80000);p.add_argument('--host-model',action='store_true',help='Execute ESP SDK doubles on the native host, never on a board');a=p.parse_args();out=a.output.resolve()
if not 1<=a.managed_repeats<=10000 or not 1<=a.max_methods<=65536:p.error('Invalid repeat count or method budget')
if not 4096<=a.model_flash_bytes<=16*1024*1024 or a.model_flash_bytes%4096:p.error('Model flash must be page aligned, 4 KiB through 16 MiB')
if out.is_relative_to(ROOT):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[];names=a.boards or list(profiles());compiler=ROOT/'tools/compiler/NilFramework.Compiler.dll' if (ROOT/'tools/compiler/NilFramework.Compiler.dll').is_file() else ROOT/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
for name in names:
 row=selected(name)
 if a.host_model and row['platform']!='ESP32':p.error('--host-model requires an ESP32 profile')
 base=out/name;board=base/'board';render(name,board);esp=row['platform']=='ESP32'
 proj=base/'Fixture.csproj';proj.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NoWarn>0436</NoWarn><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>'+row['platform']+'</NilFrameworkPlatform><NilFrameworkTasks>true</NilFrameworkTasks><NilFrameworkDeviceTasks>true</NilFrameworkDeviceTasks></PropertyGroup><Import Project="'+(ROOT/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props').as_posix()+'"/><ItemGroup><Compile Include="'+(ROOT/'samples/PeripheralFixture/Program.cs').as_posix()+'"/><Compile Include="'+(board/'Fixture.cs').as_posix()+'"/></ItemGroup></Project>',encoding='utf-8')
 text=proj.read_text(encoding='utf-8').replace('</ItemGroup>','<Compile Include="'+(ROOT/'tests/peripheral-boards/ManagedCases.cs').as_posix()+'"/></ItemGroup>');proj.write_text(text,encoding='utf-8')
 if esp:
  proj.write_text(proj.read_text(encoding='utf-8').replace('</PropertyGroup>','<NilFrameworkEspTarget>esp32c6</NilFrameworkEspTarget></PropertyGroup>'),encoding='utf-8')
  sdk=base/'sdk';sdk.mkdir(exist_ok=True)
  for header in ['driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','driver/uart.h','driver/ledc.h','esp_adc/adc_oneshot.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/queue.h','freertos/task.h']:
   f=sdk/header;f.parent.mkdir(parents=True,exist_ok=True);f.write_text('#include "esp32_sdk.h"\n',encoding='utf-8')
  (board/'model_config.h').write_text('#define FIXTURE_LED 2\n#define FIXTURE_CS 10\n#define FIXTURE_INPUT 3\n#define FIXTURE_SPI_BUS 1\n#define FIXTURE_I2C_BUS 1\n',encoding='utf-8')
  a.native_flags=['-DNILFRAMEWORK_ESP32=1','-DNILFRAMEWORK_BOARD_BUS_MAP=1','-DHEX_UART_SDK_WAIT=1','-include',str(board/'model_config.h'),*['-I'+str(d) for d in [sdk,ROOT/'tests/peripheral-boards',ROOT/'tests/analog',ROOT/'tests/uart',ROOT/'tests/ports',ROOT/'framework/native']]]
  a.native_source_flags={str(ROOT/'tests/ports/sdk_model.c'):['-Desp_timer_get_time=model_raw_time'],str(ROOT/'tests/analog/sdk.c'):['-Dmodel_fault=analog_model_fault','-Dmodel_units=analog_model_units'],str(ROOT/'tests/uart/sdk.c'):['-Dmodel_fault=uart_model_fault','-Dmodel_units=uart_model_units']};a.sanitize=True;a.gc_sections=True
  native=[board/'board_config.c',ROOT/'tests/peripheral-boards/contracts.c',ROOT/'tests/peripheral-boards/esp32_bridge.c',ROOT/'tests/ports/sdk_model.c',ROOT/'tests/analog/sdk.c',ROOT/'tests/uart/sdk.c',*[ROOT/'framework/native'/(x+'.c') for x in ['port_devices','port_async_managed','analog','uart','async_tasks']],*[ROOT/'platforms/esp32'/(x+'.c') for x in ['devices','analog','uart']]]
 else:
  family=row['family'];vendor=next(x for x in json.loads((ROOT/'tooling/stm32-family-lock.json').read_text(encoding='utf-8'))['families'] if x['family']==family);hal=a.vendor_root/vendor['hal']['directory'];device=a.vendor_root/vendor['device']['directory'];stem='stm32'+family.lower()+'xx';(board/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes())
  for kind,path in [('hal',hal),('device',device)]:assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==vendor[kind]['commit']
  def dma_vector(channel):return 'DMA1_Channel1' if family=='G0' and channel.endswith('1') else 'DMA1_Channel2_3' if family=='G0' and channel.endswith(('2','3')) else 'DMA1_Ch4_7_DMAMUX1_OVR' if family=='G0' else channel
  input_line=pin(row['gpio'][2])%16;group=('0_1' if input_line<2 else '2_3' if input_line<4 else '4_15') if family=='G0' else str(input_line) if input_line<5 else '9_5' if input_line<10 else '15_10'
  dispatch=''
  for kind,body in [('spi',dma_vector(row['spi']['dma'][1])+'_IRQHandler();'+row['spi']['instance']+'_IRQHandler();'),('i2c',dma_vector(row['i2c']['dma'][1])+'_IRQHandler();'),('uart',row['uart']['instance']+'_IRQHandler();'),('gpio','EXTI'+group+'_IRQHandler();')]:
   calls=body.split(';')[:-1];dispatch+=''.join('extern void '+c[:-2]+'(void);' for c in calls)+'void model_'+kind+'_irq(void){'+body+'}\n'
  dispatch+='extern void HAL_Delay(unsigned);void model_progress(void){HAL_Delay(5);}\n'
  dispatch+='#include "nilframework_runtime.h"\nextern HaContext hex_app_context;void hex_fixture_collect(void){if(ha_collect(&hex_app_context))__builtin_trap();}\n'
  (board/'dispatch.c').write_text(dispatch,encoding='utf-8')
  native=[*RUNTIME,ROOT/'platforms/stm32/boards/app.c',board/'board_config.c',board/'dispatch.c',ROOT/'tests/peripheral-boards/stm32_sdk.c',ROOT/'tests/peripheral-boards/contracts.c',*[ROOT/'framework/native'/(x+'.c') for x in ['port_devices','port_async_managed','analog','uart','async_tasks']],*[ROOT/'platforms/stm32'/(x+'.c') for x in ['devices','analog','uart']]]
 for configuration in a.configurations:
  run([a.dotnet,'build',proj,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(base/'managed')],base/(configuration+'-managed.log'))
  for entry in a.entries:
   folder=base/(configuration+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Fixture.ll';run([a.dotnet,compiler,base/('managed/bin/Fixture/'+configuration.lower()+'/Fixture.dll'),'NilFramework.Samples.PeripheralFixture.Program.'+entry,ir,'--objects='+('host64' if a.host_model else 'arm32'),'--max-methods='+str(a.max_methods),*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
   if esp:
    a.native_instruction_limit=500000000
    check=model(a,folder,ir,native,entry='run_esp_fixture',arch='host' if a.host_model else 'riscv' if a.riscv_gcc else 'arm',opt='0' if configuration=='Debug' else '2',repeat=a.managed_repeats);check.update(board=name,configuration=configuration,entry=entry,managedExecutions=a.managed_repeats);checks.append(check);print('PASS',name,configuration,entry,flush=True);continue
   flags=['-mcpu='+row['cpu'],'-mthumb','-mfloat-abi=soft','-std=c11','-O0' if configuration=='Debug' else '-Os','-g','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-ffunction-sections','-fdata-sections','-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+row['define'],'-DNILFRAMEWORK_BOARD_BUS_MAP=1','-DHX_BOARD_DEVICE_TASKS=1','-DHEX_SMOKE_HEAP=8192','-include',board/'board_config.h',*['-I'+str(d) for d in [board,ROOT/'runtime/include',ROOT/'framework/native',hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include']]]
   gcc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe';obj=folder/'managed.o';objects=[obj]
   run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu='+row['cpu'],'-mthumb','-mfloat-abi=soft','-O0' if configuration=='Debug' else '-Oz','-Wno-override-module','-ffunction-sections','-fdata-sections','-c',ir,'-o',obj],folder/'llvm.log')
   for j,source in enumerate(native):
    obj=folder/(str(j)+'.o');objects.append(obj);run([gcc,*flags,'-c',source,'-o',obj],folder/(str(j)+'.log'))
   ld=folder/'model.ld';ld.write_text('SECTIONS {. = 0x10000;.text : {*(.text*)}.rodata : {*(.rodata*)}.ARM.exidx : {__exidx_start = .;*(.ARM.exidx*) __exidx_end = .;} .preinit_array : {__preinit_array_start = .;*(.preinit_array*) __preinit_array_end = .;} .init_array : {__init_array_start = .;*(.init_array*) __init_array_end = .;} . = 0x20000000;.data : {*(.data*)}.bss (NOLOAD) : {*(.bss*) *(COMMON)} .model_evidence 0x20080000 (NOLOAD) : {*(.model_evidence)} __hex_dma_start = 0x20000000;__hex_dma_end = '+hex(0x20000000+row['ramBytes'])+';}\n',encoding='utf-8')
   elf=folder/'model.elf';run([gcc,*flags,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,-e,run_fixture_contracts','-Wl,--undefined=hex_stm32_smoke_run','-T',ld,*objects,'-Wl,--start-group','-lc','-lm','-lgcc','-lnosys','-Wl,--end-group','-o',elf],folder/'link.log')
   m=ArmMachine(a.llvm_bin,elf,stack_top=0x20000000+row['ramBytes'],flash_bytes=a.model_flash_bytes)
   m.cpu.mem_unmap(0x20000000+row['ramBytes'],0x80000-row['ramBytes'])
   for address,length in [(0x40000000,0x30000),(0x48000000,0x10000),(0x50000000,0x10000),(0x58000000,0x30000),(0xe0000000,0x100000)]:m.cpu.mem_map(address,length)
   def uart_write(cpu,access,address,size,value,state):
    target=int.from_bytes(cpu.mem_read(m.symbols['model_uart_tx_register'],4),'little')
    if target and address==target:
     count=int.from_bytes(cpu.mem_read(m.symbols['model_uart_count'],4),'little');read=int.from_bytes(cpu.mem_read(m.symbols['model_uart_read'],4),'little');capacity=m.sizes['model_uart_bytes'];assert 0<=count-read<capacity,'UART model ring overflow'
     cpu.mem_write(m.symbols['model_uart_bytes']+count%capacity,bytes([value&255]));cpu.mem_write(m.symbols['model_uart_count'],(count+1).to_bytes(4,'little'))
   m.cpu.hook_add(UC_HOOK_MEM_WRITE,uart_write,begin=0x40000000,end=0x4002ffff)
   result=m.call('run_fixture_contracts');assert result==0,(name,configuration,entry,'native contract',result)
   low=[m.stack_top];hook=m.cpu.hook_add(UC_HOOK_CODE,lambda cpu,address,size,user:low.__setitem__(0,min(low[0],cpu.reg_read(UC_ARM_REG_SP))))
   for iteration in range(a.managed_repeats):
    result=m.call('hex_stm32_smoke_run');status=int.from_bytes(m.cpu.mem_read(m.symbols['hex_stm32_smoke_status'],4),'little');assert result==255 and status==0,(name,configuration,entry,iteration,result,status)
    if iteration==0:m.cpu.hook_del(hook)
   peak=m.stack_top-low[0];reservation=(10240 if family=='G0' else 12288) if configuration=='Debug' else 8192;assert peak<=reservation,(name,configuration,entry,'model stack exceeds firmware reservation',peak)
   globals_end=max(m.symbols[n]+size for n,size in m.sizes.items() if size and 0x20000000<=m.symbols[n]<m.stack_top)
   assert globals_end+reservation<=m.stack_top,(name,configuration,entry,'model globals overlap reserved stack',globals_end,reservation)
   checks.append({'board':name,'configuration':configuration,'entry':entry,'result':'pass','managedExecutions':a.managed_repeats,'nativeContracts':True,'realHalTypes':True,'vendorHalBodiesExecuted':False,'firstInvocationModelStackBytes':peak});print('PASS',name,configuration,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'maxMethods':a.max_methods,'modelFlashBytes':a.model_flash_bytes,'requestedManagedRepeats':a.managed_repeats,'hardwareValidated':False,'modelScope':'CPU execution, generated production BSPs, SDK doubles; no electrical/IRQ timing emulation','checks':checks},indent=2)+'\n',encoding='utf-8')
