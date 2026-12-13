"""ESP32-C6 fixed peripheral fixture and real-IDF build. No hardware operations."""
import hashlib,json,os,subprocess,sys
from pathlib import Path
from peripheral_boards import ROOT
def render(p):
 allowed=sum(1<<n for n in [*p['gpio'],*p['spi']['pins'],*p['i2c']['pins'],p['adc']['pin'],p['pwm']['pin'],*p['uart']['pins']])
 native='''#include "nilframework_port.h"
#include "nilframework_analog.h"
#include "nilframework_uart.h"
static const HxPortConfig port={.pin_count=24,.allowed={ALLOWED},.timeout_ms=100,
 .spi={{6,7,1,NULL,80000000},{-1,-1,-1,NULL,0}},.i2c={{20,21,NULL,0},{-1,-1,NULL,0}}};
static const HexAdcRoute adc={0,0,0,NULL};
static const HexPwmRoute pwm={.pin=11,.chip=0,.channel=0,.hardware_channel=0};
static const HexUartRoute uart={.unit=1,.tx=18,.rx=19,.rts=-1,.cts=-1};
int hex_board_spi_slot(int bus){return bus==1?0:-1;}
int hex_board_i2c_slot(int bus){return bus==1?0:-1;}
static int port_ready,analog_ready,uart_ready;
int hex_board_deinit(void);
int hex_board_init(void){int e=hex_port_init(&port);if(e)return e;port_ready=1;const HexAnalogConfig a={1,&adc,1,&pwm,1,100};e=hex_analog_init(&a);if(e)goto failed;analog_ready=1;const HexUartConfig u={1,&uart,1};e=hex_uart_init(&u);if(e)goto failed;uart_ready=1;return 0;failed:return hex_board_deinit()?HX_CLEANUP:e;}
int hex_board_deinit(void){int e;if(uart_ready){e=hex_uart_deinit();if(e)return e;uart_ready=0;}if(analog_ready){e=hex_analog_deinit();if(e)return e;analog_ready=0;}if(port_ready){e=hex_port_deinit();if(e)return e;port_ready=0;}return 0;}
'''.replace('ALLOWED',str(allowed)+'u')
 fixture='namespace NilFramework.Samples.PeripheralFixture;public static partial class Program {private const int Led=2,Cs=10,Input=3,Pwm=11,SpiBus=0,I2cBus=0;}\n'
 spi=p['spi']['pins'];i2c=p['i2c']['pins'];uart=p['uart']['pins']
 native=native.replace('6,7,1,NULL',','.join(map(str,spi))+',NULL').replace('20,21,NULL',','.join(map(str,i2c))+',NULL')
 native=native.replace('adc={0,0,0,NULL}','adc={'+str(p['adc']['pin'])+',0,'+str(p['adc']['channel'])+',NULL}')
 native=native.replace('.pin=11,','.pin='+str(p['pwm']['pin'])+',').replace('.tx=18,.rx=19,','.tx='+str(uart[0])+',.rx='+str(uart[1])+',')
 fixture='using NilFramework.Hardware;\nnamespace NilFramework.Samples.PeripheralFixture;public static partial class Program {private const int Led=Pins.GPIO'+str(p['gpio'][0])+',Cs=Pins.GPIO'+str(p['gpio'][1])+',Input=Pins.GPIO'+str(p['gpio'][2])+',Pwm=Pins.GPIO'+str(p['pwm']['pin'])+',SpiBus=1,I2cBus=1;}\n'
 return {'board_config.c':native,'Fixture.cs':fixture}
