"""Board-name bootstrap dispatch and refusal contracts; no SDK build or device access."""
import argparse,json,sys
from pathlib import Path
from unittest.mock import patch
import board
from board_profiles import ProfileError
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.exists() or out.is_relative_to(Path(__file__).resolve().parents[1]):p.error('Use a new external directory')
out.mkdir(parents=True);tools=out/'fake tools';tools.mkdir();checks=[];calls=[]
def fake(command,**kwargs):
 calls.append(list(map(str,command)));folder=Path(command[command.index('--output')+1]);folder.mkdir(parents=True,exist_ok=True)
 for name in ['report.json','build-report.json']:(folder/name).write_text('{"result":"pass","checks":[],"hardwareValidated":false}',encoding='utf-8')
def invoke(name,extra=(),refuse=False):
 destination=out/name
 args=['board.py','build','--board',name,'--configuration','Release','--output',str(destination),'--dotnet','dotnet','--llvm-bin',str(tools)]
 if name=='esp32-c6-devkitc-1-n8':args+=['--esp-idf',str(tools),'--idf-python',str(tools),'--idf-tools',str(tools)]
 else:args+=['--arm-toolchain',str(tools),'--vendor-root',str(tools),'--cmsis-core',str(tools),'--feed',str(tools)]
 before=len(calls)
 with patch.object(sys,'argv',args+list(extra)),patch('board_bootstrap.subprocess.run',side_effect=fake):
  try:board.main()
  except ProfileError:
   assert refuse;assert len(calls)==before;return
  assert not refuse
 report=json.loads((destination/'build-report.json').read_text());assert report['boardId']==name and not report['peripheralPinProfileImplemented'] and not report['flashed'] and not report['hardwareValidated']
for name,chip in [('nucleo-g071rb','G071RB'),('nucleo-h723zg','H723ZG'),('nucleo-f412zg','F412ZG'),('sparkfun-thing-plus-stm32','F405RG'),('esp32-c6-devkitc-1-n8','esp32c6')]:
 invoke(name);cmd=calls[-1]
 if chip!='esp32c6':assert cmd[cmd.index('--chips')+1]==chip
 else:assert cmd[1].endswith('build-esp32-runtime.py')
 checks.append({'board':name,'correctDispatch':True})
# Each refusal must occur before child process execution. A fresh output avoids
# accidentally passing a refusal solely because an earlier destination exists.
for i,(name,extra) in enumerate([('nucleo-g071rb',['--app','peripherals']),('esp32-c6-devkitc-1-n8',['--configuration','Debug']),('esp32-c6-devkitc-1-n8',['--run-model'])]):
 args=['board.py','build','--board',name,'--output',str(out/('refusal-'+str(i))),'--configuration','Release',*extra]
 before=len(calls)
 with patch.object(sys,'argv',args),patch('board_bootstrap.subprocess.run',side_effect=fake):
  try:board.main()
  except ProfileError:pass
  else:raise AssertionError('Unsupported bootstrap request accepted')
 assert len(calls)==before;checks.append({'refusal':extra,'beforeChildProcess':True})
for workload in ['runtime','gc','peripherals']:
 args=['board.py','build','--board','nrf54l15dk','--app',workload,'--configuration','Release','--output',str(out/('nrf54-'+workload)),'--dotnet','dotnet','--llvm-bin',str(tools),'--arm-toolchain',str(tools),'--zephyr-workspace',str(tools),'--zephyr-python',str(tools)]
 with patch.object(sys,'argv',args),patch('board_bootstrap.subprocess.run',side_effect=fake):board.main()
 cmd=calls[-1];assert cmd[1].endswith('build-nrf54l15.py') and cmd[cmd.index('--workload')+1]==('peripherals' if workload=='peripherals' else 'runtime')
 checks.append({'board':'nrf54l15dk','workload':workload,'correctDispatch':True})
for i,extra in enumerate([['--configuration','Debug'],['--app','blink'],['--native-lto'],['--usb-debug'],['--heap-bytes','4096']]):
 args=['board.py','build','--board','nrf54l15dk','--configuration','Release','--output',str(out/('nrf54-refusal-'+str(i))),*extra];before=len(calls)
 with patch.object(sys,'argv',args),patch('board_bootstrap.subprocess.run',side_effect=fake):
  try:board.main()
  except ProfileError:pass
  else:raise AssertionError('Unsupported nRF54 option accepted')
 assert len(calls)==before;checks.append({'board':'nrf54l15dk','refusal':extra,'beforeChildProcess':True})
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareAccessed':False,'sdkBuildExecuted':False,'checks':checks},indent=2)+'\n',encoding='utf-8');print('PASS',len(checks),'board bootstrap dispatch/refusal checks')
