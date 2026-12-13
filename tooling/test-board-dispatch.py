"""Check board CLI dispatch without building, hardware access or machine changes."""
import argparse,json,sys
from pathlib import Path
from unittest.mock import patch
import board
from board_profiles import ProfileError,REPO

p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.exists():p.error('Use a new external output directory')
out.mkdir(parents=True);checks=[]
base=['board.py','build','--board','nucleo-g491re','--output',str(out/'build')]
for key in ['dotnet','llvm-bin','arm-toolchain','vendor-root','cmsis-core','feed']:base+=['--'+key,str(out)]
for configuration in ['Debug','Release']:
 for app,workload in [('runtime','system'),('gc','gc'),('peripherals','peripherals')]:
  args=[*base,'--configuration',configuration,'--app',app,'--offline','--linker-cache',str(out),'--run-model','--model-repetitions','100','--heap-bytes','32768','--stack-bytes','16384']
  with patch.object(sys,'argv',args),patch.object(board.subprocess,'run') as invoke:board.main()
  invoke.assert_called_once();command=invoke.call_args.args[0]
  assert command[0]==sys.executable and command[1].endswith('build-stm32-smoke.py')
  for name,value in [('configuration',configuration),('workload',workload),('model-repetitions','100'),('heap-bytes','32768'),('stack-bytes','16384')]:assert command[command.index('--'+name)+1]==value
  assert '--offline' in command and command[command.index('--linker-cache')+1]==str(out)
  assert '--run-model' in command and invoke.call_args.kwargs=={'check':True}
  checks.append({'app':app,'configuration':configuration,'result':'pass'})
for name,extra in [('USB debug',['--usb-debug']),('RP-only sample',['--app','blink']),('repetitions without model',['--model-repetitions','10']),('zero repetitions',['--run-model','--model-repetitions','0'])]:
 with patch.object(sys,'argv',[*base,*extra]),patch.object(board.subprocess,'run') as invoke:
  try:board.main()
  except ProfileError:pass
  else:raise AssertionError(name+' accepted')
  invoke.assert_not_called()
 checks.append({'case':name,'rejected':True})
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'buildProcessExecuted':False,'checks':checks},indent=2)+'\n',encoding='utf-8')
print('PASS',len(checks),'board dispatch and refusal cases; no build/transport invoked')
