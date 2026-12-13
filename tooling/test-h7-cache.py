"""Exercise production H7 DMA staging/cache ownership with SDK doubles."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin','arm-toolchain','riscv-gcc']:p.add_argument('--'+n,type=Path)
p.add_argument('--architectures',nargs='+',default=['host','arm'])
a=p.parse_args()
if not a.output or not a.llvm_bin:p.error('--output and --llvm-bin required')
out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;checks=[]
for arch in a.architectures:
 for opt in ['0','2']:
  for region in [False,True]:
   folder=out/(arch+'-O'+opt+'-'+str(region));folder.mkdir(exist_ok=True)
   ir=folder/'Stub.ll';ir.write_text('define i32 @ha_entry(ptr %ctx) { ret i32 0 }\n')
   stub=folder/'abort.c';stub.write_text('void abort(void){__builtin_trap();}\n')
   a.native_flags=['-DNILFRAMEWORK_STM32=1',*['-I'+str(REPO/d) for d in ['framework/native','tests/ports']],*([] if region else ['-DHX_TEST_NO_DMA_REGION=1'])]
   row=model(a,folder,ir,[REPO/'tests/ports/h7_cache_contracts.c',REPO/'tests/ports/sdk_model.c',stub],entry='run_h7_cache',arch=arch,opt=opt)
   row.update(optimization=opt,dmaRegionConfigured=region);checks.append(row);print('PASS',arch,opt,'region',region,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'realSdk':False,'cacheModel':'boundary spy, not cycle/cache simulation','checks':checks},indent=2)+'\n')
