"""CLI dispatch for the full purchased-board fixtures, separate from legacy bus smoke."""
import json,os,subprocess,sys
from pathlib import Path
from work_paths import TOOLS
from peripheral_boards import ROOT,profiles,render
from board_profiles import require
def execute(a):
 require(a.board in profiles(),'No full peripheral fixture for this board')
 require(a.output is not None,'Supply a new external --output')
 out=a.output.resolve();require(not out.is_relative_to(ROOT) and not out.exists(),'Use a fresh external output')
 if a.command=='generate':render(a.board,out);print(out/'profile.json');return
 require(a.command=='build','Use build or generate for a fixture')
 require(not a.usb_debug and not a.optimize_managed and a.heap_bytes is None and a.stack_bytes is None and a.model_repetitions is None,'This fixture uses explicit heap/stack and compiler settings')
 require(not a.native_lto or a.configuration=='Release','Native LTO requires Release')
 require(not a.feed and not a.framework_version,'Full fixtures currently build the source framework; binary-package options belong to the legacy BSP workflow')
 row=profiles()[a.board];tools=TOOLS
 values={'dotnet':a.dotnet or os.environ.get('DOTNET_HOST_PATH') or str(Path.home()/'.dotnet/dotnet.exe'),'llvm-bin':a.llvm_bin or os.environ.get('NILFRAMEWORK_LLVM_BIN') or str(tools/'clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin')}
 if row['platform']=='STM32':values.update({'arm-toolchain':a.arm_toolchain or os.environ.get('PICO_TOOLCHAIN_PATH') or str(Path.home()/'.pico-sdk/toolchain/14_2_Rel1'),'vendor-root':a.vendor_root or os.environ.get('NILFRAMEWORK_STM32_VENDOR_ROOT'),'cmsis-core':a.cmsis_core or os.environ.get('NILFRAMEWORK_CMSIS_CORE') or str(tools/'CMSIS_5')})
 else:
  require(not a.offline and not a.linker_cache and not a.native_lto,'STM32 linker/LTO options do not apply to the C6 fixture')
  values.update({'esp-idf':a.esp_idf or os.environ.get('IDF_PATH'),'idf-python':a.idf_python,'idf-tools':a.idf_tools or os.environ.get('IDF_TOOLS_PATH')})
 command=[sys.executable,str(ROOT/'tooling/build-peripheral-board.py'),'--board',a.board,'--workload',a.fixture_workload,'--configuration',a.configuration,'--output',str(out)]
 for name,value in values.items():
  require(bool(value),'Supply --'+name);command+=['--'+name,str(value)]
 if a.linker_cache:command+=['--linker-cache',str(a.linker_cache)]
 if a.offline:command+=['--offline']
 if a.run_model:command+=['--run-model']
 subprocess.run(command,check=True)
 report=json.loads((out/'report.json').read_text(encoding='utf-8'));require(report['result']=='pass','Fixture backend did not complete')
 print(out/'report.json')
