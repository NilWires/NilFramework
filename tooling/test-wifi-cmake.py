"""Evaluate actual optional provider source/dependency selection, not an IDF link."""
import argparse,json,subprocess
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--cmake',required=True);p.add_argument('--clang',required=True);p.add_argument('--llvm-ar',required=True);p.add_argument('--ninja',required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('External outputs required')
out.mkdir(parents=True,exist_ok=True);(out/'dummy.c').write_text('int dummy(void){return 0;}\n')
(out/'CMakeLists.txt').write_text('''cmake_minimum_required(VERSION 3.20)
project(NilFrameworkProviderSelection C)
function(idf_component_register)
 cmake_parse_arguments(C "" "" "SRCS;INCLUDE_DIRS;REQUIRES" ${ARGN})
 file(WRITE "${CMAKE_BINARY_DIR}/registration.txt" "${C_SRCS}\n${C_REQUIRES}\n${C_INCLUDE_DIRS}\n")
 add_library(hex_provider STATIC "${PROJECT_SOURCE_DIR}/dummy.c")
 set(COMPONENT_LIB hex_provider PARENT_SCOPE)
endfunction()
add_subdirectory("'''+(repo/'platforms/esp32').as_posix()+'''" esp32)
''')
checks=[]
for enabled in [False,True]:
 folder=out/('enabled' if enabled else 'disabled')
 result=subprocess.run([a.cmake,'-S',str(out),'-B',str(folder),'-G','Ninja','-DCMAKE_C_COMPILER='+a.clang,'-DCMAKE_SYSTEM_NAME=Generic','-DCMAKE_C_COMPILER_TARGET=riscv32-unknown-elf','-DCMAKE_AR='+a.llvm_ar,'-DCMAKE_MAKE_PROGRAM='+a.ninja,'-DCMAKE_TRY_COMPILE_TARGET_TYPE=STATIC_LIBRARY','-DCONFIG_NILFRAMEWORK_WIFI_SDK_PROVIDER='+('ON' if enabled else 'OFF')],capture_output=True,text=True)
 (out/(folder.name+'.log')).write_text(result.stdout+result.stderr,encoding='utf-8');assert result.returncode==0,result.stderr
 lines=(folder/'registration.txt').read_text().splitlines();sources=lines[0].split(';');dependencies=lines[1].split(';');includes=lines[2].split(';')
 assert ('wifi.c' in sources)==enabled and ('esp_wifi' in dependencies)==enabled
 assert '../../framework/native/wifi.c' in sources and '.' in includes
 checks.append({'sdkWifiEnabled':enabled,'passed':True,'registeredSources':sources,'registeredDependencies':dependencies});print('PASS optional Wi-Fi CMake',enabled,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','firmwareLinked':False,'hardwareAccessed':False,'scope':'actual component CMake evaluated through registration capture; no ESP-IDF link or SDK initialization','checks':checks},indent=2)+'\n')
