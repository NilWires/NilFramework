"""Execute production journal/family Flash adapters with real HAL types and SDK doubles."""
import argparse,json,struct,sys,subprocess
from pathlib import Path
from interop_models import REPO,run
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin','vendor-root','cmsis-core','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);rows=[];lock=json.loads((REPO/'tooling/stm32-family-lock.json').read_text())
for family,chips,cpu in [('G0',['STM32G071xx'],'cortex-m0plus'),('G4',['STM32G431xx','STM32G491xx','STM32G474xx'],'cortex-m4'),('H7',['STM32H723xx'],'cortex-m7')]:
 item=next(x for x in lock['families'] if x['family']==family);hal=a.vendor_root/item['hal']['directory'];device=a.vendor_root/item['device']['directory']
 for key,path in [('hal',hal),('device',device)]:assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==item[key]['commit']
 for chip in chips:
  for opt in ['0','2']:
   folder=out/(chip+'-O'+opt);folder.mkdir(exist_ok=True);stem='stm32'+family.lower()+'xx';(folder/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes());objects=[]
   flags=['--target=arm-none-eabi','-mcpu='+cpu,'-mthumb','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-g','-O'+opt,'-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+chip]
   flags+=['-I'+str(x) for x in [folder,hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include',a.arm_toolchain/'arm-none-eabi/include',REPO/'framework/native']]
   for i,source in enumerate(['platforms/stm32/settings.c','framework/native/settings.c','tests/settings/family_hal_model.c','runtime/src/memory.c','runtime/src/arm_memory.c']):
    obj=folder/(str(i)+'.o');objects.append(obj);run([a.llvm_bin/'clang.exe',*flags,'-c',REPO/source,'-o',obj],folder/(str(i)+'.log'))
   lib=run([a.arm_toolchain/'bin/arm-none-eabi-gcc.exe','-mcpu='+cpu,'-mthumb','-print-libgcc-file-name'],folder/'libgcc.log').strip()
   elf=link(a.llvm_bin,folder,'Settings','run_family_settings',[*objects,lib])
   for dual in ([0,1] if chip=='STM32G474xx' else [0]):
    m=ArmMachine(a.llvm_bin,elf);regions=struct.unpack('<3I',m.cpu.mem_read(m.symbols['model_regions'],12))
    for addr,size in [(regions[0]&~4095,4096),(regions[1]&~4095,4096),(regions[2],1048576),(0xe000e000,4096)]:
     # M-profile system control space may already be supplied by the emulator.
     try:m.cpu.mem_map(addr,size)
     except Exception:
      if addr!=0xe000e000:raise
    value=m.call('run_family_settings',dual);assert value==0,(chip,opt,dual,'contract line',value)
    rows.append({'chip':chip,'optimization':opt,'dualBank':bool(dual),'result':'pass'});print('PASS Flash adapter',chip,opt,'dual',dual,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'realVendorHeaders':True,'vendorFlashCalls':'SDK doubles','checks':rows},indent=2)+'\n')
