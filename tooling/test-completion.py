"""Run selected software acceptance stages, never hardware, UI, ports or flashing."""
import argparse,hashlib,json,subprocess,sys,time
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
STAGES=['contracts','system','settings','faults','gc','sleep','math','libraries','vendor','debugger']
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--config',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--stages',nargs='+',choices=STAGES,default=STAGES);p.add_argument('--target-models',action='store_true');a=p.parse_args()
out=a.output.resolve()
if out.is_relative_to(REPO) or (out.exists() and any(out.iterdir())):p.error('Use a new/empty external output directory')
config=json.loads(a.config.read_text(encoding='utf-8-sig'))
if set(config)-set(['dotnet','llvmBin','armToolchain','riscvGcc','feeds','sourceCache','rtcSourceCache','bmpSourceCache','ssdSourceCache','shiftSourceCache','hcsrSourceCache','offline','vendorRoot','cmsisCore','libcInclude','gdb']):p.error('Unknown configuration field')
commands=[]
def need(key):
 if not config.get(key):p.error('Required configuration field: '+key)
 return str(config[key])
def native_options(platform='RP2354',binary=True):
 args=['--dotnet',need('dotnet'),'--llvm-bin',need('llvmBin')]
 if binary:args+=['--feed',str(config.get('feeds',{}).get(platform) or p.error('Missing feed: '+platform))]
 arches=['host']
 if a.target_models:
  if platform=='ESP32':arches+=['riscv'];args+=['--riscv-gcc',need('riscvGcc')]
  else:arches+=['arm'];args+=['--arm-toolchain',need('armToolchain')]
 return [*args,'--architectures',*arches]
def add(stage,name,script,args=(),output=True):
 command=[sys.executable,str(REPO/script),*map(str,args)]
 if output:command+=['--output',str(out/name)]
 commands.append({'stage':stage,'name':name,'command':command,'scriptSha256':hashlib.sha256((REPO/script).read_bytes()).hexdigest()})
