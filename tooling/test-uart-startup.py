"""Run production Pico SDK application startup against SDK doubles, never hardware."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','assembly']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--reference',type=Path,action='append',default=[])
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);(out/'pico').mkdir(exist_ok=True)
(out/'pico/stdlib.h').write_text('#include "pico/platform.h"\n')
(out/'hardware').mkdir(exist_ok=True)
for name in ['uart','irq']:(out/('hardware/'+name+'.h')).write_text('#include "uart_sdk.h"\n')
(out/'pico/time.h').write_text('#include "uart_sdk.h"\n')
(out/'board_config.h').write_text('#include "nilframework_rp2354_devices.h"\n#define HEX_BOARD_GPIO_COUNT 48\n#define HEX_BOARD_ALLOWED_PINS UINT64_C(3)\nextern const HexRpDevicesConfig hex_board_devices_config;\n')
bridge=out/'startup.c';bridge.write_text('''#include "nilframework_runtime.h"
#include "board_config.h"
const HexRpDevicesConfig hex_board_devices_config={.allowed_pins=HEX_BOARD_ALLOWED_PINS,.spi={{-1,-1,-1},{-1,-1,-1}},.i2c={{-1,-1,0},{-1,-1,0}},.spi_timeout_us=1000,.i2c_timeout_us=1000};
extern void model_loopback(int);
extern int hex_app_run_once(void);extern volatile int hex_app_status;extern HaContext hex_app_context;
void abort(void){__builtin_trap();}
int run_startup(void){model_loopback(1);for(int i=0;i<3;i++){int r=hex_app_run_once();if(r!=255||hex_app_status)return 1;if(ha_collect(&hex_app_context)!=HA_OK)return 2;}model_loopback(0);return 0;}
''')
a.sanitize=True;a.native_flags=['-DNILFRAMEWORK_RP2354=1','-DNUM_BANK0_GPIOS=48','-DNILFRAMEWORK_CONFIGURED_BOARD=1','-DHA_APP_UART=1','-DHA_APP_HEAP_BYTES=8192','-DHA_APP_STRESS_GC=1',*['-I'+str(x) for x in [out,REPO/'tests/uart',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/'sdk/app_main.c',bridge,REPO/'samples/UartLoopback/BoardUart.c',REPO/'tests/uart/board.c',REPO/'tests/uart/sdk.c',REPO/'tests/pico_devices/dma_model.c',REPO/'framework/native/uart.c',*[REPO/('platforms/rp2354/devices/'+name+'.c') for name in ['devices','uart','async','async_managed','callbacks']]]
checks=[]
for opt in ['0','2']:
 folder=out/('O'+opt);folder.mkdir(exist_ok=True);ir=folder/'Startup.ll'
 run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',a.assembly,'NilFramework.Samples.UartLoopback.Program.Run',ir,'--objects=arm32',*['--reference='+str(r) for r in a.reference],*(['--optimize'] if opt=='2' else [])],folder/'aot.log')
 checks.append(model(a,folder,ir,native,entry='run_startup',arch='arm',opt=opt))
 print('PASS production Pico application startup, uart init/deinit, callbacks and 8KiB heap; O'+opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'runtimeAbi':5,'managedArenaBytes':8192,'checks':checks},indent=2)+'\n')
