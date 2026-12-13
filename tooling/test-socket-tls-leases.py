"""Exclusive native TLS transport leases over real socket service; no network I/O."""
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
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Leases.ll';ir.write_text('source_filename = "socket-tls-leases"\n');checks.append(model(a,folder,ir,[REPO/'framework/native/sockets.c',REPO/'tests/sockets/tls_lease_model.c'],entry='run_tls_leases',arch=arch,opt=opt));print('PASS socket TLS leases',arch,opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'scope':'exclusive connected TCP lease, bounded borrowed encrypted transport, partial IO, stale-generation rejection, accepted sockets and failed close; not a TLS handshake or crypto test','checks':checks},indent=2)+'\n')