for stage in a.stages:
 if stage=='contracts':
  add(stage,'linker-inputs','tooling/test-stm32-linker-inputs.py')
  add(stage,'native-board','tooling/test-native-board.py');add(stage,'board-dispatch','tooling/test-board-dispatch.py');add(stage,'install','tooling/test-sdk-install.py');add(stage,'board','tooling/test-project-board.py')
  add(stage,'project-generation','tooling/test-new-project.py')
  opts=['--dotnet',need('dotnet'),'--llvm-bin',need('llvmBin'),'--architectures','host']
  if a.target_models:opts+=['arm','--arm-toolchain',need('armToolchain')]
  add(stage,'sdk-callback-selection','tooling/test-sdk-callback-selection.py',opts)
  add(stage,'diagnostic-text','tooling/test-debug-log.py',opts)
  for name in ['managed_views','native_views']:add(stage,name,'tests/debugger/'+name+'.py',output=False)
  opts=['--llvm-bin',need('llvmBin'),'--architectures','host']
  if a.target_models:opts+=['arm','--arm-toolchain',need('armToolchain')]
  add(stage,'h7-cache','tooling/test-h7-cache.py',opts)
 if stage in ['system','settings']:
  script='tooling/test-system-services.py' if stage=='system' else 'tooling/test-settings-providers.py'
  for platform in ['RP2354','ESP32','STM32']:add(stage,stage+'-'+platform,script,[*native_options(platform),'--platform',platform])
 if stage=='settings':
  opts=['--llvm-bin',need('llvmBin'),'--architectures','host']
  if a.target_models:opts+=['arm','riscv','--arm-toolchain',need('armToolchain'),'--riscv-gcc',need('riscvGcc')]
  add(stage,'powercuts','tooling/test-settings-powercuts.py',opts)
 if stage=='faults':
  for name,script in [('faults','test-faults.py'),('empty','test-array-empty.py')]:add(stage,name,'tooling/'+script,native_options())
 if stage=='sleep':add(stage,'sleep','tooling/test-thread-sleep.py',native_options())
 if stage=='gc':
  for binary in [False,True]:
   opts=native_options(binary=binary)
   if a.target_models:opts+=['riscv','--riscv-gcc',need('riscvGcc')]
   add(stage,'gc-'+('binary' if binary else 'source'),'tooling/test-gc-api.py',opts)
 if stage=='math':
  add(stage,'math-clr','tooling/test-math-oracle.py',['--dotnet',need('dotnet')])
  opts=native_options(binary=False)
  if a.target_models:opts+=['riscv','--riscv-gcc',need('riscvGcc')]
  add(stage,'math-models','tooling/test-math-transcendentals.py',opts)
 if stage=='libraries':
  for driver,cache_name in [('rtc-servo','rtcSourceCache'),('bmp280','bmpSourceCache'),('ssd1306','ssdSourceCache'),('shiftregister','shiftSourceCache'),('hcsr04','hcsrSourceCache')]:
   for binary in [False,True]:
    opts=native_options(binary=binary);cache=config.get(cache_name) or config.get('sourceCache')
    if cache:opts+=['--source-cache',cache]
    if config.get('offline'):opts+=['--offline']
    add(stage,driver+'-'+str(binary),'tooling/test-'+driver+'.py',opts)
 if stage=='vendor':
  opts=['--llvm-bin',need('llvmBin'),'--vendor-root',need('vendorRoot'),'--cmsis-core',need('cmsisCore')]
  add(stage,'hal-objects','tooling/test-stm32-families.py',[*opts,'--libc-include',need('libcInclude'),'--compile-hal'])
  add(stage,'native-board-hal','tooling/test-native-board.py',[*opts,'--libc-include',need('libcInclude')])
  add(stage,'stm32-bsp','tooling/test-stm32-bsp.py',[*opts,'--libc-include',need('libcInclude')])
  add(stage,'family-settings','tooling/test-stm32-settings-families.py',[*opts,'--arm-toolchain',need('armToolchain')])
 if stage=='debugger':
  add(stage,'gdb','tooling/test-debugger.py',['--dotnet',need('dotnet'),'--llvm-bin',need('llvmBin'),'--gdb',need('gdb'),'--skip-compiler-build','--runtime-optimization','2'])
  opts=['--dotnet',need('dotnet'),'--llvm-bin',need('llvmBin'),'--gdb',need('gdb'),'--arm-toolchain',need('armToolchain')]
  for opt in ['0','2']:add(stage,'usb-views-o'+opt,'tooling/test-usb-managed-views.py',[*opts,'--native-optimization',opt])
  add(stage,'rsp-views-o2','tooling/test-usb-managed-views.py',[*opts,'--transport','rsp','--managed-optimization','2'])
  add(stage,'rsp-views-release-o2','tooling/test-usb-managed-views.py',[*opts,'--transport','rsp','--managed-optimization','2','--configuration','Release'])
out.mkdir(parents=True,exist_ok=True)
report={'result':'running','hardwareValidated':False,'wholeSystemReady':False,'scope':'selected software stages only','runtimeAbi':5,'stages':a.stages,'targetModels':a.target_models,'commands':commands,'results':[]}
def save(): (out/'acceptance.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
save()
for item in commands:
 print('RUN',item['name'],flush=True);start=time.monotonic();log=out/(item['name']+'.log')
 with log.open('w',encoding='utf-8') as stream:result=subprocess.run(item['command'],cwd=REPO,stdout=stream,stderr=subprocess.STDOUT)
 report['results'].append({'name':item['name'],'exitCode':result.returncode,'seconds':round(time.monotonic()-start,3),'log':str(log)})
 if result.returncode:
  report['result']='fail';save();print('FAIL',item['name'],log,flush=True);raise SystemExit(result.returncode)
 print('PASS',item['name'],flush=True);save()
report['result']='pass';save();print(out/'acceptance.json')
