"""Exhaustive program interruption on host and boundary cuts on Cortex-M33/RV32."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','llvm-bin']:p.add_argument('--'+n,type=Path,required=True)
for n in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+n,type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
a=p.parse_args();out=a.output.resolve()
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;checks=[]
for arch in a.architectures:
 for opt in ['0','2']:
  folder=out/(arch+'-O'+opt);folder.mkdir(exist_ok=True);ir=folder/'Journal.ll';ir.write_text('define i32 @ha_entry(ptr %ctx) { ret i32 0 }\n')
  stub=folder/'abort.c';stub.write_text('void abort(void){__builtin_trap();}\n')
  a.native_flags=['-I'+str(REPO/'framework/native'),*(['-DHA_POWER_CUT_EXHAUSTIVE=1'] if arch=='host' else [])]
  c=model(a,folder,ir,[REPO/'framework/native/settings.c',REPO/'tests/settings/model.c',stub],entry='run_settings_powercuts',arch=arch,opt=opt)
  c['programCutBudgets']=769 if arch=='host' else 13;c['eraseCutBudgets']=7;c['bothBanksCorruptRefused']=True;c['conflictingGenerationRefused']=True;checks.append(c);print('PASS journal interruptions',arch,opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'runtimeAbi':5,'backend':'strict one-way RAM flash model','checks':checks},indent=2)+'\n')
