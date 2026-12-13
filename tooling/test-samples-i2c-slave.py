"""Run original Slave sample against a timed native peer, retaining production IRQ code."""
import argparse,json,struct
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('External output required')
r=json.loads(a.report.read_text());name='samples/I2C/I2cMasterSlave/I2cSlaveDevice/I2cSlaveDevice.nfproj'
if r['result']!='complete' or r.get('platform')!='ESP32':p.error('Completed ESP32 corpus report required')
out.mkdir(parents=True,exist_ok=True);sdk=out/'sdk'
for h in ['esp_adc/adc_oneshot.h','driver/ledc.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
 f=sdk/h;f.parent.mkdir(parents=True,exist_ok=True);f.write_text('#include "analog_sdk.h"\n')
flags=['-DNILFRAMEWORK_ESP32=1','-DNILFRAMEWORK_BOARD_BUS_MAP=1','-DMODEL_SLAVE_SAMPLE=1',*['-I'+str(p) for p in [sdk,REPO/'runtime/include',REPO/'framework/native',REPO/'tests/analog',REPO/'tests/ports']]]
native=[*RUNTIME,REPO/'tests/analog/sdk.c',REPO/'tests/i2c-slave/bridge.c',REPO/'tests/i2c-slave/sdk.c',REPO/'framework/native/analog.c',REPO/'framework/native/port_devices.c',REPO/'platforms/esp32/analog.c',REPO/'platforms/esp32/devices.c',REPO/'platforms/esp32/i2c_slave.c'];objects=[]
for i,source in enumerate(native):
 obj=out/(str(i)+'.o');objects.append(obj)
 run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O2','-g','-std=c11','-ffreestanding','-fno-builtin','-ffunction-sections','-fdata-sections','-Wall','-Wextra','-Werror',*flags,'-c',source,'-o',obj],out/(str(i)+'.log'))
checks=[]
for row in r['checks']:
 if row['project']!=name:continue
 assert row['status']=='arm-object-pass',row
 folder=out/row['configuration'];folder.mkdir(exist_ok=True);script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Slave.arm.elf'
 run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=run_slave_sample','--gc-sections','-o',elf,Path(row['log']).parent/'Probe.o',*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],folder/'link.log')
 machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=100000000;machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);observed=[False];throws=[]
 boundary=machine.symbols['slave_peer_boundary']&~1
 def stop(cpu,address,size,data):observed[0]=True;cpu.emu_stop()
 machine.cpu.hook_add(UC_HOOK_CODE,stop,begin=boundary,end=boundary)
 for symbol in ['ha_exception_raise','ha_exception_throw']:
  if symbol in machine.symbols:
   address=machine.symbols[symbol]&~1
   def raised(cpu,address,size,data):throws.append(address)
   machine.cpu.hook_add(UC_HOOK_CODE,raised,begin=address,end=address)
 try:machine.call('run_slave_sample')
 except AssertionError:
  if not observed[0]:raise
 def read(symbol):return struct.unpack('<i',machine.cpu.mem_read(machine.symbols[symbol],4))[0]
 assert observed[0] and not throws and read('slave_sample_finished')==0 and read('slave_sample_exception')==0 and read('slave_peer_commands')==3 and read('slave_peer_replies')==3 and read('slave_peer_bad')==0
 checks.append({'project':name,'configuration':row['configuration'],'sourcePatches':0,'result':'pass-three-original-slave-cycles; infinite Main observed only','backend':'production ESP-IDF v2 slave and shared port; SDK/peer doubles, ARM CPU model','commands':3,'replies':3,'managedThrows':0,'forcedGc':True});print('PASS',row['configuration'],'three original slave cycles, no hidden caught exceptions',flush=True)
assert len(checks)==2
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-source','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