def build(a,row,out,board,ir,run):
 expected='fff9895c82d744c7237be8847347bdd1b07c6643'
 if subprocess.check_output(['git','-C',str(a.esp_idf),'rev-parse','HEAD'],text=True).strip()!=expected:raise ValueError('ESP-IDF revision mismatch')
 if subprocess.check_output(['git','-C',str(a.esp_idf),'status','--porcelain','--untracked-files=no'],text=True).strip():raise ValueError('ESP-IDF tracked local changes')
 obj=out/'managed.o';run([a.llvm_bin/'clang.exe','--target=riscv32-unknown-elf','-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-Oz' if a.configuration=='Release' else '-O0','-g','-ffunction-sections','-fdata-sections','-Wno-override-module','-Wa,-L','-c',ir,'-o',obj],'llvm.log')
 project=out/'idf-project';(project/'main').mkdir(parents=True,exist_ok=True)
 network=bool(getattr(a,'network',False));tls=bool(getattr(a,'tls',False));bearssl=None
 if tls:
  if not network or not getattr(a,'application',None):raise ValueError('The TLS profile is for an application built with the network profile')
  if not getattr(a,'bearssl',None):raise ValueError('The TLS profile needs the BearSSL sources: --bearssl <checkout>')
  from bearssl_tls import pinned
  bearssl=pinned(a.bearssl)
 (project/'CMakeLists.txt').write_text('cmake_minimum_required(VERSION 3.16)\nset(NILFRAMEWORK_PERIPHERALS_ONLY ON CACHE BOOL "Peripheral profile" FORCE)\n'+('set(NILFRAMEWORK_NETWORK ON CACHE BOOL "Wi-Fi and sockets" FORCE)\n' if network else '')+('set(NILFRAMEWORK_TLS ON CACHE BOOL "TLS client" FORCE)\n' if tls else '')+'set(EXTRA_COMPONENT_DIRS "'+(ROOT/'platforms/esp32').as_posix()+'")\ninclude($ENV{IDF_PATH}/tools/cmake/project.cmake)\nidf_build_set_property(MINIMAL_BUILD ON)\nproject(nilframework_c6_peripherals)\n',encoding='utf-8')
 with (project/'CMakeLists.txt').open('a',encoding='utf-8') as f:f.write('idf_component_get_property(hex_port_component esp32 COMPONENT_LIB)\ntarget_compile_definitions(${hex_port_component} PUBLIC NILFRAMEWORK_BOARD_BUS_MAP=1)\n')
 runtime=[ROOT/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','arm_memory']]
 if getattr(a,'application',None):
  overrides={Path(x).name:Path(x) for x in a.application.get('runtimeSources',[])};runtime=[overrides.get(x.name,x) for x in runtime]
 sources=[obj,board/'board_config.c',ROOT/'samples/PeripheralFixture/esp32.c',ROOT/'framework/native/async_tasks.c',*runtime]
 if getattr(a,'application',None):
  app=a.application;startup=board/'application_main.c';startup.write_text((ROOT/'samples/PeripheralFixture/esp32.c').read_text(encoding='utf-8').replace('result==255 && ','').replace('C6 peripherals','C6 application'),encoding='utf-8')
  # The fixture collects before every allocation to find rooting errors; an application does that only when its project asks (NilFrameworkStressGc).
  if startup.read_text(encoding='utf-8').count('context.stress_gc=1;')!=1:raise ValueError('Unexpected ESP32 startup template')
  startup.write_text(startup.read_text(encoding='utf-8').replace('context.stress_gc=1;','context.stress_gc=HA_APP_STRESS_GC;'),encoding='utf-8')
  # A program that ends or fails before the host opens the serial port would otherwise look silent: the result line is repeated.
  idle='for(;;)vTaskDelay(pdMS_TO_TICKS(1000));'
  if startup.read_text(encoding='utf-8').count(idle)!=1:raise ValueError('Unexpected ESP32 startup template')
  startup.write_text(startup.read_text(encoding='utf-8').replace(idle,'for(;;){vTaskDelay(pdMS_TO_TICKS(5000));printf("NilFramework C6 application result=%d exception=%d (ended)\\n",result,exception);print_exception();}'),encoding='utf-8')
  sources[2]=startup;sources+=list(dict.fromkeys(Path(x) for x in app['sources'] if Path(x) not in sources))
  if app['entryReturnKind']=='Void':startup.write_text(startup.read_text().replace('extern int32_t ha_entry','extern void ha_entry').replace('result=ha_entry(&context);','ha_entry(&context);result=0;'),encoding='utf-8')
  startup.write_text(startup.read_text().replace('static HaContext context;','HaContext hex_app_context;\n#define context hex_app_context\n'),encoding='utf-8')
  startup.write_text(startup.read_text().replace('arena[16384]','arena['+str(app['heapBytes'])+']'),encoding='utf-8')
  if network:
   # The network services start before the managed entry point; how far they got and what memory is left is printed once.
   text=startup.read_text(encoding='utf-8');before='int result=hex_board_init();'
   if text.count(before)!=1:raise ValueError('Unexpected ESP32 startup template')
   text=text.replace(before,before+'\n int network=hex_esp32_network_start();printf("NilFramework C6 network start=%d stage=%d free_heap=%u\\n",network,hex_esp32_network_stage(),(unsigned)esp_get_free_heap_size());\n if(!result)result=network;'+('\n int tls=hex_esp32_tls_start();printf("NilFramework C6 tls start=%d\\n",tls);\n if(!result)result=tls;' if tls else ''))
   startup.write_text(text.replace('#include <stdio.h>','#include <stdio.h>\n#include "esp_system.h"\n#include "nilframework_esp32_network.h"'),encoding='utf-8')
 (project/'main/CMakeLists.txt').write_text('idf_component_register(SRCS '+' '.join('"'+s.as_posix()+'"' for s in sources)+' INCLUDE_DIRS "'+(ROOT/'runtime/include').as_posix()+'" "'+(ROOT/'framework/native').as_posix()+'" REQUIRES esp32 WHOLE_ARCHIVE)\nset_source_files_properties("'+obj.as_posix()+'" PROPERTIES EXTERNAL_OBJECT TRUE GENERATED TRUE)\ntarget_compile_options(${COMPONENT_LIB} PRIVATE -fno-strict-aliasing)\ntarget_link_options(${COMPONENT_LIB} INTERFACE -Wl,--discard-none)\n',encoding='utf-8')
 if getattr(a,'application',None):
  with (project/'main/CMakeLists.txt').open('a',encoding='utf-8') as f:
   app=a.application
   f.write('target_include_directories(${COMPONENT_LIB} PRIVATE '+' '.join('"'+Path(x).as_posix()+'"' for x in [str(Path(app['artifact']).parent),*app['includes']])+')\n')
   if app['defines']:f.write('target_compile_definitions(${COMPONENT_LIB} PRIVATE '+' '.join(app['defines'])+')\n')
   if app['archives']:f.write('target_link_libraries(${COMPONENT_LIB} PRIVATE '+' '.join('"'+Path(x).as_posix()+'"' for x in app['archives'])+')\n')
 app=getattr(a,'application',None) or {};heap_bytes=app.get('heapBytes',16384);stack_bytes=app.get('stackBytes',16384)
 (project/'sdkconfig.defaults').write_text('CONFIG_IDF_TARGET="esp32c6"\nCONFIG_ESPTOOLPY_FLASHSIZE_8MB=y\nCONFIG_COMPILER_OPTIMIZATION_SIZE=y\nCONFIG_ESP_MAIN_TASK_STACK_SIZE='+str(stack_bytes)+'\nCONFIG_ESP_CONSOLE_USB_SERIAL_JTAG=y\n'+('CONFIG_PARTITION_TABLE_CUSTOM=y\nCONFIG_PARTITION_TABLE_CUSTOM_FILENAME="partitions.csv"\nCONFIG_LWIP_SO_RCVBUF=y\n' if network else ''),encoding='utf-8')
 # A network image with TLS does not fit the 1.5 MB of the SDK's large single-application table, so the profile brings its own: 3 MB for the application.
 if network:(project/'partitions.csv').write_text('# Name, Type, SubType, Offset, Size\nnvs,data,nvs,0x9000,0x6000\nphy_init,data,phy,0xf000,0x1000\nfactory,app,factory,0x10000,0x300000\n',encoding='utf-8')
 # CONFIG_LWIP_SO_RCVBUF: Socket.Available and DataAvailable of a TLS stream ask the stack how much has arrived, and it counts only with this option.
 # idf.py refuses to run when it sees an MSYS shell (Git Bash), and exits without an error code.
 env=os.environ.copy();env.pop('MSYSTEM',None);env.update(IDF_PATH=str(a.esp_idf),IDF_TOOLS_PATH=str(a.idf_tools.parent if a.idf_tools.name=='tools' else a.idf_tools),IDF_PYTHON_ENV_PATH=str(a.idf_python.parent.parent),IDF_TARGET='esp32c6',PYTHONUTF8='1',ESP_IDF_VERSION='6.1')
 bins=[a.idf_python.parent,*[p.parent for pattern in ['**/riscv32-esp-elf-gcc.exe','**/cmake.exe','**/ninja.exe'] for p in a.idf_tools.glob(pattern)]];env['PATH']=os.pathsep.join(map(str,bins))+os.pathsep+env['PATH']
 if network:env['NILFRAMEWORK_NETWORK']='1'
 if tls:env.update(NILFRAMEWORK_TLS='1',NILFRAMEWORK_BEARSSL_ROOT=str(bearssl))
 rom=list(a.idf_tools.glob('esp-rom-elfs/*/esp32c6_rev0_rom.elf'))
 if rom:env['ESP_ROM_ELF_DIR']=str(rom[-1].parent)
 fw=out/'firmware';run([a.idf_python,a.esp_idf/'tools/idf.py','-C',project,'-B',fw,'build'],'idf.log',env)
 if getattr(a,'application',None):run([sys.executable,ROOT/'tooling/bind-debug-map.py','--map',ir.with_suffix('.nilframework.json'),'--elf',fw/'nilframework_c6_peripherals.elf','--output',fw/'nilframework_c6_peripherals.nilframework.json'],'bind-map.log')
 run([a.idf_python,'-m','esp_idf_size','--format','json2',fw/'nilframework_c6_peripherals.map'],'size.json',env)
 size=json.loads((out/'size.json').read_text(encoding='utf-8'));binary=fw/'nilframework_c6_peripherals.bin'
 report={'result':'pass','runtimeAbi':5,'board':a.board,'workload':a.workload,'realSdkLinked':True,'hardwareValidated':False,'flashed':False,'flashAppBytes':binary.stat().st_size,'flashAppPartitionBytes':0x300000 if network else 0x100000,'staticRamIncludingIramBytes':sum(x['used'] for x in size['layout'] if 'RAM' in x['name']),'heapBytesIncluded':heap_bytes,'dynamicMainStackBytes':stack_bytes,'binarySha256':hashlib.sha256(binary.read_bytes()).hexdigest(),'sdkCommit':expected}
 if a.run_model:
  gcc=next(a.idf_tools.glob('**/riscv32-esp-elf-gcc.exe'))
  run([sys.executable,ROOT/'tooling/test-peripheral-boards.py','--boards',a.board,'--configurations',a.configuration,'--output',out/'models','--llvm-bin',a.llvm_bin,'--riscv-gcc',gcc,'--dotnet',a.dotnet],'models.log')
  report['models']=str(out/'models/report.json')
 (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
