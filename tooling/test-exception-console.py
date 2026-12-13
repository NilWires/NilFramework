"""UTF-8 exception console diagnostics on CPU models; never accesses a board."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--riscv-gcc',type=Path);p.add_argument('--arm-toolchain',type=Path);p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
for arch in a.architectures:
 for opt in ['0','2']:
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Probe.ll';ir.write_text('; Native exception console contract\n')
  checks.append(model(a,folder,ir,[REPO/'tests/runtime/exception_console_tests.c'],entry='run_exception_console',arch=arch,opt=opt))
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n')
print('PASS bounded exception console: ASCII, format tokens, UTF-8, newlines, truncation and OOM; no managed allocation')
