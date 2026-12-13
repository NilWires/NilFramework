"""Pin/DMA ownership, SDK fixture dispatch and refusal checks; no SDK/device required."""
import argparse,copy,json,sys
from pathlib import Path
from unittest.mock import patch
from peripheral_boards import ROOT,profiles,validate,render
from board_profiles import ProfileError
import board
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.exists() or out.is_relative_to(ROOT):p.error('Use new external output')
out.mkdir(parents=True);checks=[]
for name,row in profiles().items():
 validate(row);folder=out/(name+'-generated');render(name,folder)
 manifest=json.loads((folder/'profile.json').read_text(encoding='utf-8'));assert manifest['board']==name and not manifest['hardwareValidated']
 for case in ['pin-conflict','reserved','dma-conflict']:
  mutation=copy.deepcopy(row)
  if case=='pin-conflict':mutation['uart']['pins'][0]=mutation['spi']['pins'][0]
  elif case=='reserved':mutation['gpio'][0]=mutation['reserved'][0]
  elif row['platform']=='STM32':mutation['i2c']['dma'][0]=mutation['spi']['dma'][0]
  else:mutation['spi']['dma'].append(mutation['spi']['dma'][0])
  try:validate(mutation)
  except ValueError:pass
  else:raise AssertionError((name,case))
  checks.append({'board':name,'refusal':case})
 calls=[]
 def fake(command,**kwargs):
  calls.append(command);destination=Path(command[command.index('--output')+1]);destination.mkdir();(destination/'report.json').write_text('{"result":"pass","hardwareValidated":false}',encoding='utf-8')
 argv=['board.py','build','--board',name,'--app','peripheral-fixture','--configuration','Release','--output',str(out/(name+'-build')),'--vendor-root','vendor','--esp-idf','idf','--idf-python','idf-python','--idf-tools','idf-tools']
 with patch.object(sys,'argv',argv),patch('peripheral_board_command.subprocess.run',side_effect=fake):board.main()
 assert len(calls)==1 and calls[0][1].endswith('build-peripheral-board.py') and calls[0][calls[0].index('--board')+1]==name
 checks.append({'board':name,'dispatch':True})
 # Refuse RP USB-agent flags before executing a child or touching a board.
 argv[argv.index('--output')+1]=str(out/(name+'-refused'));argv.append('--usb-debug')
 with patch.object(sys,'argv',argv),patch('peripheral_board_command.subprocess.run',side_effect=fake):
  try:board.main()
  except ProfileError:pass
  else:raise AssertionError('Unsupported USB debugger accepted')
 assert len(calls)==1;checks.append({'board':name,'refusal':'usb-debug'})
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareAccessed':False,'checks':checks},indent=2)+'\n',encoding='utf-8');print('PASS',len(checks),'profile/dispatch/refusal checks')
