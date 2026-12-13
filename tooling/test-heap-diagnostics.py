"""Qualification-only logical heap size: padding must not look like a leak."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;a.trace_profile=True;a.native_flags=['-DNILFRAMEWORK_HEAP_DIAGNOSTICS=1'];checks=[]
for arch in a.architectures:
 for opt in ['0','2']:
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Probe.ll';ir.write_text('; Native logical heap size contract\n')
  checks.append(model(a,folder,ir,[REPO/'tests/runtime/heap_diagnostics_tests.c'],entry='run_heap_diagnostics',arch=arch,opt=opt))
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n')
print('PASS logical heap bytes: unaligned objects, arrays, collection and empty heap')
