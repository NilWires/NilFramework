"""Build a verified, portable BearSSL archive for freestanding CPU TLS tests."""
import concurrent.futures,hashlib,json,subprocess
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
def run(args,log):
 result=subprocess.run(list(map(str,args)),cwd=REPO,capture_output=True,text=True,encoding='utf-8',errors='replace');Path(log).parent.mkdir(parents=True,exist_ok=True);Path(log).write_text(result.stdout+result.stderr,encoding='utf-8')
 if result.returncode:raise RuntimeError(str(log)+': '+(result.stdout+result.stderr)[-5000:])
 return result.stdout
DEFINES=['BR_64=0','BR_INT128=0','BR_UMUL128=0','BR_i386=0','BR_amd64=0','BR_SSE2=0','BR_AES_X86NI=0','BR_POWER8=0','BR_RDRAND=0','BR_ARMEL_CORTEXM_GCC=0','BR_USE_URANDOM=0','BR_USE_GETENTROPY=0','BR_USE_WIN32_RAND=0','BR_USE_UNIX_TIME=0','BR_USE_WIN32_TIME=0','__STDC__=1']
def pinned(root):
 """Refuse BearSSL sources that are not the pinned commit, unmodified."""
 root=Path(root).resolve();lock=json.loads((REPO/'tests/compatibility/bearssl-tls.lock.json').read_text())
 def git(*args):return subprocess.run(['git','-C',str(root),*args],capture_output=True,text=True,encoding='utf-8',errors='replace').stdout.strip()
 if not (root/'src').is_dir() or git('rev-parse','HEAD')!=lock['commit']:raise ValueError('BearSSL sources must be a checkout of '+lock['repository']+' at commit '+lock['commit'])
 if git('status','--porcelain','--untracked-files=all'):raise ValueError('The BearSSL checkout has local changes')
 for item in lock['files']:
  if hashlib.sha256((root/item['path']).read_bytes()).hexdigest()!=item['sha256']:raise ValueError('Modified pinned TLS source: '+item['path'])
 return root
def archive(a,folder,arch):
 root=a.bearssl.resolve();folder=Path(folder).resolve()
 if folder.is_relative_to(REPO) or folder.is_relative_to(root):raise ValueError('Archive/cache must be external')
 folder.mkdir(parents=True,exist_ok=True);lock=json.loads((REPO/'tests/compatibility/bearssl-tls.lock.json').read_text())
 if run(['git','-C',root,'rev-parse','HEAD'],folder/'commit.log').strip()!=lock['commit']:raise ValueError('Pinned BearSSL commit mismatch')
 if run(['git','-C',root,'status','--porcelain','--untracked-files=all'],folder/'status.log').strip():raise ValueError('Use clean readonly BearSSL inputs')
 for item in lock['files']:
  if hashlib.sha256((root/item['path']).read_bytes()).hexdigest()!=item['sha256']:raise ValueError('Modified pinned TLS source: '+item['path'])
 (folder/'string.h').write_text('#pragma once\n#include <stddef.h>\nvoid *memcpy(void *restrict,const void *restrict,size_t);void *memmove(void *,const void *,size_t);void *memset(void *,int,size_t);int memcmp(const void *,const void *,size_t);size_t strlen(const char *);int strcmp(const char *,const char *);int strncmp(const char *,const char *,size_t);char *strchr(const char *,int);\n')
 target=['--target=x86_64-pc-windows-msvc'] if arch=='host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16']
 flags=[*target,'-O2','-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-ffunction-sections','-fdata-sections','-w',*['-D'+d for d in DEFINES],'-I'+str(folder),'-I'+str(root/'inc'),'-I'+str(root/'src')]
 sources=sorted(root.glob('src/**/*.c'));objects=[folder/(str(i)+'.o') for i in range(len(sources))];version=run([a.llvm_bin/'clang.exe','--version'],folder/'clang.log');stamp=hashlib.sha256(json.dumps([lock,flags,version],sort_keys=True).encode()).hexdigest();cache=folder/'cache-key.txt';output=folder/'bearssl.a'
 if not cache.exists() or cache.read_text()!=stamp or not output.exists():
  def compile(pair):
   i,source=pair;run([a.llvm_bin/'clang.exe',*flags,'-c',source,'-o',objects[i]],folder/(str(i)+'.log'))
  with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:list(pool.map(compile,enumerate(sources)))
  run([a.llvm_bin/'llvm-ar.exe','rcs',output,*objects],folder/'archive.log');cache.write_text(stamp)
 (folder/'report.json').write_text(json.dumps({'result':'pass','architecture':arch,'sourceCommit':lock['commit'],'portableDefines':DEFINES,'sources':len(sources),'archiveSha256':hashlib.sha256(output.read_bytes()).hexdigest(),'vendorOptimization':'O2, no vendor sanitizer instrumentation','externalNetworkAccess':False},indent=2)+'\n')
 return output,['-I'+str(folder),'-I'+str(root/'inc')]
