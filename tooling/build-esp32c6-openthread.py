"""Compile/link C# relay/sensor Thread node with real ESP-IDF; never flashes."""
import subprocess
import argparse,json,os,sys
from pathlib import Path
from interop_models import REPO,run

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','esp-idf','idf-python','idf-tools']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    lock=json.loads((REPO/'tests/openthread/dependencies.lock.json').read_text())
    for directory,key in [(a.esp_idf,'espIdfCommit'),(a.esp_idf/'components/openthread/openthread','openThreadCommit')]:
        if subprocess.check_output(['git','-C',str(directory),'rev-parse','HEAD'],text=True).strip()!=lock[key]:raise RuntimeError('OpenThread dependencies must match dependencies.lock.json')
    out.mkdir(parents=True,exist_ok=True)
    (out/'report.json').write_text(json.dumps({'result':'building','flashed':False,'hardwareValidated':False}))
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    run([a.dotnet,'build',REPO/'samples/OpenThreadNode/OpenThreadNode.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
    ir=out/'ThreadNode.ll';obj=out/'ThreadNode.o'
    run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',out/'managed/bin/OpenThreadNode/release/OpenThreadNode.dll','NilFramework.Samples.ThreadNode.Program.Main',ir,'--objects=arm32','--optimize'],out/'aot.log')
    run([a.llvm_bin/'clang.exe','--target=riscv32-unknown-elf','-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-Oz','-g','-ffunction-sections','-fdata-sections','-Wno-override-module','-c',ir,'-o',obj],out/'llvm.log')
    project=out/'project';(project/'main').mkdir(parents=True,exist_ok=True)
    (project/'CMakeLists.txt').write_text('cmake_minimum_required(VERSION 3.16)\nset(EXTRA_COMPONENT_DIRS "'+(REPO/'platforms/esp32').as_posix()+'" "'+(REPO/'platforms/nilframework_openthread').as_posix()+'")\ninclude($ENV{IDF_PATH}/tools/cmake/project.cmake)\nidf_build_set_property(MINIMAL_BUILD ON)\nproject(nilframework_thread_c6)\n')
    runtime=['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','arm_memory']
    sources=[REPO/'samples/OpenThreadNode/main.c',*[REPO/'runtime/src'/(n+'.c')for n in runtime],obj]
    (project/'main/CMakeLists.txt').write_text('idf_component_register(SRCS '+' '.join('"'+s.as_posix()+'"'for s in sources)+' INCLUDE_DIRS "'+(REPO/'runtime/include').as_posix()+'" REQUIRES esp32 nilframework_openthread WHOLE_ARCHIVE)\nset_source_files_properties("'+obj.as_posix()+'" PROPERTIES EXTERNAL_OBJECT TRUE GENERATED TRUE)\ntarget_compile_options(${COMPONENT_LIB} PRIVATE -fno-strict-aliasing)\n')
    (project/'sdkconfig.defaults').write_text('CONFIG_IDF_TARGET="esp32c6"\nCONFIG_ESPTOOLPY_FLASHSIZE_8MB=y\nCONFIG_PARTITION_TABLE_SINGLE_APP_LARGE=y\nCONFIG_COMPILER_OPTIMIZATION_SIZE=y\nCONFIG_ESP_MAIN_TASK_STACK_SIZE=24576\nCONFIG_OPENTHREAD_ENABLED=y\nCONFIG_OPENTHREAD_FTD=y\nCONFIG_OPENTHREAD_RADIO_NATIVE=y\nCONFIG_OPENTHREAD_CLI=n\nCONFIG_OPENTHREAD_CONSOLE_ENABLE=n\nCONFIG_OPENTHREAD_NETWORK_AUTO_START=n\nCONFIG_OPENTHREAD_PLATFORM_NETIF=n\n')
    env=os.environ.copy();env.update(IDF_PATH=str(a.esp_idf),IDF_TOOLS_PATH=str(a.idf_tools.parent if a.idf_tools.name=='tools'else a.idf_tools),IDF_PYTHON_ENV_PATH=str(a.idf_python.parent.parent),IDF_TARGET='esp32c6',PYTHONUTF8='1',ESP_IDF_VERSION='6.1',IDF_PY_BUILD_JOBS='8')
    bins=[a.idf_python.parent,*[p.parent for pat in ['**/riscv32-esp-elf-gcc.exe','**/cmake.exe','**/ninja.exe']for p in a.idf_tools.glob(pat)]]
    env['PATH']=';'.join(map(str,bins))+';'+env['PATH']
    def execute(args,log):
        result=subprocess.run(list(map(str,args)),env=env,cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace');log.write_text(result.stdout)
        if result.returncode:raise RuntimeError(str(log)+': '+result.stdout[-5000:])
    execute([a.idf_python,a.esp_idf/'tools/idf.py','-C',project,'-B',out/'firmware','build'],out/'idf.log')
    fw=out/'firmware';execute([a.idf_python,'-m','esp_idf_size','--format','json2',fw/'nilframework_thread_c6.map'],out/'idf-size.json')
    import hashlib
    size=json.loads((out/'idf-size.json').read_text());image=fw/'nilframework_thread_c6.bin'
    report={'result':'pass','target':'ESP32-C6','flashed':False,'hardwareValidated':False,'actualEspIdfAndOpenThreadLinked':True,'appImageBytes':image.stat().st_size,'appSha256':hashlib.sha256(image.read_bytes()).hexdigest(),'staticRamIncludingIramBytes':sum(x['used']for x in size['layout']if 'RAM' in x['name']),'memoryRegions':{x['name']:x['used']for x in size['layout']},'managedArenaBytesIncluded':65536,'mainTaskStackDynamicReservation':24576,'openThreadTaskStackDynamicReservation':8192,'ramValuesAreMeasuredPeaks':False,'idfCommit':subprocess.check_output(['git','-C',str(a.esp_idf),'rev-parse','HEAD'],text=True).strip()}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
