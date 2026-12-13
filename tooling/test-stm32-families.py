"""Syntax checks with mutually matched Cube HAL/device commits; never hardware."""
import argparse,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin','vendor-root','cmsis-core','libc-include']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--families',nargs='+',default=['G0','G4','H7']);p.add_argument('--sources',nargs='+',default=['devices','analog','uart','system','settings'])
p.add_argument('--compile-hal',action='store_true',help='Also emit adapter and actual selected HAL objects; not a firmware link')
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);lock=json.loads((repo/'tooling/stm32-family-lock.json').read_text());rows=[]
for family in a.families:
 item=next(x for x in lock['families'] if x['family']==family);hal=a.vendor_root/item['hal']['directory'];device=a.vendor_root/item['device']['directory']
 for name,path in [('hal',hal),('device',device)]:
  assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==item[name]['commit']
 folder=out/family;folder.mkdir(exist_ok=True);stem='stm32'+family.lower()+'xx';(folder/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes())
 devices={'G0':['STM32G071xx'],'G4':['STM32G431xx','STM32G491xx'],'H7':['STM32H723xx'],'F4':['STM32F405xx','STM32F412Zx']}[family]
 for chip in devices:
  for source in a.sources:
   args=[str(a.llvm_bin/'clang.exe'),'--target=arm-none-eabi','-mcpu='+{'G0':'cortex-m0plus','G4':'cortex-m4','H7':'cortex-m7','F4':'cortex-m4'}[family],'-mthumb','-std=c11','-ffreestanding','-fsyntax-only','-Werror','-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+chip]
   args+=['-I'+str(d) for d in [a.libc_include,folder,hal/'Inc',a.cmsis_core/'CMSIS/Core/Include',device/'Include',repo/'framework/native']]
   if a.compile_hal:
    args.remove('-fsyntax-only');args+=['-c','-o',str(folder/(chip+'-'+source+'.o'))]
   args+=[str(repo/'platforms/stm32'/(source+'.c'))];r=subprocess.run(args,capture_output=True,text=True);log=folder/(chip+'-'+source+'.log');log.write_text(r.stdout+r.stderr)
   rows.append({'family':family,'chip':chip,'source':source,'passed':r.returncode==0,'log':str(log)})
   print('PASS' if r.returncode==0 else 'FAIL',chip,source,flush=True)
  if a.compile_hal:
   modules=['','cortex','gpio','spi','i2c','i2c_ex','uart','uart_ex','dma','dma_ex','adc','adc_ex','tim','tim_ex','rtc','rtc_ex','iwdg','flash','flash_ex','rcc','rcc_ex','pwr','pwr_ex']
   for module in modules:
    file=hal/'Src'/(stem+'_hal'+('_'+module if module else '')+'.c')
    if not file.exists():continue
    # Same real chip/configuration and compiler flags as the adapter.
    cmd=args[:args.index('-c')]+['-c','-o',str(folder/(chip+'-'+file.stem+'.o')),str(file)]
    r=subprocess.run(cmd,capture_output=True,text=True);log=folder/(chip+'-'+file.stem+'.log');log.write_text(r.stdout+r.stderr)
    rows.append({'family':family,'chip':chip,'source':file.name,'passed':r.returncode==0,'stage':'real HAL object','log':str(log)})
    if r.returncode:print('FAIL',chip,file.name,flush=True)
   print('Compiled selected real HAL objects:',chip,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass' if all(r['passed'] for r in rows) else 'fail','realVendorHeaders':True,'realHalObjectsCompiled':a.compile_hal,'firmwareLinked':False,'hardwareValidated':False,'checks':rows},indent=2)+'\n')
raise SystemExit(0 if all(r['passed'] for r in rows) else 1)
