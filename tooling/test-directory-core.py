"""Directory cursor ownership, malformed provider data and error CPU contracts."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;a.gc_sections=True;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
for arch in ['host','arm']:
 for opt in ['0','2']:
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Contracts.ll';ir.write_text('define i32 @ha_entry(ptr %context) { ret i32 0 }\n');check=model(a,folder,ir,[REPO/'framework/native/directories.c',REPO/'tests/directories/contracts.c'],entry='run_directory_contracts',arch=arch,opt=opt);checks.append(check);print('PASS directory core',arch,opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'native service with deterministic BSP cursor provider; no OS files or directories touched by callbacks','scope':'provider copies, four leases, partial-open cleanup, close consumption, EOF, poisoned errors, path/name bounds and malformed UTF-8','checks':checks},indent=2)+'\n',encoding='utf-8')
