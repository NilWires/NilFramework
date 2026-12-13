"""Build nRF54L15 DK C#/GC and peripheral adapters; never access hardware."""
import argparse,hashlib,json,os,re,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','workspace','zephyr-python','arm-toolchain','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--aot-report',type=Path);p.add_argument('--workload',choices=['runtime','peripherals'],default='runtime');p.add_argument('--run-model',action='store_true');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use an external output directory')
if out.exists() and (not a.aot_report or not (out/'build-report.json').is_file()):p.error('Existing output must belong to a device application build')
lock=json.loads((REPO/'tooling/nrf54-sdk-lock.json').read_text(encoding='utf-8'))
for row in lock['repositories']:
 path=a.workspace/row['path']
 if subprocess.check_output(['git','-C',str(path),'rev-parse','HEAD'],text=True).strip()!=row['commit']:p.error('SDK revision mismatch: '+row['path'])
 if subprocess.check_output(['git','-C',str(path),'status','--porcelain','--untracked-files=no'],text=True).strip():p.error('SDK contains tracked changes: '+row['path'])
out.mkdir(parents=True,exist_ok=True)
def run(command,name,env=None):
 with (out/name).open('w',encoding='utf-8') as stream:r=subprocess.run(list(map(str,command)),cwd=REPO,env=env,stdout=stream,stderr=subprocess.STDOUT)
 if r.returncode:raise RuntimeError(name+': '+(out/name).read_text(encoding='utf-8')[-5000:])
(out/'build-report.json').write_text('{"result":"building","flashed":false,"hardwareValidated":false}',encoding='utf-8')
sample='RuntimeSmoke' if a.workload=='runtime' else 'Nrf54Peripherals'
entry='NilFramework.Samples.RuntimeSmoke.Program.Main' if a.workload=='runtime' else 'NilFramework.Samples.Nrf54Peripherals.Program.Run'
if not a.aot_report:run([a.dotnet,'build',REPO/'samples'/sample,'-c','Release','--nologo','-p:NilFrameworkPlatform=NRF54L15','-p:ArtifactsPath='+str(out/'managed')],'managed.log')
compiler=REPO/'tools/compiler/NilFramework.Compiler.dll' if (REPO/'tools/compiler/NilFramework.Compiler.dll').is_file() else REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
if not compiler.is_file():run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'compiler')],'compiler.log');compiler=out/'compiler/bin/NilFramework.Compiler/release/NilFramework.Compiler.dll'
ir=out/'Smoke.ll';obj=out/'Smoke.o'
application=None
if a.aot_report:
 import shutil
 application=json.loads(a.aot_report.read_text(encoding='utf-8'));source=Path(application['artifact'])
 if application.get('result')!='pass' or application.get('phase')!='aot' or application.get('entryReturnKind') not in ['Int32','Void'] or hashlib.sha256(source.read_bytes()).hexdigest()!=application['artifactSha256']:raise ValueError('AOT input identity mismatch')
 shutil.copy2(source,ir);shutil.copy2(application['debugMap'],ir.with_suffix('.nilframework.json'))
