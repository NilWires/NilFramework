"""Actual RP adapter, SDK doubles and native IRQ/DMA contracts; x64/ARM, no hardware."""
import argparse,ctypes,json,sys
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True);p.add_argument('--llvm-bin',type=Path,required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
sources=['platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/adapter_tests.c','tests/pico_devices/dma_model.c',*['runtime/src/'+name+'.c' for name in ['heap','strings','exceptions','handles','statics','unwind','arm_memory','memory']]]
for pads in [30,48]:
 for opt in ['0','2']:
  stem='adapter-'+str(pads)+'-O'+opt;objects=[]
  for source in sources:
   source=REPO/source;name=stem+'-'+source.stem
   flags=['-std=c11','-Wall','-Wextra','-Werror','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-fsanitize=undefined','-fsanitize-trap=undefined','-O'+opt,'-DNUM_BANK0_GPIOS='+str(pads),*['-I'+str(REPO/path) for path in ['tests/pico_devices/sdk','platforms/rp2354/devices/include','framework/native','runtime/include']]]
   obj=out/(name+'.obj');objects.append(obj)
   run([a.llvm_bin/'clang.exe','--target=x86_64-pc-windows-msvc',*flags,'-c',source,'-o',obj],out/(name+'-host.log'))
   run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp',*flags,'-c',source,'-o',out/(name+'.arm.o')],out/(name+'-arm.log'))
  dll=out/(stem+'.dll');run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:run_pico_device_tests','/export:run_pico_async_tests','/out:'+str(dll),*objects],out/(stem+'-link.log'))
  library=ctypes.CDLL(str(dll))
  for suite in ['run_pico_device_tests','run_pico_async_tests']:
   result=getattr(library,suite)();assert result==0,(pads,opt,suite,result)
  run([sys.executable,REPO/'tests/pico_devices/arm_tests.py',a.llvm_bin,out,stem],out/(stem+'-execution.log'))
  checks.append({'pads':pads,'optimization':opt,'architectures':['host','arm'],'suites':['devices','IRQ/DMA'],'UBSan':True});print('PASS RP',pads,'O'+opt,'x64/ARM SDK doubles IRQ/DMA',flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
