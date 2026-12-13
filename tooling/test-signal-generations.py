"""Exercise production I2S/RMT quarantine cleanup at generation exhaustion, CPU only."""
import argparse,json
from pathlib import Path
from interop_models import REPO,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;a.gc_sections=True;a.native_flags=['-I'+str(REPO/'framework/native')];checks=[]
for arch in ['host','arm']:
 for opt in ['0','2']:
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Signals.ll';ir.write_text('source_filename = "signal-generation-contracts"\n');wrapper=folder/'model.c';wrapper.write_text('int generation_i2s(void);int generation_rmt(void);void abort(void){__builtin_trap();}int run_generations(void){int r=generation_i2s();return r?r:100*generation_rmt();}\n');checks.append(model(a,folder,ir,[REPO/'tests/i2s/generation_model.c',REPO/'tests/rmt/generation_model.c',wrapper],entry='run_generations',arch=arch,opt=opt));print('PASS signal generations',arch,opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'scope':'actual production translation units included unchanged; test-only direct private counter positioning near INT_MAX; retained partial opens are closed before exhaustion is returned; no shipped test seam','checks':checks},indent=2)+'\n')
