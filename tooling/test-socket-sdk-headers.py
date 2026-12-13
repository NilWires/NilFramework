"""ESP wrapper + its exact lwIP revision; selected ABI configs, no firmware link."""
import argparse,hashlib,json,subprocess
from pathlib import Path
from socket_sdk import prepare
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','lwip','idf-port','libc-include']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
revision=subprocess.check_output(['git','-C',str(a.lwip),'rev-parse','HEAD'],text=True).strip()
if revision!='ebabd6d79c120c5d4415755aab1d908d8b5fa372':p.error('Use the lwIP gitlink pinned by ESP-IDF v5.5.1')
for name,v4,v6,mc in [('dual',True,True,True),('ipv4',True,False,True),('ipv6',False,True,True),('no-multicast',True,True,False)]:
 folder=out/name;flags=prepare(folder,a.lwip,a.idf_port,a.libc_include,v4,v6,multicast=mc)
 for source in ['sockets','dns']:
  result=subprocess.run(list(map(str,[a.llvm_bin/'clang.exe','--target=riscv32-none-elf','-std=c11','-ffreestanding','-Wall','-Wextra','-Werror','-I'+str(repo/'framework/native'),*flags,'-fsyntax-only',repo/('platforms/esp32/'+source+'.c')])),capture_output=True,text=True)
  (folder/(source+'-syntax.log')).write_text(result.stdout+result.stderr)
  assert result.returncode==0,result.stderr[-5000:]
 checks.append({'configuration':name,'multicastEnabled':mc,'sources':['sockets.c','dns.c'],'passed':True,'target':'riscv32-none-elf','configSha256':hashlib.sha256((folder/'lwipopts.h').read_bytes()).hexdigest()});print('PASS ESP socket headers',name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareAccessed':False,'firmwareLinked':False,'lwipCommit':revision,'configuration':'explicit selected model lwipopts and RTOS types; actual IDF wrapper, arch/sys_arch and lwIP declarations','checks':checks},indent=2)+'\n')
