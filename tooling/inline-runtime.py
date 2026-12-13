"""Inline a runtime accessor from its real C implementation and target ABI.

Extracts only ha_exception_pending; available_externally prevents duplicate
runtime definitions. No handwritten HaContext offsets or peripheral intrinsics.
"""
import argparse,re,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ('input','output','llvm-bin'):p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--profile',choices=['arm32','host64'],required=True);a=p.parse_args()
repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo)
out.parent.mkdir(parents=True,exist_ok=True);stem=out.with_suffix('')
target=['--target=arm-none-eabi','-mcpu=cortex-m33','-march=armv8-m.main+fp+dsp','-mthumb','-mfloat-abi=softfp','-fshort-enums'] if a.profile=='arm32' else ['--target=x86_64-pc-windows-msvc']
def run(tool,*args):subprocess.run([str(a.llvm_bin/(tool+'.exe')),*map(str,args)],check=True)
bc=Path(str(stem)+'.runtime.bc');helper=Path(str(stem)+'.pending.ll')
run('clang',*target,'-O2','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I',repo/'runtime/include','-emit-llvm','-c',repo/'runtime/src/exceptions.c','-o',bc)
run('llvm-extract','--func=ha_exception_pending','-S',bc,'-o',helper)
text=helper.read_text();text,n=re.subn(r'^define dso_local ptr @ha_exception_pending\((.*) local_unnamed_addr #0 \{',r'define available_externally ptr @ha_exception_pending(\1 local_unnamed_addr alwaysinline #0 {',text,flags=re.M)
assert n==1,'Pinned Clang accessor definition did not match';helper.write_text(text,encoding='utf-8')
run('llvm-link','-S',a.input,helper,'-o',out)
