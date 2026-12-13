"""Heap ownership checks under an ARM CPU-model instruction budget; no hardware, no timing."""
import argparse,json,sys
from pathlib import Path
from interop_models import REPO,run
sys.path.insert(0,str(REPO/'tests'))
from arm_machine import ArmMachine,link
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
# Measured 21 November 2026: 20.0M (O0) and 7.3M (O2); a list walk needed 1359M and 203M.
BUDGET={'0':32_000_000,'2':12_000_000}
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
out.mkdir(parents=True,exist_ok=True);checks=[]
sources=[REPO/'tests/runtime/lookup_cost.c',*[REPO/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','memory','arm_memory']]]
for opt in ['0','2']:
    objects=[]
    for source in sources:
        obj=out/(source.stem+'-O'+opt+'.arm.o');objects.append(obj)
        run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-O'+opt,'-I'+str(REPO/'runtime/include'),'-c',source,'-o',obj],out/(obj.name+'.log'))
    elf=link(a.llvm_bin,out,'lookup-O'+opt,'run_lookup_cost',objects,gc_sections=True)
    machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=BUDGET[opt]
    result=machine.call('run_lookup_cost');assert result==0,('lookup_cost.c line',result)
    checks.append({'optimization':opt,'instructionBudget':BUDGET[opt],'result':'pass'});print('PASS heap lookup budget O'+opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'checks':checks},indent=2)+'\n')
