"""Build-only ESP32-C3/C6 and STM32F407 DevicesDemo. Never flashes or opens a port."""
import argparse,json,os,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for name in ('output','llvm-bin','arm-toolchain','stm32-hal','cmsis-core','cmsis-device','esp-idf','idf-python','idf-tools'):p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--esp-chip',choices=['esp32c3','esp32c6'],default='esp32c3');p.add_argument('--heap-bytes',type=int,default=4096);p.add_argument('--dotnet',required=True);p.add_argument('--target',choices=['stm32','esp32','all'],default='all');a=p.parse_args()
if a.heap_bytes<2048 or a.heap_bytes%16: p.error('--heap-bytes must be >= 2048 and aligned to 16 bytes')
repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
runtime=['heap','strings','exceptions','handles','statics','unwind','delegates','arm_memory']
def run(cmd,log,env=None):
 with log.open('w',encoding='utf-8') as f:r=subprocess.run(list(map(str,cmd)),stdout=f,stderr=subprocess.STDOUT,env=env)
 if r.returncode:raise RuntimeError(str(log)+'\n'+log.read_text(encoding='utf-8',errors='replace')[-4500:])
def includes(paths):return sum((['-I',str(p)] for p in paths),[])
run([a.dotnet,'build',repo/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
for target in (['stm32','esp32'] if a.target=='all' else [a.target]):
 folder=out/target;folder.mkdir(exist_ok=True);platform='STM32' if target=='stm32' else 'ESP32';cs=4 if target=='stm32' else 7
 (folder/'Demo.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>{platform}</NilFrameworkPlatform><NilFrameworkEspTarget>{a.esp_chip}</NilFrameworkEspTarget><DefineConstants>NILFRAMEWORK_APP_CONFIG</DefineConstants><NoWarn>0436;8632</NoWarn></PropertyGroup><Import Project="{(repo/"framework/compatibility/nanoframework/NilFramework.nanoFramework.props").as_posix()}"/><ItemGroup><Compile Include="{(repo/"samples/DevicesDemo/Program.cs").as_posix()}"/><Compile Include="{(repo/"samples/TargetDevices/Settings.cs").as_posix()}"/></ItemGroup></Project>',encoding='utf-8')
 run([a.dotnet,'build',folder/'Demo.csproj','-c','Release','--nologo'],folder/'managed.log')
 run([a.dotnet,repo/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',folder/'bin/Release/net10.0/Demo.dll','NilFramework.Samples.DevicesDemo.Program.Main',folder/'Demo.ll','--objects=arm32'],folder/'aot.log')
 flags=['--target=arm-none-eabi','-mcpu=cortex-m4','-mthumb','-mfloat-abi=soft'] if target=='stm32' else ['--target=riscv32-unknown-elf','-march=rv32imc_zicsr_zifencei','-mabi=ilp32']
 run([a.llvm_bin/'clang.exe',*flags,'-Oz','-ffunction-sections','-fdata-sections','-Wno-override-module','-c',folder/'Demo.ll','-o',folder/'Demo.o'],folder/'llvm.log')
 if target=='stm32':
  gcc=a.arm_toolchain/'bin/arm-none-eabi-gcc.exe';(folder/'stm32f4xx_hal_conf.h').write_bytes((a.stm32_hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes())
  common=['-mcpu=cortex-m4','-mthumb','-mfloat-abi=soft','-Os','-flto','-ffunction-sections','-fdata-sections','-fno-strict-aliasing','-DNILFRAMEWORK_STM32=1','-DSTM32F407xx','-DHEX_TARGET_HEAP_BYTES='+str(a.heap_bytes),*includes([folder,repo/'framework/native',repo/'runtime/include',a.stm32_hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',a.cmsis_device/'Include'])]
  sources=[repo/'samples/TargetDevices/stm32/main.c',repo/'samples/TargetDevices/profile.c',repo/'platforms/stm32/devices.c',repo/'framework/native/port_devices.c',repo/'framework/native/port_async_managed.c',*[repo/('runtime/src/'+s+'.c') for s in runtime],a.cmsis_device/'Source/Templates/system_stm32f4xx.c',a.cmsis_device/'Source/Templates/gcc/startup_stm32f407xx.s',*[a.stm32_hal/('Src/stm32f4xx_hal'+s+'.c') for s in ('','_cortex','_gpio','_dma','_spi','_i2c','_rcc','_rcc_ex','_flash','_flash_ex','_pwr')]]
  objects=[folder/'Demo.o']
  for j,source in enumerate(sources):
   obj=folder/(str(j)+'.o');run([gcc,*common,'-c',source,'-o',obj],folder/(str(j)+'.log'));objects.append(obj)
  elf=folder/'nilframework-stm32f407.elf'
  run([gcc,*common,'-nostartfiles','--specs=nosys.specs','-Wl,--gc-sections','-Wl,-Map='+str(folder/'firmware.map'),'-T',repo/'samples/TargetDevices/stm32/flash.ld',*objects,'-o',elf],folder/'link.log')
  run([a.arm_toolchain/'bin/arm-none-eabi-objcopy.exe','-O','binary',elf,folder/'firmware.bin'],folder/'objcopy.log')
  size=subprocess.check_output([str(a.arm_toolchain/'bin/arm-none-eabi-size.exe'),str(elf)],text=True).splitlines()[-1].split();text,data,bss=map(int,size[:3]);report={'target':'STM32F407','flashLoadBytes':text+data,'staticRamBytes':data+bss,'reservedStackBytes':8192,'managedArenaBytesIncluded':a.heap_bytes,'firmwareBinBytes':(folder/'firmware.bin').stat().st_size,'hardwareValidated':False}
  (folder/'size.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(report,flush=True)
 else:
  project=folder/'project';(project/'main').mkdir(parents=True,exist_ok=True)
  (project/'CMakeLists.txt').write_text(f'cmake_minimum_required(VERSION 3.16)\nset(EXTRA_COMPONENT_DIRS "{(repo/"platforms/esp32").as_posix()}")\ninclude($ENV{{IDF_PATH}}/tools/cmake/project.cmake)\nidf_build_set_property(MINIMAL_BUILD ON)\nproject(nilframework_{a.esp_chip})\n',encoding='utf-8')
  src=[repo/'samples/TargetDevices/esp32/main.c',repo/'samples/TargetDevices/profile.c',*[repo/('runtime/src/'+s+'.c') for s in runtime],folder/'Demo.o']
  (project/'main/CMakeLists.txt').write_text('idf_component_register(SRCS '+' '.join('"'+p.as_posix()+'"' for p in src)+' INCLUDE_DIRS "'+(repo/'runtime/include').as_posix()+'" REQUIRES esp32 WHOLE_ARCHIVE)\nset_source_files_properties("'+(folder/'Demo.o').as_posix()+'" PROPERTIES EXTERNAL_OBJECT TRUE GENERATED TRUE)\ntarget_compile_definitions(${COMPONENT_LIB} PRIVATE HEX_TARGET_HEAP_BYTES='+str(a.heap_bytes)+')\n',encoding='utf-8')
  (project/'sdkconfig.defaults').write_text('CONFIG_IDF_TARGET="'+a.esp_chip+'"\nCONFIG_ESP_MAIN_TASK_STACK_SIZE=16384\nCONFIG_ESPTOOLPY_FLASHSIZE_4MB=y\nCONFIG_COMPILER_OPTIMIZATION_SIZE=y\n',encoding='utf-8')
  env=os.environ.copy();env.update(IDF_PATH=str(a.esp_idf),IDF_TOOLS_PATH=str(a.idf_tools.parent if a.idf_tools.name=="tools" else a.idf_tools),IDF_PYTHON_ENV_PATH=str(a.idf_python.parent.parent),IDF_TARGET=a.esp_chip,PYTHONUTF8='1',ESP_IDF_VERSION='6.1')
  bins=[a.idf_python.parent,*[p.parent for pattern in ('**/riscv32-esp-elf-gcc.exe','**/cmake.exe','**/ninja.exe') for p in a.idf_tools.glob(pattern)]];roms=list(a.idf_tools.glob('esp-rom-elfs/*/'+a.esp_chip+'_rev0_rom.elf'));env['ESP_ROM_ELF_DIR']=str(roms[-1].parent) if roms else ''
  env['PATH']=';'.join(map(str,bins))+';'+env['PATH']
  run([a.idf_python,a.esp_idf/'tools/idf.py','-C',project,'-B',folder/'firmware','build'],folder/'idf.log',env)
  fw=folder/'firmware'
  run([a.idf_python,'-m','esp_idf_size','--format','json2',fw/('nilframework_'+a.esp_chip+'.map')],folder/'idf-size.json',env)
  layout=json.loads((folder/'idf-size.json').read_text(encoding='utf-8'))
  report={'target':'ESP32-C6' if a.esp_chip=='esp32c6' else 'ESP32-C3','appImageBytes':(fw/('nilframework_'+a.esp_chip+'.bin')).stat().st_size,'bootloaderBytes':(fw/'bootloader/bootloader.bin').stat().st_size,'partitionTableBytes':(fw/'partition_table/partition-table.bin').stat().st_size,'staticRamIncludingIramBytes':sum(x['used'] for x in layout['layout'] if 'RAM' in x['name']),'managedArenaBytesIncluded':a.heap_bytes,'mainTaskStackDynamicBytes':16384,'i2cWorkerStackDynamicBytes':3072,'hardwareValidated':False,'idfVersion':'6.1'}
  (folder/'size.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(report,flush=True)
