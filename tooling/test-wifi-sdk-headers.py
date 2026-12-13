"""Actual pinned ESP-IDF Wi-Fi station declarations; header-only checks."""
import argparse,json,subprocess,hashlib
from pathlib import Path
from wifi_sdk import prepare
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','idf','wifi','netif','libc-include']:p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('External outputs required')
out.mkdir(parents=True,exist_ok=True)
revision=subprocess.check_output(['git','-C',str(a.idf),'rev-parse','HEAD'],text=True).strip()
assert revision=='fcae32885b0296b32044cb99ecbdc50d98dddb83'
checks=[]
for name,target in [('c6','riscv32-none-elf'),('host','x86_64-pc-windows-msvc')]:
 folder=out/name;flags=prepare(folder,a.idf,a.wifi,a.netif,a.libc_include,host=name=='host')
 result=subprocess.run(list(map(str,[a.llvm_bin/'clang.exe','--target='+target,'-std=c11','-ffreestanding','-Wall','-Wextra','-Werror','-I'+str(repo/'framework/native'),*flags,'-fsyntax-only',repo/'platforms/esp32/wifi.c'])),capture_output=True,text=True)
 (folder/'syntax.log').write_text(result.stdout+result.stderr,encoding='utf-8');assert result.returncode==0,result.stderr
 stack_usage=None;object_sections=None
 if name=='c6':
  obj=folder/'wifi.o'
  compile_result=subprocess.run(list(map(str,[a.llvm_bin/'clang.exe','--target='+target,'-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-std=c11','-ffreestanding','-O2','-fstack-usage','-ffunction-sections','-fdata-sections','-I'+str(repo/'framework/native'),*flags,'-c',repo/'platforms/esp32/wifi.c','-o',obj])),capture_output=True,text=True)
  (folder/'object.log').write_text(compile_result.stdout+compile_result.stderr,encoding='utf-8');assert compile_result.returncode==0,compile_result.stderr
  stack_usage=obj.with_suffix('.su').read_text();object_sections=subprocess.check_output([str(a.llvm_bin/'llvm-size.exe'),'-A',str(obj)],text=True)
  (folder/'object-sections.txt').write_text(object_sections,encoding='utf-8')
 checks.append({'target':target,'passed':True,'adapterStackUsage':stack_usage,'adapterObjectSections':object_sections,'modelConfigSha256':hashlib.sha256((folder/'sdkconfig.h').read_bytes()).hexdigest()});print('PASS Wi-Fi SDK declarations',name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','firmwareLinked':False,'hardwareAccessed':False,'idfCommit':revision,'configuration':'actual IDF Wi-Fi local/native/netif declarations; selected model sdkconfig, RTOS types only','checks':checks},indent=2)+'\n')
