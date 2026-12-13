"""Compile generated board fixtures against exact vendor HAL; no device access."""
import argparse,json,subprocess
from pathlib import Path
from peripheral_boards import ROOT,profiles,render
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','vendor-root','cmsis-core','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(ROOT):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);lock=json.loads((ROOT/'tooling/stm32-family-lock.json').read_text(encoding='utf-8'));rows=[]
for name,profile in profiles().items():
 if profile['platform']!='STM32':continue
 folder=out/name;row=render(name,folder);family=row['family'];entry=next(x for x in lock['families'] if x['family']==family);hal=a.vendor_root/entry['hal']['directory'];device=a.vendor_root/entry['device']['directory'];stem='stm32'+family.lower()+'xx'
 for kind,path in [('hal',hal),('device',device)]:assert subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()==entry[kind]['commit']
 (folder/(stem+'_hal_conf.h')).write_bytes((hal/'Inc'/(stem+'_hal_conf_template.h')).read_bytes())
 flags=['-mcpu='+row['cpu'],'-mthumb','-mfloat-abi=soft','-std=c11','-Os','-ffreestanding','-fno-strict-aliasing','-DNILFRAMEWORK_STM32=1','-DNILFRAMEWORK_STM32_'+family+'=1','-D'+row['define'],'-DNILFRAMEWORK_BOARD_BUS_MAP=1','-include',folder/'board_config.h',*['-I'+str(x) for x in [folder,hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include',ROOT/'framework/native']]]
 checks=[]
 for source in [folder/'board_config.c',*[ROOT/'platforms/stm32'/(x+'.c') for x in ['devices','analog','uart']]]:
  r=subprocess.run(list(map(str,[a.arm_toolchain/'bin/arm-none-eabi-gcc.exe',*flags,'-c',source,'-o',folder/(source.stem+'.o')])),capture_output=True,text=True);(folder/(source.stem+'.log')).write_text(r.stdout+r.stderr,encoding='utf-8');checks.append(r.returncode==0)
  if r.returncode:print(name,source.name,r.stderr[-3500:],flush=True)
 rows.append({'board':name,'passed':all(checks)});print('PASS' if all(checks) else 'FAIL',name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass' if all(r['passed'] for r in rows) else 'fail','sdkObjectsCompiled':True,'hardwareValidated':False,'checks':rows},indent=2)+'\n',encoding='utf-8')
raise SystemExit(0 if all(r['passed'] for r in rows) else 1)
