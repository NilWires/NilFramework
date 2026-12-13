"""Original ESP32 PwmLed and ServoMotor entries, production adapters and SDK doubles."""
import argparse,json,struct,re
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--projects',nargs='*',help='Selected original project paths; default PwmLed/ServoMotor')
p.add_argument('--i2c-fast-fixture',action='store_true',help='Board fixture advertises I2C FastMode, matching the selected Master sample')
p.add_argument('--board-bus-map',action='store_true',help='Fixture maps NF public bus IDs 1/2 to slots 0/1')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
r=json.loads(a.report.read_text())
if r['result']!='complete' or r.get('platform')!='ESP32':p.error('Completed ESP32 corpus report required')
out.mkdir(parents=True,exist_ok=True);sdk=out/'sdk'
for name in ['esp_adc/adc_oneshot.h','driver/ledc.h','driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_timer.h','esp_rom_sys.h','freertos/FreeRTOS.h','freertos/task.h']:
 path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "analog_sdk.h"\n')
flags=['-DNILFRAMEWORK_ESP32=1',*['-I'+str(x) for x in [sdk,REPO/'runtime/include',REPO/'tests/analog',REPO/'tests/ports',REPO/'framework/native',a.arm_toolchain/'arm-none-eabi/include']]]
if r.get('componentModel'):flags+=['-DSAMPLE_COMPONENT=1']
if a.i2c_fast_fixture:flags+=['-DSAMPLE_I2C_FAST_FIXTURE=1']
if a.board_bus_map:flags+=['-DNILFRAMEWORK_BOARD_BUS_MAP=1']
sources=[*RUNTIME,REPO/'tests/samples-repository/esp_analog_board.c',REPO/'tests/analog/sdk.c',REPO/'framework/native/analog.c',REPO/'framework/native/port_devices.c',REPO/'framework/native/math.c',REPO/'platforms/esp32/devices.c',REPO/'platforms/esp32/analog.c'];objects=[]
for i,source in enumerate(sources):
 obj=out/(str(i)+'.o');objects.append(obj)
 run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O2','-g','-std=c11','-ffreestanding','-fno-builtin','-ffunction-sections','-fdata-sections','-Wall','-Wextra','-Werror',*flags,'-c',source,'-o',obj],out/(str(i)+'.log'))
