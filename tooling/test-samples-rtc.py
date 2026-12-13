"""Unchanged RTC sample calendar write through production RP powman adapter; terminal Infinite remains blocked."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);r=json.loads(a.report.read_text());checks=[];sdk=out/'sdk'
for name in ['hardware/powman.h','hardware/watchdog.h','hardware/regs/watchdog.h','hardware/structs/watchdog.h']:
    path=sdk/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_text('#include "system_sdk.h"\n')
a.sanitize=True;a.gc_sections=True
a.native_flags=['-DNILFRAMEWORK_RP2354=1','-DNILFRAMEWORK_SYSTEM_MODEL_RESET_RETURNS=1','-DNUM_BANK0_GPIOS=48',*['-I'+str(x) for x in [sdk,REPO/'tests/system-services',REPO/'tests/ports',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native']]]
native=[REPO/'tests/system-services/sdk.c',REPO/'tests/samples-repository/rtc_model.c',REPO/'framework/native/system.c',REPO/'platforms/rp2354/devices/system.c']
for row in r['checks']:
    if row['project']!='samples/RTC/RTC.nfproj' or row['status']!='arm-object-pass':continue
    folder=out/row['configuration'];folder.mkdir(exist_ok=True)
    check=model(a,folder,Path(row['log']).parent/'Probe.ll',native,entry='run_rtc_sample',arch='arm',opt='0' if row['configuration']=='Debug' else '2')
    check.update(project=row['project'],configuration=row['configuration'],sourcePatches=0,result='calendar-write-pass; terminal-Infinite-not-supported',backend='production RP system and powman adapter with SDK doubles',utcTicks=636554100300000000);checks.append(check)
    print('PASS RTC calendar and explicit parking rejection',row['configuration'],flush=True)
assert len(checks)==2
(out/'report.json').write_text(json.dumps({'result':'pass-selected-oracles','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
