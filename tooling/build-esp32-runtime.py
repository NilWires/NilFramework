"""Build-only ESP32-C6-DevKitC-1-N8 runtime/GC smoke; no application pins/network."""
import argparse,hashlib,json,os,subprocess
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
def run(command,log):
 result=subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace')
 log.write_text(result.stdout,encoding='utf-8')
 if result.returncode:raise RuntimeError(str(log)+': '+result.stdout[-4000:])
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','esp-idf','idf-python','idf-tools']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new output directory outside the checkout')
expected='fff9895c82d744c7237be8847347bdd1b07c6643'
if subprocess.check_output(['git','-C',str(a.esp_idf),'rev-parse','HEAD'],text=True).strip()!=expected:p.error('ESP-IDF must match pinned v6.1 commit '+expected)
if subprocess.check_output(['git','-C',str(a.esp_idf),'status','--porcelain','--untracked-files=no'],text=True).strip():p.error('ESP-IDF contains tracked local changes; use a clean matched checkout')
out.mkdir(parents=True);(out/'build-report.json').write_text('{"result":"building","flashed":false,"hardwareValidated":false}',encoding='utf-8')
run([a.dotnet,'build',REPO/'samples/RuntimeSmoke/RuntimeSmoke.csproj','-c','Release','--nologo','-p:NilFrameworkPlatform=ESP32','-p:NilFrameworkEspTarget=esp32c6','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
assembly=out/'managed/bin/RuntimeSmoke/release/RuntimeSmoke.dll';compiler=REPO/'tools/compiler/NilFramework.Compiler.dll' if (REPO/'tools/compiler/NilFramework.Compiler.dll').is_file() else REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';ir=out/'Smoke.ll';obj=out/'Smoke.o'
run([a.dotnet,compiler,assembly,'NilFramework.Samples.RuntimeSmoke.Program.Main',ir,'--objects=arm32','--optimize'],out/'aot.log')
run([a.llvm_bin/'clang.exe','--target=riscv32-unknown-elf','-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-Oz','-g','-ffunction-sections','-fdata-sections','-Wno-override-module','-c',ir,'-o',obj],out/'llvm.log')
project=out/'project';(project/'main').mkdir(parents=True)
(project/'CMakeLists.txt').write_text('cmake_minimum_required(VERSION 3.16)\nset(NILFRAMEWORK_PERIPHERALS_ONLY ON CACHE BOOL "No network or storage modules" FORCE)\nset(EXTRA_COMPONENT_DIRS "'+(REPO/'platforms/esp32').as_posix()+'")\ninclude($ENV{IDF_PATH}/tools/cmake/project.cmake)\nidf_build_set_property(MINIMAL_BUILD ON)\nproject(nilframework_c6_runtime)\n',encoding='utf-8')
runtime=['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','arm_memory']
sources=[REPO/'samples/Esp32RuntimeSmoke/main.c',*[REPO/'runtime/src'/(n+'.c') for n in runtime],obj]
(project/'main/CMakeLists.txt').write_text('idf_component_register(SRCS '+' '.join('"'+s.as_posix()+'"' for s in sources)+' INCLUDE_DIRS "'+(REPO/'runtime/include').as_posix()+'" "'+(REPO/'framework/native').as_posix()+'" REQUIRES esp32 WHOLE_ARCHIVE)\nset_source_files_properties("'+obj.as_posix()+'" PROPERTIES EXTERNAL_OBJECT TRUE GENERATED TRUE)\ntarget_compile_options(${COMPONENT_LIB} PRIVATE -fno-strict-aliasing)\n',encoding='utf-8')
(project/'sdkconfig.defaults').write_text('CONFIG_IDF_TARGET="esp32c6"\nCONFIG_ESPTOOLPY_FLASHSIZE_8MB=y\nCONFIG_COMPILER_OPTIMIZATION_SIZE=y\nCONFIG_ESP_MAIN_TASK_STACK_SIZE=16384\nCONFIG_ESP_CONSOLE_USB_SERIAL_JTAG=y\n',encoding='utf-8')
env=os.environ.copy();env.update(IDF_PATH=str(a.esp_idf),IDF_TOOLS_PATH=str(a.idf_tools.parent if a.idf_tools.name=='tools' else a.idf_tools),IDF_PYTHON_ENV_PATH=str(a.idf_python.parent.parent),IDF_TARGET='esp32c6',PYTHONUTF8='1',ESP_IDF_VERSION='6.1')
bins=[a.idf_python.parent,*[p.parent for pattern in ['**/riscv32-esp-elf-gcc.exe','**/cmake.exe','**/ninja.exe'] for p in a.idf_tools.glob(pattern)]]
env['PATH']=os.pathsep.join(map(str,bins))+os.pathsep+env['PATH']
rom=list(a.idf_tools.glob('esp-rom-elfs/*/esp32c6_rev0_rom.elf'))
if rom:env['ESP_ROM_ELF_DIR']=str(rom[-1].parent)
def execute(command,log):
 with log.open('w',encoding='utf-8') as stream:r=subprocess.run(list(map(str,command)),cwd=REPO,env=env,stdout=stream,stderr=subprocess.STDOUT)
 if r.returncode:raise RuntimeError(str(log)+': '+log.read_text(encoding='utf-8')[-4000:])
fw=out/'firmware';execute([a.idf_python,a.esp_idf/'tools/idf.py','-C',project,'-B',fw,'build'],out/'idf.log')
execute([a.idf_python,'-m','esp_idf_size','--format','json2',fw/'nilframework_c6_runtime.map'],out/'size.json')
layout=json.loads((out/'size.json').read_text(encoding='utf-8'));files={}
commands=json.loads((fw/'compile_commands.json').read_text(encoding='utf-8'))
for command in commands:
 path=Path(command['file']).resolve()
 if path.is_relative_to(REPO/'platforms/esp32') and path.name in ['netif.c','dns.c','sockets.c','wifi.c','files.c','directories.c']:raise RuntimeError('Frozen network/storage source leaked into the peripheral profile: '+str(path))
for path in [fw/'nilframework_c6_runtime.bin',fw/'nilframework_c6_runtime.elf',fw/'bootloader/bootloader.bin',fw/'partition_table/partition-table.bin',fw/'flasher_args.json']:
 files[str(path.relative_to(fw))]={'path':str(path),'bytes':path.stat().st_size,'sha256':hashlib.sha256(path.read_bytes()).hexdigest()}
report={'result':'pass','boardId':'esp32-c6-devkitc-1-n8','target':'esp32c6','runtimeAbi':5,'espIdfCommit':expected,'hardwareValidated':False,'flashed':False,'applicationPinsConfigured':False,'networkIncluded':False,'flashBytes':8388608,'appImageBytes':files['nilframework_c6_runtime.bin']['bytes'],'staticRamIncludingIramBytes':sum(x['used'] for x in layout['layout'] if 'RAM' in x['name']),'managedArenaBytesIncluded':16384,'mainTaskStackDynamicBytes':16384,'files':files,'console':'native USB Serial/JTAG; not external USB-UART bridge','note':'Real SDK build/link only; no boot or physical measurements claimed'}
(out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