checks=[]
for row in r['checks']:
 selected=a.projects or ['samples/Beginner/PwmLed/4-PwmLed.nfproj','samples/Beginner/ServoMotor/6-ServoMotor.nfproj']
 if row['project'] not in selected:continue
 assert row['status']=='arm-object-pass',row
 component=row.get('component');kind=component or ('Servo' if '/ServoMotor/' in row['project'] else 'Buzzer' if '/Buzzer/' in row['project'] else 'Am2320' if '/TempHumI2c/' in row['project'] else 'Master' if '/I2cMasterDevice/' in row['project'] else 'PWM');folder=out/(kind+'-'+row['configuration']);folder.mkdir(exist_ok=True)
 script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Sample.arm.elf'
 mathlib=a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp'
 run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=run_esp_sample','--gc-sections','-o',elf,Path(row['log']).parent/'Probe.o',*objects,'--start-group',a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a',mathlib/'libm.a',mathlib/'libc.a','--end-group'],folder/'link.log')
 machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=100000000;machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
 observed=[False]
 def stop(cpu,addr,size,data):observed[0]=True;cpu.emu_stop()
 if not component:
  boundary=machine.symbols['sample_esp_boundary']&~1
  machine.cpu.hook_add(UC_HOOK_CODE,stop,begin=boundary,end=boundary)
 try:machine.call('run_esp_sample')
 except AssertionError:
  if not observed[0]:raise
 def read(name,n=1):return list(struct.unpack('<'+'i'*n,machine.cpu.mem_read(machine.symbols[name],4*n)))
 count=read('sample_sleeps')[0];finished=read('sample_finished')[0];exception=read('sample_exception')[0];levels=read('sample_levels',count)
 if component:
  assert finished==1 and exception==0 and read('sample_component_result')[0]==255 and read('sample_cleanup')[0]==0 and read('sample_i2c_bad')[0]==0,(finished,exception,read('sample_component_result'),read('sample_cleanup'))
  result='verified-upstream-negative-temperature incompatibility' if component=='UpstreamNegative' else 'pass AM2320 '+component+'; valid data, malformed-frame recovery and cleanup'
 elif kind=='PWM':
  assert count==202 and finished==0 and exception==0,(count,finished,exception)
  assert read('sample_delays',count)==[20]*count and read('sample_active',count)==[1]*count
  assert levels[0]==levels[-1]==0 and levels[100]==levels[101]==1024
  assert all(a<b for a,b in zip(levels[:100],levels[1:101])) and all(a>b for a,b in zip(levels[101:-1],levels[102:]))
  result='pass-bounded-original-cycle; infinite Main not completed'
 elif kind=='Servo':
  assert count==30 and finished==1 and exception==13 and read('sample_cleanup')[0]==0,(count,finished,exception,read('sample_cleanup'))
  assert read('sample_delays',count)==[1000]*count and levels==[46,77,108]*10 and read('sample_active',count)==[1]*count
  result='pass-30-original-servo-positions; terminal Sleep(Infinite) unsupported; resources closed'
 elif kind=='Buzzer':
  program=next(f for m in r['projects'] if m['project']==row['project'] for f in m['sources'] if f.endswith('/Program.cs'))
  generated=next(m['generatedProject'] for m in r['projects'] if m['project']==row['project'])
  import xml.etree.ElementTree as ET
  source=next(Path(n.get('Include')) for n in ET.parse(generated).getroot().iter('Compile') if n.get('Include').replace('\\','/').endswith(program))
  notes=re.findall(r'new NoteElement\(Note\.(\w+), Octave.Fourth, Duration\.(\w+)\)',source.read_text(encoding='utf-8'))
  assert notes
  # The original TransposeSequence mutates the shared NoteElement instances;
  # both performances are consequently octave three. Preserve that observation.
  frequencies={'C':130,'D':146,'E':164,'F':174,'G':196,'A':220};durations={'Quarter':4,'Half':2,'Eighth':8}
  expected_delays=[];expected_frequencies=[]
  for note,duration in notes*2:
   ms=2400//durations[duration];expected_delays += [int(ms*0.7),int(ms*0.3)];expected_frequencies += [frequencies[note]]*2
  assert count==len(expected_delays) and finished==1 and exception==13 and read('sample_cleanup')[0]==0,(count,finished,exception)
  assert read('sample_delays',count)==expected_delays and read('sample_frequency',count)==expected_frequencies and read('sample_active',count)==[1,0]*(len(notes)*2)
  result='pass-two-original-melodies; upstream shared-note transposition preserved; terminal parking unsupported; resources closed'
 elif kind=='Master':
  assert a.i2c_fast_fixture and observed[0] and finished==0 and exception==0 and read('sample_i2c_bad')[0]==0 and read('sample_master_reads')[0]==3
  assert count==3 and read('sample_delays',count)==[1000]*3,(count,read('sample_delays',count))
  result='pass-three-original-I2C-master-cycles; command 22 / BE EF peer fixture, infinite Main observed only'
 else:
  assert observed[0] and finished==0 and exception==0 and read('sample_i2c_bad')[0]==0 and read('sample_i2c_reads')[0]==3,(observed,finished,exception,read('sample_i2c_bad'),read('sample_i2c_reads'),count)
  assert count==12 and read('sample_delays',count)==[10,1,1000,500]*3,(count,read('sample_delays',count))
  result='pass-three-original-AM2320-I2C-cycles; valid CRC fixture, infinite Main observed only'
 check={'project':row['project'],'configuration':row['configuration'],'sourcePatches':0,'component':component,'result':result,'backend':'production ESP32 routing/LEDC/port adapters, synthetic SDK/time; CPU ARM model, not an ESP chip emulator','sleeps':count,'pwmLevels':levels,'exceptionKind':exception,'forcedGc':True};checks.append(check);print(kind,row['configuration'],result,flush=True)
assert len(checks)==(len(r['checks']) if r.get('componentModel') else 2*len(a.projects or ['PWM','Servo']))
(out/'report.json').write_text(json.dumps({'result':'pass-selected-original-oracles','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