else:run([a.dotnet,compiler,out/('managed/bin/'+sample+'/release/'+sample+'.dll'),entry,ir,'--objects=arm32','--optimize'],'aot.log')
run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=soft','-O0' if application and application.get('configuration')=='Debug' else '-Oz','-g','-ffunction-sections','-fdata-sections','-Wno-override-module','-Wa,-L','-c',ir,'-o',obj],'llvm.log')
env=os.environ.copy();env.update(ZEPHYR_BASE=str(a.workspace/'zephyr'),ZEPHYR_TOOLCHAIN_VARIANT='cross-compile',CROSS_COMPILE=str(a.arm_toolchain/'bin/arm-none-eabi-'),PYTHONUTF8='1')
env['PATH']=str(a.zephyr_python.parent)+os.pathsep+env['PATH']
modules=';'.join((a.workspace/x['path']).as_posix() for x in lock['repositories'][1:])
fw=out/'firmware'
extra=[]
if application:
 startup=REPO/'platforms/nrf54l15/zephyr/application.c'
 cm=out/'application.cmake'
 values={'NILFRAMEWORK_APPLICATION_STARTUP':[str(startup)],'NILFRAMEWORK_APPLICATION_SOURCES':application['sources'],'NILFRAMEWORK_APPLICATION_INCLUDES':[str(Path(application['artifact']).parent),*application['includes']],'NILFRAMEWORK_APPLICATION_DEFINES':application['defines']+(['HX_DEVICE_ENTRY_VOID=1'] if application['entryReturnKind']=='Void' else []),'NILFRAMEWORK_APPLICATION_ARCHIVES':application['archives'],'NILFRAMEWORK_APPLICATION_RUNTIME':application.get('runtimeSources',[])}
 cm.write_text(''.join('set('+key+' '+' '.join('"'+str(v).replace('\\','/')+'"' for v in items)+')\n' for key,items in values.items()),encoding='utf-8');extra=['-DNILFRAMEWORK_APPLICATION_INPUTS='+cm.as_posix()]
 conf=out/'application.conf';conf.write_text('CONFIG_MAIN_STACK_SIZE='+str(application['stackBytes'])+'\n',encoding='utf-8');extra+=['-DEXTRA_CONF_FILE='+conf.as_posix()]
run(['cmake','-GNinja','-S',REPO/'platforms/nrf54l15/zephyr','-B',fw,'-DBOARD='+lock['board'],'-DPython3_EXECUTABLE='+str(a.zephyr_python),'-DZEPHYR_MODULES='+modules,'-DNILFRAMEWORK_ROOT='+REPO.as_posix(),'-DNILFRAMEWORK_MANAGED_OBJECT='+obj.as_posix(),*extra],'configure.log',env)
run(['cmake','--build',fw],'build.log',env)
if application:run([sys.executable,REPO/'tooling/bind-debug-map.py','--map',ir.with_suffix('.nilframework.json'),'--elf',fw/'zephyr/zephyr.elf','--output',fw/'zephyr/zephyr.nilframework.json'],'bind-map.log')
size=subprocess.check_output([str(a.arm_toolchain/'bin/arm-none-eabi-size.exe'),'-A',str(fw/'zephyr/zephyr.elf')],text=True);(out/'size.txt').write_text(size,encoding='utf-8')
files={name:{'bytes':(fw/'zephyr'/name).stat().st_size,'sha256':hashlib.sha256((fw/'zephyr'/name).read_bytes()).hexdigest()} for name in ['zephyr.elf','zephyr.hex','zephyr.bin']}
if a.run_model:
 run([sys.executable,REPO/'tooling/test-nrf54l15.py','--output',out/'models','--dotnet',a.dotnet,'--llvm-bin',a.llvm_bin,'--arm-toolchain',a.arm_toolchain],'models.log')
regions={}
for name,used,capacity,unit in re.findall(r'(FLASH|RAM):\s+(\d+) B\s+(\d+) (KB|B)',(out/'build.log').read_text(encoding='utf-8')):regions[name]={'usedBytes':int(used),'capacityBytes':int(capacity)*(1024 if unit=='KB' else 1)}
if set(regions)!={'FLASH','RAM'}:raise RuntimeError('Missing linker memory region accounting')
report={'result':'pass','boardId':'nrf54l15dk','runtimeAbi':5,'workload':a.workload,'sdk':lock,'regions':regions,'peripheralPinProfileImplemented':True,'managedArenaBytesIncluded':16384,'mainStackBytesIncluded':16384,'radioIncluded':False,'flashed':False,'hardwareValidated':False,'scope':'Real SDK compile/link; peripheral execution requires SDK models or hardware separately','files':files}
if application:report.update(managedArenaBytesIncluded=application['heapBytes'],mainStackBytesIncluded=application['stackBytes'])
(out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
