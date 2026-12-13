"""Unchanged Samples ADC/PWM entries through production RP adapter and SDK doubles; no hardware."""
import argparse,json,struct
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--projects',nargs='*',help='Selected ADC/PWM/SPI original projects')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);r=json.loads(a.report.read_text());checks=[]
sdk=out/'sdk'
for name in ['hardware/adc.h','hardware/pwm.h']:
    path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "analog_sdk.h"\n')
flags=['-DNILFRAMEWORK_RP2354=1','-DNUM_BANK0_GPIOS=48',*['-I'+str(x) for x in [sdk,REPO/'runtime/include',REPO/'tests/analog',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[*RUNTIME,REPO/'tests/samples-repository/analog_board.c',REPO/'tests/analog/sdk.c',REPO/'framework/native/analog.c',*[REPO/('platforms/rp2354/devices/'+n+'.c') for n in ['devices','analog','async','async_managed']],REPO/'tests/pico_devices/dma_model.c']
objects=[]
for i,source in enumerate(native):
    obj=out/(str(i)+'.o');objects.append(obj)
    run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O2','-g','-std=c11','-ffreestanding','-fno-builtin','-ffunction-sections','-fdata-sections','-Wall','-Wextra','-Werror',*flags,'-c',source,'-o',obj],out/(str(i)+'.log'))
for check in r['checks']:
    if check['project'] not in (a.projects or ['samples/ADC/ADC.nfproj','samples/PWM/System.Device.Pwm/PwmSample.nfproj']) or check['status']!='arm-object-pass':continue
    kind='SPI' if '/SPI/' in check['project'] else 'PWM' if '/PWM/' in check['project'] else 'ADC';folder=out/(kind+'-'+check['configuration']);folder.mkdir(exist_ok=True)
    script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Sample.arm.elf'
    run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=run_sdk_sample','--gc-sections','-o',elf,Path(check['log']).parent/'Probe.o',*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],folder/'link.log')
    machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=10000000;machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
    boundary=machine.symbols['sample_sdk_boundary']&~1
    def hook(cpu,address,size,data):
        if address==boundary:cpu.emu_stop()
    machine.cpu.hook_add(UC_HOOK_CODE,hook)
    try:machine.call('run_sdk_sample')
    except AssertionError as error:
        if 'instruction limit exceeded' not in str(error):raise
    def read(name,n=1):return list(struct.unpack('<'+'i'*n,machine.cpu.mem_read(machine.symbols[name],4*n)))
    finished=read('sample_sdk_finished')[0];exception=read('sample_sdk_exception')[0];sleeps=read('sample_sdk_sleeps')[0]
    record={'project':check['project'],'configuration':check['configuration'],'sourcePatches':0,'backend':'production RP2354 adapter; SDK doubles; no real SDK/IRQ timing','exceptionKind':exception,'sleeps':sleeps,'finished':finished}
    if kind=='SPI':
        frames=[(42,8),(84,8),(4200,16),(8432,16),(42,8)]+[(0,8)]*2+[(0,16)]*4+[(0,8)]+[(0xaa,8),(0xbb,8),(0xcc,8),(0x42,8),(0xaabc,16),(0x00bb,16),(0xcc00,16),(0x4242,16)]
        expected=[int(format(value,'0'+str(bits)+'b')[::-1],2) for value,bits in frames]
        actual=read('sample_spi_wire',20)
        assert finished==1 and exception==13 and read('sample_spi_count')[0]==20 and actual==expected,(finished,exception,actual,expected)
        assert read('sample_spi_fault')[0]==0 and read('sample_spi_bits')[0]==16 and read('sample_spi_cpol')[0]==1 and read('sample_spi_cpha')[0]==0 and read('sample_spi_cs')[0]==1
        record.update(result='pass-original-SPI-wire-protocol; terminal parking unsupported',spiWire=actual,oracle='20 exact LSB-first mixed 8/16-bit wire words, mode2, CS released; original infinite parking unsupported')
    elif kind=='PWM':
        levels=read('sample_sdk_level',40);assert sleeps==40 and exception==0 and finished==0 and read('sample_sdk_delay',40)==[50]*40 and read('sample_sdk_running',40)==[1]*40
        assert all(x<y for x,y in zip(levels[:18],levels[1:19])) and max(levels)>levels[0] and min(levels[20:])<max(levels),levels
        record.update(result='pass-bounded-behavior',pwmLevels=levels,oracle='40 active PWM samples; 50ms delays; ascending then descending duty')
    else:
        assert finished==1 and exception==12 and sleeps==0,(finished,exception,sleeps)
        record.update(result='pass-safety-rejection; sample-not-compatible',oracle='unchanged sample opens ADC channel0 twice; production exclusive acquisition rejects duplicate before channel8')
    checks.append(record);print(kind,check['configuration'],record['result'],flush=True)
assert len(checks)==2*len(a.projects or ['ADC','PWM'])
(out/'report.json').write_text(json.dumps({'result':'pass-selected-oracles','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
