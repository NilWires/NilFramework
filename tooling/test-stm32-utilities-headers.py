"""Selected actual STM32Cube utilities/RTC backup headers, no firmware link."""
import argparse,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','f4-hal','f4-device','cmsis-core','vendor-root','libc-include']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
for family,chip,cpu in [('f4','STM32F407xx','cortex-m4'),('g0','STM32G071xx','cortex-m0plus'),('g4','STM32G491xx','cortex-m4'),('h7','STM32H723xx','cortex-m7')]:
 folder=out/family;folder.mkdir(exist_ok=True);hal=a.f4_hal if family=='f4' else a.vendor_root/(family+'-hal');device=a.f4_device if family=='f4' else a.vendor_root/(family+'-device')
 (folder/('stm32'+family+'xx_hal_conf.h')).write_bytes((hal/('Inc/stm32'+family+'xx_hal_conf_template.h')).read_bytes())
 flags=['--target=arm-none-eabi','-mcpu='+cpu,'-mthumb','-isystem',str(a.libc_include),'-DNILFRAMEWORK_STM32=1','-D'+chip,*(['-DNILFRAMEWORK_STM32_'+family.upper()+'=1'] if family!='f4' else []),*['-I'+str(x) for x in [folder,hal/'Inc',device/'Include',a.cmsis_core/'CMSIS/Core/Include',repo/'framework/native']]]
 result=subprocess.run(list(map(str,[a.llvm_bin/'clang.exe',*flags,'-std=c11','-ffreestanding','-Wall','-Wextra','-Werror','-fsyntax-only',repo/'platforms/stm32/utilities.c'])),capture_output=True,text=True)
 (folder/'syntax.log').write_text(result.stdout+result.stderr,encoding='utf-8');assert result.returncode==0,result.stderr
 checks.append({'family':family,'chip':chip,'result':'pass'});print('PASS actual utilities/RTC backup HAL headers',family,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareAccessed':False,'firmwareLinked':False,'checks':checks},indent=2)+'\n')
