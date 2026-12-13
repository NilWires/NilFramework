"""Two unmodified DAC triangle periods on ARM; explicit virtual DAC provider."""
import argparse,json,os,hashlib,struct
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2,UC_ARM_REG_R1,UC_ARM_REG_R3
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','feed','snapshot']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--hal',type=Path);p.add_argument('--cmsis-core',type=Path);p.add_argument('--cmsis-device',type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples57')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('External output required')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
sources=sorted((a.snapshot/'samples/DAC/DacSample').glob('Scenario*.cs'));assert len(sources)==4
items=''.join('<Compile Include="'+str(s)+'"/>' for s in [*sources,REPO/'tests/dac/OriginalWrapper.cs'])
project=out/'DacOriginal.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+items+'<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assets=json.loads((out/'managed/obj/DacOriginal/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));reference=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 folder=out/config;folder.mkdir(exist_ok=True);ir=folder/'Dac.ll'
 run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',out/('managed/bin/DacOriginal/'+config.lower()+'/DacOriginal.dll'),'OriginalDac.Run',ir,'--objects=arm32','--resolver=shadow','--reference='+str(reference),*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
 assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
 (folder/'math.h').write_text('double pow(double,double);double exp(double);double log(double);double sqrt(double);\n')
 objects=[];native=[REPO/'framework/native/dac.c',REPO/'framework/native/math.c',REPO/'tests/dac/model.c'];sdk_flags=[]
 if a.hal:
  assert a.cmsis_core and a.cmsis_device
  (folder/'stm32f4xx_hal_conf.h').write_bytes((a.hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes())
  native=[REPO/'framework/native/dac.c',REPO/'framework/native/math.c',REPO/'framework/native/port_devices.c',REPO/'platforms/stm32/dac.c',a.hal/'Src/stm32f4xx_hal_dac.c',a.hal/'Src/stm32f4xx_hal_gpio.c',REPO/'tests/dac/stm32_hal_model.c']
  sdk_flags=['-DNILFRAMEWORK_STM32=1','-DSTM32F407xx',*['-I'+str(p) for p in [a.hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',a.cmsis_device/'Include',REPO/'platforms/stm32']]]
 for i,source in enumerate([ir,*RUNTIME,*native]):
  obj=folder/(str(i)+'.o');objects.append(obj);flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-fsanitize=undefined','-fsanitize-trap=undefined','-DDAC_ORIGINAL=1','-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'framework/native'),'-I'+str(folder),*sdk_flags]
  run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O'+('0' if config=='Debug' else '2'),'-g','-ffunction-sections','-fdata-sections',*flags,'-c',source,'-o',obj],folder/(str(i)+'.log'))
 script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Dac.elf'
 run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry='+('run_dac_hal' if a.hal else 'run_original_dac'),'--gc-sections','-o',elf,*objects,'--start-group',a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libm.a',a.arm_toolchain/'arm-none-eabi/lib/thumb/v8-m.main/nofp/libc.a',a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a','--end-group'],folder/'link.log')
 machine=ArmMachine(a.llvm_bin,elf)
 if a.hal:machine.cpu.mem_map(0x40000000,0x40000)
 machine.instruction_limit=100000000;machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);observed=[False];throws=[];values=[]
 boundary=machine.symbols['dac_sample_boundary']&~1
 def stop(cpu,address,size,data):observed[0]=True;cpu.emu_stop()
 machine.cpu.hook_add(UC_HOOK_CODE,stop,begin=boundary,end=boundary)
 if a.hal:
  address=machine.symbols['HAL_DAC_SetValue']&~1
  def written(cpu,address,size,data):
   enabled=struct.unpack('<I',cpu.mem_read(0x40007400,4))[0]&1
   if enabled:
    assert cpu.reg_read(UC_ARM_REG_R1)==0
    values.append(cpu.reg_read(UC_ARM_REG_R3))
  machine.cpu.hook_add(UC_HOOK_CODE,written,begin=address,end=address)
 for name in ['ha_exception_raise','ha_exception_throw']:
  if name in machine.symbols:
   address=machine.symbols[name]&~1
   def raised(cpu,address,size,data):throws.append(address)
   machine.cpu.hook_add(UC_HOOK_CODE,raised,begin=address,end=address)
 try:machine.call('run_dac_hal' if a.hal else 'run_original_dac')
 except AssertionError:
  if not observed[0]:raise
 def read(name):return struct.unpack('<i',machine.cpu.mem_read(machine.symbols[name],4))[0]
 assert observed[0] and not throws and (len(values)==257 if a.hal else read('dac_sample_writes')==257) and read('dac_sample_sleeps')==(257 if a.hal else 256) and read('dac_sample_bad')==0 and read('dac_sample_finished')==0 and read('dac_sample_exception')==0
 if a.hal:
  expected=[4095 if i%128==64 else ((i%128)*64 if i%128<64 else (128-i%128)*64) for i in range(257)]
  assert values==expected and struct.unpack('<I',machine.cpu.mem_read(0x40007408,4))[0]==0
  (folder/'hal-register-trace.json').write_text(json.dumps(values)+'\n')
 checks.append({'configuration' :config,'architecture':'arm','result':'pass-two-original-triangle-periods-plus-next-zero','writes':257,'delays':257 if a.hal else 256,'simulatedElapsedMs':1285 if a.hal else 1280,'managedThrows':0,'forcedGc':True,'sourcePatches':0});print('PASS',config,'original DAC triangle periods',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-source','hardwareAccessed':False,'runtimeAbi':5,'backend':('production DAC adapter/port core and actual F4 DAC/GPIO HAL source on register storage; actual newlib pow, no full clock/startup or electrical output' if a.hal else 'optional DAC core with virtual 12-bit BSP converter; actual ARM newlib pow, no MCU SDK or electrical output'),'boundary':'infinite triangle loop stopped at write 257 with channel still live; not cleanup or normal completion','sources':[{'path':str(s),'sha256':hashlib.sha256(s.read_bytes()).hexdigest()} for s in sources],'checks':checks},indent=2)+'\n')
